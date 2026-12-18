using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using SinGSH.Core;
using Windows.Foundation.Metadata;
using Windows.Graphics;
using Windows.Graphics.Capture;
using Windows.Graphics.DirectX;
using Windows.Graphics.DirectX.Direct3D11;
using Windows.Graphics.Imaging;
using WinRT;

namespace SinGSH;

/// <summary>
/// 统一抓屏后端管理：支持 <c>bitblt</c>（默认 GDI 兼容）与 <c>wgc</c>（Windows.Graphics.Capture 硬件抓帧）。
/// WGC 模式按需拉取最新帧并支持 Win11 无黄框；任何不支持/窗口未就绪/设备异常场景均透明回退到 BitBlt，绝不中断识别链路。
/// </summary>
internal static class ScreenCapture
{
    private static readonly object Gate = new();
    private static string _mode = "bitblt";
    private static bool _wgcFailedPermanently;
    private static int _wgcConsecutiveSlowOrTimeout;

    private static IntPtr _d3dDevicePtr;
    private static IntPtr _d3dContextPtr;
    private static IDirect3DDevice? _winrtDevice;

    // 由 UI 线程无锁写入，绝不在 Reposition() 中与后台抓屏抢 lock(Gate) 导致 UI 卡死
    private static IntPtr _desiredHwnd;
    private static IntPtr _targetHwnd;
    private static GraphicsCaptureItem? _item;
    private static Direct3D11CaptureFramePool? _framePool;
    private static GraphicsCaptureSession? _session;
    private static SizeInt32 _poolSize;

    // 最近一次 WGC 拷贝到内存的完整窗口 BGRA 缓冲（12ms 内复用，供同帧内多 ROI 零拷贝切分）
    private static byte[]? _framePixels;
    private static int _frameWidth;
    private static int _frameHeight;
    private static int _frameStride;
    private static int _frameWinLeft;
    private static int _frameWinTop;
    private static long _frameAtMs;

    private const int FrameFreshMs = 12;
    private const int CopySurfaceTimeoutMs = 80;
    private const int SlowFrameThresholdMs = 120;
    private const int MaxConsecutiveSlowBeforeFallback = 3;

    public static bool IsWgcEnabled => string.Equals(_mode, "wgc", StringComparison.OrdinalIgnoreCase) && !_wgcFailedPermanently;

    public static string Mode
    {
        get
        {
            lock (Gate)
            {
                return _mode;
            }
        }
    }

    public static bool IsWgcSupported
    {
        get
        {
            try
            {
                return !_wgcFailedPermanently && GraphicsCaptureSession.IsSupported();
            }
            catch
            {
                return false;
            }
        }
    }

    public static void SetMode(string? mode)
    {
        var normalized = Settings.NormalizeCaptureMode(mode);
        lock (Gate)
        {
            if (_mode == normalized)
            {
                return;
            }

            _mode = normalized;
            _wgcConsecutiveSlowOrTimeout = 0;
            if (normalized == "wgc")
            {
                _wgcFailedPermanently = false;
            }
            else
            {
                DisposeSessionLocked();
                _framePixels = null;
            }
        }
    }

    /// <summary>同步当前游戏窗口句柄（纯无锁写入，绝不阻塞 UI 线程；WGC 会话由后台抓屏线程按需切换）。</summary>
    public static void SetTargetWindow(IntPtr hwnd)
    {
        Volatile.Write(ref _desiredHwnd, hwnd);
    }

