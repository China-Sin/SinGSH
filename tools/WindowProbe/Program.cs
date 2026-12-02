using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using SkillTimer;
using SkillTimer.Core;

// 设置窗离线截图探针：按真实构造参数把每扇窗渲染成 1.5x PNG，用来核对内边距/行距是否平衡。
// 用法：WindowProbe.exe <输出目录> <characters.json 路径>

var outDir = Path.GetFullPath(args.Length > 0 ? args[0] : AppContext.BaseDirectory);
var configPath = Path.GetFullPath(args.Length > 1
    ? args[1]
    : Path.Combine(AppContext.BaseDirectory, "characters.json"));
var focusCharacter = args.Length > 2 ? args[2] : null;
var action = args.Length > 3 ? args[3] : "";
Directory.CreateDirectory(outDir);

var thread = new Thread(() => Run(outDir, configPath, focusCharacter, action));
thread.SetApartmentState(ApartmentState.STA);
thread.Start();
thread.Join();

static void Run(string outDir, string configPath, string? focusCharacter, string action)
{
    var app = new System.Windows.Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
    Theme.Apply(app);

    if (action == "miyoushe-web")
    {
        RunMiyousheWebProbe();
        app.Shutdown();
        return;
    }

    if (action == "display-tabs")
    {
        RunDisplayTabs(configPath, outDir);
        app.Shutdown();
        return;
    }

    if (action == "developer-auto")
    {
        RunDeveloperAuto(configPath, outDir);
        app.Shutdown();
        return;
    }

    if (action == "overlay-preview")
    {
        RunOverlayPreview(outDir);
        app.Shutdown();
        return;
    }

    if (action == "overlay-closed")
    {
        RunOverlayClosedProbe(app, configPath, outDir);
        app.Shutdown();
        return;
    }

    if (action == "team-blank")
    {
        RunTeamBlankProbe(configPath, outDir);
        app.Shutdown();
        return;
    }

    if (action == "hold-remove")
    {
        RunHoldRemove(configPath, focusCharacter ?? "沃雅妮莎");
        app.Shutdown();
        return;
    }

    if (action == "scope-test")
    {
        RunScopeTest(configPath, focusCharacter ?? "琳妮特");
        app.Shutdown();
        return;
    }

    if (action == "none-toggle")
    {
        RunNoneToggle(configPath, focusCharacter ?? "迪希雅");
        app.Shutdown();
        return;
    }

    if (action == "none-save")
    {
        RunNoneSave(configPath, focusCharacter ?? "迪希雅");
        app.Shutdown();
        return;
    }

    if (action == "none-fallback")
    {
        RunNoneFallback(configPath, focusCharacter ?? "迪希雅");
        app.Shutdown();
        return;
    }

    if (action == "none-flow")
    {
        RunNoneFlow(configPath, focusCharacter ?? "迪希雅");
        app.Shutdown();
        return;
    }

    if (action == "hold-flow")
    {
        RunHoldFlow(configPath, focusCharacter ?? "迪希雅");
        app.Shutdown();
        return;
    }

    if (action == "hold-dur-none")
    {
        RunHoldDurNone(configPath, focusCharacter ?? "迪希雅", outDir);
        app.Shutdown();
        return;
    }

    var config = ConfigLoader.Load(configPath).Config;
    var names = CharacterNames.SortedByPinyin(config.Characters.Keys.Select(CharacterNames.Display));
    var hotkeys = new Dictionary<string, int> { ["teamScan"] = 0x7A, ["fastPick"] = 0x70, ["exit"] = 0x7B };

    if (action == "autopick-manual")
    {
        var manualWin = new AutoPickLists(configPath, config.Settings,
            () => (config.Settings.AutoPick, config.Settings.AutoPickTestOnly, config.Settings.AutoPickFastChain,
                config.Settings.AutoPickPressCooldownMs, config.Settings.AutoPickSameNameGuardMs), true);
        manualWin.WindowStartupLocation = WindowStartupLocation.Manual;
        manualWin.Left = -20000;
        manualWin.Top = -20000;
        manualWin.ShowInTaskbar = false;
        manualWin.Topmost = false;
        manualWin.Show();
        Pump(250);
        manualWin.UpdateLayout();
        ReportTextFits(CheckTextFits("autopick-manual", manualWin));

        var mw = (int)Math.Ceiling(manualWin.ActualWidth * 1.5);
        var mh = (int)Math.Ceiling(manualWin.ActualHeight * 1.5);
        var mrtb = new RenderTargetBitmap(mw, mh, 144, 144, PixelFormats.Pbgra32);
        mrtb.Render((Visual)manualWin.Content);
        var mencoder = new PngBitmapEncoder();
        mencoder.Frames.Add(BitmapFrame.Create(mrtb));

        using (var mfile = File.Create(Path.Combine(outDir, "autopick-manual.png")))
        {
            mencoder.Save(mfile);
        }

        Console.WriteLine($"autopick-manual {manualWin.ActualWidth:0}x{manualWin.ActualHeight:0}");
        manualWin.Close();
        Pump(120);
        app.Shutdown();
        return;
    }

    var miyoushe = new MiyousheService(Path.Combine(Path.GetTempPath(), "skilltimer-windowprobe-miyoushe.json"));
    miyoushe.Load();

    var shots = new (string Name, Window Win)[]
    {
        ("display", new DisplaySettingsDialog(config.Overlay)),
        ("traveler", new RowOwnerDialog(0, null, "", "失序", "水", names)),
        ("rowowner", new RowOwnerDialog(2, "沃雅", "只读到两个字", "", "", names)),
        ("skilltime", new SkillTimeEditor(configPath, config, focusCharacter ?? config.Team.FirstOrDefault() ?? "")),
        ("autopick", new AutoPickLists(configPath, config.Settings,
            () => (config.Settings.AutoPick, config.Settings.AutoPickTestOnly, config.Settings.AutoPickFastChain,
                config.Settings.AutoPickPressCooldownMs, config.Settings.AutoPickSameNameGuardMs), false)),
        ("developer", new DeveloperModeDialog(configPath, config.Settings, new Overlay())),
        ("miyoushe", new MiyousheLoginDialog(miyoushe)),
    };

    var textFitFails = 0;

    foreach (var (name, win) in shots)
    {
        win.WindowStartupLocation = WindowStartupLocation.Manual;
        win.Left = -20000;
        win.Top = -20000;
        win.ShowInTaskbar = false;
        win.Topmost = false;
        win.Show();
        Pump(250);
        win.UpdateLayout();
        textFitFails += CheckTextFits(name, win);

        var w = (int)Math.Ceiling(win.ActualWidth * 1.5);
        var h = (int)Math.Ceiling(win.ActualHeight * 1.5);
        var rtb = new RenderTargetBitmap(w, h, 144, 144, PixelFormats.Pbgra32);
        rtb.Render((Visual)win.Content);

        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(rtb));

        using (var file = File.Create(Path.Combine(outDir, name + ".png")))
        {
            encoder.Save(file);
        }

        Console.WriteLine($"{name} {win.ActualWidth:0}x{win.ActualHeight:0}");
        win.Close();
        Pump(120);
    }

    ReportTextFits(textFitFails);
    app.Shutdown();
}

