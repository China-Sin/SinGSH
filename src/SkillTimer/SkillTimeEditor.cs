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
internal sealed partial class SkillTimeEditor : Window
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

}
