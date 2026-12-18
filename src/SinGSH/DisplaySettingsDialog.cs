using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using SinGSH.Core;

namespace SinGSH;

/// <summary>
/// 托盘「字号与位置」：把"改 JSON + 重启一次"变成"拖一下立刻看到、点保存才写盘"。
///
/// 关键是**预览走内存、写盘走保存**这两条分开的路：
///   · 拖滑块 / 填数字 ⇒ 触发 <see cref="Preview"/>，Host 直接盖到内存里那份 overlay 配置上，下一帧就画成新样子；
///   · 点「保存并生效」⇒ 才写 characters.json（只动那五个数值、收起开关和 colors 四色）；
///   · 不保存就关窗 ⇒ Host 把打开窗之前那组值盖回去，画面回到原样，**文件一个字节都没动**。
/// 调位置这种事必须"边看边改"，让人改一次重启一次是逼他瞎猜。
/// </summary>
internal sealed class DisplaySettingsDialog : Window
{
    // 颜色来自 Theme（A 专业深色）；主题没装上时退回 A 稿手调值
    private static Brush Text => Theme.Text ?? new SolidColorBrush(Color.FromRgb(0xE8, 0xEB, 0xF4));
    private static Brush Warn => Theme.Yellow ?? new SolidColorBrush(Color.FromRgb(0xF0, 0xC8, 0x6A));

    private readonly Dictionary<string, TextBox> _boxes = new();
    private readonly Dictionary<string, Slider> _sliders = new();
    private readonly Dictionary<string, ColorSlider> _hueSliders = new();
    private ColorSlider? _alphaSlider;
    private TextBlock? _alphaText;
    private readonly Dictionary<string, Border> _swatches = new();
    private readonly OverlayColors _colors;
    private readonly CheckBox _hide = new() { Content = "切出游戏时收起遮罩（切回来自动恢复）", Foreground = Text, FontSize = 13.5 };
    private readonly CheckBox _sample = new() { Content = "在屏幕上显示 CD 位置预览（按当前队伍人数居中）", Foreground = Text, FontSize = 13.5, IsChecked = true };
    private readonly CheckBox _partyPreview = new() { Content = "在屏幕上显示队伍名字框（紫）与 1~4 数字带（青）", Foreground = Text, FontSize = 13.5, IsChecked = false };
    private readonly TextBox _partyRight = PartyBox();
    private readonly TextBox _partyWidth = PartyBox();
    private readonly TextBox _partyHeight = PartyBox();
    private readonly TextBox _partyFirstRow = PartyBox();
    private readonly TextBox _partyRowStep = PartyBox();
    private readonly TextBox _partyBadgeX = PartyBox();
    private readonly TextBox _partyBadgeY = PartyBox();
    private readonly TextBox _partyBadgeW = PartyBox();
    private readonly TextBox _partyBadgeH = PartyBox();
    private readonly TextBlock _hint = new();
    private readonly List<(Button Button, FrameworkElement Page)> _tabs = new();

    /// <summary>预览开关：勾上时遮罩画一组示例数字/条，空闲也能看清位置和字号。</summary>
    public bool SamplePreview => _sample.IsChecked == true;

    /// <summary>队伍识别框预览开关：勾上时在游戏画面上画出紫色名字框与青色 1~4 数字带。</summary>
    public bool PartyRegionPreview => _partyPreview.IsChecked == true;

    public event Action<bool>? SamplePreviewChanged;

    public event Action<PartyScanRegion?>? PartyRegionOverlayChanged;

    private bool _syncing;
    private bool _saved;

    /// <summary>拖了一下 ⇒ 把这组值发给外面做即时预览（**不写盘**）。非法值不会走到这里。</summary>
    public event Action<Dictionary<string, double>, bool, OverlayColors, PartyScanRegion>? Preview;

    /// <summary>点「保存并生效」后给出的值；没保存就是 null。</summary>
    public IReadOnlyDictionary<string, double>? Chosen { get; private set; }

    public bool ChosenHide { get; private set; }

    public OverlayColors? ChosenColors { get; private set; }

    public PartyScanRegion? ChosenPartyRegion { get; private set; }

    /// <summary>有没有真的保存过（Host 用它决定关窗时要不要回滚预览）。</summary>
    public bool Saved => _saved;