    /// <summary>
    /// 若当前处于 WGC 模式且目标区域落在已捕获窗口内，直接从 WGC 最新帧裁出 BGRA 像素并写入 <paramref name="dest"/>。
    /// 返回 false 时调用方应立即回退至 BitBlt。
    /// </summary>
    public static bool TryCopyRegionBgra(int screenX, int screenY, int w, int h, byte[] dest, int destStride)
    {
        if (w <= 0 || h <= 0 || dest.Length < destStride * h)
        {
            return false;
        }

        // 若锁已被占用，立即回退 BitBlt，绝不阻塞调用线程
        if (!Monitor.TryEnter(Gate, 0))
        {
            return false;
        }

        try
        {
            var desired = Volatile.Read(ref _desiredHwnd);
            if (_mode != "wgc" || _wgcFailedPermanently || desired == IntPtr.Zero)
            {
                return false;
            }

            if (desired != _targetHwnd)
            {
                _targetHwnd = desired;
                DisposeSessionLocked();
                _framePixels = null;
            }

            if (_session is null && !TryStartSessionLocked(_targetHwnd))
            {
                return false;
            }

            if (!EnsureFreshFrameLocked())
            {
                return false;
            }

            if (_framePixels is null || _frameWidth <= 0 || _frameHeight <= 0)
            {
                return false;
            }

            var relX = screenX - _frameWinLeft;
            var relY = screenY - _frameWinTop;
            if (relX < 0 || relY < 0 || relX + w > _frameWidth || relY + h > _frameHeight)
            {
                return false;
            }

            var rowBytes = w * 4;
            for (var row = 0; row < h; row++)
            {
                var srcOff = (relY + row) * _frameStride + relX * 4;
                var dstOff = row * destStride;
                Buffer.BlockCopy(_framePixels, srcOff, dest, dstOff, rowBytes);
            }

            return true;
        }
        finally
        {
            Monitor.Exit(Gate);
        }
    }

    public static void Shutdown()
    {
        lock (Gate)
        {
            DisposeSessionLocked();
            _framePixels = null;
            _winrtDevice?.Dispose();
            _winrtDevice = null;
            if (_d3dContextPtr != IntPtr.Zero)
            {
                Marshal.Release(_d3dContextPtr);
                _d3dContextPtr = IntPtr.Zero;
            }
            if (_d3dDevicePtr != IntPtr.Zero)
            {
                Marshal.Release(_d3dDevicePtr);
                _d3dDevicePtr = IntPtr.Zero;
            }
        }
    }

    private static bool EnsureD3DDeviceLocked()
    {
        if (_winrtDevice is not null)
        {
            return true;
        }

        try
        {
            if (!GraphicsCaptureSession.IsSupported())
            {
                _wgcFailedPermanently = true;
                return false;
            }

            const uint D3D11_CREATE_DEVICE_BGRA_SUPPORT = 0x20;
            const int D3D_DRIVER_TYPE_HARDWARE = 1;
            const uint D3D11_SDK_VERSION = 7;

            var hr = D3D11CreateDevice(
                IntPtr.Zero,
                D3D_DRIVER_TYPE_HARDWARE,
                IntPtr.Zero,
                D3D11_CREATE_DEVICE_BGRA_SUPPORT,
                IntPtr.Zero,
                0,
                D3D11_SDK_VERSION,
                out _d3dDevicePtr,
                out _,
                out _d3dContextPtr);
            if (hr < 0 || _d3dDevicePtr == IntPtr.Zero)
            {
                Log.Warn($"WGC 初始化 D3D11 设备失败（HRESULT=0x{hr:X8}），已自动回退 BitBlt");
                _wgcFailedPermanently = true;
                return false;
            }

            var iidDxgi = new Guid("54ec77fa-1377-44e6-8c32-88fd5f44c84c");
            hr = Marshal.QueryInterface(_d3dDevicePtr, ref iidDxgi, out var dxgiDevicePtr);
            if (hr < 0 || dxgiDevicePtr == IntPtr.Zero)
            {
                Log.Warn($"WGC 获取 IDXGIDevice 失败（HRESULT=0x{hr:X8}），已自动回退 BitBlt");
                ReleaseD3DDeviceLocked();
                _wgcFailedPermanently = true;
                return false;
            }

            try
            {
                hr = CreateDirect3D11DeviceFromDXGIDevice(dxgiDevicePtr, out var inspectablePtr);
                if (hr < 0 || inspectablePtr == IntPtr.Zero)
                {
                    Log.Warn($"WGC 创建 WinRT Direct3DDevice 失败（HRESULT=0x{hr:X8}），已自动回退 BitBlt");
                    ReleaseD3DDeviceLocked();
                    _wgcFailedPermanently = true;
                    return false;
                }

                try
                {
                    _winrtDevice = MarshalInterface<IDirect3DDevice>.FromAbi(inspectablePtr);
                }
                finally
                {
                    Marshal.Release(inspectablePtr);
                }
            }
            finally
            {
                Marshal.Release(dxgiDevicePtr);
            }

            if (_winrtDevice is null)
            {
                ReleaseD3DDeviceLocked();
                return false;
            }

            return true;
        }
        catch (Exception e)
        {
            Log.Warn($"WGC 初始化异常（自动回退 BitBlt）：{e.Message}");
            ReleaseD3DDeviceLocked();
            _wgcFailedPermanently = true;
            return false;
        }
    }