/// <summary>
/// 按钮切字守门：主题模板的 Padding(9)+边框(1) 要吃掉 20px 高，写死 Height 的按钮
/// 一旦小于「文字行高+20」就把字上下切掉（0.7.191 真机事故）。这里在离线布局后
/// 逐颗按钮量「文字需要的高 vs 内容区实际给的高」，不够就响亮报 FAIL 并把退出码置 2。
/// </summary>
static int CheckTextFits(string tag, Window win)
{
    var fails = 0;

    void Walk(DependencyObject node)
    {
        if (node is System.Windows.Controls.Button b && b.Content is string s && s.Length > 0
            && b.ActualHeight >= 1)   // 折叠页里的钮没参与布局，量不出高度，跳过
        {
            var probe = new TextBlock
            {
                Text = s,
                FontSize = b.FontSize,
                FontWeight = b.FontWeight,
                FontFamily = b.FontFamily,
            };
            probe.Measure(new System.Windows.Size(double.PositiveInfinity, double.PositiveInfinity));

            var avail = b.ActualHeight - b.Padding.Top - b.Padding.Bottom
                        - b.BorderThickness.Top - b.BorderThickness.Bottom;

            if (probe.DesiredSize.Height > avail + 0.5)
            {
                fails++;
                Console.WriteLine($"TEXTFIT FAIL {tag} 「{s}」 文字需 {probe.DesiredSize.Height:0.#} > 内容区 {avail:0.#}（钮高 {b.ActualHeight:0.#}）");
            }
        }

        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
        {
            Walk(VisualTreeHelper.GetChild(node, i));
        }
    }

    Walk(win);
    return fails;
}

static void ReportTextFits(int fails)
{
    if (fails > 0)
    {
        Console.WriteLine($"TEXTFIT FAILS: {fails}");
        Environment.ExitCode = 2;
    }
    else
    {
        Console.WriteLine("TEXTFIT OK：所有按钮文字高度都够");
    }
}

