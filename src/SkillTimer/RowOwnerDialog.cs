using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using SkillTimer.Core;

namespace SkillTimer;

/// <summary>
/// 「这一行是谁？」—— 识别投票完仍认不出来的那一行，问一次、当场写回配置。
///
/// 两条路都要给：
///   是其他角色 → 从数值表 127 人里选（可搜索）。认不出的行**不一定**是主角，
///     真机日志里更多是别的角色被云特效压糊（「沃雅」「琳匕」），以前只弹主角窗，
///     用户点了取消就等于整队识别失败。
///   是主角 → 填游戏里显示的名字 + 选元素（主角的名字是玩家自己起的，封闭集合里永远没有它）。
///
/// 托盘里那个「主角信息修改」走同一个窗，只是把「其他角色」那条路关掉
/// （travelerOnly=true），免得两处各写一份主角设置界面再漂移。
/// </summary>
internal sealed class RowOwnerDialog : Window
{
    public enum Answer
    {
        /// <summary>用户点了取消或关窗：什么都不写。</summary>
        None,
        Traveler,
        Character,
    }

    // 颜色来自 Theme（A 专业深色）；主题没装上时退回 A 稿手调值
    private static readonly Brush Text = Theme.Text ?? new SolidColorBrush(Color.FromRgb(0xE8, 0xEB, 0xF4));
    private static readonly Brush Dim = Theme.Label ?? new SolidColorBrush(Color.FromRgb(0xAA, 0xB3, 0xC8));
    private static readonly Brush Warn = Theme.Yellow ?? new SolidColorBrush(Color.FromRgb(0xF0, 0xC8, 0x6A));

    /// <summary>选中态底色。字色一律用 <see cref="Theme.TextOn"/> 由它算出来，不再手填。</summary>
    private static readonly Brush Active = Theme.Lavender ?? new SolidColorBrush(Color.FromRgb(0xCF, 0xEF, 0xF3));

    private readonly TextBox _name = new();
    private readonly ComboBox _character = new();
    private readonly NameCombo _who;
    private readonly TextBlock _picked = new();
    private readonly TextBlock _hint = new();
    private readonly StackPanel _travelerPanel = new();
    private readonly StackPanel _characterPanel = new();
    private readonly Button? _asCharacter;
    private readonly Button? _asTraveler;

    private string _element = "";
    private Answer _mode = Answer.Character;

    public Answer Chosen { get; private set; } = Answer.None;
    public int Slot { get; }
    public string ChosenName { get; private set; } = "";
    public string ChosenElement { get; private set; } = "";
    public string ChosenCharacter { get; private set; } = "";