    private static void ReleaseD3DDeviceLocked()
    {
        if (_d3dContextPtr != IntPtr.Zero)
        {
            Marshal.Release(_d3dContextPtr);
            _d3dContextPtr = IntPtr.Zero;
        }

        if (_d3dDevicePtr != IntPtr.Zero)
        {
            Marshal.Release(_d3dDevicePtr);
            _d3dDevicePtr = IntPtr.Zero;
        }
    }

    private static bool TryStartSessionLocked(IntPtr hwnd)
    {
        if (!EnsureD3DDeviceLocked() || _winrtDevice is null)
        {
            return false;
        }

        Direct3D11CaptureFramePool? pool = null;
        GraphicsCaptureSession? session = null;

        try
        {
            var item = CreateItemForWindow(hwnd);
            if (item is null || item.Size.Width <= 0 || item.Size.Height <= 0)
            {
                return false;
            }

            pool = Direct3D11CaptureFramePool.CreateFreeThreaded(
                _winrtDevice,
                DirectXPixelFormat.B8G8R8A8UIntNormalized,
                1,
                item.Size);
            session = pool.CreateCaptureSession(item);

            try
            {
                if (ApiInformation.IsPropertyPresent("Windows.Graphics.Capture.GraphicsCaptureSession", "IsCursorCaptureEnabled"))
                {
                    session.IsCursorCaptureEnabled = false;
                }
                if (ApiInformation.IsPropertyPresent("Windows.Graphics.Capture.GraphicsCaptureSession", "IsBorderRequired"))
                {
                    TryDisableBorder(session);
                }
            }
            catch
            {
                // 旧版 Windows 10 不支持隐藏光标/黄框属性时忽略，继续捕获
            }

            session.StartCapture();
            _item = item;
            _framePool = pool;
            _session = session;
            pool = null;
            session = null;
            _poolSize = item.Size;
            Log.Info($"WGC 硬件抓屏会话已启动（{_poolSize.Width}×{_poolSize.Height}）");
            return true;
        }
        catch (Exception e)
        {
            Log.Warn($"启动 WGC 抓屏会话失败（回退 BitBlt）：{e.Message}");
            try { session?.Dispose(); } catch { }
            try { pool?.Dispose(); } catch { }
            DisposeSessionLocked();
            return false;
        }
    }

