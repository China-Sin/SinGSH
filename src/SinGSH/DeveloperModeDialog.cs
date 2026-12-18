using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using SinGSH.Core;

namespace SinGSH;

internal enum DeveloperSection
{
    ClickCoords = 0,
    AutoPickParams = 1,
    PartyRegion = 2,
}

/// <summary>
/// 按功能拆分的高级配置窗：F 点击坐标 / 自动拾取参数与区域 / 队伍识别区域。
/// 每次按指定功能单页打开，不再混合多页签；保存后立即应用。
/// </summary>
internal sealed class DeveloperModeDialog : Window
{
    private static Brush Text => Theme.Text ?? new SolidColorBrush(Color.FromRgb(0xE8, 0xEB, 0xF4));
    private static Brush Dim => Theme.Label ?? new SolidColorBrush(Color.FromRgb(0xAA, 0xB3, 0xC8));
    private static Brush Bad => Theme.Red ?? new SolidColorBrush(Color.FromRgb(0xF0, 0x7A, 0x7A));
    private static Brush CardBg => Theme.Card ?? new SolidColorBrush(Color.FromRgb(0x23, 0x28, 0x38));
    private static Brush CardBorder => Theme.CardBorder ?? new SolidColorBrush(Color.FromRgb(0x33, 0x3C, 0x52));
    private static Brush Hint => Theme.Hint ?? new SolidColorBrush(Color.FromRgb(0x7D, 0x86, 0x9C));
    private static Brush Good => Theme.Yellow ?? new SolidColorBrush(Color.FromRgb(0xF0, 0xC8, 0x6A));

    private readonly string _configPath;
    private readonly Overlay _overlay;
    private readonly DeveloperSection _section;
    private readonly int _fastPollIntervalMs;

    private readonly List<FClickAnchor> _anchors;
    private List<FClickAnchor> _savedSnapshot;
    private readonly ListBox _list = new();
    private readonly TextBox _interval = Field();
    private readonly TextBox _threshold = Field();
    private readonly TextBox _sameName = Field();
    private readonly TextBox _yDecrease = Field();
    private readonly TextBox _ppSuppress = Field();
    private readonly TextBox _idle = Field();
    private readonly TextBox _active = Field();
    private readonly TextBox _fHold = Field();
    private readonly TextBox _keycapLost = Field();
    private readonly TextBox _samePos = Field();
    private readonly TextBox _movePx = Field();
    private readonly TextBox _fastInterval = Field();
    private readonly TextBox _fastHold = Field();
    private readonly TextBox _fastCount = Field();
    private readonly TextBox _scanLeft = Field();
    private readonly TextBox _scanTop = Field();
    private readonly TextBox _scanWidth = Field();
    private readonly TextBox _scanHeight = Field();
    private readonly TextBox _partyRight = Field();
    private readonly TextBox _partyWidth = Field();
    private readonly TextBox _partyHeight = Field();
    private readonly TextBox _partyFirstRow = Field();
    private readonly TextBox _partyRowStep = Field();
    private readonly TextBox _partyBadgeX = Field();
    private readonly TextBox _partyBadgeY = Field();
    private readonly TextBox _partyBadgeW = Field();
    private readonly TextBox _partyBadgeH = Field();
    private readonly CheckBox _preview = new();
    private readonly CheckBox _clickConfirm = new();
    private readonly CheckBox _scanRegionPreview = new();
    private readonly CheckBox _partyRegionPreview = new();
    private readonly Grid _clickPage = new();
    private readonly Grid _autoPage = new();
    private readonly Grid _partyPage = new();
    private readonly TextBlock _status = new();
    private Button? _dragBtn;
    private Button? _resetAnchorsBtn;
    private Button? _resetParamsBtn;
    private Button? _resetPartyBtn;
    private bool _dragOn;
    private bool _rightClickedItem;
    private bool _updatingPartyFields;
    private bool _updatingScanFields;

    /// <summary>保存成功后通知宿主重载配置，F 间隔/识别度/坐标立即生效。</summary>
    public event Action? Saved;

