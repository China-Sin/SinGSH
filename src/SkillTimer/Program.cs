using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Threading;
using SkillTimer.Core;
using Drawing = System.Drawing;
using Drawing2D = System.Drawing.Imaging;

namespace SkillTimer;

internal static class Program
{

    internal const string ActivateEventName = @"Local\SkillTimer.ActivateHub";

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
        using var singleInstance = new Mutex(initiallyOwned: true, @"Local\SkillTimer.SingleInstance", out var ownsMutex);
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
        Theme.Apply(app);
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
internal sealed class Host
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
    private DateTimeOffset _lastDailyNotePollUtc = DateTimeOffset.MinValue;
    private DateTimeOffset _lastManualNoteRefreshUtc = DateTimeOffset.MinValue;
    private bool _resinNotifiedForHigh;
    private string _resinNotifiedDate = "";
    private string _miyousheExpiredNotifiedDate = "";
    private const int ResinAlertThreshold = 180;
    private const int ResinAlertResetBelow = 170;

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

        _pump = BuildTimer(8, DrainKeys);
        _render = BuildTimer(16, Render);
        _place = BuildTimer(500, Reposition);
        // 取证心跳：每 30 分钟一行。日志若在半路断掉而没有退出行/异常行/电源行，
        // 能把消失时刻框进 30 分钟窗口，并证明不是程序自己停写日志。
        _alive = BuildTimer(30 * 60 * 1000, () => Log.Info($"心跳：进程活着，内存 {Environment.WorkingSet / 1048576}MB"));

        if (ProbePath is not null)
        {
            _sampler.StartProbe(ProbePath);
        }

        _sampler.Start();

        // 遮罩是程序的主窗口：它被关掉（WM_CLOSE / Alt+F4 / 任务管理器）之后程序就没有东西可显示了，
        // 必须自己收摊 —— 否则渲染定时器会继续每 16ms 撞一次"关闭窗口后…"异常（日志里一次退出刷 73 条）。
        _overlay.Closed += (_, _) => OnOverlayClosed();
        _overlay.Show();
        Reposition();

