using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using SinGSH.Core;

namespace SinGSH;

/// <summary>
/// 修改角色技能时间（方案 C · 左右分栏快切）：
/// - 左侧常驻可搜索角色列表（支持「全部 / 记 Q / 已改」筛选，黄点标记已手改角色，Q 标标记监听爆发角色）；
/// - 右侧极简编辑区：E/Q 胶囊一键切换、CD/DUR 留空或填 0 即表示无（移除 4 颗厚重的无冷却/无持续按钮）；
/// - 长按按需展开：启用长按后自动隐藏「按下触发 CD」，点按与长按各自保留「按下触发 DUR」开关（Q 技能自动隐藏）。
/// </summary>
internal sealed partial class SkillTimeEditor : Window
{
    private static Brush Text => Theme.Text ?? new SolidColorBrush(Color.FromRgb(0xE8, 0xEB, 0xF4));
    private static Brush Dim => Theme.Label ?? new SolidColorBrush(Color.FromRgb(0xAA, 0xB3, 0xC8));
    private static Brush Bad => Theme.Red ?? new SolidColorBrush(Color.FromRgb(0xF0, 0x7A, 0x7A));
    private static Brush Good => Theme.Blue ?? new SolidColorBrush(Color.FromRgb(0x5B, 0x8D, 0xEF));
    private static Brush Warn => Theme.Yellow ?? new SolidColorBrush(Color.FromRgb(0xF0, 0xC8, 0x6A));
    private static Brush Mantle => Theme.Mantle ?? new SolidColorBrush(Color.FromRgb(0x17, 0x1A, 0x26));
    private static Brush Hint => Theme.Hint ?? new SolidColorBrush(Color.FromRgb(0x7D, 0x86, 0x9C));
    private static Brush CardBorder => Theme.CardBorder ?? new SolidColorBrush(Color.FromRgb(0x33, 0x3C, 0x52));
    private static Brush CardBg => Theme.Card ?? new SolidColorBrush(Color.FromRgb(0x23, 0x28, 0x38));
    private static Brush InfoDim => Theme.InfoDim ?? new SolidColorBrush(Color.FromRgb(0xB9, 0xC0, 0xD4));
    private static Brush PanelText => Theme.PanelText ?? new SolidColorBrush(Color.FromRgb(0xC7, 0xCD, 0xDF));
    private static Brush BadgeBg => Theme.BadgeBg ?? new SolidColorBrush(Color.FromRgb(0x23, 0x30, 0x4A));
    private static Brush BadgeText => Theme.BadgeText ?? new SolidColorBrush(Color.FromRgb(0xB9, 0xCD, 0xF0));
    private static Brush Line => Theme.Line ?? new SolidColorBrush(Color.FromRgb(0x36, 0x3D, 0x54));

    private enum RoleFilter { All, BurstOnly, ModifiedOnly }

    private readonly string _configPath;
    private RootConfig _table;
    private RootConfig _original;

    // ── 左侧角色列表控件 ──
    private readonly TextBox _searchBox = new();
    private readonly ListBox _roleList = new();
    private readonly Button _filterAllBtn;
    private readonly Button _filterQBtn;
    private readonly Button _filterModBtn;
    private RoleFilter _filterMode = RoleFilter.All;
    private bool _syncingList;

    // ── 右侧编辑区控件 ──
    private readonly TextBlock _roleTitle = new();
    private readonly TextBlock _roleElemBadge = new();
    private readonly Border _roleElemWrap = new();
    private readonly TextBlock _rawSummary = new();
    private readonly Button _detailToggleBtn;
    private readonly Border _detailCard = new();
    private readonly TextBlock _baseSrc = Note(Dim);
    private readonly TextBlock _baseOv = Note(Dim);
    private bool _detailOpen;

    private readonly Button _skillEBtn;
    private readonly Button _skillQBtn;
    private string _activeSkill = "E";

