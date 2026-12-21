using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Threading;
using SinGSH.Core;
using Drawing = System.Drawing;
using Drawing2D = System.Drawing.Imaging;

namespace SinGSH;

internal static class Program
{

    internal const string ActivateEventName = @"Local\SinGSH.ActivateHub";

    [STAThread]
    private static int Main(string[] args)
    {
        // 探针命令（--scan-prompt / --fkey-file 等）的中文输出在默认控制台代码页下会乱码。
        try
        {
            Console.OutputEncoding = System.Text.Encoding.UTF8;
        }
        catch
        {
            // 没有控制台（WinExe 双击）时设置编码会抛，忽略即可
        }

        // 第一件事就是声明 DPI 感知，必须排在任何窗口和任何抓屏之前（详见 EnablePerMonitorDpi 的注释）
        var dpiMode = EnablePerMonitorDpi(args);

        // --icon-file a.png;b.png：拿桌面截图跑同一份判据。纯离线自检 —— 不开日志（常驻实例正在独占写）、
        // 不占单实例锁、不装钩子，这样用户打着游戏也能随时跑一次
        var iconFiles = ReadArg(args, "--icon-file");

        if (iconFiles is not null)
        {
            foreach (var path in iconFiles.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                Console.WriteLine(IconSampler.MeasureFile(path, 0.02));
            }

            return 0;
        }

        // --dump-box out.png：把运行时算出来的采样框画到一张真实抓屏上存盘。
        // 和 --icon-file 一样不占单实例锁、不开日志，游戏开着、常驻实例跑着也能随时来一次
        var dumpBox = ReadArg(args, "--dump-box");

        if (dumpBox is not null)
        {
            var names = new RootConfig().Settings.GameProcesses;
            var rect = GameWindow.RectOf(GameWindow.FindByProcess(names));

            Console.WriteLine($"构建 {AppVersion.Text} DPI 申请={dpiMode} 实际生效={DpiAwareness()} 系统DPI={Win32.GetDpiForSystem()} "
                              + $"桌面(本进程看到)={Win32.GetSystemMetrics(Win32.SM_CXSCREEN)}x{Win32.GetSystemMetrics(Win32.SM_CYSCREEN)} "
                              + $"真实={PhysicalDesktop()}");

            Console.WriteLine(rect is null
                ? $"没找到原神窗口（进程名 {string.Join(",", names)}），先开游戏再跑"
                : IconSampler.DumpBox(Path.GetFullPath(dumpBox), rect.Value.x, rect.Value.y, rect.Value.w, rect.Value.h));

            return 0;
        }

        // --team-box out.png：把队伍栏那四条**真正喂给 OCR 的**条带画在实时抓屏上存盘。
        // 识别忽好忽坏时先看这一张图，比翻十页日志快 —— 框偏几个像素 OCR 就从「七七」变成「址」
        var teamBox = ReadArg(args, "--team-box");

        if (teamBox is not null)
        {
            var names = new RootConfig().Settings.GameProcesses;
            var rect = GameWindow.RectOf(GameWindow.FindByProcess(names));

            Console.WriteLine(rect is null
                ? $"没找到原神窗口（进程名 {string.Join(",", names)}），先开游戏再跑"
                : PartyScanner.DumpStrips(Path.GetFullPath(teamBox), rect.Value.x, rect.Value.y, rect.Value.w, rect.Value.h));

            return 0;
        }

        // --scan-team：真的跑一次 OCR，把四行读到什么、匹配成谁直接打到控制台。
        // 和 --team-box 是一对：那个看"框压在哪"，这个看"框里读出了什么"，
        // 都不占单实例锁、不开日志，打游戏时也能随时自查（2026-10-18 调队伍栏识别时加的）。
        if (args.Contains("--scan-team"))
        {
            var names = new RootConfig().Settings.GameProcesses;
            var rect = GameWindow.RectOf(GameWindow.FindByProcess(names));

            if (rect is null)
            {
                Console.WriteLine($"没找到原神窗口（进程名 {string.Join(",", names)}），先开游戏再跑");
                return 1;
            }

            var (rx, ry, rw, rh) = rect.Value;
            var cfg = ConfigLoader.Load(Path.Combine(AppContext.BaseDirectory, "characters.json")).Config;

            var result = PartyScanner.Scan(cfg, rx, ry, rw, rh).GetAwaiter().GetResult();

            if (result.Rows.Count == 0)
            {
                Console.WriteLine("一行都没读到（OCR 不可用或抓屏失败）：" + PartyScanner.UnavailableReason);
                return 1;
            }

            foreach (var row in result.Rows)
            {
                Console.WriteLine($"{row.Slot} 号位 {row.Where} 原样=[{row.Raw}] 规整后=[{row.Match.Cleaned}] → "
                    + (row.Match.Name is null ? $"认不出（{row.Match.Reason}）" : $"{row.Match.Name}（{row.Match.Reason}）"));
            }

            return 0;
        }

        // --scan-prompt 截图.png：拿一张现成截图跑**上线同一份**提示识别 + 黑白名单判定，
        // 不占单实例锁、不开日志，游戏/常驻实例开着也能随时跑。
        if (ReadArg(args, "--scan-prompt") is { } promptImage)
        {
            var cfgPath = ReadArg(args, "--config") ?? Path.Combine(AppContext.BaseDirectory, "characters.json");
            var cfg = ConfigLoader.Load(cfgPath).Config;

            using var full = new Drawing.Bitmap(Path.GetFullPath(promptImage));
            var (px, py, pw, ph) = PromptScanner.RegionOf(0, 0, full.Width, full.Height);
            using var crop = full.Clone(new Drawing.Rectangle(px, py, pw, ph), Drawing2D.PixelFormat.Format32bppArgb);
            var bits = crop.LockBits(new Drawing.Rectangle(0, 0, pw, ph), Drawing2D.ImageLockMode.ReadOnly,
                Drawing2D.PixelFormat.Format32bppArgb);

            byte[] pixels;
            int stride;

            try
            {
                stride = Math.Abs(bits.Stride);
                pixels = new byte[stride * ph];
                Marshal.Copy(bits.Scan0, pixels, 0, pixels.Length);
            }
            finally
            {
                crop.UnlockBits(bits);
            }

            // 默认按测试模式（三遍画法都跑、保留所有行）；--strict 走**上线正常模式**的过滤/判定。
            var watch = System.Diagnostics.Stopwatch.StartNew();
            var result = PromptScanner.ScanPixels(pixels, stride, pw, ph, !args.Contains("--strict"),
                cfg.Settings.AutoPickWhitelist, cfg.Settings.AutoPickBlacklist,
                fullRegionAllowed: null, windowHeight: full.Height,
                fMatchThreshold: cfg.Settings.AutoPickFMatchThreshold).GetAwaiter().GetResult();
            watch.Stop();

            Console.WriteLine($"截图 {full.Width}x{full.Height} ⇒ 扫描区 {px},{py} {pw}x{ph}；"
                              + $"白名单 {cfg.Settings.AutoPickWhitelist.Count} 条、黑名单 {cfg.Settings.AutoPickBlacklist.Count} 条；"
                              + $"耗时 {watch.ElapsedMilliseconds}ms（Win {result.WinMs}ms / PP {result.PpMs}ms）；键帽 {PromptScanner.KeycapDebug}");

            foreach (var line in result.Lines)
            {
                Console.WriteLine($"  [{line.Variant}] @({line.X},{line.Y}) 原文=[{line.Text}] PP=[{line.PpText}]");
            }

            Console.WriteLine(result.Error is not null
                ? "错误：" + result.Error
                : result.Hit is null ? "没有命中（不会按 F）" : $"命中「{result.Hit}」→ 会按 F");

            return 0;
        }

        // --fkey-file 截图.png [--window-height 2160]：离线看 F 键模板匹配到哪、分数多少，
        // 并把框画到同目录 .fkey.png。换分辨率/UI 缩放后先用它验模板。
        if (ReadArg(args, "--fkey-file") is { } fkeyImage)
        {
            var windowHeight = int.TryParse(ReadArg(args, "--window-height"), out var wh)
                ? wh
                : TemplateKeycap.BaseWindowHeight;

            Console.WriteLine(PromptScanner.ProbeFKey(Path.GetFullPath(fkeyImage), windowHeight));
            return 0;
        }

        // 重复启动时直接发信号唤起已有实例的「时序助手」窗口，不再只弹“已在运行”提示框
        using var singleInstance = new Mutex(initiallyOwned: true, @"Local\SinGSH.SingleInstance", out var ownsMutex);
        if (!ownsMutex)
        {
            for (var attempt = 0; attempt < 2; attempt++)
            {
                if (EventWaitHandle.TryOpenExisting(ActivateEventName, out var activateEvent))
                {
                    using (activateEvent)
                    {
                        activateEvent.Set();
                    }

                    return 0;
                }

                if (attempt == 0)
                {
                    Thread.Sleep(250);
                }
            }

            // 兼容旧版常驻进程：找不到唤起事件时回退到提示框
            MessageBox.Show(
                "时序 已经在运行了。\n\n托盘图标在右下角（可能折叠在 ^ 隐藏图标里）；要退出旧的，右键托盘图标选「退出」。",
                "时序", MessageBoxButton.OK, MessageBoxImage.Information);
            return 4;
        }

        var appDir = AppContext.BaseDirectory;
        var dataDir = SplitStorage.ResolveDataDirectory(appDir);
        Log.Open(Path.Combine(dataDir, "logs"));
        // 每次开工先把版本打进日志：真机出问题第一件要确认的就是「这次跑的到底是哪一版」
        Log.Info($"构建 {AppVersion.Text}");
        Log.Info($"DPI 申请={dpiMode} 实际生效={DpiAwareness()} 系统DPI={Win32.GetDpiForSystem()} "
                 + $"本进程桌面={Win32.GetSystemMetrics(Win32.SM_CXSCREEN)}x{Win32.GetSystemMetrics(Win32.SM_CYSCREEN)} 真实={PhysicalDesktop()}");

        // 「自己关闭」取证埋点（2026-10 真机两次静默消失：日志无退出行、系统无崩溃事件、无转储）。
        // 非 UI 线程未处理异常 / 任务未观察异常 / 电源与会话事件各留一行；下次再消失时，
        // 看这几行哪条在、哪条缺，就能区分「崩了 / 睡眠关机 / 被外部结束」。
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            Log.Fail($"未处理异常（终止={e.IsTerminating}）：{e.ExceptionObject}");
            Log.Close();
        };
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            Log.Warn($"任务未观察异常（已吞）：{e.Exception}");
            e.SetObserved();
        };
        Microsoft.Win32.SystemEvents.PowerModeChanged += (_, e) => Log.Info($"电源事件：{e.Mode}");
        Microsoft.Win32.SystemEvents.SessionEnding += (_, e) => Log.Info($"会话即将结束：{e.Reason}");
        // 正常退出/部分托管终止会走这里；被 TerminateProcess 强杀不会 —— 有无此行是又一条区分证据
        AppDomain.CurrentDomain.ProcessExit += (_, _) => Log.Info("==== ProcessExit：进程即将终止 ====");

        var configPath = ReadArg(args, "--config") ?? Path.Combine(appDir, "characters.json");
        Log.Info($"配置 {configPath}");

        ConfigLoadResult loaded;
        try
        {
            SplitStorage.EnsureInitialized(configPath);
            loaded = ConfigLoader.Load(configPath);
        }
        catch (Exception e)
        {
            // 不只接 ConfigException：手改坏结构（某一段写成 null）会在 Loader 里抛 NRE，
            // 以前会一路冒到未处理异常，用户看到的是"闪退 + 日志里一行堆栈"。
            Log.Fail(e is ConfigException ? e.Message : $"读取配置失败（{e.GetType().Name}）：{e.Message}");
            Log.Close();
            return 2;
        }

        foreach (var warning in loaded.Warnings)
        {
            Log.Warn(warning);
        }

        Log.Info($"槽位 {string.Join(" / ", loaded.Config.Slots.Select(s => $"{s.Slot}={s.Character}"))}");

        var app = new Application();

        // UI 线程未处理异常：WPF 默认弹崩溃框或直接死，都不留日志。这里记下堆栈再体面退出，
        // 主流程的「==== 退出 code=6 ====」会跟着落盘，崩没崩一眼可辨。
        app.DispatcherUnhandledException += (_, e) =>
        {
            Log.Fail($"UI 线程未处理异常（已接住，退出留证）：{e.Exception}");
            e.Handled = true;
            app.Shutdown(6);
        };

        // 主题只作用于设置窗；装不上就退回系统样式并打一条 warning，绝不因为"换皮失败"把程序弄崩
        Theme.Apply(app, loaded.Config.Settings.UiTheme);
        Log.Info(Theme.Describe());
        Log.Info(PpOcr.Describe());
        _ = Task.Run(PpOcr.WarmUp);

        var host = new Host(app, loaded.Config, configPath)
        {
            ProbePath = ReadArg(args, "--icon-probe"),
        };

        var code = host.Run();
        Log.Info($"==== 退出 code={code} ====");
        Log.Close();
        return code;
    }

    /// <summary>
    /// 未感知 DPI 的进程会被整机虚拟化：150% 缩放下抓屏只拿到 2560x1440 的缩小图，
    /// 菱形槽位的中心只剩 4~5 像素，青/黄/灰的颜色被插值洗平 —— 实测段数签名只能读到「无↔灰」，
    /// 冷却数字同理读不准。这里在任何窗口和任何抓屏之前申请 PerMonitorV2，让采样拿到物理分辨率。
    /// 遮罩位置不变：布局本来就按 ToDip(窗口物理像素) 算，DIP→物理的 1.5 倍缩放和原来 DWM 的
    /// 整屏拉伸是同一个结果，只是不再发虚。万一有异常，用 --dpi-unaware 启动即可退回旧行为。
    /// </summary>
    private static string EnablePerMonitorDpi(string[] args)
    {
        if (args.Contains("--dpi-unaware"))
        {
            return "跳过（--dpi-unaware）";
        }

        try
        {
            if (Win32.SetProcessDpiAwarenessContext(Win32.DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2))
            {
                return "PER_MONITOR_AWARE_V2";
            }

            // 调用失败最常见的原因是清单里已经声明过，或窗口已经建了 —— 这两种都不该硬撑
            return $"申请失败(err={Marshal.GetLastWin32Error()})，沿用 {DpiAwareness()}";
        }
        catch (Exception e)
        {
            return $"调用异常 {e.GetType().Name}: {e.Message}，沿用 {DpiAwareness()}";
        }
    }

    private static string DpiAwareness()
    {
        try
        {
            if (Win32.GetProcessDpiAwareness(IntPtr.Zero, out var a) == 0)
            {
                return a switch
                {
                    0 => "UNAWARE(会被虚拟化)",
                    1 => "SYSTEM",
                    2 => "PER_MONITOR",
                    _ => a.ToString(),
                };
            }
        }
        catch (Exception e)
        {
            return "查询失败 " + e.Message;
        }

        return "未知";
    }

    private static string PhysicalDesktop()
    {
        var dm = new Win32.DEVMODEW();
        dm.dmSize = (ushort)Marshal.SizeOf<Win32.DEVMODEW>();

        return Win32.EnumDisplaySettingsW(null, Win32.ENUM_CURRENT_SETTINGS, ref dm)
            ? $"{dm.dmPelsWidth}x{dm.dmPelsHeight}（dmSize={dm.dmSize}/结构 {Marshal.SizeOf<Win32.DEVMODEW>()}，logPixels={dm.dmLogPixels}）"
            : "EnumDisplaySettings 失败";
    }

    private static string? ReadArg(string[] args, string name)
    {
        for (var i = 0; i < args.Length - 1; i++)
        {
            if (args[i] == name)
            {
                return args[i + 1];
            }
        }

        return null;
    }
}

