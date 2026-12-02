using System.Runtime.InteropServices;

namespace SkillTimer.Tools.KeyInject;

/// <summary>
/// 探针工具：向系统注入按键（keydown+keyup），用来验证键盘钩子链路。
/// 只用 F13-F24 这类在任何程序里都不响应、且物理键盘上基本不存在的键，
/// 避免把字符打进用户当前聚焦的窗口。
/// 用法：dotnet run -- 123:60 124:600:200  （vk:按住毫秒[:随后的间隔]）
/// </summary>
internal static class Program
{
    private const ushort INPUT_KEYBOARD = 1;
    private const uint KEYEVENTF_KEYUP = 0x0002;

    [StructLayout(LayoutKind.Sequential)]
    private struct KEYBDINPUT
    {
        public ushort wVk;
        public ushort wScan;
        public uint dwFlags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MOUSEINPUT
    {
        public int dx;
        public int dy;
        public uint mouseData;
        public uint dwFlags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    /// <summary>union 必须按 MOUSEINPUT 撑到 32 字节，否则 INPUT 是 32 而非 40，SendInput 直接 err=87。</summary>
    [StructLayout(LayoutKind.Explicit)]
    private struct INPUTUNION
    {
        [FieldOffset(0)] public KEYBDINPUT ki;
        [FieldOffset(0)] public MOUSEINPUT mi;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct INPUT
    {
        public uint type;
        public INPUTUNION u;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);

    private static int Main(string[] args)
    {
        if (args.Length == 0)
        {
            Console.Error.WriteLine("用法: KeyInject <vk:按住毫秒[:间隔]> ...");
            return 2;
        }

        var size = Marshal.SizeOf<INPUT>();
        if (size != 40)
        {
            Console.Error.WriteLine($"探针自检失败：sizeof(INPUT)={size}，期望 40。不注入，避免把「没收到键」误读成「钩子坏了」。");
            return 3;
        }

        Console.WriteLine($"注入开始 {DateTime.Now:HH:mm:ss.fff}，input 结构大小={size}");

        foreach (var raw in args)
        {
            var parts = raw.Split(':');
            var vk = ushort.Parse(parts[0]);
            var hold = parts.Length > 1 ? int.Parse(parts[1]) : 60;
            var gap = parts.Length > 2 ? int.Parse(parts[2]) : 250;

            Send(vk, false);
            Thread.Sleep(hold);
            Send(vk, true);
            Console.WriteLine($"  已注入 vk={vk} 按住={hold}ms 间隔={gap}ms @ {DateTime.Now:HH:mm:ss.fff}");
            Thread.Sleep(gap);
        }

        Console.WriteLine($"注入结束 {DateTime.Now:HH:mm:ss.fff}");
        return 0;
    }

    private static void Send(ushort vk, bool up)
    {
        var inputs = new INPUT[1];
        inputs[0].type = INPUT_KEYBOARD;
        inputs[0].u.ki.wVk = vk;
        inputs[0].u.ki.dwFlags = up ? KEYEVENTF_KEYUP : 0u;

        var sent = SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<INPUT>());
        if (sent != 1)
        {
            Console.Error.WriteLine($"SendInput 失败 vk={vk} up={up} 返回={sent} err={Marshal.GetLastWin32Error()}");
        }
    }
}
