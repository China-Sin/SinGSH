using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using SinGSH.Core;

namespace SinGSH;

/// <summary>控制中心实时状态快照。</summary>
internal sealed record ControlCenterSnapshot(
    string Version,
    IReadOnlyList<string> Team,
    int TeamScanIntervalSec,
    string TravelerSummary,
    bool AutoPick,
    bool AutoPickFastChain,
    int FastCount,
    int FastIntervalMs,
    int FastHoldMs,
    int BuiltinItemCount,
    int ManualItemCount,
    int BlacklistCount,
    bool FClickConfirm,
    IReadOnlyList<FClickAnchor> FAnchors,
    bool MiyousheLoggedIn,
    bool MiyousheSignedToday,
    string MiyousheAccount,
    MiyousheDailyNote? DailyNote,
    string? DailyNoteStatus,
    bool DailyNoteLoading,
    bool DailyNoteNeedVerify,
    bool ResinNotifyEnabled,
    int DailyNoteRefreshMinutes,
    int CharacterCount,
    bool AutoUpdateData,
    string? LastDataCheckText,
    bool ShowToast,
    bool AutoStartEnabled,
    string CaptureMode,
    string UiTheme,
    bool HotkeysOnlyInGame,
    bool AppUpdateChecking,
    AppUpdateCheckResult? AppUpdateResult,
    IReadOnlyDictionary<string, int> Hotkeys,
    int SkillKey,
    IReadOnlyCollection<int> SwitchKeys);

/// <summary>
/// 时序 ChronoOrder 统一控制中心（5 个免滚动功能页）：
/// 技能与队伍 / 自动拾取 / F 键确认 / 快捷键设置 / 系统设置。
/// </summary>
internal sealed partial class ControlCenterWindow : Window
{
    private static Brush Text => Theme.Text ?? new SolidColorBrush(Color.FromRgb(0xE8, 0xEB, 0xF4));
    private static Brush Dim => Theme.Label ?? new SolidColorBrush(Color.FromRgb(0xAA, 0xB3, 0xC8));
    private static Brush Hint => Theme.Hint ?? new SolidColorBrush(Color.FromRgb(0x7D, 0x86, 0x9C));
    private static Brush Good => Theme.Yellow ?? new SolidColorBrush(Color.FromRgb(0xF0, 0xC8, 0x6A));
    private static Brush Bad => Theme.Red ?? new SolidColorBrush(Color.FromRgb(0xF0, 0x7A, 0x7A));
    private static Brush CardBg => Theme.Card ?? new SolidColorBrush(Color.FromRgb(0x23, 0x28, 0x38));
    private static Brush CardBorder => Theme.CardBorder ?? new SolidColorBrush(Color.FromRgb(0x33, 0x3C, 0x52));
    private static Brush SidebarBg => Theme.Mantle ?? new SolidColorBrush(Color.FromRgb(0x17, 0x1A, 0x26));
    private static Brush KeycapBg => Theme.BadgeBg ?? new SolidColorBrush(Color.FromRgb(0x2B, 0x32, 0x48));

    private readonly string _configPath;
    private readonly Overlay _overlay;
    private readonly List<(string Key, Button NavBtn, UIElement Page)> _pages = new();
    private Ellipse? _sysUpdateDot;

    // 快捷键设置页状态与控件
    private readonly Dictionary<string, (Button BindBtn, Button ClearBtn)> _hotkeyWidgets = new();
    private Dictionary<string, int> _hotkeyMap = new();
    private int _skillKey = 0x45;
    private IReadOnlyCollection<int> _switchKeys = [49, 50, 51, 52];
    private string? _capturingId;
    private readonly TextBlock _hotkeyNotice = new();
    private readonly Button _hotkeysOnlyInGameBtn;

    // 技能与队伍页动态控件
    private readonly TextBlock[] _teamSlots = new TextBlock[4];
    private readonly List<(int Sec, Button Btn)> _intervalBtns = new();
    private readonly TextBlock _travelerText = new();

    // 自动拾取页动态控件
    private readonly Button _autoPickBtn;
    private readonly Button _fastChainBtn;
    private readonly TextBlock _fastChainDesc = new();
    private readonly TextBlock _listsDesc = new();