/// <summary>验证「收回长按档」的新流程：两格填「无」只是编辑，点保存才删 override。</summary>
static void RunHoldRemove(string configPath, string character)
{
    var win = new SkillTimeEditor(configPath, ConfigLoader.Load(configPath).Config, character);
    win.WindowStartupLocation = WindowStartupLocation.Manual;
    win.Left = -20000;
    win.Top = -20000;
    win.Topmost = false;
    win.ShowInTaskbar = false;
    win.Show();
    Pump(300);
    win.UpdateLayout();

    var type = typeof(SkillTimeEditor);
    const BindingFlags Flags = BindingFlags.NonPublic | BindingFlags.Instance;
    var hash = () => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(configPath)));
    var cdHold = (System.Windows.Controls.TextBox)type.GetField("_cdHold", Flags)!.GetValue(win)!;
    var durHold = (System.Windows.Controls.TextBox)type.GetField("_durHold", Flags)!.GetValue(win)!;
    var pressCd = (System.Windows.Controls.CheckBox)type.GetField("_pressCd", Flags)!.GetValue(win)!;

    Console.WriteLine($"before={hash()} hold={cdHold.Text}/{durHold.Text} pressCdEnabled={pressCd.IsEnabled}");
    cdHold.Text = "无";
    durHold.Text = "无";
    Pump(150);
    Console.WriteLine($"afterEdit={hash()} pressCdEnabled={pressCd.IsEnabled}");

    type.GetMethod("Save", Flags)!.Invoke(win, null);
    Pump(300);

    var cfg = ConfigLoader.Load(configPath).Config;
    var still = cfg.Overrides.TryGetValue(CharacterNames.Resolve(character), out var slots) && slots.ContainsKey("E/hold");
    Console.WriteLine($"afterSave={hash()} holdOverrideStillThere={still}");

    win.Close();
    Pump(100);
}

/// <summary>验证「Q 角色改成 E」后会自动取消「仅展示当前监听 Q 技能的角色」筛选。</summary>
static void RunScopeTest(string configPath, string character)
{
    var win = new SkillTimeEditor(configPath, ConfigLoader.Load(configPath).Config, character);
    win.WindowStartupLocation = WindowStartupLocation.Manual;
    win.Left = -20000;
    win.Top = -20000;
    win.Topmost = false;
    win.ShowInTaskbar = false;
    win.Show();
    Pump(300);
    win.UpdateLayout();

    var type = typeof(SkillTimeEditor);
    const BindingFlags Flags = BindingFlags.NonPublic | BindingFlags.Instance;
    var skill = (System.Windows.Controls.ComboBox)type.GetField("_skill", Flags)!.GetValue(win)!;
    var scope = (System.Windows.Controls.CheckBox)type.GetField("_onlyBurst", Flags)!.GetValue(win)!;

    Console.WriteLine($"start tracked={ConfigLoader.Load(configPath).Config.SkillOf(character)} skill={skill.SelectedItem}");
    skill.SelectedItem = "E";
    Pump(200);
    scope.IsChecked = true;
    type.GetMethod("OnScopeToggled", Flags)!.Invoke(win, null);
    Pump(150);
    Console.WriteLine($"beforeSave checked={scope.IsChecked} skill={skill.SelectedItem}");

    type.GetMethod("Save", Flags)!.Invoke(win, null);
    Pump(300);
    var cfg = ConfigLoader.Load(configPath).Config;
    Console.WriteLine($"afterSave checked={scope.IsChecked} tracked={cfg.SkillOf(character)}");

    win.Close();
    Pump(100);
}

/// <summary>验证「无冷却/无持续时间」：无时置灰，点按钮恢复上一次的数值并重新可编辑。</summary>
static void RunNoneToggle(string configPath, string character)
{
    var win = new SkillTimeEditor(configPath, ConfigLoader.Load(configPath).Config, character);
    win.WindowStartupLocation = WindowStartupLocation.Manual;
    win.Left = -20000;
    win.Top = -20000;
    win.Topmost = false;
    win.ShowInTaskbar = false;
    win.Show();
    Pump(300);
    win.UpdateLayout();

    var type = typeof(SkillTimeEditor);
    const BindingFlags Flags = BindingFlags.NonPublic | BindingFlags.Instance;
    var cd = (System.Windows.Controls.TextBox)type.GetField("_cd", Flags)!.GetValue(win)!;
    var holdCd = (System.Windows.Controls.TextBox)type.GetField("_cdHold", Flags)!.GetValue(win)!;
    var toggles = (System.Collections.IEnumerable)type.GetField("_toggles", Flags)!.GetValue(win)!;
    System.Windows.Controls.Button? cdButton = null;

    foreach (var item in toggles)
    {
        if (item is ITuple t && ReferenceEquals(t[0], cd))
        {
            cdButton = (System.Windows.Controls.Button)t[1];
        }
    }

    Console.WriteLine($"initial cd={cd.Text}/{cd.IsEnabled} holdCd={holdCd.Text}/{holdCd.IsEnabled}");

    cdButton!.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
    Pump(120);
    Console.WriteLine($"afterNone cd={cd.Text}/{cd.IsEnabled}");

    cdButton.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
    Pump(120);
    Console.WriteLine($"afterRestore cd={cd.Text}/{cd.IsEnabled}");

    win.Close();
    Pump(100);
}