/// <summary>把 钩子→输入解析→计时引擎→遮罩 串起来的宿主，外加 E 图标采样回灌。判断逻辑都在 Core 里，这里只做调度。</summary>
internal sealed partial class Host
{
    private readonly Application _app;
    private readonly MonoClock _clock = new();
    private readonly PressResolver _resolver = new();
    private readonly KeyboardHook _hook = new();
    private readonly Overlay _overlay = new();
    private readonly IconSampler _sampler;
    private TimingEngine _engine;
    private string _configPath;

    private DispatcherTimer? _pump;
    private DispatcherTimer? _render;
    private DispatcherTimer? _place;
    private DispatcherTimer? _alive;
    private TrayIcon? _tray;
    private ControlCenterWindow? _controlCenter;
    private SkillTimeEditor? _timeEditor;
    private DisplaySettingsDialog? _displayWin;

    /// <summary>主角设置模态是否已开：开着时其它热键先不分发（模态挡着），也不叠第二个。</summary>
    private bool _travelerOpen;

    /// <summary>
    /// 现在正被按住的热键。按住不放时系统会连发 keydown（自动重复），
    /// 不挡掉的话长按一次 F9 就是"开→关→开→关"闪成一团 —— 而且每一次都真的去开关了窗。
    /// 只认第一次按下，抬起来（keyup）才放行下一次。
    /// </summary>
    private readonly HashSet<int> _hotkeyHeld = new();