    // F 键确认页（内嵌坐标编辑：支持右键单独解锁拖拽、高亮聚焦、即时自动保存与撤销）
    private readonly Button _fClickBtn;
    private readonly List<FClickAnchor> _anchors = new();
    private List<FClickAnchor> _savedAnchors = new();
    private readonly Stack<List<FClickAnchor>> _anchorUndoStack = new();
    private readonly ListBox _anchorList = new();
    private readonly CheckBox _anchorPreview = new();
    private readonly Border _unlockBanner = new();
    private readonly TextBlock _unlockBannerText = new();
    private Button? _undoAnchorBtn;
    private int _unlockedAnchorIndex = -1;
    private bool _dragOn => _unlockedAnchorIndex >= 0;
    private bool _rightClickedItem;
    private readonly TextBlock _anchorStatus = new();

    // 系统设置页动态控件（含米游社实时便笺与软件更新）
    private readonly TextBlock _miyousheDesc = new();
    private readonly Button _miyousheActionBtn;
    private readonly Button _dailyNoteVerifyBtn;
    private readonly Button _dailyNoteRefreshBtn;
    private readonly Button _resinNotifyBtn;
    private readonly StackPanel _dailyNotePanel = new();
    private readonly Grid _dailyNoteGrid = new();
    private readonly Grid _dailyNoteStatusRow = new();
    private readonly TextBlock _dailyNoteStatusText = new();
    private readonly TextBlock _resinValue = new();
    private readonly TextBlock _resinSub = new();
    private readonly TextBlock _taskValue = new();
    private readonly TextBlock _taskSub = new();
    private readonly TextBlock _coinValue = new();
    private readonly TextBlock _coinSub = new();
    private readonly TextBlock _transValue = new();
    private readonly TextBlock _transSub = new();
    private Border? _transPill;
    private ColumnDefinition? _transSpacerCol;
    private ColumnDefinition? _transCol;
    private readonly TextBlock _dataDesc = new();
    private readonly Button _autoUpdateDataBtn;
    private readonly Button _showToastBtn;
    private readonly Button _autoStartBtn;
    private readonly Button _captureModeBtn;
    private readonly Button _uiThemeBtn;
    private string _currentPageKey = "skill";
    private readonly TextBlock _appUpdateDesc = new();
    private readonly Button _appUpdateBtn;
    private readonly Button _appUpdateRecheckBtn;
    private string? _appUpdateUrl;

    /// <summary>是否正在等待用户按快捷键（期间宿主暂停全局热键触发）。</summary>
    public bool Capturing => _capturingId is not null;

    // 动作事件（委派回宿主）
    public event Action? RescanTeamRequested;
    public event Action? SetupTravelerRequested;
    public event Action<int>? TeamAutoIntervalPicked;
    public event Action? EditSkillTimeRequested;
    public event Action? DisplaySettingsRequested;
    public event Action? ResetBarsRequested;

    public event Action? AutoPickToggled;
    public event Action? AutoPickFastChainToggled;
    public event Action? AutoPickListsRequested;
    public event Action? AutoPickParamsRequested;

    public event Action? FClickConfirmToggled;
    public event Action<bool>? OverlayPinRequested;
    public event Action? AnchorsSaved;

    private readonly List<(int Minutes, Button Btn)> _dailyNoteIntervalBtns = [];

    public event Action? MiyousheRequested;
    public event Action? MiyousheReloginRequested;
    public event Action? DailyNoteVerifyRequested;
    public event Action? DailyNoteRefreshRequested;
    public event Action<int>? DailyNoteRefreshIntervalPicked;
    public event Action? ResinNotifyToggled;
    public event Action? UpdateDataRequested;
    public event Action? AutoUpdateDataToggled;
    public event Action? DataUpdateLogRequested;
    public event Action? ShowToastToggled;
    public event Action? AutoStartToggled;
    public event Action? CaptureModeToggled;
    public event Action? UiThemeToggled;
    public event Action? HotkeysOnlyInGameToggled;

