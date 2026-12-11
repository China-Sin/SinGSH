using System.Runtime.InteropServices;
using System.Text;

namespace SkillTimer;

internal static class Win32
{
    public const int WH_KEYBOARD_LL = 13;
    public const int WM_KEYDOWN = 0x0100;
    public const int WM_KEYUP = 0x0101;
    public const int WM_SYSKEYDOWN = 0x0104;
    public const int WM_SYSKEYUP = 0x0105;

    public const int GWL_EXSTYLE = -20;
    public const int WS_EX_TRANSPARENT = 0x00000020;
    public const int WS_EX_LAYERED = 0x00080000;
    public const int WS_EX_TOOLWINDOW = 0x00000080;
    public const int WS_EX_NOACTIVATE = 0x08000000;

    public static readonly IntPtr HWND_TOPMOST = new(-1);
    public static readonly IntPtr HWND_NOTOPMOST = new(-2);
    public const uint SWP_NOSIZE = 0x0001;
    public const uint SWP_NOMOVE = 0x0002;
    public const uint SWP_NOACTIVATE = 0x0010;
    public const int QUNS_RUNNING_D3D_FULL_SCREEN = 3;

    public const uint LLKHF_INJECTED = 0x10;
    public const uint LLKHF_DOWN_TRANSITION = 0x20;

    public const int SM_CXSCREEN = 0;
    public const int SM_CYSCREEN = 1;
    public const int ENUM_CURRENT_SETTINGS = -1;

    public delegate IntPtr LowLevelKeyboardProc(int nCode, IntPtr wParam, IntPtr lParam);

    public delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern IntPtr SetWindowsHookExW(int idHook, LowLevelKeyboardProc lpfn, IntPtr hMod, uint dwThreadId);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool UnhookWindowsHookEx(IntPtr hhk);

    [DllImport("user32.dll")]
    public static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    public static extern IntPtr GetModuleHandleW(string? lpModuleName);

