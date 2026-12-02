using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using SkillTimer.Core;

namespace SkillTimer;

/// <summary>
/// 角色与物品数据更新日志窗口：展示每次自动/手动更新的时间与导入内容明细。
/// </summary>
internal sealed class DataUpdateLogDialog : Window
{
    private static readonly Brush Text = Theme.Text ?? new SolidColorBrush(Color.FromRgb(0xE8, 0xEB, 0xF4));
    private static readonly Brush Dim = Theme.Label ?? new SolidColorBrush(Color.FromRgb(0xAA, 0xB3, 0xC8));
    private static readonly Brush Hint = Theme.Hint ?? new SolidColorBrush(Color.FromRgb(0x7D, 0x86, 0x9C));
    private static readonly Brush Good = Theme.Yellow ?? new SolidColorBrush(Color.FromRgb(0xF0, 0xC8, 0x6A));
    private static readonly Brush CardBg = Theme.Card ?? new SolidColorBrush(Color.FromRgb(0x23, 0x28, 0x38));
    private static readonly Brush CardBorder = Theme.CardBorder ?? new SolidColorBrush(Color.FromRgb(0x33, 0x3C, 0x52));
    private static readonly Brush MantleBg = Theme.Mantle ?? new SolidColorBrush(Color.FromRgb(0x17, 0x1A, 0x26));
    private static readonly Brush BadgeAutoBg = new SolidColorBrush(Color.FromRgb(0x25, 0x37, 0x57));
    private static readonly Brush BadgeManualBg = new SolidColorBrush(Color.FromRgb(0x2D, 0x33, 0x46));

    private readonly string _configPath;
    private readonly Func<bool> _isAutoEnabled;
    private readonly TextBlock _subtitle = new();
    private readonly StackPanel _listPanel = new();

    public event Action? Cleared;

    public DataUpdateLogDialog(string configPath, Func<bool> isAutoEnabled)
    {
        _configPath = configPath;
        _isAutoEnabled = isAutoEnabled;

        Title = "数据更新日志";
        Width = 600;
        Height = 460;
        MinWidth = 500;
        MinHeight = 360;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        ResizeMode = ResizeMode.CanResize;
        ShowInTaskbar = false;
        Topmost = true;
        Theme.Paint(this);

        var root = new Grid { Margin = new Thickness(22, 18, 22, 18) };
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var head = new StackPanel { Margin = new Thickness(0, 0, 0, 12) };
        head.Children.Add(new TextBlock
        {
            Text = "角色与物品数据更新日志",
            Foreground = Text,
            FontSize = 18,
            FontWeight = FontWeights.SemiBold,
        });
        _subtitle.Foreground = Hint;
        _subtitle.FontSize = 12.5;
        _subtitle.Margin = new Thickness(0, 4, 0, 0);
        head.Children.Add(_subtitle);
        Grid.SetRow(head, 0);
        root.Children.Add(head);

        var scrollBorder = new Border
        {
            Background = MantleBg,
            BorderBrush = CardBorder,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(12, 10, 12, 10),
            Child = new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Content = _listPanel,
            },
        };
        Grid.SetRow(scrollBorder, 1);
        root.Children.Add(scrollBorder);

        var footer = new Grid { Margin = new Thickness(0, 14, 0, 0) };
        footer.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        footer.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        footer.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var clearBtn = new Button
        {
            Content = "清空日志",
            MinWidth = 92,
            Height = 36,
            FontSize = 13,
            Padding = new Thickness(14, 0, 14, 0),
        };
        if (Theme.Ghost is { } g1) clearBtn.Style = g1;
        clearBtn.Click += (_, _) =>
        {
            var answer = MessageBox.Show(this, "确定清空所有历史更新日志记录？（不影响下次 24 小时检查时间）",
                "清空更新日志", MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (answer != MessageBoxResult.Yes) return;

            DataUpdateHistory.ClearEntries(_configPath);
            Refresh();
            Cleared?.Invoke();
        };
        Grid.SetColumn(clearBtn, 0);
        footer.Children.Add(clearBtn);

        var closeBtn = new Button
        {
            Content = "关闭",
            MinWidth = 88,
            Height = 36,
            FontSize = 13,
            Padding = new Thickness(16, 0, 16, 0),
        };
        if (Theme.Primary is { } p) closeBtn.Style = p;
        closeBtn.Click += (_, _) => Close();
        Grid.SetColumn(closeBtn, 2);
        footer.Children.Add(closeBtn);

        Grid.SetRow(footer, 2);
        root.Children.Add(footer);

        Content = root;
        Theme.AttachChrome(this);

        Refresh();
    }