    /// <summary>
    /// Alt+数字「快捷释放大招」的按键去重。钩子只看 vkCode，Alt+数字会被当成切人键，
    /// 于是大招起错表/不起表。这里把按住期间的自动重复挡掉，只认第一次按下。
    /// </summary>
    private readonly HashSet<int> _altCastHeld = new();

    /// <summary>「显示设置」窗开着时把遮罩钉成可见 —— 不然游戏一失焦遮罩就收起，拖滑块根本看不到预览。</summary>
    private bool _pinOverlay;
    private bool _controlCenterPinOverlay;

    private bool IsCapturingHotkey => _controlCenter?.Capturing == true;
    private long _suppressHotkeysUntilMs;

    /// <summary>显示设置窗里的「位置预览」开关：勾上时遮罩画示例数字/条，空闲也能看清位置。</summary>
    private bool _previewSample;

    /// <summary>循环预览的起点（毫秒）。每次重新勾选位置预览都重置，让 3/4 号位从头上开始走。</summary>
    private long _previewStartMs;

    /// <summary>收摊中：所有定时器已停，渲染/重定位直接跳过。</summary>
    private volatile bool _shuttingDown;

    /// <summary>上一次判定出的"该不该可见"，只在翻转时打一条日志（"看不见遮罩"这类问题就靠这行对账）。</summary>
    private bool _overlayVisible = true;