    private static bool EnsureFreshFrameLocked()
    {
        if (_framePool is null || _winrtDevice is null || _item is null)
        {
            return false;
        }

        var now = Environment.TickCount64;
        if (_framePixels is not null && now - _frameAtMs <= FrameFreshMs)
        {
            return true;
        }

        Direct3D11CaptureFrame? latest = null;
        try
        {
            // 排空队列只保留最新一帧
            while (_framePool.TryGetNextFrame() is { } next)
            {
                latest?.Dispose();
                latest = next;
            }

            if (latest is null)
            {
                // 尚无新帧到达：绝不复用旧帧（避免自动拾取读到已消失的旧画面），直接回退实时 BitBlt
                return false;
            }

            var sz = latest.ContentSize;
            if (sz.Width <= 0 || sz.Height <= 0)
            {
                return false;
            }

            if (sz.Width != _poolSize.Width || sz.Height != _poolSize.Height)
            {
                _poolSize = sz;
                _framePool.Recreate(_winrtDevice, DirectXPixelFormat.B8G8R8A8UIntNormalized, 1, sz);
            }

            var copyStart = Environment.TickCount64;
            var copyTask = SoftwareBitmap.CreateCopyFromSurfaceAsync(latest.Surface).AsTask();
            if (!copyTask.Wait(CopySurfaceTimeoutMs))
            {
                // 超时后把帧所有权转交给后台延续释放，避免操作悬空 Surface 或泄漏 SoftwareBitmap
                var deferredFrame = latest;
                latest = null;
                _ = copyTask.ContinueWith(t =>
                {
                    try
                    {
                        if (t.Status == TaskStatus.RanToCompletion)
                        {
                            t.Result?.Dispose();
                        }
                    }
                    catch { }
                    finally
                    {
                        try { deferredFrame?.Dispose(); } catch { }
                    }
                }, TaskScheduler.Default);

                RecordWgcSlowOrTimeout($"WGC 拷帧超时（>{CopySurfaceTimeoutMs}ms）");
                return false;
            }

            using var softwareBitmap = copyTask.Result;
            var copyElapsed = Environment.TickCount64 - copyStart;
            if (copyElapsed > SlowFrameThresholdMs)
            {
                RecordWgcSlowOrTimeout($"WGC 拷帧过慢（{copyElapsed}ms）");
            }
            else
            {
                _wgcConsecutiveSlowOrTimeout = 0;
            }

            if (softwareBitmap.PixelWidth <= 0 || softwareBitmap.PixelHeight <= 0)
            {
                return false;
            }

            var w = softwareBitmap.PixelWidth;
            var h = softwareBitmap.PixelHeight;
            var stride = w * 4;
            var need = stride * h;
            if (_framePixels is null || _framePixels.Length < need)
            {
                _framePixels = new byte[need];
            }

            softwareBitmap.CopyToBuffer(_framePixels.AsBuffer(0, need));

            if (!TryGetVisibleWindowOrigin(_targetHwnd, out var winLeft, out var winTop))
            {
                return false;
            }

            _frameWinLeft = winLeft;
            _frameWinTop = winTop;

            _frameWidth = w;
            _frameHeight = h;
            _frameStride = stride;
            _frameAtMs = Environment.TickCount64;
            return true;
        }
        catch (Exception e)
        {
            Log.Warn($"WGC 读取帧异常（回退 BitBlt）：{e.Message}");
            DisposeSessionLocked();
            _framePixels = null;
            return false;
        }
        finally
        {
            latest?.Dispose();
        }
    }

    private static void RecordWgcSlowOrTimeout(string reason)
    {
        _wgcConsecutiveSlowOrTimeout++;
        if (_wgcConsecutiveSlowOrTimeout >= MaxConsecutiveSlowBeforeFallback)
        {
            Log.Warn($"{reason}，连续 {_wgcConsecutiveSlowOrTimeout} 次，本次运行自动降级回 BitBlt 以防卡顿");
            _wgcFailedPermanently = true;
            DisposeSessionLocked();
            _framePixels = null;
        }
        else
        {
            Log.Warn($"{reason}（第 {_wgcConsecutiveSlowOrTimeout}/{MaxConsecutiveSlowBeforeFallback} 次），本帧已回退 BitBlt");
        }
    }

    private static void DisposeSessionLocked()
    {
        try { _session?.Dispose(); } catch { }
        try { _framePool?.Dispose(); } catch { }
        _session = null;
        _framePool = null;
        _item = null;
        _poolSize = default;
    }

    private static GraphicsCaptureItem? CreateItemForWindow(IntPtr hwnd)
    {
        var interopGuid = typeof(IGraphicsCaptureItemInterop).GUID;
        var hr = WindowsCreateString("Windows.Graphics.Capture.GraphicsCaptureItem",
            "Windows.Graphics.Capture.GraphicsCaptureItem".Length, out var hstr);
        if (hr < 0)
        {
            return null;
        }

        try
        {
            hr = RoGetActivationFactory(hstr, ref interopGuid, out var factoryPtr);
            if (hr < 0 || factoryPtr == IntPtr.Zero)
            {
                return null;
            }

            try
            {
                var interop = (IGraphicsCaptureItemInterop)Marshal.GetObjectForIUnknown(factoryPtr);
                var itemGuid = new Guid("79C3F95B-31F7-4EC2-A464-632EF5D30760");
                var itemPtr = interop.CreateForWindow(hwnd, ref itemGuid);
                if (itemPtr == IntPtr.Zero)
                {
                    return null;
                }

                try
                {
                    return MarshalInterface<GraphicsCaptureItem>.FromAbi(itemPtr);
                }
                finally
                {
                    Marshal.Release(itemPtr);
                }
            }
            finally
            {
                Marshal.Release(factoryPtr);
            }
        }
        finally
        {
            WindowsDeleteString(hstr);
        }
    }

