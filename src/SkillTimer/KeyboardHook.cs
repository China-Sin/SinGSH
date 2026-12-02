using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Threading;
using SkillTimer.Core;

namespace SkillTimer;

/// <summary>
/// 低级键盘钩子。独立线程 + 自己的消息循环，回调只做「打时间戳 + 入队」，
/// 这样 UI 卡顿也不会让按键时间漂移（BGI 的 issue #2824 就是短按漏检）。
/// </summary>
internal sealed class KeyboardHook : IDisposable
{
    private readonly BlockingCollection<RawKey> _queue = new(8192);
    private readonly MonoClock _clock = new();
    private readonly Win32.LowLevelKeyboardProc _proc;
    private Thread? _thread;
    private uint _threadId;
    private IntPtr _hhk = IntPtr.Zero;
    private long _droppedKeys;

    /// <summary>钩子线程自己的重装消息（WM_APP + 1）。</summary>
    private const uint WmReinstall = 0x8000 + 1;

    public KeyboardHook()
    {
        _proc = Callback;
    }

    public BlockingCollection<RawKey> Queue => _queue;

    public bool Installed => Volatile.Read(ref _hhk) != IntPtr.Zero;

    /// <summary>线程还活着、句柄还在。系统静默摘钩时句柄仍非 0，所以外部还要定期重装。</summary>
    public bool Healthy => Volatile.Read(ref _hhk) != IntPtr.Zero && _thread is { IsAlive: true };

    /// <summary>队列满或回调异常时丢掉的按键数。丢一个 keyup 就会让某个键永久停在"按下"。</summary>
    public long DroppedKeys => Interlocked.Read(ref _droppedKeys);

    public event Action<string>? InstallFailed;

    public void Start()
    {
        _thread = new Thread(Loop) { IsBackground = true, Name = "SkillTimer-Hook" };
        _thread.SetApartmentState(ApartmentState.STA);
        _thread.Start();

        var spin = SpinWait.SpinUntil(() => Volatile.Read(ref _hhk) != IntPtr.Zero || _thread is { IsAlive: false }, 3000);
        if (!spin || Volatile.Read(ref _hhk) == IntPtr.Zero)
        {
            InstallFailed?.Invoke("键盘钩子未能在 3 秒内装上");
        }
    }

    /// <summary>
    /// 请钩子线程把钩子重装一次。低级钩子被系统按 LowLevelHooksTimeout 摘掉后，
    /// UnhookWindowsHookEx/句柄都还是"正常"的，只能靠定期重装续命。
    /// </summary>
    public void RequestReinstall()
    {
        var id = _threadId;

        if (id != 0)
        {
            PostThreadMessageW(id, WmReinstall, IntPtr.Zero, IntPtr.Zero);
        }
    }

    private void Loop()
    {
        _threadId = GetCurrentThreadId();
        Volatile.Write(ref _hhk, Win32.SetWindowsHookExW(Win32.WH_KEYBOARD_LL, _proc, Win32.GetModuleHandleW(null), 0));

        if (Volatile.Read(ref _hhk) == IntPtr.Zero)
        {
            InstallFailed?.Invoke($"SetWindowsHookExW 失败，GetLastWin32Error={Marshal.GetLastWin32Error()}");
            return;
        }

        while (GetMessageW(out var msg, IntPtr.Zero, 0, 0) > 0)
        {
            if (msg.message == WmReinstall)
            {
                Reinstall();
                continue;
            }

            TranslateMessage(ref msg);
            DispatchMessageW(ref msg);
        }
    }

    private void Reinstall()
    {
        var old = Volatile.Read(ref _hhk);

        if (old != IntPtr.Zero)
        {
            Win32.UnhookWindowsHookEx(old);
            Volatile.Write(ref _hhk, IntPtr.Zero);
        }

        var next = Win32.SetWindowsHookExW(Win32.WH_KEYBOARD_LL, _proc, Win32.GetModuleHandleW(null), 0);

        if (next == IntPtr.Zero)
        {
            Log.Fail($"键盘钩子重装失败，GetLastWin32Error={Marshal.GetLastWin32Error()}");
            return;
        }

        Volatile.Write(ref _hhk, next);
    }

    private IntPtr Callback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0)
        {
            // **回调里绝不抛异常、也绝不写日志**：异常越过托管边界会直接终止进程，
            // 写文件会把回调拖过 LowLevelHooksTimeout（系统随后静默摘钩）。只做入队和计数。
            try
            {
                var nowMs = _clock.NowMs;
                var info = Marshal.PtrToStructure<Win32.KBDLLHOOKSTRUCT>(lParam);
                var code = (int)wParam;
                var down = code is Win32.WM_KEYDOWN or Win32.WM_SYSKEYDOWN;
                var up = code is Win32.WM_KEYUP or Win32.WM_SYSKEYUP;

                if (down || up)
                {
                    var injected = (info.flags & Win32.LLKHF_INJECTED) != 0;

                    if (!_queue.TryAdd(new RawKey(
                        (int)info.vkCode,
                        down,
                        nowMs,
                        injected,
                        Alt: (Win32.GetAsyncKeyState(0x12) & 0x8000) != 0,
                        Ctrl: (Win32.GetAsyncKeyState(0x11) & 0x8000) != 0,
                        Shift: (Win32.GetAsyncKeyState(0x10) & 0x8000) != 0)))
                    {
                        Interlocked.Increment(ref _droppedKeys);
                    }
                }
            }
            catch
            {
                Interlocked.Increment(ref _droppedKeys);
            }
        }

        return Win32.CallNextHookEx(Volatile.Read(ref _hhk), nCode, wParam, lParam);
    }

    public void Dispose()
    {
        var hhk = Volatile.Read(ref _hhk);

        if (hhk != IntPtr.Zero)
        {
            Win32.UnhookWindowsHookEx(hhk);
            Volatile.Write(ref _hhk, IntPtr.Zero);
        }

        if (_threadId != 0)
        {
            PostThreadMessageW(_threadId, 0x0012, IntPtr.Zero, IntPtr.Zero);
        }

        _queue.CompleteAdding();
    }

    [DllImport("user32.dll")]
    private static extern int GetMessageW(out MSG lpMsg, IntPtr hWnd, uint wMsgFilterMin, uint wMsgFilterMax);

    [DllImport("user32.dll")]
    private static extern bool TranslateMessage(ref MSG lpMsg);

    [DllImport("user32.dll")]
    private static extern IntPtr DispatchMessageW(ref MSG lpMsg);

    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();

    [DllImport("user32.dll")]
    private static extern bool PostThreadMessageW(uint idThread, uint msg, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    private struct MSG
    {
        public IntPtr hwnd;
        public uint message;
        public IntPtr wParam;
        public IntPtr lParam;
        public uint time;
        public int ptX;
        public int ptY;
    }
}
