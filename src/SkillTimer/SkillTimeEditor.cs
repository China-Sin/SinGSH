using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using SkillTimer.Core;

namespace SkillTimer;

/// <summary>
/// 改 E（或 Q）的冷却 / 持续时间。写的是**覆盖层**（characters.json 的 overrides 段），
/// 不碰 characters 段 —— 那张表是 BWIKI 生成的，每次重新生成会整段覆盖，手改混进去就会被冲掉。
/// 分成两层之后，「恢复全部初始数据」= 清空覆盖层，不可能弄坏数值表。
///
/// 0.7.20 按用户真机反馈重做，三条硬规矩：
/// ① **只认 SelectedItem，绝不读 ComboBox.Text**。可编辑下拉在选中改变那一刻 Text 还没跟上 ——
///    用户截图实锤：框里写着「安柏」，下面出处那行却是「BWIKI 沃雅妮莎 …」，数字全是别人的。
/// ② **没选定角色就把四个框清空**，不许留着上一个人的数字 —— 留了就等于显示假数据。
/// ③ 长按那一档分三种说法：有独立数值（可编辑）／沿用点按（收起来）／该角色无长按档（收起来）。
///    第三种要靠数值表里的 <c>noHold</c> 标记才能和前两种分开，那个标记是 build-characters.mjs 生成的。
/// </summary>
internal sealed class SkillTimeEditor : Window
{
    // 颜色全部来自 Theme（A 专业深色）。主题没装上时退回 A 稿手调值 —— 换皮失败不该让窗子不能用。
    // 原来这里的 FieldBack/FieldFore 是"深窗里塞一个浅输入框"，那是系统按钮模板把字色钉成黑色时逼出来的丑折中，
    // 现在按钮/输入框的模板由主题给，字色统一由底色算，不需要再折中。
    private static readonly Brush Text = Theme.Text ?? new SolidColorBrush(Color.FromRgb(0xE8, 0xEB, 0xF4));
    private static readonly Brush Dim = Theme.Label ?? new SolidColorBrush(Color.FromRgb(0xAA, 0xB3, 0xC8));
    private static readonly Brush Bad = Theme.Red ?? new SolidColorBrush(Color.FromRgb(0xF0, 0x7A, 0x7A));
    private static readonly Brush Good = Theme.Blue ?? new SolidColorBrush(Color.FromRgb(0x5B, 0x8D, 0xEF));

    /// <summary>「这一条被你自己改过了」用的提醒色（黄），和"报错"的红、"正在编辑"的蓝分开。</summary>
    private static readonly Brush Warn = Theme.Yellow ?? new SolidColorBrush(Color.FromRgb(0xF0, 0xC8, 0x6A));
    private static readonly Brush Mantle = Theme.Mantle ?? new SolidColorBrush(Color.FromRgb(0x17, 0x1A, 0x26));

    // ── A 稿控件级色（主题没装上时的回退值就是 A 稿原文，肉眼无差） ──
    private static readonly Brush Hint = Theme.Hint ?? new SolidColorBrush(Color.FromRgb(0x7D, 0x86, 0x9C));
    private static readonly Brush Soft = Theme.Soft ?? new SolidColorBrush(Color.FromRgb(0x8F, 0xB4, 0xFF));
    private static readonly Brush CardBorder = Theme.CardBorder ?? new SolidColorBrush(Color.FromRgb(0x33, 0x3C, 0x52));
    private static readonly Brush CardBg = Theme.Card ?? new SolidColorBrush(Color.FromRgb(0x23, 0x28, 0x38));
    private static readonly Brush InfoBody = Theme.InfoBody ?? new SolidColorBrush(Color.FromRgb(0xCF, 0xD6, 0xE8));
    private static readonly Brush InfoDim = Theme.InfoDim ?? new SolidColorBrush(Color.FromRgb(0xB9, 0xC0, 0xD4));
    private static readonly Brush PanelText = Theme.PanelText ?? new SolidColorBrush(Color.FromRgb(0xC7, 0xCD, 0xDF));
    private static readonly Brush BadgeBg = Theme.BadgeBg ?? new SolidColorBrush(Color.FromRgb(0x23, 0x30, 0x4A));
    private static readonly Brush BadgeBorder = Theme.BadgeBorder ?? new SolidColorBrush(Color.FromRgb(0x33, 0x46, 0x6B));
    private static readonly Brush BadgeText = Theme.BadgeText ?? new SolidColorBrush(Color.FromRgb(0xB9, 0xCD, 0xF0));
    private static readonly Brush Dot = Theme.Lavender ?? new SolidColorBrush(Color.FromRgb(0x7A, 0xA7, 0xFF));
    private static readonly Brush Line = Theme.Line ?? new SolidColorBrush(Color.FromRgb(0x36, 0x3D, 0x54));
    private static readonly Brush HeadBg = Theme.HeadBg ?? new SolidColorBrush(Color.FromRgb(0x2A, 0x2F, 0x44));
    private static readonly Brush Crust = Theme.Crust ?? new SolidColorBrush(Color.FromRgb(0x19, 0x1C, 0x27));
    private static readonly Brush BarBottom = Theme.BarBottom ?? new SolidColorBrush(Color.FromRgb(0x30, 0x36, 0x49));

    private readonly string _configPath;
    private RootConfig _table;

    /// <summary>没套覆盖层的那份 —— 「BWIKI 原值」这一行只能用它，用 _table 会把用户自己填的数说成 BWIKI 的。</summary>
    private RootConfig _original;

    /// <summary>「无冷却 / 无持续时间」两个开关，刷新时要按框里的内容复位。</summary>
    private readonly List<(TextBox Box, Button Btn, string Label)> _toggles = [];

    /// <summary>角色下拉：筛选、只认 SelectedItem 那套逻辑都在 <see cref="NameCombo"/> 里，和「这一行是谁？」窗共用。</summary>
    // 宽度不在这里写死：2026-10-19 用户报「角色框右侧看不到了」——这颗 250 的硬宽度
    // 把三等分的列撑破（列只有 226，框要 250），右边 24 直接压到技能框底下，箭头自然跟着没了。
    // 真正的宽度在 BuildRow 里由列宽拉伸给（见 _skill 那行同款处理）。
    private readonly ComboBox _character = new();
    private readonly NameCombo _who;
    private readonly ComboBox _skill = new() { Width = 64 };

    /// <summary>
    /// 范围筛：只看自己挑过「记 Q」的那几个人（用户 2026-10-18：「我想看我设置了哪些角色设置的Q就不好找」）。
    /// 它和打字筛是**并且**的关系，叠在 <see cref="NameCombo.SetScope"/> 上，不碰原来那条"含有这几个字"的判据。
    /// </summary>
    private readonly CheckBox _onlyBurst = new()
    {
        Content = "仅展示当前监听 Q 技能的角色",
        Foreground = Text,
        FontSize = 13.5,
        VerticalAlignment = VerticalAlignment.Center,
    };
    private readonly TextBox _cd = Field();
    private readonly TextBox _dur = Field();
    private readonly TextBox _cdHold = Field();
    private readonly TextBox _durHold = Field();
    private readonly TextBox _note = Field();

    /// <summary>哪些输入框处于「已无…」状态：显示上一次的数值但置灰，不再用「无」占位。</summary>
    private readonly HashSet<TextBox> _noneOn = new();

    /// <summary>
    /// 「按下触发 DUR」= 配置里的 <c>durFrom: "press"</c>：不按下去等松手，按下那一刻蓝条（持续时间）就开始走。
    /// 点按和长按**各勾各的** —— 表里这个标记本来就分档存（水主/琳妮特是挂在 <c>E/hold</c> 上的）。
    /// 以前整窗只有一个勾同时驱动两档，于是"打开水主、直接点保存"会把 <c>press</c> 顺手写进点按档。
    /// </summary>
    private readonly CheckBox _fromPress = Press();
    private readonly CheckBox _fromPressHold = Press();

    /// <summary>
    /// 「按下触发 CD」：只有长按的 CD 和 DUR 都是「无」时才可勾选（没有长按档的角色默认勾上，
    /// 长按会瞄准/蓄力的角色取消勾选）。选择写进 settings.holdInputCharacters。
    /// </summary>
    private readonly CheckBox _pressCd = new()
    {
        Foreground = PanelText,
        FontSize = 13,
        VerticalAlignment = VerticalAlignment.Center,
        Margin = new Thickness(0, 10, 0, 0),
        Visibility = Visibility.Collapsed,
    };

    private readonly TextBlock _holdCaption = Note(Dim);

    /// <summary>长按那一格的控件（含行首那个「长按」二字）：Q 档整组收起。</summary>
    private readonly List<UIElement> _holdParts = [];

    private readonly TextBlock _holdLabel = Head("长按", true);

    /// <summary>长按那一行的四个格子，收起时只动它们的可见性。</summary>
    private Border[] _holdCells = [];

    private readonly TextBlock _editing = Note(Good);

    /// <summary>「正在编辑」外面那层全圆蓝灰胶囊（A 稿），没选中角色时整个收起。</summary>
    private Border? _editingBadge;

    private readonly TextBlock _baseTap = Note(Dim);
    private readonly TextBlock _baseSrc = Note(Dim);
    private readonly TextBlock _baseOv = Note(Dim);
    private readonly TextBlock _modifiedNames = Note(Dim);
    private readonly TextBlock _status = Note(Text);
    private readonly TextBlock _error = Note(Bad);

    /// <summary>「删除当前新增角色」只在选到手动添加的角色时显示。</summary>
    private Button? _deleteCharacterButton;

    /// <summary>导入的数据只进内存、还没写盘；点「保存并生效」才整份落盘。落盘前恢复默认 / 回滚上次都不受影响。</summary>
    private bool _importPending;

    /// <summary>当前认下来的是哪个角色（显示名）。只由 SelectedItem 改，绝不从 Text 猜。</summary>
    private string? _picked;

    /// <summary>换角色时代码替他选技能下拉用：那次 SelectionChanged 不该再跑一遍 Reload。</summary>
    private bool _syncingSkill;

    /// <summary>每写一次盘都要让宿主重载配置。</summary>
    public event Action? Changed;

