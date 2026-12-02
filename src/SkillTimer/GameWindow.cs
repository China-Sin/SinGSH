using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;

namespace SkillTimer;

internal static class GameWindow
{
    /// <summary>
    /// 找到的游戏窗口缓存。定位每 500ms 跑一次、自动拾取每次按 F 也要找，
    /// 而 EnumWindows + 每窗一次 Process.GetProcessById 是毫秒级开销 —— 2 秒内复用同一个句柄。
    /// 负结果也缓存：游戏没开时不用每 500ms 把桌面枚举一遍。
    /// </summary>
    private static readonly object GameWindowGate = new();
    private static IntPtr _cachedGameHwnd;
    private static string _cachedGameKey = "";
    private static long _cachedGameAtMs;

    [ThreadStatic] private static IntPtr _lastFgHwnd;
    [ThreadStatic] private static string? _lastFgName;
    [ThreadStatic] private static long _lastFgAtMs;

    private static long _lastNameWarnMs;

    /// <summary>按进程名找可见游戏窗口；找不到返回 Zero，调用方必须自己处理「找不到」。</summary>
    public static IntPtr FindByProcess(IReadOnlyList<string> processNames)
    {
        var wanted = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var name in processNames)
        {
            if (string.IsNullOrWhiteSpace(name))
            {
                continue;
            }

            var clean = Path.GetFileNameWithoutExtension(name);

            if (!string.IsNullOrEmpty(clean))
            {
                wanted.Add(clean);
            }
        }

        if (wanted.Count == 0)
        {
            Log.Warn("gameProcesses 为空，无法定位游戏窗口");
            return IntPtr.Zero;
        }

        var key = string.Join("|", wanted.OrderBy(n => n, StringComparer.OrdinalIgnoreCase));
        var now = Environment.TickCount64;

        lock (GameWindowGate)
        {
            if (key == _cachedGameKey && now - _cachedGameAtMs < 2000)
            {
                if (_cachedGameHwnd == IntPtr.Zero)
                {
                    return IntPtr.Zero;
                }

                if (Win32.IsWindow(_cachedGameHwnd)
                    && Win32.IsWindowVisible(_cachedGameHwnd)
                    && !Win32.IsIconic(_cachedGameHwnd)
                    && Win32.GetClientRect(_cachedGameHwnd, out var cachedRect)
                    && cachedRect.Right - cachedRect.Left >= 200
                    && cachedRect.Bottom - cachedRect.Top >= 200)
                {
                    return _cachedGameHwnd;
                }
            }
        }

        var found = IntPtr.Zero;
        long bestArea = -1;
        var errored = new HashSet<int>();

        Win32.EnumWindows((hWnd, _) =>
        {
            if (!Win32.IsWindowVisible(hWnd) || Win32.IsIconic(hWnd) || Win32.GetWindowTextLengthW(hWnd) == 0)
            {
                return true;
            }

            Win32.GetWindowThreadProcessId(hWnd, out var pid);
            if (pid == 0)
            {
                return true;
            }

            try
            {
                using var process = Process.GetProcessById((int)pid);
                if (wanted.Contains(process.ProcessName))
                {
                    if (Win32.GetClientRect(hWnd, out var client))
                    {
                        var cw = client.Right - client.Left;
                        var ch = client.Bottom - client.Top;
                        var area = (long)cw * ch;
                        if (cw >= 200 && ch >= 200 && area > bestArea)
                        {
                            bestArea = area;
                            found = hWnd;
                        }
                    }
                }
            }
            catch (Exception e)
            {
                if (errored.Add((int)pid))
                {
                    Log.Warn($"读取进程名失败 pid={pid}: {e.Message}");
                }
            }

            return true;
        }, IntPtr.Zero);

        lock (GameWindowGate)
        {
            _cachedGameKey = key;
            _cachedGameHwnd = found;
            _cachedGameAtMs = now;
        }