        // 遮罩本身点击穿透且不进任务栏，托盘是唯一的可点击入口（尤其是退出）
        _tray = new TrayIcon();
        _tray.ControlCenterRequested += OpenControlCenter;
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
        _sampler.Dispose();
        _tray.Dispose();
        _hook.Dispose();
        return exitCode;
    }

    private void OpenControlCenter()
    {
        if (_controlCenter is not null)
        {
            _controlCenter.Refresh(BuildControlCenterSnapshot());
            Raise(_controlCenter);
            return;
        }

        var win = new ControlCenterWindow(_configPath, _overlay, BuildControlCenterSnapshot());
        CenterOnGame(win);
        _controlCenter = win;

        win.RescanTeamRequested += () => _ = RescanTeam();
        win.SetupTravelerRequested += OpenTravelerSettings;
        win.TeamAutoIntervalPicked += SetTeamAutoInterval;
        win.EditSkillTimeRequested += OpenSkillTimeEditor;
        win.DisplaySettingsRequested += OpenDisplaySettings;
        win.ResetBarsRequested += ResetAllBars;
        win.PartyRegionRequested += () => OpenDeveloperSection(DeveloperSection.PartyRegion);

        win.AutoPickToggled += () => ApplyAutoPick(!S.AutoPick);
        win.AutoPickFastChainToggled += () => ApplyAutoPickFastChain(!S.AutoPickFastChain);
        win.AutoPickListsRequested += () => OpenPickLists(false);
        win.AutoPickParamsRequested += () => OpenDeveloperSection(DeveloperSection.AutoPickParams);

        win.FClickConfirmToggled += () => ApplyFClickConfirm(!S.FClickConfirm);
        win.OverlayPinRequested += pin => _controlCenterPinOverlay = pin;
        win.AnchorsSaved += () => ReloadConfig(_clock.NowMs);

        win.MiyousheRequested += OnMiyousheClicked;
        win.MiyousheReloginRequested += OpenMiyousheLogin;
        win.DailyNoteVerifyRequested += OpenMiyousheVerify;
        win.DailyNoteRefreshRequested += () => _ = RefreshDailyNoteAsync("手动刷新", manual: true);
        win.DailyNoteRefreshIntervalPicked += ApplyDailyNoteRefreshMinutes;
        win.ResinNotifyToggled += () => ApplyResinNotify(!S.ResinNotifyEnabled);
        win.UpdateDataRequested += OpenDataUpdater;
        win.AutoUpdateDataToggled += () => ApplyAutoUpdateData(!S.AutoUpdateData);
        win.DataUpdateLogRequested += OpenDataUpdateLog;
        win.ShowToastToggled += () => ApplyShowToast(!S.ShowToast);
        win.AutoStartToggled += () => ApplyAutoStart(!AutoStart.IsEnabled());
        win.HotkeysOnlyInGameToggled += () => ApplyHotkeysOnlyInGame(!S.HotkeysOnlyInGame);
        win.CheckAppUpdateRequested += () => _ = CheckAppUpdateAsync(silent: false);
        win.ExitRequested += () => BeginShutdown(0);
        win.HotkeysChanged += SaveHotkeysInline;

        win.Closed += (_, _) =>
        {
            _controlCenter = null;
            _controlCenterPinOverlay = false;
        };
        win.Show();
        Raise(win);
        Log.Info("打开时序助手（5 分页免滚动统一设置窗）");
    }

    private void ApplyHotkeysOnlyInGame(bool want)
    {
        var r = ConfigWriter.WriteHotkeysOnlyInGameFile(_configPath, want);
        if (!r.Ok)
        {
            Log.Warn($"写「快捷键仅游戏前台生效」失败：{r.Error}");
            ShowToast("功能 快捷键仅前台：保存失败");
            RefreshControlCenter();
            return;
        }

        S.HotkeysOnlyInGame = want;
        RefreshControlCenter();
        ShowToast($"功能 快捷键仅游戏前台：{(want ? "开启" : "关闭")}");
        Log.Info(want
            ? "快捷键仅游戏前台：已开（除「打开时序助手」外，其余热键仅在原神前台响应）"
            : "快捷键仅游戏前台：已关（全部快捷键全局响应）");
    }

    private void ApplyResinNotify(bool want)
    {
        var r = ConfigWriter.WriteResinNotifyFile(_configPath, want);
        if (!r.Ok)
        {
            Log.Warn($"写「满树脂提醒」开关失败：{r.Error}");
            ShowToast("功能 满树脂提醒：保存失败");
            RefreshControlCenter();
            return;
        }

        S.ResinNotifyEnabled = want;
        RefreshControlCenter();
        ShowToast($"功能 满树脂提醒：{(want ? "开启" : "关闭")}");
        Log.Info($"米游社实时便笺满树脂提醒：{(want ? $"已开启（≥{ResinAlertThreshold} 时提醒）" : "已关闭")}");
    }

    private void ApplyDailyNoteRefreshMinutes(int minutes)
    {
        var clamped = Math.Max(0, minutes);
        var r = ConfigWriter.WriteDailyNoteRefreshMinutesFile(_configPath, clamped);
        if (!r.Ok)
        {
            Log.Warn($"写「实时便笺自动刷新间隔」失败：{r.Error}");
            ShowToast("功能 便笺自动刷新：保存失败");
            RefreshControlCenter();
            return;
        }

        S.DailyNoteRefreshMinutes = clamped;
        RefreshControlCenter();
        ShowToast(clamped <= 0 ? "功能 便笺自动刷新：关闭" : $"功能 便笺自动刷新：每 {clamped} 分钟");
        Log.Info(clamped <= 0
            ? "米游社实时便笺自动刷新：已关闭（仅手动刷新）"
            : $"米游社实时便笺自动刷新：已设为每 {clamped} 分钟");

        if (clamped > 0 && _miyoushe is { IsLoggedIn: true }
            && (DateTimeOffset.UtcNow - _lastDailyNotePollUtc).TotalMinutes >= clamped)
        {
            _ = RefreshDailyNoteAsync("切换间隔", manual: false);
        }
    }

    private async Task CheckAppUpdateAsync(bool silent)
    {
        if (_shuttingDown || Interlocked.CompareExchange(ref _appUpdateBusy, 1, 0) != 0)
        {
            return;
        }

        try
        {
            if (!silent)
            {
                _appUpdateChecking = true;
                RefreshControlCenter();
            }

            var result = await AppUpdateChecker.CheckLatestAsync(AppVersion.Text);
            if (_shuttingDown)
            {
                return;
            }

            await _app.Dispatcher.InvokeAsync(() =>
            {
                _appUpdateChecking = false;
                // 静默检查若网络失败且之前已有结果，保留之前结果不覆盖成错误提示
                if (silent && !result.Ok && _appUpdateResult is not null)
                {
                    Log.Info($"软件版本静默检查未完成：{result.Error}");
                    return;
                }

                // 静默检查失败不把界面染红，保持“当前版本 vX.Y.Z”等用户手动点检查
                if (silent && !result.Ok)
                {
                    Log.Info($"软件版本静默检查未完成：{result.Error}");
                    return;
                }

                _appUpdateResult = result;
                if (result.Ok && result.HasUpdate)
                {
                    Log.Info($"发现软件新版 v{result.LatestVersion}（当前 v{result.CurrentVersion}），已点亮侧边栏提醒");
                }
                else if (!silent)
                {
                    Log.Info(result.Ok
                        ? $"软件版本检查：当前 v{result.CurrentVersion} 已是最新"
                        : $"软件版本检查失败：{result.Error}");
                }

                RefreshControlCenter();
            });
        }
        catch (Exception e)
        {
            Log.Warn($"软件版本检查异常：{e.Message}");
            await _app.Dispatcher.InvokeAsync(() =>
            {
                _appUpdateChecking = false;
                RefreshControlCenter();
            });
        }
        finally
        {
            Interlocked.Exchange(ref _appUpdateBusy, 0);
        }
    }

    private void OpenMiyousheVerify()
    {
        if (_miyoushe is null || !_miyoushe.IsLoggedIn)
        {
            OpenMiyousheLogin();
            return;
        }

        if (_miyousheVerifyWin is not null)
        {
            Raise(_miyousheVerifyWin);
            return;
        }

        var win = new MiyousheVerifyWindow(_miyoushe);
        AttachOwner(win);
        CenterOnGame(win);
        _miyousheVerifyWin = win;
        win.Closed += (_, _) => _miyousheVerifyWin = null;

        try
        {
            win.ShowDialog();
        }
        catch (Exception e)
        {
            Log.Warn($"打开米游社人机验证窗失败：{e.Message}");
            return;
        }
        finally
        {
            _miyousheVerifyWin = null;
        }

        if (win.CapturedNote is { } captured)
        {
            _dailyNote = captured;
            _dailyNoteNeedVerify = false;
            _dailyNoteStatus = null;
            _lastDailyNotePollUtc = DateTimeOffset.UtcNow;
            _lastManualNoteRefreshUtc = DateTimeOffset.MinValue;
            UpdateDailyNoteIndicators(captured);
            RefreshControlCenter();
            Log.Info($"米游社实时便笺（官方验证页同步）：树脂 {captured.CurrentResin}/{captured.MaxResin}，"
                     + $"委托 {captured.FinishedTasks}/{captured.TotalTasks}，"
                     + $"宝钱 {captured.CurrentHomeCoin}/{captured.MaxHomeCoin}");
        }
        else if (win.VerifiedOk)
        {
            _dailyNoteNeedVerify = false;
            _dailyNoteStatus = "验证已通过，正在刷新实时便笺…";
            _lastManualNoteRefreshUtc = DateTimeOffset.MinValue;
            RefreshControlCenter();
            Log.Info("米游社实时便笺人机验证已通过，立即刷新实时便笺");
            _ = RefreshDailyNoteAsync("验证后", manual: false);
        }
    }

    private async Task RefreshDailyNoteAsync(string reason, bool manual)
    {
        if (_shuttingDown || _miyoushe is null || !_miyoushe.IsLoggedIn)
        {
            return;
        }

        var nowUtc = DateTimeOffset.UtcNow;
        if (manual && (nowUtc - _lastManualNoteRefreshUtc).TotalSeconds < 10)
        {
            _dailyNoteStatus = "刷新过于频繁，请稍候再试";
            RefreshControlCenter();
            return;
        }

        if (Interlocked.CompareExchange(ref _dailyNoteBusy, 1, 0) != 0)
        {
            return;
        }

        try
        {
            if (manual)
            {
                _lastManualNoteRefreshUtc = nowUtc;
            }

            _lastDailyNotePollUtc = nowUtc;
            _dailyNoteLoading = true;
            RefreshControlCenter();

            var res = await _miyoushe.FetchDailyNoteAsync();
            if (_shuttingDown)
            {
                return;
            }

            await _app.Dispatcher.InvokeAsync(() =>
            {
                _dailyNoteLoading = false;
                if (res.Ok && res.Note is { } note)
                {
                    _dailyNote = note;
                    _dailyNoteStatus = null;
                    _dailyNoteNeedVerify = false;
                    UpdateDailyNoteIndicators(note);
                    Log.Info($"米游社实时便笺（{reason}）：树脂 {note.CurrentResin}/{note.MaxResin}，"
                             + $"委托 {note.FinishedTasks}/{note.TotalTasks}，"
                             + $"宝钱 {note.CurrentHomeCoin}/{note.MaxHomeCoin}，"
                             + $"质变仪 {(note.TransformerReady ? "已就绪" : note.TransformerObtained ? $"剩{note.TransformerDays}天{note.TransformerHours}时" : "未获取")}");
                }
                else
                {
                    _dailyNoteStatus = res.Message;
                    _dailyNoteNeedVerify = res.NeedChallenge;
                    if (res.NeedLogin)
                    {
                        _dailyNote = null;
                        _dailyNoteNeedVerify = false;
                        _tray?.SetTooltipStatus(null);
                        NotifyMiyousheExpired();
                    }
                    Log.Warn($"米游社实时便笺（{reason}）：{res.Message}");
                }

                RefreshControlCenter();
            });
        }
        catch (Exception e)
        {
            Log.Warn($"米游社实时便笺（{reason}）异常：{e.Message}");
            await _app.Dispatcher.InvokeAsync(() =>
            {
                _dailyNoteLoading = false;
                _dailyNoteStatus = "获取异常：" + e.Message;
                RefreshControlCenter();
            });
        }
        finally
        {
            Interlocked.Exchange(ref _dailyNoteBusy, 0);
        }
    }

    private void UpdateDailyNoteIndicators(MiyousheDailyNote rawNote)
    {
        var est = MiyousheService.EstimateCurrentNote(rawNote, DateTimeOffset.Now);
        var stale = _dailyNoteNeedVerify || !string.IsNullOrWhiteSpace(_dailyNoteStatus);
        _tray?.SetTooltipStatus(stale ? $"树脂 ≈{est.CurrentResin}/{est.MaxResin}（待验证）" : $"树脂 {est.CurrentResin}/{est.MaxResin}");

        // 同步失败（如 1034 待验证）时数据只是旧值推算，不发满树脂提醒，避免误报
        if (stale)
        {
            return;
        }

        var today = DateTime.Now.ToString("yyyy-MM-dd");
        if (_resinNotifiedDate != today)
        {
            _resinNotifiedDate = today;
            _resinNotifiedForHigh = false;
        }

        if (est.CurrentResin < ResinAlertResetBelow)
        {
            _resinNotifiedForHigh = false;
            return;
        }

        if (S.ResinNotifyEnabled && !_resinNotifiedForHigh && est.CurrentResin >= ResinAlertThreshold)
        {
            _resinNotifiedForHigh = true;
            var tip = est.ResinRecoverySeconds <= 0
                ? $"原粹树脂已满（{est.CurrentResin}/{est.MaxResin}），记得及时清理"
                : $"原粹树脂已达 {est.CurrentResin}/{est.MaxResin}（{MiyousheService.FormatDurationShort(est.ResinRecoverySeconds)} 后回满）";
            _tray?.Notify("米游社实时便笺提醒", tip, warn: false);
            ShowToast($"实时便笺：{tip}");
            Log.Info($"米游社满树脂提醒已发送：{tip}");
        }
    }

    private void SaveHotkeysInline(IReadOnlyDictionary<string, int> chosen)
    {
        // 录制完成瞬间，底层键盘钩子队列里可能还躺着刚才那一下按下的 RawKey：
        // 开 350ms 静默窗并把此刻正按住的键加入 _hotkeyHeld，防止录制的那一下当场触发刚绑好的动作（如关闭助手或退出）。
        _suppressHotkeysUntilMs = _clock.NowMs + 350;
        foreach (var code in chosen.Values)
        {
            var baseVk = code & 0xFF;
            if (baseVk != 0 && (Win32.GetAsyncKeyState(baseVk) & 0x8000) != 0)
            {
                _hotkeyHeld.Add(baseVk);
            }
        }

        var written = ConfigWriter.WriteHotkeysFile(_configPath, chosen);
        if (!written.Ok)
        {
            Log.Fail($"写快捷键失败，配置未改动：{written.Error}");
            _tray?.Notify("没写进去", written.Error ?? "未知原因", true);
            RefreshControlCenter();
            return;
        }

        ReloadConfig(_clock.NowMs);
        Log.Info($"时序助手已更新快捷键：{Hotkeys.Summary(chosen)}");
    }

    private void ResetAllBars()
    {
        _resolver.Reset();
        _skillDownMs = -1;
        var cleared = _engine.ClearAllBars();
        ShowToast(cleared == 0
            ? "功能 重置计数：当前没有 CD/DUR"
            : $"功能 重置计数：已清空 {cleared} 条");
        Log.Info($"重置计数：清空 {cleared} 条 CD/DUR");
    }

    private ControlCenterSnapshot BuildControlCenterSnapshot()
    {
        var tName = S.TravelerName.Trim();
        var tElem = S.TravelerElement.Trim();
        var travelerSummary = tName.Length == 0
            ? "主角：未设置"
            : $"主角：{tName} · {(tElem.Length == 0 ? "未选元素" : tElem + "主")}";

        var loggedIn = _miyoushe?.IsLoggedIn ?? false;
        var signedToday = loggedIn && (_miyoushe?.IsSignedToday(DateTime.Now) ?? false);
        var account = loggedIn && _miyoushe is not null
            ? $"{_miyoushe.DisplayName}（UID {_miyoushe.State.Uid}）"
            : "";

        var dataState = DataUpdateHistory.Load(_configPath);
        var lastCheckText = dataState.LastCheckUtc.HasValue
            ? dataState.LastCheckUtc.Value.ToLocalTime().ToString("MM-dd HH:mm", System.Globalization.CultureInfo.InvariantCulture)
            : null;

        return new ControlCenterSnapshot(
            Version: AppVersion.Text,
            Team: _engine.Config.Team,
            TeamScanIntervalSec: S.TeamScanIntervalSec,
            TravelerSummary: travelerSummary,
            AutoPick: S.AutoPick,
            AutoPickFastChain: S.AutoPickFastChain,
            FastCount: S.AutoPickFastCount,
            FastIntervalMs: S.AutoPickFastIntervalMs,
            FastHoldMs: S.AutoPickFastHoldMs,
            BuiltinItemCount: AutoPickDefaults.Names.Count,
            ManualItemCount: S.AutoPickManualWhitelist.Count,
            BlacklistCount: S.AutoPickBlacklist.Count,
            FClickConfirm: S.FClickConfirm,
            FAnchors: FClickAnchors.Effective(S.FClickAnchors),
            MiyousheLoggedIn: loggedIn,
            MiyousheSignedToday: signedToday,
            MiyousheAccount: account,
            DailyNote: loggedIn ? _dailyNote : null,
            DailyNoteStatus: loggedIn ? _dailyNoteStatus : null,
            DailyNoteLoading: loggedIn && _dailyNoteLoading,
            DailyNoteNeedVerify: loggedIn && _dailyNoteNeedVerify,
            ResinNotifyEnabled: S.ResinNotifyEnabled,
            DailyNoteRefreshMinutes: Math.Max(0, S.DailyNoteRefreshMinutes),
            CharacterCount: _engine.Config.Characters.Count,
            AutoUpdateData: S.AutoUpdateData,
            LastDataCheckText: lastCheckText,
            ShowToast: S.ShowToast,
            AutoStartEnabled: AutoStart.IsEnabled(),
            HotkeysOnlyInGame: S.HotkeysOnlyInGame,
            AppUpdateChecking: _appUpdateChecking,
            AppUpdateResult: _appUpdateResult,
            Hotkeys: S.Hotkeys,
            SkillKey: S.SkillKey,
            SwitchKeys: S.SwitchKeys);
    }

    private void RefreshControlCenter()
    {
        if (_shuttingDown)
        {
            return;
        }

        void UpdateUi()
        {
            _controlCenter?.Refresh(BuildControlCenterSnapshot());
            _dataUpdateLogWin?.Refresh();
        }

        if (_app.Dispatcher.CheckAccess())
        {
            UpdateUi();
        }
        else
        {
            _ = _app.Dispatcher.InvokeAsync(UpdateUi);
        }
    }

    private void OpenDataUpdater()
    {
        try
        {
            var existing = new HashSet<string>(_engine.Config.Characters.Keys, StringComparer.Ordinal);
            var win = new DataUpdateDialog(_configPath, existing);
            AttachOwner(win);
            CenterOnGame(win);
            win.Updated += () =>
            {
                ReloadConfig(_clock.NowMs);
                RefreshControlCenter();
                Log.Info("数据更新完成并已热重载配置。");
            };
            win.ShowDialog();
        }
        catch (Exception e)
        {
            Log.Fail($"打开数据更新窗失败：{e.GetType().Name}: {e.Message}");
        }
    }

    private void OpenDataUpdateLog()
    {
        if (_dataUpdateLogWin is not null)
        {
            _dataUpdateLogWin.Refresh();
            Raise(_dataUpdateLogWin);
            return;
        }

        var win = new DataUpdateLogDialog(_configPath, () => S.AutoUpdateData);
        AttachOwner(win);
        CenterOnGame(win);
        _dataUpdateLogWin = win;
        win.Cleared += RefreshControlCenter;
        win.Closed += (_, _) => _dataUpdateLogWin = null;
        win.Show();
        Raise(win);
    }

    private void ApplyAutoUpdateData(bool want)
    {
        var r = ConfigWriter.WriteAutoUpdateDataFile(_configPath, want);
        if (!r.Ok)
        {
            Log.Warn($"写「角色与物品自动更新」开关失败：{r.Error}");
            ShowToast("功能 数据自动更新：保存失败");
            RefreshControlCenter();
            return;
        }

        S.AutoUpdateData = want;
        RefreshControlCenter();
        ShowToast($"功能 数据自动更新：{(want ? "开启" : "关闭")}");
        Log.Info($"角色与物品数据自动更新：{(want ? "已开启（每 24 小时检查并默认导入）" : "已关闭")}");

        if (want)
        {
            _nextAutoUpdateRetryUtc = DateTimeOffset.MinValue;
            CheckAutoUpdateData("手动开启");
        }
    }

    private void CheckAutoUpdateData(string reason)
    {
        if (!S.AutoUpdateData || _shuttingDown)
        {
            return;
        }

        var nowUtc = DateTimeOffset.UtcNow;
        if (nowUtc < _nextAutoUpdateRetryUtc)
        {
            return;
        }

        if (!DataUpdateHistory.IsDue(_configPath, nowUtc))
        {
            return;
        }

        if (DataUpdateHistory.RemainingCooldown() > TimeSpan.Zero || !DataUpdateHistory.TryBeginScan())
        {
            return;
        }

        DataUpdateHistory.MarkScanCooldown();
        var existing = new HashSet<string>(_engine.Config.Characters.Keys, StringComparer.Ordinal);
        _ = RunAutoUpdateDataAsync(reason, existing);
    }

    private async Task RunAutoUpdateDataAsync(string reason, IReadOnlySet<string> existing)
    {
        try
        {
            Log.Info($"BWIKI 自动更新（{reason}）：距上次检查已满 24 小时，后台静默扫描并默认导入…");
            var scan = await BwikiUpdater.ScanAsync(_configPath, existing, null, CancellationToken.None);
            if (!scan.Ok)
            {
                _nextAutoUpdateRetryUtc = DateTimeOffset.UtcNow.AddMinutes(30);
                Log.Warn($"BWIKI 自动更新（{reason}）扫描未完成：{scan.Error}（30 分钟后重试）");
                return;
            }

            _nextAutoUpdateRetryUtc = DateTimeOffset.MinValue;
            var hasNew = scan.NewCharacters.Count > 0 || scan.NewItems.Count > 0;
            if (!hasNew)
            {
                DataUpdateHistory.Record(_configPath, "自动更新", scan, null);
                Log.Info($"BWIKI 自动更新（{reason}）：检查完成，当前已是最新，无新增角色或物品");
                RefreshControlCenter();
                return;
            }

            var applied = BwikiUpdater.Apply(_configPath, scan);
            if (!applied.Ok)
            {
                _nextAutoUpdateRetryUtc = DateTimeOffset.UtcNow.AddMinutes(30);
                Log.Fail($"BWIKI 自动更新（{reason}）写入失败：{applied.Error}");
                return;
            }

            DataUpdateHistory.Record(_configPath, "自动更新", scan, applied);
            var charNames = string.Join("、", scan.NewCharacters.Keys);
            var itemNames = string.Join("、", scan.NewItems.Select(x => x.Name));
            Log.Info($"BWIKI 自动更新（{reason}）已默认导入：角色 +{applied.AddedCharacters}（{(charNames.Length == 0 ? "无" : charNames)}），"
                     + $"物品 +{applied.AddedItems}（{(itemNames.Length == 0 ? "无" : itemNames)}）");

            await _app.Dispatcher.InvokeAsync(() =>
            {
                if (_shuttingDown) return;
                ReloadConfig(_clock.NowMs);
                RefreshControlCenter();
                ShowToast($"功能 数据自动更新：新增角色 {applied.AddedCharacters} 名、物品 {applied.AddedItems} 件");
            });
        }
        catch (Exception e)
        {
            _nextAutoUpdateRetryUtc = DateTimeOffset.UtcNow.AddMinutes(30);
            Log.Warn($"BWIKI 自动更新（{reason}）异常：{e.Message}");
        }
        finally
        {
            DataUpdateHistory.EndScan();
        }
    }

    private void OpenDeveloperSection(DeveloperSection section)
    {
        var wasPinned = _pinOverlay;
        _pinOverlay = true;

        try
        {
            var win = new DeveloperModeDialog(_configPath, S, _overlay, section);
            AttachOwner(win);
            CenterOnGame(win);
            win.Saved += () => ReloadConfig(_clock.NowMs);
            win.ShowDialog();
        }
        catch (Exception e)
        {
            Log.Fail($"打开高级配置窗（{section}）失败：{e.GetType().Name}: {e.Message}");
        }
        finally
        {
            _pinOverlay = wasPinned;
            _overlay.SetDeveloperScanRegion(null);
            _overlay.SetDeveloperPartyRegion(null);
        }
    }

    /// <summary>让子弹窗以「时序助手」主界面为 Owner，保证子弹窗永远浮在主界面上方，不会互相遮挡。</summary>
    private void AttachOwner(Window child)
    {
        if (_controlCenter is { IsLoaded: true, IsVisible: true } cc && !ReferenceEquals(cc, child))
        {
            child.Owner = cc;
        }
    }

    /// <summary>
    /// 入口提示：这个动作现在绑了哪个键就报哪个键（没绑就只说主界面入口）。
    /// </summary>
    private string EntryHint(string id, string trayEntry)
    {
        var vk = Hotkeys.VkOf(S.Hotkeys, id);
        return vk == Hotkeys.None ? trayEntry : $"{trayEntry} / {Hotkeys.Name(vk)}";
    }

    /// <summary>数值覆盖窗：改完直接写盘 + 重载，不用重启。</summary>
    private void OpenSkillTimeEditor()
    {
        if (_timeEditor is not null)
        {
            Raise(_timeEditor);
            return;
        }

        var win = new SkillTimeEditor(_configPath, _engine.Config, _engine.Config.FindSlot(_engine.ActiveSlot)?.Character);
        AttachOwner(win);
        CenterOnGame(win);
        _timeEditor = win;   // 必须回写字段，否则判空永远为 null，重复按热键会一直新开第二个
        win.Changed += () => ReloadConfig(_clock.NowMs);

        win.Closed += (_, _) =>
        {
            _timeEditor = null;
            Reposition();
        };
        win.Show();
        Raise(win);
        Log.Info($"打开数值覆盖窗（{EntryHint("skillTime", "时序助手「修改技能时间」")}）");
    }

    /// <summary>
    /// 读队伍栏四行名字：按号位攒票，认得出的号位直接写进 team，认不出的**弹框问那一行是谁**
    /// （是别的角色就从名单里选，是主角就填名字选元素），问完一次写完。
    /// 认错人比不认错更糟 —— 所以匹配器不确定就不写，弹框被取消就整组保持原样。
    /// **只有托盘那一项和 F11 会调它**：程序自己不会定时去读队伍栏（用户 2026-10-17 明确要求的）。
    /// </summary>
    /// <summary>
    /// 定时自动检查队伍（**全程静默**）。
    ///
    /// 用户 2026-10-18 定的规矩：**队伍没变、或检测不到 ⇒ 一点提示都不给**；
    /// 只有确认成员真的变了才写配置并重载。绝不弹窗（那会打断游戏）、绝不出气泡。
    ///
    /// 省资源的关键：先比指纹（抓屏+缩放约 10ms），只有队伍栏真变了才跑 OCR（120~400ms）。
    /// 切人时队伍栏文字不变、只是高亮换位，这一步能滤掉绝大多数无谓的 OCR。
    /// </summary>
    /// <summary>
    /// 识别完队伍后，顺手把"当前是几号位"也定下来。
    ///
    /// 用户 2026-10-18 的要求：站在 3 号位钟离身上放 E，程序却记到 1 号位去了
    /// （因为 ActiveSlot 一直是配置里的 initialSlot）。
    /// **必须放在 ReloadConfig 之后调**——重载会把 ActiveSlot 重置回 initialSlot。
    /// </summary>
    /// <returns>队伍栏这一帧四行是不是都画出来了（false = 加载中/切屏/半张，别拿它当判据）。</returns>
    private bool AdoptDetectedActiveSlot(int x, int y, int w, int h)
    {
        var slots = Math.Max(1, S.SwitchKeys.Count);
        var state = PartyScanner.InspectPartyBar(x, y, w, h, slots);
        var active = state.ActiveSlot;

        if (active is not { } slot || slot == _engine.ActiveSlot)
        {
            return state.Visible;
        }

        // 刚按过切人键 ⇒ 画面判据先让位（见 _slotKeyGuardUntilMs 的说明）：
        // 此刻抓到的还是切人动画前的旧画面，让它改号位会把这一按（和后面几秒内的按键）记到旧角色头上。
        if (_clock.NowMs < _slotKeyGuardUntilMs)
        {
            if (_lastSlotGuardLogMs != _slotKeyGuardUntilMs)
            {
                _lastSlotGuardLogMs = _slotKeyGuardUntilMs;
                Log.Info($"画面判据让位：刚按过切人键，{(_slotKeyGuardUntilMs - _clock.NowMs)}ms 内不覆盖号位（现在是 {_engine.ActiveSlot} 号）");
            }

            return state.Visible;
        }

        _engine.SetActiveSlot(slot, _clock.NowMs);
        Log.Info($"当前号位设为 {slot} 号（{_engine.Config.Team.ElementAtOrDefault(slot - 1)}）");
        return state.Visible;
    }

    /// <summary>下拉里选了新的检测间隔：写盘并立即生效。</summary>
    private void SetTeamAutoInterval(int seconds)
    {
        var r = ConfigWriter.WriteTeamScanIntervalFile(_configPath, seconds);

        if (!r.Ok)
        {
            Log.Warn($"写队伍自动检测档位失败：{r.Error}");
            RefreshControlCenter();
            return;
        }

        S.TeamScanIntervalSec = seconds;
        RefreshControlCenter();
        _lastTeamAutoCheckMs = 0;   // 换档后立刻按新间隔算，不用等旧的那个周期走完
        Log.Info(seconds <= 0 ? "队伍自动检测已关闭" : $"队伍自动检测改为每 {seconds} 秒");
    }

    /// <summary>托盘/热键切换「按 F 点击黄圈」：写盘后才改内存，失败就拨回原状态。</summary>
    private void ApplyFClickConfirm(bool want)
    {
        var r = ConfigWriter.WriteFClickConfirmFile(_configPath, want);

        if (!r.Ok)
        {
            Log.Warn($"写「F 键点击确认」开关失败：{r.Error}");
            ShowToast("功能 F 键点击确认：保存失败（详见日志）");
            RefreshControlCenter();
            return;
        }

        S.FClickConfirm = want;
        RefreshControlCenter();
        ShowToast($"功能 F 键点击确认：{(want ? "开启" : "关闭")}");
        Log.Info(want
            ? "F 键点击确认：已开（固定位置认到金环+暗心+深色按钮底才会点）"
            : "F 键点击确认：已关");
    }

    /// <summary>「系统设置」→「开机自启」：写 HKCU 的 Run 项，不碰计划任务/系统目录。</summary>
    private void ApplyAutoStart(bool want)
    {
        if (!AutoStart.TrySet(want, out var error))
        {
            Log.Warn($"写开机自启失败：{error}");
            ShowToast("功能 开机自启：设置失败（详见日志）");
            RefreshControlCenter();
            return;
        }

        RefreshControlCenter();
        ShowToast($"功能 开机自启：{(want ? "开启" : "关闭")}");
        Log.Info(want
            ? $"开机自启：已开启（{AutoStart.Command ?? "路径未知"}）"
            : "开机自启：已关闭（只删本程序的 Run 值）");
    }

    /// <summary>
    /// 开机自启状态。存量值指向的不是当前 exe（程序搬过家）时刷新成当前路径 ——
    /// 否则菜单上写着「已开」，开机启动的却是旧位置。
    /// </summary>
    private void RefreshAutoStart()
    {
        var current = AutoStart.Command;

        if (!string.IsNullOrWhiteSpace(current)
            && !AutoStartCommand.Matches(current, Environment.ProcessPath))
        {
            var old = current;

            if (AutoStart.TrySet(true, out var error))
            {
                current = AutoStart.Command;
                Log.Info($"开机自启：原来指向旧位置（{old}），已刷新为当前 exe");
            }
            else
            {
                Log.Warn($"开机自启：原来指向旧位置（{old}），刷新失败：{error}");
            }
        }

        var enabled = !string.IsNullOrWhiteSpace(current);
        RefreshControlCenter();
        Log.Info(enabled ? $"开机自启：已开（{current}）" : "开机自启：未开启");
    }

    /// <summary>
    /// F 黄圈确认的入口：把截图/识别/点击丢到后台线程，键盘泵不在这里做任何耗时操作。
    /// 120ms 防抖 + 600ms 点击冷却 + 单飞标志，连按 F 不会堆任务、不会连点同一个弹窗。
    /// </summary>
    private void QueueQuickConfirm()
    {
        var now = _clock.NowMs;

        if (now - _lastFCheckMs < 120 || now - Volatile.Read(ref _lastFClickMs) < 600)
        {
            return;
        }

        _lastFCheckMs = now;

        if (Interlocked.CompareExchange(ref _quickConfirmBusy, 1, 0) != 0)
        {
            return;
        }

        Task.Run(() =>
        {
            try
            {
                var (clicked, detail) = _quickConfirm.TryClick(S.GameProcesses, S.FClickAnchors);

                if (clicked)
                {
                    Volatile.Write(ref _lastFClickMs, _clock.NowMs);
                    Log.Info($"F 黄圈确认：{detail}");
                }
                else if (_clock.NowMs - _lastFLogMs > 5000)
                {
                    _lastFLogMs = _clock.NowMs;
                    Log.Info($"F 黄圈确认：{detail}");
                }
            }
            catch (Exception e)
            {
                Log.Warn($"F 黄圈确认失败：{e.Message}");
            }
            finally
            {
                Volatile.Write(ref _quickConfirmBusy, 0);
            }
        });
    }

    /// <summary>托盘「更多」里的「屏幕下方提示显示」开关：只控制画面提示，日志照写。</summary>
    private void ApplyShowToast(bool want)
    {
        var r = ConfigWriter.WriteShowToastFile(_configPath, want);

        if (!r.Ok)
        {
            Log.Warn($"写「屏幕下方提示显示」开关失败：{r.Error}");
            RefreshControlCenter();
            return;
        }

        S.ShowToast = want;
        RefreshControlCenter();

        if (!want)
        {
            // 关掉时把正在显示的提示立刻收走，不要等它自然消失。
            _teamToast = null;
            _toastFrames = 0;
            _toastVisibleMs = 0;
            _toastLastRenderMs = 0;
            Log.Info("屏幕下方提示显示：已关（当前提示已清掉）");
            return;
        }

        ShowToast("功能 屏幕下方提示显示：开启");
        Log.Info("屏幕下方提示显示：已开");
    }

    /// <summary>「登录自动签到」：未登录先登录；已登录时只显示状态，未签到就补签一次。</summary>
    private void OnMiyousheClicked()
    {
        if (_miyoushe is null)
        {
            return;
        }

        if (!_miyoushe.IsLoggedIn)
        {
            OpenMiyousheLogin();
            return;
        }

        if (_miyoushe.IsSignedToday(DateTime.Now))
        {
            ShowToast("功能 自动签到：今日已签到");
            Log.Info($"米游社签到：今日已签到（{_miyoushe.DisplayName} / {_miyoushe.State.Uid}）");
            return;
        }

        _ = SignMiyousheAsync("手动", checkStatusFirst: false);
    }

    /// <summary>米游社 App 扫码登录（获取长期 SToken，便笺走 widget/v2 小组件接口免 1034）。</summary>
    private void OpenMiyousheLogin()
    {
        if (_miyoushe is null)
        {
            return;
        }

        if (_miyousheQrWin is not null)
        {
            Raise(_miyousheQrWin);
            return;
        }

        var win = new MiyousheQrLoginWindow(_miyoushe);
        AttachOwner(win);
        CenterOnGame(win);
        _miyousheQrWin = win;
        win.Closed += (_, _) => _miyousheQrWin = null;

        try
        {
            win.ShowDialog();
        }
        catch (Exception e)
        {
            Log.Warn($"打开米游社扫码登录窗失败：{e.Message}");
            return;
        }
        finally
        {
            _miyousheQrWin = null;
        }

        if (win.SavedOk)
        {
            AfterMiyousheLogin();
        }
        else if (win.LoggedOut)
        {
            AfterMiyousheLogout();
        }
    }

    private void AfterMiyousheLogin()
    {
        if (_miyoushe is null)
        {
            return;
        }

        _miyousheExpiredNotifiedDate = "";
        _dailyNote = null;
        _dailyNoteStatus = null;
        _dailyNoteNeedVerify = false;
        _resinNotifiedForHigh = false;
        UpdateMiyousheTray();
        ShowToast($"功能 自动签到：已登录 {_miyoushe.DisplayName}");
        Log.Info($"米游社登录成功：{_miyoushe.DisplayName} / UID {_miyoushe.State.Uid} / {_miyoushe.State.Region}");
        _ = SignMiyousheAsync("登录后", checkStatusFirst: true);
        _ = RefreshDailyNoteAsync("登录后", manual: false);
    }

    private void AfterMiyousheLogout()
    {
        _dailyNote = null;
        _dailyNoteStatus = null;
        _dailyNoteLoading = false;
        _dailyNoteNeedVerify = false;
        _resinNotifiedForHigh = false;
        _tray?.SetTooltipStatus(null);
        RefreshControlCenter();
        ShowToast("功能 自动签到：已退出登录");
        Log.Info("米游社登录已退出");
    }

    /// <summary>每分钟看一次日期/状态：过了 12 点会自动重新签；同时按设定间隔（默认 30 分钟）自动更新实时便笺并推算当前树脂。</summary>
    private void CheckMiyousheDaily(string reason)
    {
        if (_miyoushe is null)
        {
            return;
        }

        if (!_miyoushe.IsLoggedIn)
        {
            RefreshControlCenter();
            return;
        }

        if (_dailyNote is { } cachedNote)
        {
            UpdateDailyNoteIndicators(cachedNote);
        }

        var intervalMinutes = S.DailyNoteRefreshMinutes;
        // 待人机验证期间反复请求只会加重风控：退避到至少 2 小时一次，用户点「人机验证」后立即恢复
        if (_dailyNoteNeedVerify && intervalMinutes > 0)
        {
            intervalMinutes = Math.Max(intervalMinutes, 120);
        }

        if (intervalMinutes > 0 && (DateTimeOffset.UtcNow - _lastDailyNotePollUtc).TotalMinutes >= intervalMinutes)
        {
            _ = RefreshDailyNoteAsync(reason == "启动" ? "启动" : "定时", manual: false);
        }

        var signed = _miyoushe.IsSignedToday(DateTime.Now);
        RefreshControlCenter();

        if (signed)
        {
            return;
        }

        var today = DateTime.Now.ToString("yyyy-MM-dd");

        if (_miyoushe.State.AttemptDate == today
            && _miyoushe.State.AttemptsToday >= MiyousheService.MaxAttemptsPerDay)
        {
            return;
        }

        _ = SignMiyousheAsync(reason, checkStatusFirst: true);
    }

    private void UpdateMiyousheTray()
    {
        RefreshControlCenter();
    }

    /// <summary>
    /// Cookie 已过期：强制提示一次，**不受「屏幕下方提示显示」开关影响**
    /// （用户 2026-10-25 要求；不预存到期时间，只在接口确认过期时提示）。
    /// </summary>
    private void NotifyMiyousheExpired()
    {
        var today = DateTime.Now.ToString("yyyy-MM-dd");

        if (_miyousheExpiredNotifiedDate == today)
        {
            return;
        }

        _miyousheExpiredNotifiedDate = today;
        ShowToastForced("自动签到cookie已过期");
        Log.Warn("米游社 Cookie 已过期：自动签到已暂停，请在时序助手「系统设置 → 米游社」重新登录");
    }

    private async Task SignMiyousheAsync(string reason, bool checkStatusFirst)
    {
        if (_miyoushe is null || Interlocked.Exchange(ref _miyousheBusy, 1) != 0)
        {
            return;
        }

        try
        {
            if (checkStatusFirst)
            {
                var status = await _miyoushe.GetStatusAsync();

                if (status.Ok)
                {
                    Log.Info($"米游社签到状态（{reason}）：{status.Message}");
                    UpdateMiyousheTray();
                }
                else if (status.NeedLogin)
                {
                    Log.Warn($"米游社登录已失效（{reason}）：{status.Message}");
                    NotifyMiyousheExpired();
                    UpdateMiyousheTray();
                    return;
                }

                if (status.Ok && status.Signed)
                {
                    ShowToast("功能 自动签到：今日已签到");
                    return;
                }
            }

            var result = await _miyoushe.SignAsync();
            Log.Info($"米游社签到（{reason}）：{result.Message}");
            ShowToast($"功能 自动签到：{result.Message}");
            UpdateMiyousheTray();

            if (result.NeedLogin)
            {
                Log.Warn("米游社登录已失效：请在时序助手「系统设置 → 米游社」重新登录");
                NotifyMiyousheExpired();
            }
        }
        catch (Exception e)
        {
            Log.Warn($"米游社签到异常：{e.Message}");
        }
        finally
        {
            Interlocked.Exchange(ref _miyousheBusy, 0);
        }
    }

    /// <summary>托盘/热键切换「自动拾取」：写盘后才改内存，失败就拨回原状态。不开启自动拾取时快速连捡不生效。</summary>
    private void ApplyAutoPick(bool want)
    {
        var r = ConfigWriter.WriteAutoPickFile(_configPath, want, S.AutoPickTestOnly, S.AutoPickFastChain,
            S.AutoPickPressCooldownMs, S.AutoPickSameNameGuardMs,
            S.AutoPickManualWhitelist, S.AutoPickBlacklist);

        if (!r.Ok)
        {
            Log.Warn($"写「自动拾取」开关失败：{r.Error}");
            ShowToast("功能 自动拾取：保存失败（详见日志）");
            RefreshControlCenter();
            return;
        }

        S.AutoPick = want;
        RefreshControlCenter();

        if (!want)
        {
            _autoPick?.Stop();
            ShowToast("功能 自动拾取：关闭");
            return;
        }

        _autoPick?.Start(S.AutoPickTestOnly, S.AutoPickFastChain,
            S.AutoPickPressCooldownMs, S.AutoPickSameNameGuardMs, S.AutoPickFMatchThreshold,
            S.AutoPickWhitelist, S.AutoPickBlacklist, AutoPickTuning.FromSettings(S));

        if (S.AutoPickTestOnly)
        {
            ShowToast("功能 自动拾取：开启（测试模式，只识别不按 F）");
        }
        else if (S.AutoPickWhitelist.Count == 0)
        {
            ShowToast("功能 自动拾取：开启（白名单为空，不会按 F）");
        }
        else
        {
            ShowToast("功能 自动拾取：开启");
        }
    }

    /// <summary>切换快速连捡：自动拾取开启时生效；开启快速连捡后自动拾取的参数失效，只识别可拾取物品并直接连发 10 次 F。</summary>
    private void ApplyAutoPickFastChain(bool want)
    {
        var r = ConfigWriter.WriteAutoPickFile(_configPath, S.AutoPick, S.AutoPickTestOnly, want,
            S.AutoPickPressCooldownMs, S.AutoPickSameNameGuardMs,
            S.AutoPickManualWhitelist, S.AutoPickBlacklist);

        if (!r.Ok)
        {
            Log.Warn($"写「快速连捡」失败：{r.Error}");
            ShowToast("功能 快速连捡：保存失败（详见日志）");
            RefreshControlCenter();
            return;
        }

        S.AutoPickFastChain = want;
        RefreshControlCenter();

        if (_autoPick is not null && _autoPick.Running)
        {
            _autoPick.Update(S.AutoPickTestOnly, want,
                S.AutoPickPressCooldownMs, S.AutoPickSameNameGuardMs, S.AutoPickFMatchThreshold,
                S.AutoPickWhitelist, S.AutoPickBlacklist, AutoPickTuning.FromSettings(S));
        }

        ShowToast($"功能 快速连捡：{(want ? "开启" : "关闭")}");
        Log.Info(want
            ? "快速连捡：已开（识别命中白名单后直接每 10ms 按一次 F、共 10 次；自动拾取防呆与复核参数失效）"
            : "快速连捡：已关（恢复使用自动拾取参数逐件识别）");
    }

    /// <summary>自动拾取名单窗（内置只读页 / 手动+黑名单页，同一扇窗）。</summary>
    private void OpenPickLists(bool manual)
    {
        if (_pickLists is not null)
        {
            _pickLists.ShowPage(manual);
            Raise(_pickLists);
            return;
        }

        var win = new AutoPickLists(_configPath, S,
            () => (S.AutoPick, S.AutoPickTestOnly, S.AutoPickFastChain,
                S.AutoPickPressCooldownMs, S.AutoPickSameNameGuardMs), manual);
        AttachOwner(win);
        CenterOnGame(win);
        _pickLists = win;
        win.Saved += () => ReloadConfig(_clock.NowMs);
        win.Closed += (_, _) => _pickLists = null;
        win.Show();
        Raise(win);   // 新窗也要抢到最前：Topmost 在独占全屏/其它置顶窗下不一定自己浮上来
        Log.Info("打开自动拾取名单（内置只读页 / 手动+黑名单页，入口：时序助手「自动拾取」）");
    }

    /// <summary>
    /// 把队伍里认出来的主角名（玩家自己起的那串，比如「失序」）换成能取到数值的键（水主/火主…）。
    ///
    /// 不换的话那一号位写盘会被数值表拦下（"这几个名字在数值表里查不到"），整队都写不进去。
    /// 手动识别（F11）和自动检查两条路都要走这一步 —— 原来只有手动那条有，
    /// 于是"换了个带主角的队伍"时自动检查永远写不成功、提示永远不弹（2026-10-19）。
    /// 元素没选时键是空的，直接不换：写了空名字同样写不进盘，不如保持原样（手动那条路会提示去选元素）。
    /// </summary>
    private void ApplyTravelerKey(string[] names, string? travelerName = null, string? travelerElement = null)
    {
        var name = (travelerName ?? S.TravelerName).Trim();
        var key = new Settings { TravelerElement = (travelerElement ?? S.TravelerElement).Trim() }.TravelerTeamKey;

        if (name.Length == 0 || key.Length == 0)
        {
            return;
        }

        for (var i = 0; i < names.Length; i++)
        {
            if (names[i] == name)
            {
                names[i] = key;
            }
        }
    }

    private async Task AutoCheckTeam()
    {
        if (!TryBeginScan())
        {
            return;
        }

        try
        {
            var rect = GameWindow.RectOf(GameWindow.FindByProcess(S.GameProcesses));

            if (rect is null)
            {
                return;
            }

            var (x, y, w, h) = rect.Value;
            var slots = Enumerable.Range(1, Math.Max(1, S.SwitchKeys.Count)).ToList();

            // 先跟一次当前号位，而且**不看队伍有没有变**。
            // 用户切人不一定按 1/2/3/4（可以鼠标点、滚轮切），那样 ActiveSlot 就停在旧值，
            // 他站在 3 号位放 E 全记到 1 号位去（2026-10-18："我是3号位"）。
            // **这一步会改引擎状态，必须回 UI 线程**：以前整段都在线程池上，和 Render/Cast
            // 并发改 _states，偶发丢条/日志刷「Collection was modified」。
            var barVisible = await _app.Dispatcher.InvokeAsync(() => AdoptDetectedActiveSlot(x, y, w, h));

            var snap = PartyScanner.Snapshot(x, y, w, h, slots.Count);

            if (snap is null)
            {
                // 抓不到（窗口最小化/切换中）：不能把指纹写成 null —— Diff(null, …) 恒等于 1，
                // 之后每一轮都会判"画面变了"再白跑一次 OCR。保留旧指纹，直接跳过。
                return;
            }

            if (PartyScanner.Diff(_teamFingerprint, snap) < 0.08)
            {
                _teamFingerprintFailures = 0;
                return;
            }

            if (!barVisible)
            {
                // 队伍栏还没画全 ⇒ 条带上读不出字，这套 OCR 必然是空的（真机一次约 0.57s，
                // 2026-10-21 一天白跑 1751 次、日志刷了 7700 多行）。这一轮直接跳过，
                // 也不提交指纹：等它画全之后还要再判一次。
                if (_clock.NowMs - _lastTeamNotReadyMs > 30_000)
                {
                    _lastTeamNotReadyMs = _clock.NowMs;
                    Log.Info("队伍栏还没画全（加载中/切屏），这一轮不做识别");
                }

                return;
            }

            Log.Info("队伍栏画面变了，自动识别一次");

            var result = await PartyScanner.Scan(_engine.Config, x, y, w, h);

            if (result.Rows.Count == 0)
            {
                TeamScanFailed(snap, "这次 OCR 一行都没读到");
                return;
            }

            var voter = new TeamScanVoter();
            var rows = ScanRows(result.Rows);

            if (!voter.Feed(rows))
            {
                TeamScanFailed(snap, "整帧没读到汉字（画面还没就绪）");
                return;
            }

            // 有认不出的号位、或两个号位读成同一个人，就整组放弃：自动检查不能弹窗问人，
            // 也不能把一半对一半错的队伍写进去。
            if (voter.Decide(slots).Verdict != ScanVerdict.Apply)
            {
                TeamScanFailed(snap, "有号位认不出来，或两个号位读成了同一个人");
                return;
            }

            // 有行是**模糊命中**（错/漏一两个字）时再读一帧确认：单帧的"首字对上差两个字"
            // 足够凑出一个 Ok，但不足以证明就是这个人。两帧读出同一组名字才写盘。
            if (rows.Any(r => r.Ok && r.Distance > 0))
            {
                await Task.Delay(Math.Max(150, S.TeamScanRetryMs));
                var again = await PartyScanner.Scan(_engine.Config, x, y, w, h);

                if (again.Rows.Count == 0
                    || !voter.Feed(ScanRows(again.Rows))
                    || voter.Decide(slots).Verdict != ScanVerdict.Apply)
                {
                    TeamScanFailed(snap, "有行是模糊认出来的，第二帧没有确认");
                    return;
                }
            }

            var names = new string[slots.Count];

            foreach (var (slot, name) in voter.Resolved)
            {
                if (slot >= 1 && slot <= names.Length)
                {
                    names[slot - 1] = name;
                }
            }

            // 主角名要换成「水主」这种能取到数值的键再写盘 —— 手动识别（F11）一直有这一步，
            // 自动检查漏了：新队伍里带主角时，写盘被"这几个名字在数值表里查不到：失序"拦下，
            // 配置永远写不进去 ⇒ 队伍提示也就永远不会弹（2026-10-19 用户："换了个队伍半天没提示"）。
            await _app.Dispatcher.InvokeAsync(() => ApplyTravelerKey(names));

            var current = await _app.Dispatcher.InvokeAsync(() => _engine.Config.Team.ToArray());

            if (names.Any(string.IsNullOrEmpty))
            {
                TeamScanFailed(snap, "主角名字设了但元素没选，team 里会写成空");
                return;
            }

            if (names.SequenceEqual(current))
            {
                _teamFingerprint = snap;
                _teamFingerprintFailures = 0;
                Log.Info($"队伍自动检查：识别结果与当前配置一致 {string.Join(" / ", names)}");
                return;
            }

            var known = await _app.Dispatcher.InvokeAsync(() => _engine.Config.Characters.Keys.ToList());
            var written = ConfigWriter.WriteTeamFile(_configPath, names, known);

            if (!written.Ok)
            {
                // 同一个失败每 5 秒刷一条会把别的诊断信息淹掉，同样的话一分钟只记一次
                if (written.Error != _lastTeamWriteError || _clock.NowMs - _lastTeamWriteErrorMs > 60_000)
                {
                    _lastTeamWriteError = written.Error;
                    _lastTeamWriteErrorMs = _clock.NowMs;
                    Log.Warn($"队伍自动检查：写配置失败 {written.Error}（同样的话一分钟内不再重复）");
                }

                TeamScanFailed(snap, "写配置失败");
                return;
            }

            Log.Info($"队伍自动识别：{string.Join(" / ", current)} → {string.Join(" / ", names)}");
            _teamFingerprint = snap;
            _teamFingerprintFailures = 0;

            // 重载配置、重新判定当前号位、弹提示都要在 UI 线程做（ApplySettings 会动热键表/采样器/托盘）。
            await _app.Dispatcher.InvokeAsync(() =>
            {
                ReloadConfig(_clock.NowMs);
                AdoptDetectedActiveSlot(x, y, w, h);
                ShowTeamToast(names);
            });
        }
        catch (Exception e)
        {
            Log.Warn($"队伍自动检查异常：{e.Message}");
        }
        finally
        {
            EndScan();
        }
    }

    /// <summary>
    /// 自动检查失败时先别吞掉新指纹：留着一会儿重试，否则同一帧只要 OCR 失败一次就再也不会重试。
    /// 连错 3 次才认输、把指纹推进到新画面（等下一次画面变化），避免对着读不出来的画面每 5 秒烧一次 OCR。
    /// 只被 AutoCheckTeam 调用（线程池单线程），不需要锁。
    /// </summary>
    private void TeamScanFailed(byte[] snap, string reason)
    {
        _teamFingerprintFailures++;

        if (_teamFingerprintFailures < 3)
        {
            Log.Info($"队伍自动检查：{reason}，保留旧指纹，下一轮再试（第 {_teamFingerprintFailures}/3 次）");
            return;
        }

        _teamFingerprintFailures = 0;
        _teamFingerprint = snap;
        Log.Info($"队伍自动检查：{reason}，连续 3 次没结果，等画面下次变化再试");
    }

    private async Task RescanTeam()
    {
        if (!TryBeginScan())
        {
            Log.Info("队伍识别：已有一次识别在进行（自动检查或上一次 F11），这一下忽略");
            return;
        }

        try
        {
            var rect = GameWindow.RectOf(GameWindow.FindByProcess(S.GameProcesses));

            if (rect is null)
            {
                Log.Warn("队伍识别：没找到游戏窗口，保持原配置");
                _tray?.Notify("没找到游戏窗口", "请先切到原神窗口（无边框/窗口化）再点一次。", true);
                return;
            }

            var (x, y, w, h) = rect.Value;

            // 换人动画那几帧队伍栏正在缩放/高亮，OCR 会读成「邓 牮 妮 莎」「、 妮 特」这种半截字（真机日志里就这么糊）。
            // 真机单行读空的比例是 27%，所以这里**不再要求某一帧四行全对**：每个号位各自攒票，
            // 任一帧认出过就算数。整帧一个汉字都没有（切场景/加载那一瞬）不算一次重试，但总次数要封顶。
            var slots = Enumerable.Range(1, Math.Max(1, S.SwitchKeys.Count)).ToList();
            var voter = new TeamScanVoter();
            var want = Math.Max(1, S.TeamScanAttempts);
            var frames = 0;

            for (var spin = 0; spin < want * 4 && frames < want; spin++)
            {
                var result = await PartyScanner.Scan(_engine.Config, x, y, w, h);

                if (result.Rows.Count == 0)
                {
                    _tray?.Notify("这台机器用不了自动识别", PartyScanner.UnavailableReason + "。", true);
                    return;
                }

                if (!voter.Feed(ScanRows(result.Rows)))
                {
                    Log.Info($"队伍识别：这一次整帧没读到任何汉字（画面还没就绪），不算一次重试，等 {S.TeamScanRetryMs}ms 再来");
                    await Task.Delay(S.TeamScanRetryMs);
                    continue;
                }

                frames++;
                var mid = voter.Decide(slots);

                if (mid.Verdict == ScanVerdict.Apply)
                {
                    break;
                }

                if (frames < want)
                {
                    Log.Info($"队伍识别已读 {frames} 帧，还差 {string.Join("、", mid.Slots)} 号位，等 {S.TeamScanRetryMs}ms 再补一帧");
                    await Task.Delay(S.TeamScanRetryMs);
                }
            }

            if (frames == 0)
            {
                Log.Warn("队伍识别：连着几帧一个汉字都没读到（游戏没在前台？正在切场景？），保持原配置");
                _tray?.Notify("没读到队伍栏", "画面里一个名字都没认出来。等人物站定、HUD 出来了" + RescanHint + "。", true);
                return;
            }

            var decision = voter.Decide(slots);
            var names = new string[slots.Count];

            foreach (var (slot, name) in voter.Resolved)
            {
                if (slot >= 1 && slot <= names.Length)
                {
                    names[slot - 1] = name;
                }
            }

            var travelerName = S.TravelerName.Trim();
            var travelerElement = S.TravelerElement.Trim();

            if (decision.Verdict == ScanVerdict.AskUser)
            {
                // 认不出的每一行都问一次，两条路都给：可能是主角（名字玩家自己起），
                // 也可能是别的角色被云特效压糊 —— 以前只弹主角窗，用户点取消就等于整队识别失败。
                foreach (var slot in decision.Slots)
                {
                    var dialog = new RowOwnerDialog(slot, voter.RawOf(slot), voter.ReasonOf(slot),
                        travelerName, travelerElement, OwnerChoices());
                    CenterOnGame(dialog);

                    if (dialog.ShowDialog() != true || dialog.Chosen == RowOwnerDialog.Answer.None)
                    {
                        Log.Info($"队伍识别停在 {slot} 号位：那一行没确认，整组保持原配置 {string.Join(" / ", _engine.Config.Team)}");
                        return;
                    }

                    if (dialog.Chosen == RowOwnerDialog.Answer.Traveler)
                    {
                        travelerName = dialog.ChosenName;
                        travelerElement = dialog.ChosenElement;
                        names[slot - 1] = new Settings { TravelerElement = travelerElement }.TravelerTeamKey;
                        Log.Info($"{slot} 号位按主角记下：游戏里叫「{travelerName}」→ 按 {travelerElement}主 取数值");
                    }
                    else
                    {
                        names[slot - 1] = dialog.ChosenCharacter;
                        Log.Info($"{slot} 号位按你指的角色写成 {dialog.ChosenCharacter}");
                    }
                }
            }

            // 认出来的主角名字要换成「水主」这种能取到数值的键，否则那一号位查表会落空
            ApplyTravelerKey(names, travelerName, travelerElement);

            if (names.Any(string.IsNullOrEmpty))
            {
                Log.Warn($"主角名字设好了但元素没选（team 里会写成空）：请先在时序助手「技能与队伍 → 主角设置」把元素选上");
                return;
            }

            if (names.SequenceEqual(_engine.Config.Team))
            {
                Log.Info($"队伍识别：与当前配置一致 {string.Join(" / ", names)}，不动文件");
                ShowTeamToast(names);
                return;
            }

            // team 和主角设置一次写完：弹框里可能两样都答了，分两次写会留两份 .bak（后一份盖掉前一份）
            var written = ConfigWriter.WriteTeamAndTravelerFile(_configPath, names, _engine.Config.Characters.Keys.ToList(),
                travelerName, travelerElement);

            if (!written.Ok)
            {
                Log.Fail($"队伍识别：写配置失败 {written.Error}");
                _tray?.Notify("写配置失败", written.Error ?? "未知原因", true);
                return;
            }

            Log.Info($"队伍识别成功：team 改为 {string.Join(" / ", names)}"
                + (travelerName != S.TravelerName.Trim() || travelerElement != S.TravelerElement.Trim()
                    ? $"，主角设置改为「{travelerName}」/ {(travelerElement.Length == 0 ? "没选元素" : travelerElement)}"
                    : "")
                + "（原配置已备份 characters.json.bak）");
            ReloadConfig(_clock.NowMs);
            AdoptDetectedActiveSlot(x, y, w, h);
            ShowTeamToast(names);
        }
        catch (Exception e)
        {
            Log.Fail($"队伍识别异常：{e}");
        }
        finally
        {
            EndScan();
        }
    }

    private static List<ScanRow> ScanRows(IReadOnlyList<PartyScanner.Row> rows)
        => rows.Select(r => new ScanRow(r.Slot, r.Raw, r.Match.Ok, r.Match.Distance, r.Match.Reason, r.Match.Name)).ToList();

    /// <summary>弹框里「是其他角色」那条路能选的人：用画面上的短名（旅行者/水 → 水主），和 team 里存的写法一致；按拼音排。</summary>
    private List<string> OwnerChoices() => CharacterNames.SortedByPinyin(_engine.Config.Characters.Keys.Select(CharacterNames.Display));

    /// <summary>
    /// 托盘那个「主角信息修改」：只走主角那条路，写完立刻生效。
    /// 识别流程里认不出的行用的是 <see cref="RowOwnerDialog"/>（两条路都给），不经过这里。
    /// </summary>
    private void OpenTravelerSettings()
    {
        // 模态窗也只允许一个：已经开着就直接忽略重复触发，不往上叠第二个
        if (_travelerOpen)
        {
            return;
        }

        _travelerOpen = true;
        try
        {
            var dialog = new RowOwnerDialog(0, null, "", S.TravelerName, S.TravelerElement, OwnerChoices());
            AttachOwner(dialog);
            CenterOnGame(dialog);

            if (dialog.ShowDialog() != true || dialog.Chosen != RowOwnerDialog.Answer.Traveler)
            {
                Log.Info("主角设置窗被取消，配置没动");
                return;
            }

            var written = ConfigWriter.WriteTravelerFile(_configPath, dialog.ChosenName, dialog.ChosenElement);

            if (!written.Ok)
            {
                Log.Fail($"写主角设置失败，配置未改动：{written.Error}");
                _tray?.Notify("没写进去", written.Error ?? "未知原因", true);
                return;
            }

            Log.Info(dialog.ChosenName.Length == 0
                ? "主角设置已清空（原来：" + S.TravelerName + "/" + S.TravelerElement + "）"
                : $"主角设置已保存：游戏里叫「{dialog.ChosenName}」→ 按 {dialog.ChosenElement}主 取数值（原配置已备份 characters.json.bak）");

            ReloadConfig(_clock.NowMs);
        }
        finally
        {
            _travelerOpen = false;
        }
    }

    /// <summary>
    /// 识别成功后的画面提示：白字压暗底、底部居中、自己消失，不需要谁去点。
    ///
    /// 2026-10-18 用户要求加第二行「当前角色是 N 号位：XXX」—— 当前号位一直没生效，
    /// 靠这一行才能当场看出"到底识没识别到当前在玩谁"。等判据稳了这一行可以考虑拿掉。
    /// </summary>
    private void ShowTeamToast(IReadOnlyList<string> names)
    {
        var slot = _engine.ActiveSlot;
        var who = slot >= 1 && slot <= names.Count ? names[slot - 1] : "";

        ShowToast("队伍 " + string.Join("  ", names.Select((n, i) => $"{i + 1} {n}"))
                  + $"\n当前角色是 {slot} 号位：{(who.Length == 0 ? "（没定下来）" : who)}");
    }

    /// <summary>
    /// 画面底部提示：白字压暗底、自己消失。队伍识别和「功能开关：开启/关闭」共用这一条通道。
    /// 时限从「第一帧真的画在屏幕上」开始按墙钟累计；遮罩没显示时最多挂 20 秒。
    /// </summary>
    private void ShowToast(string text)
    {
        if (!S.ShowToast)
        {
            Log.Info($"画面提示已关闭，不显示：{text}");
            return;
        }

        _teamToast = text;
        _toastFrames = 0;
        _toastVisibleMs = 0;
        _toastLastRenderMs = 0;
        _teamToastDeadlineMs = _clock.NowMs + TeamToastMaxPendingMs;
    }

    /// <summary>不受「屏幕下方提示显示」开关影响的提示，只给必须看到的警告用。</summary>
    private void ShowToastForced(string text)
    {
        _teamToast = text;
        _toastFrames = 0;
        _toastVisibleMs = 0;
        _toastLastRenderMs = 0;
        _teamToastDeadlineMs = _clock.NowMs + TeamToastMaxPendingMs;
        Log.Info($"画面提示（强制） {TeamToastMs / 1000.0:0.0} 秒（按屏幕可见时间）：{text}");
    }

    private const int TeamToastMs = 1500;
    private const int TeamToastMaxPendingMs = 20000;

    /// <summary>CenterScreen 会按「前台窗口所在屏」居中，多屏时会弹到你看不见的屏上，所以显式定到游戏窗口正中。
    /// 游戏最小化时 Windows 会报 (-32000,-32000,0,0)，此时退回主屏居中，绝不把弹窗放到屏幕外。</summary>
    private void CenterOnGame(Window window)
    {
        var rect = GameWindow.RectOf(GameWindow.FindByProcess(S.GameProcesses));
        if (rect is null)
        {
            window.WindowStartupLocation = WindowStartupLocation.CenterScreen;
            return;
        }

        var (x, y, w, h) = rect.Value;
        if (w < 200 || h < 200 || x <= -10000 || y <= -10000)
        {
            window.WindowStartupLocation = WindowStartupLocation.CenterScreen;
            return;
        }

        var left = _overlay.ToDip(x + w / 2d) - (double.IsNaN(window.Width) ? 260 : window.Width / 2d);
        var top = _overlay.ToDip(y + h / 2d) - 160;
        var minLeft = SystemParameters.VirtualScreenLeft;
        var minTop = SystemParameters.VirtualScreenTop;
        var maxLeft = minLeft + SystemParameters.VirtualScreenWidth - 160;
        var maxTop = minTop + SystemParameters.VirtualScreenHeight - 120;

        window.WindowStartupLocation = WindowStartupLocation.Manual;
        window.Left = Math.Clamp(left, minLeft, Math.Max(minLeft, maxLeft));
        window.Top = Math.Clamp(top, minTop, Math.Max(minTop, maxTop));
    }

    /// <summary>窗口已经开过就只把它提到最前：还原最小化、拉回可视屏内、临时置顶、激活并聚焦，绝不 new 第二个。临时置顶结束后还原窗原本的 Topmost。</summary>
    private static void Raise(Window w)
    {
        if (w.WindowState == WindowState.Minimized)
        {
            w.WindowState = WindowState.Normal;
        }

        var minLeft = SystemParameters.VirtualScreenLeft - 100;
        var minTop = SystemParameters.VirtualScreenTop - 100;
        var maxLeft = SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth - 80;
        var maxTop = SystemParameters.VirtualScreenTop + SystemParameters.VirtualScreenHeight - 80;
        if (double.IsNaN(w.Left) || double.IsNaN(w.Top)
            || w.Left < minLeft || w.Top < minTop || w.Left > maxLeft || w.Top > maxTop)
        {
            var wa = SystemParameters.WorkArea;
            var ww = w.ActualWidth > 10 ? w.ActualWidth : (double.IsNaN(w.Width) ? 520 : w.Width);
            var wh = w.ActualHeight > 10 ? w.ActualHeight : (double.IsNaN(w.Height) ? 420 : w.Height);
            w.Left = wa.Left + Math.Max(0, (wa.Width - ww) / 2d);
            w.Top = wa.Top + Math.Max(0, (wa.Height - wh) / 2d);
        }

        var wasTopmost = w.Topmost;
        w.Topmost = true;
        w.Activate();
        w.Focus();
        w.Dispatcher.BeginInvoke(new Action(() => w.Topmost = wasTopmost), DispatcherPriority.Background);
    }

    private DispatcherTimer BuildTimer(int intervalMs, Action tick)
    {
        var timer = new DispatcherTimer(DispatcherPriority.Render)
        {
            Interval = TimeSpan.FromMilliseconds(intervalMs),
        };
        timer.Tick += (_, _) => Safe(tick);
        timer.Start();
        return timer;
    }

    private void Safe(Action action)
    {
        try
        {
            action();
        }
        catch (Exception e)
        {
            Log.Fail($"{action.Method.Name} 异常：{e}");
        }
    }

    /// <summary>
    /// 收摊：**先**停掉所有定时器和自动拾取，**再**让 WPF 关闭。
    /// 反过来做（先 Shutdown、等 Application.Run 返回后再 Stop）会让关闭期间的渲染 tick 继续跑，
    /// 撞上已经被关掉的遮罩窗口 ⇒ 每 16ms 抛一次「关闭窗口后，无法设置可见性…」
    /// （真机日志里一次退出刷了 73 条 [失败] Render 异常）。
    /// </summary>
    private void BeginShutdown(int exitCode)
    {
        if (_shuttingDown)
        {
            return;
        }

        _shuttingDown = true;
        _pump?.Stop();
        _render?.Stop();
        _place?.Stop();
        _alive?.Stop();
        _miyousheTimer?.Stop();
        _dataUpdateTimer?.Stop();
        _autoPick?.Stop();
        _app.Shutdown(exitCode);
    }

    /// <summary>遮罩（=主窗口）被关掉：程序没有遮罩就没东西可显示了，自己收摊，别变成僵尸进程。</summary>
    private void OnOverlayClosed()
    {
        if (_shuttingDown)
        {
            return;
        }

        Log.Warn("遮罩窗口被关闭（主窗口被关），程序随之退出");
        BeginShutdown(0);
    }

    private void DrainKeys()
    {
        var drained = 0;
        while (drained < 256 && _hook.Queue.TryTake(out var raw))
        {
            drained++;
            Handle(raw);
        }

        if (_hook.Queue.Count > 256)
        {
            Log.Warn($"按键队列积压 {_hook.Queue.Count}，可能有事件被丢掉");
        }

        // 丢一个 keyup 就会让某个技能键/热键永久停在"按下"（钩子回调里不能写日志，只能在这里报）。
        var dropped = _hook.DroppedKeys;

        if (dropped > _lastDroppedKeys)
        {
            _lastDroppedKeys = dropped;
            var now = _clock.NowMs;

            if (now - _lastDropLogMs > 5000)
            {
                _lastDropLogMs = now;
                Log.Warn($"键盘事件已丢 {dropped} 个（队列满或回调异常）；如果某个键开始没反应，重启程序即可恢复");
            }
        }
    }

    private void Handle(in RawKey raw)
    {
        var now = _clock.NowMs;

        if (!raw.IsDown)
        {
            _hotkeyHeld.Remove(raw.Vk);
        }

        var hotkeysSuppressed = IsCapturingHotkey || now <= _suppressHotkeysUntilMs;

        // 若按下了带 Ctrl / Alt 的组合热键（如 Ctrl+F1、Alt+F、Ctrl+1），优先按组合热键响应，不落入下方的单键 E/F/切人逻辑
        if (raw.IsDown && !raw.Injected && (raw.Ctrl || raw.Alt) && !hotkeysSuppressed)
        {
            var comboCode = Hotkeys.Pack(raw.Vk, raw.Ctrl, raw.Alt, raw.Shift);
            if (_hotkeyVk.TryGetValue(comboCode, out var comboAction) && CanTriggerHotkey(comboAction))
            {
                if (_hotkeyHeld.Add(raw.Vk))
                {
                    var act = comboAction;
                    Dispatcher.CurrentDispatcher.BeginInvoke(
                        new Action(() => DispatchHotkey(act, comboCode)), DispatcherPriority.Normal);
                }

                return;
            }
        }

        // 抬头就把 Q 的按下状态清掉：万一按住 Q 时切了人，keyup 会落到下面去（那时号位已经不记 Q），
        // 不清的话 _burstHeld 会一直是 true，下次按 Q 就没反应了。
        if (raw.Vk == S.BurstKey && !raw.IsDown)
        {
            _burstHeld = false;
        }

        // E 和 Q 都要先喂给解析器：点按/长按要等 keyup 才能结算。两个键共用一个解析器是安全的，
        // 它内部按 vk 分桶，"按住 E 再按 Q"不会互相踩。
        // Q 只有在**当前号位真的记 Q**时才当技能键：不然把热键绑到 Q 的人，从此在别的号位上按 Q 就没反应了。
        var isBurstKey = raw.Vk == S.BurstKey && _engine.Config.SkillOfSlot(_engine.ActiveSlot) == "Q";

        if (raw.Vk == S.SkillKey || isBurstKey)
        {
            // **元素爆发按下即放，不进解析器**（用户 2026-10-18：「原神里 Q 不分点按长按，按下就会直接释放」）。
            // 之前把 Q 也喂给 250ms 的解析器，按住超过阈值就被判成长按 ⇒ 红条要等松手才起，
            // 按住期间画面还被上一版的 BeginHold 挂出一条半截条。
            // 现在：keydown 立刻按点按结算（红蓝都从按下算），keyup 只是清状态。
            if (isBurstKey)
            {
                if (raw.IsDown)
                {
                    if (!_burstHeld)   // 按住产生的自动重复 keydown 只认第一次
                    {
                        _burstHeld = true;
                        Commit(new ResolvedPress(raw.Vk, PressKind.Tap, raw.Ms, raw.Ms, 0, raw.Ms), "按下即放");
                    }
                }

                return;
            }

            // 按下时刻要记在**当前号位跟的那个键**上（原来只认 E）。
            // 2026-10-18 用户报「按下时一个数字都不显示，松开才一起显示」：他在琳妮特（记 Q）身上长按 Q，
            // 而这里只记 E、Render 里也只对 "E" 挂条，于是按住全程画面上什么都没有。
            // 能不能挂仍然由 BeginHold 内部把关（那档必须 durFrom=press 且 dur>0），所以放开 Q 不会画出假条。
            var trackedKey = _engine.Config.SkillOfSlot(_engine.ActiveSlot) == "Q" ? S.BurstKey : S.SkillKey;

            // 没有长按动作的角色：数值表里 Hold 为空，**并且不在手工"长按/瞄准"名单里**
            // （名单见 Core/HoldInput.cs；安柏长按瞄准就是反例：wiki 没独立数值行 ≠ 游戏没长按）。
            // 这些角色按住 E 也只是普通施放，红蓝条按下就该起，不能等到松手。
            // 有独立长按数值或属于长按名单的角色，仍等松手/按各自 durFrom 走。
            if (raw.Vk == S.SkillKey && trackedKey == S.SkillKey
                && (raw.IsDown ? IsTapOnlySkill("E") : _tapOnlyHeld))
            {
                if (!raw.IsDown)
                {
                    _tapOnlyHeld = false;
                    _skillDownMs = -1;
                    return;
                }

                if (!_tapOnlyHeld)
                {
                    _tapOnlyHeld = true;
                    Commit(new ResolvedPress(raw.Vk, PressKind.Tap, raw.Ms, raw.Ms, 0, raw.Ms), "按下即放（无长按档）");
                }

                return;
            }

            if (raw.IsDown && raw.Vk == trackedKey && _skillDownMs < 0)
            {
                _skillDownMs = raw.Ms;
            }

            var resolved = _resolver.Feed(raw);
            if (resolved.HasValue)
            {
                if (resolved.Value.Vk == S.SkillKey)
                {
                    _skillDownMs = -1;
                }

                Commit(resolved.Value, "松手");
            }

            return;
        }

        // Alt+数字：用户用「Alt+数字」快捷释放大招（游戏内改键/宏把 Q 发成 Alt+数字）。
        // 钩子只看 vkCode，原来这一按会被当成切人键：号位切了、大招却没起表。
        // 这里按当前号位的 Q 直接起表（元素爆发按下即放），不切人；没按 Alt 的数字仍走切人。
        if (raw.Vk is >= 0x30 and <= 0x39 or >= 0x60 and <= 0x69)
        {
            if (!raw.IsDown)
            {
                _altCastHeld.Remove(raw.Vk);
                return;
            }

            if (raw.Alt)
            {
                if (_altCastHeld.Add(raw.Vk) && GameWindow.IsGameForeground(S.GameProcesses))
                {
                    // Alt+数字 = 释放「那个号位」的大招：不切当前号位（E 图标仍跟当前角色），
                    // 只给目标号位单独起 Q 表，画面上照样能看到它的倒计时。
                    var altSlot = raw.Vk is >= 0x30 and <= 0x39
                        ? raw.Vk - 0x30
                        : raw.Vk - 0x60;

                    if (altSlot >= 1 && altSlot <= S.SwitchKeys.Count)
                    {
                        var altNow = _clock.NowMs;

                        // Alt+数字 = 先按数字（切人）再按 Q：切人必须照常发生。
                        // 记录为 E 的角色不画 Q 表，但切过去之后它自己的 E 计时要正常。
                        // 已经在目标号位时不切（切自己是无动作，还会白白重置图标基线），直接起 Q 表。
                        if (altSlot != _engine.ActiveSlot)
                        {
                            SwitchActiveSlot(altSlot, altNow);
                        }

                        if (_engine.Config.SkillOfSlot(altSlot) == "Q")
                        {
                            var altResult = _engine.Cast("Q", PressKind.Tap, altNow, slotOverride: altSlot, downMs: altNow);
                            Log.Info($"施放 {altResult.Character} Q/按下即放 触发方式=Alt+{Hotkeys.Name(raw.Vk)}（{altSlot}号位） => {altResult.Outcome} {altResult.Detail}；此刻 {BarsText()}");
                        }
                        else
                        {
                            Log.Info($"Alt+{Hotkeys.Name(raw.Vk)} 已切到 {altSlot}号位；记录的是 {_engine.Config.SkillOfSlot(altSlot)}，不另起 Q 表");
                        }
                    }
                }

                return;
            }
        }

        // F：额外动作，不拦截 —— 游戏照常收到 F。只在开关打开、游戏前台、按下的第一帧处理。
        // 开放世界捡材料时也会走这里，但固定位置没有弹窗金环，闸门不过就什么都不做。
        if (raw.Vk == VirtualKeyF && !raw.Injected)
        {
            if (!raw.IsDown)
            {
                _fHeld = false;
                return;
            }

            if (_fHeld)
            {
                return;   // 按住 F 的自动重复
            }

            _fHeld = true;
            _lastManualFMs = _clock.NowMs;
            _autoPick?.NotifyManualF();   // 手动 F 立刻退出快链，不跟自动按键叠加

            if (S.FClickConfirm && !hotkeysSuppressed
                && GameWindow.IsGameForeground(S.GameProcesses))
            {
                QueueQuickConfirm();
            }

            return;
        }

        if (!raw.IsDown)
        {
            return;
        }

        // 单键热键与 Shift+组合热键匹配（若在游戏冲刺按住 Shift 时按了单绑的功能键 F1~F24，且未单独绑 Shift+Fn，也贴心放行）
        if (!hotkeysSuppressed)
        {
            var packedCode = Hotkeys.Pack(raw.Vk, raw.Ctrl, raw.Alt, raw.Shift);
            var matched = _hotkeyVk.TryGetValue(packedCode, out var action);
            if (!matched && raw.Shift && !raw.Ctrl && !raw.Alt && Hotkeys.IsFKey(raw.Vk)
                && _hotkeyVk.TryGetValue(raw.Vk, out action))
            {
                packedCode = raw.Vk;
                matched = true;
            }

            if (matched && action is not null && CanTriggerHotkey(action))
            {
                if (_hotkeyHeld.Add(raw.Vk))
                {
                    var actionId = action;
                    var triggerCode = packedCode;
                    Dispatcher.CurrentDispatcher.BeginInvoke(
                        new Action(() => DispatchHotkey(actionId, triggerCode)), DispatcherPriority.Normal);
                }

                return;
            }
        }

        var switchIndex = S.SwitchKeys.IndexOf(raw.Vk);
        if (switchIndex >= 0 && !raw.Ctrl && !IsCapturingHotkey
            && (!S.RequireGameForeground || GameWindow.IsGameForeground(S.GameProcesses)))
        {
            SwitchActiveSlot(switchIndex + 1, now);
            return;
        }
    }

    private bool IsSelfForeground()
    {
        var fg = Win32.GetForegroundWindow();
        if (fg == IntPtr.Zero)
        {
            return false;
        }

        Win32.GetWindowThreadProcessId(fg, out var pid);
        return pid != 0 && (int)pid == Environment.ProcessId;
    }

    /// <summary>
    /// 快捷键触发门闸：开启「仅游戏前台生效」时，除「打开时序助手」始终全局可用外，
    /// 其余快捷键仅在原神处于前台（或再次按同一热键关闭已聚焦的设置子窗）时触发，避免聊天/办公误触。
    /// </summary>
    private bool CanTriggerHotkey(string actionId)
    {
        if (!S.HotkeysOnlyInGame || actionId == "openHub")
        {
            return true;
        }

        if (GameWindow.IsGameForeground(S.GameProcesses))
        {
            return true;
        }

        if (IsSelfForeground())
        {
            if (actionId == "skillTime" && _timeEditor is { IsLoaded: true })
            {
                return true;
            }

            if (actionId == "display" && _displayWin is { IsLoaded: true })
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// 切到某个号位：先结算两个技能键上还没松开的按键，再切引擎的当前号位，
    /// 并开一道「按键说了算」的保护窗，防止切人动画期间的旧画面把号位改回去。
    /// 普通数字键与 Alt+数字（先切人再按 Q）共用这一条路径。
    /// </summary>
    private void SwitchActiveSlot(int slot, long now)
    {
        // 两个技能键都可能正被按住（长按 E 期间切人、按住 Q 切人），都要结算掉，
        // 否则解析器会一直以为它按着，下次 keyup 变成"没有对应的 down"被丢掉。
        var pendingSkill = _resolver.Flush(S.SkillKey, now);
        if (pendingSkill.HasValue)
        {
            Commit(pendingSkill.Value, "切人结算");
        }

        var pendingBurst = _resolver.Flush(S.BurstKey, now);
        if (pendingBurst.HasValue)
        {
            Commit(pendingBurst.Value, "切人结算");
        }

        // 顺手收掉上一号位的按下状态：不清的话 BeginHold 会拿切人之前那次按下给新人挂一条假蓝条，
        // _tapOnlyHeld / _burstHeld 若残留也会影响新号位接下来的按键判定。
        _skillDownMs = -1;
        _tapOnlyHeld = false;
        _burstHeld = false;

        // 切人时会顺带结算"上一号位按了 E 还没判完"的挂单（青菱变多才起表）。
        // 必须在切之前结：切过去之后采样盯的是新号位的图标，旧号位再也判不了。
        foreach (var e in _engine.SetActiveSlot(slot, now))
        {
            Log.Info($"图标 {e.Type} {e.Slot}号{e.Character}：{e.Detail}");
        }

        Log.Info($"切人到 {slot}号位（{_engine.Config.FindSlot(slot)?.Character ?? "未配置"}，跟 {_engine.Config.SkillOfSlot(slot)}）；当前 {BarsText()}");

        // 按键说了算：开保护窗，等切人动画翻完再让画面判据复核一次（见 _slotKeyGuardUntilMs）。
        // 没有这道保护，动画期间的旧画面会把号位改回去 —— 2026-10-19 "按了三次才出 CD"的真凶。
        _slotKeyGuardUntilMs = now + SlotKeyGuardMs;
        _slotRecheckPending = true;
    }

    /// <summary>
    /// 当前号位的这个技能能不能"按下即按点按结算"：数值表里没有独立长按数据，
    /// **且**长按动作名单（可配置，见 settings.holdInputCharacters）里没有这个角色。
    /// 安柏这类长按瞄准但 wiki 没数值行的角色默认在名单里；用户在数值覆盖窗取消勾选可移出。
    /// </summary>
    private bool IsTapOnlySkill(string skillKey)
    {
        var slot = _engine.Config.FindSlot(_engine.ActiveSlot);
        var entry = slot?.Find(skillKey);

        // 长按档两格都被用户清成「无」时 HasAny=false，也按"没有长按"处理 ——
        // 和数值覆盖窗里「按下触发 CD」的可用条件（长按 CD/DUR 都是无）保持一致。
        return entry is not null
               && (entry.Hold is null || !entry.Hold.HasAny)
               && !_holdInput.Contains(CharacterNames.Resolve(slot!.Character));
    }

    /// <summary>热键按下去了。动作 id 取自 <see cref="Hotkeys.All"/>，日志里带的是用户自己配的那个键名。</summary>
    private void DispatchHotkey(string id, int vk)
    {
        var label = Hotkeys.Find(id)?.Label ?? id;
        var key = Hotkeys.Name(vk);

        // 主角设置是模态：它开着的时候别的窗就算"开"出来也是点不动的灰窗（模态挡着）。
        // 所以那会儿只放行退出，别的动作先记一笔，等关掉它再用。
        if (_travelerOpen && id != "exit")
        {
            Log.Info($"{key} 主角设置正开着（模态挡着），先关掉它才能用「{label}」");
            return;
        }

        switch (id)
        {
            case "openHub":
                ToggleWindow(_controlCenter, OpenControlCenter, key, "时序助手");
                return;

            case "autoPick":
                ApplyAutoPick(!S.AutoPick);
                return;

            case "fastPick":
                ApplyAutoPickFastChain(!S.AutoPickFastChain);
                return;

            case "resetBars":
                _resolver.Reset();
                _skillDownMs = -1;
                var cleared = _engine.ClearAllBars();
                ShowToast(cleared == 0
                    ? "功能 重置计数：当前没有 CD/DUR"
                    : $"功能 重置计数：已清空 {cleared} 条");
                Log.Info($"{key} 重置计数：清空 {cleared} 条 CD/DUR");
                return;

            case "exit":
                Log.Info($"{key} 退出");
                BeginShutdown(0);
                return;

            // 识别队伍栏是一次性动作，没有"关"这个概念；按住不放也不会重复扫（正在识别时会被挡）。
            case "teamScan":
                Log.Info($"{key} 重新识别队伍栏");
                _ = RescanTeam();
                return;

            case "skillTime":
                ToggleWindow(_timeEditor, OpenSkillTimeEditor, key, "数值覆盖窗");
                return;

            case "display":
                ToggleWindow(_displayWin, OpenDisplaySettings, key, "显示设置窗");
                return;

            case "fClick":
                ApplyFClickConfirm(!S.FClickConfirm);
                return;

            default:
                Log.Warn($"热键 {key} 指向不认识的动作「{id}」，没做任何事");
                return;
        }
    }

    /// <summary>
    /// 热键上的开关：按一次开，再按一次关，第三次又开（用户 2026-10-18 要求）。
    /// 关走的是窗自己的 <see cref="Window.Close"/>，所以和点「关闭」那一模一样 ——
    /// 显示设置的预览值照样被撤回、没保存的改动照样不落盘，这里不另写一套清理，避免两处慢慢走偏。
    /// </summary>
    private static void ToggleWindow(Window? win, Action open, string key, string what)
    {
        if (win is not { IsLoaded: true })
        {
            open();
            return;
        }

        Log.Info($"{key} 再按一次，关掉{what}（和点「关闭」一样：没保存的不落盘）");

        try
        {
            win.Close();
        }
        catch (InvalidOperationException)
        {
            // 已经在关的路上了（比如「保存并生效」那里会自己关窗），再叫一次 WPF 会抛，认了就是
        }
    }

    /// <summary>
    /// CD 状态显示设置：**拖一下就立刻生效**（改的是内存里那份 overlay 配置），
    /// 点保存才写盘；不保存就关窗 ⇒ 撤回预览，文件一个字节不动。
    /// </summary>
    private void OpenDisplaySettings()
    {
        if (_displayWin is not null)
        {
            Raise(_displayWin);
            return;
        }

        var overlay = _engine.Config.Overlay;
        _overlayBefore = OverlayTuning.From(overlay);
        _overlayBeforeHide = overlay.HideWhenGameUnfocused;
        _overlayBeforeColors = (overlay.Colors ?? new OverlayColors()).Clone();

        var win = new DisplaySettingsDialog(overlay);
        AttachOwner(win);
        CenterOnGame(win);
        _displayWin = win;
        _pinOverlay = true;   // 窗子有焦点=游戏不在前台，不钉住的话遮罩是收着的，预览等于看不见
        _previewSample = win.SamplePreview;
        _previewStartMs = _clock.NowMs;
        win.SamplePreviewChanged += on =>
        {
            _previewSample = on;

            if (on)
            {
                _previewStartMs = _clock.NowMs;   // 每次重新勾上都从循环开头演示
            }

            Log.Info($"显示设置：位置预览{(on ? "开" : "关")}");
        };

        win.Preview += (numbers, hide, colors) => ApplyTuning(numbers, hide, colors);

        win.SavedOk += () =>
        {
            if (win.Chosen is not { } chosen)
            {
                return;
            }

            var written = ConfigWriter.WriteOverlayFile(_configPath, chosen, win.ChosenHide, win.ChosenColors);

            if (!written.Ok)
            {
                Log.Fail($"写显示设置失败，配置未改动：{written.Error}");
                _tray?.Notify("没写进去", written.Error ?? "未知原因", true);
                RollbackTuning();
                return;
            }

            ReloadConfig(_clock.NowMs);
            Log.Info($"显示设置已保存：{TuningText(chosen, win.ChosenHide)}（原配置已备份 characters.json.bak）");

            if (win.ChosenColors is { } c)
            {
                Log.Info($"显示颜色：E CD={c.ECd} E DUR={c.EDur} Q CD={c.QCd} Q DUR={c.QDur}");
            }
        };

        win.Closed += (_, _) =>
        {
            _displayWin = null;
            _pinOverlay = false;
            _previewSample = false;

            if (!win.Saved)
            {
                RollbackTuning();
                Log.Info("显示设置窗被关掉，预览值已撤回，配置没动");
            }
        };

        win.Show();
        Log.Info($"打开显示设置窗（{EntryHint("display", "时序助手「CD 状态显示设置」")}）：当前 " + TuningText(OverlayTuning.From(overlay), overlay.HideWhenGameUnfocused));
    }

    private void ApplyTuning(IReadOnlyDictionary<string, double> numbers, bool hideWhenGameUnfocused,
        OverlayColors colors)
    {
        OverlayTuning.Apply(_engine.Config.Overlay, numbers);
        _engine.Config.Overlay.HideWhenGameUnfocused = hideWhenGameUnfocused;
        _engine.Config.Overlay.Colors = OverlayColor.Normalized(colors);
    }

    private void RollbackTuning()
    {
        if (_overlayBefore is { } before)
        {
            ApplyTuning(before, _overlayBeforeHide, _overlayBeforeColors ?? new OverlayColors());
        }
    }

    private static string TuningText(IReadOnlyDictionary<string, double> numbers, bool hide)
        => "字号 " + OverlayTuning.Text(numbers["numberSize"])
           + " 行心 " + OverlayTuning.Text(numbers["firstRowRatio"])
           + " 行距 " + OverlayTuning.Text(numbers["rowStepRatio"])
           + " 右边界 " + OverlayTuning.Text(numbers["rightEdgeRatio"])
           + " 倍率 " + OverlayTuning.Text(numbers["scale"])
           + " 切出游戏收起=" + (hide ? "开" : "关");

    private void Commit(ResolvedPress press, string trigger)
    {
        var now = _clock.NowMs;
        var skill = press.Vk == S.BurstKey ? "Q" : "E";
        var tracked = _engine.Config.SkillOfSlot(_engine.ActiveSlot);

        // 每个号位只跟它自己那一个技能（characters.json 的 trackSkill 段）：记 Q 的号位按 E 不放条，记 E 的按 Q 也不放。
        // 只写日志、不画提示：打团时每一下不匹配的按键都弹一行，会把真正有用的提示顶掉。
        if (skill != tracked)
        {
            if (now - _lastSkillMismatchLogMs > 1000)
            {
                _lastSkillMismatchLogMs = now;
                Log.Info($"忽略 {skill} 按键：当前 {_engine.ActiveSlot}号位跟的是 {tracked}（要改在「修改技能时间」里选）");
            }

            return;
        }

        if (S.RequireGameForeground && !GameWindow.IsGameForeground(S.GameProcesses))
        {
            // 只在日志里记：按键被忽略不再画左下角黄字（用户 2026-10-20 明确不要）。
            if (now - _lastIgnoreLogMs > 1000)
            {
                _lastIgnoreLogMs = now;
                Log.Info($"忽略 {skill} 按键：前台不是游戏进程（实际前台：{GameWindow.ForegroundProcessName()}）");
            }

            return;
        }

        var result = _engine.Cast(skill, press.Kind, press.StartMs, downMs: press.DownMs);
        Log.Info($"施放 {result.Character} {skill}/{result.Kind} 触发方式={trigger} 重复按下={press.RepeatCount} => {result.Outcome} {result.Detail}；此刻 {BarsText()}");
    }

    /// <summary>把四个号位当前还在走的条写进日志，作为真机验收的判据。颜色词要和画面上涂的一致，否则"Q红"这种会让人以为程序画错了。</summary>
    private string BarsText()
    {
        var now = _clock.NowMs;
        var groups = _engine.ViewAll(now)
            .Where(v => v.Bars.Count > 0)
            .Select(v => $"[{v.Slot}号{v.Character} {string.Join(" ", v.Bars.Select(b => $"{b.SkillKey}{ColorWord(b)} {b.RemainingSeconds:0.0}/{b.TotalSeconds:0.##}s"))}]");

        return groups.Any() ? string.Join(" ", groups) : "无条";
    }

    private static string ColorWord(BarView b)
        => b.Kind != BarKind.Cooldown ? "蓝" : b.SkillKey == "Q" ? "橙" : "红";

    private void ReloadConfig(long now)
    {
        try
        {
            var loaded = ConfigLoader.Load(_configPath);
            _engine.Reload(loaded.Config);
            ApplySettings(loaded.Config.Settings);

            foreach (var warning in loaded.Warnings)
            {
                Log.Warn(warning);
            }

            Log.Info($"已重载配置，槽位 {loaded.Config.Slots.Count} 条");
        }
        catch (Exception e)
        {
            // 不只接 ConfigException：手改坏结构（某一段写成 null）会在 Loader 里抛 NRE，
            // 以前会冒到 UI 未处理异常、直接 Shutdown(6)。坏配置只该降级，不该把程序带走。
            Log.Fail($"重载配置失败，继续用旧配置：{(e is ConfigException ? e.Message : $"{e.GetType().Name}: {e.Message}")}");
        }
    }

    private void ApplySettings(Settings settings)
    {
        PartyScanner.ApplyRegion(settings.PartyScan);
        PromptScanner.ApplyRegion(settings.AutoPickRegion);
        _resolver.HoldThresholdMs = settings.HoldThresholdMs;
        _resolver.HoldStartsOnRelease = settings.HoldStartsOnRelease;
        _sampler.IntervalMs = Math.Max(8, settings.IconSampleIntervalMs);
        _sampler.NumWhiteRatio = settings.IconNumWhiteRatio;

        if (_autoPick is not null)
        {
            if (settings.AutoPick)
            {
                if (_autoPick.Running)
                {
                    _autoPick.Update(settings.AutoPickTestOnly, settings.AutoPickFastChain,
                        settings.AutoPickPressCooldownMs, settings.AutoPickSameNameGuardMs,
                        settings.AutoPickFMatchThreshold,
                        settings.AutoPickWhitelist, settings.AutoPickBlacklist, AutoPickTuning.FromSettings(settings));
                }
                else
                {
                    _autoPick.Start(settings.AutoPickTestOnly, settings.AutoPickFastChain,
                        settings.AutoPickPressCooldownMs, settings.AutoPickSameNameGuardMs,
                        settings.AutoPickFMatchThreshold,
                        settings.AutoPickWhitelist, settings.AutoPickBlacklist, AutoPickTuning.FromSettings(settings));
                }
            }
            else if (_autoPick.Running)
            {
                _autoPick.Stop();
            }
        }

        // 采样开关不在这里一拍定死：它还要看"当前号位是谁""游戏在不在前台"，见 UpdateSamplerGate。
        // 启动这一刻先按当前状态算一次，之后 Render 每帧纠正。
        UpdateSamplerGate(GameWindow.IsGameForeground(settings.GameProcesses));

        // 热键表重建：手改的 JSON 里两个动作撞同一个键时，先到先得 + 响亮报一条，不能静默吃掉第二个
        _hotkeyVk.Clear();

        foreach (var def in Hotkeys.All)
        {
            var vk = Hotkeys.VkOf(settings.Hotkeys, def.Id);

            if (vk == Hotkeys.None)
            {
                continue;
            }

            if (!_hotkeyVk.TryAdd(vk, def.Id))
            {
                Log.Warn($"热键 {Hotkeys.Name(vk)} 被「{Hotkeys.Find(_hotkeyVk[vk])?.Label}」和「{def.Label}」同时占用，只有前者会响");
            }
        }

        _tray?.SetHotkeys(settings.Hotkeys);
        _holdInput = HoldInput.Resolve(settings.HoldInputCharacters);
        RefreshControlCenter();
    }

    /// <summary>
    /// 采样器该不该跑。两道门（2026-10-18 用户要求，把"为了一个角色常年截屏"关掉）：
    /// ① **当前号位必须是段数型角色**：站在沃雅妮莎身上时，采样框读到的是她的 E 图标，
    ///    对薇斯纳的段数判定一点用没有，却照样 33 帧/秒地抓；
    /// ② **游戏必须在前台**：切出去看网页时画面里连 HUD 都没有，采到的只有 HudHidden/BlackFrame。
    /// iconCalibration（冷却数字校准）走同一条门 —— 它读的也是画面上的图标，看不见就没得读。
    ///
    /// 关掉采样**不会丢按键**：采样一停，健康度变 Disabled，段数挂单到期就走
    /// "读不到 ⇒ 退回按键即起表"那条兜底，宁可多显示一条也不吞操作。
    /// </summary>
    private void UpdateSamplerGate(bool foreground)
    {
        var slotCharacter = _engine.Config.FindSlot(_engine.ActiveSlot)?.Character ?? "";
        var wanted = S.IconCalibration || (S.ChargeDetect && TimingEngine.IsChargeStage(slotCharacter));
        var enabled = wanted && foreground;

        if (enabled == _lastSamplerEnabled)
        {
            return;
        }

        _lastSamplerEnabled = enabled;
        _sampler.Enabled = enabled;

        // 只在翻转时记一行，免得刷屏；排查"为什么没采到"就靠它
        Log.Info(enabled
            ? $"图标采样开：当前 {slotCharacter} 要用段数判定，游戏前台={foreground}"
            : $"图标采样停（省性能）：游戏前台={foreground}，当前号位 {slotCharacter}");
    }

    private void Render()
    {
        if (_shuttingDown)
        {
            return;
        }

        var now = _clock.NowMs;
        var foreground = GameWindow.IsGameForeground(S.GameProcesses);

        // 失焦/锁屏时 keyup 可能收不到（钩子被系统摘掉、会话切换），按下状态会永久卡住：
        // 在 true→false 这一下清干净。PressSource.FlushFocusLoss 当初就是为这条留的。
        if (_lastForeground != foreground)
        {
            var was = _lastForeground;
            _lastForeground = foreground;

            if (was == true && !foreground)
            {
                FlushInputState();
            }
        }

        // 系统会在回调超时后静默摘掉低级钩子（句柄还非 0，看起来一切正常，但再也收不到键）。
        // 每 60 秒让钩子线程重装一次，代价是 1ms 的空窗，换来"不会静默失聪"。
        if (now - _lastHookCheckMs > 60_000)
        {
            _lastHookCheckMs = now;

            if (!_hook.Healthy)
            {
                Log.Warn("键盘钩子线程不在了，请求重装");
            }

            _hook.RequestReinstall();
        }

        UpdateSamplerGate(foreground);

        // 采样开着、却不知道窗口在哪 ⇒ 自己重新定位一次（限流 2 秒，免得每帧都去枚举窗口）。
        // `Reposition()` 在"弹窗开着"时会 ClearWindow，而游戏窗口矩形没变化时它不会被别的路径再调一次，
        // 于是 _hasWindow 会一直停在 false —— 2026-10-18 用户每次都撞上这个：
        // 改完数值关掉窗，薇斯纳的段数判定就哑了，落地全变成"按键即起表"。
        // 与其依赖"谁记得调 Reposition"，不如让它自己发现并自愈。
        if (_sampler.Enabled && !_sampler.HasWindow && _timeEditor is null
            && now - _lastAutoRepositionMs > 2000)
        {
            _lastAutoRepositionMs = now;
            Log.Info("采样器不知道游戏窗口在哪（段数判定此刻无效），重新定位一次");
            Reposition();
        }

        // 保护窗刚到点 ⇒ 立刻用画面复核一次号位（不等下一个 5 秒周期）。
        // 提前复核是为了"按键切过去但游戏没切成"（人倒下/切人 CD）时能被画面拉回真实号位。
        if (_slotRecheckPending && now >= _slotKeyGuardUntilMs && foreground)
        {
            _slotRecheckPending = false;

            if (GameWindow.RectOf(GameWindow.FindByProcess(S.GameProcesses)) is { } r)
            {
                AdoptDetectedActiveSlot(r.x, r.y, r.w, r.h);
            }
        }

        // 定时自动检查队伍（TeamScanIntervalSec 秒一次，0 = 关）。
        // 平时只做指纹比对（抓屏+缩放），队伍栏真变了才跑 OCR，所以常驻开销极小。
        if (S.TeamScanIntervalSec > 0 && foreground
            && now - _lastTeamAutoCheckMs > S.TeamScanIntervalSec * 1000L)
        {
            _lastTeamAutoCheckMs = now;
            _ = Task.Run(AutoCheckTeam);
        }

        // 切出游戏**不暂停计时**（用户 2026-10-17 定：倒计时照走，不考虑暂停）。
        // 遮罩本身还是会在失焦时收起来（hideWhenGameUnfocused），回来时看到的是已经走完的数。

        FeedIcon();

        // 长按进行中：给「持续时间就是这次长按本身」的档（水主 E、琳妮特 Q）挂红蓝两条。
        // 前台不是游戏时不挂 —— 那一按松手后会被丢掉，留下条就成了幽灵条。
        // **技能要看当前号位跟的是哪个**（原来是硬编码 "E"）：记 Q 的号位按住 Q 时，这里也要挂，
        // 否则按下全程画面空白、松手才一起冒出来（用户 2026-10-18 报的正是这个）。
        if (_skillDownMs >= 0 && (foreground || !S.RequireGameForeground))
        {
            _engine.BeginHold(_engine.Config.SkillOfSlot(_engine.ActiveSlot), _skillDownMs, now);
        }

        // 20s 兜底：遮罩一直没显示时别让提示永远挂着；正常收起由下面的"可见时间"判断。
        var toast = _teamToast;

        if (toast is not null && now > _teamToastDeadlineMs)
        {
            // 帧数为 0 能分清"根本没画"和"画了但不够显眼"——两种病根修法完全不同。
            Log.Info($"画面提示收掉：实际可见 {_toastVisibleMs / 1000.0:0.00} 秒（{_toastFrames} 帧），超过 20s 上限（期间遮罩基本没显示）");
            toast = null;
            _teamToast = null;
            _toastFrames = 0;
            _toastVisibleMs = 0;
            _toastLastRenderMs = 0;
        }

        // 遮罩是 Topmost 的，游戏切走后它还会压在别的程序上，所以"切出游戏收起"开着时才收。
        //
        // **显示条件必须是一条无条件的判断**，不能塞在"收起开关打开"那个分支里 ——
        // 0.7.29 就是这么写的，结果用户取消勾选时遮罩已经是隐藏状态，那个分支再也不会执行，
        // "取消收起"反而让遮罩永远不见了（他 07:0x 的截图实锤）。
        // 现在：游戏在前台 / 关掉了收起 / 有窗子正在做即时预览，三者任一成立就显示。
        var overlay = _engine.Config.Overlay;
        var isPinned = _pinOverlay || _controlCenterPinOverlay;
        var wantVisible = OverlayVisibility.ShouldShow(foreground, overlay.HideWhenGameUnfocused, isPinned);

        if (wantVisible && !_overlay.IsVisible && _overlay.IsLoaded)
        {
            _overlay.Show();
            Reposition();
        }
        else if (!wantVisible && _overlay.IsVisible)
        {
            _overlay.Hide();
            _toastLastRenderMs = 0;   // 遮罩藏起来的这段不计入提示的可见时长，回来后再接着算
        }

        if (wantVisible != _overlayVisible)
        {
            _overlayVisible = wantVisible;
            Log.Info($"遮罩{(wantVisible ? "显示" : "收起")}：游戏前台={foreground} 切出收起={overlay.HideWhenGameUnfocused} 预览钉住={isPinned}");
        }

        if (!_overlay.IsVisible)
        {
            // 遮罩收着时没有数字要画，10Hz 足够发现"游戏回到前台"并把它弹出来。
            SetRenderInterval(100);
            return;
        }

        if (toast is not null)
        {
            if (_toastLastRenderMs != 0)
            {
                _toastVisibleMs += now - _toastLastRenderMs;
            }

            _toastLastRenderMs = now;
            _toastFrames++;

            if (_toastVisibleMs >= TeamToastMs)
            {
                toast = null;
                _teamToast = null;
                _toastFrames = 0;
                _toastVisibleMs = 0;
                _toastLastRenderMs = 0;
            }
        }

        var views = _displayWin is not null && _previewSample
            ? OverlayPreview.Build(now, _previewStartMs)
            : _engine.ViewAll(now);
        _overlay.Apply(views, _engine.Config.Overlay, toast);

        // 有数字/提示时才需要 60fps；空闲时降到 30fps，采样开着时也 30fps（采样线程本身 30ms 一帧）。
        // 以前固定 16ms：即使一个条都没有，也每秒 62 次去判前台、算布局。
        var busy = _teamToast is not null
                   || _pinOverlay
                   || _previewSample
                   || views.Any(v => v.Bars.Count > 0);

        SetRenderInterval(busy ? 16 : 33);
    }

    /// <summary>渲染节拍：只在值变化时改 DispatcherTimer，避免每帧写 Interval 把计时器重置。</summary>
    private void SetRenderInterval(int ms)
    {
        if (_renderIntervalMs == ms || _render is null)
        {
            return;
        }

        _renderIntervalMs = ms;
        _render.Interval = TimeSpan.FromMilliseconds(ms);
    }

    /// <summary>把按键状态清干净：失焦/锁屏时收不到的 keyup 会让技能键或热键永久停在"按下"。</summary>
    private void FlushInputState()
    {
        _resolver.Reset();
        _skillDownMs = -1;
        _tapOnlyHeld = false;
        _burstHeld = false;
        _fHeld = false;
        _hotkeyHeld.Clear();
        _altCastHeld.Clear();
        Log.Info("游戏失去前台：已清掉按键按下状态（防止丢 keyup 把技能键/热键卡住）");
    }

    /// <summary>把采样线程的最新一帧交给引擎判相位；没有新帧就不动。</summary>
    private void FeedIcon()
    {
        var atMs = _sampler.LastAtMs;
        if (atMs == _lastIconFrameMs)
        {
            return;
        }

        _lastIconFrameMs = atMs;

        var reading = _sampler.Latest;
        var events = _engine.NoteIcon(reading.AtMs, reading);
        var now = _clock.NowMs;

        if (_engine.Health != _lastHealth)
        {
            _lastHealth = _engine.Health;

            if (now - _lastHealthLogMs > 3000)
            {
                _lastHealthLogMs = now;
                Log.Info($"E 图标采样状态 → {_lastHealth}（这一帧 纯白占比 {reading.NumWhite:0.000} / 进度环 {reading.RingMean:0.0}）");
            }
        }

        foreach (var e in events)
        {
            Log.Info($"图标 {e.Type} {e.Slot}号{e.Character}：{e.Detail}");
        }
    }

    /// <summary>整层铺满游戏窗口（找不到就退回主屏幕），号位坐标由布局比例算出。</summary>
    private void Reposition()
    {
        var now = _clock.NowMs;

        if (_shuttingDown)
        {
            return;
        }

        _overlay.RefreshDpi();
        var rect = GameWindow.RectOf(GameWindow.FindByProcess(S.GameProcesses));

        double x;
        double y;
        double w;
        double h;

        if (rect is not null)
        {
            var (rx, ry, rw, rh) = rect.Value;
            _gameRect = (rx, ry, rw, rh);

            if (_gameWindowMissing)
            {
                _gameWindowMissing = false;
                Log.Info("游戏窗口恢复：已重新按客户区定位");
            }

            x = _overlay.ToDip(rx);
            y = _overlay.ToDip(ry);
            w = _overlay.ToDip(rw);
            h = _overlay.ToDip(rh);

            var area = $"{rx},{ry} {rw}x{rh} DPI={_overlay.DpiScale:F2}";

            if (area != _lastOverlayArea)
            {
                _lastOverlayArea = area;
                Log.Info($"遮罩定位：客户区 {rx},{ry} {rw}x{rh}，DPI={_overlay.DpiScale:F2}（{w:F0}x{h:F0} DIP）");
            }

            // 采样框只跟游戏窗口走；自己的对话框开着时不采，免得把弹窗读成冷却数字
            if (_timeEditor is null)
            {
                _sampler.SetWindow(rx, ry, rw, rh);
            }
            else
            {
                if (_sampler.HasWindow)
                {
                    Log.Info("图标采样暂停：修改技能时间窗开着（段数判定此时不生效，关掉窗口自动恢复）");
                }

                _sampler.ClearWindow();
            }
        }
        else
        {
            x = 0;
            y = 0;
            w = SystemParameters.PrimaryScreenWidth;
            h = SystemParameters.PrimaryScreenHeight;
            _gameRect = null;
            _sampler.ClearWindow();

            if (!_gameWindowMissing)
            {
                _gameWindowMissing = true;
                Log.Warn($"没找到游戏窗口（进程名 {string.Join(",", S.GameProcesses)}），改用主屏幕比例定位");
            }
        }

        _overlay.ApplyAreaDip(x, y, w, h);
        _overlay.ReassertTopmost();
    }
}