    public SkillTimeEditor(string configPath, RootConfig live, string? presetCharacter)
    {
        _configPath = configPath;
        _table = ConfigLoader.Load(configPath).Config;
        _original = ConfigLoader.LoadOriginal(configPath);

        _who = new NameCombo(_character, _table.Characters.Keys.Select(CharacterNames.Display));

        Title = "修改角色技能时间（覆盖 BWIKI 数值）";
        // 700：A 稿参考窗是 640，按钮一排 + 信息卡在这个宽度下都还舒展；760 时角色下拉被星型列
        // 拉成 420px 的空长条（用户 2026-10-18 截图："角色一行的间隙过大，按 A 的来"）
        Width = 700;
        SizeToContent = SizeToContent.Height;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Topmost = true;
        Theme.Paint(this);

        // A 稿内容边距：18/16，底部状态条单独通栏（见文件尾）。
        // 「使用说明」折叠条 2026-10-18 按用户要求删除 —— 规则都在《使用说明.md》里，窗内不放长文。
        var panel = new StackPanel { Margin = new Thickness(20, 18, 20, 20) };

        // ── 改谁：角色 / 技能 / 范围筛**平均三等分**（2026-10-18 用户指定："空隙不一致，改成平均三等分看看效果"）。
        // 每列一份控件、列宽完全相同，列与列之间统一 12px 内缩 —— 间隙处处一致，
        // 不再有"星型列把某个框拉成空长条"或"右边孤零零一个控件"的问题。
        var pick = new Grid { Margin = new Thickness(0, 10, 0, 12) };

        for (var i = 0; i < 3; i++)
        {
            pick.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        }

        var charCell = new Grid();
        charCell.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        charCell.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        Place(charCell, Head("角色："), 0, 0);
        _character.Width = double.NaN;   // 交给列宽拉伸，别再写死
        _character.Margin = new Thickness(8, 0, 0, 0);
        _character.HorizontalAlignment = HorizontalAlignment.Stretch;
        Place(charCell, _character, 1, 0);
        Place(pick, charCell, 0, 0);

        var skillCell = new Grid { Margin = new Thickness(12, 0, 0, 0) };
        skillCell.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        skillCell.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        Place(skillCell, Head("监听技能："), 0, 0);
        _skill.Width = double.NaN;
        _skill.Margin = new Thickness(8, 0, 0, 0);
        _skill.HorizontalAlignment = HorizontalAlignment.Stretch;
        Place(skillCell, _skill, 1, 0);
        Place(pick, skillCell, 1, 0);

        _onlyBurst.Margin = new Thickness(12, 0, 0, 0);
        _onlyBurst.Click += (_, _) => OnScopeToggled();
        Place(pick, _onlyBurst, 2, 0);
        panel.Children.Add(pick);

        // ── 正在编辑：A 稿全圆蓝灰胶囊（蓝点 + 文字），没选角色时整颗收起
        var badgeRow = new StackPanel { Orientation = Orientation.Horizontal };
        var dot = new Border
        {
            Width = 7,
            Height = 7,
            // 圆点半径=半边长（3.5）才是正圆。写 999 时 WPF 不像 CSS 会自动夹到半高，
            // 超大半径把圆收成橄榄尖 —— 徽章本体同理（见下）
            CornerRadius = new CornerRadius(3.5),
            Background = Dot,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 8, 0),
        };
        _editing.Foreground = BadgeText;
        _editing.FontSize = 13;
        _editing.Margin = new Thickness(0);
        badgeRow.Children.Add(dot);
        badgeRow.Children.Add(_editing);
        _editingBadge = new Border
        {
            Background = BadgeBg,
            BorderBrush = BadgeBorder,
            BorderThickness = new Thickness(1),
            // 胶囊半径 = 半高（≈17）。A 稿是 CSS border-radius:999，浏览器会自动夹到半高得到正椭圆；
            // WPF 不夹，写 999 会把两端收成尖橄榄（用户 2026-10-18 截图点名"椭圆背景不一致"）
            CornerRadius = new CornerRadius(16),
            Padding = new Thickness(13, 7, 13, 7),
            Margin = new Thickness(0, 0, 0, 14),
            HorizontalAlignment = HorizontalAlignment.Left,
            Child = badgeRow,
            Visibility = Visibility.Collapsed,
        };
        panel.Children.Add(_editingBadge);

        // ── 主表：档位｜CD（秒）｜DUR（持续时间）｜蓝条从哪起算，横竖都画 1px 辅助线（A 稿）
        var table = new Grid();
        table.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        table.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        table.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        table.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        table.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        table.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        table.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var cdOff = ToggleNone(_cd, "无冷却");
        var durOff = ToggleNone(_dur, "无持续时间");
        var cdOffHold = ToggleNone(_cdHold, "无冷却");
        var durOffHold = ToggleNone(_durHold, "无持续时间");

        _holdParts.AddRange([_holdLabel, _cdHold, cdOffHold, _durHold, durOffHold, _fromPressHold]);

        // A 稿表头：#2A2F44 底 + #AAB3C8 半粗字；第一列「档位」72、最后一列「蓝条从哪起算」150
        Put(table, Head("档位"), 0, 0, head: true);
        Put(table, Head("CD（秒）"), 1, 0, head: true);
        Put(table, Head("DUR（持续时间）"), 2, 0, head: true);
        Put(table, Head("蓝条从哪起算"), 3, 0, head: true, lastCol: true);

        // A 稿两行的行首标签分明暗：点按 #E8EBF4、长按 #B9C0D4（同一档里"主/从"的关系）
        var tapLabel = new TextBlock
        {
            Text = "点按",
            Foreground = Text,
            FontSize = 13.5,
            FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center,
        };
        _holdLabel.Text = "长按";
        _holdLabel.Foreground = InfoDim;
        _holdLabel.FontSize = 13.5;

        Put(table, tapLabel, 0, 1);
        Put(table, Duo(_cd, cdOff), 1, 1);
        Put(table, Duo(_dur, durOff), 2, 1);
        Put(table, _fromPress, 3, 1);

        _holdCells = new[]
        {
            Put(table, _holdLabel, 0, 2, lastRow: true),
            Put(table, Duo(_cdHold, cdOffHold), 1, 2, lastRow: true),
            Put(table, Duo(_durHold, durOffHold), 2, 2, lastRow: true),
            Put(table, _fromPressHold, 3, 2, lastCol: true, lastRow: true),
        };

        panel.Children.Add(Boxed(table));

        // ── 长按说明 + 「按下触发 CD」：表格里两行永远显示（E 档），没有长按的角色两格默认「无」。
        _holdCaption.VerticalAlignment = VerticalAlignment.Center;
        _holdCaption.FontSize = 13;
        _holdCaption.Margin = new Thickness(0, 9, 0, 0);
        panel.Children.Add(_holdCaption);

        // 勾选框正文只留动作名，后面接一句灰色说明（用户要求：描述改成说明、换个字色）。
        var pressLabel = new TextBlock
        {
            FontSize = 13,
            VerticalAlignment = VerticalAlignment.Center,
            TextWrapping = TextWrapping.Wrap,
        };
        pressLabel.Inlines.Add(new Run("按下触发 CD") { Foreground = PanelText });
        pressLabel.Inlines.Add(new Run(" （仅长按功能禁用的情况下可勾选）")
        {
            Foreground = Good,
            FontWeight = FontWeights.Bold,
        });
        _pressCd.Content = pressLabel;
        _pressCd.IsEnabledChanged += (_, _) => pressLabel.Opacity = _pressCd.IsEnabled ? 1 : 0.55;
        panel.Children.Add(_pressCd);

        _cdHold.TextChanged += (_, _) => UpdatePressCd();
        _durHold.TextChanged += (_, _) => UpdatePressCd();

