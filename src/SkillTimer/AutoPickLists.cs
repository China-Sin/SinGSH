using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using SkillTimer.Core;

namespace SkillTimer;

/// <summary>
/// 自动拾取名单窗：第一页是**只读内置白名单**，第二页是「手动白名单 + 黑名单」左右两栏。
/// 内置名单永远不覆盖用户手动项；生效名单 = 内置 ∪ 手动白名单。
/// 手动页没有筛选，只有名称框、两个添加按钮、左右列表和保存/关闭；
/// 修改/删除只通过列表项右键菜单触发，避免误碰。
/// </summary>
internal sealed class AutoPickLists : Window
{
    private static readonly Brush Text = Theme.Text ?? new SolidColorBrush(Color.FromRgb(0xE8, 0xEB, 0xF4));
    private static readonly Brush Dim = Theme.Label ?? new SolidColorBrush(Color.FromRgb(0xAA, 0xB3, 0xC8));
    private static readonly Brush Hint = Theme.Hint ?? new SolidColorBrush(Color.FromRgb(0x7D, 0x86, 0x9C));
    private static readonly Brush Bad = Theme.Red ?? new SolidColorBrush(Color.FromRgb(0xF0, 0x7A, 0x7A));
    private static readonly Brush Good = Theme.Blue ?? new SolidColorBrush(Color.FromRgb(0x5B, 0x8D, 0xEF));
    private static readonly Brush Line = Theme.Line ?? new SolidColorBrush(Color.FromRgb(0x36, 0x3D, 0x54));
    private static readonly Brush Crust = Theme.Crust ?? new SolidColorBrush(Color.FromRgb(0x19, 0x1C, 0x27));
    private static readonly Brush BarBottom = Theme.BarBottom ?? new SolidColorBrush(Color.FromRgb(0x30, 0x36, 0x49));
    private static readonly Brush InfoDim = Theme.InfoDim ?? new SolidColorBrush(Color.FromRgb(0xB9, 0xC0, 0xD4));
    private static readonly Brush Mantle = Theme.Mantle ?? new SolidColorBrush(Color.FromRgb(0x17, 0x1A, 0x26));
    private static readonly Brush HeadBg = Theme.HeadBg ?? new SolidColorBrush(Color.FromRgb(0x2A, 0x2F, 0x44));
    private static readonly Brush CardBorder = Theme.CardBorder ?? new SolidColorBrush(Color.FromRgb(0x33, 0x3C, 0x52));
    private static readonly Brush SelectedBg = Theme.BadgeBg ?? new SolidColorBrush(Color.FromRgb(0x23, 0x30, 0x4A));

    private readonly string _configPath;
    private readonly Func<(bool Enabled, bool TestOnly, bool FastChain, int PressCooldownMs, int SameNameGuardMs)> _liveState;
    private readonly List<string> _manual;
    private readonly List<string> _black;

    private readonly Button _builtinTab;
    private readonly Button _manualTab;
    private readonly Grid _builtinPanel = new();
    private readonly Grid _manualPanel = new();
    private readonly TextBox _builtinSearch = new();
    private TextBlock _builtinSearchHint = new();
    private Border _clearSearch = new();
    private readonly ListBox _builtinList = new();
    private readonly ListBox _manualList = new();
    private readonly ListBox _blackList = new();
    private TextBlock _builtinCount = new();
    private TextBlock _manualHeader = new();
    private TextBlock _blackHeader = new();
    private TextBlock _manualCount = new();
    private readonly TextBox _input = new();
    private readonly TextBlock _status;

    private bool _manualActive;
    private bool _dirty;

    /// <summary>保存成功：宿主用 ReloadConfig 把新名单吃到运行中的循环里。</summary>
    public event Action? Saved;