    public string CurrentPageKey => _currentPageKey;
    public event Action? CheckAppUpdateRequested;
    public event Action? OpenAppUpdateRequested;
    public event Action? ExitRequested;
    public event Action<IReadOnlyDictionary<string, int>>? HotkeysChanged;

    public ControlCenterWindow(string configPath, Overlay overlay, ControlCenterSnapshot initial)
    {
        _configPath = configPath;
        _overlay = overlay;
        _anchors.AddRange(initial.FAnchors.Select(a => a.Clone()));
        _savedAnchors = _anchors.Select(a => a.Clone()).ToList();

        Title = "SinGSH · 时序原神助手";
        Width = 850;
        Height = 560;
        MinWidth = 780;
        MinHeight = 520;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        ResizeMode = ResizeMode.CanResize;
        Topmost = true;
        Theme.Paint(this);

        _autoPickBtn = ToggleBtn(() => AutoPickToggled?.Invoke());
        _fastChainBtn = ToggleBtn(() => AutoPickFastChainToggled?.Invoke());
        _fClickBtn = ToggleBtn(() => FClickConfirmToggled?.Invoke());
        _miyousheActionBtn = CompactBtn("登录", () => MiyousheRequested?.Invoke(), primary: true);
        _dailyNoteVerifyBtn = CompactBtn("人机验证", () => DailyNoteVerifyRequested?.Invoke(), primary: true);
        _dailyNoteVerifyBtn.MinWidth = 78;
        _dailyNoteVerifyBtn.Margin = new Thickness(0, 0, 6, 0);
        _dailyNoteVerifyBtn.Visibility = Visibility.Collapsed;
        _dailyNoteVerifyBtn.ToolTip = "打开米游社官方原神战绩页，手动完成验证后自动同步实时便笺";
        _dailyNoteRefreshBtn = MiniBtn("刷新便笺", () => DailyNoteRefreshRequested?.Invoke());
        _dailyNoteRefreshBtn.Height = 30;
        _dailyNoteRefreshBtn.Margin = new Thickness(0, 0, 6, 0);
        _resinNotifyBtn = MiniBtn("溢出提醒", () => ResinNotifyToggled?.Invoke());
        _resinNotifyBtn.Height = 30;
        _resinNotifyBtn.Margin = new Thickness(0);
        _resinNotifyBtn.ToolTip = $"开启后体力 > {MiyousheService.ResinAlertThreshold} 或宝钱 > {MiyousheService.HomeCoinAlertThreshold} 时，托盘图标角标提示并弹出 5 秒文字提示（半小时最多一次）";
        _autoUpdateDataBtn = ToggleBtn(() => AutoUpdateDataToggled?.Invoke());
        _showToastBtn = ToggleBtn(() => ShowToastToggled?.Invoke());
        _autoStartBtn = ToggleBtn(() => AutoStartToggled?.Invoke());
        _captureModeBtn = ToggleBtn(() => CaptureModeToggled?.Invoke());
        _captureModeBtn.ToolTip = "仅在默认 BitBlt 抓屏黑屏或队伍/拾取识别失效时再开启（4K 屏建议保持关闭；异常自动回退 BitBlt）";
        _uiThemeBtn = new Button
        {
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Left,
            Height = 34,
            FontSize = 12.5,
            Padding = new Thickness(12, 0, 12, 0),
            Margin = new Thickness(0, 0, 0, 8),
            ToolTip = "切换设置界面白色（浅色）/ 深色模式（游戏内 CD 浮窗不受影响）",
        };
        if (Theme.Ghost is { } tg) _uiThemeBtn.Style = tg;
        _uiThemeBtn.Click += (_, _) => UiThemeToggled?.Invoke();
        _hotkeysOnlyInGameBtn = MiniBtn("仅游戏前台：已开", () => HotkeysOnlyInGameToggled?.Invoke());
        _hotkeysOnlyInGameBtn.ToolTip = "开启后除「打开时序原神助手」外，其余快捷键仅在原神处于前台时触发，避免聊天或办公误触";
        _appUpdateBtn = CompactBtn("检查新版", OnAppUpdateClicked, ghost: true);
        _appUpdateRecheckBtn = new Button
        {
            Content = "↻",
            Width = 30,
            Height = 32,
            MinWidth = 30,
            FontSize = 13,
            Padding = new Thickness(0),
            Margin = new Thickness(6, 0, 0, 0),
            ToolTip = "重新检查最新版本",
            Visibility = Visibility.Collapsed,
        };
        if (Theme.Ghost is { } rg) _appUpdateRecheckBtn.Style = rg;
        _appUpdateRecheckBtn.Click += (_, _) => CheckAppUpdateRequested?.Invoke();
        _appUpdateDesc.Text = $"当前版本 v{initial.Version}";

        var root = new Grid();
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(172) });
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        // ── 左侧导航栏（5 个功能页：快捷键设置在系统设置上方） ─────────────────
        var sideBorder = new Border
        {
            Background = SidebarBg,
            BorderBrush = CardBorder,
            BorderThickness = new Thickness(0, 0, 1, 0),
            Padding = new Thickness(12, 18, 12, 14),
        };
        var sideGrid = new Grid();
        sideGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        sideGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        sideGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var brand = new StackPanel { Margin = new Thickness(6, 0, 6, 18) };
        brand.Children.Add(new TextBlock
        {
            Text = "时序原神助手",
            Foreground = Text,
            FontSize = 15.5,
            FontWeight = FontWeights.SemiBold,
        });
        brand.Children.Add(new TextBlock
        {
            Text = "SinGSH",
            Foreground = Hint,
            FontSize = 11.5,
            Margin = new Thickness(0, 2, 0, 0),
        });
        Grid.SetRow(brand, 0);
        sideGrid.Children.Add(brand);

        var navPanel = new StackPanel();
        var contentHost = new Grid();

        void RegisterPage(string key, string label, UIElement page, bool dividerBefore = false, bool hasUpdateDot = false)
        {
            if (dividerBefore)
            {
                navPanel.Children.Add(new Border
                {
                    Height = 1,
                    Background = CardBorder,
                    Margin = new Thickness(6, 6, 6, 8),
                });
            }

            object btnContent = label;
            if (hasUpdateDot)
            {
                var row = new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    VerticalAlignment = VerticalAlignment.Center,
                };
                row.Children.Add(new TextBlock
                {
                    Text = label,
                    VerticalAlignment = VerticalAlignment.Center,
                });
                _sysUpdateDot = new Ellipse
                {
                    Width = 7,
                    Height = 7,
                    Fill = Bad,
                    Margin = new Thickness(7, 0, 0, 0),
                    VerticalAlignment = VerticalAlignment.Center,
                    Visibility = Visibility.Collapsed,
                };
                row.Children.Add(_sysUpdateDot);
                btnContent = row;
            }

            var btn = new Button
            {
                Content = btnContent,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Left,
                MinHeight = 38,
                FontSize = 13.5,
                Padding = new Thickness(14, 0, 14, 0),
                Margin = new Thickness(0, 0, 0, 6),
            };
            btn.Click += (_, _) => SelectPage(key);
            navPanel.Children.Add(btn);

            page.Visibility = Visibility.Collapsed;
            contentHost.Children.Add(page);
            _pages.Add((key, btn, page));
        }

        RegisterPage("skill", "技能与队伍", BuildSkillTeamPage());
        RegisterPage("pick", "自动拾取", BuildAutoPickPage());
        RegisterPage("fclick", "F 键确认", BuildFClickPage());
        RegisterPage("hotkey", "快捷键设置", BuildHotkeyPage(), dividerBefore: true);
        RegisterPage("sys", "系统设置", BuildSystemPage(), hasUpdateDot: true);

        Grid.SetRow(navPanel, 1);
        sideGrid.Children.Add(navPanel);

        var footStack = new StackPanel();
        footStack.Children.Add(_uiThemeBtn);
        footStack.Children.Add(new TextBlock
        {
            Text = $"v{initial.Version}  ·  by：失序",
            Foreground = Hint,
            FontSize = 11.5,
            Margin = new Thickness(6, 2, 6, 0),
        });
        Grid.SetRow(footStack, 2);
        sideGrid.Children.Add(footStack);

        sideBorder.Child = sideGrid;
        Grid.SetColumn(sideBorder, 0);
        root.Children.Add(sideBorder);

        // ── 右侧内容区 ──────────────────────────────────────────────────────────
        var scroll = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Padding = new Thickness(22, 18, 22, 16),
            Content = contentHost,
        };
        Grid.SetColumn(scroll, 1);
        root.Children.Add(scroll);

        Content = root;
        Theme.AttachChrome(this);

        PreviewKeyDown += OnWindowPreviewKeyDown;
        PreviewKeyUp += OnWindowPreviewKeyUp;
        PreviewMouseDown += OnWindowPreviewMouseDown;

        Loaded += (_, _) => RefreshAnchorList(_anchors.Count > 0 ? 0 : -1);
        Closed += (_, _) =>
        {
            CancelCapture();
            CleanupAnchorPreview();
        };

        Refresh(initial);
        SelectPage("skill");
    }

    public void SelectPage(string key)
    {
        _currentPageKey = key;
        CancelCapture();

        if (key != "fclick")
        {
            if (_dragOn)
            {
                LockDrag();
            }

            if (_anchorPreview.IsChecked == true)
            {
                _anchorPreview.IsChecked = false;
            }
        }

        foreach (var (k, btn, page) in _pages)
        {
            var active = k == key;
            page.Visibility = active ? Visibility.Visible : Visibility.Collapsed;
            if (active && Theme.Primary is { } p)
            {
                btn.Style = p;
            }
            else if (!active && Theme.Ghost is { } g)
            {
                btn.Style = g;
            }
        }
    }

    public void Refresh(ControlCenterSnapshot s)
    {
        _skillKey = s.SkillKey;
        _switchKeys = s.SwitchKeys;
        _hotkeyMap = Hotkeys.Full(s.Hotkeys);
        RefreshHotkeyWidgets();

        _hotkeysOnlyInGameBtn.Content = s.HotkeysOnlyInGame ? "仅游戏前台：已开" : "仅游戏前台：已关";
        if (s.HotkeysOnlyInGame && Theme.Primary is { } hkp) _hotkeysOnlyInGameBtn.Style = hkp;
        else if (!s.HotkeysOnlyInGame && Theme.Ghost is { } hkg) _hotkeysOnlyInGameBtn.Style = hkg;

        for (var i = 0; i < 4; i++)
        {
            var name = i < s.Team.Count && !string.IsNullOrWhiteSpace(s.Team[i]) ? s.Team[i] : "未识别";
            _teamSlots[i].Text = $"{i + 1}  {name}";
        }

        _travelerText.Text = s.TravelerSummary;

        foreach (var (sec, btn) in _intervalBtns)
        {
            var active = sec == s.TeamScanIntervalSec;
            if (active && Theme.Primary is { } p) btn.Style = p;
            else if (!active && Theme.Ghost is { } g) btn.Style = g;
        }

        SetToggleVisual(_autoPickBtn, s.AutoPick);
        SetToggleVisual(_fastChainBtn, s.AutoPickFastChain);
        _fastChainDesc.Text = $"连按 {s.FastCount} 次 F（间隔 {s.FastIntervalMs}ms）";
        _listsDesc.Text = $"内置 {s.BuiltinItemCount} · 手动 {s.ManualItemCount} · 黑 {s.BlacklistCount}";

        SetToggleVisual(_fClickBtn, s.FClickConfirm);

        // 若外部配置发生了 F 坐标热重载且用户本地没有未保存修改，自动同步列表
        if (!AnchorsEqual(_savedAnchors, s.FAnchors))
        {
            var userDirty = _dragOn || !AnchorsEqual(_anchors, _savedAnchors);
            _savedAnchors = s.FAnchors.Select(a => a.Clone()).ToList();
            if (!userDirty)
            {
                _anchors.Clear();
                _anchors.AddRange(s.FAnchors.Select(a => a.Clone()));
                if (IsLoaded)
                {
                    RefreshAnchorList(_anchors.Count > 0
                        ? Math.Clamp(_anchorList.SelectedIndex, 0, _anchors.Count - 1)
                        : -1);
                }
            }
        }

        if (!s.MiyousheLoggedIn)
        {
            _miyousheDesc.Text = "未登录 · 米游社 App 扫码登录，支持每日签到与免验证实时便笺";
            _miyousheDesc.Foreground = Hint;
            _miyousheActionBtn.Content = "扫码登录";
            _dailyNoteVerifyBtn.Visibility = Visibility.Collapsed;
            _dailyNoteRefreshBtn.Visibility = Visibility.Collapsed;
            _resinNotifyBtn.Visibility = Visibility.Collapsed;
            _dailyNotePanel.Visibility = Visibility.Collapsed;
        }
        else
        {
            var status = s.MiyousheSignedToday ? "今日已签到 ✓" : "今日待签到";
            _miyousheDesc.Text = $"{s.MiyousheAccount}  ·  {status}";
            _miyousheDesc.Foreground = s.MiyousheSignedToday ? Good : Dim;
            _miyousheActionBtn.Content = s.MiyousheSignedToday ? "已签到" : "立即补签";

            _dailyNoteVerifyBtn.Visibility = s.DailyNoteNeedVerify ? Visibility.Visible : Visibility.Collapsed;
            _dailyNoteRefreshBtn.Visibility = Visibility.Visible;
            _dailyNoteRefreshBtn.IsEnabled = !s.DailyNoteLoading;
            _dailyNoteRefreshBtn.Content = s.DailyNoteLoading ? "刷新中…" : "刷新便笺";

            _resinNotifyBtn.Visibility = Visibility.Visible;
            _resinNotifyBtn.Content = s.ResinNotifyEnabled ? "溢出提醒：开" : "溢出提醒：关";
            if (s.ResinNotifyEnabled && Theme.Primary is { } rp) _resinNotifyBtn.Style = rp;
            else if (!s.ResinNotifyEnabled && Theme.Ghost is { } rg) _resinNotifyBtn.Style = rg;

            foreach (var (mins, btn) in _dailyNoteIntervalBtns)
            {
                var active = mins == s.DailyNoteRefreshMinutes;
                if (active && Theme.Primary is { } ip) btn.Style = ip;
                else if (!active && Theme.Ghost is { } ig) btn.Style = ig;
            }

            _dailyNotePanel.Visibility = Visibility.Visible;
            if (s.DailyNote is { } rawNote)
            {
                var note = MiyousheService.EstimateCurrentNote(rawNote, DateTimeOffset.Now);
                _dailyNoteGrid.Visibility = Visibility.Visible;
                var failed = !s.DailyNoteLoading && (s.DailyNoteNeedVerify || !string.IsNullOrWhiteSpace(s.DailyNoteStatus));
                if (failed)
                {
                    // 同步失败时不再悄悄显示旧数据：明确提示数据时间与原因，并露出「人机验证」按钮
                    _dailyNoteStatusRow.Visibility = Visibility.Visible;
                    _dailyNoteStatusRow.Margin = new Thickness(0, 0, 0, 8);
                    _dailyNoteStatusText.Text = s.DailyNoteNeedVerify
                        ? $"⚠ 同步失败：米游社要求人机验证（1034）。下方为 {rawNote.FetchedAt:MM-dd HH:mm} 的旧数据推算，请点右侧「人机验证」"
                        : $"⚠ 同步失败：{s.DailyNoteStatus}（下方为 {rawNote.FetchedAt:MM-dd HH:mm} 的旧数据推算）";
                    _dailyNoteStatusText.Foreground = Bad;
                }
                else
                {
                    _dailyNoteStatusRow.Visibility = Visibility.Collapsed;
                }

                _resinValue.Text = $"{note.CurrentResin} / {note.MaxResin}";
                _resinValue.Foreground = note.CurrentResin > MiyousheService.ResinAlertThreshold ? Bad : Text;
                _resinSub.Text = note.ResinRecoverySeconds <= 0
                    ? "树脂已满！"
                    : $"{MiyousheService.FormatDurationShort(note.ResinRecoverySeconds)} 回满";
                _resinSub.Foreground = note.CurrentResin > MiyousheService.ResinAlertThreshold ? Bad : Hint;

                _taskValue.Text = $"{note.FinishedTasks} / {note.TotalTasks}";
                _taskValue.Foreground = note.ExtraTaskRewardReceived ? Good : Text;
                _taskSub.Text = note.ExtraTaskRewardReceived ? "额外奖励已领" : "额外奖励未领";

                var coinHigh = note.MaxHomeCoin > 0 && note.CurrentHomeCoin > MiyousheService.HomeCoinAlertThreshold;
                _coinValue.Text = note.MaxHomeCoin > 0
                    ? $"{note.CurrentHomeCoin} / {note.MaxHomeCoin}"
                    : "--";
                _coinValue.Foreground = coinHigh ? Bad : Text;
                _coinSub.Text = note.MaxHomeCoin <= 0
                    ? "未开启尘歌壶"
                    : note.CurrentHomeCoin >= note.MaxHomeCoin
                        ? "宝钱已满"
                        : note.HomeCoinRecoverySeconds > 0
                            ? $"{MiyousheService.FormatDurationShort(note.HomeCoinRecoverySeconds)} 满"
                            : $"距满还差 {note.MaxHomeCoin - note.CurrentHomeCoin}";
                _coinSub.Foreground = coinHigh ? Bad : Hint;

                if (!note.TransformerObtained)
                {
                    if (_transPill is not null) _transPill.Visibility = Visibility.Collapsed;
                    if (_transSpacerCol is not null) _transSpacerCol.Width = new GridLength(0);
                    if (_transCol is not null) _transCol.Width = new GridLength(0);
                }
                else
                {
                    if (_transPill is not null) _transPill.Visibility = Visibility.Visible;
                    if (_transSpacerCol is not null) _transSpacerCol.Width = new GridLength(8);
                    if (_transCol is not null) _transCol.Width = new GridLength(1, GridUnitType.Star);

                    if (note.TransformerReady)
                    {
                        _transValue.Text = "已就绪";
                        _transValue.Foreground = Good;
                        _transSub.Text = "可使用转换";
                    }
                    else
                    {
                        _transValue.Text = note.TransformerDays > 0
                            ? $"剩 {note.TransformerDays}天{note.TransformerHours}时"
                            : $"剩 {note.TransformerHours}时{note.TransformerMinutes}分";
                        _transValue.Foreground = Text;
                        _transSub.Text = "冷却中";
                    }
                }

                var autoHint = s.DailyNoteRefreshMinutes > 0
                    ? $"每 {s.DailyNoteRefreshMinutes} 分钟自动刷新"
                    : "已关闭自动刷新";
                _dailyNoteRefreshBtn.ToolTip = $"上次同步 {rawNote.FetchedAt:HH:mm}（树脂按每 8 分钟本地推算，{autoHint}）";
            }
            else
            {
                _dailyNoteGrid.Visibility = Visibility.Collapsed;
                _dailyNoteStatusRow.Visibility = Visibility.Visible;
                _dailyNoteStatusRow.Margin = new Thickness(0);
                _dailyNoteStatusText.Text = s.DailyNoteLoading
                    ? "正在获取米游社实时便笺…"
                    : string.IsNullOrWhiteSpace(s.DailyNoteStatus)
                        ? "暂未获取实时便笺，可点下方「刷新便笺」"
                        : $"实时便笺：{s.DailyNoteStatus}";
                _dailyNoteStatusText.Foreground = s.DailyNoteLoading ? Hint : (s.DailyNoteNeedVerify ? Good : Dim);
                _dailyNoteRefreshBtn.ToolTip = s.DailyNoteRefreshMinutes > 0
                    ? $"立即同步米游社实时便笺（当前每 {s.DailyNoteRefreshMinutes} 分钟自动刷新）"
                    : "立即同步米游社实时便笺（当前已关闭自动刷新）";
            }
        }

        var lastPart = string.IsNullOrWhiteSpace(s.LastDataCheckText) ? "" : $" · 上次 {s.LastDataCheckText}";
        _dataDesc.Text = $"本地库：{s.CharacterCount} 角色 · {s.BuiltinItemCount} 物品{lastPart}";
        _autoUpdateDataBtn.Content = s.AutoUpdateData ? "自动更新：已开" : "自动更新：已关";
        if (s.AutoUpdateData && Theme.Primary is { } dp) _autoUpdateDataBtn.Style = dp;
        else if (!s.AutoUpdateData && Theme.Ghost is { } dg) _autoUpdateDataBtn.Style = dg;

        SetToggleVisual(_showToastBtn, s.ShowToast);
        SetToggleVisual(_autoStartBtn, s.AutoStartEnabled);
        SetToggleVisual(_captureModeBtn, string.Equals(s.CaptureMode, "wgc", StringComparison.OrdinalIgnoreCase));
        var isLight = string.Equals(s.UiTheme, "light", StringComparison.OrdinalIgnoreCase);
        _uiThemeBtn.Content = isLight ? "🌙 切换深色模式" : "☀ 切换白色模式";

        RefreshAppUpdateUi(s);
    }

    private void RefreshAppUpdateUi(ControlCenterSnapshot s)
    {
        var hasUpdate = s.AppUpdateResult is { Ok: true, HasUpdate: true } && !string.IsNullOrWhiteSpace(s.AppUpdateResult.LatestVersion);
        if (_sysUpdateDot is not null)
        {
            _sysUpdateDot.Visibility = hasUpdate ? Visibility.Visible : Visibility.Collapsed;
            var sysNav = _pages.FirstOrDefault(p => p.Key == "sys").NavBtn;
            if (sysNav is not null)
            {
                sysNav.ToolTip = hasUpdate
                    ? $"发现软件新版 v{s.AppUpdateResult!.LatestVersion}"
                    : null;
            }
        }

        if (s.AppUpdateChecking)
        {
            _appUpdateUrl = null;
            _appUpdateBtn.IsEnabled = false;
            _appUpdateBtn.Content = "检查中…";
            if (Theme.Ghost is { } g) _appUpdateBtn.Style = g;
            _appUpdateRecheckBtn.Visibility = Visibility.Collapsed;
            _appUpdateDesc.Foreground = Hint;
            _appUpdateDesc.Text = "正在连接 GitHub 检查最新版…";
            return;
        }

        _appUpdateBtn.IsEnabled = true;

        if (s.AppUpdateResult is null)
        {
            _appUpdateUrl = null;
            _appUpdateBtn.Content = "检查新版";
            if (Theme.Ghost is { } g) _appUpdateBtn.Style = g;
            _appUpdateRecheckBtn.Visibility = Visibility.Collapsed;
            _appUpdateDesc.Foreground = Hint;
            _appUpdateDesc.Text = $"当前版本 v{s.Version}";
            return;
        }

        var result = s.AppUpdateResult;
        if (!result.Ok)
        {
            _appUpdateUrl = null;
            _appUpdateBtn.Content = "重试检查";
            if (Theme.Ghost is { } g) _appUpdateBtn.Style = g;
            _appUpdateRecheckBtn.Visibility = Visibility.Collapsed;
            _appUpdateDesc.Foreground = Bad;
            _appUpdateDesc.Text = result.Error ?? "检查失败";
            return;
        }

        if (hasUpdate)
        {
            _appUpdateUrl = result.ReleaseUrl ?? AppUpdateChecker.ReleasesPageUrl;
            _appUpdateBtn.Content = "立即更新";
            if (Theme.Primary is { } p) _appUpdateBtn.Style = p;
            _appUpdateRecheckBtn.Visibility = Visibility.Visible;
            _appUpdateDesc.Foreground = Good;
            _appUpdateDesc.Text = $"发现新版 v{result.LatestVersion}（当前 v{result.CurrentVersion}）";
        }
        else
        {
            _appUpdateUrl = null;
            _appUpdateBtn.Content = "重新检查";
            if (Theme.Ghost is { } g) _appUpdateBtn.Style = g;
            _appUpdateRecheckBtn.Visibility = Visibility.Collapsed;
            _appUpdateDesc.Foreground = Good;
            _appUpdateDesc.Text = $"当前 v{result.CurrentVersion} 已是最新 ✓";
        }
    }

}