        // ── 备注：A 稿「备注」标签 46px 宽 + 38px 高输入框，整宽，不再右边空一块
        var noteRow = new Grid { Margin = new Thickness(0, 12, 0, 0) };
        noteRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(46) });
        noteRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var noteLabel = Head("备注");
        noteLabel.Width = 46;
        Place(noteRow, noteLabel, 0, 0);
        _note.Width = double.NaN;
        _note.TextAlignment = TextAlignment.Left;
        _note.Margin = new Thickness(12, 0, 0, 0);
        _note.MinHeight = 38;
        // 备注框是从 Field() 出来的（等宽 Consolas 给数字用），中文备注得换回常规字体，
        // 不然中文字符走字体回退、数字走 Consolas，一盒子里两种字形
        _note.FontFamily = new FontFamily("Microsoft YaHei UI, Microsoft YaHei, Segoe UI");
        Place(noteRow, _note, 1, 0);
        panel.Children.Add(noteRow);

        // ── 出处与覆盖状况：A 稿独立圆角卡片，左标签蓝字（100px）、右内容，行间一条细分隔
        var infoLabelBrush = Soft;
        var infoBodyBrush = InfoBody;
        var infoBodyDimBrush = InfoDim;
        var infoSepBrush = CardBorder;
        const double InfoLabelWidth = 116;

        TextBlock InfoLabel(string t) => new()
        {
            Text = t,
            Foreground = infoLabelBrush,
            FontSize = 13,
            VerticalAlignment = VerticalAlignment.Center,
            Width = InfoLabelWidth,
        };

        // 左右两栏之间的竖线：每一行都用同一个容器，保证四行的线在同一条竖线上。
        Border ValueBox(FrameworkElement content) => new()
        {
            BorderBrush = Line,
            BorderThickness = new Thickness(1, 0, 0, 0),
            Padding = new Thickness(12, 0, 0, 0),
            Child = content,
        };

        var infoStack = new StackPanel();

        void AddInfoRow(TextBlock body, string label, bool last, bool dim)
        {
            body.FontSize = 13;
            body.VerticalAlignment = VerticalAlignment.Center;
            body.Foreground = dim ? infoBodyDimBrush : infoBodyBrush;

            var row = new Grid { Margin = new Thickness(0, 6, 0, 6) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(InfoLabelWidth) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var lb = InfoLabel(label);
            var box = ValueBox(body);
            Grid.SetColumn(lb, 0);
            Grid.SetColumn(box, 1);
            row.Children.Add(lb);
            row.Children.Add(box);
            infoStack.Children.Add(row);

            if (!last)
            {
                infoStack.Children.Add(new Border
                {
                    Height = 1,
                    Background = infoSepBrush,
                    Margin = new Thickness(0, 2, 0, 2),
                });
            }
        }

        AddInfoRow(_baseTap, "BWIKI 原值", false, false);
        AddInfoRow(_baseSrc, "出处", false, true);
        AddInfoRow(_baseOv, "当前覆盖", true, true);

        // ── 当前已修改的角色：底部状态条只报数量，完整名单放这里（多了自动换行），
        // 左侧标签与右侧名单之间加一条竖线区分区域。
        infoStack.Children.Add(new Border
        {
            Height = 1,
            Background = infoSepBrush,
            Margin = new Thickness(0, 2, 0, 2),
        });

        var modifiedRow = new Grid { Margin = new Thickness(0, 6, 0, 6) };
        modifiedRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(InfoLabelWidth) });
        modifiedRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var modifiedLabel = InfoLabel("当前已修改的角色");
        _modifiedNames.FontSize = 13;
        _modifiedNames.Foreground = infoBodyBrush;
        _modifiedNames.VerticalAlignment = VerticalAlignment.Center;
        _modifiedNames.TextWrapping = TextWrapping.Wrap;

        var modifiedBox = ValueBox(_modifiedNames);

        Grid.SetColumn(modifiedLabel, 0);
        Grid.SetColumn(modifiedBox, 1);
        modifiedRow.Children.Add(modifiedLabel);
        modifiedRow.Children.Add(modifiedBox);
        infoStack.Children.Add(modifiedRow);

        var infoCard = new Border
        {
            Background = CardBg,
            BorderBrush = CardBorder,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(9),
            Margin = new Thickness(0, 13, 0, 0),
            Padding = new Thickness(13, 4, 13, 4),
            Child = infoStack,
        };
        panel.Children.Add(infoCard);

        // ── 工具行：攻略/新角色单独占一行，避免和主操作挤到 WrapPanel 第二行。
        var toolRow = new WrapPanel
        {
            HorizontalAlignment = HorizontalAlignment.Left,
            Margin = new Thickness(0, 14, 0, 0),
        };
        toolRow.Children.Add(Push("查看角色攻略", (_, _) => OpenStrategyPage(), tint: Theme.TintMauve));
        toolRow.Children.Add(Push("添加新角色", (_, _) => AddNewCharacter(), tint: Theme.TintGreen));
        toolRow.Children.Add(Push("导出角色数据", (_, _) => ExportRoleData(), tint: Theme.TintPeach));
        toolRow.Children.Add(Push("导入角色数据", (_, _) => ImportRoleData(), tint: Theme.TintLavender));
        _deleteCharacterButton = Push("删除角色", (_, _) => DeleteNewCharacter(), danger: true);
        _deleteCharacterButton.Visibility = Visibility.Collapsed;
        toolRow.Children.Add(_deleteCharacterButton);
        panel.Children.Add(toolRow);

        // ── 按钮行（A 稿）：主操作在左、退路跟着、关闭垫底。
        // 「关闭」独占右边一列（幽灵按钮），和左边 WrapPanel 分开排 —— 并排放进 WrapPanel 时
        // 它会跟着队伍挤在中间，A 稿的"关闭永远靠右"就没了；而 0.7.36 那种"左 Grid + 右按钮"的
        // 两列写法一旦按钮总宽超窗宽，星型列被挤成 0，关闭会压在最后一颗上面。
        // 现在左边是 WrapPanel（挤不下自己换行，永不作废），右边一列 Auto 宽，两边各自安好。
        var actionRow = new Grid { Margin = new Thickness(0, 9, 0, 0) };
        actionRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        actionRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var actions = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
        actions.Children.Add(Push("保存并生效", (_, _) => Save(), primary: true));
        actions.Children.Add(Push("恢复默认", (_, _) => RevertSlot(), tint: Theme.TintYellow));
        actions.Children.Add(Push("回滚上次", (_, _) => UndoLast(), tint: Theme.TintSoft));

        // 「清空数值覆盖」已移除（用户 2026-10-18）：它一次抹掉**所有角色**的覆盖，
        // 而旁边那颗「恢复默认」只作用于当前这一档 —— 两颗按钮挨着放，误点代价差太远。
        // 引擎侧 ConfigWriter.WriteClearOverridesFile 保留（有测试覆盖），只是不再给 UI 入口。
        Grid.SetColumn(actions, 0);
        actionRow.Children.Add(actions);

        // 「关闭」与左边那排按钮之间留 24px（9px 时两个按钮组糊在一起，用户截图红框点名）
        var closeBtn = Push("关闭", (_, _) => Close(), 88, ghost: true);
        closeBtn.Margin = new Thickness(24, 0, 0, 0);
        closeBtn.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(closeBtn, 1);
        actionRow.Children.Add(closeBtn);

        panel.Children.Add(actionRow);

        _error.Margin = new Thickness(0, 8, 0, 0);
        _error.FontSize = 13;
        _error.Visibility = Visibility.Collapsed;
        panel.Children.Add(_error);

        // ── 底部状态条（A 稿）：通栏 Crust 深色条 + 顶部分隔线 + 12.5px 灰字。
        // 单独一行而不是内容流里的一段文字 —— A 稿的"状态"是贴在窗框底下的，长句也撑不乱内容区。
        var statusStrip = new Border
        {
            Background = Crust,
            BorderBrush = BarBottom,
            BorderThickness = new Thickness(0, 1, 0, 0),
            Padding = new Thickness(18, 10, 18, 10),
            Child = _status,
        };
        _status.FontSize = 13;
        // 状态条文字提亮：#7d869c 在 #191c27 上只有 4.7:1 且偏暗，用户反馈"保存后的提示不够明显"。
        // 换 #B9C0D4（约 8:1）—— 仍比正文 #E8EAF2 暗一档，不会抢标题，但一眼能读到。
        _status.Foreground = InfoDim;
        _status.Margin = new Thickness(0);

        // 内容 + 状态条两行的根 Grid：状态条 Auto 高贴在底边，内容吃剩下的
        var shell = new Grid();
        shell.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        shell.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Grid.SetRow(panel, 0);
        Grid.SetRow(statusStrip, 1);
        shell.Children.Add(panel);
        shell.Children.Add(statusStrip);

        Content = shell;
        Theme.AttachChrome(this);

        foreach (var key in _table.Characters.Values.SelectMany(v => v.Keys).Distinct().OrderBy(k => k, StringComparer.Ordinal))
        {
            _skill.Items.Add(key);
        }

        if (_skill.Items.Count > 0)
        {
            _skill.SelectedIndex = 0;
        }

        _who.Picked += name =>
        {
            _picked = name;
            Log.Info($"数值覆盖窗选中角色：{name}");
            FollowSkillOf(name);
            Reload();
        };
        _who.Cleared += term => ClearForNoSelection($"输入「{term}」筛出 {_who.MatchCount(term)} 个，点一个或按回车确认。");
        _skill.SelectionChanged += (_, _) =>
        {
            if (!_syncingSkill)
            {
                Reload();
            }
        };

        var preset = string.IsNullOrWhiteSpace(presetCharacter)
            ? null
            : CharacterNames.Display(CharacterNames.Resolve(presetCharacter!.Trim()));

        if (preset is not null)
        {
            _who.Select(preset);
        }

        Loaded += (_, _) =>
        {
            if (!_who.Attach())
            {
                Log.Warn("数值覆盖窗：没拿到下拉里的输入框，打字筛选不可用（只能点开列表选）");
                Say("注意：这台机器上打字筛选没挂上，请点下拉箭头从列表里选。");
            }

            Reload();
        };
    }

    /// <summary>
    /// 一格里的"输入框 + 那颗开关"。开关**拉满剩下的列宽**（不是按文字长短各占一块）——
    /// 不然「无冷却」三格窄、「已无持续时间」六格宽，两行的右边界就错开了，表看着就没对齐。
    /// </summary>
    private static Grid Duo(TextBox box, Button toggle)
    {
        var g = new Grid();
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        box.Margin = new Thickness(0, 0, 9, 0);
        toggle.Margin = new Thickness(0);
        toggle.MinWidth = 0;
        Grid.SetColumn(box, 0);
        Grid.SetColumn(toggle, 1);
        g.Children.Add(box);
        g.Children.Add(toggle);
        return g;
    }

    /// <summary>
    /// 把一张 Grid 套进边框。<b>WPF 的 Grid 没有运行时网格线</b>（<c>ShowGridLines</c> 只在设计器里画），
    /// 所以横竖线只能靠"每格自己画右边和下边 + 外面套一圈补左边和上边"。
    /// </summary>
    private static Border Boxed(Grid inner) => new()
    {
        // A 稿：整张表是一张圆角卡片，格子线 #363D54 和卡片描边同色，看起来就是一张完整的网格
        Background = new SolidColorBrush(Color.FromRgb(0x1E, 0x22, 0x30)),
        BorderBrush = Line,
        BorderThickness = new Thickness(1),
        CornerRadius = new CornerRadius(10),
        ClipToBounds = true,
        Child = inner,
    };

    /// <summary>
    /// 把控件直接摆进格子里，<b>不套边框</b>。
    /// 名字叫 <c>Place</c> 而不是重载 <c>Put</c>：0.7.36 第一版两个都叫 Put，
    /// 于是 <c>Put(table, Duo(...), 1, 1)</c> 四个实参静默绑到了这个"不画线"的版本 ——
    /// 点按那一行因此没有格子边框、没有内边距，和上下两行明显错开（用户一眼就看出来了）。
    /// </summary>
    private static void Place(Grid g, UIElement e, int col, int row)
    {
        Grid.SetColumn(e, col);
        Grid.SetRow(e, row);
        g.Children.Add(e);
    }

    /// <summary>表格的一格：右边和下边各一条 1px 辅助线（A 稿 #363D54），最后一列/最后一行不画（外圈那圈 Border 负责）。返回那个格子边框，好让调用方事后改它的底色。</summary>
    private static Border Put(Grid g, UIElement content, int col, int row, bool head = false, bool lastCol = false, bool lastRow = false)
    {
        var cell = new Border
        {
            // A 稿：每格右边 + 下边一条 #363D54 细线，横竖都成网格；表头格底 #2A2F44 亮一档
            BorderBrush = Line,
            BorderThickness = new Thickness(0, 0, lastCol ? 0 : 1, lastRow ? 0 : 1),
            Padding = new Thickness(12, head ? 10 : 9, 12, head ? 10 : 9),
            VerticalAlignment = VerticalAlignment.Stretch,
            Child = content,
        };

        if (head)
        {
            // A 稿表头条 #2a2f44，比窗口底亮一档、和正文行区分开
            cell.Background = HeadBg;
        }

        Place(g, cell, col, row);
        return cell;
    }

    private static TextBlock Head(string text, bool bold = false) => new()
    {
        Text = text,
        Foreground = Dim,
        FontSize = 13.5,
        FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
        VerticalAlignment = VerticalAlignment.Center,
        TextWrapping = TextWrapping.Wrap,
    };

    private static CheckBox Press() => new()
    {
        Content = "按下触发 DUR",
        Foreground = PanelText,
        FontSize = 13,
        VerticalAlignment = VerticalAlignment.Center,
    };

    /// <summary>
    /// 长按那一行的"出不出现、能不能填"。
    /// **0.7.38 起：BWIKI 没有长按档就整行藏起来**，点了「＋ 自己加长按档」才长出来 ——
    /// 以前是"永远显示两行、没数据就置灰"，用户 2026-10-17 看了真截图说「无长按E的角色这样显示很奇怪」。
    /// 藏的是**四个格子本身**（不是格子里的控件），Grid 那行是 Auto 高，格子全收起去行高才会塌成 0。
    /// </summary>
    private void SetHoldRow(bool shown, bool editable)
    {
        foreach (var cell in _holdCells)
        {
            cell.Visibility = shown ? Visibility.Visible : Visibility.Collapsed;
        }

        foreach (var part in _holdParts)
        {
            part.IsEnabled = editable;
        }
    }

    /// <summary>「无冷却 / 无持续时间」是个开关：点一下填「无」，再点一下清空。</summary>
    private Button ToggleNone(TextBox box, string label)
    {
        // 宽度按内容走（写死 90 时"已无持续时间"六个字会被右边裁掉，用户截图实锤）；
        // 高 34、字号 14 对齐 A 稿那颗圆角小钮（14 是 ToastProbe N2 的按钮字号下限）。
        var b = new Button
        {
            Content = label,
            MinWidth = 104,
            Height = 34,
            FontSize = 14,
            Padding = new Thickness(12, 0, 12, 0),
            VerticalAlignment = VerticalAlignment.Center,
        };

        b.Click += (_, _) =>
        {
            if (_noneOn.Remove(box))
            {
                // 恢复编辑：数值一直留在框里（没有值则是 0），不用再找回来。
                box.IsEnabled = true;
                box.Focus();
                box.CaretIndex = box.Text.Length;
            }
            else
            {
                // 置为「已无」：保留当前数值只置灰；没有值就显示 0，不再写「无」这个字。
                if (string.IsNullOrWhiteSpace(box.Text) || box.Text.Trim() == OverrideValues.None)
                {
                    box.Text = "0";
                }

                _noneOn.Add(box);
                box.IsEnabled = false;
            }

            SyncToggles();
            Say("改动尚未保存，点「保存并生效」才会应用。");
        };

        // 手打「无」也视作置为已无：框里统一显示 0，避免出现「无」这个字。
        box.TextChanged += (_, _) =>
        {
            if (box.Text.Trim() == OverrideValues.None)
            {
                _noneOn.Add(box);
                box.Text = "0";
                SyncToggles();
            }
        };

        _toggles.Add((box, b, label));
        return b;
    }

    /// <summary>输入框是不是「已无」：是则置灰不可编辑，只能点旁边的按钮恢复。</summary>
    private void SyncNoneState()
    {
        foreach (var (box, _, _) in _toggles)
        {
            var isHold = box == _cdHold || box == _durHold;

            // 没有值的栏位统一显示 0（不再显示「无」）。
            if (string.IsNullOrWhiteSpace(box.Text) || box.Text.Trim() == OverrideValues.None)
            {
                box.Text = "0";
            }

            box.IsEnabled = (!isHold || Skill() == "E") && !_noneOn.Contains(box);
        }
    }

    /// <summary>按钮字样跟着「已无」状态走 —— 刷新/换角色后不许出现框里是 12、按钮还写着无冷却。</summary>
    private void SyncToggles()
    {
        foreach (var (box, btn, label) in _toggles)
        {
            PaintToggle(_noneOn.Contains(box), btn, label);
        }

        SyncNoneState();
        SyncDurFrom();
        UpdatePressCd();
    }

    /// <summary>
    /// 「按下触发 DUR」只有在对应的 DUR 可编辑时才可勾选；DUR 被置为「已无」时自动取消勾选并置灰。
    /// </summary>
    private void SyncDurFrom()
    {
        // 没选到有数据的角色时，两格都不可用（ClearForNoSelection 会清空 _noneOn，光看它会把这里误开）。
        var hasEntry = _picked is not null
                       && _table.Characters.TryGetValue(CharacterNames.Resolve(_picked), out var skills)
                       && skills.ContainsKey(Skill());

        var tapOk = hasEntry && !_noneOn.Contains(_dur);
        _fromPress.IsEnabled = tapOk;

        if (!tapOk)
        {
            _fromPress.IsChecked = false;
        }

        var holdOk = hasEntry && Skill() == "E" && !_noneOn.Contains(_durHold);
        _fromPressHold.IsEnabled = holdOk;

        if (!holdOk)
        {
            _fromPressHold.IsChecked = false;
        }
    }

    private static void PaintToggle(bool on, Button btn, string label)
    {
        btn.Content = on ? "已" + label : label;

        if (on && Theme.Loaded)
        {
            // 「已经设为无」用**暗底 + 红字 + 红边**表达。
            // 上一版是亮粉底压深字，用户反馈"颜色太亮看不清字" —— 整块高亮在这种小开关上过头了。
            btn.Background = Mantle;
            btn.Foreground = Bad;
            btn.BorderBrush = Bad;
            btn.FontWeight = FontWeights.Bold;
            return;
        }

        // 没点亮（或主题没装上）：把本地值撤干净，让主题样式 / 系统默认去决定颜色
        btn.ClearValue(BackgroundProperty);
        btn.ClearValue(ForegroundProperty);
        btn.ClearValue(BorderBrushProperty);
        btn.ClearValue(FontWeightProperty);
    }

    /// <summary>
    /// 不只点列表、打完字直接按保存也要能工作：筛出来只有一个匹配时就当作他选了那个，
    /// 筛到多个或零个仍然拒绝 —— 宁可再点一下，也不替他猜改谁。
    /// </summary>
    private string? Pick()
    {
        var hit = _picked ?? _who.CommittedOrSoleMatch();

        if (hit is not null && _picked is null)
        {
            _picked = hit;
            _who.Select(hit);
        }

        return hit;
    }

    /// <summary>只有当前选中的是手动添加的角色时，才显示「删除当前新增角色」。</summary>
    private void UpdateDeleteButton()
    {
        if (_deleteCharacterButton is null)
        {
            return;
        }

        var picked = _who.Selected;
        var key = picked is null ? "" : CharacterNames.Resolve(picked);
        var manual = key.Length > 0
                     && _table.Characters.ContainsKey(key)
                     && !key.StartsWith("旅行者/", StringComparison.Ordinal)
                     && !CharacterElements.Map.ContainsKey(key);

        _deleteCharacterButton.Visibility = manual ? Visibility.Visible : Visibility.Collapsed;
    }

    private void ClearForNoSelection(string why)
    {
        UpdateDeleteButton();
        _noneOn.Clear();
        _cd.Text = "";
        _dur.Text = "";
        _cdHold.Text = "";
        _durHold.Text = "";
        _note.Text = "";

        _fromPress.IsChecked = false;
        _fromPress.IsEnabled = false;
        _fromPressHold.IsChecked = false;
        _pressCd.Visibility = Visibility.Collapsed;
        _pressCd.IsChecked = false;
        _pressCd.IsEnabled = false;
        SetHoldRow(false, false);
        _holdCaption.Text = "";
        _editing.Text = "";
        if (_editingBadge is not null)
        {
            _editingBadge.Visibility = Visibility.Collapsed;
        }
        _baseTap.Text = "";
        _baseSrc.Text = "";
        _baseOv.Text = "";
        Say(why);
        SyncToggles();
    }

    private void Reload()
    {
        Ui.SetHint(_error, "");
        UpdateDeleteButton();

        // 换角色/技能/重读后，已无状态由 Prefill 重新决定，不能沿用上一个上下文的标记。
        _noneOn.Clear();

        // 保存过之后人数可能就变了（E→Q 是加一个、Q→E 是减一个），这条得跟着刷新，不然勾上的数字是上一次的
        PaintScope();

        var name = _picked;
        var key = name is null ? "" : CharacterNames.Resolve(name);

        if (name is null || !_table.Characters.TryGetValue(key, out var skills))
        {
            ClearForNoSelection("先选一个数值表里有的角色（打字可筛，回车确认）。");
            return;
        }

        _fromPress.IsEnabled = true;
        var skill = Skill();

        // 这行必须说清"保存会不会改监听"：下拉就是那把开关，用户以为只是来改秒数、结果把监听的技能换了，
        // 事后只会觉得程序莫名其妙不听 E 了（0.7.40 最容易踩的一条）。
        var tracked = _table.SkillOf(key);
        _editing.Text = $"正在编辑：{name}　技能 {skill}"
                        + (tracked == skill ? $"（画面现在就记 {skill}）" : $"（现在画面记的是 {tracked}，点保存会改成只记 {skill}）");
        if (_editingBadge is not null)
        {
            _editingBadge.Visibility = Visibility.Visible;
        }

        var entry = skills.TryGetValue(skill, out var e) ? e : null;
        var tap = entry?.Tap;
        var hold = entry?.Hold;
        var ov = _table.Overrides.TryGetValue(key, out var slots) ? slots : null;

        // 「BWIKI 原值」只能从没套覆盖层的那份读，否则用户自己填的数会被说成 BWIKI 给的
        var raw = _original.Characters.TryGetValue(key, out var rawSkills)
            && rawSkills.TryGetValue(skill, out var rawEntry) ? rawEntry : null;

        Prefill(_cd, ov, $"{skill}/tap", "cd", tap?.Cd, raw?.Tap?.Cd);
        Prefill(_dur, ov, $"{skill}/tap", "dur", tap?.Dur, raw?.Tap?.Dur);

        // 两档各勾各的：表里这个标记本来就分档存（水主/琳妮特挂在 E/hold 上）
        _fromPress.IsChecked = tap?.DurFrom == "press";
        _fromPressHold.IsChecked = hold?.DurFrom == "press";
        _note.Text = ov?.TryGetValue($"{skill}/tap", out var t) == true ? t.Note ?? "" : "";

        ShowHold(hold, entry, raw, skill, ov);
        UpdatePressCd();

        SyncToggles();

        var rawTap = raw?.Tap;
        var rawHold = raw?.Hold;

        _baseTap.Text = $"点按 CD={Show(rawTap?.Cd)}　DUR={Show(rawTap?.Dur)}　·　长按 CD={Show(rawHold?.Cd)}　DUR={Show(rawHold?.Dur)}";
        _baseSrc.Text = rawTap?.Source ?? rawHold?.Source ?? "无";

        var bits = new List<string>();

        DiffInto(bits, "点按", ov?.TryGetValue($"{skill}/tap", out var ovTap) == true ? ovTap : null, rawTap);
        DiffInto(bits, "长按", ov?.TryGetValue($"{skill}/hold", out var ovHold) == true ? ovHold : null, rawHold);

        _baseOv.Text = bits.Count == 0 ? "这一档没有任何覆盖，画面用的就是 BWIKI 原值。" : string.Join("　·　", bits);
        _baseOv.Foreground = bits.Count == 0 ? Dim : Warn;

        var modified = CharacterNames.SortedByPinyin(_table.Overrides.Keys.Select(CharacterNames.Display)).ToList();
        _modifiedNames.Text = modified.Count == 0 ? "无" : string.Join("、", modified);
        _modifiedNames.Foreground = modified.Count == 0 ? InfoDim : InfoBody;

        // 底部状态条默认留空：只有保存/出错/筛选等操作才写内容（用户 2026-10-19 要求）。
        _status.Text = "";
    }

    /// <summary>把"这条被改成了什么"写成一句人话，放进「当前覆盖」那一格。</summary>
    private static void DiffInto(List<string> bits, string label, SkillOverride? o, SkillVariant? rawV)
    {
        if (o is null)
        {
            return;
        }

        if (o.Cd is not null)
        {
            bits.Add($"{label} CD {Show(rawV?.Cd)} → {ShowOverride(o.Cd)}");
        }

        if (o.Dur is not null)
        {
            bits.Add($"{label} DUR {Show(rawV?.Dur)} → {ShowOverride(o.Dur)}");
        }

        if (o.DurFrom is not null)
        {
            bits.Add($"{label} 蓝条 {(o.DurFrom == "press" ? "按下就触发" : "松手才触发")}");
        }
    }

    /// <summary>
    /// E 档的点按/长按两行**永远显示**：没有长按数据的角色，长按两格显示 0 并处于「已无」；
    /// 点掉按钮就能填数加档，两格都置为「已无」再保存就收回。
    /// </summary>
    private void ShowHold(SkillVariant? hold, SkillEntry? entry, SkillEntry? raw, string skill, IReadOnlyDictionary<string, SkillOverride>? ov)
    {
        Prefill(_cdHold, ov, $"{skill}/hold", "cd", hold?.Cd, raw?.Hold?.Cd);
        Prefill(_durHold, ov, $"{skill}/hold", "dur", hold?.Dur, raw?.Hold?.Dur);

        if (skill != "E")
        {
            SetHoldRow(false, false);
            _holdCaption.Text = "";
            return;
        }

        SetHoldRow(true, true);

        var rawHold = raw?.Hold;
        var userAdded = rawHold is null && hold is not null;

        _holdCaption.Text = rawHold is not null
            ? "BWIKI 有独立的长按数值"
            : userAdded
                ? "这一档是你自己加的；两格都点成「已无…」再保存就收回"
                : entry?.NoHold == true
                    ? HasHoldInput(_picked)
                        ? "没有独立长按数值；长按有瞄准/蓄力动作，红条默认等松手"
                        : "该角色没有长按；要加就点掉两格的「已无…」再填（保持已无 = 不加）"
                    : "BWIKI 没给长按单独数值；要单独填就点掉两格的「已无…」再改";
    }

    /// <summary>这个角色在不在「长按有独立动作」名单里（配置可覆盖，出厂见 HoldInput）。</summary>
    private bool HasHoldInput(string? character)
        => character is not null
           && HoldInput.Resolve(_table.Settings.HoldInputCharacters).Contains(CharacterNames.Resolve(character));

    /// <summary>
    /// 「按下触发 CD」的可用性：长按 CD/DUR 都处于「已无」时才可勾选；只要长按有一项可编辑，
    /// 这一档就按长按处理，红条等松手（复选框置灰且不勾）。
    /// </summary>
    private void UpdatePressCd()
    {
        if (_picked is null || Skill() != "E")
        {
            _pressCd.Visibility = Visibility.Collapsed;
            _pressCd.IsEnabled = false;
            return;
        }

        _pressCd.Visibility = Visibility.Visible;
        var holdNone = _noneOn.Contains(_cdHold) && _noneOn.Contains(_durHold);

        _pressCd.IsEnabled = holdNone;
        _pressCd.IsChecked = holdNone
            && !HoldInput.Resolve(_table.Settings.HoldInputCharacters).Contains(CharacterNames.Resolve(_picked));
    }

    private string Skill() => (_skill.SelectedItem as string) ?? "E";

    /// <summary>表里当前记 Q 的人有几个。数的是<b>筛完还能选到</b>的那批，所以和下拉里的条数一定对得上。</summary>
    private int BurstCount() => _who.Names.Count(n => _table.SkillOf(n) == "Q");

    /// <summary>勾选框文案（人数不再挂在后面：用户 2026-10-19 指定固定说明）。</summary>
    private void PaintScope() => _onlyBurst.Content = "仅展示当前监听 Q 技能的角色";

    /// <summary>勾选框那一层范围筛：只留挑过「记 Q」的人。打字筛照旧叠在上面，两者是并且。</summary>
    private void OnScopeToggled()
    {
        var only = _onlyBurst.IsChecked == true;
        _who.SetScope(only ? n => _table.SkillOf(n) == "Q" : null);

        if (only && BurstCount() == 0)
        {
            // 筛完是空的：不说一句，用户只会以为这个勾坏了
            Say("还没有人监听 Q：在「监听技能」里选 Q、点「保存并生效」，他就会出现在这个筛选里。");
        }
        else if (only && (_who.Selected is null || _table.SkillOf(_who.Selected) != "Q"))
        {
            // 0.7.43 用户截图实锤：选着「沃雅妮莎」（E 的人）时勾「只看记 Q 的」，WPF 会把滤出视野的
            // 选中项清空 → 四个格子 + 出处全空，像程序坏了。范围筛本意是"把列表筛窄"
            // （NameCombo.SetScope 的注释写明了不动已选中的名字），所以这里补上：
            // 当前这个人不在范围内，就自动跳到范围内第一个记 Q 的人，他的数字直接可编辑。
            var first = _who.Names.FirstOrDefault(n => _table.SkillOf(n) == "Q");

            if (first is not null)
            {
                _who.Select(first);
            }
        }

        Log.Info($"数值覆盖窗角色范围筛：{(only ? "仅展示当前监听 Q 技能的角色" : "全部角色")}（当前监听 Q 的 {BurstCount()} 个）");
        PaintScope();
    }

    /// <summary>
    /// 换角色时把「技能」下拉**跟到这个人上次存的那一档**（用户 2026-10-17：阿罗夏存过 Q，选中他就直接展示 Q 那一页）。
    /// 只在"新选了一个角色"那一刻跟一次：他在窗里手动切回 E 只是想看 E 的数，不该被顶回去。
    /// 表里根本没有那一档就留在原处并记一条日志 —— 硬切过去只会看到四个空格子，像程序坏了。
    /// </summary>
    private void FollowSkillOf(string name)
    {
        var want = _table.SkillOf(name);
        var at = _skill.Items.IndexOf(want);
        var has = _table.Characters.TryGetValue(CharacterNames.Resolve(name), out var skills) && skills.ContainsKey(want);

        if (at < 0 || !has)
        {
            if (want != "E")
            {
                Log.Warn($"{name} 记的是 {want}，但数值表里 {want} 没有条目：技能下拉不动，先补 {want} 的数值才能改它");
            }

            return;
        }

        if (_skill.SelectedIndex == at)
        {
            return;
        }

        _syncingSkill = true;

        try
        {
            _skill.SelectedIndex = at;
        }
        finally
        {
            _syncingSkill = false;
        }
    }

    /// <summary>
    /// 框里显示什么：有覆盖用覆盖值；没覆盖回落到 BWIKI 原值。
    /// 处于「已无」时显示 <paramref name="fallback"/>（BWIKI 原值）而不是 0 —— 这样保存过「无」再打开，
    /// 框里仍能看到原来那个数（例如 12），点按钮恢复编辑时不会变成 0。两边都没有值才显示 0。
    /// </summary>
    private void Prefill(TextBox box, IReadOnlyDictionary<string, SkillOverride>? ov, string slot, string field,
        double? effective, double? fallback)
    {
        string? overridden = null;
        SkillOverride? o = null;

        if (ov is not null && ov.TryGetValue(slot, out var found))
        {
            o = found;
            overridden = field == "cd" ? o.Cd : o.Dur;
        }

        var over = OverrideValues.Normalize(overridden);
        var lastText = field == "cd" ? o?.CdLast : o?.DurLast;

        if (over == OverrideValues.None)
        {
            _noneOn.Add(box);
            box.Text = !string.IsNullOrWhiteSpace(lastText)
                ? lastText.Trim()
                : fallback is { } shown ? OverrideValues.Format(shown) : "0";
            return;
        }

        if (over.Length > 0)
        {
            _noneOn.Remove(box);
            box.Text = over;
            return;
        }

        if (effective is { } value)
        {
            _noneOn.Remove(box);
            box.Text = OverrideValues.Format(value);
            return;
        }

        _noneOn.Add(box);
        box.Text = !string.IsNullOrWhiteSpace(lastText)
            ? lastText.Trim()
            : fallback is { } original ? OverrideValues.Format(original) : "0";
    }

    private static string Show(double? v) => v?.ToString("0.##", CultureInfo.InvariantCulture) ?? "0";

    /// <summary>覆盖值里的「无」也用 0 显示：界面不再出现「无」这个字。</summary>
    private static string ShowOverride(string? v)
        => string.IsNullOrWhiteSpace(v) ? "" : OverrideValues.Normalize(v) == OverrideValues.None ? "0" : v;

    private static bool NonZero(string? text)
        => double.TryParse(text, NumberStyles.Any, CultureInfo.InvariantCulture, out var value) && value != 0;

    private void Save()
    {
        Ui.SetHint(_error, "");

        // 导入的数据还在内存里没写盘：这颗按钮先把整份导入数据落盘（先留 .bak 再原子替换），
        // 落盘前磁盘上的旧配置原样不动，「恢复默认 / 回滚上次」都还能回到上一次正常状态。
        // 若用户导入后还顺手在窗里选了某个角色并改了数值，落盘后继续往下把当前框里的改动一并保存，不吞掉他的编辑。
        var importedSaved = false;

        if (_importPending)
        {
            var snap = ConfigWriter.WriteRoleSnapshotFile(_configPath, _table);

            if (!snap.Ok)
            {
                Ui.SetHint(_error, snap.Error ?? "导入数据写入失败");
                return;
            }

            _importPending = false;
            importedSaved = true;
            Log.Info("导入的角色数据已整份保存并生效");

            if (_picked is null && _who.CommittedOrSoleMatch() is null)
            {
                Reread();
                Changed?.Invoke();
                Say("已把导入的角色数据保存并生效。", warn: true);
                return;
            }
        }

        // 先把**用户真正输入的样子**记下来：下面 `Reread()` 会把框重填成保存后的值，
        // 日志里再读 _cd.Text 就只剩"结果"，分不清"输入没进框"和"进了但被判成没改"
        // （2026-10-18 排查"改成 116 保存后回到 16"时就被这行日志误导过一次）。
        var typedCd = OverrideValues.Normalize(_cd.Text);
        var typedDur = OverrideValues.Normalize(_dur.Text);

        var name = Pick();
        var key = name is null ? "" : CharacterNames.Resolve(name);

        if (name is null || !_table.Characters.TryGetValue(key, out var skills))
        {
            Ui.SetHint(_error, "先把角色选出来（下拉里点一个，或输入后按回车），不然不知道要改谁。");
            return;
        }

        if (!skills.TryGetValue(Skill(), out var entry))
        {
            Ui.SetHint(_error, $"{name} 的数值表里没有 {Skill()} 这一档：先切到「技能」下拉里他有的那一档，或者去跑取数脚本补 {Skill()}。");
            return;
        }

        // 防呆三件事：① 先归一化（全角数字、全角小数点、夹的空格都吃得下）；② 空着不许保存；
        // ③ 既不是数字也不是「无」就当场报错并说明该填什么，绝不带着脏值往下写盘。
        var boxes = new List<(string Label, TextBox Box)> { ("点按 CD", _cd), ("点按 DUR（持续时间）", _dur) };

        // 长按行在 E 档始终显示；两格可能各自是「无」，不能再用某一个框的 IsEnabled 判断要不要校验。
        if (Skill() == "E")
        {
            boxes.Add(("长按 CD", _cdHold));
            boxes.Add(("长按 DUR（持续时间）", _durHold));
        }

        foreach (var (label, box) in boxes)
        {
            var text = OverrideValues.Normalize(box.Text);
            box.Text = text;

            if (text.Length == 0)
            {
                Ui.SetHint(_error, $"{label} 是空的，不保存：填秒数（支持 1.2 这种小数），或点旁边的「无冷却 / 无持续时间」表示这条不要。");
                return;
            }

            if (text != OverrideValues.None && !OverrideValues.LooksNumeric(text))
            {
                Ui.SetHint(_error, $"{label} 写成「{text}」不行：只收数字（支持 1.2 这种小数）或「无」。");
                return;
            }
        }

        var note = _note.Text.Trim();
        var skill = Skill();
        var wrote = 0;
        var removedHold = false;

        // E 档两行永远显示：没有 BWIKI 长按数据的角色，两格都「无」= 不加长按。
        // 如果之前加过（覆盖层里有 E/hold），保存时在这里收回 —— 不需要再点「收回」按钮。
        var rawHold = _original.Characters.TryGetValue(key, out var rawSkills)
                      && rawSkills.TryGetValue(skill, out var rawEntry) ? rawEntry.Hold : null;
        var holdNone = _noneOn.Contains(_cdHold) && _noneOn.Contains(_durHold);

        // 两格都置为「已无」时，如果框里还留着用户填过的非零数值（例如长按 CD 的 11），
        // 不能把整条 hold 覆盖删掉，否则重开/恢复只剩 0。保留一条 "无 + cdLast/durLast" 的条目。
        var holdLastCd = _noneOn.Contains(_cdHold) ? OverrideValues.Normalize(_cdHold.Text) : null;
        var holdLastDur = _noneOn.Contains(_durHold) ? OverrideValues.Normalize(_durHold.Text) : null;
        var keepHoldLast = holdNone && (NonZero(holdLastCd) || NonZero(holdLastDur));

        if (skill == "E" && rawHold is null && holdNone && entry.Hold is not null && !keepHoldLast)
        {
            Ui.SetHint(_error, "");
            RemoveSlot(key, $"{skill}/hold");

            if (_error.Text.Length > 0)
            {
                return;
            }

            removedHold = true;
            Log.Info($"已收回 {key} {skill}/hold（两格都是无，保存时写盘）");
        }

        foreach (var (slot, variant) in new[] { ($"{skill}/tap", entry.Tap), ($"{skill}/hold", entry.Hold) })
        {
            var tap = slot.EndsWith("tap");

            if (!tap && skill != "E")
            {
                continue;
            }

            if (!tap && rawHold is null && holdNone && !keepHoldLast)
            {
                continue;
            }

            var cd = tap ? _cd : _cdHold;
            var dur = tap ? _dur : _durHold;
            var newCd = Diff(cd, variant?.Cd);
            var newDur = Diff(dur, variant?.Dur);
            var wasPress = variant?.DurFrom == "press";
            var wantPress = (tap ? _fromPress : _fromPressHold).IsChecked == true;
            var newFrom = wantPress != wasPress ? (wantPress ? "press" : "release") : null;

            if (newCd is null && newDur is null && newFrom is null && note.Length == 0)
            {
                // 这一档**没有任何改动** ⇒ 什么都不做。
                //
                // 这里原来有一句"顺手删掉已有覆盖"，是个陷阱（2026-10-18 用户实测）：
                // 他点了「回滚上次」，框里显示的就是已有的覆盖值（CD=116），他直接点保存 ——
                // `Diff` 把 116 和"当前生效值 116"判成没改，于是走进这个分支，
                // 把 116 那条覆盖删掉，界面跳回 BWIKI 原值 16。用户的感受就是"改了却存不住"。
                //
                // **"没改"必须理解成"别动"，绝不能理解成"删掉"。** 要回默认请点「恢复默认」，
                // 那是显式操作、按钮名字也写得明明白白。
                continue;
            }

            // 设成「无」时把框里最后显示的数字一起写进 cdLast/durLast，
            // 否则保存后再打开只能退回 BWIKI 原值，用户自己改的 11 会丢。
            var lastCd = tap
                ? (_noneOn.Contains(_cd) ? OverrideValues.Normalize(_cd.Text) : null)
                : (_noneOn.Contains(_cdHold) ? OverrideValues.Normalize(_cdHold.Text) : null);
            var lastDur = tap
                ? (_noneOn.Contains(_dur) ? OverrideValues.Normalize(_dur.Text) : null)
                : (_noneOn.Contains(_durHold) ? OverrideValues.Normalize(_durHold.Text) : null);

            var r = ConfigWriter.WriteOverrideFile(_configPath, key, slot, newCd, newDur, newFrom, note, lastCd, lastDur);

            if (!r.Ok)
            {
                Ui.SetHint(_error, r.Error ?? "写入失败");
                return;
            }

            wrote++;
        }

        // 「这个人跟 E 还是 Q」也归这颗按钮：下拉里挑了 Q 并保存 = 以后只记元素爆发（按 E 不放条）。
        // 只在真的变了时写盘：每保存一次就重刷一遍文件会把 .bak 顶掉，还什么都没改。
        var was = _table.SkillOf(key);
        var switched = removedHold ? $"　{name} 收回长按档" : "";

        if (was != skill)
        {
            var t = ConfigWriter.WriteTrackSkillFile(_configPath, key, skill);

            if (!t.Ok)
            {
                Ui.SetHint(_error, t.Error ?? "技能选择写入失败");
                return;
            }

            switched = $"　{name} 改为只记 {skill}（按 {(skill == "Q" ? "E" : "Q")} 不放条）";
            Log.Info($"改记录技能：{key} {was} → {skill}");

            // 之前是记 Q 的角色改成 E 后就不再属于「仅监听 Q」的筛选范围；继续勾着会把刚改的人
            // 从列表里筛掉（看起来像保存后角色消失）。这里自动取消勾选，回到全部角色。
            if (was == "Q" && skill != "Q" && _onlyBurst.IsChecked == true)
            {
                _onlyBurst.IsChecked = false;
                OnScopeToggled();
                Log.Info("角色改为只记 E，自动取消「仅展示当前监听 Q 技能的角色」筛选");
            }
        }

        // 「按下触发 CD」只在长按两格都是「无」时可用（有长按数据时置灰，不该写这个偏好）。
        if (_pressCd.Visibility == Visibility.Visible && _pressCd.IsEnabled)
        {
            var holdInputNow = _pressCd.IsChecked != true;
            var configured = HoldInput.Resolve(_table.Settings.HoldInputCharacters);

            if (holdInputNow != configured.Contains(key))
            {
                var h = ConfigWriter.WriteHoldInputFile(_configPath, key, holdInputNow);

                if (!h.Ok)
                {
                    Ui.SetHint(_error, h.Error ?? "CD 起算方式写入失败");
                    return;
                }

                switched += $"　{name} 的 CD 改为{(holdInputNow ? "松手" : "按下")}起算";
                Log.Info($"CD 起算方式：{key} -> {(holdInputNow ? "松手" : "按下")}");
            }
        }

        Reread();
        Changed?.Invoke();
        Log.Info($"数值覆盖已保存：{key} {skill} 改了 {wrote} 档；"
            + $"输入 CD=[{typedCd}] DUR=[{typedDur}] 蓝条={(_fromPress.IsChecked == true ? "按下触发" : "松手触发")}"
            + $"，保存后框里 CD=[{_cd.Text}] DUR=[{_dur.Text}]");
        // 文案要能回答"那我填的这个值到底算不算数"（2026-10-18 用户看到"没有需要改的项"以为没保存）：
        // wrote==0 不代表失败，而是"框里这个值已经是当前生效值"，把生效值念出来他就能对上。
        Say(importedSaved && wrote == 0 && switched.Length == 0
            ? "已把导入的角色数据保存并生效。"
            : wrote == 0 && switched.Length == 0
                ? $"当前生效值就是 CD={_cd.Text} / DUR={_dur.Text}，这一档已经是这个数，文件不用改。"
                : $"已保存并重载，画面立刻生效。（{name} {skill}）{switched}", warn: true);
    }

    /// <summary>填回原值＝不覆盖这一项；处于「已无」的框一律按配置里的「无」写。</summary>
    private string? Diff(TextBox box, double? original)
    {
        var text = _noneOn.Contains(box) ? OverrideValues.None : box.Text.Trim();
        return text.Length == 0 || text == OverrideValues.Format(original) ? null : text;
    }

    private void RemoveSlot(string key, string slot)
    {
        var r = ConfigWriter.WriteRemoveOverrideFile(_configPath, key, slot);

        if (!r.Ok)
        {
            Ui.SetHint(_error, r.Error ?? "删除失败");
        }
    }

    /// <summary>
    /// 导入数据尚在内存中未落盘时，先把它写进文件（留 .bak），保证接下来的单角色增删/恢复默认不会把刚导入的表冲掉。
    /// </summary>
    private bool FlushPendingImport()
    {
        if (!_importPending)
        {
            return true;
        }

        var snap = ConfigWriter.WriteRoleSnapshotFile(_configPath, _table);

        if (!snap.Ok)
        {
            Ui.SetHint(_error, snap.Error ?? "导入数据写入失败");
            return false;
        }

        _importPending = false;
        Log.Info("导入的角色数据在后续操作前已先落盘");
        return true;
    }

    private void RevertSlot()
    {
        Ui.SetHint(_error, "");

        var picked = Pick();

        if (picked is null)
        {
            Ui.SetHint(_error, "先把角色选出来，不然不知道要恢复谁。");
            return;
        }

        if (!FlushPendingImport())
        {
            return;
        }

        var key = CharacterNames.Resolve(picked);
        var skill = Skill();

        foreach (var slot in new[] { $"{skill}/tap", $"{skill}/hold" })
        {
            RemoveSlot(key, slot);

            if (_error.Text.Length > 0)
            {
                return;
            }
        }

        Reread();
        Changed?.Invoke();
        Log.Info($"已清掉 {key} {skill} 的覆盖，回到 BWIKI 原值");
        Say("该档已回到 BWIKI 原值。");
    }

    private void UndoLast()
    {
        Ui.SetHint(_error, "");

        // 导入还在内存里没写过盘时，「回滚上次」就是放弃这次内存导入、重新读回磁盘上的原配置。
        if (_importPending)
        {
            _importPending = false;
            Reread();
            _who.ReplaceNames(_table.Characters.Keys.Select(CharacterNames.Display));
            Log.Info("已放弃未保存的导入数据，回到导入前的配置");
            Say("已撤回刚才导入的数据，恢复为未导入前的配置。");
            return;
        }

        var r = ConfigWriter.RestoreBackup(_configPath);

        if (!r.Ok)
        {
            Ui.SetHint(_error, r.Error);
            return;
        }

        Reread();
        _who.ReplaceNames(_table.Characters.Keys.Select(CharacterNames.Display));
        Changed?.Invoke();
        Log.Info("已用 characters.json.bak 回滚到上一次保存之前");
        Say("已回到上一次保存之前的状态。");
    }

    private void Reread()
    {
        try
        {
            _table = ConfigLoader.Load(_configPath).Config;
            _original = ConfigLoader.LoadOriginal(_configPath);
        }
        catch (ConfigException e)
        {
            Ui.SetHint(_error, "重载配置文件失败：" + e.Message);
        }

        Reload();
    }

    /// <summary>备份目录：软件根目录下的 backup 文件夹（和 characters.json 同级）。</summary>
    private string BackupDir()
    {
        var root = Path.GetDirectoryName(_configPath) ?? AppContext.BaseDirectory;
        return Path.Combine(root, "backup");
    }

    /// <summary>导出当前角色数据：整份配置快照写到 backup 文件夹，文件名带时间戳，不覆盖旧备份。</summary>
    private void ExportRoleData()
    {
        Ui.SetHint(_error, "");

        try
        {
            var dir = BackupDir();
            Directory.CreateDirectory(dir);

            var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss");
            var file = Path.Combine(dir, $"角色备份-{stamp}.json");

            // 同一秒连点两下会撞名，加 -2 / -3 后缀继续。
            for (var n = 2; File.Exists(file); n++)
            {
                file = Path.Combine(dir, $"角色备份-{stamp}-{n}.json");
            }

            File.WriteAllText(file, ConfigWriter.ExportSnapshotJson(_table));
            Log.Info($"角色数据已导出：{file}（{_table.Characters.Count} 个角色）");
            Say($"已导出到 backup 文件夹：{Path.GetFileName(file)}");
        }
        catch (Exception e)
        {
            Ui.SetHint(_error, "导出失败：" + e.Message);
        }
    }

    /// <summary>
    /// 选一份备份文件导入：先解析 + 结构校验，通过后只替换内存里的配置，不写盘；
    /// 点「保存并生效」才落盘。校验不过整次放弃，磁盘上的现有配置一个字不动。
    /// </summary>
    private void ImportRoleData()
    {
        Ui.SetHint(_error, "");

        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "选择要导入的角色数据备份",
            Filter = "JSON 配置文件 (*.json)|*.json",
            CheckFileExists = true,
            CheckPathExists = true,
        };

        var dir = BackupDir();

        if (Directory.Exists(dir))
        {
            dialog.InitialDirectory = dir;
        }

        if (dialog.ShowDialog(this) != true)
        {
            return;
        }

        string importedJson;

        try
        {
            importedJson = File.ReadAllText(dialog.FileName);
        }
        catch (Exception e)
        {
            Ui.SetHint(_error, "读取备份文件失败：" + e.Message);
            return;
        }

        RootConfig imported;

        try
        {
            imported = ConfigLoader.ParseText(importedJson);
        }
        catch (ConfigException e)
        {
            Ui.SetHint(_error, "文件不正规，已放弃导入：" + e.Message);
            return;
        }

        var validated = ConfigLoader.Validate(imported);

        if (validated.Config.Characters.Count == 0)
        {
            Ui.SetHint(_error, "这份备份里 characters 表是空的，不像正常的角色数据文件，已放弃导入。");
            return;
        }

        // 「BWIKI 原值」那份也要跟着换：从同一份文本再解析一份、清掉覆盖层，避免把导入的覆盖值说成原值。
        RootConfig originalImport;

        try
        {
            originalImport = ConfigLoader.ParseText(importedJson);
            originalImport.Overrides.Clear();
            originalImport.BuildSlots();
        }
        catch (ConfigException e)
        {
            Ui.SetHint(_error, "文件不正规，已放弃导入：" + e.Message);
            return;
        }

        _table = validated.Config;
        _original = originalImport;

        _who.ReplaceNames(_table.Characters.Keys.Select(CharacterNames.Display));

        // 导入后名单变了，「仅展示记 Q」的筛选可能指不到人，回到全部角色。
        if (_onlyBurst.IsChecked == true)
        {
            _onlyBurst.IsChecked = false;
            OnScopeToggled();
        }

        Reload();
        _importPending = true;

        Log.Info($"角色数据从 {dialog.FileName} 导入内存（未写盘）：{_table.Characters.Count} 个角色，{validated.Warnings.Count} 条提示");
        Say($"已导入 {_table.Characters.Count} 个角色（{validated.Warnings.Count} 条提示）。数据只在内存里，点「保存并生效」才写盘；恢复默认 / 回滚上次仍可用。", warn: true);
    }

    /// <summary>
    /// 往底部状态条喊一句话。默认亮灰（#B9C0D4，13px）；
    /// <paramref name="warn"/> = 保存结果专用橙黄（#F0C86A）—— 用户 2026-10-18 要求跟「显示设置」那句
    /// 提示一个色，"点过保存"要一眼能扫到。其余消息走默认色，不会满条黄。
    /// </summary>
    private void Say(string text, bool warn = false)
    {
        _status.Text = text;
        _status.Foreground = warn ? Warn : InfoDim;
    }

    /// <summary>当前角色在 BWIKI 有独立的「角色/攻略」页；主角统一开旅行者页。</summary>
    private void OpenStrategyPage()
    {
        var name = _picked;

        if (string.IsNullOrWhiteSpace(name))
        {
            Say("先在「角色」里选一个人，再打开攻略。", warn: true);
            return;
        }

        var page = name is "水主" or "火主" or "风主" or "雷主" or "草主" or "岩主" or "冰主"
            ? "旅行者"
            : name;
        var url = $"https://wiki.biligame.com/ys/{Uri.EscapeDataString(page)}/{Uri.EscapeDataString("攻略")}";

        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = url,
                UseShellExecute = true,
            });
            Say($"已打开「{name}」的 BWIKI 攻略页");
        }
        catch (Exception e)
        {
            Say("打开攻略页失败：" + e.Message, warn: true);
        }
    }

    private static bool IsTravelerInput(string input)
    {
        var key = CharacterNames.Resolve(input.Trim());
        return key is "旅行者" or "主角" || key.StartsWith("旅行者/", StringComparison.Ordinal);
    }

    /// <summary>
    /// 新角色先写进 characters 表占位（E/Q 空表），再选中它让用户填覆盖值。
    /// 不碰 BWIKI 已有的数值；已存在则只选中，不重复写。
    /// </summary>
    private void AddNewCharacter()
    {
        var dialog = new Window
        {
            Title = "添加新角色",
            Width = 380,
            SizeToContent = SizeToContent.Height,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Owner = this,
            ResizeMode = ResizeMode.NoResize,
            ShowInTaskbar = false,
            Topmost = true,
        };
        Theme.Paint(dialog);

        var panel = new StackPanel { Margin = new Thickness(20, 18, 20, 18) };
        panel.Children.Add(Note(Text, "角色名（普通角色填名字；主角可留空并选元素）"));

        var box = Field();
        box.Width = double.NaN;
        box.MinWidth = 260;
        box.TextAlignment = TextAlignment.Left;
        box.FontSize = 14;
        box.Margin = new Thickness(0, 10, 0, 4);
        panel.Children.Add(box);

        panel.Children.Add(Note(Text, "元素（所有角色都可选；双风共鸣按它统计；不知道可留“未选”）"));

        var element = new ComboBox
        {
            ItemsSource = new[] { "未选" }.Concat(CharacterNames.TravelerElements).ToList(),
            SelectedIndex = 0,
            FontSize = 14,
            MinHeight = 34,
            Margin = new Thickness(0, 8, 0, 0),
        };
        panel.Children.Add(element);

        var error = Note(Bad);
        error.Margin = new Thickness(0, 8, 0, 0);
        panel.Children.Add(error);

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 14, 0, 0),
        };

        var add = Push("添加", (_, _) =>
        {
            var input = box.Text.Trim();
            var chosen = element.SelectedItem as string;
            var chosenElement = chosen is null or "未选" ? "" : chosen;

            if (input.Length == 0 && chosenElement.Length == 0)
            {
                error.Text = "角色名不能为空；主角也可以留空并选元素。";
                box.Focus();
                return;
            }

            var resolved = CharacterNames.Resolve(input);

            if (IsTravelerInput(input) && chosenElement.Length == 0 && (resolved is "旅行者" or "主角"))
            {
                error.Text = "主角要选元素（风/岩/雷/草/水/火/冰），否则取不到数值。";
                element.Focus();
                return;
            }

            dialog.DialogResult = true;
        }, 80, primary: true);
        add.IsDefault = true;

        var cancel = Push("取消", (_, _) => dialog.DialogResult = false, 70, ghost: true);
        cancel.IsCancel = true;

        buttons.Children.Add(add);
        buttons.Children.Add(cancel);
        panel.Children.Add(buttons);
        dialog.Content = panel;
        Theme.AttachChrome(dialog);
        dialog.Loaded += (_, _) => box.Focus();

        if (dialog.ShowDialog() != true)
        {
            return;
        }

        var chosen = element.SelectedItem as string;
        var chosenElement = chosen is null or "未选" ? "" : chosen;
        var input = box.Text.Trim();
        var name = chosenElement.Length > 0 && (input.Length == 0 || IsTravelerInput(input))
            ? $"旅行者/{chosenElement}"
            : CharacterNames.Resolve(input);

        if (name is "旅行者" or "主角")
        {
            Say("主角要选元素（风/岩/雷/草/水/火/冰）。", warn: true);
            return;
        }

        if (name.Length == 0)
        {
            Say("角色名不能为空。", warn: true);
            return;
        }

        var display = CharacterNames.Display(name);

        if (!FlushPendingImport())
        {
            return;
        }

        _who.ReplaceNames(_table.Characters.Keys.Select(CharacterNames.Display));

        if (_table.Characters.ContainsKey(name))
        {
            // 已经存在的自建角色可以补/改元素；已知角色以静态表为准，不覆盖。
            if (chosenElement.Length > 0
                && !name.StartsWith("旅行者/", StringComparison.Ordinal)
                && CharacterElements.Of(name).Length == 0)
            {
                var update = ConfigWriter.WriteAddCharacterFile(_configPath, name, chosenElement);

                if (update.Ok)
                {
                    _table = ConfigLoader.Load(_configPath).Config;
                    _original = ConfigLoader.LoadOriginal(_configPath);
                    _who.ReplaceNames(_table.Characters.Keys.Select(CharacterNames.Display));
                    _who.Select(display);
                    Reload();
                    Changed?.Invoke();
                    Say($"已给「{display}」补上元素 {chosenElement}。");
                    return;
                }
            }

            _who.Select(display);
            Reload();
            Say($"「{display}」已经在表里了，直接选中。");
            return;
        }

        var result = ConfigWriter.WriteAddCharacterFile(_configPath, name, chosenElement);

        if (!result.Ok)
        {
            Say("添加角色失败：" + result.Error, warn: true);
            return;
        }

        _table = ConfigLoader.Load(_configPath).Config;
        _original = ConfigLoader.LoadOriginal(_configPath);

        if (_onlyBurst.IsChecked == true)
        {
            _onlyBurst.IsChecked = false;
            OnScopeToggled();
        }

        _who.ReplaceNames(_table.Characters.Keys.Select(CharacterNames.Display));
        _who.Select(display);
        Reload();
        Changed?.Invoke();
        Say($"已添加角色「{display}」，填好 E/Q 数值后点「保存并生效」。");
    }

    /// <summary>只允许删除手动添加的角色；BWIKI 静态表里的已知角色不能从 UI 删。</summary>
    private void DeleteNewCharacter()
    {
        if (string.IsNullOrWhiteSpace(_picked))
        {
            Say("先在「角色」里选中一个手动添加的角色，再删除。", warn: true);
            return;
        }

        var name = CharacterNames.Resolve(_picked);
        var display = CharacterNames.Display(name);

        if (!_table.Characters.ContainsKey(name))
        {
            Say($"表里找不到「{display}」。", warn: true);
            return;
        }

        if (CharacterElements.Map.ContainsKey(name))
        {
            Say($"「{display}」是 BWIKI 已有角色，不能从「删除新角色」里删。", warn: true);
            return;
        }

        var answer = MessageBox.Show(this,
            $"确定删除手动添加的「{display}」吗？\n\n"
            + "会同时删除它的 characters 条目、自定义元素、覆盖值、跟 E/Q 设置。\n"
            + "如果队伍里还在用这个名字，会拒绝删除，请先去队伍窗换人。",
            "删除新角色", MessageBoxButton.YesNo, MessageBoxImage.Warning);

        if (answer != MessageBoxResult.Yes)
        {
            return;
        }

        if (!FlushPendingImport())
        {
            return;
        }

        var result = ConfigWriter.WriteRemoveCharacterFile(_configPath, name);

        if (!result.Ok)
        {
            Say("删除角色失败：" + result.Error, warn: true);
            return;
        }

        _table = ConfigLoader.Load(_configPath).Config;
        _original = ConfigLoader.LoadOriginal(_configPath);
        _picked = null;
        _who.ReplaceNames(_table.Characters.Keys.Select(CharacterNames.Display));

        if (_who.Names.Count > 0)
        {
            _who.Select(_who.Names[0]);
        }

        Reload();
        Changed?.Invoke();
        Say($"已删除手动角色「{display}」。");
    }


    private static TextBox Field()
    {
        var b = new TextBox
        {
            FontSize = 14,
            Width = 62,
            MinHeight = 34,
            Margin = new Thickness(0, 0, 9, 0),
            VerticalAlignment = VerticalAlignment.Center,
            TextAlignment = TextAlignment.Center,
        };

        if (Theme.Style("Box.Number") is { } num)
        {
            b.Style = num;
        }

        return b;
    }

    private static TextBlock Note(Brush brush, string text = "") => new()
    {
        Text = text,
        Foreground = brush,
        FontSize = 13,
        TextWrapping = TextWrapping.Wrap,
        Margin = new Thickness(0, 0, 0, 2),
    };

    /// <summary>
    /// 底部一排的行动钮。统一高 40、宽 116、间距 9、圆角 9；主钮蓝实心、危险红实心、
    /// 其余工具钮走彩色描边 Tint（同 Panel 深底，字/边按语义上色），关闭是幽灵钮。
    /// </summary>
    private const double ButtonWidth = 116;

    private static Button Push(string text, RoutedEventHandler onClick, double? width = null,
        bool primary = false, bool ghost = false, bool danger = false, Style? tint = null)
    {
        var b = new Button
        {
            Content = text,
            MinWidth = width ?? ButtonWidth,
            Height = 40,
            FontSize = 14,
            Padding = new Thickness(12, 9, 12, 9),
            Margin = new Thickness(0, 0, 9, 0),
            FontWeight = ghost ? FontWeights.Normal : FontWeights.SemiBold,
        };
        b.Click += onClick;

        if (primary && Theme.Primary is { } p)
        {
            b.Style = p;
        }
        else if (danger && Theme.Danger is { } d)
        {
            b.Style = d;
        }
        else if (ghost && Theme.Ghost is { } g)
        {
            b.Style = g;
        }
        else if (tint is { })
        {
            b.Style = tint;
        }

        return b;
    }
}
