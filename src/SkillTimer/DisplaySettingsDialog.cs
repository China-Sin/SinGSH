using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using SkillTimer.Core;

namespace SkillTimer;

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
    private static readonly Brush Text = Theme.Text ?? new SolidColorBrush(Color.FromRgb(0xE8, 0xEB, 0xF4));
    private static readonly Brush Warn = Theme.Yellow ?? new SolidColorBrush(Color.FromRgb(0xF0, 0xC8, 0x6A));

    private readonly Dictionary<string, TextBox> _boxes = new();
    private readonly Dictionary<string, Slider> _sliders = new();
    private readonly Dictionary<string, ColorSlider> _hueSliders = new();
    private ColorSlider? _alphaSlider;
    private TextBlock? _alphaText;
    private readonly Dictionary<string, Border> _swatches = new();
    private readonly OverlayColors _colors;
    private readonly CheckBox _hide = new() { Content = "切出游戏时收起遮罩（切回来自动恢复）", Foreground = Text, FontSize = 13.5 };
    private readonly CheckBox _sample = new() { Content = "在屏幕上显示位置预览（示例数字/条）", Foreground = Text, FontSize = 13.5, IsChecked = true };
    private readonly TextBlock _hint = new();
    private readonly List<(Button Button, FrameworkElement Page)> _tabs = new();

    /// <summary>预览开关：勾上时遮罩画一组示例数字/条，空闲也能看清位置和字号。</summary>
    public bool SamplePreview => _sample.IsChecked == true;

    public event Action<bool>? SamplePreviewChanged;

    private bool _syncing;
    private bool _saved;

    /// <summary>拖了一下 ⇒ 把这组值发给外面做即时预览（**不写盘**）。非法值不会走到这里。</summary>
    public event Action<Dictionary<string, double>, bool, OverlayColors>? Preview;

    /// <summary>点「保存并生效」后给出的值；没保存就是 null。</summary>
    public IReadOnlyDictionary<string, double>? Chosen { get; private set; }

    public bool ChosenHide { get; private set; }

    public OverlayColors? ChosenColors { get; private set; }

    /// <summary>有没有真的保存过（Host 用它决定关窗时要不要回滚预览）。</summary>
    public bool Saved => _saved;

    public DisplaySettingsDialog(OverlayConfig overlay)
    {
        Title = "CD 状态显示设置";
        Width = 760;
        Height = 600;
        SizeToContent = SizeToContent.Manual;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Topmost = true;
        Theme.Paint(this);

        var start = OverlayTuning.From(overlay);
        _colors = OverlayColor.Normalized(overlay.Colors);

        var root = new Grid { Margin = new Thickness(20, 16, 20, 16) };
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var tabStrip = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 12) };
        _tabs.Add((TabButton("布局", 0), BuildLayoutPage(start, overlay)));
        _tabs.Add((TabButton("颜色", 1), BuildColorsPage()));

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

        SwitchTab(0);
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
        stack.Children.Add(SectionTitle("位置与字号"));
        stack.Children.Add(Note("滑块或数字都会立刻改屏幕预览；点「保存并生效」才写盘。"));

        foreach (var knob in OverlayTuning.Knobs)
        {
            stack.Children.Add(Row(knob, start[knob.Key]));
        }

        _sample.Content = "在屏幕上显示位置预览：1/2 号位固定，3/4 号位循环倒计时";
        _sample.Margin = new Thickness(0, 12, 0, 4);
        _sample.Checked += (_, _) => SamplePreviewChanged?.Invoke(true);
        _sample.Unchecked += (_, _) => SamplePreviewChanged?.Invoke(false);
        stack.Children.Add(_sample);
        stack.Children.Add(Note("循环预览只影响屏幕上的示例数字，不改真实计时，也不写盘。"));

        _hide.IsChecked = overlay.HideWhenGameUnfocused;
        _hide.Margin = new Thickness(0, 10, 0, 0);
        _hide.Checked += (_, _) => Push();
        _hide.Unchecked += (_, _) => Push();
        stack.Children.Add(_hide);
        return stack;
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

            if (parsed < knob.Min || parsed > knob.Max)
            {
                Ui.SetHint(_hint, $"「{knob.Label}」只能在 {OverlayTuning.Text(knob.Min)}~{OverlayTuning.Text(knob.Max)} 之间，先按这个范围夹住了。");
                parsed = Math.Clamp(parsed.Value, knob.Min, knob.Max);
            }
            else
            {
                Ui.SetHint(_hint, "");
            }

            _syncing = true;
            slider.Value = parsed.Value;
            box.Text = OverlayTuning.Text(parsed.Value);
            box.CaretIndex = box.Text.Length;
            _syncing = false;
            Push();
        };

        Grid.SetColumn(label, 0);
        Grid.SetColumn(box, 1);
        Grid.SetColumn(slider, 2);
        grid.Children.Add(label);
        grid.Children.Add(box);
        grid.Children.Add(slider);
        return grid;
    }

    /// <summary>把当前显示值发给外面做预览；有非法值就不发（免得画面跳到一半改的位置）。</summary>
    private void Push()
    {
        var numbers = Collect();

        if (numbers is null)
        {
            return;
        }

        Preview?.Invoke(numbers, _hide.IsChecked == true, _colors.Clone());
    }

    private Dictionary<string, double>? Collect()
    {
        var numbers = new Dictionary<string, double>();

        foreach (var knob in OverlayTuning.Knobs)
        {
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
            var v = OverlayTuning.Defaults[knob.Key];
            _boxes[knob.Key].Text = OverlayTuning.Text(v);
            _sliders[knob.Key].Value = Math.Clamp(v, knob.Min, knob.Max);
        }

        _syncing = false;
        _hide.IsChecked = new OverlayConfig().HideWhenGameUnfocused;
        ResetColors();
        Ui.SetHint(_hint, "已回到出厂值（画面也跟着变了），点「保存并生效」才写进文件。");
        Push();
    }

    private void Save()
    {
        var numbers = Collect();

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
        _saved = true;
        SavedOk?.Invoke();
        Close();
    }

    /// <summary>保存通过、要写盘了（和 TeamEditor 同一套：Show() 开的窗不能设 DialogResult）。</summary>
    public event Action? SavedOk;
}