    public RowOwnerDialog(int slot, string? ocrRaw, string reason, string currentName, string currentElement,
        IReadOnlyList<string> characterNames)
    {
        Slot = slot;
        var travelerOnly = slot <= 0;

        Title = travelerOnly ? "设置主角名字和元素" : $"这一行是谁？（{slot} 号位）";
        Width = 520;
        // 高度让窗口按内容自己长：写死高度时「保存/取消」两个按钮被截掉半截（用户截图里就是这个）
        SizeToContent = SizeToContent.Height;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Topmost = true;
        Theme.Paint(this);

        _element = currentElement ?? "";
        ChosenElement = _element;

        var panel = new StackPanel { Margin = new Thickness(20, 18, 20, 20) };

        // 主角窗只留表单本身（用户 2026-10-19 要求删掉顶部说明）；「这一行是谁」那两行是识别上下文，保留。
        if (!travelerOnly)
        {
            panel.Children.Add(Line($"{slot} 号位读到「{Trim(ocrRaw)}」，{reason}\n这一行是谁？下面两条路选一条。", Text, 13.5, 12));

            _asCharacter = ModeButton("是其他角色（从名单里选）", Answer.Character);
            _asTraveler = ModeButton("是主角（我自己起的名字）", Answer.Traveler);

            var modes = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 14) };
            modes.Children.Add(_asCharacter);
            modes.Children.Add(_asTraveler);
            panel.Children.Add(modes);
        }
        else
        {
            _mode = Answer.Traveler;
        }

        // —— 其他角色：同一个 NameCombo（按拼音排 + 按「含有」筛 + 只认 SelectedItem）——
        // 上一版把 OCR 原文直接填进这个框，而原文就是「冫 知佳 妮 莎」这种垃圾：
        // 用户再打「沃」就变成在垃圾后面追加，筛不到任何东西 —— 表现为"输入了下拉框没反应"。
        // 所以这里**不预填原文**（原文已经写在标题行里了），框子留空等他打。
        _who = new NameCombo(_character, characterNames);
        _character.FontSize = 14;
        _character.MinHeight = 38;
        _character.Margin = new Thickness(0, 0, 0, 0);

        _characterPanel.Children.Add(Line("选哪个角色", Dim, 12.5, 6));
        _characterPanel.Children.Add(_character);
        _characterPanel.Children.Add(Line("下拉里可以直接打字筛；表里没有的角色（新出的）要先把数值表更新一遍。", Dim, 12.5, 0));
        panel.Children.Add(_characterPanel);

        // —— 主角：名字 + 元素 ——
        if (ocrRaw is { Length: > 0 } && !travelerOnly)
        {
            var use = new Button { Content = $"用「{Trim(ocrRaw)}」当主角名字", MinWidth = 210, Height = 36, Margin = new Thickness(0, 0, 0, 12), FontSize = 14 };
            use.Click += (_, _) => { _name.Text = Trim(ocrRaw); ShowMode(Answer.Traveler); };
            _travelerPanel.Children.Add(use);
        }

        _travelerPanel.Children.Add(Line("主角在队伍栏里的名字", Dim, 12.5, 6));
        _name.Text = currentName ?? "";
        _name.FontSize = 14;
        _name.MinHeight = 38;
        _name.Margin = new Thickness(0, 0, 0, 14);
        _travelerPanel.Children.Add(_name);

        _travelerPanel.Children.Add(Line("当前元素", Dim, 12.5, 6));

        var row = new WrapPanel { Margin = new Thickness(0, 0, 0, 0) };

        foreach (var e in CharacterNames.TravelerElements)
        {
            // 48 宽 + Padding 6：主题按钮默认 Padding 是 16，44 宽的钮内容区只剩 12px，
            // 14px 的元素字必然压边（用户截图红框点名的就是这类）
            var button = new Button
            {
                Content = e,
                Width = 48,
                Height = 36,
                Margin = new Thickness(0, 0, 8, 8),
                Padding = new Thickness(6, 0, 6, 0),
                FontSize = 14,
            };
            PaintElement(button, e == _element);
            button.Click += (_, _) =>
            {
                _element = e;

                foreach (var child in row.Children)
                {
                    if (child is Button other)
                    {
                        PaintElement(other, (string)other.Content == e);
                    }
                }

                _picked.Text = $"已选：{e}主";
            };
            row.Children.Add(button);
        }

        _travelerPanel.Children.Add(row);

        _picked.Text = _element.Length == 0 ? "还没选元素" : $"已选：{_element}主";
        _picked.Foreground = Dim;
        _picked.FontSize = 13;
        _picked.Margin = new Thickness(0, 4, 0, 0);
        _travelerPanel.Children.Add(_picked);
        panel.Children.Add(_travelerPanel);

        _hint.Foreground = Warn;
        _hint.FontSize = 13;
        _hint.TextWrapping = TextWrapping.Wrap;
        _hint.Margin = new Thickness(0, 8, 0, 0);
        _hint.Visibility = Visibility.Collapsed;
        panel.Children.Add(_hint);

        // A 稿按钮：主钮 + 幽灵（取消），统一 40 高
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 18, 0, 0) };

        var save = new Button { Content = "保存并生效", MinWidth = 110, Height = 40, FontSize = 14, IsDefault = true, Style = Theme.Primary };
        save.Click += (_, _) => Save();
        actions.Children.Add(save);

        var cancel = new Button { Content = "取消（整队都不改）", MinWidth = 140, Height = 40, FontSize = 14, Margin = new Thickness(9, 0, 0, 0), IsCancel = true, Style = Theme.Ghost };
        cancel.Click += (_, _) => { Chosen = Answer.None; DialogResult = false; };
        actions.Children.Add(cancel);

        panel.Children.Add(actions);
        Content = panel;
        Theme.AttachChrome(this);

        Loaded += (_, _) => HookCombo();

        ShowMode(_mode);
    }

    private bool _comboHooked;

    /// <summary>
    /// 挂上"打字筛选"。**只在角色下拉真的显示时挂**：托盘「主角信息修改」那条路把整个下拉面板收起来了，
    /// 而收起的 ComboBox 不会应用模板 ⇒ Attach() 必然失败，于是原来那条"这台机器打字筛选没挂上"的提示
    /// 就在用户什么都没做错时弹出来（0.7.29 用户截图实锤）。
    /// </summary>
    private void HookCombo()
    {
        if (_comboHooked || _characterPanel.Visibility != Visibility.Visible)
        {
            return;
        }

        if (_who.Attach())
        {
            _comboHooked = true;
            return;
        }

        Log.Warn("这一行是谁：没拿到下拉里的输入框，打字筛选不可用（只能点开列表选）");
        Ui.SetHint(_hint, "注意：这台机器上打字筛选没挂上，请点下拉箭头从列表里选。");
    }

    /// <summary>
    /// 元素按钮的选中态：**淡紫底 + 由底色算出来的深墨字 + 加粗**。
    /// 上一版只改字重不改底色，用户在截图里根本看不出选中的是哪个元素。
    /// </summary>
    private static void PaintElement(Button button, bool selected)
    {
        button.FontWeight = selected ? FontWeights.Bold : FontWeights.Normal;

        if (selected && Theme.Loaded)
        {
            button.Background = Active;
            button.Foreground = Theme.TextOn(Active)!;
            button.BorderBrush = Active;
            return;
        }

        button.ClearValue(BackgroundProperty);
        button.ClearValue(ForegroundProperty);
        button.ClearValue(BorderBrushProperty);
    }

    private Button ModeButton(string text, Answer answer)
    {
        var b = new Button { Content = text, Height = 38, Margin = new Thickness(0, 0, 9, 0), Padding = new Thickness(12, 0, 12, 0), FontSize = 14 };
        b.Click += (_, _) => ShowMode(answer);
        return b;
    }

    /// <summary>
    /// 两条路的控件都建好了，只切可见性和"哪个是高亮"。
    /// **字色由底色算**（<see cref="Theme.TextOn"/>）：这里以前是"淡青底 + 系统黑字"，
    /// 因为 WPF 默认按钮模板把字色钉成黑色，浅色字压上去就完全看不见（0.7.23 用户截图实锤）。
    /// 主题没装上时退回原来的行为（撤掉本地值，让系统模板决定）。
    /// </summary>
    private void ShowMode(Answer answer)
    {
        _mode = answer;

        _characterPanel.Visibility = answer == Answer.Character ? Visibility.Visible : Visibility.Collapsed;
        _travelerPanel.Visibility = answer == Answer.Traveler ? Visibility.Visible : Visibility.Collapsed;

        Paint(_asCharacter, answer == Answer.Character);
        Paint(_asTraveler, answer == Answer.Traveler);
        _hint.Text = "";
        Ui.CollapseIfEmpty(_hint);
    }

    private static void Paint(Button? button, bool active)
    {
        if (button is null)
        {
            return;
        }

        button.FontWeight = active ? FontWeights.Bold : FontWeights.Normal;

        if (active && Theme.Loaded)
        {
            button.Background = Active;
            button.Foreground = Theme.TextOn(Active)!;
            return;
        }

        button.ClearValue(BackgroundProperty);
        button.ClearValue(ForegroundProperty);
    }

    private void Save()
    {
        if (_mode == Answer.Character)
        {
            var picked = _who.CommittedOrSoleMatch();

            if (picked is null)
            {
                Ui.SetHint(_hint, "还没选出角色：点一下下拉里的名字，或打字筛到只剩一个再按回车；也可以改点「是主角」。");
                return;
            }

            Chosen = Answer.Character;
            ChosenCharacter = picked;
            DialogResult = true;
            return;
        }

        var name = _name.Text.Trim();

        if (name.Length == 0 && _element.Length == 0)
        {
            Chosen = Answer.Traveler;
            ChosenName = "";
            ChosenElement = "";
            DialogResult = true;
            return;
        }

        if (name.Length == 0)
        {
            Ui.SetHint(_hint, "清掉元素就得连名字一起清空（名字框留空再点一次=取消整套主角设置）。");
            return;
        }

        if (_element.Length == 0)
        {
            Ui.SetHint(_hint, "还差元素 —— 不知道元素就没法取数值，程序不会替你猜。");
            return;
        }

        Chosen = Answer.Traveler;
        ChosenName = name;
        ChosenElement = _element;
        DialogResult = true;
    }

    private static string Trim(string? raw) => (raw ?? "").Trim();

    private static TextBlock Line(string text, Brush brush, double size, double bottom) => new()
    {
        Text = text,
        Foreground = brush,
        FontSize = size,
        TextWrapping = TextWrapping.Wrap,
        Margin = new Thickness(0, 0, 0, bottom),
    };
}