/// <summary>验证「已无」保存：界面保留数值/显示 0，写盘写 "无"。</summary>
static void RunNoneSave(string configPath, string character)
{
    var win = new SkillTimeEditor(configPath, ConfigLoader.Load(configPath).Config, character);
    win.WindowStartupLocation = WindowStartupLocation.Manual;
    win.Left = -20000;
    win.Top = -20000;
    win.Topmost = false;
    win.ShowInTaskbar = false;
    win.Show();
    Pump(300);
    win.UpdateLayout();

    var type = typeof(SkillTimeEditor);
    const BindingFlags Flags = BindingFlags.NonPublic | BindingFlags.Instance;
    var cd = (System.Windows.Controls.TextBox)type.GetField("_cd", Flags)!.GetValue(win)!;
    var toggles = (System.Collections.IEnumerable)type.GetField("_toggles", Flags)!.GetValue(win)!;
    System.Windows.Controls.Button? cdButton = null;

    foreach (var item in toggles)
    {
        if (item is ITuple t && ReferenceEquals(t[0], cd))
        {
            cdButton = (System.Windows.Controls.Button)t[1];
        }
    }

    cdButton!.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
    Pump(120);
    Console.WriteLine($"beforeSave cd={cd.Text}/{cd.IsEnabled}");

    type.GetMethod("Save", Flags)!.Invoke(win, null);
    Pump(300);

    var cfg = ConfigLoader.Load(configPath).Config;
    var key = CharacterNames.Resolve(character);
    var ov = cfg.Overrides.TryGetValue(key, out var slots) && slots.TryGetValue("E/tap", out var o) ? o.Cd : null;
    Console.WriteLine($"afterSave cd={cd.Text}/{cd.IsEnabled} override={ov}");

    win.Close();
    Pump(100);
}

/// <summary>保存过「无」后重新打开：框里应显示 BWIKI 原值（12）并置灰，点按钮恢复为 12。</summary>
static void RunNoneFallback(string configPath, string character)
{
    var win = new SkillTimeEditor(configPath, ConfigLoader.Load(configPath).Config, character);
    win.WindowStartupLocation = WindowStartupLocation.Manual;
    win.Left = -20000;
    win.Top = -20000;
    win.Topmost = false;
    win.ShowInTaskbar = false;
    win.Show();
    Pump(300);
    win.UpdateLayout();

    var type = typeof(SkillTimeEditor);
    const BindingFlags Flags = BindingFlags.NonPublic | BindingFlags.Instance;
    var dur = (System.Windows.Controls.TextBox)type.GetField("_dur", Flags)!.GetValue(win)!;
    var toggles = (System.Collections.IEnumerable)type.GetField("_toggles", Flags)!.GetValue(win)!;
    System.Windows.Controls.Button? durButton = null;

    foreach (var item in toggles)
    {
        if (item is ITuple t && ReferenceEquals(t[0], dur))
        {
            durButton = (System.Windows.Controls.Button)t[1];
        }
    }

    Console.WriteLine($"initial dur={dur.Text}/{dur.IsEnabled} button={durButton?.Content}");
    durButton!.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
    Pump(120);
    Console.WriteLine($"afterRestore dur={dur.Text}/{dur.IsEnabled} button={durButton.Content}");

    win.Close();
    Pump(100);
}

/// <summary>复现用户流程：12→改 11 保存→点无，看会不会跳回 12。</summary>
static void RunNoneFlow(string configPath, string character)
{
    var win = new SkillTimeEditor(configPath, ConfigLoader.Load(configPath).Config, character);
    win.WindowStartupLocation = WindowStartupLocation.Manual;
    win.Left = -20000;
    win.Top = -20000;
    win.Topmost = false;
    win.ShowInTaskbar = false;
    win.Show();
    Pump(300);
    win.UpdateLayout();

    var type = typeof(SkillTimeEditor);
    const BindingFlags Flags = BindingFlags.NonPublic | BindingFlags.Instance;
    var dur = (System.Windows.Controls.TextBox)type.GetField("_dur", Flags)!.GetValue(win)!;
    var toggles = (System.Collections.IEnumerable)type.GetField("_toggles", Flags)!.GetValue(win)!;
    System.Windows.Controls.Button? durButton = null;

    foreach (var item in toggles)
    {
        if (item is ITuple t && ReferenceEquals(t[0], dur))
        {
            durButton = (System.Windows.Controls.Button)t[1];
        }
    }

    Console.WriteLine($"initial dur={dur.Text}/{dur.IsEnabled}");
    dur.Text = "11";
    Pump(100);
    type.GetMethod("Save", Flags)!.Invoke(win, null);
    Pump(300);

    var cfg = ConfigLoader.Load(configPath).Config;
    var key = CharacterNames.Resolve(character);
    var ov = cfg.Overrides.TryGetValue(key, out var slots) && slots.TryGetValue("E/tap", out var o) ? o.Dur : null;
    Console.WriteLine($"afterSave dur={dur.Text}/{dur.IsEnabled} override={ov}");

    durButton!.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
    Pump(150);
    Console.WriteLine($"afterNone dur={dur.Text}/{dur.IsEnabled} button={durButton.Content}");

    // 再保存一次（用户的实际流程：点无后保存），应写 dur=无 + durLast=11，重开仍显示 11。
    type.GetMethod("Save", Flags)!.Invoke(win, null);
    Pump(300);
    var cfg2 = ConfigLoader.Load(configPath).Config;
    var ov2 = cfg2.Overrides.TryGetValue(key, out var slots2) && slots2.TryGetValue("E/tap", out var o2) ? o2 : null;
    Console.WriteLine($"afterNoneSave dur={dur.Text}/{dur.IsEnabled} override={ov2?.Dur} last={ov2?.DurLast}");

    win.Close();
    Pump(100);
}