    /// <summary>开「显示设置…」之前的那组值 —— 没保存就关窗要能把预览撤回原样。</summary>
    private Dictionary<string, double>? _overlayBefore;

    private bool _overlayBeforeHide;
    private OverlayColors? _overlayBeforeColors;
    private PartyScanRegion? _partyRegionBefore;
    private int _detectedPartySize;

    /// <summary>虚拟键码 → 动作 id。每次重载配置重建，改完键不用重启。</summary>
    private readonly Dictionary<int, string> _hotkeyVk = new();

    /// <summary>
    /// 0 = 空闲，1 = 正在识别。自动检查在线程池、F11 在 UI 线程，两边共用同一把闸：
    /// 以前是 bool，跨线程读写没有可见性保证，两次识别可能同时跑。
    /// </summary>
    private int _scanning;

    private bool TryBeginScan() => Interlocked.CompareExchange(ref _scanning, 1, 0) == 0;

    private void EndScan() => Volatile.Write(ref _scanning, 0);

    private long _lastIgnoreLogMs;
    private long _lastSkillMismatchLogMs;
    private long _skillDownMs = -1;

    /// <summary>当前这一下 E 是按"没有长按档"的路子按下即结算的（自动重复要挡掉，keyup 只清状态）。</summary>
    private bool _tapOnlyHeld;