    public AutoPickLists(string configPath, Settings settings,
        Func<(bool Enabled, bool TestOnly, bool FastChain, int PressCooldownMs, int SameNameGuardMs)> liveState,
        bool showManual)
    {
        _configPath = configPath;
        _liveState = liveState;
        _manual = Normalize(settings.AutoPickManualWhitelist);
        _black = Normalize(settings.AutoPickBlacklist);

        Title = "自动拾取名单";
        Width = 780;
        Height = 760;
        SizeToContent = SizeToContent.Manual;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Topmost = true;
        Theme.Paint(this);

        // 三行：说明 / 页签 / 页面内容；内容行用 * 撑满，两页的列表才能一样高、不留底部空白。
        var panel = new Grid { Margin = new Thickness(20, 14, 20, 14) };
        panel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        panel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        panel.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        var intro = new TextBlock
        {
            Text = "内置白名单只读；手动白名单和黑名单在第二页增删。生效名单 = 内置 ∪ 手动白名单。",
            Foreground = Dim,
            FontSize = 12.5,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 10),
        };
        panel.Children.Add(intro);

        var tabs = new Grid { Margin = new Thickness(0, 0, 0, 10) };
        tabs.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        tabs.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        tabs.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        _builtinTab = Tab("内置白名单（只读）", () => SetTab(false));
        _manualTab = Tab("手动名单", () => SetTab(true));
        tabs.Children.Add(_builtinTab);
        Grid.SetColumn(_manualTab, 1);
        tabs.Children.Add(_manualTab);
        Grid.SetRow(tabs, 1);
        panel.Children.Add(tabs);

        Grid.SetRow(_builtinPanel, 2);
        Grid.SetRow(_manualPanel, 2);
        panel.Children.Add(BuildBuiltinPanel());
        panel.Children.Add(BuildManualPanel());

        _status = new TextBlock
        {
            Foreground = InfoDim,
            FontSize = 12.5,
            TextWrapping = TextWrapping.Wrap,
        };
        var statusStrip = new Border
        {
            Background = Crust,
            BorderBrush = BarBottom,
            BorderThickness = new Thickness(0, 1, 0, 0),
            Padding = new Thickness(18, 9, 18, 9),
            Child = _status,
        };

        var shell = new Grid();
        shell.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        shell.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Grid.SetRow(panel, 0);
        Grid.SetRow(statusStrip, 1);
        shell.Children.Add(panel);
        shell.Children.Add(statusStrip);

        Content = shell;
        Theme.AttachChrome(this);

        Closing += (_, e) =>
        {
            if (!_dirty)
            {
                return;
            }

            var answer = MessageBox.Show(this, "名单有未保存的修改，关闭会丢弃。确定关闭？", "自动拾取名单",
                MessageBoxButton.YesNo, MessageBoxImage.Question);

            if (answer != MessageBoxResult.Yes)
            {
                e.Cancel = true;
            }
        };