        return found;
    }

    /// <summary>当前前台窗口属于哪个进程。诊断用：前台判定失败时把实际值打进日志，
    /// 免得只看"前台不是游戏进程"猜半天（2026-10-18 用户明明在游戏里却被判成不在）。</summary>
    public static string ForegroundProcessName() => ProcessNameOf(Win32.GetForegroundWindow());

    /// <summary>
    /// 前台窗口的进程名。**每 250ms 只查一次同一个 HWND**：
    /// Render 每 16ms、自动拾取快链每 5ms 都会调它，以前每次都 `new Process` + 开进程句柄，
    /// 每秒几十到两百次，纯属给 GC 和 CPU 找活干。
    /// </summary>
    public static string ProcessNameOf(IntPtr hWnd)
    {
        if (hWnd == IntPtr.Zero)
        {
            return "";
        }

        var now = Environment.TickCount64;

        if (hWnd == _lastFgHwnd && _lastFgName is not null && now - _lastFgAtMs < 250)
        {
            return _lastFgName;
        }

        var name = QueryProcessName(hWnd);
        _lastFgHwnd = hWnd;
        _lastFgName = name;
        _lastFgAtMs = now;
        return name;
    }

    private static string QueryProcessName(IntPtr hWnd)
    {
        Win32.GetWindowThreadProcessId(hWnd, out var pid);

        if (pid == 0)
        {
            return "";
        }

        // 优先 QueryFullProcessImageName：不建 Process 对象、不开托管句柄，几百微秒级。
        var handle = Win32.OpenProcess(Win32.PROCESS_QUERY_LIMITED_INFORMATION, false, pid);

        if (handle != IntPtr.Zero)
        {
            try
            {
                var buffer = new StringBuilder(1024);
                var size = buffer.Capacity;

                if (Win32.QueryFullProcessImageNameW(handle, 0, buffer, ref size) && size > 0)
                {
                    var path = buffer.ToString(0, Math.Min(size, buffer.Length)).TrimEnd('\0');
                    return Path.GetFileNameWithoutExtension(path);
                }
            }
            finally
            {
                Win32.CloseHandle(handle);
            }
        }

        // 打不开（受保护进程/权限不足）才退回 Process；失败也只 30 秒报一次，别刷日志。
        try
        {
            using var process = Process.GetProcessById((int)pid);
            return process.ProcessName;
        }
        catch (Exception e)
        {
            WarnNameOnce($"前台窗口进程名读取失败 pid={pid}: {e.Message}");
            return "";
        }
    }

    private static void WarnNameOnce(string message)
    {
        var now = Environment.TickCount64;

        if (now - Interlocked.Read(ref _lastNameWarnMs) < 30_000)
        {
            return;
        }

        Interlocked.Exchange(ref _lastNameWarnMs, now);
        Log.Warn(message);
    }

    public static bool IsGameForeground(IReadOnlyList<string> processNames)
    {
        var foreground = ProcessNameOf(Win32.GetForegroundWindow());

        if (foreground.Length == 0)
        {
            return false;
        }

        foreach (var name in processNames)
        {
            var clean = Path.GetFileNameWithoutExtension(name);

            if (!string.IsNullOrEmpty(clean) && string.Equals(clean, foreground, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>返回游戏窗口的**客户区**（即实际渲染画面，不含标题栏和边框）。
    /// 遮罩和 OCR 都要对准画面内容，用窗口矩形会把边框算进去，导致整层偏移。
    /// 最小化或异常极小窗口直接返回 null，避免采样/队伍识别读出越界裁剪框。</summary>
    public static (int x, int y, int w, int h)? RectOf(IntPtr hWnd)
    {
        if (hWnd == IntPtr.Zero || Win32.IsIconic(hWnd))
        {
            return null;
        }

        if (!Win32.GetClientRect(hWnd, out var client))
        {
            Log.Warn($"GetClientRect 失败 hWnd={hWnd}，GetLastWin32Error={Marshal.GetLastWin32Error()}");
            return null;
        }

        var topLeft = new Win32.POINT { X = client.Left, Y = client.Top };
        var bottomRight = new Win32.POINT { X = client.Right, Y = client.Bottom };

        if (!Win32.ClientToScreen(hWnd, ref topLeft) || !Win32.ClientToScreen(hWnd, ref bottomRight))
        {
            Log.Warn($"ClientToScreen 失败 hWnd={hWnd}，GetLastWin32Error={Marshal.GetLastWin32Error()}");
            return null;
        }

        var w = bottomRight.X - topLeft.X;
        var h = bottomRight.Y - topLeft.Y;
        if (w < 200 || h < 200 || topLeft.X <= -10000 || topLeft.Y <= -10000)
        {
            return null;
        }

        return (topLeft.X, topLeft.Y, w, h);
    }
}
