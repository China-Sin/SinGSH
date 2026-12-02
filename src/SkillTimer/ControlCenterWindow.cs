using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using SkillTimer.Core;

namespace SkillTimer;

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
internal sealed class ControlCenterWindow : Window
{
    private static readonly Brush Text = Theme.Text ?? new SolidColorBrush(Color.FromRgb(0xE8, 0xEB, 0xF4));
    private static readonly Brush Dim = Theme.Label ?? new SolidColorBrush(Color.FromRgb(0xAA, 0xB3, 0xC8));
    private static readonly Brush Hint = Theme.Hint ?? new SolidColorBrush(Color.FromRgb(0x7D, 0x86, 0x9C));
    private static readonly Brush Good = Theme.Yellow ?? new SolidColorBrush(Color.FromRgb(0xF0, 0xC8, 0x6A));
    private static readonly Brush Bad = Theme.Red ?? new SolidColorBrush(Color.FromRgb(0xF0, 0x7A, 0x7A));
    private static readonly Brush CardBg = Theme.Card ?? new SolidColorBrush(Color.FromRgb(0x23, 0x28, 0x38));
    private static readonly Brush CardBorder = Theme.CardBorder ?? new SolidColorBrush(Color.FromRgb(0x33, 0x3C, 0x52));
    private static readonly Brush SidebarBg = Theme.Mantle ?? new SolidColorBrush(Color.FromRgb(0x17, 0x1A, 0x26));
    private static readonly Brush KeycapBg = new SolidColorBrush(Color.FromRgb(0x2B, 0x32, 0x48));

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

    // F 键确认页（内嵌坐标编辑）
    private readonly Button _fClickBtn;
    private readonly List<FClickAnchor> _anchors = new();
    private List<FClickAnchor> _savedAnchors = new();
    private readonly ListBox _anchorList = new();
    private readonly CheckBox _anchorPreview = new();
    private Button? _dragBtn;
    private bool _dragOn;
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
    private readonly TextBlock _dataDesc = new();
    private readonly Button _autoUpdateDataBtn;
    private readonly Button _showToastBtn;
    private readonly Button _autoStartBtn;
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
    public event Action? PartyRegionRequested;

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
    public event Action? HotkeysOnlyInGameToggled;
    public event Action? CheckAppUpdateRequested;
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
        _resinNotifyBtn = MiniBtn("满脂提醒", () => ResinNotifyToggled?.Invoke());
        _resinNotifyBtn.Height = 30;
        _resinNotifyBtn.Margin = new Thickness(0);
        _resinNotifyBtn.ToolTip = "开启后原粹树脂 ≥ 180 时发送一次提醒，避免溢出";
        _autoUpdateDataBtn = ToggleBtn(() => AutoUpdateDataToggled?.Invoke());
        _showToastBtn = ToggleBtn(() => ShowToastToggled?.Invoke());
        _autoStartBtn = ToggleBtn(() => AutoStartToggled?.Invoke());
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

        var foot = new TextBlock
        {
            Text = $"v{initial.Version}  ·  by：失序",
            Foreground = Hint,
            FontSize = 11.5,
            Margin = new Thickness(6, 8, 6, 0),
        };
        Grid.SetRow(foot, 2);
        sideGrid.Children.Add(foot);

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
            var name = i < s.Team.Count && !string.IsNullOrWhiteSpace(s.Team[i]) ? s.Team[i] : "空";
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
            _resinNotifyBtn.Content = s.ResinNotifyEnabled ? "满脂提醒：开" : "满脂提醒：关";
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
                _resinValue.Foreground = note.CurrentResin >= 180 ? Bad : Text;
                _resinSub.Text = note.ResinRecoverySeconds <= 0
                    ? "树脂已满！"
                    : $"{MiyousheService.FormatDurationShort(note.ResinRecoverySeconds)} 回满";
                _resinSub.Foreground = note.CurrentResin >= 180 ? Bad : Hint;

                _taskValue.Text = $"{note.FinishedTasks} / {note.TotalTasks}";
                _taskValue.Foreground = note.ExtraTaskRewardReceived ? Good : Text;
                _taskSub.Text = note.ExtraTaskRewardReceived ? "额外奖励已领" : "额外奖励未领";

                _coinValue.Text = note.MaxHomeCoin > 0
                    ? $"{note.CurrentHomeCoin} / {note.MaxHomeCoin}"
                    : "--";
                _coinSub.Text = note.MaxHomeCoin <= 0
                    ? "未开启尘歌壶"
                    : note.HomeCoinRecoverySeconds <= 0
                        ? "宝钱已满"
                        : $"{MiyousheService.FormatDurationShort(note.HomeCoinRecoverySeconds)} 满";

                if (!note.TransformerObtained)
                {
                    _transValue.Text = "未获取";
                    _transValue.Foreground = Hint;
                    _transSub.Text = "参量质变仪";
                }
                else if (note.TransformerReady)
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
            _appUpdateBtn.Content = "前往下载";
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

    // ── 页面 1：技能与队伍 ────────────────────────────────────────────────────

    private UIElement BuildSkillTeamPage()
    {
        var page = new StackPanel();
        page.Children.Add(PageHeader("技能与队伍", "队伍栏自动识别与角色技能 CD 浮窗"));

        var teamStack = new StackPanel();

        var topBar = new Grid();
        topBar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        topBar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        topBar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var title = CardTitle("当前队伍");
        title.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(title, 0);
        topBar.Children.Add(title);

        _travelerText.Foreground = Hint;
        _travelerText.FontSize = 12;
        _travelerText.VerticalAlignment = VerticalAlignment.Center;
        _travelerText.HorizontalAlignment = HorizontalAlignment.Right;
        _travelerText.Margin = new Thickness(12, 0, 10, 0);
        Grid.SetColumn(_travelerText, 1);
        topBar.Children.Add(_travelerText);

        var travBtn = MiniBtn("主角设置", () => SetupTravelerRequested?.Invoke());
        Grid.SetColumn(travBtn, 2);
        topBar.Children.Add(travBtn);
        teamStack.Children.Add(topBar);

        var slotsGrid = new Grid { Margin = new Thickness(0, 10, 0, 12) };
        for (var i = 0; i < 4; i++)
        {
            slotsGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            if (i < 3)
            {
                slotsGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(8) });
            }