    private const int VirtualKeyF = 0x46;

    /// <summary>F 的按下沿状态：按住 F 的自动重复只认第一次。</summary>
    private bool _fHeld;

    /// <summary>最近一次**物理** F 按下的时刻：自动拾取要让手动操作优先，刚按过就先不代按。</summary>
    private long _lastManualFMs = long.MinValue / 2;

    /// <summary>自动拾取后台循环（只在游戏前台、白名单非空时工作）。</summary>
    private AutoPicker? _autoPick;

    /// <summary>米游社每日签到与实时便笺。Cookie 状态单独存 miyoushe.json，不碰 characters.json。</summary>
    private MiyousheService? _miyoushe;
    private MiyousheQrLoginWindow? _miyousheQrWin;
    private DispatcherTimer? _miyousheTimer;
    private int _miyousheBusy;
    private int _dailyNoteBusy;
    private MiyousheDailyNote? _dailyNote;
    private string? _dailyNoteStatus;
    private bool _dailyNoteLoading;
    private bool _dailyNoteNeedVerify;
    private MiyousheVerifyWindow? _miyousheVerifyWin;
    private DailyNoteToastWindow? _dailyNoteToastWin;
    private DateTimeOffset _lastDailyNotePollUtc = DateTimeOffset.MinValue;
    private DateTimeOffset _lastManualNoteRefreshUtc = DateTimeOffset.MinValue;
    private DateTimeOffset _lastDailyNoteAlertUtc = DateTimeOffset.MinValue;
    private string _miyousheExpiredNotifiedDate = "";

    private bool _appUpdateChecking;
    private AppUpdateCheckResult? _appUpdateResult;
    private int _appUpdateBusy;

    private DispatcherTimer? _dataUpdateTimer;
    private DataUpdateLogDialog? _dataUpdateLogWin;
    private DateTimeOffset _nextAutoUpdateRetryUtc = DateTimeOffset.MinValue;

    /// <summary>最近一次定位到的游戏客户区，自动拾取截图用（Reposition 每 500ms 更新）。</summary>
    private (int x, int y, int w, int h)? _gameRect;

    private AutoPickLists? _pickLists;

    private long _lastFCheckMs = long.MinValue / 2;
    private long _lastFClickMs = long.MinValue / 2;
    private long _lastFLogMs = long.MinValue / 2;
    private int _quickConfirmBusy;
    private readonly QuickConfirm _quickConfirm = new();

    /// <summary>长按要等松手的角色集合（配置可覆盖；值来自 settings.holdInputCharacters）。</summary>
    private IReadOnlySet<string> _holdInput = HoldInput.Characters;

    /// <summary>Q 是否正被按住：Q 按下即放，用它把按住产生的自动重复 keydown 挡掉。</summary>
    private bool _burstHeld;

    /// <summary>上一次"采样器没有窗口 → 自动重定位"的时刻（限流用）。</summary>
    private long _lastAutoRepositionMs;

    /// <summary>
    /// 上一次记进日志的遮罩定位（客户区 + DPI）。Reposition 每 500ms 跑一次，
    /// **只在真的变了才记** —— 不这么限流，一行日志会每秒刷两条把别的诊断信息淹掉。
    /// </summary>
    private string? _lastOverlayArea;

