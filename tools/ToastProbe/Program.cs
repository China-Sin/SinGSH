using System.Globalization;
using System.IO;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using SkillTimer.Core;

// 离线布局探针：不建窗口、不显示，只 Measure/Arrange，专门回答「Canvas.SetBottom 的子元素到底被摆到哪」。
// 真机上「识别成功后 1 秒的队伍提示」看不见，先确认不是这一层的地基坏了。

static string Report(string name, Canvas canvas, UIElement child, double areaH)
{
    var offset = VisualTreeHelper.GetOffset((Visual)child);
    var bottomGap = areaH - offset.Y - child.RenderSize.Height;

    // IsVisible 要接到 PresentationSource 才可能为 true，这里没窗口，所以只看 Visibility，
    // IsVisible 一并打出来只为了别被它误导
    return string.Format(CultureInfo.InvariantCulture,
        "{0,-22} 尺寸 {1,7:0.#}x{2,-6:0.#} 位置=({3,7:0.#},{4,7:0.#}) 距底 {5,7:0.#} Visibility={6} IsVisible={7}",
        name, child.RenderSize.Width, child.RenderSize.Height,
        offset.X, offset.Y, bottomGap, ((FrameworkElement)child).Visibility, child.IsVisible);
}

static TextBlock MakeToast(double width, double fontSize) => new()
{
    FontFamily = new FontFamily("Microsoft YaHei UI"),
    FontWeight = FontWeights.Bold,
    FontSize = fontSize,
    Foreground = Brushes.White,
    TextAlignment = TextAlignment.Center,
    Width = width,
    IsHitTestVisible = false,
    Visibility = Visibility.Visible,
    Text = "队伍 1  沃雅妮莎 2  奥黛塔 3  琳妮特 4  薇斯纳",
};

static (Canvas canvas, TextBlock toast, TextBlock notice) Build(double areaW, double areaH, bool canvasHasOwnSize)
{
    var canvas = new Canvas();
    if (canvasHasOwnSize)
    {
        canvas.Width = areaW;
        canvas.Height = areaH;
    }

    var notice = new TextBlock
    {
        FontSize = 13,
        Foreground = Brushes.Orange,
        Text = "橙字提示",
        Visibility = Visibility.Visible,
    };
    Canvas.SetLeft(notice, 24);
    Canvas.SetBottom(notice, 24);
    canvas.Children.Add(notice);

    var toast = MakeToast(587, 17);
    Canvas.SetBottom(toast, 28);
    Canvas.SetLeft(toast, (areaW - 587) / 2);
    canvas.Children.Add(toast);

    canvas.Measure(new Size(areaW, areaH));
    canvas.Arrange(new Rect(0, 0, areaW, areaH));

    return (canvas, toast, notice);
}

// WPF 布局必须在 STA 线程上跑；顶层语句默认 MTA，所以显式起一个 STA 线程
var sta = new Thread(Run);
sta.SetApartmentState(ApartmentState.STA);
sta.Start();
sta.Join();