    [DllImport("user32.dll")]
    public static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    public static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);

    [DllImport("user32.dll")]
    public static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

    [DllImport("user32.dll")]
    public static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32.dll")]
    public static extern bool IsWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    public static extern bool IsIconic(IntPtr hWnd);

    public const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;

    [DllImport("kernel32.dll", SetLastError = true)]
    public static extern IntPtr OpenProcess(uint dwDesiredAccess, bool bInheritHandle, uint dwProcessId);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool CloseHandle(IntPtr hObject);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool QueryFullProcessImageNameW(IntPtr hProcess, uint dwFlags, StringBuilder lpExeName, ref int lpdwSize);

    [DllImport("user32.dll")]
    public static extern int GetWindowTextLengthW(IntPtr hWnd);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    public static extern int GetWindowTextW(IntPtr hWnd, char[] lpString, int nMaxCount);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool GetClientRect(IntPtr hWnd, out RECT lpRect);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool ClientToScreen(IntPtr hWnd, ref POINT lpPoint);

    [DllImport("user32.dll")]
    public static extern short GetAsyncKeyState(int vKey);

    [StructLayout(LayoutKind.Sequential)]
    public struct POINT
    {
        public int X;
        public int Y;
    }

    [DllImport("user32.dll", SetLastError = true)]
    public static extern IntPtr SetWindowLongPtrW(IntPtr hWnd, int nIndex, IntPtr dwNewLong);

    [DllImport("user32.dll")]
    public static extern IntPtr GetWindowLongPtrW(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy, uint uFlags);

    [DllImport("shell32.dll")]
    public static extern int SHQueryUserNotificationState(out int pquns);

    [StructLayout(LayoutKind.Sequential)]
    public struct KBDLLHOOKSTRUCT
    {
        public uint vkCode;
        public uint scanCode;
        public uint flags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [DllImport("user32.dll")]
    public static extern int GetSystemMetrics(int nIndex);

    [DllImport("user32.dll")]
    public static extern uint GetDpiForSystem();

    /// <summary>窗口所在屏的 DPI。混合 DPI 多屏时用它刷新比例，别拿开机那一屏用到底。</summary>
    [DllImport("user32.dll")]
    public static extern uint GetDpiForWindow(IntPtr hWnd);

    /// <summary>伪句柄常量：-4 = PerMonitorV2。必须在创建任何窗口之前申请。</summary>
    public static readonly IntPtr DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2 = new(-4);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool SetProcessDpiAwarenessContext(IntPtr value);

    /// <summary>0=UNAWARE 1=SYSTEM 2=PER_MONITOR。未感知时 Win32 坐标会被按比例缩小。</summary>
    [DllImport("shcore.dll")]
    public static extern int GetProcessDpiAwareness(IntPtr hToken, out int awareness);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    public static extern bool EnumDisplaySettingsW(string? deviceName, int modeNum, ref DEVMODEW devMode);

    /// <summary>只用到分辨率那几个字段；dmSize 打出来能当场看出结构体有没有排错（正常 156~220）。</summary>
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct DEVMODEW
    {        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string dmDeviceName;

        public ushort dmSpecVersion;
        public ushort dmDriverVersion;
        public ushort dmSize;
        public ushort dmDriverExtra;
        public uint dmFields;
        public int dmPositionX;
        public int dmPositionY;
        public uint dmDisplayOrientation;
        public uint dmDisplayFixedOutput;
        public short dmColor;
        public short dmDuplex;
        public short dmYResolution;
        public short dmTTOption;
        public short dmCollate;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string dmFormName;

        public ushort dmLogPixels;
        public uint dmBitsPerPel;
        public uint dmPelsWidth;
        public uint dmPelsHeight;
        public uint dmDisplayFlags;
        public uint dmDisplayFrequency;
        public uint dmICMMethod;
        public uint dmICMIntent;
        public uint dmMediaType;
        public uint dmDitherType;
        public uint dmReserved1;
        public uint dmReserved2;
        public uint dmPanningWidth;
        public uint dmPanningHeight;
    }

    public const uint INPUT_MOUSE = 0;
    public const uint INPUT_KEYBOARD = 1;
    public const uint MOUSEEVENTF_LEFTDOWN = 0x0002;
    public const uint MOUSEEVENTF_LEFTUP = 0x0004;
    public const uint KEYEVENTF_KEYUP = 0x0002;
    public const uint KEYEVENTF_SCANCODE = 0x0008;

    [StructLayout(LayoutKind.Sequential)]
    public struct KEYBDINPUT
    {
        public ushort wVk;
        public ushort wScan;
        public uint dwFlags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct MOUSEINPUT
    {
        public int dx;
        public int dy;
        public uint mouseData;
        public uint dwFlags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    /// <summary>union 按 MOUSEINPUT/KEYBDINPUT 撑到 32 字节，INPUT 才是 40；否则 SendInput 返回 err=87。</summary>
    [StructLayout(LayoutKind.Explicit)]
    public struct INPUTUNION
    {
        [FieldOffset(0)] public KEYBDINPUT ki;
        [FieldOffset(0)] public MOUSEINPUT mi;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct INPUT
    {
        public uint type;
        public INPUTUNION u;
    }

    [DllImport("user32.dll", SetLastError = true)]
    public static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);

    [DllImport("user32.dll")]
    public static extern bool SetCursorPos(int x, int y);

    /// <summary>
    /// 把鼠标移到 (x,y) 并左键单击一次。调用方负责确认前台是游戏（且应在后台线程调用）。
    /// 移动后留 18ms、按下与抬起间隔 30ms，避免 Unity（原神）在单帧内吞掉 0ms 瞬发点击。
    /// </summary>
    public static bool ClickLeftAt(int x, int y)
    {
        var inputSize = Marshal.SizeOf<INPUT>();

        if (inputSize != 40)
        {
            Log.Warn($"鼠标注入自检失败：sizeof(INPUT)={inputSize}，期望 40");
            return false;
        }

        if (!SetCursorPos(x, y))
        {
            Log.Warn($"SetCursorPos({x},{y}) 失败，GetLastWin32Error={Marshal.GetLastWin32Error()}");
            return false;
        }

        // 让游戏至少有一帧（60fps ≈ 16.7ms）处理光标位置与按钮 Hover 状态
        Thread.Sleep(18);

        var down = new INPUT[1];
        down[0].type = INPUT_MOUSE;
        down[0].u.mi.dwFlags = MOUSEEVENTF_LEFTDOWN;

        if (SendInput(1, down, inputSize) != 1)
        {
            Log.Warn($"鼠标按下注入失败：GetLastWin32Error={Marshal.GetLastWin32Error()}");
            return false;
        }

        Thread.Sleep(30);

        var up = new INPUT[1];
        up[0].type = INPUT_MOUSE;
        up[0].u.mi.dwFlags = MOUSEEVENTF_LEFTUP;

        if (SendInput(1, up, inputSize) != 1)
        {
            Log.Warn($"鼠标抬起注入失败：GetLastWin32Error={Marshal.GetLastWin32Error()}");
            return false;
        }

        return true;
    }

    [DllImport("user32.dll")]
    private static extern uint MapVirtualKey(uint uCode, uint uMapType);

    [DllImport("winmm.dll")]
    public static extern uint timeBeginPeriod(uint uPeriod);

    [DllImport("winmm.dll")]
    public static extern uint timeEndPeriod(uint uPeriod);

    /// <summary>
    /// 用**扫描码**按下交互键（F）；抬起由调用方稍后调 <see cref="SendScanCodeUp"/> 补上。
    /// 拆成两半是为了让主循环不用 Sleep 等按键保持：游戏收到的按住时长不变，扫描不被堵住。
    /// 有些游戏/场景对只带 wVk、wScan=0 的注入不认（提示一直在、F 按了没反应），扫描码兼容性更好。
    /// </summary>
    public static bool SendScanCodeDown(ushort vk) => SendScanCode(vk, up: false);

    /// <summary>抬起由 <see cref="SendScanCodeDown"/> 按下的键；必须成对调用。</summary>
    public static bool SendScanCodeUp(ushort vk) => SendScanCode(vk, up: true);

    private static bool SendScanCode(ushort vk, bool up)
    {
        if (Marshal.SizeOf<INPUT>() != 40)
        {
            Log.Warn($"按键注入自检失败：sizeof(INPUT)={Marshal.SizeOf<INPUT>()}，期望 40");
            return false;
        }

        var scan = (ushort)MapVirtualKey(vk, 0);
        var input = new INPUT { type = INPUT_KEYBOARD };

        if (scan == 0)
        {
            input.u.ki.wVk = vk;
        }
        else
        {
            input.u.ki.wScan = scan;
            input.u.ki.dwFlags = KEYEVENTF_SCANCODE;
        }

        if (up)
        {
            input.u.ki.dwFlags |= KEYEVENTF_KEYUP;
        }

        var sent = SendInput(1, [input], Marshal.SizeOf<INPUT>());

        if (sent != 1)
        {
            Log.Warn($"按键{(up ? "抬起" : "按下")}注入失败 vk=0x{vk:X2} scan=0x{scan:X2}："
                     + $"SendInput={sent}，GetLastWin32Error={Marshal.GetLastWin32Error()}");
            return false;
        }

        return true;
    }
}