    /// <summary>上一次自动检查队伍栏的时刻（TeamScanIntervalSec 用）。</summary>
    private long _lastTeamAutoCheckMs;

    /// <summary>
    /// 刚按过 1/2/3/4 切号位之后的"保护窗"截止时刻：这段时间内**画面判据不许覆盖按键结果**。
    ///
    /// 2026-10-19 真机日志抓到的坑：按键切人到 2 号位（奥黛塔）后 154ms，队伍栏章的灰底还停在旧号位上
    /// （游戏切人动画要几百毫秒才把高亮翻过去），画面判据就按旧画面把号位改回 1 号（沃雅妮莎）。
    /// 结果接下来三次 E 全记到沃雅妮莎身上、又被她的冷却挡掉（SuppressedByCooldown），
    /// 用户看到的就是"按了好几次才冒出 CD/DUR"，而且下一个 5 秒周期才把号位纠正回来。
    /// </summary>
    private long _slotKeyGuardUntilMs;

    /// <summary>写盘失败的同一句提示的限流：内容和时刻（一分钟内的重复不记）。</summary>
    private string? _lastTeamWriteError;
    private long _lastTeamWriteErrorMs;

    /// <summary>上一次记「队伍栏还没画全」的时刻：同样的提示 30 秒内不重复。</summary>
    private long _lastTeamNotReadyMs = long.MinValue / 2;

    /// <summary>队伍栏上一轮是否处于隐藏态（切屏/加载/深渊换半场/配队/过剧情）；恢复可见时立刻触发一次识别。</summary>
    private bool _partyBarWasHidden = true;

    /// <summary>稳定可见状态下上一次触发自动队伍 OCR 的时刻（用于大世界跑图 15 秒兜底节流）。</summary>
    private long _lastSteadyTeamScanMs = long.MinValue / 2;

    /// <summary>上一次记录「前台不是游戏进程」的进程名（同一进程每 5 分钟只记 1 条，避免刷屏）。</summary>
    private string _lastIgnoreProc = "";

    /// <summary>保护窗提示只记一次（每次按键窗口一条，不然 500ms 一帧会刷屏）。</summary>
    private long _lastSlotGuardLogMs;

    /// <summary>保护窗到点后要补一次画面复核（不等下一个 5 秒周期）。</summary>
    private bool _slotRecheckPending;

    /// <summary>按切人键后画面判据让位多久。1.2s > 切人动画 + 章高亮翻转的时间，又短到不影响手感。</summary>
    private const long SlotKeyGuardMs = 1200;

    /// <summary>上一份队伍栏指纹：先判断画面有没有变，没变就不必跑 OCR。</summary>
    private byte[]? _teamFingerprint;

    /// <summary>
    /// 指纹更新前的连续失败次数。OCR 认不全时不能立刻把新指纹吞掉（那样同一帧再也不会重试），
    /// 但也不能永远每 5 秒跑一次 0.5 秒的 OCR —— 连错 3 次才认输，等画面下次变化再说。
    /// </summary>
    private int _teamFingerprintFailures;

    private bool _gameWindowMissing;
    private bool _exclusiveFullscreenWarned;
    private string? _teamToast;
    private long _teamToastDeadlineMs;
    private int _toastFrames;
    private long _toastVisibleMs;
    private long _toastLastRenderMs;
    private long _lastIconFrameMs;
    private long _lastHealthLogMs;
    private IconHealth _lastHealth = IconHealth.Disabled;

    /// <summary>采样器开关的上一帧取值：只在翻转时打日志（16ms 一帧，不挡就会刷爆日志）。</summary>
    private bool _lastSamplerEnabled;

    /// <summary>当前渲染间隔（16=忙、33=采样中、66=空闲）。只在需要时改 DispatcherTimer，避免每帧写 Interval。</summary>
    private int _renderIntervalMs = 16;

    /// <summary>上一帧游戏是否在前台：true→false 的那一刻把按键状态清干净（失焦/锁屏会丢 keyup）。</summary>
    private bool? _lastForeground;

    /// <summary>上一次检查键盘钩子是否还活着的时刻（60 秒一次，防系统静默摘钩）。</summary>
    private long _lastHookCheckMs;

    /// <summary>已记过日志的丢键数：只报新增，且 5 秒内不重复。</summary>
    private long _lastDroppedKeys;
    private long _lastDropLogMs;

    public Host(Application app, RootConfig config, string configPath)
    {
        _app = app;
        _configPath = configPath;
        _engine = new TimingEngine(config);
        _sampler = new IconSampler(_clock);
        ApplySettings(config.Settings);
    }

    private Settings S => _engine.Config.Settings;