static void Run()
{
    // 主题必须在**任何一扇窗被构造之前**装上：那些窗的静态刷子字段是"第一次用到时"才求值的，
    // 晚装就来不及（会一路用回手调的备用色），审计出来的就不是主题的效果了
    var appTheme = new Application();
    var themeType = System.Reflection.Assembly.Load("SkillTimer").GetType("SkillTimer.Theme")!;
    themeType.GetMethod("Apply")!.Invoke(null, new object[] { appTheme });
    Console.WriteLine("K0 主题装载=" + themeType.GetProperty("Loaded")!.GetValue(null) + "　" + themeType.GetMethod("Describe")!.Invoke(null, null));

    // 情形 A：Canvas 自己有宽高（理论上不该影响，但真机上 Content 是无尺寸的 Canvas）
    var a = Build(2560, 1440, true);
    Console.WriteLine("A Canvas 有显式宽高 2560x1440");
    Console.WriteLine("   " + Report("toast(Bottom=28)", a.canvas, a.toast, 1440));
    Console.WriteLine("   " + Report("notice(Bottom=24)", a.canvas, a.notice, 1440));

    // 情形 B：Canvas 无宽高，只靠 Arrange 的矩形给尺寸 —— 这就是 Overlay 里 Content = _canvas 的真实形态
    var b = Build(2560, 1440, false);
    Console.WriteLine("B Canvas 无宽高，Arrange 到 2560x1440");
    Console.WriteLine("   " + Report("toast(Bottom=28)", b.canvas, b.toast, 1440));
    Console.WriteLine("   " + Report("notice(Bottom=24)", b.canvas, b.notice, 1440));

    // 情形 C：只设 Top 不设 Bottom（数字块用的就是 Top），拿来当对照组
    var c = Build(2560, 1440, false);
    Canvas.SetBottom(c.toast, double.NaN);
    Canvas.SetTop(c.toast, 1440 - 28 - 26);
    c.canvas.Measure(new Size(2560, 1440));
    c.canvas.Arrange(new Rect(0, 0, 2560, 1440));
    Console.WriteLine("C 改用 Top 摆放（对照）");
    Console.WriteLine("   " + Report("toast(Top=1386)", c.canvas, c.toast, 1440));

    // 情形 D：0.7.8 的真实做法 —— 量文字实际尺寸后自己算 Left/Top（Overlay.PlaceToast 同一套算术）
    var d = new Canvas();
    var txt = new TextBlock
    {
        FontFamily = new FontFamily("Microsoft YaHei UI"),
        FontWeight = FontWeights.Bold,
        Text = "队伍 1  沃雅妮莎 2  奥黛塔 3  琳妮特 4  薇斯纳",
        TextAlignment = TextAlignment.Center,
        Visibility = Visibility.Visible,
    };
    var host = new Border
    {
        Background = new SolidColorBrush(Color.FromArgb(0xCC, 0x0A, 0x0C, 0x12)),
        CornerRadius = new CornerRadius(8),
        Padding = new Thickness(18, 8, 18, 8),
        Child = txt,
    };
    d.Children.Add(host);

    const double areaW = 2560, areaH = 1440;
    txt.FontSize = Math.Max(20, areaH * 0.026);
    txt.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
    var maxText = Math.Max(80, areaW * 0.9);
    if (txt.DesiredSize.Width > maxText)
    {
        txt.Measure(new Size(maxText, double.PositiveInfinity));
    }

    host.Width = Math.Min(maxText, txt.DesiredSize.Width) + 36;
    host.Height = txt.DesiredSize.Height + 16;
    Canvas.SetLeft(host, Math.Max(0, (areaW - host.Width) / 2));
    Canvas.SetTop(host, Math.Max(0, areaH - 28 - host.Height));
    d.Measure(new Size(areaW, areaH));
    d.Arrange(new Rect(0, 0, areaW, areaH));

    var off = VisualTreeHelper.GetOffset((Visual)host);
    var centerErr = Math.Abs((off.X + host.RenderSize.Width / 2) - areaW / 2);
    var bottomGap = areaH - off.Y - host.RenderSize.Height;

    Console.WriteLine("D 量尺寸后算 Left/Top（0.7.8 采用）");
    Console.WriteLine(string.Format(CultureInfo.InvariantCulture,
        "   字号 {0:0.#} 文字量出 {1:0.#}x{2:0.#} 底衬 {3:0.#}x{4:0.#} 位置=({5:0.#},{6:0.#}) 距底 {7:0.#} 水平居中误差 {8:0.###} 右边距窗口 {9:0.#}",
        txt.FontSize, txt.DesiredSize.Width, txt.DesiredSize.Height,
        host.RenderSize.Width, host.RenderSize.Height, off.X, off.Y, bottomGap, centerErr, areaW - (off.X + host.RenderSize.Width)));

    Console.WriteLine(centerErr < 0.5 && bottomGap > 27.5 && bottomGap < 29 && off.X >= 0
        ? "   判定：居中且整块离底 28，通过"
        : "   判定：不对，这套算术有问题");

    // 情形 E：0.7.19 的「这一行是谁？」窗 —— 沙箱里跑不了 GUI，但能离线构造一次，
    // 证明两条路都不抛异常、按内容长高（用户截图里「保存/取消」被截掉就是没长高），
    // 并且切模式真的换了版面（主角版面比选角色版面高）。
    var asm = System.Reflection.Assembly.Load("SkillTimer");
    var dlgType = asm.GetType("SkillTimer.RowOwnerDialog");

    if (dlgType is null)
    {
        Console.WriteLine("E 找不到 SkillTimer.RowOwnerDialog，跳过");
        return;
    }

    var names = new List<string> { "沃雅妮莎", "奥黛塔", "琳妮特", "薇斯纳", "水主", "香菱" };

    double HeightOf(Window dlg)
    {
        var content = (FrameworkElement)dlg.Content;
        content.Measure(new Size(dlg.Width, 4000));
        content.Arrange(new Rect(0, 0, dlg.Width, content.DesiredSize.Height));
        return content.DesiredSize.Height;
    }

    var asCharacter = (Window)Activator.CreateInstance(dlgType,
        new object?[] { 1, "沃 雅", "最近的是 沃雅妮莎，但差 2 个字", "", "", names })!;
    var asTravelerOnly = (Window)Activator.CreateInstance(dlgType,
        new object?[] { 0, null, "", "失序", "水", names })!;

    var hChar = HeightOf(asCharacter);
    var hTraveler = HeightOf(asTravelerOnly);

    Console.WriteLine("E 「这一行是谁？」窗离线构造");
    Console.WriteLine(string.Format(CultureInfo.InvariantCulture,
        "   选角色版面需要 {0:0.#} DIP；主角版面需要 {1:0.#} DIP；两扇窗 SizeToContent={2}/{3}",
        hChar, hTraveler, asCharacter.SizeToContent, asTravelerOnly.SizeToContent));

    var ok = hChar > 120 && hTraveler > hChar
        && asCharacter.SizeToContent == SizeToContent.Height
        && asTravelerOnly.SizeToContent == SizeToContent.Height;

    Console.WriteLine(ok
        ? "   判定：两条路都建得起来、都按内容长高（按钮不会再被截），主角版面确实更长 ⇒ 模式切换真的换了版面"
        : "   判定：不对，回去看代码");

    // 情形 F：0.7.20 的数值覆盖窗 —— 用户截图实锤「框里选安柏、下面出处却是沃雅妮莎」。
    // 构造函数里就会 SelectedItem=preset ⇒ 走一遍 OnCharacterSelected ⇒ Reload，
    // 所以离线造一扇窗就能验"显示的数是不是这个角色的"，不用真机。
    var editorType = asm.GetType("SkillTimer.SkillTimeEditor");
    var cfgPath = Path.Combine(AppContext.BaseDirectory, "characters.json");

    if (!File.Exists(cfgPath))
    {
        cfgPath = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "SkillTimer", "characters.json"));
    }

    if (editorType is null || !File.Exists(cfgPath))
    {
        Console.WriteLine("F 找不到 SkillTimeEditor 或 characters.json，跳过");
        return;
    }

    var loaded = SkillTimer.Core.ConfigLoader.Load(cfgPath);
    var live = loaded.Config;

    string? Field(object win, string name)
    {
        var f = editorType.GetField(name, System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
        var v = f?.GetValue(win);
        return v switch
        {
            null => null,
            System.Windows.Controls.TextBox tb => tb.Text,
            System.Windows.Controls.TextBlock t2 => t2.Text,
            System.Windows.Visibility vis => vis.ToString(),
            _ => v.ToString(),
        };
    }

    /// <summary>读某个控件字段上的布尔属性（用来判"长按那一格是不是被置灰了"）。</summary>
    bool BoolField(object win, string name)
    {
        var f = editorType.GetField(name, System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
        return f?.GetValue(win) is System.Windows.UIElement el && el.IsEnabled;
    }

    void CheckEditor(string preset, string wantCd, string wantDur, string wantCaptionPart, string mustNotContain)
    {
        var win = Activator.CreateInstance(editorType, new object?[] { cfgPath, live, preset })!;
        var cd = Field(win, "_cd");
        var dur = Field(win, "_dur");
        var cap = Field(win, "_holdCaption");
        string baseLine = (Field(win, "_baseTap") ?? "") + "｜" + (Field(win, "_baseSrc") ?? "");
        var holdOn = BoolField(win, "_cdHold");
        var picked = Field(win, "_picked");

        var good = cd == wantCd && dur == wantDur && (cap ?? "").Contains(wantCaptionPart)
            && !baseLine.Contains(mustNotContain);

        Console.WriteLine(string.Format(CultureInfo.InvariantCulture,
            "   {0} 选「{1}」→ picked={1} cd=[{2}] dur=[{3}] 长按格可用={4} 长按说明=[{5}] 出处行含别人名字={6} ⇒ {7}",
            good ? "通过" : "失败", picked, cd, dur, holdOn, cap, baseLine.Contains(mustNotContain),
            good ? "显示的数就是这个角色的数" : "数字和角色对不上！"));
    }

    Console.WriteLine("F 数值覆盖窗离线复现「选安柏显示别人的数」");
    CheckEditor("安柏", "15", "无", "该角色无长按", "沃雅妮莎");
    CheckEditor("钟离", "4", "20", "有独立的长按数值", "沃雅妮莎");
    CheckEditor("夏洛蒂", "12", "6", "沿用点按值", "沃雅妮莎");
    CheckEditor("菲谢尔", "25", "10", "该角色无长按", "沃雅妮莎");

    // 情形 G：用户 0.7.20 撞上的第二条 —— 只填 dur=8 保存后，cd 那格空了，
    // 而且窗子把"BWIKI 原值"写成了 dur=8（那是他自己填的）。
    var tmpCfg = Path.Combine(Path.GetTempPath(), "skilltimer-editor-" + Guid.NewGuid().ToString("N") + ".json");
    var built = SkillTimer.Core.ConfigWriter.BuildOverrideJson(File.ReadAllText(cfgPath), "安柏", "E/tap", null, "8", null, "兔兔伯爵存在时间");
    File.WriteAllText(tmpCfg, built.Json);
    var overridden = Activator.CreateInstance(editorType,
        new object?[] { tmpCfg, SkillTimer.Core.ConfigLoader.Load(tmpCfg).Config, "安柏" })!;

    var oCd = Field(overridden, "_cd");
    var oDur = Field(overridden, "_dur");
    var oBase = Field(overridden, "_baseTap") ?? "";
    var oOv = Field(overridden, "_baseOv") ?? "";
    var oOk = oCd == "15" && oDur == "8" && oBase.Contains("点按 CD=15") && oOv.Contains("点按 DUR 无 → 8");

    Console.WriteLine(string.Format(CultureInfo.InvariantCulture,
        "   {0} 只覆盖 dur=8 → cd=[{1}] dur=[{2}] 原值行=[{3}] 覆盖行=[{4}]",
        oOk ? "通过" : "失败", oCd, oDur, oBase, oOv));

    // 情形 H：用户报的第 1 条（选完角色后框子清不掉、列表只剩一个）。
    // 离线没法真敲键盘（没显示就没有 PART_EditableTextBox），但能量到最关键的语义：
    // ComboBox.Items 用的到底是不是 CollectionViewSource 那个默认视图，以及 Filter 改动什么时候才生效。
    var names3 = new List<string> { "安柏", "奥黛塔", "北斗", "琴" };
    var view3 = (System.ComponentModel.ICollectionView)System.Windows.Data.CollectionViewSource.GetDefaultView(names3);
    var box3 = new ComboBox { IsEditable = true, ItemsSource = names3 };

    void Log3(string step) => Console.WriteLine(string.Format(CultureInfo.InvariantCulture,
        "   {0,-34} 默认视图 {1} 个，ComboBox.Items {2} 个，同一对象={3}",
        step, view3.Cast<object>().Count(), box3.Items.Count,
        ReferenceEquals(view3, System.Windows.Data.CollectionViewSource.GetDefaultView(names3))));

    Log3("初始");
    view3.Filter = o => ((string)o).Contains("奥", StringComparison.Ordinal);
    Log3("只设 Filter（不 Refresh）");
    view3.Refresh();
    Log3("Filter + Refresh");
    view3.Filter = null;
    Log3("Filter 置回 null（不 Refresh）");
    view3.Refresh();
    Log3("Filter=null + Refresh");

    // 情形 I：旧 HotkeyDialog 已合并进 ControlCenterWindow「快捷键设置」页，这里跳过旧窗测试。

    // 情形 J：0.7.28 的「显示设置…」窗。这扇窗的全部价值在"拖一下立刻看到"，
    // 所以离线要验的不是排版而是那条预览链：填进去的字 → 解析 → 事件发出去 → 值对不对。
    {
        var dsType = Type.GetType("SkillTimer.DisplaySettingsDialog, SkillTimer")!;
        var seed = new OverlayConfig { NumberSize = 30, FirstRowRatio = 0.26, RowStepRatio = 0.08, RightEdgeRatio = 0.81, Scale = 1.2 };
        var ds = (Window)Activator.CreateInstance(dsType, seed)!;

        Dictionary<string, double>? lastNumbers = null;
        bool? lastHide = null;
        var previews = 0;
        dsType.GetEvent("Preview")!.AddEventHandler(ds, new Action<Dictionary<string, double>, bool>((n, h) => { previews++; lastNumbers = n; lastHide = h; }));

        var boxes = (Dictionary<string, TextBox>)dsType.GetField("_boxes", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(ds)!;
        var hint = (TextBlock)dsType.GetField("_hint", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(ds)!;
        var body = (System.Windows.FrameworkElement)ds.Content;
        body.Measure(new Size(584, 2000));

        Console.WriteLine(string.Format(CultureInfo.InvariantCulture,
            "   构造：{0} 个可调项，版面高={1:F1} DIP，开窗时预览次数={2}",
            boxes.Count, body.DesiredSize.Height, previews));

        boxes["numberSize"].Text = "１２．５";
        Console.WriteLine(string.Format(CultureInfo.InvariantCulture, "   填全角「１２．５」⇒ 预览 {0} 次，字号={1}，提示=[{2}]",
            previews, lastNumbers is null ? "?" : OverlayTuning.Text(lastNumbers["numberSize"]), hint.Text));

        boxes["numberSize"].Text = "乱填";
        Console.WriteLine(string.Format(CultureInfo.InvariantCulture, "   填「乱填」⇒ 预览仍 {0} 次（没多推一次），提示=[{1}]", previews, hint.Text));

        boxes["scale"].Text = "99";
        Console.WriteLine(string.Format(CultureInfo.InvariantCulture, "   填越界 99 ⇒ 提示=[{0}]（脏着一格时不推预览，所以这里 scale 还是上次的）", hint.Text));

        boxes["numberSize"].Text = "30";
        Console.WriteLine(string.Format(CultureInfo.InvariantCulture, "   把脏的那格填回 30 ⇒ 预览 {0} 次，字号={1} scale={2}（越界那条已被夹到上界）",
            previews, lastNumbers is null ? "?" : OverlayTuning.Text(lastNumbers["numberSize"]),
            lastNumbers is null ? "?" : OverlayTuning.Text(lastNumbers["scale"])));

        var savedFired = 0;
        dsType.GetEvent("SavedOk")!.AddEventHandler(ds, new Action(() => savedFired++));
        dsType.GetMethod("Save", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.Invoke(ds, null);
        var chosen = (IReadOnlyDictionary<string, double>?)dsType.GetProperty("Chosen")!.GetValue(ds);
        Console.WriteLine(string.Format(CultureInfo.InvariantCulture,
            "   保存：SavedOk 发了={0} 写盘项数={1} 收起开关={2} Saved={3}（不保存就关窗时外面要撤回这组预览值）",
            savedFired > 0, chosen?.Count ?? -1, (bool)dsType.GetProperty("ChosenHide")!.GetValue(ds)!, (bool)dsType.GetProperty("Saved")!.GetValue(ds)!));
    }

    // 情形 K：主题装上以后，五扇窗里"每段字压在哪块底上、对比度够不够"必须真算一遍。
    // 这个检查存在的理由：本项目已经两次栽在"浅字压浅底"（0.7.23 的按钮、0.7.28 的 HTML 页），
    // 而这类 bug 编译和逻辑用例都看不见 —— 只有把颜色拿 WCAG 公式算一遍才会红。
    var made = new List<(string Name, Window Win)>();

    static IEnumerable<DependencyObject> All(DependencyObject root)
    {
        // 没 Show 过的 Window 连自己的模板都没应用（从 Window 往下走一个子节点都没有，
        // 上一版就是这么"0 段文字全通过"骗过自己的）⇒ 从 Content 起，遇到控件先 ApplyTemplate
        if (root is Control host)
        {
            host.ApplyTemplate();
        }

        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            yield return child;

            foreach (var deeper in All(child))
            {
                yield return deeper;
            }
        }
    }

    // 只打印不报错的审计等于没审计：下面几条一旦变红必须让进程非零退出，
    // 否则「看起来绿」只是因为没人盯那行字，不是因为真过了。
    var verdicts = new List<(string Name, bool Ok)>();
    void Say(string name, bool ok) => verdicts.Add((name, ok));

    {

        void Add(string name, Window w)
        {
            // 必须按**窗口自己声明的宽度**排版：以前写死 760，于是 680 宽的窗在这里被撑开，
            // 真机上被挤扁/压字的按钮在探针图里全都"正常"（0.7.36 用户拿真截图打脸的就是这个）。
            var wide = Math.Max(200, w.Width);
            w.Measure(new Size(wide, 2400));
            w.Arrange(new Rect(0, 0, wide, Math.Max(w.DesiredSize.Height, 1)));
            made.Add((name, w));
        }

        Add("数值覆盖", (Window)Activator.CreateInstance(editorType!, new object?[] { cfgPath, live, "安柏" })!);
        Add("这一行是谁", (Window)Activator.CreateInstance(asm.GetType("SkillTimer.RowOwnerDialog")!,
            2, "沃 雅", "最近的是 沃雅妮莎，但差 2 个字", "失序", "水", new List<string> { "安柏", "沃雅妮莎", "香菱" })!);
        Add("显示设置", (Window)Activator.CreateInstance(asm.GetType("SkillTimer.DisplaySettingsDialog")!, live.Overlay)!);


        static string Hex(Color c) => $"#{c.R:x2}{c.G:x2}{c.B:x2}";

        static Color? BackOf(DependencyObject el)
        {
            var n = el as DependencyObject;

            while (n is not null)
            {
                var fill = n switch
                {
                    System.Windows.Controls.Control c => c.Background as SolidColorBrush,
                    Border b => b.Background as SolidColorBrush,
                    System.Windows.Shapes.Shape s => s.Fill as SolidColorBrush,
                    _ => null,
                };

                if (fill is not null && fill.Color.A > 200)
                {
                    return fill.Color;
                }

                n = VisualTreeHelper.GetParent(n);
            }

            return null;
        }

        var checked1 = 0;
        var fails = new List<string>();
        var worst = 99d;

        void Check(string window, DependencyObject node, string text, Color fore, double size, bool bold, Color? windowBack)
        {
            var back = BackOf(node) ?? windowBack;

            if (back is not { } bg || bg == Colors.Transparent)
            {
                return;
            }

            checked1++;
            var ratio = SkillTimer.Core.Palette.Contrast(Hex(fore), Hex(bg));
            var need = size >= 24 || (size >= 18.6 && bold) ? 3 : 4.5;
            worst = Math.Min(worst, ratio);

            if (ratio < need)
            {
                fails.Add($"{window}｜「{text[..Math.Min(12, text.Length)]}」{size:0.#}px {Hex(fore)} 压 {Hex(bg)} = {ratio:0.00}（要 ≥{need}）");
            }
        }

        foreach (var (name, win) in made)
        {
            var body = (DependencyObject)win.Content;
            var winBack = win.Background as SolidColorBrush;
            Color? windowBack = winBack is not null && winBack.Color.A > 200 ? winBack.Color : null;

            foreach (var node in All(body))
            {
                switch (node)
                {
                    // 模板里生成的 TextBlock
                    case TextBlock { Foreground: SolidColorBrush tf } tb when (tb.Text ?? "").Trim().Length > 0 && tf.Color.A > 200:
                        Check(name, tb, (tb.Text ?? "").Trim(), tf.Color, tb.FontSize, tb.FontWeight == FontWeights.Bold, windowBack);
                        break;

                    // 按钮/勾选框上的字：没 Show 过的窗口里 ContentPresenter 不一定会生成 TextBlock，
                    // 而 0.7.23 那次"看不见字"出的就是按钮 —— 所以这里直接按控件自己的前景/背景算一遍
                    case ContentControl cc when cc.Content is string caption && caption.Trim().Length > 0
                                                && cc.Foreground is SolidColorBrush cf && cf.Color.A > 200:
                        Check(name, cc, caption.Trim(), cf.Color, cc.FontSize, cc.FontWeight == FontWeights.Bold, windowBack);
                        break;
                }
            }
        }

        static int CountTexts(Window win) => All((DependencyObject)win.Content)
            .Count(n => n switch
            {
                TextBlock tb => (tb.Text ?? "").Trim().Length > 0 && tb.Foreground is SolidColorBrush f && f.Color.A > 200,
                ContentControl cc => cc.Content is string cap && cap.Trim().Length > 0 && cc.Foreground is SolidColorBrush g && g.Color.A > 200,
                _ => false,
            });

        var perWindow = made.Select(m => $"{m.Name}:{CountTexts(m.Win)}").ToList();
        Console.WriteLine("   K1a 每扇窗量到的段数（含按钮内部）：" + string.Join("  ", perWindow));

        var combos = made.SelectMany(m => All((DependencyObject)m.Win.Content).OfType<ComboBox>()).ToList();
        var editables = combos.Where(c => c.IsEditable).ToList();
        var withPart = editables.Count(c => { c.ApplyTemplate(); return c.Template?.FindName("PART_EditableTextBox", c) is not null; });

        Console.WriteLine(string.Format(CultureInfo.InvariantCulture,
            "   K1 建起 {0} 扇窗，量了 {1} 段文字，最低对比度 {2:0.00}:1，不达标 {3} 段",
            made.Count, checked1, worst, fails.Count));

        // 空过的审计比没测更坏：每扇窗都必须真贡献若干段文字，否则就是树没走进去
        var empty = made.Where(m => !(m.Win.Content is FrameworkElement fe && All(fe).OfType<TextBlock>().Any(t => (t.Text ?? "").Trim().Length > 0)))
                        .Select(m => m.Name).ToList();
        Console.WriteLine("   K1b 没有可读文字的窗：" + (empty.Count == 0 ? "无" : string.Join("、", empty)) + $"（每扇窗都走遍了 {checked1} 段文字才算数）");

        // 队伍编辑窗四个格子必须走 NameCombo：裸 ComboBox 的自带文本匹配只按开头找、也不筛列表，
        // 用户看到的就是「输入安后无下拉栏」（0.7.30 修的）。这三个属性只有 NameCombo 会一起设。
        var teamWin = made.First(m => m.Name == "队伍编辑").Win;
        var teamCombos = All((DependencyObject)teamWin.Content).OfType<ComboBox>().ToList();
        var hooked = teamCombos.Count(c => c.IsEditable && !c.IsTextSearchEnabled && c.StaysOpenOnEdit);
        Console.WriteLine(string.Format(CultureInfo.InvariantCulture,
            "   K4 队伍编辑窗 {0} 个下拉里走 NameCombo 的有 {1} 个 ⇒ {2}",
            teamCombos.Count, hooked, hooked == 4 && teamCombos.Count == 4 ? "通过" : "不通过"));
        Say("K4 队伍编辑四个下拉都走 NameCombo", hooked == 4 && teamCombos.Count == 4);

        foreach (var f in fails.Take(12))
        {
            Console.WriteLine("      ✗ " + f);
        }

        Console.WriteLine(string.Format(CultureInfo.InvariantCulture,
            "   K2 可编辑下拉 {0} 个（共 {1} 个 ComboBox），模板里带 PART_EditableTextBox 的 {2} 个（打字筛选靠它，丢了 NameCombo 就静默失效）⇒ {3}",
            editables.Count, combos.Count, withPart, editables.Count > 0 && withPart == editables.Count ? "通过" : "不通过"));
        Say("K2 每个可编辑下拉都带 PART_EditableTextBox", editables.Count > 0 && withPart == editables.Count);
        var auditOk = checked1 >= 40 && fails.Count == 0 && empty.Count == 0;
        Say("K3 对比度审计（≥40 段、0 段不达标、0 扇空窗）", auditOk);
        Console.WriteLine(auditOk
            ? $"   K3 判定：{checked1} 段文字全部读得清（最低 {worst:0.00}:1，正文要求 4.5:1）"
            : $"   K3 判定：不通过 —— 量到 {checked1} 段、不达标 {fails.Count} 段、空窗 {empty.Count} 扇（少于 40 段就是树没走进去，别当成通过）");
    }

    // 情形 L：主题重画过 ComboBox 模板，必须证明"点开下拉"这条路还通（用户报"输入安后无下拉栏"）。
    // 离线没有鼠标，但能验两件硬事实：模板里的 PART_Popup 找得到、IsDropDownOpen 真的把 Popup 打开了。
    {
        var cb = new ComboBox { IsEditable = true, ItemsSource = new List<string> { "安柏", "伊安珊", "奥黛塔" }, Text = "安" };
        var holder = new Window { Content = cb, Width = 300, SizeToContent = SizeToContent.Height };
        holder.Measure(new Size(300, 400));
        holder.Arrange(new Rect(0, 0, 300, 120));
        cb.ApplyTemplate();

        var popup = cb.Template?.FindName("PART_Popup", cb) as System.Windows.Controls.Primitives.Popup;
        var toggle = cb.Template?.FindName("PART_DropDownToggle", cb) as System.Windows.Controls.Primitives.ToggleButton;
        var edit = cb.Template?.FindName("PART_EditableTextBox", cb) as TextBox;

        cb.IsDropDownOpen = true;
        var opened = popup?.IsOpen == true;
        // 注意：这里 opened 恒为 False，**不是**模板坏了。WPF 的 ComboBox 有个
        // CoerceIsDropDownOpen：窗口没 IsLoaded 就直接把 true 掰回 false（所以上面那句赋值等于没生效）。
        // 离线没 Show 过，这一条永远测不出来 —— "点开下拉"只能靠 W5（走 ToggleButton 那条真实路径）和真机验收。
        // 别拿这一行当失败看，也别为了让它变绿去改模板。

        Console.WriteLine(string.Format(CultureInfo.InvariantCulture,
            "   L1 模板部件：PART_Popup={0} PART_DropDownToggle={1} PART_EditableTextBox={2}",
            popup is null ? "缺" : "在", toggle is null ? "缺" : "在", edit is null ? "缺" : "在"));
        Say("L1 主题 ComboBox 三个 PART 齐全", popup is not null && toggle is not null && edit is not null);
        Console.WriteLine(string.Format(CultureInfo.InvariantCulture,
            "   L2 设 IsDropDownOpen=true 之后 Popup.IsOpen={0}（离线窗口没 IsLoaded，被强转回 false 属正常，别当失败）",
            opened));

        var who = Type.GetType("SkillTimer.NameCombo, SkillTimer")!;
        var combo2 = new ComboBox { IsEditable = true };
        var nc = Activator.CreateInstance(who, combo2, new List<string> { "安柏", "伊安珊", "奥黛塔", "班尼特" })!;
        who.GetMethod("Attach")!.Invoke(nc, null);
        who.GetMethod("SetText")!.Invoke(nc, new object[] { "安" });
        var sole = who.GetMethod("CommittedOrSoleMatch")!.Invoke(nc, null) as string;
        var view = (System.ComponentModel.ICollectionView)System.Windows.Data.CollectionViewSource.GetDefaultView(new List<string> { "安柏", "伊安珊", "奥黛塔", "班尼特" });
        Console.WriteLine(string.Format(CultureInfo.InvariantCulture,
            "   L3 NameCombo 打「安」：筛出 {0} 个（安柏/伊安珊）⇒ 唯一匹配兜底返回 {1}；" +
            "TeamEditor 用的要是这套而不是裸 ComboBox 的 Text", view.Cast<object>().Count(), sole ?? "null"));
    }

    // 情形 N：把五扇窗的内容**真渲染成位图**，从像素上量"什么颜色压着什么颜色"，顺手存成 PNG 给人看排版。
    // 为什么非得渲染：上面 K/M 两套读的都是**控件属性**。按钮里的字是 ContentPresenter 在渲染期才生成的，
    // 离线视觉树里压根没有那个 TextBlock（M0 数过：21 个 TextBlock 全是标签，按钮文字一个都没实体化）。
    // 用户报的「保存并生效 浅字压蓝底」（截图实测约 1.6:1）属性审计永远抓不到 —— 只有回到像素才算量过。
    {
        var dpi = 144;   // 用户机器实测 150%，按他真实渲染尺寸量
        var k = dpi / 96d;
        var shotDir = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "data", "shots"));
        Directory.CreateDirectory(shotDir);

        var btnRows = new List<(string Win, string Text, Color Back, Color Ink, double Ratio, double Font)>();
        var fonts = new List<(string Win, string Text, double Font)>();
        static string HexOf(Color c) => $"#{c.R:x2}{c.G:x2}{c.B:x2}";

        foreach (var (name, win) in made)
        {
            var content = win.Content;
            win.Content = null;

            // 用一层 Border 复现窗体该给的底色，并用**附加属性**把字色/字体/字号挂上去。
            // 为什么不是 ContentControl：ContentControl 的默认模板根本不画自己的 Background ⇒
            // 底是透明的，渲染出来一片纯黑，黑像素在"找最不像底色的颜色"时反而赢过真正的字，
            // 上一版 N 就是这么把「蓝底浅字 1.6:1」量成「8.72:1 通过」的（审计自己骗人，比没测更坏）。
            var root = new Border { Background = win.Background, Child = (UIElement)content };
            System.Windows.Documents.TextElement.SetForeground(root, win.Foreground);
            System.Windows.Documents.TextElement.SetFontFamily(root, win.FontFamily);
            System.Windows.Documents.TextElement.SetFontSize(root, win.FontSize);
            // 同上：按窗口自己的宽度排版，别用 760 把 680 的窗撑开
            var client = Math.Max(200, win.Width - 20);
            root.Measure(new Size(client, 2400));
            root.Arrange(new Rect(0, 0, client, Math.Max(root.DesiredSize.Height, 1)));

            var pw = Math.Max(1, (int)Math.Ceiling(root.ActualWidth * k));
            var ph = Math.Max(1, (int)Math.Ceiling(root.ActualHeight * k));
            var rtb = new RenderTargetBitmap(pw, ph, dpi, dpi, PixelFormats.Pbgra32);
            rtb.Render(root);

            var px = new byte[pw * ph * 4];
            rtb.CopyPixels(px, pw * 4, 0);

            using (var fs = File.Create(Path.Combine(shotDir, $"{name}.png")))
            {
                var enc = new PngBitmapEncoder();
                enc.Frames.Add(BitmapFrame.Create(rtb));
                enc.Save(fs);
            }

            Color At(int x, int y)
            {
                var i = (y * pw + x) * 4;
                return Color.FromRgb(px[i + 2], px[i + 1], px[i]);
            }

            foreach (var btn in All((DependencyObject)root).OfType<Button>())
            {
                var label = (btn.Content as string) ?? "";

                if (label.Trim().Length == 0 || btn.ActualWidth < 8 || btn.ActualHeight < 8)
                {
                    continue;
                }

                fonts.Add((name, label, btn.FontSize));

                var at = btn.TransformToVisual(root).Transform(new Point(0, 0));
                var x0 = Math.Max(0, (int)(at.X * k));
                var y0 = Math.Max(0, (int)(at.Y * k));
                var x1 = Math.Min(pw, (int)((at.X + btn.ActualWidth) * k));
                var y1 = Math.Min(ph, (int)((at.Y + btn.ActualHeight) * k));
                if (x1 - x0 < 6 || y1 - y0 < 6)
                {
                    continue;
                }

                var hist = new Dictionary<(byte, byte, byte), int>();
                for (var py = y0; py < y1; py++)
                {
                    for (var pxx = x0; pxx < x1; pxx++)
                    {
                        var seenCol = At(pxx, py);
                        var key = ((byte)(seenCol.R / 14), (byte)(seenCol.G / 14), (byte)(seenCol.B / 14));
                        hist[key] = hist.TryGetValue(key, out var old) ? old + 1 : 1;
                    }
                }

                var total = (x1 - x0) * (y1 - y0);
                var back = hist.OrderByDescending(kv => kv.Value).First().Key;
                var backCol = Color.FromRgb((byte)(back.Item1 * 14), (byte)(back.Item2 * 14), (byte)(back.Item3 * 14));
                var best = backCol;
                var bestR = 0d;

                // 窗体底色必须排除：按钮是圆角的，采样矩形四个角露出来的是窗底 #1e1e2e，
                // 它比"浅字压蓝底"对比度高得多，会被当成字色 —— 上一版就是这么把 1.6:1 的按钮量成 6.98:1 放过的。
                static bool Near(Color a, Color b) => Math.Abs(a.R - b.R) <= 16 && Math.Abs(a.G - b.G) <= 16 && Math.Abs(a.B - b.B) <= 16;
                var winBack = ((SolidColorBrush)root.Background).Color;

                foreach (var kv in hist)
                {
                    // 只看"真的占了一块面积"的颜色：抗锯齿边缘不算字
                    if (kv.Value < Math.Max(12, total * 0.002))
                    {
                        continue;
                    }

                    var cand = Color.FromRgb((byte)(kv.Key.Item1 * 14), (byte)(kv.Key.Item2 * 14), (byte)(kv.Key.Item3 * 14));

                    if (Near(cand, backCol) || Near(cand, winBack))
                    {
                        continue;
                    }

                    var r = SkillTimer.Core.Palette.Contrast(HexOf(cand), HexOf(backCol));

                    if (r > bestR)
                    {
                        bestR = r;
                        best = cand;
                    }
                }

                btnRows.Add((name, label, backCol, best, bestR, btn.FontSize));
            }
        }

        foreach (var row in btnRows.OrderBy(row => row.Ratio).Take(10))
        {
            Console.WriteLine(string.Format(CultureInfo.InvariantCulture,
                "      N- {0}·「{1}」底 {2} 字 {3} 对比 {4:0.00}:1 字号 {5:0.#}",
                row.Win, row.Text, HexOf(row.Back), HexOf(row.Ink), row.Ratio, row.Font));
        }

        var minFont = fonts.Count == 0 ? 99 : fonts.Min(f => f.Font);
        Console.WriteLine(string.Format(CultureInfo.InvariantCulture,
            "   N1 渲染出 {0} 扇窗的 {1} 颗按钮（像素级），最低对比度 {2:0.00}:1，按钮最小字号 {3:0.#}",
            made.Count, btnRows.Count, btnRows.Count == 0 ? 99 : btnRows.Min(r => r.Ratio), minFont));
        Console.WriteLine("   N0 渲染图存到 " + shotDir);
        Say("N1 每颗按钮的像素对比度都够 4.5:1", btnRows.Count >= 20 && btnRows.All(r => r.Ratio >= 4.5));
        Say("N2 按钮字号不小于 14", btnRows.Count >= 20 && btnRows.All(r => r.Font >= 14));
    }

    // 情形 P7：用户 2026-10-19 报「角色框右侧看不到了」。
    // 先扫像素：技能框（不可编辑）右端有 73~81 个非底色像素（那颗箭头），角色框（可编辑、走 NameCombo）
    // 右端 **0 个**。但把位置量出来才见真章 —— 角色框被写死成 250 宽，三等分的列只有 226，
    // 它右边 24 直接捅进技能框的地盘、被技能框盖住，箭头是跟着那一截一起没的。
    // 所以这里钉两条：箭头像素得在（P7），两个框还得各在各的格子里不重叠（P8）。
    {
        var dpi = 144;
        var k = dpi / 96d;
        var aCfg = Path.Combine(Path.GetTempPath(), "skilltimer-arrow-" + Guid.NewGuid().ToString("N") + ".json");
        File.Copy(cfgPath, aCfg, true);

        var winA = (Window)Activator.CreateInstance(editorType!, new object?[] { aCfg, SkillTimer.Core.ConfigLoader.Load(aCfg).Config, "安柏" })!;
        var rootA = (FrameworkElement)winA.Content;
        var wideA = Math.Max(200, winA.Width - 20);
        rootA.Measure(new Size(wideA, 4000));
        rootA.Arrange(new Rect(0, 0, wideA, Math.Max(rootA.DesiredSize.Height, 1)));
        rootA.UpdateLayout();

        var combos = All(rootA).OfType<ComboBox>().Where(c => c.ActualWidth > 40).ToList();
        var skillC = combos.FirstOrDefault(c => c.Items.Count > 0 && c.Items.Cast<object>().All(i => i as string is "E" or "Q"));
        var charC = combos.OrderByDescending(c => c.Items.Count).FirstOrDefault();

        var pwA = Math.Max(1, (int)Math.Ceiling(rootA.ActualWidth * k));
        var phA = Math.Max(1, (int)Math.Ceiling(rootA.ActualHeight * k));
        var rtbA = new RenderTargetBitmap(pwA, phA, dpi, dpi, PixelFormats.Pbgra32);
        rtbA.Render(rootA);
        var pxA = new byte[pwA * phA * 4];
        rtbA.CopyPixels(pxA, pwA * 4, 0);

        // 数"右端 6~30 DIP 这条竖带里，跟下拉自身底色明显不一样的像素"——
        // 框内文字右侧留了 42 DIP，所以这条带子里只可能有箭头，不可能是字。
        int ArrowPixels(ComboBox c)
        {
            var at = c.TransformToVisual(rootA).Transform(new Point(0, 0));
            var right = (int)((at.X + c.ActualWidth) * k);
            var y0 = (int)(at.Y * k) + 3;
            var y1 = (int)((at.Y + c.ActualHeight) * k) - 3;
            var hits = 0;

            for (var y = Math.Max(0, y0); y < Math.Min(phA, y1); y++)
            {
                for (var x = Math.Max(0, right - 45); x < Math.Min(pwA, right - 9); x++)
                {
                    var i = (y * pwA + x) * 4;
                    var r = pxA[i + 2];
                    var g = pxA[i + 1];
                    var b = pxA[i];
                    // 下拉底色 Mantle #171A26；那颗箭头是 Hint #7D869C，比底色亮得多
                    if (r + g + b > 23 + 26 + 38 + 60)
                    {
                        hits++;
                    }
                }
            }

            return hits;
        }

        var skillHits = skillC is null ? -1 : ArrowPixels(skillC);
        var charHits = charC is null ? -1 : ArrowPixels(charC);
        var same = ReferenceEquals(skillC, charC);

        string Where(ComboBox c)
        {
            var at = c.TransformToVisual(rootA).Transform(new Point(0, 0));
            return string.Format(CultureInfo.InvariantCulture, "左{0:0.#} 上{1:0.#} 宽{2:0.#} 高{3:0.#} 项{4}",
                at.X, at.Y, c.ActualWidth, c.ActualHeight, c.Items.Count);
        }

        Console.WriteLine("   P7 位置：技能框 " + (skillC is null ? "缺" : Where(skillC))
            + "｜角色框 " + (charC is null ? "缺" : Where(charC)));
        Console.WriteLine("   P7 全部下拉：" + string.Join("｜", combos.Select(Where)));

        // 光有箭头不够：两个框还得各在各的三等分格子里。WrittenWidth 一旦写死（0.7.43 的 250），
        // 角色框就会捅进技能框的地盘，右侧连箭头一起被盖掉 —— 这也是用户截图里"右侧看不到"的真相。
        var cRight = charC is null ? 0 : charC.TransformToVisual(rootA).Transform(new Point(0, 0)).X + charC.ActualWidth;
        var sLeft = skillC is null ? 0 : skillC.TransformToVisual(rootA).Transform(new Point(0, 0)).X;
        var gap = sLeft - cRight;
        Console.WriteLine(string.Format(CultureInfo.InvariantCulture,
            "   P8 角色框右端 {0:0.#} → 技能框左端 {1:0.#}，中间留 {2:0.#}（负数＝两个框叠在一起，右边的框会把箭头盖掉）",
            cRight, sLeft, gap));
        Say("P8 角色框和技能框不许重叠（留 ≥8 的间隙）", skillC is not null && charC is not null && gap >= 8);

        // 点击区不能一刀切：可编辑框得把左边让给输入框（否则点不进去，只能干瞪眼），
        // 不可编辑框则要整块可点（用户习惯是点名字就打开）。
        double ToggleWidth(ComboBox c)
        {
            c.ApplyTemplate();
            var t = c.Template?.FindName("PART_DropDownToggle", c) as System.Windows.Controls.Primitives.ToggleButton;
            return t?.ActualWidth ?? -1;
        }

        var tSkill = skillC is null ? -1 : ToggleWidth(skillC);
        var tChar = charC is null ? -1 : ToggleWidth(charC);
        Console.WriteLine(string.Format(CultureInfo.InvariantCulture,
            "   P9 点击区宽度：技能框（不可编辑，该铺满 {0:0.#}）实际 {1:0.#}；角色框（可编辑，该收成 38）实际 {2:0.#}",
            skillC?.ActualWidth ?? 0, tSkill, tChar));
        Say("P9 可编辑框的点击区收在右侧 38 宽（左边留给输入框）、不可编辑框整块可点",
            skillC is not null && charC is not null
            && tSkill >= skillC.ActualWidth - 1 && Math.Abs(tChar - 38) < 0.5);

        Console.WriteLine(string.Format(CultureInfo.InvariantCulture,
            "   P7 下拉右端像素：技能框 {0} 个、角色框 {1} 个（角色框是走 NameCombo 的可编辑框，"
            + "箭头一旦被 PART_EditableTextBox 压住就是 0）", skillHits, charHits));
        Say("P7 角色框右侧的箭头画出来了（≥20 像素）", !same && skillHits >= 20 && charHits >= 20);
    }

    // 情形 T：0.7.44 起热键是开关式 —— 按一次打开、再按一次关掉、第三次又打开（用户 2026-10-18 要求）。
    // 这条必须**真把窗 Show 出来再按**：IsLoaded 要接到 PresentationSource 才为 true，
    // 而离线 Measure/Arrange 造出来的窗 IsLoaded 恒 false，按过去永远走"打开"那条路 —— 那样测了等于没测。
    // 顺带按住不放那条：长按 F9 系统连发 keydown，不挡掉就是开→关→开→关闪成一团。
    {
        var appT = Application.Current;
        var hostT = asm.GetType("SkillTimer.Host");

        if (appT is null || hostT is null)
        {
            Say("T1 热键按一次开、再按一次关、第三次又开", false);
            Say("T2 按住不放时自动重复的 keydown 不触发第二次", false);
            Say("T3 队伍编辑那颗热键同样是开关式", false);
            Say("T4 显示设置那颗热键同样是开关式", false);
            Console.WriteLine("   T 拿不到 Application / Host，测不了");
        }
        else
        {
            // 关掉最后一扇窗不许把整个应用一起关了（默认 OnLastWindowClose，探针后面还要开窗）
            appT.ShutdownMode = ShutdownMode.OnExplicitShutdown;

            var tCfg = Path.Combine(Path.GetTempPath(), "skilltimer-toggle-" + Guid.NewGuid().ToString("N") + ".json");
            File.Copy(cfgPath, tCfg, true);
            var tLoaded = SkillTimer.Core.ConfigLoader.Load(tCfg);
            var tHost = Activator.CreateInstance(hostT, new object?[] { appT, tLoaded.Config, tCfg })!;

            // 热键表直接塞 F9 → 修改角色技能时间，不依赖用户那份配置里有没有设
            var vkMap = (Dictionary<int, string>)hostT
                .GetField("_hotkeyVk", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
                .GetValue(tHost)!;
            var handle = hostT.GetMethod("Handle", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;

            void Flush()
            {
                var frame = new System.Windows.Threading.DispatcherFrame(false);
                System.Windows.Threading.Dispatcher.CurrentDispatcher.BeginInvoke(
                    System.Windows.Threading.DispatcherPriority.ContextIdle, new Action(() => frame.Continue = false));
                System.Windows.Threading.Dispatcher.PushFrame(frame);
            }

            // 只数"真 Show 出来过"的：WPF 把**没 Show 过**的窗也挂在 Application.Windows 上
            // （前面 U/V/W 那些块造了七八个从不显示的窗），不按 IsLoaded 过滤就会数成 8 扇，测了个寂寞。
            // 先让它把窗开出来、Loaded 事件走完，再挪到屏幕外 —— 探针不该在用户眼前弹窗。
            int Live(string typeName)
            {
                Flush();
                var n = Application.Current!.Windows.Cast<Window>()
                    .Count(w => w.GetType().Name == typeName && w.IsLoaded);

                foreach (var w in Application.Current.Windows.Cast<Window>().Where(w => w.IsLoaded))
                {
                    w.Left = -6000;
                    w.Top = -6000;
                }

                return n;
            }

            void Press(bool down) => handle.Invoke(tHost, new object[] { new RawKey(0x78, down, Environment.TickCount64) });

            // 每次按下都跟着抬起：按住不放的语义就是"没抬起就连发的按下"
            void Tap() { Press(true); Press(false); }

            vkMap[0x78] = "skillTime";
            Press(true);                            var tA = Live("SkillTimeEditor");
            Press(true);                            var tB = Live("SkillTimeEditor");   // 按住不放：该被丢掉
            Press(false);
            Tap();                                  var tC = Live("SkillTimeEditor");   // 关掉
            Tap();                                  var tD = Live("SkillTimeEditor");   // 又开

            vkMap[0x78] = "display";
            Tap();                                  var tG = Live("DisplaySettingsDialog");
            Tap();                                  var tH = Live("DisplaySettingsDialog");

            // 收摊：只关真开出来的那些（没 Show 过的窗是前面那些块的，别动）
            foreach (var w in Application.Current!.Windows.Cast<Window>().Where(w => w.IsLoaded).ToList())
            {
                w.Close();
            }

            Flush();

            Console.WriteLine(string.Format(CultureInfo.InvariantCulture,
                "   T1 数值覆盖窗：按一次 {0} 扇 → 抬起再按 {1} 扇 → 再抬起再按 {2} 扇（该是 1 / 0 / 1）", tA, tC, tD));
            Console.WriteLine(string.Format(CultureInfo.InvariantCulture,
                "   T2 按住不放连发的那次：还是 {0} 扇（该是 1，多一扇就说明自动重复没挡住）", tB));
            Console.WriteLine(string.Format(CultureInfo.InvariantCulture,
                "   T4 显示设置窗：按一次 {0} 扇 → 抬起再按 {1} 扇（该是 1 / 0）", tG, tH));

            Say("T1 热键按一次开、再按一次关、第三次又开", tA == 1 && tC == 0 && tD == 1);
            Say("T2 按住不放时自动重复的 keydown 不触发第二次", tB == 1);
            Say("T4 显示设置那颗热键同样是开关式", tG == 1 && tH == 0);
        }
    }

    // 情形 O：同一颗按钮，「没 Show 过的窗」和「真 Show 出来的窗」渲染结果不一样吗？
    // 用户截图实测「保存并生效」= 蓝底 + 浅字 #cdd6f4（637 个像素），而我离线渲染出来是蓝底 + 深墨字。
    // 两边代码一模一样，差的就是窗口有没有真上过屏。这条把两个样本放在一起量，谁对谁错一眼定。
    {
        var shotDir = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "..", "data", "shots"));
        Directory.CreateDirectory(shotDir);
        var dpi = 144;
        var k = dpi / 96d;

        // Theme 是 internal，只能像探针里别处那样走反射
        var themeT = asm.GetType("SkillTimer.Theme")!;
        object? Prop(string name) => themeT.GetProperty(name)!.GetValue(null);
        var primaryStyle = Prop("Primary") as Style;
        var baseBrush = Prop("Base") as Brush;
        var textBrush = Prop("Text") as Brush;
        Console.WriteLine("   O0 反射取主题：Primary=" + (primaryStyle is null ? "null" : "有")
            + "　Base=" + (baseBrush is null ? "null" : "有") + "　Text=" + (textBrush is null ? "null" : "有")
            + "　Loaded=" + Prop("Loaded"));

        static void DoEvents()
        {
            var frame = new System.Windows.Threading.DispatcherFrame(false);
            System.Windows.Threading.Dispatcher.CurrentDispatcher.BeginInvoke(
                System.Windows.Threading.DispatcherPriority.ContextIdle, new Action(() => frame.Continue = false));
            System.Windows.Threading.Dispatcher.PushFrame(frame);
        }

        Border Sample()
        {
            var btn = new Button { Content = "保存并生效", Width = 120, Height = 34, FontSize = 13 };

            if (primaryStyle is not null)
            {
                btn.Style = primaryStyle;
            }

            var host = new Border { Background = baseBrush, Child = btn };
            System.Windows.Documents.TextElement.SetForeground(host, textBrush!);
            return host;
        }

        (double Ratio, string Ink, string Back, int Dark, int Light) Measure(Border host, string tag)
        {
            host.Measure(new Size(200, 60));
            host.Arrange(new Rect(0, 0, 200, 60));
            host.UpdateLayout();

            var pw = (int)Math.Ceiling(200 * k);
            var ph = (int)Math.Ceiling(60 * k);
            var rtb = new RenderTargetBitmap(pw, ph, dpi, dpi, PixelFormats.Pbgra32);
            rtb.Render(host);
            var px = new byte[pw * ph * 4];
            rtb.CopyPixels(px, pw * 4, 0);

            var hist = new Dictionary<(byte, byte, byte), int>();

            for (var y = 0; y < ph; y++)
            {
                for (var x = 0; x < pw; x++)
                {
                    var i = (y * pw + x) * 4;
                    var key = ((byte)(px[i + 2] / 14), (byte)(px[i + 1] / 14), (byte)(px[i] / 14));
                    hist[key] = hist.TryGetValue(key, out var old) ? old + 1 : 1;
                }
            }

            var back = hist.OrderByDescending(kv => kv.Value).First().Key;
            var backHex = $"#{back.Item1 * 14:x2}{back.Item2 * 14:x2}{back.Item3 * 14:x2}";
            var best = backHex;
            var bestR = 0d;
            var darkN = 0;
            var lightN = 0;

            foreach (var kv in hist)
            {
                if (kv.Value < 40)
                {
                    continue;
                }

                var hex = $"#{kv.Key.Item1 * 14:x2}{kv.Key.Item2 * 14:x2}{kv.Key.Item3 * 14:x2}";
                var r = Palette.Contrast(hex, backHex);
                var l = Palette.Luminance(hex);

                if (l < 0.2 && kv.Value > darkN)
                {
                    darkN = kv.Value;
                }

                if (l > 0.6 && kv.Value > lightN)
                {
                    lightN = kv.Value;
                }

                if (r > bestR)
                {
                    bestR = r;
                    best = hex;
                }
            }

            using (var fs = File.Create(Path.Combine(shotDir, tag.Split(' ')[0] + ".png")))
            {
                var enc = new PngBitmapEncoder();
                enc.Frames.Add(BitmapFrame.Create(rtb));
                enc.Save(fs);
            }

            Console.WriteLine(string.Format(CultureInfo.InvariantCulture,
                "   O- {0} 底 {1} 字 {2} 对比 {3:0.00}:1　深字像素 {4}　浅字像素 {5}",
                tag, backHex, best, bestR, darkN, lightN));
            return (bestR, best, backHex, darkN, lightN);
        }

        var unshown = Measure(Sample(), "O1 没 Show 的窗");

        // 真 Show 一次（挪到屏幕外、不抢焦点），再量同一份样式
        var real = new Window
        {
            Left = -8000, Top = -8000, Width = 220, Height = 90, ShowActivated = false, Content = Sample(),
        };
        themeT.GetMethod("Paint")!.Invoke(null, new object[] { real });
        real.Show();
        DoEvents();
        var shown = Measure((Border)real.Content, "O2 真 Show 出来的窗");
        real.Close();
        DoEvents();

        Say("O3 没 Show 与真 Show 的按钮字色一致（离线渲染可信）",
            Math.Abs(unshown.Ratio - shown.Ratio) < 1.5 && unshown.Ink == shown.Ink);
    }

    // 情形 P：把「保存并生效为什么是浅字」这条链一层层打出来。
    // 上面 O 的离线渲染已经复现了用户的截图（蓝底浅字），但 N 的像素审计却报 8.72:1 —— 两个都得查：
    // 一个是样式到底把字色定成了谁，一个是审计为什么没抓到。
    {
        var themeT = asm.GetType("SkillTimer.Theme")!;
        var primaryStyle = themeT.GetProperty("Primary")!.GetValue(null) as Style;
        var textBrush = themeT.GetProperty("Text")!.GetValue(null) as Brush;

        static string Of(Brush? b) => b is SolidColorBrush sc
            ? $"#{sc.Color.R:x2}{sc.Color.G:x2}{sc.Color.B:x2}"
            : (b is null ? "null" : b.GetType().Name);

        var btn = new Button { Content = "保存并生效", Width = 120, Height = 34, FontSize = 13, Style = primaryStyle };
        var pHost = new Border
        {
            Background = themeT.GetProperty("Base")!.GetValue(null) as Brush,
            Child = btn,
        };
        System.Windows.Documents.TextElement.SetForeground(host, textBrush!);
        pHost.Measure(new Size(200, 60));
        pHost.Arrange(new Rect(0, 0, 200, 60));
        pHost.UpdateLayout();
        btn.ApplyTemplate();

        Console.WriteLine("   P1 样式自己声明的 Setter：" + (primaryStyle is null ? "样式没拿到"
            : string.Join("、", primaryStyle.Setters.OfType<Setter>()
                .Where(s => s.Property.Name is "Foreground" or "Background" or "FontWeight")
                .Select(s => $"{s.Property.Name}={Of(s.Value as Brush)}{(s.Property.Name == "FontWeight" ? s.Value.ToString() : "")}"))));
        var pOverridden = Of(btn.Foreground) == Of(textBrush);
        Console.WriteLine($"   P2 按钮实际 Foreground={Of(btn.Foreground)}　实际 Background={Of(btn.Background)}"
            + $"　（{(pOverridden ? "字色还是窗口的浅色 ⇒ 样式的墨色 Setter 没落地" : "字色不是窗口浅色 ⇒ 另有原因")}）");

        foreach (var cp in All((DependencyObject)pHost).OfType<ContentPresenter>())
        {
            var local = cp.ReadLocalValue(System.Windows.Documents.TextElement.ForegroundProperty);
            var bound = local == System.Windows.DependencyProperty.UnsetValue ? "无（靠继承）" : "有 ⇒ " + Of(local as Brush);
            Console.WriteLine($"   P3 ContentPresenter：继承到的字色={Of(System.Windows.Documents.TextElement.GetForeground(cp))}　模板上有没有显式绑定={bound}");
        }

        var paintedInk = "";

        foreach (var t in All((DependencyObject)pHost).OfType<TextBlock>().Where(t => (t.Text ?? "").Trim().Length > 0))
        {
            paintedInk = Of(t.Foreground);
            Console.WriteLine($"   P4 真正画出来的 TextBlock「{t.Text}」字色={paintedInk}　字号={t.FontSize:0.#}");
        }

        var inkOnBlue = SkillTimer.Core.Palette.TextOn("#89b4fa");
        Console.WriteLine($"   P5 该用的墨色（Palette.TextOn('#89b4fa')）= {inkOnBlue}，实际画出来的见 P4");
        Say("P6 按钮里真正画出来的字 = 按钮自己的墨色（隐式 TextBlock 样式不许顶掉它）",
            paintedInk.Length > 0 && paintedInk == Of(btn.Foreground) && paintedInk == inkOnBlue);
    }

    // 情形 Q：0.7.31 用户报的第一条 —— 「1 号位选完伊安珊，删掉再打 w，框子直接弹回伊安珊，无法编辑」。
    // 这条走的是真 NameCombo：选定 ⇒ 模拟打字删空 ⇒ 模拟打字填 w ⇒ 关掉下拉（用户点别处/按 Esc 都会走）
    // ⇒ 读回 Text 与 SelectedItem。文字被弹回上一个名字，就是 SelectedItem 没跟着撤掉。
    {
        var who = Type.GetType("SkillTimer.NameCombo, SkillTimer")!;
        var box = new ComboBox();
        var holder = new Border { Child = box };
        holder.Measure(new Size(320, 200));
        holder.Arrange(new Rect(0, 0, 320, 200));

        var qNames = new List<string> { "伊安珊", "沃雅妮莎", "薇斯纳", "安柏" };
        var nc = Activator.CreateInstance(who, box, qNames)!;
        var attached = (bool)who.GetMethod("Attach")!.Invoke(nc, null)!;
        who.GetMethod("Select")!.Invoke(nc, new object[] { "伊安珊" });
        var afterSelect = box.Text;

        var edit = box.Template?.FindName("PART_EditableTextBox", box) as TextBox;
        var clearedFired = 0;
        who.GetEvent("Cleared")!.AddEventHandler(nc, new Action<string>(_ => clearedFired++));

        // 用户全选删除，再打一个拉丁字母（他打的是拼音首字母 w，表里没有任何名字含有它）
        if (edit is not null)
        {
            edit.Text = "";
            edit.Text = "w";
        }
        else
        {
            box.Text = "w";
        }

        var midText = box.Text;
        var midSel = box.SelectedItem;

        // 关掉下拉：可编辑 ComboBox 在这一步最容易把文字按 SelectedItem 填回去
        box.IsDropDownOpen = false;
        var finalText = box.Text;
        var finalSel = box.SelectedItem;

        Console.WriteLine(string.Format(CultureInfo.InvariantCulture,
            "   Q1 挂上输入框={0}　选定后文字={1}　删空再打 w 之后：文字={2} SelectedItem={3}　关下拉之后：文字={4} SelectedItem={5}　Cleared 触发 {6} 次",
            attached, afterSelect, midText, midSel ?? "null", finalText, finalSel ?? "null", clearedFired));
        Say("Q2 打字之后不许弹回上一个名字", attached && finalSel is null && finalText == "w");
    }

    // 情形 R：0.7.31 用户截图「SkillTimer · 修改队伍 (未响应)」——选定安柏后按删除键，窗口卡死不响应好一会。
    // 这条数的是"一次按键到底触发了几次筛选回调"：撤 SelectedItem 会让 ComboBox 把文字也清掉，
    // 那次清空又会再进 OnTyped ⇒ 连锁。回调次数远大于按键数就是风暴，文字变空就是被顶掉。
    {
        var who = Type.GetType("SkillTimer.NameCombo, SkillTimer")!;
        var box = new ComboBox();
        var holder = new Border { Child = box };
        holder.Measure(new Size(320, 200));
        holder.Arrange(new Rect(0, 0, 320, 200));

        var rNames = new List<string> { "安柏", "沃雅妮莎", "薇斯纳", "伊安珊" };
        var nc = Activator.CreateInstance(who, box, rNames)!;
        var attached = (bool)who.GetMethod("Attach")!.Invoke(nc, null)!;

        var cleared = 0;
        var picked = 0;
        who.GetEvent("Cleared")!.AddEventHandler(nc, new Action<string>(_ => cleared++));
        who.GetEvent("Picked")!.AddEventHandler(nc, new Action<string>(_ => picked++));

        who.GetMethod("Select")!.Invoke(nc, new object[] { "安柏" });
        var edit = box.Template?.FindName("PART_EditableTextBox", box) as TextBox;
        if (edit is null)
        {
            Console.WriteLine("   R0 拿不到 PART_EditableTextBox，这条测不了（先修 K2）");
            Say("R1 删一个字符不许触发筛选风暴", false);
        }
        else
        {
            cleared = 0;
            picked = 0;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            edit.Text = "安";   // 就是"选定安柏 ⇒ 按一次删除键"
            sw.Stop();

            var textAfter = box.Text;
            var openAfter = box.IsDropDownOpen;

            cleared = 0;
            picked = 0;
            sw.Restart();
            edit.Text = "";     // 再按一次，删空
            sw.Stop();

            Console.WriteLine(string.Format(CultureInfo.InvariantCulture,
                "   R1 挂上输入框={0}　删一次（安柏→安）：文字={1} 回调 Cleared×{2} Picked×{3} 下拉开={4} 用时 {5:0}ms",
                attached, $"「{textAfter}」", cleared, picked, openAfter, sw.ElapsedMilliseconds));
            Console.WriteLine(string.Format(CultureInfo.InvariantCulture,
                "   R2 再删一次（→空）：文字=「{0}」 回调 Cleared×{1} Picked×{2} 用时 {3:0}ms",
                box.Text, cleared, picked, sw.ElapsedMilliseconds));

            // 删空之后必须回到"全表可选"；再打一个字要立刻筛窄。
            // **不量 IsDropDownOpen**：离线没有真的窗口句柄，设了 true 也挂不住（情形 L 同一件事），
            // 拿它当判据会得到一个假失败 —— 能量的是"列表到底筛窄了没有"。
            cleared = 0;
            edit.Text = "安";
            var filtered = box.Items.Count;
            var seenText = edit.Text;
            var backToAll = false;
            edit.Text = "";
            backToAll = box.Items.Count == 4;
            Console.WriteLine(string.Format(CultureInfo.InvariantCulture,
                "   R3 打回「安」：框里=「{0}」 ComboBox.Text=「{1}」 回调 Cleared×{2} 筛后候选 {3} 个（安柏/伊安珊）；删空后回到 {4} 个",
                seenText, box.Text, cleared, filtered, box.Items.Count));

            // 上界定在 2 而不是 1：开下拉那一下 WPF 还会从分发层补一次 TextChanged（文字已被挡回来、
            // 筛选结果正确），实测不会继续往下滚。真正要防的是 0.7.31 那种"一次按键触发一长串"，
            // 那次的特征是文字被清空 + 回调数远大于 1，所以这里既卡回调数也卡文字。
            Say("R4 删一个字符：文字要留住、回调有界、不许把选定项顶回来",
                textAfter == "安" && cleared <= 2 && picked == 0 && seenText == "安" && backToAll);
            Say("R5 打字要真的筛窄候选、删空要放回全表（下拉开不开交真机）", filtered == 2 && backToAll);
        }
    }

    // 情形 S：用户报「丽莎一直识别不正确」，弹框写「4 号位读到「— 艹 删 沙」，最近的是 丽莎，但差 1 个字，超出允许范围 0」。
    // 这条拿**交付表 127 个名字**复跑那一行原文，把 cleaned / 距离 / 允许范围 / 为什么不敢认全打出来，
    // 并顺手扫一遍"两字名"有哪些 —— 两字名换一个字就等于换个人，所以容错被定死为 0，
    // OCR 一旦把字拆成部件（莉→艹+利、莎→艹+沙）这类名字就永远认不出，得先看暴露面有多大。
    {
        var shipped = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "..", "dist", "SkillTimer", "characters.json"));
        var table = File.Exists(shipped) ? ConfigLoader.Load(shipped).Config : live;
        var all = table.Characters.Keys.ToList();
        var two = all.Where(n => n.Length == 2).OrderBy(n => n, StringComparer.Ordinal).ToList();

        Console.WriteLine($"   S0 复跑用的表：{Path.GetFileName(shipped)}，{all.Count} 个名字；其中两字名 {two.Count} 个：{string.Join("、", two)}");

        foreach (var raw in new[] { "— 艹 删 沙", "艹 删 沙", "艹 利 沙", "— 艹 利 沙", "莉 沙", "艹 删 莎", "莉 莎" })
        {
            var m = NameMatcher.Match(raw, all);
            Console.WriteLine(string.Format(CultureInfo.InvariantCulture,
                "   S1 「{0}」→ cleaned「{1}」认成 {2}，距离 {3}：{4}",
                raw, m.Cleaned, m.Name ?? "没认出来", m.Distance, m.Reason + (m.RunnerUp is null ? "" : "（亚军 " + m.RunnerUp + "）")));
        }

        // 两字名逐条量一次"部件拆分后还剩几步"，看这不是丽莎一个人的偶发，而是一类
        var exposed = new List<string>();

        foreach (var name in two)
        {
            // 模拟 OCR 把第一个字拆成"艹 + 别的字"（丽莎 → 艹 删 沙 这种形状）
            var split = "艹删" + name[1];
            var m = NameMatcher.Match(split, all);
            if (m.Name != name)
            {
                exposed.Add($"{name}（拆成「{split}」→ {m.Name ?? "认不出"}，{m.Reason}）");
            }
        }

        Console.WriteLine($"   S2 两字名里，被\"艹+部件\"这种拆法打穿的有 {exposed.Count}/{two.Count} 个：{string.Join("、", exposed.Take(14))}");
    }

    // 情形 U：数值覆盖窗那张表的**几何**。用户问「你自己看表格里都对齐了吗」——
    // 光看渲染图会被骗（0.7.36 第一版就是探针按 760 排版、真窗只有 680，按钮被压字却没露馅），
    // 所以要拿 ActualWidth/ActualHeight 这些 OS 算出来的数断言：同列必须同左边界同宽，
    // 任何控件都不许被挤得比自己要的宽度还窄，也不许伸出窗口右边界。
    {
        static IEnumerable<DependencyObject> WalkU(DependencyObject d)
        {
            if (d is Control c)
            {
                c.ApplyTemplate();
            }

            for (var i = 0; i < VisualTreeHelper.GetChildrenCount(d); i++)
            {
                var child = VisualTreeHelper.GetChild(d, i);
                yield return child;

                foreach (var deeper in WalkU(child))
                {
                    yield return deeper;
                }
            }
        }

        var squeezed = new List<string>();
        var misaligned = new List<string>();
        var cellsPrinted = new List<string>();
        var holdRow = new List<string>();

        foreach (var who in new[] { "薇斯纳", "安柏", "钟离" })
        {
            var winU = (Window)Activator.CreateInstance(editorType!, new object?[] { cfgPath, live, who })!;
            var rootU = (FrameworkElement)winU.Content;
            var clientU = Math.Max(200, winU.Width - 20);
            rootU.Measure(new Size(clientU, 4000));
            rootU.Arrange(new Rect(0, 0, clientU, Math.Max(rootU.DesiredSize.Height, 1)));
            rootU.UpdateLayout();

            // ① 表格：同一个 Grid 里同一列的格子必须左边界一致、宽度一致（行同理）
            foreach (var g in WalkU(rootU).OfType<Grid>().Where(g => g.ColumnDefinitions.Count >= 2 && g.RowDefinitions.Count >= 2))
            {
                var cells = g.Children.OfType<Border>().ToList();

                // 一个格子边框都没有 ⇒ 这是控件模板内部的多列 Grid（ComboBox 主题就是 2×2），不是我们的表
                if (cells.Count == 0)
                {
                    continue;
                }

                // 每一格都必须是一个带边框的 Border：0.7.36 第一版有个同名重载把「点按」那一行的
                // 四个格子静默放成了裸控件（没边框、没内边距），列对齐断言照样全绿 —— 所以数量也要钉死
                if (cells.Count != g.ColumnDefinitions.Count * g.RowDefinitions.Count)
                {
                    misaligned.Add($"{who} 有张表 {g.ColumnDefinitions.Count}×{g.RowDefinitions.Count} 格，却只数到 {cells.Count} 个格子边框");
                    continue;
                }

                // 比坐标只看还露着的格子：0.7.38 起「没长按档」那一整行是收起来的，
                // 收起的格子 ActualWidth=0，混进来会把"同列同宽"判成假
                var shown = cells.Where(c => c.Visibility == Visibility.Visible).ToList();

                foreach (var byCol in shown.GroupBy(c => Grid.GetColumn(c)))
                {
                    var lefts = byCol.Select(c => c.TransformToVisual(g).Transform(new Point(0, 0)).X).ToList();
                    var widths = byCol.Select(c => c.ActualWidth).ToList();

                    if (lefts.Max() - lefts.Min() > 0.5 || widths.Max() - widths.Min() > 0.5)
                    {
                        misaligned.Add($"{who} 第 {byCol.Key} 列左边界差 {lefts.Max() - lefts.Min():0.##}px 宽差 {widths.Max() - widths.Min():0.##}px");
                    }
                }

                foreach (var byRow in shown.GroupBy(c => Grid.GetRow(c)))
                {
                    var tops = byRow.Select(c => c.TransformToVisual(g).Transform(new Point(0, 0)).Y).ToList();

                    if (tops.Max() - tops.Min() > 0.5)
                    {
                        misaligned.Add($"{who} 第 {byRow.Key} 行上边界差 {tops.Max() - tops.Min():0.##}px");
                    }
                }

                if (who == "薇斯纳" && cells.Count >= 6)
                {
                    foreach (var cell in cells.OrderBy(x => Grid.GetRow(x)).ThenBy(x => Grid.GetColumn(x)))
                    {
                        var at = cell.TransformToVisual(g).Transform(new Point(0, 0));
                        cellsPrinted.Add($"  r{Grid.GetRow(cell)}c{Grid.GetColumn(cell)} 左{at.X,6:0.#} 上{at.Y,5:0.#} 宽{cell.ActualWidth,6:0.#} 高{cell.ActualHeight,5:0.#}");
                    }
                }

                // 主表就是那张 4 列的；第二行（长按）该不该露出来，是 0.7.38 新定的行为
                if (g.ColumnDefinitions.Count == 4)
                {
                    holdRow.Add($"{who}={shown.Any(c => Grid.GetRow(c) == 2)}");
                }
            }

            // ② 挤扁与出界
            foreach (var el in WalkU(rootU).OfType<FrameworkElement>())
            {
                if (el is not (Button or TextBox or CheckBox or TextBlock) || el.ActualWidth < 1)
                {
                    continue;
                }

                var label = el switch
                {
                    Button btnU => (btnU.Content as string) ?? "",
                    TextBlock txtU => txtU.Text.Length > 14 ? txtU.Text[..14] : txtU.Text,
                    CheckBox chkU => (chkU.Content as string) ?? "",
                    _ => "",
                };

                if (string.IsNullOrWhiteSpace(label))
                {
                    continue;
                }

                // DesiredSize **含外边距**，ActualWidth 不含 —— 不扣掉就会把每颗按钮都误报成"被挤扁 6px"
                var want = el.DesiredSize.Width - (el.Margin.Left + el.Margin.Right);

                if (el.ActualWidth < want - 0.5)
                {
                    squeezed.Add($"{who} {el.GetType().Name}「{label}」实得 {el.ActualWidth:0.#} < 要的 {want:0.#}");
                }

                var right = el.TransformToVisual(rootU).Transform(new Point(0, 0)).X + el.ActualWidth;

                if (right > clientU + 0.5)
                {
                    squeezed.Add($"{who} {el.GetType().Name}「{label}」右边界 {right:0.#} 超出客户宽 {clientU:0.#}");
                }
            }
        }

        Console.WriteLine("U 数值覆盖窗表格几何（按窗口自己声明的宽度排版，不再用 760 撑开）");
        foreach (var line in cellsPrinted)
        {
            Console.WriteLine("   " + line);
        }

        foreach (var line in misaligned.Take(8))
        {
            Console.WriteLine("   [没对齐] " + line);
        }

        foreach (var line in squeezed.Take(10))
        {
            Console.WriteLine("   [挤扁/出界] " + line);
        }

        Console.WriteLine($"   U1 三个角色的表格：列宽行高一致={misaligned.Count == 0}，无控件被挤扁或伸出窗口={squeezed.Count == 0}");

        // 0.7.38：没长按档的角色整行藏起来（用户：「无长按E的角色这样显示很奇怪」），有长按档的必须露出来
        var wantHold = new Dictionary<string, bool> { ["安柏"] = false, ["薇斯纳"] = false, ["钟离"] = true };
        var holdOk = holdRow.Count == wantHold.Count && holdRow.All(r =>
        {
            var bits = r.Split('=');
            return wantHold.TryGetValue(bits[0], out var want) && bits[1] == want.ToString();
        });

        Console.WriteLine($"   U2 长按那一行露不露：{string.Join(" ", holdRow)}（该是 安柏=False 薇斯纳=False 钟离=True）");
        Say("U1 数值覆盖窗表格对齐且没有控件被挤扁", misaligned.Count == 0 && squeezed.Count == 0);
        Say("U2 无长按档的角色把长按那一行藏起来了", holdOk);
    }

    // 情形 V：0.7.40「每个角色只跟 E 或 Q」。三件事只能在真窗里量：
    // 技能下拉有没有跟到存过的那一档、「正在编辑」那行说的是不是实话、两处改名落没落。
    {
        static IEnumerable<DependencyObject> WalkV(DependencyObject d)
        {
            for (var i = 0; i < VisualTreeHelper.GetChildrenCount(d); i++)
            {
                var child = VisualTreeHelper.GetChild(d, i);
                yield return child;

                foreach (var deeper in WalkV(child))
                {
                    yield return deeper;
                }
            }
        }

        var vCfg = Path.Combine(Path.GetTempPath(), "skilltimer-track-" + Guid.NewGuid().ToString("N") + ".json");
        var tracked = SkillTimer.Core.ConfigWriter.BuildTrackSkillJson(File.ReadAllText(cfgPath), "阿罗夏", "Q");
        var vLines = new List<string>();

        File.WriteAllText(vCfg, tracked.Ok ? tracked.Json : File.ReadAllText(cfgPath), new System.Text.UTF8Encoding(false));

        foreach (var (who, want) in new[] { ("阿罗夏", "Q"), ("安柏", "E") })
        {
            var winV = (Window)Activator.CreateInstance(editorType!, new object?[] { vCfg, SkillTimer.Core.ConfigLoader.Load(vCfg).Config, who })!;
            var rootV = (FrameworkElement)winV.Content;
            var widthV = Math.Max(200, winV.Width - 20);
            rootV.Measure(new Size(widthV, 4000));
            rootV.Arrange(new Rect(0, 0, widthV, Math.Max(rootV.DesiredSize.Height, 1)));
            rootV.UpdateLayout();

            var skillCombo = WalkV(rootV).OfType<ComboBox>()
                .FirstOrDefault(c => c.Items.Count > 0 && c.Items.Cast<object>().All(i => i as string is "E" or "Q"));
            var picked = skillCombo?.SelectedItem as string ?? "<没有技能下拉>";
            var editing = WalkV(rootV).OfType<TextBlock>()
                .Select(t => t.Text).FirstOrDefault(s => s.StartsWith("正在编辑", StringComparison.Ordinal)) ?? "<没有正在编辑那行>";
            var boxes = WalkV(rootV).OfType<CheckBox>().Select(c => c.Content as string ?? "").ToList();
            var buttons = WalkV(rootV).OfType<Button>().Select(b => b.Content as string ?? "").ToList();

            var pressHonest = boxes.Contains("按下触发 DUR") && !boxes.Any(b => b.Contains("按下 E"));
            // 2026-10-18 用户要求：删掉「清空数值覆盖」（一次抹掉所有角色，误点代价太大），
            // 「恢复该档」改名「恢复默认」、「先备份」改名「备份」。
            var clearRemoved = !buttons.Any(b => b.Contains("清空"))
                               && buttons.Contains("恢复默认")
                               && buttons.Contains("备份");
            var editingHonest = editing.Contains($"画面现在就记 {want}");

            // 那颗勾到底摆在哪儿：用户 2026-10-18 对照 A 稿截图打回 —— 必须和「技能」下拉
            // **同一行、紧跟右侧**（A 稿原排版）。0.7.41 曾按当时反馈把它挪到角色下一行并在这里
            // 断言"在角色下面一行"，当天用户即对照参考稿推翻，以 A 稿为准。
            // 位置这种东西光看代码说不清，量 OS 算出来的坐标：同一水平带里，且在技能下拉右边。
            var charCombo = WalkV(rootV).OfType<ComboBox>().OrderByDescending(c => c.Items.Count).First();
            var scopeChk = WalkV(rootV).OfType<CheckBox>()
                .FirstOrDefault(c => (c.Content as string ?? "").StartsWith("只看记 Q", StringComparison.Ordinal));
            var chkOk = false;
            var chkWhere = "<没有那颗勾>";

            if (scopeChk is not null)
            {
                var atChk = scopeChk.TransformToVisual(rootV).Transform(new Point(0, 0));
                var atCombo = charCombo.TransformToVisual(rootV).Transform(new Point(0, 0));
                var atSkill = skillCombo is null ? atCombo : skillCombo.TransformToVisual(rootV).Transform(new Point(0, 0));
                var sameRow = atChk.Y >= atCombo.Y - 1 && atChk.Y + scopeChk.ActualHeight <= atCombo.Y + charCombo.ActualHeight + 1;
                var rightOfSkill = skillCombo is not null && atChk.X >= atSkill.X + skillCombo.ActualWidth - 1;
                chkOk = sameRow && rightOfSkill;
                chkWhere = $"勾 左{atChk.X:0.#} 上{atChk.Y:0.#}｜角色下拉 上{atCombo.Y:0.#} 底{atCombo.Y + charCombo.ActualHeight:0.#}"
                    + (skillCombo is null ? "" : $"｜技能下拉 右{atSkill.X + skillCombo.ActualWidth:0.#}");
            }

            vLines.Add($"V {who}：下拉={picked}（该是 {want}）｜{editing}");
            vLines.Add($"   勾选框={string.Join("/", boxes)}｜按钮={string.Join("/", buttons)}");
            vLines.Add($"   范围筛那颗的位置：{chkWhere} ⇒ {(chkOk ? "和技能同一行、紧跟右侧（A 稿）" : "位置不对")}");

            Say($"V {who} 技能下拉跟到 {want}", picked == want);
            Say($"V {who} 「正在编辑」那行说实话", editingHonest);
            Say($"V {who} 勾选框改名成「按下触发 DUR」且没留旧字", pressHonest);
            Say($"V {who} 危险按钮「清空数值覆盖」已移除，「恢复默认」「备份」在位", clearRemoved);
            Say($"V {who} 范围筛那颗和技能同一行、紧跟右侧（A 稿，2026-10-18 用户打回 0.7.41 的排法）", chkOk);
        }

        Console.WriteLine("V 每角色跟 E 或 Q（阿罗夏存过 Q，安柏没存过）");

        foreach (var line in vLines)
        {
            Console.WriteLine("   " + line);
        }

        // 颜色的分派只能问 Overlay 自己：把 BarView 直接喂给它那个私有取色函数，看回来的刷子。
        // 不这么测的话，"Q 到底是红的还是橙的"就只剩我一句"我看代码是这样写的"。
        static string HexV(Brush brush)
            => brush is SolidColorBrush sc ? $"#{sc.Color.R:x2}{sc.Color.G:x2}{sc.Color.B:x2}" : brush.ToString();

        var slotType = asm.GetType("SkillTimer.Overlay+SlotBlock");
        var barBrush = slotType?.GetMethod("BarBrush",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);

        string Pick(BarKind kind, string skill)
            => barBrush is null
                ? "<找不到 Overlay 的取色函数>"
                : HexV((Brush)barBrush.Invoke(null, new object[] { new BarView(kind, skill, 15, 15, 1) })!);

        var peaches = $"Q 冷却={Pick(BarKind.Cooldown, "Q")}　E 冷却={Pick(BarKind.Cooldown, "E")}　持续={Pick(BarKind.Duration, "E")}/{Pick(BarKind.Duration, "Q")}";
        Console.WriteLine($"   {peaches}");

        Say("V Q 的冷却数字是橙黄 #fab387", Pick(BarKind.Cooldown, "Q") == "#fab387");
        Say("V E 的冷却数字仍是红 #ff4d4d", Pick(BarKind.Cooldown, "E") == "#ff4d4d");
        Say("V 持续时间不分 E/Q，一律蓝 #5cb5ff", Pick(BarKind.Duration, "E") == "#5cb5ff" && Pick(BarKind.Duration, "Q") == "#5cb5ff");

        // 勾选框本体也要在真窗里量到：它后面那个数字就是"我到底设了几个 Q"，写错等于没有这个功能
        var winSc = (Window)Activator.CreateInstance(editorType!, new object?[] { vCfg, SkillTimer.Core.ConfigLoader.Load(vCfg).Config, "阿罗夏" })!;
        var rootSc = (FrameworkElement)winSc.Content;
        var widthSc = Math.Max(200, winSc.Width - 20);
        rootSc.Measure(new Size(widthSc, 4000));
        rootSc.Arrange(new Rect(0, 0, widthSc, Math.Max(rootSc.DesiredSize.Height, 1)));
        rootSc.UpdateLayout();

        var scopeBox = WalkV(rootSc).OfType<CheckBox>()
            .FirstOrDefault(c => (c.Content as string ?? "").StartsWith("只看记 Q", StringComparison.Ordinal));
        var scopeText = scopeBox?.Content ?? "<没有这个勾选框>";
        Console.WriteLine($"   角色范围筛那颗：「{scopeText}」");
        Say("V 角色列表里有「只看记 Q 的」那颗，且带人数", (string)scopeBox!.Content == "只看记 Q 的（1）");

        try { File.Delete(vCfg); } catch { }
    }

    // 情形 W：范围筛与打字筛的**合成**。用户要求「要保证不影响原本搜索角色的功能」，
    // 这句话只能拿真 NameCombo 走一遍才叫数：勾上之后打字还得筛得动、取消勾之后打字要回到原样、
    // 点下拉箭头只清打字那半（原来的写法是整条 Filter 清空，会把刚勾上的范围筛一起冲掉）。
    {
        var whoW = Type.GetType("SkillTimer.NameCombo, SkillTimer")!;
        var boxW = new ComboBox();
        var holderW = new Border { Child = boxW };
        holderW.Measure(new Size(320, 200));
        holderW.Arrange(new Rect(0, 0, 320, 200));

        var namesW = new List<string> { "阿罗夏", "白术", "莫娜", "薇斯纳", "荒泷一斗" };
        var qW = new HashSet<string> { "阿罗夏", "莫娜" };
        var ncW = Activator.CreateInstance(whoW, boxW, namesW)!;
        var attachedW = (bool)whoW.GetMethod("Attach")!.Invoke(ncW, null)!;
        var editW = boxW.Template?.FindName("PART_EditableTextBox", boxW) as TextBox;

        void ScopeW(bool on) => whoW.GetMethod("SetScope")!.Invoke(ncW, new object?[] { on ? (Func<string, bool>)(n => qW.Contains(n)) : null });
        void TypeW(string text)
        {
            if (editW is not null)
            {
                editW.Text = text;
            }
            else
            {
                boxW.Text = text;
            }
        }

        string ShownW() => string.Join("/", boxW.Items.Cast<object>().Cast<string>());

        if (!attachedW || editW is null)
        {
            Console.WriteLine("   W 拿不到 PART_EditableTextBox，打字筛这条路测不了（先看 K2）");
            Say("W 范围筛与打字筛能叠加", false);
        }
        else
        {
            var fullW = boxW.Items.Count;
            ScopeW(true);
            var scopedW = (boxW.Items.Count, ShownW());
            TypeW("莫");
            var bothW = (boxW.Items.Count, ShownW());
            TypeW("白");
            var missW = (boxW.Items.Count, ShownW());
            ScopeW(false);
            var unscopedW = (boxW.Items.Count, ShownW());

            TypeW("");
            ScopeW(true);
            TypeW("娜");
            whoW.GetMethod("Select")!.Invoke(ncW, new object[] { "莫娜" });
            var pickedW = boxW.Items.Count;

            // 不能用 IsDropDownOpen：离线没有显示，Popup 根本不开（情形 L2 实测 Popup.IsOpen 恒 False），
            // DropDownOpened 也就不会触发 ⇒ 直接调那一步（它就是事件里唯一做的事）
            whoW.GetMethod("BrowseAll")!.Invoke(ncW, null);
            var openedW = (boxW.Items.Count, ShownW());

            Console.WriteLine($"   W0 全表 {fullW} 个，记 Q 的两个={string.Join("/", qW.Order())}");
            Console.WriteLine($"   W1 勾上范围筛 ⇒ {scopedW.Item1} 个={scopedW.Item2}");
            Console.WriteLine($"   W2 范围筛里打「莫」⇒ {bothW.Item1} 个={bothW.Item2}");
            Console.WriteLine($"   W3 范围筛里打「白」（记 E 的人）⇒ {missW.Item1} 个={missW.Item2}");
            Console.WriteLine($"   W4 取消勾选、文字还是「白」⇒ {unscopedW.Item1} 个={unscopedW.Item2}");
            Console.WriteLine($"   W5 选定莫娜（打字「娜」还挂着）={pickedW} 个 → 走一遍「点下拉箭头」那步 ⇒ {openedW.Item1} 个={openedW.Item2}");

            Say("W 勾上范围筛后只剩记 Q 的两个", scopedW.Item1 == 2 && scopedW.Item2 == "阿罗夏/莫娜");
            Say("W 范围筛与打字筛是并且", bothW.Item1 == 1 && bothW.Item2 == "莫娜");
            Say("W 记 E 的人在范围筛里被挡掉", missW.Item1 == 0);
            Say("W 取消勾选后原本的搜索不受影响", unscopedW.Item1 == 1 && unscopedW.Item2 == "白术");
            Say("W 点下拉只清打字那半、范围筛留着", pickedW == 1 && openedW.Item1 == 2 && openedW.Item2 == "阿罗夏/莫娜");
        }
    }

    var red = verdicts.Where(v => !v.Ok).Select(v => v.Name).ToList();
    Console.WriteLine(red.Count == 0
        ? $"   Z 总判定：{verdicts.Count} 条硬结论全部为真 ⇒ 通过"
        : "   Z 总判定：不通过 —— " + string.Join("、", red));
    Environment.ExitCode = red.Count == 0 ? 0 : 1;

    try { File.Delete(tmpCfg); } catch { }
}
