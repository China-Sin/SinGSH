using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using SkillTimer;

// 托盘菜单截图探针：弹一次真菜单、按屏幕像素抓下来，顺带打印每行的实际坐标。
// 用法：MenuProbe.exe out.png [hover|submenu|auto]
//   hover   —— 选中第 2 行，检查悬停条是否铺满行宽
//   submenu —— 展开「更多」，检查子面板宽度是否和主菜单一致
//   auto    —— 展开「队伍自动检测」，检查带 ✓ 前缀的档位行

var outPath = Path.GetFullPath(args.Length > 0 ? args[0] : "menu.png");
var mode = args.Length > 1 ? args[1] : "";

var thread = new Thread(() => Run(outPath, mode));
thread.SetApartmentState(ApartmentState.STA);
thread.Start();
thread.Join();

static void Run(string outPath, string mode)
{
    var aware = SetProcessDpiAwarenessContext(-4);
    Console.WriteLine($"DPI 感知申请 结果={aware} 错误={Marshal.GetLastWin32Error()} 系统DPI={Native.GetDpiForSystem()} 屏幕={Screen.PrimaryScreen!.Bounds}");
    Application.EnableVisualStyles();
    Application.SetCompatibleTextRenderingDefault(false);
    using var tray = new TrayIcon();

    tray.SetHotkeys(new Dictionary<string, int> { ["teamScan"] = 0x7A });   // F11，跟用户当前配置一致
    tray.SetTeamAutoInterval(5);

    var menu = tray.Menu ?? throw new InvalidOperationException("菜单没建出来");

    menu.Show(new Point(240, 200));
    Pump(350);
    Console.WriteLine($"进程DPI={menu.DeviceDpi} 系统DPI={GetDpiForSystem()} 主屏={Screen.PrimaryScreen!.Bounds} 菜单位置={menu.Bounds}");

    ToolStripDropDown? submenu = null;

    if (mode == "hover" && menu.Items.Count > 1)
    {
        menu.Items[1].Select();
    }
    else if (mode == "submenu")
    {
        var more = menu.Items.OfType<ToolStripMenuItem>().First(i => i.Text == "更多");
        more.ShowDropDown();
        submenu = more.DropDown;
    }
    else if (mode == "auto")
    {
        var auto = menu.Items.OfType<ToolStripMenuItem>().First(i => i.Text == "队伍自动检测");
        auto.ShowDropDown();
        submenu = auto.DropDown;
    }
    else if (mode == "pick")
    {
        tray.SetAutoPick(false, false);
        var pick = menu.Items.OfType<ToolStripMenuItem>().First(i => i.Text == "自动拾取");
        pick.ShowDropDown();
        submenu = pick.DropDown;
    }
    else if (mode == "team")
    {
        var team = menu.Items.OfType<ToolStripMenuItem>().First(i => i.Text == "修改队伍信息");
        team.ShowDropDown();
        submenu = team.DropDown;
    }
    else if (mode == "repeat")
    {
        Console.WriteLine($"第一次 尺寸={menu.Width}x{menu.Height}");
        Dump(menu);
        menu.Close();
        Pump(150);

        tray.SetHotkeys(new Dictionary<string, int> { ["teamScan"] = 0x08 });   // Backspace：最长的键名
        menu.Show(new Point(240, 200));
        Pump(250);
        Console.WriteLine($"第二次（改长键名）尺寸={menu.Width}x{menu.Height}");
        Dump(menu);
        menu.Close();
        Pump(150);

        tray.SetHotkeys(new Dictionary<string, int> { ["teamScan"] = 0x7A });
        menu.Show(new Point(240, 200));
        Pump(250);
        Console.WriteLine($"第三次（改回 F11）尺寸={menu.Width}x{menu.Height}");

        var more3 = menu.Items.OfType<ToolStripMenuItem>().First(i => i.Text == "更多");
        more3.ShowDropDown();
        Pump(200);
        submenu = more3.DropDown;
        Console.WriteLine($"第三次「更多」子面板尺寸={more3.DropDown.Width}x{more3.DropDown.Height} 主={menu.Bounds} 子={more3.DropDown.Bounds}");
    }
    else if (mode == "long")
    {
        tray.SetHotkeys(new Dictionary<string, int> { ["teamScan"] = 0x08 });   // Backspace
        menu.Close();
        Pump(120);
        menu.Show(new Point(240, 200));
        Pump(250);
        Console.WriteLine($"长键名尺寸={menu.Width}x{menu.Height}");
    }
    else if (mode == "interval")
    {
        tray.SetTeamAutoInterval(10);
        menu.Close();
        Pump(120);
        menu.Show(new Point(240, 200));
        Pump(200);
        var auto2 = menu.Items.OfType<ToolStripMenuItem>().First(i => i.Text == "队伍自动检测");
        auto2.ShowDropDown();
        submenu = auto2.DropDown;
    }

    Pump(350);
    Dump(menu);

    var bounds = menu.Bounds;

    if (submenu is { Visible: true })
    {
        Dump(submenu);
        bounds = Rectangle.Union(bounds, submenu.Bounds);
    }

    using var shot = new Bitmap(bounds.Width, bounds.Height);
    using (var g = Graphics.FromImage(shot))
    {
        g.CopyFromScreen(bounds.Location, Point.Empty, bounds.Size);
    }

    shot.Save(outPath, ImageFormat.Png);
    Console.WriteLine($"菜单 DPI={menu.DeviceDpi} 尺寸={menu.Width}x{menu.Height} 位置={menu.Bounds} 截图={outPath}");

    submenu?.Close();
    menu.Close();
    Pump(100);
}

static void Dump(ToolStrip strip)
{
    Console.WriteLine($"--- {strip.GetType().Name} {strip.Width}x{strip.Height} Padding={strip.Padding} ---");

    foreach (ToolStripItem item in strip.Items)
    {
        Console.WriteLine($"  {item.Text,-14} 行={item.Bounds} 宽={item.Width} 高={item.Height} 首选={item.GetPreferredSize(Size.Empty)}");
    }
}

static int GetDpiForSystem() => Native.GetDpiForSystem();

static void Pump(int ms)
{
    var until = Environment.TickCount64 + ms;

    while (Environment.TickCount64 < until)
    {
        Application.DoEvents();
        Thread.Sleep(10);
    }
}

static bool SetProcessDpiAwarenessContext(int value)
{
    try
    {
        if (Native.SetProcessDpiAwarenessContextNative((IntPtr)value))
        {
            return true;
        }

        var err = Marshal.GetLastWin32Error();

        if (Native.SetProcessDPIAware())
        {
            Console.WriteLine($"按上下文申请失败（err={err}），退回 SetProcessDPIAware");
            return true;
        }

        Console.WriteLine($"两种 DPI 感知申请都失败（err={err}）");
    }
    catch (Exception e)
    {
        Console.WriteLine("DPI 感知申请异常：" + e.Message);
    }

    return false;
}

internal static class Native
{
    [DllImport("user32.dll", EntryPoint = "SetProcessDpiAwarenessContext", SetLastError = true)]
    internal static extern bool SetProcessDpiAwarenessContextNative(IntPtr value);

    [DllImport("user32.dll", SetLastError = true)]
    internal static extern bool SetProcessDPIAware();

    [DllImport("user32.dll")]
    internal static extern int GetDpiForSystem();
}