/// <summary>长按 CD：填 11 保存 → 点无 → 保存，cdLast 应为 11，不能丢成 0/12。</summary>
static void RunHoldFlow(string configPath, string character)
{
    var win = new SkillTimeEditor(configPath, ConfigLoader.Load(configPath).Config, character);
    win.WindowStartupLocation = WindowStartupLocation.Manual;
    win.Left = -20000;
    win.Top = -20000;
    win.Topmost = false;
    win.ShowInTaskbar = false;
    win.Show();
    Pump(300);
    win.UpdateLayout();

    var type = typeof(SkillTimeEditor);
    const BindingFlags Flags = BindingFlags.NonPublic | BindingFlags.Instance;
    var cdHold = (System.Windows.Controls.TextBox)type.GetField("_cdHold", Flags)!.GetValue(win)!;
    var toggles = (System.Collections.IEnumerable)type.GetField("_toggles", Flags)!.GetValue(win)!;
    System.Windows.Controls.Button? btn = null;

    foreach (var item in toggles)
    {
        if (item is ITuple t && ReferenceEquals(t[0], cdHold))
        {
            btn = (System.Windows.Controls.Button)t[1];
        }
    }

    Console.WriteLine($"initial holdCd={cdHold.Text}/{cdHold.IsEnabled}");

    // 初始是「已无」，先恢复编辑，再填 11 保存。
    btn!.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
    Pump(100);
    cdHold.Text = "11";
    type.GetMethod("Save", Flags)!.Invoke(win, null);
    Pump(300);

    var key = CharacterNames.Resolve(character);
    var cfg1 = ConfigLoader.Load(configPath).Config;
    var ov1 = cfg1.Overrides.TryGetValue(key, out var s1) && s1.TryGetValue("E/hold", out var o1) ? o1 : null;
    Console.WriteLine($"afterSave holdCd={cdHold.Text}/{cdHold.IsEnabled} cd={ov1?.Cd} cdLast={ov1?.CdLast}");

    // 点无并保存。
    btn.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
    Pump(100);
    type.GetMethod("Save", Flags)!.Invoke(win, null);
    Pump(300);

    var cfg2 = ConfigLoader.Load(configPath).Config;
    var ov2 = cfg2.Overrides.TryGetValue(key, out var s2) && s2.TryGetValue("E/hold", out var o2) ? o2 : null;
    Console.WriteLine($"afterNoneSave holdCd={cdHold.Text}/{cdHold.IsEnabled} cd={ov2?.Cd} cdLast={ov2?.CdLast} dur={ov2?.Dur}");

    win.Close();
    Pump(100);
}