    private readonly TextBox _cd = Field();
    private readonly TextBox _dur = Field();
    private readonly TextBox _cdHold = Field();
    private readonly TextBox _durHold = Field();
    private readonly TextBox _note = new();

    private readonly CheckBox _fromPress = Press("按下触发 DUR");
    private readonly CheckBox _fromPressHold = Press("按下触发 DUR");
    private readonly CheckBox _pressCd = Press("按下触发 CD");
    private readonly Button _addHoldBtn;
    private readonly Button _removeHoldBtn;
    private readonly Border _holdCard = new();
    private readonly StackPanel _eOptionsRow = new();
    private bool _holdEnabled;

    private readonly TextBlock _status = Note(Text);
    private readonly TextBlock _error = Note(Bad);

    private bool _importPending;
    private MenuItem? _deleteMenuItem;
    private string? _picked;

    public event Action? Changed;

    public SkillTimeEditor(string configPath, RootConfig live, string? presetCharacter)
    {
        _configPath = configPath;
        _table = ConfigLoader.Load(configPath).Config;
        _original = ConfigLoader.LoadOriginal(configPath);

        Title = "修改角色技能时间（覆盖官方 WIKI 数值）";
        Width = 780;
        Height = 560;
        MinWidth = 720;
        MinHeight = 540;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        ResizeMode = ResizeMode.CanResize;
        ShowInTaskbar = false;
        Topmost = true;
        Theme.Paint(this);

        // ── 根布局：顶部栏 + 左右分栏主体 ──
        var root = new Grid { Margin = new Thickness(18, 14, 18, 16) };
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        // 顶部栏：标题提示 + 攻略 ↗ + 管理 ▾
        var topBar = new Grid { Margin = new Thickness(0, 0, 0, 12) };
        topBar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        topBar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var headerHint = new TextBlock
        {
            Text = "输入框留空或填 0 表示「无」；所有改动写入用户覆盖层，随时可恢复官方默认。",
            Foreground = Hint,
            FontSize = 12,
            VerticalAlignment = VerticalAlignment.Center,
        };
        Grid.SetColumn(headerHint, 0);
        topBar.Children.Add(headerHint);

        var topTools = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var guideBtn = SmallBtn("攻略 ↗", () => OpenStrategyPage(), "在浏览器打开当前角色的米游社官方观测枢攻略页");
        guideBtn.Margin = new Thickness(0, 0, 8, 0);

        var manageMenu = BuildManageMenu();
        var manageBtn = SmallBtn("管理 ▾", () => { }, "添加/删除自定义角色、导入或导出角色数据备份");
        manageBtn.Click += (_, _) =>
        {
            manageMenu.PlacementTarget = manageBtn;
            manageMenu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
            manageMenu.IsOpen = true;
        };

        topTools.Children.Add(guideBtn);
        topTools.Children.Add(manageBtn);
        Grid.SetColumn(topTools, 1);
        topBar.Children.Add(topTools);

        Grid.SetRow(topBar, 0);
        root.Children.Add(topBar);

        // 主体：左 216px 角色列表 + 14px 间距 + 右侧编辑区
        var body = new Grid();
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(216) });
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(14) });
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        // ── 左侧卡片 ──
        var leftCard = new Border
        {
            Background = Mantle,
            BorderBrush = CardBorder,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(10),
        };
        var leftGrid = new Grid();
        leftGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        leftGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        leftGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        _searchBox.Height = 32;
        _searchBox.FontSize = 12.5;
        _searchBox.Padding = new Thickness(8, 0, 8, 0);
        _searchBox.VerticalContentAlignment = VerticalAlignment.Center;
        _searchBox.Margin = new Thickness(0, 0, 0, 8);
        _searchBox.ToolTip = "输入角色名实时筛选";
        _searchBox.TextChanged += (_, _) => RefreshRoleList(_picked);
        Grid.SetRow(_searchBox, 0);
        leftGrid.Children.Add(_searchBox);

        var filterGrid = new Grid { Margin = new Thickness(0, 0, 0, 8) };
        filterGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        filterGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(4) });
        filterGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        filterGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(4) });
        filterGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        _filterAllBtn = FilterPill("全部", RoleFilter.All);
        _filterQBtn = FilterPill("记 Q", RoleFilter.BurstOnly);
        _filterModBtn = FilterPill("已改", RoleFilter.ModifiedOnly);
        Grid.SetColumn(_filterAllBtn, 0);
        Grid.SetColumn(_filterQBtn, 2);
        Grid.SetColumn(_filterModBtn, 4);
        filterGrid.Children.Add(_filterAllBtn);
        filterGrid.Children.Add(_filterQBtn);
        filterGrid.Children.Add(_filterModBtn);
        Grid.SetRow(filterGrid, 1);
        leftGrid.Children.Add(filterGrid);

        _roleList.Background = Brushes.Transparent;
        _roleList.BorderThickness = new Thickness(0);
        _roleList.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        _roleList.SelectionChanged += (_, _) => OnRoleSelected();
        Grid.SetRow(_roleList, 2);
        leftGrid.Children.Add(_roleList);

        leftCard.Child = leftGrid;
        Grid.SetColumn(leftCard, 0);
        body.Children.Add(leftCard);

        // ── 右侧编辑区 ──
        var rightGrid = new Grid();
        rightGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        rightGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var editorScroll = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
        };
        var editorStack = new StackPanel();

        // 头部：角色名 + 元素徽章 + E/Q 分段切换
        var headGrid = new Grid { Margin = new Thickness(0, 0, 0, 12) };
        headGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        headGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var titleStack = new StackPanel();
        var nameRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        _roleTitle.FontSize = 18;
        _roleTitle.FontWeight = FontWeights.SemiBold;
        _roleTitle.Foreground = Text;
        _roleTitle.VerticalAlignment = VerticalAlignment.Center;
        nameRow.Children.Add(_roleTitle);

        _roleElemBadge.FontSize = 11.5;
        _roleElemBadge.Foreground = BadgeText;
        _roleElemBadge.FontWeight = FontWeights.SemiBold;
        _roleElemWrap.Background = BadgeBg;
        _roleElemWrap.CornerRadius = new CornerRadius(5);
        _roleElemWrap.Padding = new Thickness(7, 2, 7, 2);
        _roleElemWrap.Margin = new Thickness(8, 0, 0, 0);
        _roleElemWrap.VerticalAlignment = VerticalAlignment.Center;
        _roleElemWrap.Child = _roleElemBadge;
        nameRow.Children.Add(_roleElemWrap);
        titleStack.Children.Add(nameRow);

        var summaryRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 0) };
        _rawSummary.Foreground = Hint;
        _rawSummary.FontSize = 12;
        _rawSummary.VerticalAlignment = VerticalAlignment.Center;
        summaryRow.Children.Add(_rawSummary);

        _detailToggleBtn = new Button
        {
            Content = "出处 ▾",
            FontSize = 11.5,
            Height = 22,
            Padding = new Thickness(6, 0, 6, 0),
            Margin = new Thickness(8, 0, 0, 0),
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Foreground = Good,
            Cursor = System.Windows.Input.Cursors.Hand,
        };
        _detailToggleBtn.Click += (_, _) =>
        {
            _detailOpen = !_detailOpen;
            _detailCard.Visibility = _detailOpen ? Visibility.Visible : Visibility.Collapsed;
            _detailToggleBtn.Content = _detailOpen ? "收起 ▴" : "出处 ▾";
        };
        summaryRow.Children.Add(_detailToggleBtn);
        titleStack.Children.Add(summaryRow);

        Grid.SetColumn(titleStack, 0);
        headGrid.Children.Add(titleStack);

        // E / Q 分段胶囊
        var skillSeg = new Border
        {
            Background = Mantle,
            BorderBrush = CardBorder,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(3),
            VerticalAlignment = VerticalAlignment.Center,
        };
        var segPanel = new StackPanel { Orientation = Orientation.Horizontal };
        _skillEBtn = SkillPill("E 战技", "E");
        _skillQBtn = SkillPill("Q 爆发", "Q");
        segPanel.Children.Add(_skillEBtn);
        segPanel.Children.Add(_skillQBtn);
        skillSeg.Child = segPanel;
        Grid.SetColumn(skillSeg, 1);
        headGrid.Children.Add(skillSeg);
        editorStack.Children.Add(headGrid);

        // 可展开的出处与覆盖明细卡
        var detailStack = new StackPanel();
        detailStack.Children.Add(_baseSrc);
        _baseOv.Margin = new Thickness(0, 4, 0, 0);
        detailStack.Children.Add(_baseOv);
        _detailCard.Background = Mantle;
        _detailCard.BorderBrush = CardBorder;
        _detailCard.BorderThickness = new Thickness(1);
        _detailCard.CornerRadius = new CornerRadius(8);
        _detailCard.Padding = new Thickness(12, 8, 12, 8);
        _detailCard.Margin = new Thickness(0, 0, 0, 12);
        _detailCard.Visibility = Visibility.Collapsed;
        _detailCard.Child = detailStack;
        editorStack.Children.Add(_detailCard);

        // ── 点按卡片 ──
        var tapCard = new Border
        {
            Background = CardBg,
            BorderBrush = CardBorder,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(14, 10, 14, 12),
            Margin = new Thickness(0, 0, 0, 10),
        };
        var tapStack = new StackPanel();

        var tapTop = new Grid { Margin = new Thickness(0, 0, 0, 8) };
        tapTop.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        tapTop.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var tapTitleRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        tapTitleRow.Children.Add(new TextBlock
        {
            Text = "点按数值",
            Foreground = Text,
            FontSize = 13,
            FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center,
        });

        _addHoldBtn = new Button
        {
            Content = "＋ 添加长按",
            FontSize = 11.5,
            Height = 24,
            Padding = new Thickness(8, 0, 8, 0),
            Margin = new Thickness(10, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
        };
        if (Theme.Ghost is { } gAddHold) _addHoldBtn.Style = gAddHold;
        _addHoldBtn.Click += (_, _) => ToggleHoldSection();
        tapTitleRow.Children.Add(_addHoldBtn);
        Grid.SetColumn(tapTitleRow, 0);
        tapTop.Children.Add(tapTitleRow);

        // E 技能专属选项：右上角统一放「按下触发 CD（无长按时显示）」与「按下触发 DUR」
        _eOptionsRow.Orientation = Orientation.Horizontal;
        _eOptionsRow.VerticalAlignment = VerticalAlignment.Center;
        _pressCd.Margin = new Thickness(0, 0, 14, 0);
        _pressCd.ToolTip = "勾选：按下 E 立刻开始计时；取消：等松手再开始计时（如安柏/北斗长按瞄准）";
        _eOptionsRow.Children.Add(_pressCd);
        _eOptionsRow.Children.Add(_fromPress);
        Grid.SetColumn(_eOptionsRow, 1);
        tapTop.Children.Add(_eOptionsRow);
        tapStack.Children.Add(tapTop);

        var tapFields = new Grid();
        tapFields.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        tapFields.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) });
        tapFields.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var cdCell = LabeledField("点按 CD（秒）", _cd);
        var durCell = LabeledField("点按 DUR 持续时间（秒）", _dur);
        Grid.SetColumn(cdCell, 0);
        Grid.SetColumn(durCell, 2);
        tapFields.Children.Add(cdCell);
        tapFields.Children.Add(durCell);
        tapStack.Children.Add(tapFields);

        tapCard.Child = tapStack;
        editorStack.Children.Add(tapCard);

        // ── 长按卡片（按需展开，结构与点按卡片完全对称） ──
        _holdCard.Background = CardBg;
        _holdCard.BorderBrush = CardBorder;
        _holdCard.BorderThickness = new Thickness(1);
        _holdCard.CornerRadius = new CornerRadius(10);
        _holdCard.Padding = new Thickness(14, 10, 14, 12);
        _holdCard.Margin = new Thickness(0, 0, 0, 10);
        _holdCard.Visibility = Visibility.Collapsed;

        var holdStack = new StackPanel();
        var holdTop = new Grid { Margin = new Thickness(0, 0, 0, 8) };
        holdTop.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        holdTop.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var holdTitleRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        holdTitleRow.Children.Add(new TextBlock
        {
            Text = "长按数值",
            Foreground = Text,
            FontSize = 13,
            FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center,
        });

        _removeHoldBtn = new Button
        {
            Content = "− 移除长按",
            FontSize = 11.5,
            Height = 24,
            Padding = new Thickness(8, 0, 8, 0),
            Margin = new Thickness(10, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
        };
        if (Theme.Ghost is { } gRemHold) _removeHoldBtn.Style = gRemHold;
        _removeHoldBtn.Click += (_, _) => ToggleHoldSection();
        holdTitleRow.Children.Add(_removeHoldBtn);

        Grid.SetColumn(holdTitleRow, 0);
        holdTop.Children.Add(holdTitleRow);
        Grid.SetColumn(_fromPressHold, 1);
        holdTop.Children.Add(_fromPressHold);
        holdStack.Children.Add(holdTop);

        var holdFields = new Grid();
        holdFields.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        holdFields.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) });
        holdFields.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var cdHoldCell = LabeledField("长按 CD（秒）", _cdHold);
        var durHoldCell = LabeledField("长按 DUR 持续时间（秒）", _durHold);
        Grid.SetColumn(cdHoldCell, 0);
        Grid.SetColumn(durHoldCell, 2);
        holdFields.Children.Add(cdHoldCell);
        holdFields.Children.Add(durHoldCell);
        holdStack.Children.Add(holdFields);

        _holdCard.Child = holdStack;
        editorStack.Children.Add(_holdCard);

        // ── 备注（单行横排，节省纵向空间） ──
        var noteRow = new Grid { Margin = new Thickness(0, 0, 0, 6) };
        noteRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        noteRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var noteLbl = new TextBlock
        {
            Text = "备注（选填）",
            Foreground = Dim,
            FontSize = 12,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 10, 0),
        };
        Grid.SetColumn(noteLbl, 0);
        noteRow.Children.Add(noteLbl);
        _note.FontSize = 13;
        _note.Height = 32;
        _note.Padding = new Thickness(10, 0, 10, 0);
        _note.VerticalContentAlignment = VerticalAlignment.Center;
        Grid.SetColumn(_note, 1);
        noteRow.Children.Add(_note);
        editorStack.Children.Add(noteRow);

        _error.Margin = new Thickness(0, 2, 0, 4);
        _error.Visibility = Visibility.Collapsed;
        editorStack.Children.Add(_error);

        _status.Margin = new Thickness(0, 2, 0, 4);
        _status.Visibility = Visibility.Collapsed;
        editorStack.Children.Add(_status);

        editorScroll.Content = editorStack;
        Grid.SetRow(editorScroll, 0);
        rightGrid.Children.Add(editorScroll);

        // ── 底部操作栏 ──
        var footer = new Grid { Margin = new Thickness(0, 10, 0, 0) };
        footer.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        footer.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        footer.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var leftActions = new StackPanel { Orientation = Orientation.Horizontal };
        leftActions.Children.Add(Act("保存并生效", Save, primary: true, isDefault: true));
        leftActions.Children.Add(Act("恢复默认", RevertSlot));
        leftActions.Children.Add(Act("回滚上次", UndoLast));
        Grid.SetColumn(leftActions, 0);
        footer.Children.Add(leftActions);

        var closeBtn = Act("关闭", Close, isCancel: true);
        closeBtn.Margin = new Thickness(0);
        Grid.SetColumn(closeBtn, 2);
        footer.Children.Add(closeBtn);

        Grid.SetRow(footer, 1);
        rightGrid.Children.Add(footer);

        Grid.SetColumn(rightGrid, 2);
        body.Children.Add(rightGrid);

        Grid.SetRow(body, 1);
        root.Children.Add(body);

        Content = root;
        Theme.AttachChrome(this);

        // 预选角色：传入优先，否则选当前队伍 1 号位，否则选列表首位
        var first = !string.IsNullOrWhiteSpace(presetCharacter)
            ? CharacterNames.Display(CharacterNames.Resolve(presetCharacter))
            : live.Team.FirstOrDefault(n => !string.IsNullOrWhiteSpace(n)) is { } firstTeam
                ? CharacterNames.Display(CharacterNames.Resolve(firstTeam))
                : null;

        RefreshFilterVisuals();
        RefreshRoleList(first);
        if (_picked is null && _roleList.Items.Count > 0)
        {
            _roleList.SelectedIndex = 0;
        }
    }

    private Button FilterPill(string text, RoleFilter mode)
    {
        var b = new Button
        {
            Content = text,
            Height = 26,
            FontSize = 11.5,
            Padding = new Thickness(4, 0, 4, 0),
        };
        b.Click += (_, _) =>
        {
            _filterMode = mode;
            RefreshFilterVisuals();
            RefreshRoleList(_picked);
        };
        return b;
    }

    private Button SkillPill(string text, string skill)
    {
        var b = new Button
        {
            Content = text,
            Height = 28,
            MinWidth = 60,
            FontSize = 12,
            Padding = new Thickness(10, 0, 10, 0),
        };
        b.Click += (_, _) =>
        {
            if (_activeSkill == skill) return;
            _activeSkill = skill;
            RefreshSkillVisuals();
            Reload();
        };
        return b;
    }

    private static Button SmallBtn(string text, Action onClick, string tip)
    {
        var b = new Button
        {
            Content = text,
            Height = 30,
            FontSize = 12,
            Padding = new Thickness(10, 0, 10, 0),
            ToolTip = tip,
        };
        if (Theme.Ghost is { } g) b.Style = g;
        b.Click += (_, _) => onClick();
        return b;
    }

    private static StackPanel LabeledField(string label, TextBox box)
    {
        var sp = new StackPanel();
        sp.Children.Add(new TextBlock
        {
            Text = label,
            Foreground = Dim,
            FontSize = 12,
            Margin = new Thickness(0, 0, 0, 5),
        });
        sp.Children.Add(box);
        return sp;
    }

    private static TextBox Field() => new()
    {
        FontFamily = new FontFamily("Consolas, Courier New, Microsoft YaHei UI"),
        FontSize = 14,
        Height = 34,
        Padding = new Thickness(10, 0, 10, 0),
        HorizontalContentAlignment = HorizontalAlignment.Left,
        VerticalContentAlignment = VerticalAlignment.Center,
    };

    private static CheckBox Press(string text) => new()
    {
        Content = text,
        Foreground = PanelText,
        FontSize = 12.5,
        VerticalAlignment = VerticalAlignment.Center,
    };

    private static TextBlock Note(Brush brush) => new()
    {
        Foreground = brush,
        FontSize = 12,
        TextWrapping = TextWrapping.Wrap,
    };

    private static Button Act(string text, Action onClick, bool primary = false, bool isDefault = false, bool isCancel = false)
    {
        var b = new Button
        {
            Content = text,
            MinWidth = primary ? 104 : 84,
            Height = 36,
            FontSize = 13,
            Padding = new Thickness(12, 0, 12, 0),
            Margin = new Thickness(0, 0, 8, 0),
            IsDefault = isDefault,
            IsCancel = isCancel,
        };
        if (primary && Theme.Primary is { } p) b.Style = p;
        else if (!primary && Theme.Ghost is { } g) b.Style = g;
        b.Click += (_, _) => onClick();
        return b;
    }
}