    private static void TryDisableBorder(GraphicsCaptureSession session)
    {
        var abi = IntPtr.Zero;
        var session3Ptr = IntPtr.Zero;
        try
        {
            abi = MarshalInspectable<GraphicsCaptureSession>.FromManaged(session);
            if (abi == IntPtr.Zero)
            {
                return;
            }

            // IGraphicsCaptureSession3 (Win11 21H2+): get_IsBorderRequired / put_IsBorderRequired
            var iidSession3 = new Guid("F2CDD966-22AE-5EA1-9596-3A289344C3BE");
            if (Marshal.QueryInterface(abi, ref iidSession3, out session3Ptr) >= 0 && session3Ptr != IntPtr.Zero)
            {
                var session3 = (IGraphicsCaptureSession3)Marshal.GetObjectForIUnknown(session3Ptr);
                session3.IsBorderRequired = false;
            }
        }
        catch
        {
            // 旧版系统或受限会话忽略即可
        }
        finally
        {
            if (session3Ptr != IntPtr.Zero) Marshal.Release(session3Ptr);
            if (abi != IntPtr.Zero) Marshal.Release(abi);
        }
    }

    [ComImport]
    [System.Runtime.InteropServices.Guid("F2CDD966-22AE-5EA1-9596-3A289344C3BE")]
    [InterfaceType(ComInterfaceType.InterfaceIsIInspectable)]
    private interface IGraphicsCaptureSession3
    {
        bool IsBorderRequired
        {
            [return: MarshalAs(UnmanagedType.U1)] get;
            [param: MarshalAs(UnmanagedType.U1)] set;
        }
    }

    private static bool TryGetVisibleWindowOrigin(IntPtr hwnd, out int left, out int top)
    {
        const int DWMWA_EXTENDED_FRAME_BOUNDS = 9;
        if (DwmGetWindowAttribute(hwnd, DWMWA_EXTENDED_FRAME_BOUNDS, out NativeRect dwmRect, Marshal.SizeOf<NativeRect>()) == 0)
        {
            left = dwmRect.Left;
            top = dwmRect.Top;
            return true;
        }

        if (GetWindowRect(hwnd, out var wr))
        {
            left = wr.Left;
            top = wr.Top;
            return true;
        }

        left = 0;
        top = 0;
        return false;
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(IntPtr hwnd, int dwAttribute, out NativeRect pvAttribute, int cbAttribute);

    [ComImport]
    [System.Runtime.InteropServices.Guid("3628E81B-3CAC-4C60-B7F4-23CE0E0C3356")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IGraphicsCaptureItemInterop
    {
        IntPtr CreateForWindow([In] IntPtr window, [In] ref Guid iid);
        IntPtr CreateForMonitor([In] IntPtr monitor, [In] ref Guid iid);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowRect(IntPtr hWnd, out NativeRect lpRect);

    [DllImport("d3d11.dll", EntryPoint = "D3D11CreateDevice")]
    private static extern int D3D11CreateDevice(
        IntPtr pAdapter,
        int driverType,
        IntPtr software,
        uint flags,
        IntPtr pFeatureLevels,
        uint featureLevels,
        uint sdkVersion,
        out IntPtr ppDevice,
        out int pFeatureLevel,
        out IntPtr ppImmediateContext);

    [DllImport("d3d11.dll", EntryPoint = "CreateDirect3D11DeviceFromDXGIDevice")]
    private static extern int CreateDirect3D11DeviceFromDXGIDevice(IntPtr dxgiDevice, out IntPtr graphicsDevice);

    [DllImport("combase.dll", PreserveSig = true)]
    private static extern int WindowsCreateString(
        [MarshalAs(UnmanagedType.LPWStr)] string sourceString,
        int length,
        out IntPtr hstring);

    [DllImport("combase.dll", PreserveSig = true)]
    private static extern int WindowsDeleteString(IntPtr hstring);

    [DllImport("combase.dll", PreserveSig = true)]
    private static extern int RoGetActivationFactory(IntPtr activatableClassId, ref Guid iid, out IntPtr factory);
}