/// <summary>用户场景：E/hold 的 CD 已无、DUR=4 且勾着「按下触发 DUR」。
/// 点「无持续时间」应当场取消并禁用「按下触发 DUR」；保存后 dur=无，引擎不再显示 DUR。</summary>
static void RunHoldDurNone(string sourceConfig, string character, string outDir)
{
    var temp = Path.Combine(outDir, "hold-dur-none.json");
    File.Copy(sourceConfig, temp, true);
    var key = CharacterNames.Resolve(character);

    var seed = ConfigWriter.WriteOverrideFile(temp, key, "E/hold", "无", "4", "press", null, "11", null);
    Console.WriteLine($"seed={seed.Ok} {seed.Error}");

    var cfg = ConfigLoader.Load(temp).Config;
    var win = new SkillTimeEditor(temp, cfg, character);
    win.WindowStartupLocation = WindowStartupLocation.Manual;
    win.Left = -20000;
    win.Top = -20000;
    win.Topmost = false;
    win.ShowInTaskbar = false;
    win.Show();
    Pump(300);
    win.UpdateLayout();

    var type = typeof(SkillTimeEditor);
    const BindingFlags Flags = BindingFlags.NonPublic | BindingFlags.Instance;
    var durHold = (System.Windows.Controls.TextBox)type.GetField("_durHold", Flags)!.GetValue(win)!;
    var pressDur = (System.Windows.Controls.CheckBox)type.GetField("_fromPressHold", Flags)!.GetValue(win)!;
    var toggles = (System.Collections.IEnumerable)type.GetField("_toggles", Flags)!.GetValue(win)!;
    System.Windows.Controls.Button? btn = null;

    foreach (var item in toggles)
    {
        if (item is ITuple t && ReferenceEquals(t[0], durHold))
        {
            btn = (System.Windows.Controls.Button)t[1];
        }
    }

    Console.WriteLine($"initial dur={durHold.Text}/{durHold.IsEnabled} pressDur={pressDur.IsChecked}/{pressDur.IsEnabled}");

    btn!.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
    Pump(150);
    Console.WriteLine($"afterNone dur={durHold.Text}/{durHold.IsEnabled} pressDur={pressDur.IsChecked}/{pressDur.IsEnabled}");

    type.GetMethod("Save", Flags)!.Invoke(win, null);
    Pump(300);

    var after = ConfigLoader.Load(temp).Config;
    var ov = after.Overrides.TryGetValue(key, out var slots) && slots.TryGetValue("E/hold", out var o) ? o : null;
    var hold = after.Characters.TryGetValue(key, out var skills) && skills.TryGetValue("E", out var entry) ? entry.Hold : null;
    Console.WriteLine($"afterSave ov.dur={ov?.Dur} last={ov?.DurLast} from={ov?.DurFrom} effectiveHasAny={hold?.HasAny}");

    win.Close();
    Pump(100);
}

// 复现用：队伍栏没画出来（加载中/切屏/半张）时，自动检查不该再跑 OCR ——
// 真机日志 20261021 一天里这种帧有 1751 次，每次 OCR 约 0.57s，纯白烧 CPU，日志还刷了 7700 多行。
static void RunTeamBlankProbe(string configPath, string outDir)
{
    Log.Open(Path.Combine(outDir, "logs-team-blank"));

    // 一块纯黑的窗口摆在屏幕右侧，让"队伍栏条带"正好落在黑块上（模拟 HUD 没画出来的画面）
    var probe = new System.Windows.Window
    {
        Title = "探针黑块（队伍栏不可见）",
        Width = 1200,
        Height = 600,
        Left = 3000,
        Top = 0,
        Background = System.Windows.Media.Brushes.Black,
        Topmost = true,
        ShowInTaskbar = false,
    };
    probe.Show();

    // 把"游戏进程"指到探针自己（用真实进程名：`dotnet xxx.dll` 跑的时候进程名是 dotnet），
    // 队伍栏区域就落在那块黑窗口上
    var tempConfig = Path.Combine(outDir, "probe-team.json");
    var self = Path.GetFileNameWithoutExtension(Environment.ProcessPath) ?? "WindowProbe";
    var root = JsonNode.Parse(File.ReadAllText(configPath))!.AsObject();
    root["settings"]!.AsObject()["gameProcesses"] = new JsonArray(JsonValue.Create(self));
    File.WriteAllText(tempConfig, root.ToJsonString());

    var config = ConfigLoader.Load(tempConfig).Config;
    var host = new Host(System.Windows.Application.Current!, config, tempConfig);

    var method = typeof(Host).GetMethod("AutoCheckTeam", BindingFlags.NonPublic | BindingFlags.Instance);
    var task = (Task)method!.Invoke(host, null)!;
    task.Wait();

    Log.Close();
    probe.Close();

    var text = File.Exists(Log.FilePath) ? File.ReadAllText(Log.FilePath) : "";
    var ocrRows = text.Split('\n').Count(l => l.Contains("队伍栏 OCR 第"));
    var skipped = text.Contains("队伍栏还没画全");

    Console.WriteLine($"ocrRows={ocrRows} skipped={skipped}");
    Console.WriteLine(ocrRows == 0 && skipped
        ? "PASS：队伍栏没画全时没有跑 OCR"
        : $"FAIL：队伍栏没画全还是跑了 {ocrRows} 行 OCR");
}