            var tb = new TextBlock
            {
                Foreground = Text,
                FontSize = 13,
                FontWeight = FontWeights.Medium,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis,
            };
            _teamSlots[i] = tb;
            var pill = new Border
            {
                Background = SidebarBg,
                BorderBrush = CardBorder,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(7),
                Padding = new Thickness(8, 8, 8, 8),
                Child = tb,
            };
            Grid.SetColumn(pill, i * 2);
            slotsGrid.Children.Add(pill);
        }
        teamStack.Children.Add(slotsGrid);

        // 自动识别队伍  |  自动检测间隔（同一行）
        var actionBar = new Grid();
        actionBar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        actionBar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        actionBar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var scanBtn = CompactBtn("自动识别队伍", () => RescanTeamRequested?.Invoke(), primary: true);
        Grid.SetColumn(scanBtn, 0);
        actionBar.Children.Add(scanBtn);

        var rightInterval = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        rightInterval.Children.Add(new TextBlock
        {
            Text = "自动检测",
            Foreground = Dim,
            FontSize = 12,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 8, 0),
        });
        foreach (var sec in Settings.TeamScanIntervalChoices)
        {
            var picked = sec;
            var label = sec <= 0 ? "关" : $"{sec}s";
            var b = new Button
            {
                Content = label,
                MinWidth = 42,
                Height = 30,
                FontSize = 12,
                Padding = new Thickness(8, 0, 8, 0),
                Margin = new Thickness(0, 0, sec == Settings.TeamScanIntervalChoices[^1] ? 0 : 4, 0),
            };
            b.Click += (_, _) => TeamAutoIntervalPicked?.Invoke(picked);
            if (Theme.Ghost is { } g) b.Style = g;
            rightInterval.Children.Add(b);
            _intervalBtns.Add((picked, b));
        }
        Grid.SetColumn(rightInterval, 2);
        actionBar.Children.Add(rightInterval);

        teamStack.Children.Add(actionBar);
        page.Children.Add(Card(teamStack));

        // 第 2 行（同行双列）：修改技能时间  |  CD 状态显示设置
        page.Children.Add(TwoColumnRow(
            ActionRowCard("修改技能时间", "冷却覆盖、记 Q 与备份",
                CompactBtn("打开设置", () => EditSkillTimeRequested?.Invoke(), ghost: true)),
            ActionRowCard("CD 状态显示设置", "字号、位置与配色",
                CompactBtn("打开设置", () => DisplaySettingsRequested?.Invoke(), ghost: true))));

        // 第 3 行（同行双列）：重置 CD 计数  |  队伍识别区域
        page.Children.Add(TwoColumnRow(
            ActionRowCard("重置 CD 计数", "清空当前倒计时条",
                CompactBtn("立即清空", () => ResetBarsRequested?.Invoke(), ghost: true)),
            ActionRowCard("队伍识别区域", "右侧 4 行名字识别框",
                CompactBtn("调整区域", () => PartyRegionRequested?.Invoke(), ghost: true))));

        return page;
    }

    // ── 页面 2：自动拾取 ──────────────────────────────────────────────────────

    private UIElement BuildAutoPickPage()
    {
        var page = new StackPanel();
        page.Children.Add(PageHeader("自动拾取", "视觉识别 F 键帽与白名单物品自动拾取"));

        page.Children.Add(TwoColumnRow(
            ActionRowCard("启用自动拾取", "自动拾取与连捡总开关", _autoPickBtn),
            ActionRowCard("快速连捡", _fastChainDesc, _fastChainBtn)));

        page.Children.Add(TwoColumnRow(
            ActionRowCard("黑白名单管理", _listsDesc,
                CompactBtn("编辑名单", () => AutoPickListsRequested?.Invoke(), primary: true)),
            ActionRowCard("拾取参数与区域", "间隔、防误触与识别范围",
                CompactBtn("参数与区域", () => AutoPickParamsRequested?.Invoke(), ghost: true))));

        return page;
    }

    // ── 页面 3：F 键确认（内嵌坐标管理，默认不勾选画面显示） ─────────────────

    private UIElement BuildFClickPage()
    {
        var page = new StackPanel();
        page.Children.Add(PageHeader("F 键点击确认", "合成、锻造、挑战等弹窗按 F 自动点确认"));

        page.Children.Add(ActionRowCard("启用 F 键自动确认", "仅点击通过金环校验的确认按钮", _fClickBtn));

        var coordStack = new StackPanel();
        var headerRow = new Grid { Margin = new Thickness(0, 0, 0, 8) };
        headerRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        headerRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        headerRow.Children.Add(CardTitle("F 点击坐标"));
        var tip = new TextBlock
        {
            Text = "右键列表新建 / 改名 / 删除，双击改名",
            Foreground = Hint,
            FontSize = 12,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
        };
        Grid.SetColumn(tip, 1);
        headerRow.Children.Add(tip);
        coordStack.Children.Add(headerRow);

        var body = new Grid();
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(216) });

        _anchorList.Height = 236;
        _anchorList.Margin = new Thickness(0, 0, 14, 0);
        _anchorList.FontFamily = new FontFamily("Consolas, Microsoft YaHei UI");
        _anchorList.FontSize = 12.5;
        _anchorList.Background = SidebarBg;
        _anchorList.Foreground = Text;
        _anchorList.BorderBrush = CardBorder;
        _anchorList.BorderThickness = new Thickness(1);
        _anchorList.Padding = new Thickness(8, 6, 8, 6);
        _anchorList.ContextMenu = BuildAnchorContextMenu();
        _anchorList.PreviewMouseRightButtonDown += (_, e) =>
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
        _anchorList.MouseDoubleClick += (_, _) =>
        {
            if (_anchorList.SelectedIndex >= 0)
            {
                RenameSelectedAnchor();
            }
        };
        Grid.SetColumn(_anchorList, 0);
        body.Children.Add(_anchorList);

        var side = new StackPanel { VerticalAlignment = VerticalAlignment.Top };

        Button SideButton(string label, Action act, bool primary = false)
        {
            var b = CompactBtn(label, act, primary: primary, ghost: !primary);
            b.HorizontalAlignment = HorizontalAlignment.Stretch;
            b.Margin = new Thickness(0, 0, 0, 8);
            side.Children.Add(b);
            return b;
        }

        _dragBtn = SideButton("解锁坐标位置", ToggleDrag);
        SideButton("撤销未存修改", UndoAnchors);
        SideButton("重置初始坐标", ResetBuiltinAnchors);

        _anchorPreview.Content = new TextBlock
        {
            Text = "在游戏画面上显示所有坐标",
            Foreground = Text,
            FontSize = 12.5,
            TextWrapping = TextWrapping.Wrap,
        };
        _anchorPreview.IsChecked = false;
        _anchorPreview.Margin = new Thickness(0, 4, 0, 10);
        _anchorPreview.Checked += (_, _) => UpdateAnchorPreview();
        _anchorPreview.Unchecked += (_, _) =>
        {
            if (_dragOn)
            {
                LockDrag();
                return;
            }
            UpdateAnchorPreview();
        };
        side.Children.Add(_anchorPreview);

        SideButton("保存坐标修改", SaveAnchors, primary: true);

        _anchorStatus.FontSize = 11.5;
        _anchorStatus.TextWrapping = TextWrapping.Wrap;
        _anchorStatus.Margin = new Thickness(0, 2, 0, 0);
        side.Children.Add(_anchorStatus);

        Grid.SetColumn(side, 1);
        body.Children.Add(side);

        coordStack.Children.Add(body);
        page.Children.Add(Card(coordStack));

        return page;
    }

    // ── 页面 4：快捷键设置（位于系统设置上方，支持 Ctrl/Alt/Shift 组合键）────

    private UIElement BuildHotkeyPage()
    {
        var page = new StackPanel();

        var headGrid = new Grid { Margin = new Thickness(2, 0, 0, 12) };
        headGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        headGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var leftHead = PageHeader("快捷键设置", "单键或 Ctrl / Alt / Shift 组合，点击录制");
        ((FrameworkElement)leftHead).Margin = new Thickness(0);
        Grid.SetColumn(leftHead, 0);
        headGrid.Children.Add(leftHead);

        var headBtns = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Bottom,
        };
        _hotkeysOnlyInGameBtn.Margin = new Thickness(0, 0, 6, 0);
        headBtns.Children.Add(_hotkeysOnlyInGameBtn);
        headBtns.Children.Add(MiniBtn("全部清空", ClearAllHotkeys));
        Grid.SetColumn(headBtns, 1);
        headGrid.Children.Add(headBtns);
        page.Children.Add(headGrid);

        // 8 个动作排成 4 行 × 2 列免滚动卡片网格（不含黑白名单）
        var defs = Hotkeys.All;
        for (var i = 0; i < defs.Count; i += 2)
        {
            var leftCard = BuildHotkeyItemCard(defs[i]);
            var rightCard = i + 1 < defs.Count ? BuildHotkeyItemCard(defs[i + 1]) : (UIElement)new Border();
            page.Children.Add(TwoColumnRow(leftCard, rightCard));
        }

        _hotkeyNotice.Foreground = Hint;
        _hotkeyNotice.FontSize = 12.5;
        _hotkeyNotice.TextWrapping = TextWrapping.Wrap;
        _hotkeyNotice.Margin = new Thickness(4, 4, 4, 0);
        _hotkeyNotice.Text = "提示：点击按钮后按下单键或组合键即可自动生效；「仅游戏前台」开启时仅「打开时序原神助手」保持全局生效。";
        page.Children.Add(_hotkeyNotice);

        return page;
    }

    private Border BuildHotkeyItemCard(HotkeyDef def)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var left = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
        left.Children.Add(CardTitle(def.Label));
        var sub = CardDesc(def.Where);
        sub.FontSize = 11.5;
        sub.Margin = new Thickness(0, 1, 0, 0);
        left.Children.Add(sub);
        Grid.SetColumn(left, 0);
        grid.Children.Add(left);

        var right = HotkeyWidget(def.Id);
        Grid.SetColumn(right, 1);
        grid.Children.Add(right);

        var card = Card(grid);
        card.Padding = new Thickness(13, 8, 13, 8);
        card.Margin = new Thickness(0, 0, 0, 8);
        return card;
    }

    // ── 页面 5：系统设置 ──────────────────────────────────────────────────────

    private UIElement BuildSystemPage()
    {
        var page = new StackPanel();
        page.Children.Add(PageHeader("系统设置", "米游社签到与实时便笺、数据同步及软件选项"));

        // 1. 米游社（自动签到 + 实时便笺，2 行紧凑卡片，免滚动）
        var miyousheStack = new StackPanel();
        var signTop = new Grid();
        signTop.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        signTop.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var signLeft = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) };
        signLeft.Children.Add(CardTitle("米游社 · 签到与实时便笺"));
        _miyousheDesc.FontSize = 12;
        _miyousheDesc.TextWrapping = TextWrapping.Wrap;
        _miyousheDesc.Margin = new Thickness(0, 2, 0, 0);
        signLeft.Children.Add(_miyousheDesc);
        Grid.SetColumn(signLeft, 0);
        signTop.Children.Add(signLeft);

        var signBtns = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        _miyousheActionBtn.Margin = new Thickness(0, 0, 6, 0);
        signBtns.Children.Add(_miyousheActionBtn);
        var accountBtn = CompactBtn("账号", () => MiyousheReloginRequested?.Invoke(), ghost: true);
        accountBtn.ToolTip = "米游社 App 扫码登录 / 切换账号 / 退出登录";
        signBtns.Children.Add(accountBtn);
        Grid.SetColumn(signBtns, 1);
        signTop.Children.Add(signBtns);
        miyousheStack.Children.Add(signTop);

        // 实时便笺 4 格信息条 + 底部操作栏（未登录时收起）
        _dailyNotePanel.Children.Add(new Border
        {
            Height = 1,
            Background = CardBorder,
            Margin = new Thickness(0, 8, 0, 8),
        });

        _dailyNoteStatusRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        _dailyNoteStatusRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _dailyNoteStatusText.FontSize = 12;
        _dailyNoteStatusText.Foreground = Hint;
        _dailyNoteStatusText.TextWrapping = TextWrapping.Wrap;
        _dailyNoteStatusText.VerticalAlignment = VerticalAlignment.Center;
        _dailyNoteStatusText.Margin = new Thickness(0, 0, 10, 0);
        Grid.SetColumn(_dailyNoteStatusText, 0);
        _dailyNoteStatusRow.Children.Add(_dailyNoteStatusText);
        _dailyNoteVerifyBtn.Margin = new Thickness(0);
        _dailyNoteVerifyBtn.Height = 30;
        _dailyNoteVerifyBtn.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(_dailyNoteVerifyBtn, 1);
        _dailyNoteStatusRow.Children.Add(_dailyNoteVerifyBtn);
        _dailyNotePanel.Children.Add(_dailyNoteStatusRow);

        for (var i = 0; i < 4; i++)
        {
            _dailyNoteGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            if (i < 3)
            {
                _dailyNoteGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(8) });
            }
        }

        Border NotePill(string label, TextBlock valueTb, TextBlock subTb, int col)
        {
            var stack = new StackPanel();
            stack.Children.Add(new TextBlock
            {
                Text = label,
                Foreground = Hint,
                FontSize = 11,
            });
            valueTb.Foreground = Text;
            valueTb.FontSize = 13.5;
            valueTb.FontWeight = FontWeights.SemiBold;
            valueTb.Margin = new Thickness(0, 2, 0, 1);
            stack.Children.Add(valueTb);
            subTb.Foreground = Hint;
            subTb.FontSize = 11;
            subTb.TextTrimming = TextTrimming.CharacterEllipsis;
            stack.Children.Add(subTb);

            var pill = new Border
            {
                Background = SidebarBg,
                BorderBrush = CardBorder,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(7),
                Padding = new Thickness(10, 6, 10, 6),
                Child = stack,
            };
            Grid.SetColumn(pill, col * 2);
            return pill;
        }

        _dailyNoteGrid.Children.Add(NotePill("原粹树脂", _resinValue, _resinSub, 0));
        _dailyNoteGrid.Children.Add(NotePill("每日委托/历练", _taskValue, _taskSub, 1));
        _dailyNoteGrid.Children.Add(NotePill("洞天宝钱", _coinValue, _coinSub, 2));
        _dailyNoteGrid.Children.Add(NotePill("参量质变仪", _transValue, _transSub, 3));
        _dailyNotePanel.Children.Add(_dailyNoteGrid);

        // 便笺底部栏：左侧「刷新便笺 / 满脂提醒」，右侧「自动刷新」档位（默认 30 分钟）
        var noteFooter = new Grid { Margin = new Thickness(0, 8, 0, 0) };
        noteFooter.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        noteFooter.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        noteFooter.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var noteLeftBtns = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        noteLeftBtns.Children.Add(_dailyNoteRefreshBtn);
        noteLeftBtns.Children.Add(_resinNotifyBtn);
        Grid.SetColumn(noteLeftBtns, 0);
        noteFooter.Children.Add(noteLeftBtns);

        var noteRightInterval = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        noteRightInterval.Children.Add(new TextBlock
        {
            Text = "自动刷新",
            Foreground = Dim,
            FontSize = 12,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 8, 0),
        });
        foreach (var mins in Settings.DailyNoteRefreshChoices)
        {
            var picked = mins;
            var label = mins <= 0 ? "关" : $"{mins}分";
            var b = new Button
            {
                Content = label,
                MinWidth = mins >= 100 ? 48 : mins <= 0 ? 34 : 44,
                Height = 30,
                FontSize = 12,
                Padding = new Thickness(7, 0, 7, 0),
                Margin = new Thickness(0, 0, mins == Settings.DailyNoteRefreshChoices[^1] ? 0 : 4, 0),
                ToolTip = mins <= 0 ? "关闭后台自动刷新，仅手动点刷新便笺时拉取" : $"每 {mins} 分钟后台自动刷新一次实时便笺",
            };
            b.Click += (_, _) => DailyNoteRefreshIntervalPicked?.Invoke(picked);
            if (Theme.Ghost is { } g) b.Style = g;
            noteRightInterval.Children.Add(b);
            _dailyNoteIntervalBtns.Add((picked, b));
        }
        Grid.SetColumn(noteRightInterval, 2);
        noteFooter.Children.Add(noteRightInterval);
        _dailyNotePanel.Children.Add(noteFooter);

        miyousheStack.Children.Add(_dailyNotePanel);
        var miyousheCard = Card(miyousheStack);
        miyousheCard.Padding = new Thickness(15, 10, 15, 10);
        page.Children.Add(miyousheCard);

        // 2. 数据更新（检查更新 + 24h 自动更新开关 + 更新日志）
        var dataBtns = new StackPanel { Orientation = Orientation.Horizontal };
        var checkDataBtn = CompactBtn("检查更新", () => UpdateDataRequested?.Invoke(), primary: true);
        checkDataBtn.Margin = new Thickness(0, 0, 6, 0);
        _autoUpdateDataBtn.MinWidth = 108;
        _autoUpdateDataBtn.Margin = new Thickness(0, 0, 6, 0);
        _autoUpdateDataBtn.ToolTip = "开启后每 24 小时后台自动检查并默认导入新角色与物品；软件启动超 24 小时立即自动执行";
        var logBtn = CompactBtn("更新日志", () => DataUpdateLogRequested?.Invoke(), ghost: true);
        dataBtns.Children.Add(checkDataBtn);
        dataBtns.Children.Add(_autoUpdateDataBtn);
        dataBtns.Children.Add(logBtn);
        var dataCard = ActionRowCard("角色与物品数据更新", _dataDesc, dataBtns);
        dataCard.Padding = new Thickness(15, 10, 15, 10);
        page.Children.Add(dataCard);

        // 3. 屏幕下方提示 + 开机自启（一行双列）
        var toastCard = HalfToggleCard("屏幕下方提示", "显示切队与开关提示", _showToastBtn);
        toastCard.Padding = new Thickness(15, 10, 15, 10);
        var autoStartCard = HalfToggleCard("开机自启", "随系统登录自动启动", _autoStartBtn);
        autoStartCard.Padding = new Thickness(15, 10, 15, 10);
        page.Children.Add(TwoColumnRow(toastCard, autoStartCard));

        // 4. 软件版本更新 + 退出程序（一行双列，免滚动）
        var updateBtns = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        updateBtns.Children.Add(_appUpdateBtn);
        updateBtns.Children.Add(_appUpdateRecheckBtn);
        var updateCard = ActionRowCard("软件版本更新", _appUpdateDesc, updateBtns);
        updateCard.Padding = new Thickness(15, 10, 15, 10);
        var exitCard = ActionRowCard("退出程序", "关闭后台监听与浮窗",
            CompactBtn("退出程序", () => ExitRequested?.Invoke(), ghost: true));
        exitCard.Padding = new Thickness(15, 10, 15, 10);
        page.Children.Add(TwoColumnRow(updateCard, exitCard));

        return page;
    }

    private void OnAppUpdateClicked()
    {
        if (!string.IsNullOrWhiteSpace(_appUpdateUrl))
        {
            try
            {
                Process.Start(new ProcessStartInfo(_appUpdateUrl) { UseShellExecute = true });
            }
            catch
            {
                _appUpdateDesc.Text = "无法打开浏览器，请手动访问 GitHub";
                _appUpdateDesc.Foreground = Bad;
            }
            return;
        }

        CheckAppUpdateRequested?.Invoke();
    }

    private static bool AnchorsEqual(IReadOnlyList<FClickAnchor> a, IReadOnlyList<FClickAnchor> b)
    {
        if (a.Count != b.Count)
        {
            return false;
        }

        for (var i = 0; i < a.Count; i++)
        {
            if (!string.Equals(a[i].Name, b[i].Name, StringComparison.Ordinal)
                || Math.Abs(a[i].X - b[i].X) > 0.00005
                || Math.Abs(a[i].Y - b[i].Y) > 0.00005
                || a[i].Search != b[i].Search
                || a[i].MinGold != b[i].MinGold
                || a[i].MaxGold != b[i].MaxGold
                || a[i].MaxBox != b[i].MaxBox)
            {
                return false;
            }
        }

        return true;
    }

    // ── 快捷键录制与组合键处理 ────────────────────────────────────────────────

    private UIElement HotkeyWidget(string hotkeyId)
    {
        var wrap = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center,
        };

        var bindBtn = new Button
        {
            Content = "未设置",
            Height = 32,
            MinWidth = 86,
            FontSize = 12,
            Padding = new Thickness(10, 0, 10, 0),
            ToolTip = "点击设置快捷键（支持 Ctrl / Alt / Shift 组合）",
        };
        if (Theme.Ghost is { } g) bindBtn.Style = g;
        bindBtn.Click += (_, _) => BeginCapture(hotkeyId);

        var clearBtn = new Button
        {
            Content = "×",
            Width = 26,
            Height = 32,
            MinWidth = 26,
            FontSize = 13,
            Padding = new Thickness(0),
            Margin = new Thickness(4, 0, 0, 0),
            ToolTip = "删除快捷键",
            Visibility = Visibility.Collapsed,
        };
        if (Theme.Ghost is { } g2) clearBtn.Style = g2;
        clearBtn.Click += (_, _) => ClearHotkey(hotkeyId);

        wrap.Children.Add(bindBtn);
        wrap.Children.Add(clearBtn);
        _hotkeyWidgets[hotkeyId] = (bindBtn, clearBtn);
        return wrap;
    }

    private void RefreshHotkeyWidgets(string? liveModifierPreview = null)
    {
        foreach (var (id, (bindBtn, clearBtn)) in _hotkeyWidgets)
        {
            if (_capturingId == id)
            {
                bindBtn.Content = string.IsNullOrEmpty(liveModifierPreview) ? "请按键…" : liveModifierPreview;
                bindBtn.Foreground = Good;
                bindBtn.Background = KeycapBg;
                clearBtn.Visibility = Visibility.Collapsed;
                continue;
            }

            var code = Hotkeys.VkOf(_hotkeyMap, id);
            if (code == Hotkeys.None)
            {
                bindBtn.Content = "未设置";
                bindBtn.ToolTip = "点击设置快捷键（支持 Ctrl / Alt / Shift 组合）";
                if (Theme.Ghost is { } g) bindBtn.Style = g;
                bindBtn.ClearValue(Control.ForegroundProperty);
                bindBtn.ClearValue(Control.BackgroundProperty);
                clearBtn.Visibility = Visibility.Collapsed;
            }
            else
            {
                var name = Hotkeys.Name(code);
                bindBtn.Content = name;
                bindBtn.ToolTip = $"当前：{name}（点击重新录制）";
                if (Theme.Ghost is { } g) bindBtn.Style = g;
                bindBtn.Foreground = Text;
                bindBtn.Background = KeycapBg;
                clearBtn.Visibility = Visibility.Visible;
            }
        }
    }

    private void BeginCapture(string id)
    {
        if (_capturingId == id)
        {
            CancelCapture();
            return;
        }

        _capturingId = id;
        RefreshHotkeyWidgets();
        ShowHotkeyNotice($"正在为「{Hotkeys.Find(id)?.Label ?? id}」录制按键：可按单键或按住 Ctrl / Alt / Shift + 按键（按 Esc 取消）", warn: false);
    }

    private void CancelCapture()
    {
        if (_capturingId is null)
        {
            return;
        }

        _capturingId = null;
        RefreshHotkeyWidgets();
        _hotkeyNotice.Foreground = Hint;
        _hotkeyNotice.Text = "已取消录制。";
    }

    private void ClearHotkey(string id)
    {
        CancelCapture();
        var next = Hotkeys.Full(_hotkeyMap);
        next[id] = Hotkeys.None;
        _hotkeyMap = next;
        RefreshHotkeyWidgets();
        HotkeysChanged?.Invoke(next);
        ShowHotkeyNotice($"已删除「{Hotkeys.Find(id)?.Label ?? id}」的快捷键。", warn: false);
    }

    private void ClearAllHotkeys()
    {
        CancelCapture();
        var next = Hotkeys.All.ToDictionary(d => d.Id, _ => Hotkeys.None);
        _hotkeyMap = next;
        RefreshHotkeyWidgets();
        HotkeysChanged?.Invoke(next);
        ShowHotkeyNotice("已清空全部快捷键。", warn: false);
    }

    private void OnWindowPreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (_capturingId is null)
        {
            return;
        }

        if (_hotkeyWidgets.TryGetValue(_capturingId, out var pair))
        {
            var dep = e.OriginalSource as DependencyObject;
            while (dep is not null)
            {
                if (ReferenceEquals(dep, pair.BindBtn))
                {
                    return;
                }
                dep = VisualTreeHelper.GetParent(dep);
            }
        }

        CancelCapture();
    }

    private static (bool Ctrl, bool Alt, bool Shift) CurrentModifiers()
    {
        var mods = Keyboard.Modifiers;
        return (
            (mods & ModifierKeys.Control) != 0,
            (mods & ModifierKeys.Alt) != 0,
            (mods & ModifierKeys.Shift) != 0);
    }

    private void OnWindowPreviewKeyUp(object sender, KeyEventArgs e)
    {
        if (_capturingId is null)
        {
            return;
        }

        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        var vk = KeyInterop.VirtualKeyFromKey(key);
        if (Hotkeys.IsModifierKey(vk))
        {
            e.Handled = true;
            var (ctrl, alt, shift) = CurrentModifiers();
            var prefix = Hotkeys.ModifierPrefix(ctrl, alt, shift);
            RefreshHotkeyWidgets(prefix.Length > 0 ? prefix + "…" : null);
        }
    }

    private void OnWindowPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (_capturingId is null)
        {
            return;
        }

        e.Handled = true;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;

        if (key == Key.Escape)
        {
            CancelCapture();
            return;
        }

        var vk = KeyInterop.VirtualKeyFromKey(key);
        var (ctrl, alt, shift) = CurrentModifiers();

        // 按下修饰键本身时实时预览 "Ctrl+…" / "Ctrl+Shift+…"，等主键落下再完成录制
        if (Hotkeys.IsModifierKey(vk))
        {
            if (vk is 0x5B or 0x5C)
            {
                ShowHotkeyNotice("不支持 Win 键组合，请使用 Ctrl / Alt / Shift。", warn: true);
                return;
            }

            var prefix = Hotkeys.ModifierPrefix(ctrl, alt, shift);
            RefreshHotkeyWidgets(prefix.Length > 0 ? prefix + "…" : null);
            return;
        }

        var code = Hotkeys.Pack(vk, ctrl, alt, shift);
        if (!Hotkeys.IsBindable(code))
        {
            ShowHotkeyNotice($"「{Hotkeys.BaseKeyName(vk)}」不可作为快捷键主键。", warn: true);
            return;
        }

        if (Hotkeys.FeatureReservedReason(code) is { } reserved)
        {
            ShowHotkeyNotice(reserved, warn: true);
            return;
        }

        if (Hotkeys.GameplayConflictReason(code, _skillKey, _switchKeys) is { } conflict)
        {
            ShowHotkeyNotice(conflict, warn: true);
            return;
        }

        var clash = Hotkeys.All.FirstOrDefault(d => d.Id != _capturingId && Hotkeys.VkOf(_hotkeyMap, d.Id) == code);
        if (clash is not null)
        {
            ShowHotkeyNotice($"{Hotkeys.Name(code)} 已被「{clash.Label}」占用，请换一个或先删除它。", warn: true);
            return;
        }

        var targetId = _capturingId;
        _capturingId = null;

        var next = Hotkeys.Full(_hotkeyMap);
        next[targetId] = code;
        _hotkeyMap = next;
        RefreshHotkeyWidgets();
        HotkeysChanged?.Invoke(next);
        ShowHotkeyNotice($"已保存生效：{Hotkeys.Find(targetId)?.Label ?? targetId} = {Hotkeys.Name(code)}", warn: false);
    }

    private void ShowHotkeyNotice(string msg, bool warn)
    {
        _hotkeyNotice.Text = msg;
        _hotkeyNotice.Foreground = warn ? Bad : Good;
    }

    // ── F 点击坐标内嵌管理逻辑 ────────────────────────────────────────────────

    private void RefreshAnchorList(int selected)
    {
        _anchorList.Items.Clear();
        for (var i = 0; i < _anchors.Count; i++)
        {
            var a = _anchors[i];
            _anchorList.Items.Add(string.Format(CultureInfo.InvariantCulture,
                "{0,-14}  X={1,7:0.0000}  Y={2,7:0.0000}", a.Name, a.X, a.Y));
        }
        _anchorList.SelectedIndex = selected >= 0 && selected < _anchorList.Items.Count ? selected : -1;
        UpdateAnchorPreview();
    }

    private void UpdateAnchorPreview()
    {
        var show = _anchorPreview.IsChecked == true;
        OverlayPinRequested?.Invoke(show);
        _overlay.SetDeveloperAnchors(show ? _anchors : null);
    }

    private void CleanupAnchorPreview()
    {
        _dragOn = false;
        _overlay.SetDeveloperDrag(false);
        _overlay.SetDeveloperAnchors(null);
        OverlayPinRequested?.Invoke(false);
    }

    private void ToggleDrag()
    {
        if (_dragOn)
        {
            LockDrag();
            SayAnchor("已锁定坐标位置。");
            return;
        }

        _dragOn = true;
        if (_dragBtn is not null)
        {
            _dragBtn.Content = "已解锁（拖圈微调）";
            if (Theme.Active is { } active) _dragBtn.Style = active;
        }

        if (_anchorPreview.IsChecked != true)
        {
            _anchorPreview.IsChecked = true;
        }

        Topmost = false;
        Topmost = true;
        _overlay.SetDeveloperDrag(true, OnAnchorDragged);
        UpdateAnchorPreview();
        SayAnchor("直接在游戏画面拖圈，拖完点保存。");
    }

    private void LockDrag()
    {
        _dragOn = false;
        if (_dragBtn is not null)
        {
            _dragBtn.Content = "解锁坐标位置";
            if (Theme.Ghost is { } ghost) _dragBtn.Style = ghost;
        }
        _overlay.SetDeveloperDrag(false);
        UpdateAnchorPreview();
    }

    private void OnAnchorDragged(int index, double x, double y, bool final)
    {
        if (index < 0 || index >= _anchors.Count) return;
        if (_anchorList.SelectedIndex != index && index < _anchorList.Items.Count)
        {
            _anchorList.SelectedIndex = index;
        }
        if (!final || index >= _anchorList.Items.Count) return;

        var sel = _anchorList.SelectedIndex;
        var a = _anchors[index];
        _anchorList.Items[index] = string.Format(CultureInfo.InvariantCulture,
            "{0,-14}  X={1,7:0.0000}  Y={2,7:0.0000}", a.Name, a.X, a.Y);
        _anchorList.SelectedIndex = sel;
    }

    private void UndoAnchors()
    {
        if (_dragOn) LockDrag();
        _anchors.Clear();
        _anchors.AddRange(_savedAnchors.Select(a => a.Clone()));
        RefreshAnchorList(_anchors.Count > 0 ? 0 : -1);
        SayAnchor("已撤销未保存修改。");
    }

    private void ResetBuiltinAnchors()
    {
        var answer = MessageBox.Show(this,
            "使用内置 5 个初始坐标覆盖当前列表？",
            "重置初始坐标", MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (answer != MessageBoxResult.Yes) return;

        _anchors.Clear();
        _anchors.AddRange(FClickAnchors.CloneDefaults());
        RefreshAnchorList(0);
        SayAnchor("已恢复初始坐标，点保存生效。");
    }

    private void SaveAnchors()
    {
        foreach (var a in _anchors)
        {
            if (string.IsNullOrWhiteSpace(a.Name))
            {
                SayAnchor("存在空名称坐标，请先改名。", warn: true);
                return;
            }
        }

        var r = ConfigWriter.WriteFClickAnchorsFile(_configPath, _anchors);
        if (!r.Ok)
        {
            SayAnchor("保存失败：" + r.Error, warn: true);
            return;
        }

        _savedAnchors = _anchors.Select(a => a.Clone()).ToList();
        AnchorsSaved?.Invoke();
        SayAnchor($"已保存 {_anchors.Count} 个坐标并立即生效。");
    }

    private void AddAnchor()
    {
        var baseName = "未命名";
        var name = baseName;
        for (var n = 2; _anchors.Any(a => string.Equals(a.Name, name, StringComparison.Ordinal)); n++)
        {
            name = $"{baseName} {n}";
        }

        _anchors.Add(new FClickAnchor
        {
            Name = name,
            X = 0.5,
            Y = 0.5,
            Search = 40,
            MinGold = FClickAnchors.UnifiedMinGold,
            MaxGold = FClickAnchors.UnifiedMaxGold,
            MaxBox = FClickAnchors.UnifiedMaxBox,
        });
        RefreshAnchorList(_anchors.Count - 1);
        SayAnchor($"已新增「{name}」，解锁后拖圈定位并保存。");
    }

    private void DeleteSelectedAnchor()
    {
        var idx = _anchorList.SelectedIndex;
        if (idx < 0 || idx >= _anchors.Count) return;
        var removed = _anchors[idx].Name;
        _anchors.RemoveAt(idx);
        RefreshAnchorList(Math.Min(idx, _anchors.Count - 1));
        SayAnchor($"已删除「{removed}」，点保存生效。");
    }

    private void RenameSelectedAnchor()
    {
        var idx = _anchorList.SelectedIndex;
        if (idx < 0 || idx >= _anchors.Count) return;

        var current = _anchors[idx].Name;
        var next = PromptRename(current);
        if (next is null) return;

        next = next.Trim();
        if (next.Length == 0)
        {
            SayAnchor("名称不能为空。", warn: true);
            return;
        }

        for (var i = 0; i < _anchors.Count; i++)
        {
            if (i != idx && string.Equals(_anchors[i].Name, next, StringComparison.Ordinal))
            {
                SayAnchor($"已存在「{next}」。", warn: true);
                return;
            }
        }

        _anchors[idx].Name = next;
        RefreshAnchorList(idx);
        SayAnchor($"已改名为「{next}」，点保存生效。");
    }

    private string? PromptRename(string currentName)
    {
        var dlg = new Window
        {
            Title = "重命名坐标",
            Owner = this,
            Width = 340,
            Height = 180,
            ResizeMode = ResizeMode.NoResize,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ShowInTaskbar = false,
            Topmost = true,
        };
        Theme.Paint(dlg);

        var root = new StackPanel { Margin = new Thickness(18, 16, 18, 16) };
        root.Children.Add(new TextBlock { Text = "新坐标名称：", Foreground = Dim, FontSize = 12.5 });

        var box = new TextBox
        {
            Text = currentName,
            MinHeight = 34,
            FontSize = 14,
            Margin = new Thickness(0, 8, 0, 14),
            VerticalContentAlignment = VerticalAlignment.Center,
            Background = SidebarBg,
            Foreground = Text,
            BorderBrush = CardBorder,
            BorderThickness = new Thickness(1),
            Padding = new Thickness(8, 0, 8, 0),
        };
        if (Theme.Style("Box.Number") is { } st) box.Style = st;
        box.Width = double.NaN;
        box.HorizontalAlignment = HorizontalAlignment.Stretch;
        box.TextAlignment = TextAlignment.Left;
        root.Children.Add(box);

        string? result = null;
        var btns = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        var ok = CompactBtn("确定", () => { result = box.Text; dlg.DialogResult = true; dlg.Close(); }, primary: true);
        ok.IsDefault = true;
        var cancel = CompactBtn("取消", () => { dlg.DialogResult = false; dlg.Close(); }, ghost: true);
        cancel.Margin = new Thickness(8, 0, 0, 0);
        cancel.IsCancel = true;
        btns.Children.Add(ok);
        btns.Children.Add(cancel);
        root.Children.Add(btns);

        dlg.Content = root;
        Theme.AttachChrome(dlg);
        dlg.Loaded += (_, _) => { box.Focus(); box.SelectAll(); };
        return dlg.ShowDialog() == true ? result : null;
    }

    private ContextMenu BuildAnchorContextMenu()
    {
        var menuTemplate = new ControlTemplate(typeof(ContextMenu));
        var menuBorder = new FrameworkElementFactory(typeof(Border));
        menuBorder.SetValue(Border.BackgroundProperty, CardBg);
        menuBorder.SetValue(Border.BorderBrushProperty, CardBorder);
        menuBorder.SetValue(Border.BorderThicknessProperty, new Thickness(1));
        menuBorder.SetValue(Border.CornerRadiusProperty, new CornerRadius(8));
        menuBorder.SetValue(Border.PaddingProperty, new Thickness(4));
        menuBorder.AppendChild(new FrameworkElementFactory(typeof(ItemsPresenter)));
        menuTemplate.VisualTree = menuBorder;

        var hoverBg = new SolidColorBrush(Color.FromRgb(0x31, 0x38, 0x4E));
        hoverBg.Freeze();

        MenuItem MakeItem(string header, Brush fg, RoutedEventHandler onClick)
        {
            var tpl = new ControlTemplate(typeof(MenuItem));
            var bd = new FrameworkElementFactory(typeof(Border)) { Name = "Bd" };
            bd.SetValue(Border.BackgroundProperty, Brushes.Transparent);
            bd.SetValue(Border.CornerRadiusProperty, new CornerRadius(5));
            bd.SetValue(Border.PaddingProperty, new Thickness(14, 7, 22, 7));
            var cp = new FrameworkElementFactory(typeof(ContentPresenter));
            cp.SetValue(ContentPresenter.ContentSourceProperty, "Header");
            cp.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
            bd.AppendChild(cp);
            tpl.VisualTree = bd;

            var trig = new Trigger { Property = MenuItem.IsHighlightedProperty, Value = true };
            trig.Setters.Add(new Setter(Border.BackgroundProperty, hoverBg, "Bd"));
            tpl.Triggers.Add(trig);

            var mi = new MenuItem { Header = header, Foreground = fg, FontSize = 13, Template = tpl };
            mi.Click += onClick;
            return mi;
        }

        var menu = new ContextMenu { Template = menuTemplate, HasDropShadow = true };
        var addItem = MakeItem("新建", Text, (_, _) => AddAnchor());
        var renameItem = MakeItem("重命名", Text, (_, _) => RenameSelectedAnchor());
        var delItem = MakeItem("删除", Bad, (_, _) => DeleteSelectedAnchor());
        menu.Items.Add(addItem);
        menu.Items.Add(renameItem);
        menu.Items.Add(delItem);
        menu.Opened += (_, _) =>
        {
            var onItem = _rightClickedItem && _anchorList.SelectedIndex >= 0 && _anchorList.SelectedIndex < _anchors.Count;
            addItem.Visibility = onItem ? Visibility.Collapsed : Visibility.Visible;
            renameItem.Visibility = onItem ? Visibility.Visible : Visibility.Collapsed;
            delItem.Visibility = onItem ? Visibility.Visible : Visibility.Collapsed;
        };
        return menu;
    }

    private void SayAnchor(string msg, bool warn = false)
    {
        _anchorStatus.Text = msg;
        _anchorStatus.Foreground = warn ? Bad : Good;
    }

    // ── 统一排版构造器 ────────────────────────────────────────────────────────

    private static UIElement PageHeader(string title, string subtitle)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(2, 0, 0, 12) };
        row.Children.Add(new TextBlock
        {
            Text = title,
            Foreground = Text,
            FontSize = 18,
            FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Bottom,
        });
        row.Children.Add(new TextBlock
        {
            Text = subtitle,
            Foreground = Hint,
            FontSize = 12,
            VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(12, 0, 0, 2),
        });
        return row;
    }

    private static Border Card(UIElement child) => new()
    {
        Background = CardBg,
        BorderBrush = CardBorder,
        BorderThickness = new Thickness(1),
        CornerRadius = new CornerRadius(10),
        Padding = new Thickness(15, 12, 15, 12),
        Margin = new Thickness(0, 0, 0, 10),
        Child = child,
    };

    private static Grid TwoColumnRow(UIElement leftCard, UIElement rightCard)
    {
        var g = new Grid();
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(10) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        Grid.SetColumn(leftCard, 0);
        Grid.SetColumn(rightCard, 2);
        g.Children.Add(leftCard);
        g.Children.Add(rightCard);
        return g;
    }

    private static Border HalfToggleCard(string title, string desc, UIElement toggleBtn)
        => ActionRowCard(title, CardDesc(desc), toggleBtn);

    private static Border ActionRowCard(string title, string desc, UIElement rightControl)
        => ActionRowCard(title, CardDesc(desc), rightControl);

    private static Border ActionRowCard(string title, TextBlock descTb, UIElement rightControl)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var left = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
        left.Children.Add(CardTitle(title));
        descTb.Foreground = descTb.ReadLocalValue(TextBlock.ForegroundProperty) != DependencyProperty.UnsetValue ? descTb.Foreground : Hint;
        descTb.FontSize = 12;
        descTb.TextWrapping = TextWrapping.Wrap;
        descTb.Margin = new Thickness(0, 3, 0, 0);
        left.Children.Add(descTb);
        Grid.SetColumn(left, 0);
        grid.Children.Add(left);

        if (rightControl is FrameworkElement fe)
        {
            fe.VerticalAlignment = VerticalAlignment.Center;
        }
        Grid.SetColumn(rightControl, 1);
        grid.Children.Add(rightControl);

        return Card(grid);
    }

    private static TextBlock CardTitle(string text) => new()
    {
        Text = text,
        Foreground = Text,
        FontSize = 13.5,
        FontWeight = FontWeights.SemiBold,
    };

    private static TextBlock CardDesc(string text) => new()
    {
        Text = text,
        Foreground = Hint,
        FontSize = 12,
        TextWrapping = TextWrapping.Wrap,
    };

    private static Button CompactBtn(string text, Action onClick, bool primary = false, bool ghost = false)
    {
        var b = new Button
        {
            Content = text,
            MinWidth = 84,
            Height = 32,
            FontSize = 12.5,
            Padding = new Thickness(12, 0, 12, 0),
        };
        b.Click += (_, _) => onClick();
        if (primary && Theme.Primary is { } p) b.Style = p;
        else if (ghost && Theme.Ghost is { } g) b.Style = g;
        return b;
    }

    private static Button MiniBtn(string text, Action onClick)
    {
        var b = new Button
        {
            Content = text,
            MinWidth = 68,
            Height = 28,
            FontSize = 12,
            Padding = new Thickness(10, 0, 10, 0),
        };
        b.Click += (_, _) => onClick();
        if (Theme.Ghost is { } g) b.Style = g;
        return b;
    }

    private static Button ToggleBtn(Action onClick)
    {
        var b = new Button
        {
            MinWidth = 78,
            Height = 32,
            FontSize = 12.5,
            Padding = new Thickness(12, 0, 12, 0),
        };
        b.Click += (_, _) => onClick();
        return b;
    }

    private static void SetToggleVisual(Button btn, bool on)
    {
        btn.Content = on ? "已开启" : "已关闭";
        if (on && Theme.Primary is { } p) btn.Style = p;
        else if (!on && Theme.Ghost is { } g) btn.Style = g;
    }
}