    public void Refresh()
    {
        var state = DataUpdateHistory.Load(_configPath);
        var autoText = _isAutoEnabled() ? "已开启（每 24 小时后台检查并默认导入）" : "已关闭";
        var lastText = state.LastCheckUtc.HasValue
            ? state.LastCheckUtc.Value.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)
            : "尚未执行过";
        _subtitle.Text = $"自动更新：{autoText}  ·  上次检查：{lastText}";

        _listPanel.Children.Clear();
        if (state.Entries.Count == 0)
        {
            _listPanel.Children.Add(new TextBlock
            {
                Text = "暂无更新记录。开启自动更新或点击「检查更新」后，每次检查时间与导入内容会记录在这里。",
                Foreground = Hint,
                FontSize = 13,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(4, 10, 4, 10),
            });
            return;
        }

        foreach (var entry in state.Entries)
        {
            _listPanel.Children.Add(BuildEntryCard(entry));
        }
    }

    private static UIElement BuildEntryCard(DataUpdateLogEntry entry)
    {
        var stack = new StackPanel();

        var top = new Grid();
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var isAuto = entry.Trigger.Contains("自动", StringComparison.Ordinal);
        var badge = new Border
        {
            Background = isAuto ? BadgeAutoBg : BadgeManualBg,
            CornerRadius = new CornerRadius(5),
            Padding = new Thickness(8, 2, 8, 2),
            Margin = new Thickness(0, 0, 8, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock
            {
                Text = string.IsNullOrWhiteSpace(entry.Trigger) ? "更新" : entry.Trigger,
                Foreground = Text,
                FontSize = 11.5,
                FontWeight = FontWeights.Medium,
            },
        };
        Grid.SetColumn(badge, 0);
        top.Children.Add(badge);

        var timeTb = new TextBlock
        {
            Text = entry.Time,
            Foreground = Dim,
            FontSize = 12,
            FontFamily = new FontFamily("Consolas, Microsoft YaHei UI"),
            VerticalAlignment = VerticalAlignment.Center,
        };
        Grid.SetColumn(timeTb, 1);
        top.Children.Add(timeTb);

        var hasNew = entry.AddedCharacters.Count > 0 || entry.AddedItems.Count > 0;
        var sumTb = new TextBlock
        {
            Text = entry.Summary,
            Foreground = hasNew ? Good : Hint,
            FontSize = 12.5,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
            Margin = new Thickness(10, 0, 0, 0),
        };
        Grid.SetColumn(sumTb, 2);
        top.Children.Add(sumTb);

        stack.Children.Add(top);

        if (entry.AddedCharacters.Count > 0)
        {
            var charsPanel = new StackPanel { Margin = new Thickness(2, 8, 0, 0) };
            charsPanel.Children.Add(new TextBlock
            {
                Text = $"新增角色（{entry.AddedCharacters.Count}）：",
                Foreground = Text,
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                Margin = new Thickness(0, 0, 0, 3),
            });
            foreach (var ch in entry.AddedCharacters)
            {
                charsPanel.Children.Add(new TextBlock
                {
                    Text = "  + " + ch,
                    Foreground = Dim,
                    FontSize = 12,
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(0, 1, 0, 1),
                });
            }
            stack.Children.Add(charsPanel);
        }

        if (entry.AddedItems.Count > 0)
        {
            var itemsPanel = new StackPanel { Margin = new Thickness(2, 6, 0, 0) };
            itemsPanel.Children.Add(new TextBlock
            {
                Text = $"新增物品（{entry.AddedItems.Count}）：",
                Foreground = Text,
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                Margin = new Thickness(0, 0, 0, 3),
            });
            itemsPanel.Children.Add(new TextBlock
            {
                Text = "  + " + string.Join("、", entry.AddedItems),
                Foreground = Dim,
                FontSize = 12,
                TextWrapping = TextWrapping.Wrap,
                LineHeight = 18,
            });
            stack.Children.Add(itemsPanel);
        }

        return new Border
        {
            Background = CardBg,
            BorderBrush = CardBorder,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(12, 9, 12, 9),
            Margin = new Thickness(0, 0, 0, 8),
            Child = stack,
        };
    }
}