// 复现用：遮罩窗口（=程序主窗口）被关掉之后，程序必须自己收摊 ——
// 不能继续每 16ms 撞一次「关闭窗口后…」异常，也不能变成打不开遮罩的僵尸进程。
static void RunOverlayClosedProbe(System.Windows.Application app, string configPath, string outDir)
{
    Log.Open(Path.Combine(outDir, "logs-overlay-closed"));

    // 探针跑的是 `dotnet WindowProbe.dll`，进程路径是 dotnet.exe；程序启动时会顺手把开机自启
    // 刷新成"当前 exe"⇒ 那样会把用户注册表里的自启项改成 dotnet.exe。跑之前存一份，跑完还原。
    const string runKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    string? savedRun = null;
    var hadRun = false;

    try
    {
        using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(runKey);
        savedRun = key?.GetValue("SkillTimer") as string;
        hadRun = savedRun is not null;
    }
    catch (Exception e)
    {
        Console.WriteLine("读开机自启项失败（继续跑）：" + e.Message);
    }

    // 探针配置：关掉「切出游戏收起遮罩」，这样没有游戏在跑时 Render 也会走 Show() 分支（和真机一致）。
    var tempConfig = Path.Combine(outDir, "probe-characters.json");
    var root = JsonNode.Parse(File.ReadAllText(configPath))!.AsObject();
    root["overlay"]!.AsObject()["hideWhenGameUnfocused"] = false;
    File.WriteAllText(tempConfig, root.ToJsonString());

    var config = ConfigLoader.Load(tempConfig).Config;
    var host = new Host(app, config, tempConfig);

    var overlayField = typeof(Host).GetField("_overlay", BindingFlags.NonPublic | BindingFlags.Instance);
    var closer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(300) };
    var watchdog = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(4) };
    var closed = false;

    closer.Tick += (_, _) =>
    {
        closer.Stop();
        var overlay = (Window?)overlayField?.GetValue(host);
        Log.Info("[探针] 关闭遮罩窗口（模拟主窗口被关掉）");
        closed = true;
        overlay?.Close();
    };

    watchdog.Tick += (_, _) =>
    {
        watchdog.Stop();
        Log.Info("[探针] 看门狗：4 秒还没自己退出，强制退出");
        app.Shutdown(0);
    };

    closer.Start();
    watchdog.Start();

    var started = Environment.TickCount64;
    var code = 0;
    var crash = "";

    try
    {
        code = host.Run();
    }
    catch (Exception e)
    {
        crash = e.GetType().Name + ": " + e.Message;
    }

    var elapsed = Environment.TickCount64 - started;
    closer.Stop();
    watchdog.Stop();

    // 还原开机自启项（探针不许留下副作用）
    try
    {
        using var key = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(runKey, writable: true);

        if (key is not null)
        {
            if (hadRun)
            {
                key.SetValue("SkillTimer", savedRun!, Microsoft.Win32.RegistryValueKind.String);
            }
            else
            {
                key.DeleteValue("SkillTimer", throwOnMissingValue: false);
            }
        }
    }
    catch (Exception e)
    {
        Console.WriteLine("还原开机自启项失败：" + e.Message);
    }

    Log.Close();   // 先关掉日志再读：写句柄还开着时 ReadAllText 会撞文件占用
    var text = File.Exists(Log.FilePath) ? File.ReadAllText(Log.FilePath) : "";
    var storms = text.Split('\n').Count(l => l.Contains("Render 异常"));
    var selfExit = crash.Length == 0 && elapsed < 3000;

    Console.WriteLine($"closed={closed} exit={code} elapsedMs={elapsed} renderStorms={storms} crash={crash}");
    Console.WriteLine(closed && storms == 0 && selfExit
        ? "PASS：遮罩被关后程序自己退出，且没有 Render 异常"
        : $"FAIL：Render 异常 {storms} 条，selfExit={selfExit} crash={crash}");
}

// 开发者模式自动拾取页截图：通过反射切到第二页，核对 12 个参数是否都在视口内。
static void RunDeveloperAuto(string configPath, string outDir)
{
    var cfg = ConfigLoader.Load(configPath).Config;
    var win = new DeveloperModeDialog(configPath, cfg.Settings, new Overlay())
    {
        WindowStartupLocation = WindowStartupLocation.Manual,
        Left = -20000,
        Top = -20000,
        ShowInTaskbar = false,
        Topmost = false,
    };

    win.Show();
    Pump(250);

    var show = typeof(DeveloperModeDialog).GetMethod("ShowPage",
        BindingFlags.Instance | BindingFlags.NonPublic);
    show?.Invoke(win, new object[] { false });
    Pump(150);
    win.UpdateLayout();

    var fails = CheckTextFits("developer-auto", win);
    var w = (int)Math.Ceiling(win.ActualWidth * 1.5);
    var h = (int)Math.Ceiling(win.ActualHeight * 1.5);
    var rtb = new RenderTargetBitmap(w, h, 144, 144, PixelFormats.Pbgra32);
    rtb.Render((Visual)win.Content);

    var encoder = new PngBitmapEncoder();
    encoder.Frames.Add(BitmapFrame.Create(rtb));

    using (var file = File.Create(Path.Combine(outDir, "developer-auto.png")))
    {
        encoder.Save(file);
    }

    Console.WriteLine($"developer-auto {win.ActualWidth:0}x{win.ActualHeight:0} textfitFails={fails}");
    win.Close();
    Pump(100);
}