    public DeveloperModeDialog(string configPath, Settings settings, Overlay overlay,
        DeveloperSection section = DeveloperSection.ClickCoords)
    {
        _configPath = configPath;
        _overlay = overlay;
        _section = section;
        _fastPollIntervalMs = settings.AutoPickFastPollIntervalMs;
        _anchors = FClickAnchors.Effective(settings.FClickAnchors);
        _savedSnapshot = _anchors.Select(a => a.Clone()).ToList();

        var (winTitle, subTitle, initHeight, minHeight) = section switch
        {
            DeveloperSection.AutoPickParams => ("自动拾取参数与识别区域", "底层拾取节拍、防误触保护与画面识别范围 · 保存即生效", 670d, 560d),
            DeveloperSection.PartyRegion => ("队伍识别区域设置", "右侧 4 行角色名字框 + 1~4 号位数字方块区（相对窗口高度） · 保存即生效", 580d, 560d),
            _ => ("F 点击坐标设置", "右键列表新建/改名/删除，解锁后可在游戏画面直接拖圈微调", 510d, 440d),
        };

        Title = winTitle;
        Width = 760;
        Height = initHeight;
        MinWidth = 680;
        MinHeight = minHeight;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        ResizeMode = ResizeMode.CanResize;
        ShowInTaskbar = false;
        Topmost = true;
        Theme.Paint(this);

        FillParams(AutoPickTuning.FromSettings(settings));
        FillScanRegion(AutoPickScanRegion.Effective(settings.AutoPickRegion));
        FillPartyRegion(PartyScanRegion.Effective(settings.PartyScan));
        _interval.TextAlignment = TextAlignment.Left;
        _threshold.TextAlignment = TextAlignment.Left;

        _preview.Content = CheckText("在游戏画面上显示所有坐标");
        _preview.FontSize = 13;
        _preview.IsChecked = false;
        _preview.VerticalAlignment = VerticalAlignment.Center;
        _preview.Checked += (_, _) => UpdatePreview();
        _preview.Unchecked += (_, _) =>
        {
            if (_dragOn)
            {
                // 解锁中取消预览 ⇒ 没圈可拖，先锁回穿透，别留一个看不见的可点遮罩
                LockDrag();
                return;
            }

            UpdatePreview();
        };

        _clickConfirm.Content = CheckText("启用 F 键自动点击确认");
        _clickConfirm.FontSize = 13;
        _clickConfirm.IsChecked = settings.FClickConfirm;
        _clickConfirm.VerticalAlignment = VerticalAlignment.Center;
        _clickConfirm.Margin = new Thickness(0, 8, 0, 0);

        _scanRegionPreview.Content = CheckText("在游戏画面显示识别区域（青=总区 / 黄=F 键帽带 / 绿=文字截取宽）");
        _scanRegionPreview.FontSize = 13;
        _scanRegionPreview.IsChecked = false;
        _scanRegionPreview.VerticalAlignment = VerticalAlignment.Center;
        _scanRegionPreview.Margin = new Thickness(0, 4, 0, 4);
        _scanRegionPreview.Checked += (_, _) => UpdateScanPreview();
        _scanRegionPreview.Unchecked += (_, _) => _overlay.SetDeveloperScanRegion(null);

        foreach (var box in new[] { _scanLeft, _scanTop, _scanWidth, _scanHeight })
        {
            box.TextChanged += (_, _) =>
            {
                if (!_updatingScanFields && _scanRegionPreview.IsChecked == true)
                {
                    UpdateScanPreview();
                }
            };
        }

        _partyRegionPreview.Content = CheckText("在游戏画面显示紫色 4 行名字识别框（改数值实时联动）");
        _partyRegionPreview.FontSize = 13;
        _partyRegionPreview.IsChecked = false;
        _partyRegionPreview.VerticalAlignment = VerticalAlignment.Center;
        _partyRegionPreview.Margin = new Thickness(0, 4, 0, 6);
        _partyRegionPreview.Checked += (_, _) => UpdatePartyPreview();
        _partyRegionPreview.Unchecked += (_, _) => _overlay.SetDeveloperPartyRegion(null);

        foreach (var box in new[] { _partyRight, _partyWidth, _partyHeight, _partyFirstRow, _partyRowStep,
            _partyBadgeX, _partyBadgeY, _partyBadgeW, _partyBadgeH })
        {
            box.TextChanged += (_, _) =>
            {
                if (!_updatingPartyFields && _partyRegionPreview.IsChecked == true)
                {
                    UpdatePartyPreview();
                }
            };
        }

        var root = new Grid { Margin = new Thickness(22, 16, 22, 16) };
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var head = new StackPanel { Margin = new Thickness(0, 0, 0, 12) };
        head.Children.Add(new TextBlock
        {
            Text = winTitle,
            Foreground = Text,
            FontSize = 19,
            FontWeight = FontWeights.SemiBold,
        });
        head.Children.Add(new TextBlock
        {
            Text = subTitle,
            Foreground = Hint,
            FontSize = 12.5,
            Margin = new Thickness(0, 4, 0, 0),
        });
        Grid.SetRow(head, 0);
        root.Children.Add(head);

        var body = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
        };

        var listCard = Card(BuildListCard());
        listCard.VerticalAlignment = VerticalAlignment.Top;
        _clickPage.Children.Add(listCard);
        _autoPage.Children.Add(BuildParamsCard());
        _partyPage.Children.Add(BuildPartyCard());

        var pages = new Grid();
        pages.Children.Add(_clickPage);
        pages.Children.Add(_autoPage);
        pages.Children.Add(_partyPage);
        body.Content = pages;
        Grid.SetRow(body, 1);
        root.Children.Add(body);

        root.Children.Add(BuildFooter());
        ShowPage((int)section);

        Content = root;
        Theme.AttachChrome(this);

        Loaded += (_, _) =>
        {
            RefreshList(_anchors.Count > 0 ? 0 : -1);
            UpdatePreview();
        };