    /// <summary>"再按一次 F11" 这种提示要跟着用户自己配的键走；他把识别热键清空了，就得说"在时序助手里点"。</summary>
    private string RescanHint
    {
        get
        {
            var vk = Hotkeys.VkOf(S.Hotkeys, "teamScan");
            return vk == Hotkeys.None ? "在时序助手点一次「自动识别队伍」" : $"再按一次 {Hotkeys.Name(vk)}";
        }
    }

    /// <summary>--icon-probe 指向的路径：把每帧图标特征写成 CSV，用来在真机上定阈值。</summary>
    public string? ProbePath { get; set; }

    public int Run()
    {
        _hook.InstallFailed += message =>
        {
            Log.Fail(message);
            _app.Dispatcher.InvokeAsync(() => BeginShutdown(3));
        };

        _hook.Start();

        if (!_hook.Installed)
        {
            Log.Fail("键盘钩子装不上，直接退出");
            return 3;
        }

        // 刚装上的钩子不用立刻重装；从这一刻起 60 秒再开始自检。
        _lastHookCheckMs = _clock.NowMs;

        if (ProbePath is not null)
        {
            _sampler.StartProbe(ProbePath);
        }

        _sampler.Start();

        // 遮罩是程序的主窗口：它被关掉（WM_CLOSE / Alt+F4 / 任务管理器）之后程序就没有东西可显示了，
        // 必须自己收摊 —— 否则渲染定时器会继续每 16ms 撞一次"关闭窗口后…"异常（日志里一次退出刷 73 条）。
        // 先 Show 遮罩再启动渲染/定位定时器，避免高优先级 Render 定时回调抢在 Loaded 之前执行 Hide。
        _overlay.Closed += (_, _) => OnOverlayClosed();
        _overlay.Show();
        Reposition();

        _pump = BuildTimer(8, DrainKeys);
        _render = BuildTimer(16, Render);
        _place = BuildTimer(500, Reposition);
        // 取证心跳：每 30 分钟一行。日志若在半路断掉而没有退出行/异常行/电源行，
        // 能把消失时刻框进 30 分钟窗口，并证明不是程序自己停写日志。
        _alive = BuildTimer(30 * 60 * 1000, () => Log.Info($"心跳：进程活着，内存 {Environment.WorkingSet / 1048576}MB"));

        // 遮罩本身点击穿透且不进任务栏，托盘是唯一的可点击入口（尤其是退出）
        _tray = new TrayIcon();
        _tray.SetLightTheme(Theme.IsLight);
        _tray.ControlCenterRequested += OpenControlCenter;
        Log.Info(AutoStart.IsElevated()
            ? "运行权限：管理员（可正常监听原神按键并叠加 CD 遮罩）"
            : "运行权限：普通用户（警告：若原神以管理员权限运行，Windows UIPI 会拦截键盘钩子导致 CD 计数不显示，请右键以管理员身份运行）");
        RefreshAutoStart();

        _miyoushe = new MiyousheService(Path.Combine(SplitStorage.ResolveDataDirectory(AppContext.BaseDirectory), "miyoushe.json"));
        _miyoushe.Load();

        if (_miyoushe.LoadWarning is { } miyousheWarning)
        {
            Log.Warn(miyousheWarning);
        }

        if (_miyoushe.State.SessionExpired && _miyoushe.State.Uid.Length > 0)
        {
            _ = Task.Run(async () =>
            {
                await Task.Delay(5000);
                _ = _app.Dispatcher.InvokeAsync(NotifyMiyousheExpired);
            });
        }

        var miyousheSignedToday = _miyoushe.IsSignedToday(DateTime.Now);
        Log.Info(_miyoushe.IsLoggedIn
            ? $"米游社自动签到：已登录（{_miyoushe.DisplayName} / {_miyoushe.State.Uid}），今日{(miyousheSignedToday ? "已" : "未")}签到"
            : "米游社自动签到：未登录（控制中心 → 米游社签到）");

        // 一分钟一次：跨过 12 点后一分钟内就会重新查状态/签到；已签到的日子不发请求。
        _miyousheTimer = BuildTimer(60 * 1000, () => CheckMiyousheDaily("定时"));

        if (_miyoushe.IsLoggedIn)
        {
            _ = Task.Run(async () =>
            {
                await Task.Delay(5000);
                _ = _app.Dispatcher.InvokeAsync(() => CheckMiyousheDaily("启动"));
            });
        }

        // 启动 10 秒后后台静默检查一次软件新版（不弹窗打扰游戏，有新版在侧边栏「系统设置」显示小红点）。
        _ = Task.Run(async () =>
        {
            await Task.Delay(10_000);
            _ = _app.Dispatcher.InvokeAsync(() => _ = CheckAppUpdateAsync(silent: true));
        });

        // 每 5 分钟巡检一次是否到达 24 小时数据自动更新周期；启动后若开启且距上次检查满 24 小时也立即执行。
        _dataUpdateTimer = BuildTimer(5 * 60 * 1000, () => CheckAutoUpdateData("定时"));
        if (S.AutoUpdateData)
        {
            _ = Task.Run(async () =>
            {
                await Task.Delay(6000);
                _ = _app.Dispatcher.InvokeAsync(() => CheckAutoUpdateData("启动"));
            });
        }

        _autoPick = new AutoPicker(
            () => GameWindow.IsGameForeground(S.GameProcesses),
            () => _gameRect,
            _clock);

        if (S.AutoPick)
        {
            _autoPick.Start(S.AutoPickTestOnly, S.AutoPickFastChain,
                S.AutoPickPressCooldownMs, S.AutoPickSameNameGuardMs, S.AutoPickFMatchThreshold,
                S.AutoPickWhitelist, S.AutoPickBlacklist, AutoPickTuning.FromSettings(S));
        }

        _tray.ExitRequested += () => BeginShutdown(0);
        _tray.SetHotkeys(S.Hotkeys);

        // 队伍识别有三个入口：托盘「自动识别队伍」/ 热键、托盘「队伍自动检测」的定时档
        // （TeamScanIntervalSec，默认 5 秒；只比像素指纹，画面真变了才跑 OCR）、
        // 以及自动检查成功后写盘的这条路。**启动时不会主动读一次**（2026-10-17 用户要求），
        // 旧的 `autoScanTeam` 配置项也早已删除。

        Log.Info("遮罩已显示，钩子已装上，托盘图标在右下角。" + Hotkeys.Summary(S.Hotkeys) + "（时序助手「快捷键设置」可改可清空）");
        Log.Info(S.TravelerName.Trim().Length == 0
            ? "主角还没设置：队伍里有主角时可在时序助手「技能与队伍 → 主角设置」填一次"
            : $"主角按「{S.TravelerName}」识别，数值取 {S.TravelerTeamKey}");
        var stageSlots = _engine.Config.Slots.Where(s => TimingEngine.IsChargeStage(s.Character)).ToList();
        Log.Info(S.ChargeDetect && stageSlots.Count > 0
            ? $"段数判定已开：{string.Join("、", stageSlots.Select(s => $"{s.Slot}号{s.Character}"))} 按 E 后要看到顶部菱形签名变化才起表，起飞/落地不计 CD"
            : "段数判定：当前队伍里没有内置策略表中的充能/段数角色，不生效");
        Log.Info(S.IconCalibration
            ? $"E 图标校准已开：按键即起表，{S.IconConfirmWindowMs}ms 内图标没进冷却就撤销；采样间隔 {S.IconSampleIntervalMs}ms"
            : "E 图标校准已关（iconCalibration=false），冷却时长只按数值表");

        // 监听重复双击 ChronoOrder.exe 的唤起信号：直接把「时序助手」窗弹到屏幕最前
        EventWaitHandle? activateEvent = null;
        RegisteredWaitHandle? activateWait = null;
        try
        {
            activateEvent = new EventWaitHandle(false, EventResetMode.AutoReset, Program.ActivateEventName);
            activateWait = ThreadPool.RegisterWaitForSingleObject(
                activateEvent,
                (_, timedOut) =>
                {
                    if (timedOut || _shuttingDown)
                    {
                        return;
                    }

                    _ = _app.Dispatcher.InvokeAsync(() =>
                    {
                        if (_shuttingDown)
                        {
                            return;
                        }

                        Log.Info("收到重复启动信号，直接唤起「时序助手」");
                        OpenControlCenter();
                    });
                },
                null,
                Timeout.Infinite,
                executeOnlyOnce: false);
        }
        catch (Exception e)
        {
            Log.Warn($"注册重复启动唤起事件失败（不影响其他功能）：{e.Message}");
        }

        // Application.Run 的返回值就是 Shutdown(code) 传进来的退出码。
        // 以前丢掉它、硬编码 return 0，日志里永远「退出 code=0」，钩子装不上/UI 异常也看不出来。
        var exitCode = _app.Run(_overlay);
        activateWait?.Unregister(null);
        activateEvent?.Dispose();
        _pump?.Stop();
        _render?.Stop();
        _place?.Stop();
        _alive?.Stop();
        _miyousheTimer?.Stop();
        _dataUpdateTimer?.Stop();
        _autoPick?.Stop();
        _quickConfirm.Dispose();
        ScreenCapture.Shutdown();
        _sampler.Dispose();
        _tray.Dispose();
        _hook.Dispose();
        return exitCode;
    }
}