    public DisplaySettingsDialog(OverlayConfig overlay, PartyScanRegion? partyRegion = null, int initialTab = 0)
    {
        Title = "CD 显示与识别区域";
        Width = 780;
        Height = 650;
        SizeToContent = SizeToContent.Manual;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Topmost = true;
        Theme.Paint(this);

        var start = OverlayTuning.From(overlay);
        var effectiveParty = PartyScanRegion.Effective(partyRegion);
        _colors = OverlayColor.Normalized(overlay.Colors);

        var root = new Grid { Margin = new Thickness(20, 16, 20, 16) };
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var tabStrip = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 12) };
        _tabs.Add((TabButton("CD 布局", 0), BuildLayoutPage(start, overlay)));
        _tabs.Add((TabButton("CD 颜色", 1), BuildColorsPage()));
        _tabs.Add((TabButton("队伍识别区域", 2), BuildPartyRegionPage(effectiveParty)));

        foreach (var (button, _) in _tabs)
        {
            tabStrip.Children.Add(button);
        }

        Grid.SetRow(tabStrip, 0);
        root.Children.Add(tabStrip);

        var pageHost = new Grid();

        foreach (var (_, page) in _tabs)
        {
            pageHost.Children.Add(page);
        }

        var card = new Border
        {
            Background = Theme.Card,
            BorderBrush = Theme.CardBorder,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(18, 16, 18, 16),
            Child = pageHost,
        };
        Grid.SetRow(card, 1);
        root.Children.Add(card);

        _hint.Foreground = Warn;
        _hint.FontSize = 13;
        _hint.TextWrapping = TextWrapping.Wrap;
        _hint.Margin = new Thickness(0, 6, 0, 0);
        _hint.Visibility = Visibility.Collapsed;
        Grid.SetRow(_hint, 2);
        root.Children.Add(_hint);

        // A 稿按钮：主钮 + 次级 + 幽灵（取消）一列排开，统一 40 高
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 12, 0, 0) };

        var save = new Button { Content = "保存并生效", MinWidth = 110, Height = 40, FontSize = 14, IsDefault = true, Style = Theme.Primary };
        save.Click += (_, _) => Save();
        actions.Children.Add(save);

        var reset = new Button { Content = "恢复出厂", MinWidth = 96, Height = 40, Margin = new Thickness(9, 0, 0, 0), FontSize = 14 };
        reset.Click += (_, _) => Reset();
        actions.Children.Add(reset);

        var cancel = new Button { Content = "关闭（不保存）", MinWidth = 120, Height = 40, Margin = new Thickness(9, 0, 0, 0), FontSize = 14, IsCancel = true, Style = Theme.Ghost };
        cancel.Click += (_, _) => Close();
        actions.Children.Add(cancel);

        Grid.SetRow(actions, 3);
        root.Children.Add(actions);

        SwitchTab(Math.Clamp(initialTab, 0, _tabs.Count - 1));
        Content = root;
        Theme.AttachChrome(this);
    }

    private Button TabButton(string text, int index)
    {
        var button = new Button
        {
            Content = text,
            Height = 40,
            MinWidth = 96,
            FontSize = 14,
            Padding = new Thickness(20, 0, 20, 0),
            VerticalContentAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 8, 0),
        };
        button.Click += (_, _) => SwitchTab(index);
        return button;
    }

    private void SwitchTab(int index)
    {
        for (var i = 0; i < _tabs.Count; i++)
        {
            var (button, page) = _tabs[i];
            page.Visibility = i == index ? Visibility.Visible : Visibility.Collapsed;
            button.Style = i == index ? ActiveTabStyle : GhostTabStyle;
        }
    }

    /// <summary>页签样式：主题装好后必然取得到；真取不到就退回一个空样式（不崩即可）。</summary>
    private static Style ActiveTabStyle => Theme.Active ?? new Style(typeof(Button));

    private static Style GhostTabStyle => Theme.Ghost ?? new Style(typeof(Button));

    private FrameworkElement BuildLayoutPage(IReadOnlyDictionary<string, double> start, OverlayConfig overlay)
    {
        var stack = Page();
        stack.Children.Add(SectionTitle("CD 字号与横向位置"));
        stack.Children.Add(Note("纵向行心与行距已与「队伍识别区域（1~4 数字带）」统一，1~4 人队自动居中对齐；拖动滑块即时预览，点「保存并生效」才写盘。"));

        foreach (var knob in OverlayTuning.Knobs)
        {
            // firstRowRatio / rowStepRatio 已统一到「队伍识别区域（1~4 数字带）」，不再重复调两套纵向坐标
            if (knob.Key is "firstRowRatio" or "rowStepRatio")
            {
                continue;
            }

            stack.Children.Add(Row(knob, start[knob.Key]));
        }

        _sample.Content = "在屏幕上显示 CD 位置预览（按当前队伍人数自动居中）";
        _sample.Margin = new Thickness(0, 12, 0, 4);
        _sample.Checked += (_, _) => SamplePreviewChanged?.Invoke(true);
        _sample.Unchecked += (_, _) => SamplePreviewChanged?.Invoke(false);
        stack.Children.Add(_sample);
        stack.Children.Add(Note("示例数字只用于观察对齐与字号，不改真实计时，也不写盘。"));

        _partyPreview.Margin = new Thickness(0, 6, 0, 4);
        _partyPreview.Checked += (_, _) => PushPartyOverlay();
        _partyPreview.Unchecked += (_, _) => PartyRegionOverlayChanged?.Invoke(null);
        stack.Children.Add(_partyPreview);
        stack.Children.Add(Note("同时打开两项预览时，可在游戏画面上对照 CD 数字、紫色名字框与青色 1~4 数字带是否完全齐平。"));

        _hide.IsChecked = overlay.HideWhenGameUnfocused;
        _hide.Margin = new Thickness(0, 10, 0, 0);
        _hide.Checked += (_, _) => Push();
        _hide.Unchecked += (_, _) => Push();
        stack.Children.Add(_hide);
        return stack;
    }

    private FrameworkElement BuildPartyRegionPage(PartyScanRegion startRegion)
    {
        var stack = Page();
        stack.Children.Add(SectionTitle("队伍名字与右侧 1~4 数字带（同时作为 CD 纵向基准）"));
        stack.Children.Add(Note("微调紫色框套住角色名字、青色框套住右侧 1/2/3/4 数字方块；行心与行距改动会同步驱动 CD 数字上下对齐。"));

        var previewBtn = new Button
        {
            Content = "切换游戏画面紫色/青色区域预览",
            Height = 34,
            MinWidth = 220,
            FontSize = 12.5,
            HorizontalAlignment = HorizontalAlignment.Left,
            Margin = new Thickness(0, 0, 0, 10),
            Style = GhostTabStyle,
        };
        previewBtn.Click += (_, _) => _partyPreview.IsChecked = _partyPreview.IsChecked != true;
        stack.Children.Add(previewBtn);

        var grid = new Grid { Margin = new Thickness(0, 2, 0, 0) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        void AddCell(int row, int col, string label, TextBox box)
        {
            var cell = new StackPanel { Margin = new Thickness(0, 0, 0, 8) };
            cell.Children.Add(new TextBlock
            {
                Text = label,
                FontSize = 12,
                Foreground = Theme.Label ?? Text,
                Margin = new Thickness(0, 0, 0, 4),
            });
            cell.Children.Add(box);
            Grid.SetRow(cell, row);
            Grid.SetColumn(cell, col * 2);
            grid.Children.Add(cell);
        }

        AddCell(0, 0, "右沿距右缘（0.01~0.60）", _partyRight);
        AddCell(0, 1, "识别框宽度（0.03~0.45）", _partyWidth);
        AddCell(0, 2, "单行框高度（0.015~0.20）", _partyHeight);
        AddCell(1, 0, "第 1 行中心 Y（0.03~0.70）", _partyFirstRow);
        AddCell(1, 1, "相邻行距（0.02~0.25）", _partyRowStep);
        AddCell(2, 0, "方块距名字右沿（0.01~0.25）", _partyBadgeX);
        AddCell(2, 1, "方块垂直偏移（-0.08~0.08）", _partyBadgeY);
        AddCell(2, 2, "方块宽度（0.008~0.08）", _partyBadgeW);
        AddCell(3, 0, "方块高度（0.008~0.08）", _partyBadgeH);
        stack.Children.Add(grid);

        stack.Children.Add(new TextBlock
        {
            Text = "快捷微调（实时同步移动识别框与 CD 数字）：",
            FontSize = 12,
            Foreground = Theme.Label ?? Text,
            Margin = new Thickness(0, 4, 0, 6),
        });

        var nudgeWrap = new WrapPanel();
        void Nudge(string text, Action act)
        {
            var b = new Button
            {
                Content = text,
                MinWidth = 68,
                Height = 32,
                FontSize = 12,
                Padding = new Thickness(8, 0, 8, 0),
                Margin = new Thickness(0, 0, 6, 6),
                Style = GhostTabStyle,
            };
            b.Click += (_, _) => act();
            nudgeWrap.Children.Add(b);
        }

        Nudge("← 左移", () => NudgeParty(_partyRight, +0.002, 0.01, 0.60));
        Nudge("→ 右移", () => NudgeParty(_partyRight, -0.002, 0.01, 0.60));
        Nudge("↑ 上移", () => NudgeParty(_partyFirstRow, -0.002, 0.03, 0.70));
        Nudge("↓ 下移", () => NudgeParty(_partyFirstRow, +0.002, 0.03, 0.70));
        Nudge("加宽", () => NudgeParty(_partyWidth, +0.003, 0.03, 0.45));
        Nudge("缩窄", () => NudgeParty(_partyWidth, -0.003, 0.03, 0.45));
        Nudge("加高", () => NudgeParty(_partyHeight, +0.002, 0.015, 0.20));
        Nudge("压扁", () => NudgeParty(_partyHeight, -0.002, 0.015, 0.20));
        Nudge("行距 +", () => NudgeParty(_partyRowStep, +0.001, 0.02, 0.25));
        Nudge("行距 -", () => NudgeParty(_partyRowStep, -0.001, 0.02, 0.25));
        Nudge("方块 ←", () => NudgeParty(_partyBadgeX, -0.001, 0.01, 0.25));
        Nudge("方块 →", () => NudgeParty(_partyBadgeX, +0.001, 0.01, 0.25));
        Nudge("方块 ↑", () => NudgeParty(_partyBadgeY, -0.001, -0.08, 0.08));
        Nudge("方块 ↓", () => NudgeParty(_partyBadgeY, +0.001, -0.08, 0.08));
        stack.Children.Add(nudgeWrap);

        foreach (var box in new[]
        {
            _partyRight, _partyWidth, _partyHeight, _partyFirstRow, _partyRowStep,
            _partyBadgeX, _partyBadgeY, _partyBadgeW, _partyBadgeH,
        })
        {
            box.TextChanged += (_, _) =>
            {
                if (_syncing)
                {
                    return;
                }

                PushPartyOverlay();
                Push();
            };
        }

        FillPartyRegion(startRegion);
        return stack;
    }

    private static TextBox PartyBox() => new()
    {
        FontSize = 13,
        MinHeight = 32,
        HorizontalContentAlignment = HorizontalAlignment.Right,
        Padding = new Thickness(4, 4, 8, 4),
    };

    private void FillPartyRegion(PartyScanRegion r)
    {
        var was = _syncing;
        _syncing = true;
        try
        {
            _partyRight.Text = r.RightRatio.ToString("0.######", CultureInfo.InvariantCulture);
            _partyWidth.Text = r.WidthRatio.ToString("0.######", CultureInfo.InvariantCulture);
            _partyHeight.Text = r.HeightRatio.ToString("0.######", CultureInfo.InvariantCulture);
            _partyFirstRow.Text = r.FirstRowRatio.ToString("0.######", CultureInfo.InvariantCulture);
            _partyRowStep.Text = r.RowStepRatio.ToString("0.######", CultureInfo.InvariantCulture);
            _partyBadgeX.Text = r.BadgeOffsetXRatio.ToString("0.######", CultureInfo.InvariantCulture);
            _partyBadgeY.Text = r.BadgeOffsetYRatio.ToString("0.######", CultureInfo.InvariantCulture);
            _partyBadgeW.Text = r.BadgeWidthRatio.ToString("0.######", CultureInfo.InvariantCulture);
            _partyBadgeH.Text = r.BadgeHeightRatio.ToString("0.######", CultureInfo.InvariantCulture);
        }
        finally
        {
            _syncing = was;
        }
    }

    private bool TryCollectPartyRegion(out PartyScanRegion region)
    {
        region = PartyScanRegion.Default;
        if (!TryParseRange(_partyRight, 0.01, 0.60, out var right)) return false;
        if (!TryParseRange(_partyWidth, 0.03, 0.45, out var width)) return false;
        if (!TryParseRange(_partyHeight, 0.015, 0.20, out var height)) return false;
        if (!TryParseRange(_partyFirstRow, 0.03, 0.70, out var firstRow)) return false;
        if (!TryParseRange(_partyRowStep, 0.02, 0.25, out var rowStep)) return false;
        if (!TryParseRange(_partyBadgeX, 0.01, 0.25, out var badgeX)) return false;
        if (!TryParseRange(_partyBadgeY, -0.08, 0.08, out var badgeY)) return false;
        if (!TryParseRange(_partyBadgeW, 0.008, 0.08, out var badgeW)) return false;
        if (!TryParseRange(_partyBadgeH, 0.008, 0.08, out var badgeH)) return false;

        region = new PartyScanRegion
        {
            RightRatio = right,
            WidthRatio = width,
            HeightRatio = height,
            FirstRowRatio = firstRow,
            RowStepRatio = rowStep,
            BadgeOffsetXRatio = badgeX,
            BadgeOffsetYRatio = badgeY,
            BadgeWidthRatio = badgeW,
            BadgeHeightRatio = badgeH,
        }.Clamped();
        return true;
    }

    private static bool TryParseRange(TextBox box, double min, double max, out double value)
    {
        var parsed = OverlayTuning.Parse(box.Text);
        if (parsed is null || parsed.Value < min || parsed.Value > max)
        {
            value = 0;
            return false;
        }

        value = parsed.Value;
        return true;
    }

    private void NudgeParty(TextBox box, double delta, double min, double max)
    {
        if (!TryParseRange(box, min, max, out var cur))
        {
            return;
        }

        var next = Math.Round(Math.Clamp(cur + delta, min, max), 6);
        box.Text = next.ToString("0.######", CultureInfo.InvariantCulture);
        if (_partyPreview.IsChecked != true)
        {
            _partyPreview.IsChecked = true;
        }
        else
        {
            PushPartyOverlay();
        }
    }

    private void PushPartyOverlay()
    {
        if (_partyPreview.IsChecked == true && TryCollectPartyRegion(out var region))
        {
            PartyRegionOverlayChanged?.Invoke(region);
        }
        else if (_partyPreview.IsChecked != true)
        {
            PartyRegionOverlayChanged?.Invoke(null);
        }
    }

    private FrameworkElement BuildColorsPage()
    {
        var stack = Page();
        stack.Children.Add(SectionTitle("技能颜色"));
        stack.Children.Add(Note("拖色相条选色，右侧色块显示结果；透明度对所有颜色统一。"));
        stack.Children.Add(ColorArea());
        stack.Children.Add(Note("透明度调到 0 时数字整体隐去（连黑色描边一起），不会只剩一圈黑字。"));
        return stack;
    }

    private static StackPanel Page() => new();

    private static TextBlock SectionTitle(string text) => new()
    {
        Text = text,
        FontSize = 13,
        Foreground = Theme.Label ?? Text,
        Margin = new Thickness(0, 0, 0, 10),
    };

    private static TextBlock Note(string text) => new()
    {
        Text = text,
        FontSize = 12,
        Foreground = Theme.Hint ?? Text,
        TextWrapping = TextWrapping.Wrap,
        Margin = new Thickness(0, 0, 0, 10),
    };

    private static readonly (string Key, string Label)[] ColorRows =
    [
        ("eCd", "E 冷却（CD）"),
        ("eDur", "E 持续（DUR）"),
        ("qCd", "Q 冷却（CD）"),
        ("qDur", "Q 持续（DUR）"),
    ];

    private static readonly Brush HueTrack = BuildHueTrack();
    private static readonly Brush AlphaTrack = BuildAlphaTrack();

    private FrameworkElement ColorArea()
    {
        var stack = new StackPanel { Margin = new Thickness(0, 4, 0, 6) };

        foreach (var (key, label) in ColorRows)
        {
            stack.Children.Add(ColorRow(key, label));
        }

        stack.Children.Add(AlphaRow());
        return stack;
    }

    private FrameworkElement ColorRow(string key, string label)
    {
        var grid = new Grid { Margin = new Thickness(0, 0, 0, 5) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(140) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(52) });

        var name = new TextBlock
        {
            Text = label,
            FontSize = 13.5,
            Foreground = Theme.Label ?? Text,
            VerticalAlignment = VerticalAlignment.Center,
        };

        OverlayColor.TryParse(ColorOf(key), out _, out var r, out var g, out var b);
        OverlayColor.RgbToHsv(r, g, b, out var hue, out _, out _);

        var cell = new StackPanel { Margin = new Thickness(0, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center };
        cell.Children.Add(new TextBlock
        {
            Text = "色相",
            FontSize = 10,
            Foreground = Theme.Label ?? Text,
        });

        var slider = new ColorSlider
        {
            Maximum = 360,
            Value = hue,
            TrackBrush = HueTrack,
            VerticalAlignment = VerticalAlignment.Center,
        };

        _hueSliders[key] = slider;
        slider.ValueChanged += v =>
        {
            if (_syncing)
            {
                return;
            }

            ApplyHue(key, v);
        };
        cell.Children.Add(slider);

        var swatch = new Border
        {
            Width = 42,
            Height = 24,
            CornerRadius = new CornerRadius(4),
            BorderBrush = Theme.Line ?? new SolidColorBrush(Color.FromRgb(0x45, 0x4B, 0x5E)),
            BorderThickness = new Thickness(1),
            VerticalAlignment = VerticalAlignment.Center,
            // 色块始终显示所选色相（不跟透明度变淡），透明度由下面那根滑条单独表示；
            // 否则 alpha=0 时色块会变成空框，看起来像"颜色丢了"。
            Background = new SolidColorBrush(Color.FromRgb(r, g, b)),
        };

        _swatches[key] = swatch;

        Grid.SetColumn(name, 0);
        Grid.SetColumn(cell, 1);
        Grid.SetColumn(swatch, 2);
        grid.Children.Add(name);
        grid.Children.Add(cell);
        grid.Children.Add(swatch);
        return grid;
    }

    private FrameworkElement AlphaRow()
    {
        var grid = new Grid { Margin = new Thickness(0, 4, 0, 0) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(140) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(52) });

        var name = new TextBlock
        {
            Text = "透明度（统一）",
            FontSize = 13.5,
            Foreground = Theme.Label ?? Text,
            VerticalAlignment = VerticalAlignment.Center,
        };

        var cell = new StackPanel { Margin = new Thickness(0, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center };
        cell.Children.Add(new TextBlock
        {
            Text = "透明度",
            FontSize = 10,
            Foreground = Theme.Label ?? Text,
        });

        var slider = new ColorSlider
        {
            Maximum = 255,
            Value = _colors.Alpha,
            TrackBrush = AlphaTrack,
            Checkerboard = true,
            VerticalAlignment = VerticalAlignment.Center,
        };

        _alphaSlider = slider;
        slider.ValueChanged += v =>
        {
            if (_syncing)
            {
                return;
            }

            _colors.Alpha = (int)Math.Round(v);
            RefreshSwatches();
            UpdateAlphaText();
            Push();
        };
        cell.Children.Add(slider);

        _alphaText = new TextBlock
        {
            Text = _colors.Alpha.ToString(),
            FontSize = 12,
            Foreground = Theme.Label ?? Text,
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Right,
        };

        Grid.SetColumn(name, 0);
        Grid.SetColumn(cell, 1);
        Grid.SetColumn(_alphaText, 2);
        grid.Children.Add(name);
        grid.Children.Add(cell);
        grid.Children.Add(_alphaText);
        return grid;
    }

    private static Brush BuildHueTrack()
    {
        var brush = new LinearGradientBrush
        {
            StartPoint = new Point(0, 0.5),
            EndPoint = new Point(1, 0.5),
        };

        brush.GradientStops.Add(new GradientStop(Color.FromRgb(0xFF, 0x00, 0x00), 0.0));
        brush.GradientStops.Add(new GradientStop(Color.FromRgb(0xFF, 0xFF, 0x00), 1.0 / 6));
        brush.GradientStops.Add(new GradientStop(Color.FromRgb(0x00, 0xFF, 0x00), 2.0 / 6));
        brush.GradientStops.Add(new GradientStop(Color.FromRgb(0x00, 0xFF, 0xFF), 3.0 / 6));
        brush.GradientStops.Add(new GradientStop(Color.FromRgb(0x00, 0x00, 0xFF), 4.0 / 6));
        brush.GradientStops.Add(new GradientStop(Color.FromRgb(0xFF, 0x00, 0xFF), 5.0 / 6));
        brush.GradientStops.Add(new GradientStop(Color.FromRgb(0xFF, 0x00, 0x00), 1.0));
        brush.Freeze();
        return brush;
    }

    private static Brush BuildAlphaTrack()
    {
        var brush = new LinearGradientBrush
        {
            StartPoint = new Point(0, 0.5),
            EndPoint = new Point(1, 0.5),
        };

        brush.GradientStops.Add(new GradientStop(Color.FromArgb(0x00, 0xFF, 0xFF, 0xFF), 0.0));
        brush.GradientStops.Add(new GradientStop(Color.FromArgb(0xFF, 0xFF, 0xFF, 0xFF), 1.0));
        brush.Freeze();
        return brush;
    }

    private void ApplyHue(string key, double hue)
    {
        OverlayColor.TryParse(ColorOf(key), out _, out var r, out var g, out var b);
        OverlayColor.RgbToHsv(r, g, b, out _, out var s, out var v);
        OverlayColor.HsvToRgb(hue, s, v, out r, out g, out b);
        SetColor(key, OverlayColor.Hex(r, g, b));
        UpdateSwatch(key);
        Push();
    }

    private string ColorOf(string key) => key switch
    {
        "eCd" => _colors.ECd,
        "eDur" => _colors.EDur,
        "qCd" => _colors.QCd,
        "qDur" => _colors.QDur,
        _ => "#FFFFFF",
    };

    private void SetColor(string key, string hex)
    {
        switch (key)
        {
            case "eCd": _colors.ECd = hex; break;
            case "eDur": _colors.EDur = hex; break;
            case "qCd": _colors.QCd = hex; break;
            case "qDur": _colors.QDur = hex; break;
        }
    }

    private void UpdateSwatch(string key)
    {
        if (_swatches.TryGetValue(key, out var swatch)
            && OverlayColor.TryParse(ColorOf(key), out _, out var r, out var g, out var b))
        {
            swatch.Background = new SolidColorBrush(Color.FromRgb(r, g, b));
        }
    }

    private void RefreshSwatches()
    {
        foreach (var (key, _) in ColorRows)
        {
            UpdateSwatch(key);
        }
    }

    private void UpdateAlphaText()
    {
        if (_alphaText is not null)
        {
            _alphaText.Text = _colors.Alpha.ToString();
        }
    }

    private void ResetColors()
    {
        var defaults = new OverlayColors();
        _syncing = true;

        foreach (var (key, _) in ColorRows)
        {
            var hex = key switch
            {
                "eCd" => defaults.ECd,
                "eDur" => defaults.EDur,
                "qCd" => defaults.QCd,
                _ => defaults.QDur,
            };

            SetColor(key, hex);
            OverlayColor.TryParse(hex, out _, out var r, out var g, out var b);
            OverlayColor.RgbToHsv(r, g, b, out var hue, out _, out _);
            _hueSliders[key].Value = hue;
        }

        _colors.Alpha = defaults.Alpha;

        if (_alphaSlider is not null)
        {
            _alphaSlider.Value = defaults.Alpha;
        }

        _syncing = false;
        RefreshSwatches();
        UpdateAlphaText();
    }

    private FrameworkElement Row(OverlayKnob knob, double value)
    {
        var grid = new Grid { Margin = new Thickness(0, 0, 0, 12) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(210) });
        // 数值框 84 宽：右边留足，长数字（如 0.125）也不会贴边
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(84) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var label = new TextBlock
        {
            Text = knob.Label,
            FontSize = 13.5,
            Foreground = Theme.Label ?? Text,
            VerticalAlignment = VerticalAlignment.Center,
            ToolTip = knob.Hint,
        };

        var box = new TextBox
        {
            Text = OverlayTuning.Text(value),
            FontSize = 14,
            MinHeight = 36,
            Margin = new Thickness(0, 0, 10, 0),
            HorizontalContentAlignment = HorizontalAlignment.Right,
            Padding = new Thickness(4, 4, 8, 4),
        };

        var slider = new Slider
        {
            Minimum = knob.Min,
            Maximum = knob.Max,
            Value = Math.Clamp(value, knob.Min, knob.Max),
            SmallChange = knob.Step,
            LargeChange = knob.Step * 10,
            IsSnapToTickEnabled = false,
            VerticalAlignment = VerticalAlignment.Center,
        };

        _boxes[knob.Key] = box;
        _sliders[knob.Key] = slider;

        slider.ValueChanged += (_, _) =>
        {
            if (_syncing)
            {
                return;
            }

            _syncing = true;
            box.Text = OverlayTuning.Text(slider.Value);
            _syncing = false;
            Push();
        };

        // 填数字这条路要能"填错但不炸"：解析不出来就只提示，不动滑块、不动预览
        box.TextChanged += (_, _) =>
        {
            if (_syncing)
            {
                return;
            }

            var parsed = OverlayTuning.Parse(box.Text);

            if (parsed is null)
            {
                Ui.SetHint(_hint, $"「{knob.Label}」现在填的「{box.Text}」不是个数 —— 没改预览，填个数字或点回滑块。");
                return;
            }

            var clamped = false;
            if (parsed < knob.Min || parsed > knob.Max)
            {
                Ui.SetHint(_hint, $"「{knob.Label}」只能在 {OverlayTuning.Text(knob.Min)}~{OverlayTuning.Text(knob.Max)} 之间，先按这个范围夹住了。");
                parsed = Math.Clamp(parsed.Value, knob.Min, knob.Max);
                clamped = true;
            }
            else
            {
                Ui.SetHint(_hint, "");
            }

            _syncing = true;
            slider.Value = parsed.Value;
            if (clamped)
            {
                box.Text = OverlayTuning.Text(parsed.Value);
                box.CaretIndex = box.Text.Length;
            }
            _syncing = false;
            Push();
        };

        box.LostFocus += (_, _) =>
        {
            if (_syncing)
            {
                return;
            }

            var parsed = OverlayTuning.Parse(box.Text);
            if (parsed is null)
            {
                return;
            }

            var clamped = Math.Clamp(parsed.Value, knob.Min, knob.Max);
            _syncing = true;
            box.Text = OverlayTuning.Text(clamped);
            slider.Value = clamped;
            _syncing = false;
        };

        Grid.SetColumn(label, 0);
        Grid.SetColumn(box, 1);
        Grid.SetColumn(slider, 2);
        grid.Children.Add(label);
        grid.Children.Add(box);
        grid.Children.Add(slider);
        return grid;
    }

    /// <summary>把当前显示值与队伍识别区域发给外面做预览；有非法值就不发（免得画面跳到一半改的位置）。</summary>
    private void Push()
    {
        if (!TryCollectPartyRegion(out var partyRegion))
        {
            return;
        }

        var numbers = Collect(partyRegion);

        if (numbers is null)
        {
            return;
        }

        Preview?.Invoke(numbers, _hide.IsChecked == true, _colors.Clone(), partyRegion);
    }

    private Dictionary<string, double>? Collect(PartyScanRegion partyRegion)
    {
        var numbers = new Dictionary<string, double>();

        foreach (var knob in OverlayTuning.Knobs)
        {
            if (knob.Key == "firstRowRatio")
            {
                numbers[knob.Key] = partyRegion.FirstRowRatio;
                continue;
            }

            if (knob.Key == "rowStepRatio")
            {
                numbers[knob.Key] = partyRegion.RowStepRatio;
                continue;
            }

            var parsed = OverlayTuning.Parse(_boxes[knob.Key].Text);

            if (parsed is null || parsed < knob.Min || parsed > knob.Max)
            {
                return null;
            }

            numbers[knob.Key] = parsed.Value;
        }

        return numbers;
    }

    private void Reset()
    {
        _syncing = true;

        foreach (var knob in OverlayTuning.Knobs)
        {
            if (!_boxes.ContainsKey(knob.Key))
            {
                continue;
            }

            var v = OverlayTuning.Defaults[knob.Key];
            _boxes[knob.Key].Text = OverlayTuning.Text(v);
            _sliders[knob.Key].Value = Math.Clamp(v, knob.Min, knob.Max);
        }

        FillPartyRegion(PartyScanRegion.Default);
        _syncing = false;
        _hide.IsChecked = new OverlayConfig().HideWhenGameUnfocused;
        ResetColors();
        PushPartyOverlay();
        Ui.SetHint(_hint, "已回到出厂值（CD 与识别区域预览已同步更新），点「保存并生效」才写进文件。");
        Push();
    }

    private void Save()
    {
        if (!TryCollectPartyRegion(out var partyRegion))
        {
            Ui.SetHint(_hint, "「队伍识别区域」里有数值填得不对或超出范围 —— 先改对再保存。");
            return;
        }

        var numbers = Collect(partyRegion);

        if (numbers is null)
        {
            Ui.SetHint(_hint, "有栏填得不对（不是数字，或超出范围）—— 先改对再保存，程序不会替你猜。");
            return;
        }

        var problems = OverlayTuning.Validate(numbers);

        if (problems.Count > 0)
        {
            Ui.SetHint(_hint, string.Join("\n", problems));
            return;
        }

        Chosen = numbers;
        ChosenHide = _hide.IsChecked == true;
        ChosenColors = _colors.Clone();
        ChosenPartyRegion = partyRegion;
        _saved = true;
        SavedOk?.Invoke();
        Close();
    }

    /// <summary>保存通过、要写盘了（和 TeamEditor 同一套：Show() 开的窗不能设 DialogResult）。</summary>
    public event Action? SavedOk;
}