        Closed += (_, _) =>
        {
            _overlay.SetDeveloperDrag(false);
            _overlay.SetDeveloperAnchors(null);
            _overlay.SetDeveloperScanRegion(null);
            _overlay.SetDeveloperPartyRegion(null);
        };
    }

    private void ShowPage(int tabIndex)
    {
        if (tabIndex != 0 && _dragOn)
        {
            ToggleDrag();   // 切出坐标页就锁回去，别让遮罩一直占着鼠标
        }

        _clickPage.Visibility = tabIndex == 0 ? Visibility.Visible : Visibility.Collapsed;
        _autoPage.Visibility = tabIndex == 1 ? Visibility.Visible : Visibility.Collapsed;
        _partyPage.Visibility = tabIndex == 2 ? Visibility.Visible : Visibility.Collapsed;

        if (_resetAnchorsBtn is not null)
        {
            _resetAnchorsBtn.Visibility = tabIndex == 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        if (_resetParamsBtn is not null)
        {
            _resetParamsBtn.Visibility = tabIndex == 1 ? Visibility.Visible : Visibility.Collapsed;
        }

        if (_resetPartyBtn is not null)
        {
            _resetPartyBtn.Visibility = tabIndex == 2 ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    private void FillPartyRegion(PartyScanRegion r)
    {
        _updatingPartyFields = true;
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
            _updatingPartyFields = false;
        }

        if (_partyRegionPreview.IsChecked == true)
        {
            UpdatePartyPreview();
        }
    }

    private bool TryReadPartyRegion(out PartyScanRegion region)
    {
        region = PartyScanRegion.Default;
        if (!TryParseDoubleQuiet(_partyRight, 0.01, 0.60, out var right)) return false;
        if (!TryParseDoubleQuiet(_partyWidth, 0.03, 0.45, out var width)) return false;
        if (!TryParseDoubleQuiet(_partyHeight, 0.015, 0.20, out var height)) return false;
        if (!TryParseDoubleQuiet(_partyFirstRow, 0.03, 0.70, out var firstRow)) return false;
        if (!TryParseDoubleQuiet(_partyRowStep, 0.02, 0.25, out var rowStep)) return false;
        if (!TryParseDoubleQuiet(_partyBadgeX, 0.01, 0.25, out var badgeX)) return false;
        if (!TryParseDoubleQuiet(_partyBadgeY, -0.08, 0.08, out var badgeY)) return false;
        if (!TryParseDoubleQuiet(_partyBadgeW, 0.008, 0.08, out var badgeW)) return false;
        if (!TryParseDoubleQuiet(_partyBadgeH, 0.008, 0.08, out var badgeH)) return false;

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

    private static bool TryParseDoubleQuiet(TextBox box, double min, double max, out double value)
        => (double.TryParse(box.Text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out value)
            || double.TryParse(box.Text.Trim(), NumberStyles.Float, CultureInfo.CurrentCulture, out value))
           && value >= min && value <= max;

    private void UpdatePartyPreview()
    {
        if (_partyRegionPreview.IsChecked == true && TryReadPartyRegion(out var r))
        {
            _overlay.SetDeveloperPartyRegion(r);
        }
        else if (_partyRegionPreview.IsChecked != true)
        {
            _overlay.SetDeveloperPartyRegion(null);
        }
    }

    private void NudgeParty(TextBox box, double delta, double min, double max)
    {
        if (!TryParseDoubleQuiet(box, min, max, out var cur))
        {
            return;
        }

        var next = Math.Round(Math.Clamp(cur + delta, min, max), 6);
        box.Text = next.ToString("0.######", CultureInfo.InvariantCulture);
        if (_partyRegionPreview.IsChecked != true)
        {
            _partyRegionPreview.IsChecked = true;
        }
        else
        {
            UpdatePartyPreview();
        }
    }

    private void RestoreDefaultPartyRegion()
    {
        FillPartyRegion(PartyScanRegion.Default);
        Say("已重置队伍识别区域为默认值，点「保存并立即应用」生效。");
    }

    private void FillParams(AutoPickTuning tune)
    {
        _interval.Text = tune.PressCooldownMs.ToString(CultureInfo.InvariantCulture);
        _threshold.Text = tune.MatchThreshold.ToString("0.###", CultureInfo.InvariantCulture);
        _sameName.Text = tune.SameNameGuardMs.ToString(CultureInfo.InvariantCulture);
        _yDecrease.Text = tune.YDecreaseGuardMs.ToString(CultureInfo.InvariantCulture);
        _ppSuppress.Text = tune.PpSuppressAfterPressMs.ToString(CultureInfo.InvariantCulture);
        _idle.Text = tune.IdleIntervalMs.ToString(CultureInfo.InvariantCulture);
        _active.Text = tune.ActiveIntervalMs.ToString(CultureInfo.InvariantCulture);
        _fHold.Text = tune.FHoldMs.ToString(CultureInfo.InvariantCulture);
        _keycapLost.Text = tune.KeycapLostActiveMs.ToString(CultureInfo.InvariantCulture);
        _samePos.Text = tune.SamePosRetryMs.ToString(CultureInfo.InvariantCulture);
        _movePx.Text = tune.KeycapMoveThresholdPx.ToString(CultureInfo.InvariantCulture);
        _fastInterval.Text = tune.FastIntervalMs.ToString(CultureInfo.InvariantCulture);
        _fastHold.Text = tune.FastHoldMs.ToString(CultureInfo.InvariantCulture);
        _fastCount.Text = tune.FastCount.ToString(CultureInfo.InvariantCulture);
    }

    private void RestoreDefaultParams()
    {
        FillParams(new AutoPickTuning());
        FillScanRegion(AutoPickScanRegion.Default);
        Say("已重置为初始参数与识别区域，点「保存并立即应用」生效。");
    }

    private void FillScanRegion(AutoPickScanRegion r)
    {
        _updatingScanFields = true;
        try
        {
            _scanLeft.Text = r.LeftRatio.ToString("0.####", CultureInfo.InvariantCulture);
            _scanTop.Text = r.TopRatio.ToString("0.####", CultureInfo.InvariantCulture);
            _scanWidth.Text = r.WidthRatio.ToString("0.####", CultureInfo.InvariantCulture);
            _scanHeight.Text = r.HeightRatio.ToString("0.####", CultureInfo.InvariantCulture);
        }
        finally
        {
            _updatingScanFields = false;
        }

        if (_scanRegionPreview.IsChecked == true)
        {
            UpdateScanPreview();
        }
    }

    private bool TryReadScanRegion(out AutoPickScanRegion region)
    {
        region = AutoPickScanRegion.Default;
        if (!TryParseDoubleQuiet(_scanLeft, 0.05, 0.90, out var left)) return false;
        if (!TryParseDoubleQuiet(_scanTop, 0.02, 0.85, out var top)) return false;
        if (!TryParseDoubleQuiet(_scanWidth, 0.08, 0.55, out var width)) return false;
        if (!TryParseDoubleQuiet(_scanHeight, 0.10, 0.85, out var height)) return false;

        region = new AutoPickScanRegion
        {
            LeftRatio = left,
            TopRatio = top,
            WidthRatio = width,
            HeightRatio = height,
        }.Clamped();
        return true;
    }

    private void UpdateScanPreview()
    {
        if (_scanRegionPreview.IsChecked == true && TryReadScanRegion(out var r))
        {
            _overlay.SetDeveloperScanRegion(r);
        }
        else if (_scanRegionPreview.IsChecked != true)
        {
            _overlay.SetDeveloperScanRegion(null);
        }
    }

    private void NudgeScan(TextBox box, double delta, double min, double max)
    {
        if (!TryParseDoubleQuiet(box, min, max, out var cur))
        {
            return;
        }

        var next = Math.Round(Math.Clamp(cur + delta, min, max), 4);
        box.Text = next.ToString("0.####", CultureInfo.InvariantCulture);
        if (_scanRegionPreview.IsChecked != true)
        {
            _scanRegionPreview.IsChecked = true;
        }
        else
        {
            UpdateScanPreview();
        }
    }

    private UIElement BuildListCard()
    {
        var panel = new StackPanel();
        panel.Children.Add(SectionTitle("F 坐标（自动点击）"));

        var body = new Grid { Margin = new Thickness(0, 4, 0, 0) };
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(224) });

        _list.Height = 320;
        _list.Margin = new Thickness(0, 0, 14, 0);
        _list.FontFamily = new FontFamily("Consolas, Microsoft YaHei UI");
        _list.FontSize = 12.5;
        _list.Background = Theme.Mantle ?? new SolidColorBrush(Color.FromRgb(0x17, 0x1A, 0x26));
        _list.Foreground = Text;
        _list.BorderBrush = CardBorder;
        _list.BorderThickness = new Thickness(1);
        _list.Padding = new Thickness(8);
        _list.ContextMenu = BuildListContextMenu();
        _list.PreviewMouseRightButtonDown += (_, e) =>
        {
            var dep = e.OriginalSource as DependencyObject;
            while (dep is not null && dep is not ListBoxItem)
            {
                dep = VisualTreeHelper.GetParent(dep);
            }

            if (dep is ListBoxItem item)
            {
                item.IsSelected = true;
                _rightClickedItem = true;
            }
            else
            {
                _rightClickedItem = false;
            }
        };
        _list.MouseDoubleClick += (_, _) =>
        {
            if (_list.SelectedIndex >= 0)
            {
                RenameSelected();
            }
        };
        Grid.SetColumn(_list, 0);
        body.Children.Add(_list);

        var side = new StackPanel { VerticalAlignment = VerticalAlignment.Top };

        void SideBtn(Button b)
        {
            b.HorizontalAlignment = HorizontalAlignment.Stretch;
            b.MinHeight = 42;
            b.FontSize = 13;
            b.Margin = new Thickness(0, 0, 0, 10);
            side.Children.Add(b);
        }

        _dragBtn = Btn("解锁坐标位置", (_, _) => ToggleDrag(), ghost: true);
        SideBtn(_dragBtn);
        SideBtn(Btn("撤销当前修改", (_, _) => UndoChanges(), ghost: true));

        _preview.Margin = new Thickness(0, 18, 0, 0);
        _clickConfirm.Margin = new Thickness(0, 14, 0, 0);
        _preview.HorizontalAlignment = HorizontalAlignment.Stretch;
        _clickConfirm.HorizontalAlignment = HorizontalAlignment.Stretch;
        side.Children.Add(_preview);
        side.Children.Add(_clickConfirm);

        Grid.SetColumn(side, 1);
        body.Children.Add(side);

        panel.Children.Add(body);
        return panel;
    }

    private UIElement BuildParamsCard()
    {
        var card = Card(null);
        var panel = new StackPanel();
        panel.Children.Add(SectionTitle("自动拾取参数"));
        panel.Children.Add(HintText("开启快速连捡时仅使用「F 识别度」与下方「快速连捡」三项参数。"));
        panel.Children.Add(_scanRegionPreview);

        Grid MakeThreeColGrid(int rows)
        {
            var g = new Grid { Margin = new Thickness(0, 8, 0, 0) };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            for (var i = 0; i < rows; i++)
            {
                g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            }

            return g;
        }

        void Add(Grid g, int row, int col, string label, TextBox box)
        {
            var cell = new StackPanel { Margin = new Thickness(0, 0, 0, 10) };
            cell.Children.Add(Label(label));
            cell.Children.Add(box);
            Grid.SetRow(cell, row);
            Grid.SetColumn(cell, col * 2);
            g.Children.Add(cell);
        }

        // 普通自动拾取：按优先级（核心 → 防误触 → 扫描节拍与 OCR）排成 3 列
        var normalGrid = MakeThreeColGrid(4);
        Add(normalGrid, 0, 0, "F 间隔（ms，1~1000）", _interval);
        Add(normalGrid, 0, 1, "F 按住时长（ms，1~200）", _fHold);
        Add(normalGrid, 0, 2, "F 识别度（0.01~1）", _threshold);

        Add(normalGrid, 1, 0, "同名保护（ms，0~2000）", _sameName);
        Add(normalGrid, 1, 1, "Y 减少保护（ms，0~2000）", _yDecrease);
        Add(normalGrid, 1, 2, "Y 位移阈值（px，0~200）", _movePx);

        Add(normalGrid, 2, 0, "同位置重试（ms，100~5000）", _samePos);
        Add(normalGrid, 2, 1, "活动轮询间隔（ms，1~100）", _active);
        Add(normalGrid, 2, 2, "空闲轮询间隔（ms，5~500）", _idle);

        Add(normalGrid, 3, 0, "键帽丢失宽限（ms，0~500）", _keycapLost);
        Add(normalGrid, 3, 1, "PP 抑制窗口（ms，0~1000）", _ppSuppress);
        panel.Children.Add(normalGrid);

        // 快速连捡：保持在最下方，独立一行 3 列
        panel.Children.Add(new Border
        {
            Height = 1,
            Background = CardBorder,
            Margin = new Thickness(0, 4, 0, 12),
        });
        panel.Children.Add(SectionTitle("快速连捡"));

        var fastGrid = MakeThreeColGrid(1);
        Add(fastGrid, 0, 0, "快速连捡连按次数（次，1~50）", _fastCount);
        Add(fastGrid, 0, 1, "快速连捡 F 间隔（ms，1~200）", _fastInterval);
        Add(fastGrid, 0, 2, "快速连捡 F 保持时长（ms，1~200）", _fastHold);
        panel.Children.Add(fastGrid);

        // 自动拾取识别区域：可实时预览、微调位置与大小并保存
        panel.Children.Add(new Border
        {
            Height = 1,
            Background = CardBorder,
            Margin = new Thickness(0, 4, 0, 12),
        });
        panel.Children.Add(SectionTitle("识别区域位置与大小（0~1 窗口比例）"));

        var regionGrid = new Grid { Margin = new Thickness(0, 6, 0, 0) };
        for (var c = 0; c < 4; c++)
        {
            regionGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            if (c < 3)
            {
                regionGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(10) });
            }
        }
        regionGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        void AddRegion(int col, string label, TextBox box)
        {
            var cell = new StackPanel { Margin = new Thickness(0, 0, 0, 8) };
            cell.Children.Add(Label(label));
            cell.Children.Add(box);
            Grid.SetRow(cell, 0);
            Grid.SetColumn(cell, col * 2);
            regionGrid.Children.Add(cell);
        }

        AddRegion(0, "左沿 X（0.05~0.90）", _scanLeft);
        AddRegion(1, "顶沿 Y（0.02~0.85）", _scanTop);
        AddRegion(2, "区域宽度（0.08~0.55）", _scanWidth);
        AddRegion(3, "区域高度（0.10~0.85）", _scanHeight);
        panel.Children.Add(regionGrid);

        var nudgeWrap = new WrapPanel { Margin = new Thickness(0, 2, 0, 0) };
        void NudgeBtn(string text, Action act)
        {
            var b = Btn(text, (_, _) => act(), ghost: true);
            b.MinWidth = 68;
            b.MinHeight = 32;
            b.FontSize = 12.5;
            b.Margin = new Thickness(0, 0, 8, 6);
            nudgeWrap.Children.Add(b);
        }

        NudgeBtn("← 左移", () => NudgeScan(_scanLeft, -0.005, 0.05, 0.90));
        NudgeBtn("→ 右移", () => NudgeScan(_scanLeft, +0.005, 0.05, 0.90));
        NudgeBtn("↑ 上移", () => NudgeScan(_scanTop, -0.005, 0.02, 0.85));
        NudgeBtn("↓ 下移", () => NudgeScan(_scanTop, +0.005, 0.02, 0.85));
        NudgeBtn("加宽", () => NudgeScan(_scanWidth, +0.005, 0.08, 0.55));
        NudgeBtn("缩窄", () => NudgeScan(_scanWidth, -0.005, 0.08, 0.55));
        NudgeBtn("加高", () => NudgeScan(_scanHeight, +0.01, 0.10, 0.85));
        NudgeBtn("压扁", () => NudgeScan(_scanHeight, -0.01, 0.10, 0.85));
        panel.Children.Add(nudgeWrap);

        card.Child = panel;
        card.Margin = new Thickness(0, 0, 0, 0);
        return card;
    }

    private UIElement BuildPartyCard()
    {
        var card = Card(null);
        var panel = new StackPanel();
        panel.Children.Add(SectionTitle("队伍名字与右侧 1~4 方块识别区域"));
        panel.Children.Add(HintText("勾选预览后微调紫色框套住 4 个角色名字、青色框套住右侧 1/2/3/4 数字方块，再点保存。"));
        panel.Children.Add(_partyRegionPreview);

        var grid = new Grid { Margin = new Thickness(0, 8, 0, 0) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        void Add(int row, int col, string label, TextBox box)
        {
            var cell = new StackPanel { Margin = new Thickness(0, 0, 0, 10) };
            cell.Children.Add(Label(label));
            cell.Children.Add(box);
            Grid.SetRow(cell, row);
            Grid.SetColumn(cell, col * 2);
            grid.Children.Add(cell);
        }

        Add(0, 0, "右沿距右缘（0.01~0.60）", _partyRight);
        Add(0, 1, "识别框宽度（0.03~0.45）", _partyWidth);
        Add(0, 2, "单行框高度（0.015~0.20）", _partyHeight);
        Add(1, 0, "第 1 行中心 Y（0.03~0.70）", _partyFirstRow);
        Add(1, 1, "相邻行距（0.02~0.25）", _partyRowStep);
        Add(2, 0, "方块距名字右沿（0.01~0.25）", _partyBadgeX);
        Add(2, 1, "方块垂直偏移（-0.08~0.08）", _partyBadgeY);
        Add(2, 2, "方块宽度（0.008~0.08）", _partyBadgeW);
        Add(3, 0, "方块高度（0.008~0.08）", _partyBadgeH);
        panel.Children.Add(grid);

        panel.Children.Add(new Border
        {
            Height = 1,
            Background = CardBorder,
            Margin = new Thickness(0, 6, 0, 12),
        });
        panel.Children.Add(Label("快捷微调（每次 ±0.002，实时在游戏画面上移动紫色框）："));

        var nudgeWrap = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
        void Nudge(string text, Action act)
        {
            var b = Btn(text, (_, _) => act(), ghost: true);
            b.MinWidth = 72;
            b.MinHeight = 34;
            b.FontSize = 12.5;
            b.Margin = new Thickness(0, 0, 8, 8);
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
        panel.Children.Add(nudgeWrap);

        card.Child = panel;
        card.Margin = new Thickness(0, 0, 0, 0);
        return card;
    }

    private UIElement BuildFooter()
    {
        var row = new Grid { Margin = new Thickness(0, 14, 0, 0) };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var leftReset = new Grid();
        _resetAnchorsBtn = Btn("重置初始坐标", (_, _) => RestoreBuiltins(), ghost: true);
        _resetAnchorsBtn.MinWidth = 116;
        _resetParamsBtn = Btn("重置初始参数", (_, _) => RestoreDefaultParams(), ghost: true);
        _resetParamsBtn.MinWidth = 116;
        _resetParamsBtn.Visibility = Visibility.Collapsed;
        _resetPartyBtn = Btn("重置队伍区域", (_, _) => RestoreDefaultPartyRegion(), ghost: true);
        _resetPartyBtn.MinWidth = 116;
        _resetPartyBtn.Visibility = Visibility.Collapsed;
        leftReset.Children.Add(_resetAnchorsBtn);
        leftReset.Children.Add(_resetParamsBtn);
        leftReset.Children.Add(_resetPartyBtn);
        Grid.SetColumn(leftReset, 0);
        row.Children.Add(leftReset);

        _status.Foreground = Hint;
        _status.FontSize = 13;
        _status.TextWrapping = TextWrapping.Wrap;
        _status.VerticalAlignment = VerticalAlignment.Center;
        _status.Margin = new Thickness(16, 0, 16, 0);
        Grid.SetColumn(_status, 1);
        row.Children.Add(_status);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal };
        var save = Btn("保存并立即应用", (_, _) => Save(), primary: true);
        save.MinWidth = 132;
        var close = Btn("关闭", (_, _) => Close(), ghost: true);
        close.MinWidth = 70;
        close.Margin = new Thickness(9, 0, 0, 0);
        buttons.Children.Add(save);
        buttons.Children.Add(close);
        Grid.SetColumn(buttons, 2);
        row.Children.Add(buttons);
        Grid.SetRow(row, 2);
        return row;
    }

    private void AddAnchor()
    {
        var anchor = new FClickAnchor
        {
            Name = UniqueName("未命名"),
            X = 0.5,
            Y = 0.5,
            Search = 40,
            MinGold = FClickAnchors.UnifiedMinGold,
            MaxGold = FClickAnchors.UnifiedMaxGold,
            MaxBox = FClickAnchors.UnifiedMaxBox,
        };

        _anchors.Add(anchor);
        RefreshList(_anchors.Count - 1);
        Say($"已新增「{anchor.Name}」在屏幕中心，右键或双击列表可改名，解锁后拖圈改位置；记得保存。");
    }

    private ContextMenu BuildListContextMenu()
    {
        var menuTemplate = new ControlTemplate(typeof(ContextMenu));
        var menuBorder = new FrameworkElementFactory(typeof(Border));
        menuBorder.SetValue(Border.BackgroundProperty, CardBg);
        menuBorder.SetValue(Border.BorderBrushProperty, CardBorder);
        menuBorder.SetValue(Border.BorderThicknessProperty, new Thickness(1));
        menuBorder.SetValue(Border.CornerRadiusProperty, new CornerRadius(8));
        menuBorder.SetValue(Border.PaddingProperty, new Thickness(4));
        var presenter = new FrameworkElementFactory(typeof(ItemsPresenter));
        menuBorder.AppendChild(presenter);
        menuTemplate.VisualTree = menuBorder;

        var hoverBg = Theme.Surface0 ?? CardBorder;

        MenuItem MakeItem(string header, Brush foreground, RoutedEventHandler onClick)
        {
            var itemTemplate = new ControlTemplate(typeof(MenuItem));
            var border = new FrameworkElementFactory(typeof(Border));
            border.Name = "Bd";
            border.SetValue(Border.BackgroundProperty, Brushes.Transparent);
            border.SetValue(Border.CornerRadiusProperty, new CornerRadius(5));
            border.SetValue(Border.PaddingProperty, new Thickness(14, 7, 22, 7));

            var text = new FrameworkElementFactory(typeof(ContentPresenter));
            text.SetValue(ContentPresenter.ContentSourceProperty, "Header");
            text.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
            border.AppendChild(text);
            itemTemplate.VisualTree = border;

            var highlight = new Trigger { Property = MenuItem.IsHighlightedProperty, Value = true };
            highlight.Setters.Add(new Setter(Border.BackgroundProperty, hoverBg, "Bd"));
            itemTemplate.Triggers.Add(highlight);

            var mi = new MenuItem
            {
                Header = header,
                Foreground = foreground,
                FontSize = 13,
                Template = itemTemplate,
            };
            mi.Click += onClick;
            return mi;
        }

        var menu = new ContextMenu
        {
            Template = menuTemplate,
            HasDropShadow = true,
        };

        var addItem = MakeItem("新建", Text, (_, _) => AddAnchor());
        var renameItem = MakeItem("重命名", Text, (_, _) => RenameSelected());
        var deleteItem = MakeItem("删除", Bad, (_, _) => DeleteSelected());

        menu.Items.Add(addItem);
        menu.Items.Add(renameItem);
        menu.Items.Add(deleteItem);

        menu.Opened += (_, _) =>
        {
            var onItem = _rightClickedItem && _list.SelectedIndex >= 0 && _list.SelectedIndex < _anchors.Count;
            addItem.Visibility = onItem ? Visibility.Collapsed : Visibility.Visible;
            renameItem.Visibility = onItem ? Visibility.Visible : Visibility.Collapsed;
            deleteItem.Visibility = onItem ? Visibility.Visible : Visibility.Collapsed;
        };
        return menu;
    }

    private void RenameSelected()
    {
        var index = _list.SelectedIndex;
        if (index < 0 || index >= _anchors.Count)
        {
            Say("先选中一个坐标再改名。", true);
            return;
        }

        var current = _anchors[index].Name;
        var next = PromptRename(current);
        if (next is null)
        {
            return;
        }

        next = next.Trim();
        if (next.Length == 0)
        {
            Say("坐标名称不能为空。", true);
            return;
        }

        for (var i = 0; i < _anchors.Count; i++)
        {
            if (i != index && string.Equals(_anchors[i].Name, next, StringComparison.Ordinal))
            {
                Say($"已存在同名坐标「{next}」，请换一个名字。", true);
                return;
            }
        }

        if (string.Equals(current, next, StringComparison.Ordinal))
        {
            return;
        }

        _anchors[index].Name = next;
        RefreshList(index);
        Say($"已将「{current}」改名为「{next}」，记得保存。");
    }

    private string? PromptRename(string currentName)
    {
        var dlg = new Window
        {
            Title = "修改坐标名称",
            Owner = this,
            Width = 360,
            Height = 190,
            ResizeMode = ResizeMode.NoResize,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ShowInTaskbar = false,
            Topmost = true,
        };
        Theme.Paint(dlg);

        var root = new StackPanel { Margin = new Thickness(20, 16, 20, 16) };
        root.Children.Add(Label("请输入新的坐标名称："));

        var box = Field();
        box.Text = currentName;
        box.Margin = new Thickness(0, 8, 0, 14);
        root.Children.Add(box);

        string? result = null;
        var btns = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
        };
        var ok = Btn("确定", (_, _) =>
        {
            result = box.Text;
            dlg.DialogResult = true;
            dlg.Close();
        }, primary: true);
        ok.MinWidth = 84;
        ok.MinHeight = 36;
        ok.IsDefault = true;

        var cancel = Btn("取消", (_, _) =>
        {
            dlg.DialogResult = false;
            dlg.Close();
        }, ghost: true);
        cancel.MinWidth = 72;
        cancel.MinHeight = 36;
        cancel.Margin = new Thickness(8, 0, 0, 0);
        cancel.IsCancel = true;

        btns.Children.Add(ok);
        btns.Children.Add(cancel);
        root.Children.Add(btns);

        dlg.Content = root;
        Theme.AttachChrome(dlg);
        dlg.Loaded += (_, _) =>
        {
            box.Focus();
            box.SelectAll();
        };

        return dlg.ShowDialog() == true ? result : null;
    }

    /// <summary>回到打开页面时（或上次保存后）的那份坐标，撤销拖动/新增/删除造成的改动；不点保存不会写回文件。</summary>
    private void UndoChanges()
    {
        if (_dragOn)
        {
            LockDrag();
        }

        _anchors.Clear();
        _anchors.AddRange(_savedSnapshot.Select(a => a.Clone()));
        RefreshList(_anchors.Count > 0 ? 0 : -1);
        Say("已撤销到上次保存的坐标；重新保存才会写回文件。");
    }

    private string UniqueName(string baseName)
    {
        if (_anchors.All(a => !string.Equals(a.Name, baseName, StringComparison.Ordinal)))
        {
            return baseName;
        }

        for (var n = 2; ; n++)
        {
            var candidate = $"{baseName} {n}";

            if (_anchors.All(a => !string.Equals(a.Name, candidate, StringComparison.Ordinal)))
            {
                return candidate;
            }
        }
    }

    /// <summary>
    /// 「解锁坐标位置」开关：解锁后遮罩层不再穿透鼠标，游戏画面上的圈可以按住拖到任意位置，
    /// 拖动结果直接写回 X/Y（点「保存并立即应用」落到配置）。再点一次锁回去。
    /// </summary>
    private void ToggleDrag()
    {
        if (_dragOn)
        {
            LockDrag();
            Say("已锁定坐标位置。");
            return;
        }

        UnlockDrag();
        Say("已解锁：直接在游戏画面上拖圈改位置，拖完点「保存并立即应用」。");
    }

    private void UnlockDrag()
    {
        _dragOn = true;

        if (_dragBtn is not null)
        {
            _dragBtn.Content = "已解锁坐标位置";
            if (Theme.Active is { } active)
            {
                _dragBtn.Style = active;
            }
        }

        if (_preview.IsChecked != true)
        {
            _preview.IsChecked = true;   // 没圈可拖，先把预览打开（勾上会自己 UpdatePreview）
        }

        Topmost = false;
        Topmost = true;   // 重新顶到遮罩之上，拖圈时这个窗口的按钮照样点得动
        _overlay.SetDeveloperDrag(true, OnAnchorDragged);
        UpdatePreview();
    }

    private void LockDrag()
    {
        _dragOn = false;

        if (_dragBtn is not null)
        {
            _dragBtn.Content = "解锁坐标位置";
            if (Theme.Ghost is { } ghost)
            {
                _dragBtn.Style = ghost;
            }
        }

        _overlay.SetDeveloperDrag(false);
        UpdatePreview();
    }

    /// <summary>
    /// 遮罩层拖圈回调：拖哪个圈就选中哪一行；松手（final）才刷新列表那一行。
    /// 拖动中改 ListBox 的 Items 会把选中项清掉，用户就得重新选中才能接着拖。
    /// </summary>
    private void OnAnchorDragged(int index, double x, double y, bool final)
    {
        if (index < 0 || index >= _anchors.Count)
        {
            return;
        }

        if (_list.SelectedIndex != index && index < _list.Items.Count)
        {
            // 拖哪个圈就把左边那行选中
            _list.SelectedIndex = index;
        }

        if (!final || index >= _list.Items.Count)
        {
            return;
        }

        var selected = _list.SelectedIndex;
        _list.Items[index] = Row(index);
        _list.SelectedIndex = selected;
    }

    private string Row(int index)
    {
        var anchor = _anchors[index];
        return string.Format(CultureInfo.InvariantCulture,
            "{0,-14}  X={1,7:0.0000}  Y={2,7:0.0000}", anchor.Name, anchor.X, anchor.Y);
    }

    private void DeleteSelected()
    {
        var index = _list.SelectedIndex;

        if (index < 0 || index >= _anchors.Count)
        {
            Say("先在左边选中一个坐标。", true);
            return;
        }

        var removed = _anchors[index];
        _anchors.RemoveAt(index);
        var next = Math.Min(index, _anchors.Count - 1);
        RefreshList(next);
        Say($"已删除「{removed.Name}」，记得保存。");
    }

    private void RestoreBuiltins()
    {
        var answer = MessageBox.Show(this,
            "会用内置 5 个 F 坐标覆盖当前列表（包括你新增/改过的坐标）。确定？",
            "重置初始坐标", MessageBoxButton.YesNo, MessageBoxImage.Question);

        if (answer != MessageBoxResult.Yes)
        {
            return;
        }

        _anchors.Clear();
        _anchors.AddRange(FClickAnchors.CloneDefaults());
        RefreshList(0);
        Say("已重置为初始坐标，记得保存。");
    }

    private void Save()
    {
        if (!TryInt(_interval, "F 间隔", 1, 1000, out var press)) return;
        if (!TryDouble(_threshold, "F 识别度", 0.01, 1.0, out var threshold)) return;
        if (!TryInt(_sameName, "同名保护", 0, 2000, out var sameName)) return;
        if (!TryInt(_yDecrease, "Y 减少保护", 0, 2000, out var yDecrease)) return;
        if (!TryInt(_ppSuppress, "PP 抑制窗口", 0, 1000, out var ppSuppress)) return;
        if (!TryInt(_idle, "空闲轮询间隔", 5, 500, out var idle)) return;
        if (!TryInt(_active, "活动轮询间隔", 1, 100, out var active)) return;
        if (!TryInt(_fHold, "F 按住时长", 1, 200, out var fHold)) return;
        if (!TryInt(_keycapLost, "键帽丢失宽限", 0, 500, out var keycapLost)) return;
        if (!TryInt(_samePos, "同位置重试", 100, 5000, out var samePos)) return;
        if (!TryInt(_movePx, "Y 位移阈值", 0, 200, out var movePx)) return;
        if (!TryInt(_fastCount, "快速连捡连按次数", 1, 50, out var fastCount)) return;
        if (!TryInt(_fastInterval, "快速连捡 F 间隔", 1, 200, out var fastInterval)) return;
        if (!TryInt(_fastHold, "快速连捡 F 保持时长", 1, 200, out var fastHold)) return;
        if (!TryDouble(_scanLeft, "自动拾取区域左沿 X", 0.05, 0.90, out var scanLeft)) return;
        if (!TryDouble(_scanTop, "自动拾取区域顶沿 Y", 0.02, 0.85, out var scanTop)) return;
        if (!TryDouble(_scanWidth, "自动拾取区域宽度", 0.08, 0.55, out var scanWidth)) return;
        if (!TryDouble(_scanHeight, "自动拾取区域高度", 0.10, 0.85, out var scanHeight)) return;
        if (!TryDouble(_partyRight, "队伍右沿距右缘", 0.01, 0.60, out var partyRight)) return;
        if (!TryDouble(_partyWidth, "队伍识别框宽度", 0.03, 0.45, out var partyWidth)) return;
        if (!TryDouble(_partyHeight, "队伍单行框高度", 0.015, 0.20, out var partyHeight)) return;
        if (!TryDouble(_partyFirstRow, "队伍第 1 行中心 Y", 0.03, 0.70, out var partyFirstRow)) return;
        if (!TryDouble(_partyRowStep, "队伍相邻行距", 0.02, 0.25, out var partyRowStep)) return;
        if (!TryDouble(_partyBadgeX, "方块距名字右沿", 0.01, 0.25, out var partyBadgeX)) return;
        if (!TryDouble(_partyBadgeY, "方块垂直偏移", -0.08, 0.08, out var partyBadgeY)) return;
        if (!TryDouble(_partyBadgeW, "方块宽度", 0.008, 0.08, out var partyBadgeW)) return;
        if (!TryDouble(_partyBadgeH, "方块高度", 0.008, 0.08, out var partyBadgeH)) return;

        // 列表里已有的坐标再统一校验一次，防止某个空名字混过去。
        foreach (var anchor in _anchors)
        {
            if (string.IsNullOrWhiteSpace(anchor.Name))
            {
                Say("列表里有空名称的坐标，先改掉再保存。", true);
                return;
            }
        }

        var tuning = new AutoPickTuning
        {
            PressCooldownMs = press,
            MatchThreshold = threshold,
            SameNameGuardMs = sameName,
            YDecreaseGuardMs = yDecrease,
            PpSuppressAfterPressMs = ppSuppress,
            IdleIntervalMs = idle,
            ActiveIntervalMs = active,
            FastPollIntervalMs = _fastPollIntervalMs,
            FHoldMs = fHold,
            KeycapLostActiveMs = keycapLost,
            SamePosRetryMs = samePos,
            KeycapMoveThresholdPx = movePx,
            FastIntervalMs = fastInterval,
            FastHoldMs = fastHold,
            FastCount = fastCount,
        };

        var autoPickRegion = new AutoPickScanRegion
        {
            LeftRatio = scanLeft,
            TopRatio = scanTop,
            WidthRatio = scanWidth,
            HeightRatio = scanHeight,
        }.Clamped();

        ConfigWriter.Result result;
        if (_section == DeveloperSection.AutoPickParams)
        {
            // 仅写自动拾取参数与区域，避免用旧快照覆盖同时在「CD 显示与识别区域」或 F 确认页改动过的配置
            result = ConfigWriter.WriteAutoPickParamsFile(_configPath, tuning, autoPickRegion);
        }
        else
        {
            var partyScan = new PartyScanRegion
            {
                RightRatio = partyRight,
                WidthRatio = partyWidth,
                HeightRatio = partyHeight,
                FirstRowRatio = partyFirstRow,
                RowStepRatio = partyRowStep,
                BadgeOffsetXRatio = partyBadgeX,
                BadgeOffsetYRatio = partyBadgeY,
                BadgeWidthRatio = partyBadgeW,
                BadgeHeightRatio = partyBadgeH,
            }.Clamped();

            result = ConfigWriter.WriteDeveloperFile(_configPath, tuning, _anchors,
                _clickConfirm.IsChecked == true, partyScan, autoPickRegion);
        }

        if (!result.Ok)
        {
            Say("保存失败：" + result.Error, true);
            return;
        }

        Saved?.Invoke();
        _savedSnapshot = _anchors.Select(a => a.Clone()).ToList();
        Say(_section == DeveloperSection.AutoPickParams
            ? "已保存并立即应用：自动拾取参数与识别区域。"
            : $"已保存并立即应用：14 项拾取参数 + 队伍识别区域 + {_anchors.Count} 个坐标。");
    }

    private bool TryInt(TextBox box, string label, int min, int max, out int value)
    {
        if (!int.TryParse(box.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out value)
            || value < min || value > max)
        {
            Say($"{label} 必须是 {min}~{max} 的整数。", true);
            box.Focus();
            return false;
        }

        return true;
    }

    private bool TryDouble(TextBox box, string label, double min, double max, out double value)
    {
        if ((!double.TryParse(box.Text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out value)
             && !double.TryParse(box.Text.Trim(), NumberStyles.Float, CultureInfo.CurrentCulture, out value))
            || value < min || value > max)
        {
            Say($"{label} 必须在 {min}~{max} 之间。", true);
            box.Focus();
            return false;
        }

        return true;
    }

    private void RefreshList(int selected)
    {
        _list.Items.Clear();

        for (var i = 0; i < _anchors.Count; i++)
        {
            _list.Items.Add(Row(i));
        }

        _list.SelectedIndex = selected >= 0 && selected < _list.Items.Count ? selected : -1;
        UpdatePreview();
    }

    private void UpdatePreview()
    {
        _overlay.SetDeveloperAnchors(_preview.IsChecked == true ? _anchors : null);
    }

    private void Say(string message, bool warn = false)
    {
        _status.Text = message;
        _status.Foreground = warn ? Bad : Good;
    }

    private static TextBox Field()
    {
        var b = new TextBox
        {
            MinHeight = 34,
            FontSize = 14,
            Margin = new Thickness(0, 5, 0, 0),
            VerticalContentAlignment = VerticalAlignment.Center,
            Background = Theme.Mantle ?? new SolidColorBrush(Color.FromRgb(0x17, 0x1A, 0x26)),
            Foreground = Text,
            BorderBrush = CardBorder,
            BorderThickness = new Thickness(1),
            Padding = new Thickness(8, 0, 8, 0),
        };

        if (Theme.Style("Box.Number") is { } style)
        {
            b.Style = style;
        }

        // 主题里的数字框是定宽 62；开发者模式的输入框要跟列一起拉伸。
        b.Width = double.NaN;
        b.HorizontalAlignment = HorizontalAlignment.Stretch;
        b.TextAlignment = TextAlignment.Left;
        return b;
    }

    private static TextBlock SectionTitle(string text) => new()
    {
        Text = text,
        Foreground = Text,
        FontSize = 15,
        FontWeight = FontWeights.SemiBold,
        Margin = new Thickness(0, 0, 0, 7),
    };

    private static TextBlock Label(string text) => new()
    {
        Text = text,
        Foreground = Dim,
        FontSize = 12.5,
        TextWrapping = TextWrapping.Wrap,
        Margin = new Thickness(0, 0, 0, 0),
    };

    private static TextBlock HintText(string text) => new()
    {
        Text = text,
        Foreground = Hint,
        FontSize = 12,
        TextWrapping = TextWrapping.Wrap,
        Margin = new Thickness(0, 0, 0, 3),
    };

    private static TextBlock CheckText(string text) => new()
    {
        Text = text,
        Foreground = Text,
        FontSize = 13,
        TextWrapping = TextWrapping.Wrap,
        LineHeight = 18,
    };

    private static Border Card(UIElement? child) => new()
    {
        Background = CardBg,
        BorderBrush = CardBorder,
        BorderThickness = new Thickness(1),
        CornerRadius = new CornerRadius(10),
        Padding = new Thickness(14),
        Child = child,
    };

    private static Button Btn(string text, RoutedEventHandler click, bool primary = false, bool ghost = false, bool danger = false)
    {
        var b = new Button
        {
            Content = text,
            MinWidth = 92,
            MinHeight = 40,
            FontSize = 13,
            Margin = new Thickness(0, 0, 8, 0),
        };
        b.Click += click;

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