// 循环预览取证：直接喂 OverlayPreview.Build，在各时间点各截一帧。
static void RunOverlayPreview(string outDir)
{
    var win = new Overlay
    {
        WindowStartupLocation = WindowStartupLocation.Manual,
        Left = -20000,
        Top = -20000,
        ShowInTaskbar = false,
        Topmost = false,
    };

    win.Show();
    Pump(150);
    win.SetDeveloperAnchors(FClickAnchors.CloneDefaults());

    var config = new OverlayConfig();

    var shots = new HashSet<long> { 0, 3000, 5000, 6000, 7000, 8000 };

    for (long ms = 0; ms <= 8100; ms += 100)
    {
        win.Apply(OverlayPreview.Build(ms, 0), config);
        Pump(5);

        if (!shots.Contains(ms))
        {
            continue;
        }

        var w = (int)Math.Ceiling(win.Width * 1.5);
        var h = (int)Math.Ceiling(win.Height * 1.5);
        var rtb = new RenderTargetBitmap(w, h, 144, 144, PixelFormats.Pbgra32);
        rtb.Render((Visual)win.Content);

        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(rtb));

        var path = Path.Combine(outDir, $"overlay-preview-{ms}.png");

        using (var file = File.Create(path))
        {
            encoder.Save(file);
        }

        Console.WriteLine($"overlay-preview-{ms} -> {path}");
    }

    win.Close();
    Pump(100);
}

// 显示设置两页签各自截图：布局页要够高、颜色页不能裁掉底部按钮。
static void RunDisplayTabs(string configPath, string outDir)
{
    var config = ConfigLoader.Load(configPath).Config;
    var win = new DisplaySettingsDialog(config.Overlay)
    {
        WindowStartupLocation = WindowStartupLocation.Manual,
        Left = -20000,
        Top = -20000,
        ShowInTaskbar = false,
        Topmost = false,
    };

    win.Show();
    Pump(200);
    var switchTab = typeof(DisplaySettingsDialog).GetMethod("SwitchTab",
        BindingFlags.NonPublic | BindingFlags.Instance)
        ?? throw new InvalidOperationException("找不到 SwitchTab");

    for (var i = 0; i < 2; i++)
    {
        switchTab.Invoke(win, [i]);
        Pump(150);
        win.UpdateLayout();

        var w = (int)Math.Ceiling(win.ActualWidth * 1.5);
        var h = (int)Math.Ceiling(win.ActualHeight * 1.5);
        var rtb = new RenderTargetBitmap(w, h, 144, 144, PixelFormats.Pbgra32);
        rtb.Render((Visual)win.Content);

        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(rtb));

        var path = Path.Combine(outDir, $"display-tab-{i}.png");

        using (var file = File.Create(path))
        {
            encoder.Save(file);
        }

        Console.WriteLine($"display-tab-{i} {win.ActualWidth:0}x{win.ActualHeight:0} -> {path}");
    }

    win.Close();
    Pump(100);
}

// 离线验证 WebView2 能不能在这台机器上起来；拍不到画面（子 HWND 不进 RenderTargetBitmap），
// 只看 CoreWebView2 是否就绪、导航到了哪个 URL、失败时状态栏写了什么。
static void RunMiyousheWebProbe()
{
    var service = new MiyousheService(Path.Combine(Path.GetTempPath(),
        "skilltimer-webprobe-" + Guid.NewGuid().ToString("N") + ".json"));
    service.Load();

    var win = new MiyousheWebLoginWindow(service)
    {
        WindowStartupLocation = WindowStartupLocation.Manual,
        Left = -20000,
        Top = -20000,
        ShowInTaskbar = false,
        Topmost = false,
    };

    win.Show();
    var flags = BindingFlags.NonPublic | BindingFlags.Instance;
    var webField = typeof(MiyousheWebLoginWindow).GetField("_web", flags);
    var statusField = typeof(MiyousheWebLoginWindow).GetField("_status", flags);
    var deadline = Environment.TickCount64 + 25000;

    while (Environment.TickCount64 < deadline)
    {
        Pump(250);
        var web = webField?.GetValue(win);
        var core = web?.GetType().GetProperty("CoreWebView2")?.GetValue(web);

        if (core is not null)
        {
            var source = core.GetType().GetProperty("Source")?.GetValue(core) as string;

            if (!string.IsNullOrEmpty(source) && source != "about:blank")
            {
                Console.WriteLine("webview ready source=" + source);
                win.Close();
                Pump(800);
                return;
            }
        }
    }

    var status = (statusField?.GetValue(win) as TextBlock)?.Text;
    Console.WriteLine("webview NOT ready; status=" + status);
    win.Close();
    Pump(800);
}

static void Pump(int ms)
{    var until = Environment.TickCount64 + ms;
    while (Environment.TickCount64 < until)
    {
        Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.Background);
        Thread.Sleep(10);
    }
}