        SetTab(showManual);
    }

    /// <summary>托盘再点一次「名单编辑」时把页切过去（窗口只有一个）。</summary>
    public void ShowPage(bool manual) => SetTab(manual);

    private UIElement BuildBuiltinPanel()
    {
        _builtinPanel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _builtinPanel.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        _builtinPanel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var searchRow = new Grid { Margin = new Thickness(0, 0, 0, 10) };
        searchRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        searchRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        searchRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var searchLabel = new TextBlock
        {
            Text = "筛选：",
            Foreground = Dim,
            FontSize = 13,
            VerticalAlignment = VerticalAlignment.Center,
        };
        Grid.SetColumn(searchLabel, 0);
        searchRow.Children.Add(searchLabel);

        var searchBox = new Grid { Margin = new Thickness(0, 0, 12, 0) };
        _builtinSearch.FontSize = 14;
        _builtinSearch.MinHeight = 34;
        _builtinSearch.Padding = new Thickness(10, 0, 28, 0);
        _builtinSearch.VerticalContentAlignment = VerticalAlignment.Center;
        _builtinSearch.TextChanged += (_, _) => Refresh();
        searchBox.Children.Add(_builtinSearch);

        _builtinSearchHint = new TextBlock
        {
            Text = "搜索名称…",
            Foreground = Hint,
            FontSize = 13,
            Margin = new Thickness(11, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
            IsHitTestVisible = false,
        };
        searchBox.Children.Add(_builtinSearchHint);

        _clearSearch = new Border
        {
            Width = 22,
            Height = 22,
            CornerRadius = new CornerRadius(11),
            Background = Brushes.Transparent,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 6, 0),
            Cursor = Cursors.Hand,
            Visibility = Visibility.Collapsed,
            Child = new TextBlock
            {
                Text = "✕",
                Foreground = Hint,
                FontSize = 11,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            },
        };
        _clearSearch.MouseEnter += (_, _) => _clearSearch.Background = HeadBg;
        _clearSearch.MouseLeave += (_, _) => _clearSearch.Background = Brushes.Transparent;
        _clearSearch.MouseLeftButtonUp += (_, _) => _builtinSearch.Clear();
        searchBox.Children.Add(_clearSearch);

        Grid.SetColumn(searchBox, 1);
        searchRow.Children.Add(searchBox);

        _builtinCount = new TextBlock
        {
            Foreground = Hint,
            FontSize = 12.5,
            VerticalAlignment = VerticalAlignment.Center,
        };
        Grid.SetColumn(_builtinCount, 2);
        searchRow.Children.Add(_builtinCount);

        StyleList(_builtinList);
        _builtinList.IsTextSearchEnabled = false;
        Grid.SetRow(_builtinList, 1);

        var hint = new TextBlock
        {
            Text = "内置名单只读。要加自己想要的物品，切到「手动名单」页添加。",
            Foreground = Hint,
            FontSize = 12.5,
            VerticalAlignment = VerticalAlignment.Center,
        };
        var auxRow = new Grid { MinHeight = 40, Margin = new Thickness(0, 10, 0, 0) };
        auxRow.Children.Add(hint);
        Grid.SetRow(auxRow, 2);

        _builtinPanel.Children.Add(searchRow);
        _builtinPanel.Children.Add(_builtinList);
        _builtinPanel.Children.Add(auxRow);
        return _builtinPanel;
    }

    private UIElement BuildManualPanel()
    {
        _manualPanel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _manualPanel.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        _manualPanel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var inputRow = new Grid { Margin = new Thickness(0, 0, 0, 10) };
        inputRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        inputRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        inputRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var inputLabel = new TextBlock
        {
            Text = "名称：",
            Foreground = Dim,
            FontSize = 13,
            VerticalAlignment = VerticalAlignment.Center,
        };
        Grid.SetColumn(inputLabel, 0);
        inputRow.Children.Add(inputLabel);

        _input.FontSize = 14;
        _input.MinHeight = 34;
        _input.Margin = new Thickness(0, 0, 10, 0);
        _input.VerticalContentAlignment = VerticalAlignment.Center;
        Grid.SetColumn(_input, 1);
        inputRow.Children.Add(_input);

        var addButtons = new StackPanel { Orientation = Orientation.Horizontal };
        addButtons.Children.Add(Push("白名单添加", (_, _) => Add(false), 96, primary: true, height: 34));
        addButtons.Children.Add(Push("黑名单添加", (_, _) => Add(true), 96, danger: true, height: 34));
        Grid.SetColumn(addButtons, 2);
        inputRow.Children.Add(addButtons);
        Grid.SetRow(inputRow, 0);

        var columns = new Grid();
        columns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        columns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12, 0) });
        columns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var manualColumn = new Grid();
        manualColumn.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        manualColumn.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        _manualHeader = ColumnHeader("手动白名单");
        StyleList(_manualList);
        _manualList.ContextMenu = ListMenu(_manualList);
        _manualList.PreviewMouseRightButtonDown += (_, e) => SelectOnRightClick(_manualList, e);
        Grid.SetRow(_manualList, 1);
        manualColumn.Children.Add(_manualHeader);
        manualColumn.Children.Add(_manualList);
        Grid.SetColumn(manualColumn, 0);
        columns.Children.Add(manualColumn);

        var blackColumn = new Grid();
        blackColumn.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        blackColumn.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        _blackHeader = ColumnHeader("黑名单");
        StyleList(_blackList);
        _blackList.ContextMenu = ListMenu(_blackList);
        _blackList.PreviewMouseRightButtonDown += (_, e) => SelectOnRightClick(_blackList, e);
        Grid.SetRow(_blackList, 1);
        blackColumn.Children.Add(_blackHeader);
        blackColumn.Children.Add(_blackList);
        Grid.SetColumn(blackColumn, 2);
        columns.Children.Add(blackColumn);
        Grid.SetRow(columns, 1);

        _manualCount = new TextBlock
        {
            Foreground = Hint,
            FontSize = 12.5,
            VerticalAlignment = VerticalAlignment.Center,
        };

        var actions = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
        };
        actions.Children.Add(Push("保存并生效", (_, _) => Save(), 118, primary: true));
        actions.Children.Add(Push("关闭", (_, _) => Close(), 70, ghost: true));

        var auxRow = new Grid { MinHeight = 40, Margin = new Thickness(0, 10, 0, 0) };
        auxRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        auxRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(_manualCount, 0);
        auxRow.Children.Add(_manualCount);
        Grid.SetColumn(actions, 1);
        auxRow.Children.Add(actions);
        Grid.SetRow(auxRow, 2);

        _manualPanel.Children.Add(inputRow);
        _manualPanel.Children.Add(columns);
        _manualPanel.Children.Add(auxRow);
        return _manualPanel;
    }

    private static TextBlock ColumnHeader(string text) => new()
    {
        Text = text,
        Foreground = Dim,
        FontSize = 13,
        Margin = new Thickness(0, 0, 0, 8),
    };

    private static void StyleList(ListBox list)
    {
        list.FontSize = 14;
        list.Background = Mantle;
        list.Foreground = Text;
        list.BorderBrush = CardBorder;
        list.BorderThickness = new Thickness(1);
        list.Padding = new Thickness(4);
        list.FocusVisualStyle = null;   // 默认焦点虚线框在深色底上很脏，选中态由行底色表达
        list.SetValue(ScrollViewer.HorizontalScrollBarVisibilityProperty, ScrollBarVisibility.Disabled);
        list.ItemContainerStyle = RowStyle();
    }

    private ContextMenu ListMenu(ListBox list)
    {
        var menu = new ContextMenu();
        var rename = new MenuItem { Header = "修改选中" };
        rename.Click += (_, _) => Rename(list);
        var delete = new MenuItem { Header = "删除选中" };
        delete.Click += (_, _) => Delete(list);
        menu.Items.Add(rename);
        menu.Items.Add(delete);
        return menu;
    }

    private static void SelectOnRightClick(ListBox list, MouseButtonEventArgs e)
    {
        if (list.ContainerFromElement((DependencyObject)e.OriginalSource) is ListBoxItem { Content: string name })
        {
            list.SelectedItem = name;
        }
    }

    private void SetTab(bool manual)
    {
        _manualActive = manual;
        _builtinSearch.Clear();
        _builtinTab.Style = manual ? Theme.Ghost ?? _builtinTab.Style : Theme.Active ?? _builtinTab.Style;
        _manualTab.Style = manual ? Theme.Active ?? _manualTab.Style : Theme.Ghost ?? _manualTab.Style;
        _builtinPanel.Visibility = manual ? Visibility.Collapsed : Visibility.Visible;
        _manualPanel.Visibility = manual ? Visibility.Visible : Visibility.Collapsed;
        Refresh();
        SetStatus(manual
            ? "手动白名单会叠加在内置名单上；黑名单优先，命中就不按 F。右键列表项可修改/删除。"
            : $"已载入内置白名单 {AutoPickDefaults.Names.Count} 条（只读）。");
    }

    private void Refresh()
    {
        var query = _builtinSearch.Text.Trim();
        var builtin = query.Length == 0
            ? AutoPickDefaults.Names.ToList()
            : AutoPickDefaults.Names.Where(x => x.Contains(query, StringComparison.OrdinalIgnoreCase)).ToList();

        _builtinList.ItemsSource = builtin;
        _builtinList.SelectedItem = null;
        _manualList.ItemsSource = _manual.ToList();
        _manualList.SelectedItem = null;
        _blackList.ItemsSource = _black.ToList();
        _blackList.SelectedItem = null;
        _builtinCount.Text = $"显示 {builtin.Count} / 共 {AutoPickDefaults.Names.Count} 条";
        _builtinTab.Content = $"内置白名单（{AutoPickDefaults.Names.Count}）";
        _manualTab.Content = $"手动名单（{_manual.Count}+{_black.Count}）";
        _manualHeader.Text = $"手动白名单（{_manual.Count}）";
        _blackHeader.Text = $"黑名单（{_black.Count}）";
        _manualCount.Text = $"生效白名单 {AutoPickDefaults.Effective(_manual).Count} 条 = 内置 {AutoPickDefaults.Names.Count} ∪ 手动 {_manual.Count}";
        _builtinSearchHint.Visibility = _builtinSearch.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        _clearSearch.Visibility = _builtinSearch.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    private void Add(bool blacklist)
    {
        var name = _input.Text.Trim();

        if (name.Length == 0)
        {
            SetStatus("先输入要添加的名称。", true);
            return;
        }

        var target = blacklist ? _black : _manual;

        if (!blacklist && AutoPickDefaults.Names.Contains(name))
        {
            SetStatus($"「{name}」已经在内置白名单里，不用手动添加。", true);
            return;
        }

        if (target.Contains(name, StringComparer.Ordinal))
        {
            SetStatus($"「{name}」已经在{(blacklist ? "黑名单" : "手动白名单")}里了。", true);
            return;
        }

        target.Add(name);
        target.Sort(StringComparer.CurrentCulture);
        _input.Clear();
        MarkDirty();
        Refresh();
        SetStatus($"已添加「{name}」到{(blacklist ? "黑名单" : "手动白名单")}（还没写盘，点「保存并生效」）。");
    }

    private void Rename(ListBox list)
    {
        if (list.SelectedItem is not string old)
        {
            SetStatus("先在列表里右键选中一项，再改名。", true);
            return;
        }

        var name = _input.Text.Trim();

        if (name.Length == 0)
        {
            SetStatus("名称框为空：要改名就先输入新名称，要删除请用右键「删除选中」。", true);
            return;
        }

        var target = ReferenceEquals(list, _blackList) ? _black : _manual;

        if (!ReferenceEquals(list, _blackList) && AutoPickDefaults.Names.Contains(name))
        {
            SetStatus($"「{name}」已经在内置白名单里，不用手动添加。", true);
            return;
        }

        if (name != old && target.Contains(name, StringComparer.Ordinal))
        {
            SetStatus($"「{name}」已经在名单里了。", true);
            return;
        }

        var index = target.IndexOf(old);

        if (index < 0)
        {
            SetStatus("选中的那一项已经不在名单里了，刷新后再试。", true);
            Refresh();
            return;
        }

        target[index] = name;
        target.Sort(StringComparer.CurrentCulture);
        MarkDirty();
        Refresh();
        SetStatus($"已把「{old}」改成「{name}」（还没写盘，点「保存并生效」）。");
    }

    private void Delete(ListBox list)
    {
        if (list.SelectedItem is not string name)
        {
            SetStatus("先在列表里右键选中一项，再删除。", true);
            return;
        }

        var target = ReferenceEquals(list, _blackList) ? _black : _manual;

        if (!target.Remove(name))
        {
            SetStatus($"「{name}」已经不在{(ReferenceEquals(list, _blackList) ? "黑名单" : "手动白名单")}里了，刷新后再试。", true);
            Refresh();
            return;
        }

        MarkDirty();
        Refresh();
        SetStatus($"已删除「{name}」（还没写盘，点「保存并生效」）。");
    }

    private void Save()
    {
        // 总开关/测试模式/快速连捡取**当前实时值**：窗开着的时候用户可能从托盘切过，
        // 不能拿打开窗那一刻的旧值把刚切的开关又写回去。
        var (enabled, testOnly, fastChain, pressCooldownMs, sameNameGuardMs) = _liveState();
        var r = ConfigWriter.WriteAutoPickFile(_configPath, enabled, testOnly, fastChain,
            pressCooldownMs, sameNameGuardMs, _manual, _black);

        if (!r.Ok)
        {
            SetStatus("保存失败：" + r.Error, true);
            return;
        }

        _dirty = false;
        SetStatus($"已保存并生效：手动白名单 {_manual.Count} 条、黑名单 {_black.Count} 条"
                  + $"（生效白名单 {AutoPickDefaults.Effective(_manual).Count} 条）", good: true);
        Saved?.Invoke();
    }

    private void MarkDirty() => _dirty = true;

    private void SetStatus(string text, bool error = false, bool good = false)
    {
        _status.Text = text;
        _status.Foreground = error ? Bad : good ? Good : InfoDim;
    }

    /// <summary>列表行的底色/选中态：默认模板在深色底上选中几乎看不见，这里显式给。</summary>
    private static Style RowStyle()
    {
        var style = new Style(typeof(ListBoxItem));
        style.Setters.Add(new Setter(Control.BackgroundProperty, Brushes.Transparent));
        style.Setters.Add(new Setter(Control.ForegroundProperty, Text));
        style.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(10, 7, 10, 7)));
        style.Setters.Add(new Setter(Control.MarginProperty, new Thickness(0, 1, 0, 1)));

        var hover = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
        hover.Setters.Add(new Setter(Control.BackgroundProperty, HeadBg));
        style.Triggers.Add(hover);

        var selected = new Trigger { Property = ListBoxItem.IsSelectedProperty, Value = true };
        selected.Setters.Add(new Setter(Control.BackgroundProperty, SelectedBg));
        selected.Setters.Add(new Setter(Control.ForegroundProperty, Text));
        style.Triggers.Add(selected);

        return style;
    }

    private static List<string> Normalize(IEnumerable<string>? names)
        => (names ?? Array.Empty<string>())
            .Select(x => (x ?? "").Trim())
            .Where(x => x.Length > 0)
            .Distinct(StringComparer.Ordinal)
            .ToList();

    private Button Tab(string text, Action onClick)
    {
        // 只给 MinHeight 不给 Height：主题模板 Padding 9+边框 1 会吃掉 20px，
        // 写死高度一旦小于「文字行高+20」就把字上下切掉（0.7.191 真机切字根因）。
        var b = new Button
        {
            Content = text,
            MinWidth = 150,
            MinHeight = 36,
            Padding = new Thickness(12, 4, 12, 4),
            FontSize = 14,
            Margin = new Thickness(0, 0, 9, 0),
            FocusVisualStyle = null,
        };

        if (Theme.Ghost is { } ghost)
        {
            b.Style = ghost;
        }

        b.Click += (_, _) => onClick();
        return b;
    }

    /// <summary>行动钮：主钮蓝、黑名单红、关闭是幽灵钮。只给 MinHeight：模板 Padding+边框吃 20px，写死 Height 会切字。</summary>
    private static Button Push(string text, RoutedEventHandler onClick, double width,
        bool primary = false, bool ghost = false, double height = 40, bool danger = false)
    {
        var b = new Button
        {
            Content = text,
            MinWidth = width,
            MinHeight = height,
            Padding = new Thickness(12, 4, 12, 4),
            FontSize = 14,
            Margin = new Thickness(0, 0, 9, 0),
            FontWeight = primary ? FontWeights.SemiBold : FontWeights.Normal,
            FocusVisualStyle = null,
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

        return b;
    }
}
