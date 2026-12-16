using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using SinGSH.Core;

namespace SinGSH;

/// <summary>
/// 从 BWIKI 增量更新角色技能与物品白名单（路线 B）：
/// 打开不自动扫描，需手动点「开始扫描」；点击后进入 3 分钟防限流冷却（关闭重开窗口保持倒计时）；
/// 扫出结果后逐条列出明细，由用户点「确认写入并生效」或「放弃」。
/// </summary>
internal sealed class DataUpdateDialog : Window
{
    private static Brush Text => Theme.Text ?? new SolidColorBrush(Color.FromRgb(0xE8, 0xEB, 0xF4));
    private static Brush Hint => Theme.Hint ?? new SolidColorBrush(Color.FromRgb(0x7D, 0x86, 0x9C));
    private static Brush Good => Theme.Yellow ?? new SolidColorBrush(Color.FromRgb(0xF0, 0xC8, 0x6A));
    private static Brush Bad => Theme.Red ?? new SolidColorBrush(Color.FromRgb(0xF0, 0x7A, 0x7A));
    private static Brush CardBg => Theme.Card ?? new SolidColorBrush(Color.FromRgb(0x23, 0x28, 0x38));
    private static Brush CardBorder => Theme.CardBorder ?? new SolidColorBrush(Color.FromRgb(0x33, 0x3C, 0x52));

    private readonly string _configPath;
    private readonly IReadOnlySet<string> _existingCharacters;
    private readonly TextBlock _status = new();
    private readonly ProgressBar _bar = new();
    private readonly TextBox _detail = new();
    private readonly Button _scanBtn;
    private readonly Button _refreshAllBtn;
    private readonly Button _confirmBtn;
    private readonly Button _actionBtn;
    private readonly DispatcherTimer _cooldownTimer;
    private CancellationTokenSource? _cts;
    private ObcWikiUpdater.ScanResult? _pendingScan;
    private bool _running;

    public event Action? Updated;

    public DataUpdateDialog(string configPath, IReadOnlySet<string> existingCharacters)
    {
        _configPath = configPath;
        _existingCharacters = existingCharacters;

        Title = "更新角色与物品数据";
        Width = 560;
        Height = 440;
        MinWidth = 480;
        MinHeight = 360;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        ResizeMode = ResizeMode.CanResize;
        ShowInTaskbar = false;
        Topmost = true;
        Theme.Paint(this);

        var root = new Grid { Margin = new Thickness(22, 18, 22, 18) };
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var head = new StackPanel { Margin = new Thickness(0, 0, 0, 12) };
        head.Children.Add(new TextBlock
        {
            Text = "从米游社官方观测枢 WIKI 增量更新数据",
            Foreground = Text,
            FontSize = 18,
            FontWeight = FontWeights.SemiBold,
        });
        head.Children.Add(new TextBlock
        {
            Text = "直连米游社官方观测枢拉取角色技能与物品白名单（背包掉落/地图探索、可捕获生物、武器、圣遗物），仅增量同步本地未收录项，经你确认后写入，绝不覆盖手改技能时间、队伍与黑白名单。",
            Foreground = Hint,
            FontSize = 12.5,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 5, 0, 0),
        });
        Grid.SetRow(head, 0);
        root.Children.Add(head);

        var progPanel = new StackPanel { Margin = new Thickness(0, 0, 0, 10) };
        _status.Text = "点击下方「开始扫描」检查米游社官方观测枢是否有新角色或新物品。";
        _status.Foreground = Text;
        _status.FontSize = 13;
        _status.TextWrapping = TextWrapping.Wrap;
        progPanel.Children.Add(_status);

        _bar.Height = 6;
        _bar.Margin = new Thickness(0, 8, 0, 0);
        _bar.IsIndeterminate = false;
        _bar.Value = 0;
        _bar.Foreground = new SolidColorBrush(Color.FromRgb(0x6B, 0x9B, 0xF8));
        _bar.Background = CardBg;
        _bar.BorderThickness = new Thickness(0);
        progPanel.Children.Add(_bar);
        Grid.SetRow(progPanel, 1);
        root.Children.Add(progPanel);

        _detail.IsReadOnly = true;
        _detail.TextWrapping = TextWrapping.Wrap;
        _detail.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        _detail.FontFamily = new FontFamily("Consolas, Microsoft YaHei UI");
        _detail.FontSize = 12.5;
        _detail.Background = Theme.Mantle ?? new SolidColorBrush(Color.FromRgb(0x17, 0x1A, 0x26));
        _detail.Foreground = Text;
        _detail.BorderBrush = CardBorder;
        _detail.BorderThickness = new Thickness(1);
        _detail.Padding = new Thickness(10, 8, 10, 8);
        _detail.Text = "就绪：点击「开始扫描」后将连接米游社官方观测枢检查未入库的新角色与新物品。";
        Grid.SetRow(_detail, 2);
        root.Children.Add(_detail);

        var footer = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 14, 0, 0),
        };

        _scanBtn = new Button
        {
            Content = "开始扫描",
            MinWidth = 104,
            MinHeight = 36,
            FontSize = 13,
            Margin = new Thickness(0, 0, 10, 0),
        };
        if (Theme.Primary is { } scanPrimary)
        {
            _scanBtn.Style = scanPrimary;
        }
        _scanBtn.Click += (_, _) => _ = RunScanAsync();

        _refreshAllBtn = new Button
        {
            Content = "全量刷新原值",
            MinWidth = 112,
            MinHeight = 36,
            FontSize = 13,
            Margin = new Thickness(0, 0, 10, 0),
            ToolTip = "重新拉取所有已有角色的官方技能原值（绝不覆盖手改技能时间、队伍与黑白名单）",
        };
        if (Theme.Ghost is { } refreshGhost)
        {
            _refreshAllBtn.Style = refreshGhost;
        }
        _refreshAllBtn.Click += (_, _) => _ = RunFullRefreshAsync();

        _confirmBtn = new Button
        {
            Content = "确认写入并生效",
            MinWidth = 132,
            MinHeight = 36,
            FontSize = 13,
            Margin = new Thickness(0, 0, 10, 0),
            Visibility = Visibility.Collapsed,
        };
        if (Theme.Primary is { } confirmPrimary)
        {
            _confirmBtn.Style = confirmPrimary;
        }
        _confirmBtn.Click += (_, _) => ConfirmApply();

        _actionBtn = new Button
        {
            Content = "关闭",
            MinWidth = 84,
            MinHeight = 36,
            FontSize = 13,
        };
        if (Theme.Ghost is { } g)
        {
            _actionBtn.Style = g;
        }
        _actionBtn.Click += (_, _) =>
        {
            if (_running)
            {
                _cts?.Cancel();
                _actionBtn.IsEnabled = false;
                _status.Text = "正在取消…";
            }
            else if (_pendingScan is not null)
            {
                _pendingScan = null;
                _confirmBtn.Visibility = Visibility.Collapsed;
                _actionBtn.Content = "关闭";
                _status.Foreground = Hint;
                _status.Text = "已放弃本次新增，未改动本地配置。";
                _detail.AppendText(Environment.NewLine + Environment.NewLine + "已放弃本次写入。");
                _detail.ScrollToEnd();
                RefreshCooldownUi();
            }
            else
            {
                Close();
            }
        };

        footer.Children.Add(_scanBtn);
        footer.Children.Add(_refreshAllBtn);
        footer.Children.Add(_confirmBtn);
        footer.Children.Add(_actionBtn);
        Grid.SetRow(footer, 3);
        root.Children.Add(footer);

        Content = root;
        Theme.AttachChrome(this);

        _cooldownTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _cooldownTimer.Tick += (_, _) => RefreshCooldownUi();
        _cooldownTimer.Start();
        RefreshCooldownUi();

        Closed += (_, _) =>
        {
            _cooldownTimer.Stop();
            _cts?.Cancel();
        };
    }

    private TimeSpan RemainingCooldown() => DataUpdateHistory.RemainingCooldown();

    private void RefreshCooldownUi()
    {
        if (_running || DataUpdateHistory.IsScanning)
        {
            _scanBtn.IsEnabled = false;
            _refreshAllBtn.IsEnabled = false;
            _scanBtn.Content = _running ? "扫描中…" : "后台同步中…";
            return;
        }

        var remain = RemainingCooldown();
        if (remain > TimeSpan.Zero)
        {
            var secs = (int)Math.Ceiling(remain.TotalSeconds);
            _scanBtn.IsEnabled = false;
            _refreshAllBtn.IsEnabled = false;
            _scanBtn.Content = $"冷却中 ({secs / 60:00}:{secs % 60:00})";
            if (_pendingScan is null && _detail.Text.StartsWith("就绪：", StringComparison.Ordinal))
            {
                _status.Foreground = Hint;
                _status.Text = $"请等待 {secs} 秒后再扫描。";
            }
        }
        else
        {
            _scanBtn.IsEnabled = true;
            _refreshAllBtn.IsEnabled = true;
            _scanBtn.Content = "开始扫描";
            if (_pendingScan is null && _detail.Text.StartsWith("就绪：", StringComparison.Ordinal))
            {
                _status.Foreground = Text;
                _status.Text = "点击下方「开始扫描」检查米游社官方观测枢是否有新角色或新物品。";
            }
        }
    }

    private async Task RunScanAsync()
    {
        if (_running || RemainingCooldown() > TimeSpan.Zero || !DataUpdateHistory.TryBeginScan())
        {
            RefreshCooldownUi();
            return;
        }

        _running = true;
        _pendingScan = null;
        DataUpdateHistory.MarkScanCooldown();
        _confirmBtn.Visibility = Visibility.Collapsed;
        _confirmBtn.IsEnabled = true;
        _actionBtn.Content = "取消";
        _actionBtn.IsEnabled = true;
        _bar.IsIndeterminate = true;
        _bar.Value = 0;
        _status.Foreground = Text;
        RefreshCooldownUi();

        _cts = new CancellationTokenSource();
        var lines = new List<string>();
        var progress = new Progress<string>(msg =>
        {
            _status.Text = msg;
            lines.Add($"[{DateTime.Now:HH:mm:ss}] {msg}");
            _detail.Text = string.Join(Environment.NewLine, lines);
            _detail.ScrollToEnd();
        });

        Log.Info("官方观测枢数据更新：开始手动增量扫描");
        ObcWikiUpdater.ScanResult scan;
        try
        {
            scan = await ObcWikiUpdater.ScanAsync(_configPath, _existingCharacters, progress, _cts.Token);
        }
        finally
        {
            DataUpdateHistory.EndScan();
            _running = false;
        }

        _bar.IsIndeterminate = false;
        _bar.Value = 100;
        _actionBtn.IsEnabled = true;
        RefreshCooldownUi();

        if (!scan.Ok)
        {
            _status.Foreground = Bad;
            _status.Text = scan.Error ?? "扫描失败";
            _actionBtn.Content = "关闭";
            Log.Warn($"官方观测枢数据更新失败：{scan.Error}（已查角色={scan.CheckedCharPages}，已查圣遗物={scan.CheckedItemPages}）");
            lines.Add("");
            lines.Add("结果：" + (scan.Error ?? "扫描失败"));
            _detail.Text = string.Join(Environment.NewLine, lines);
            _detail.ScrollToEnd();
            return;
        }

        Log.Info($"官方观测枢数据更新扫描完成：新增角色 {scan.NewCharacters.Count} 名、新增物品 {scan.NewItems.Count} 件"
                 + $"（拉取角色 {scan.CheckedCharPages} 页、圣遗物 {scan.CheckedItemPages} 套，缓存跳过 {scan.SkippedByCache} 条"
                 + (string.IsNullOrEmpty(scan.Warning) ? "" : $"；备注：{scan.Warning}") + "）");

        lines.Add("");
        var hasNew = scan.NewCharacters.Count > 0 || scan.NewItems.Count > 0;
        if (!hasNew)
        {
            DataUpdateHistory.Record(_configPath, "手动检查", scan, null);
            _status.Foreground = Good;
            _status.Text = "扫描完成：本轮未发现新增角色或可拾取物品。";
            _actionBtn.Content = "关闭";
            lines.Add("本轮未发现新增角色或可拾取物品，无需改动。");
            if (!string.IsNullOrEmpty(scan.Warning))
            {
                lines.Add("备注：" + scan.Warning);
            }

            _detail.Text = string.Join(Environment.NewLine, lines);
            _detail.ScrollToEnd();
            Updated?.Invoke();
            return;
        }

        _pendingScan = scan;
        _status.Foreground = Good;
        _status.Text = $"发现新角色 {scan.NewCharacters.Count} 名、新物品 {scan.NewItems.Count} 件 — 请核对下方明细后点击「确认写入并生效」或「放弃」。";
        _confirmBtn.Visibility = Visibility.Visible;
        _actionBtn.Content = "放弃";

        lines.Add("════════ 待确认新增明细 ════════");

        if (scan.NewCharacters.Count > 0)
        {
            lines.Add($"【新增角色（{scan.NewCharacters.Count} 名）】");
            foreach (var (name, skills) in scan.NewCharacters.OrderBy(kv => kv.Key, StringComparer.Ordinal))
            {
                var elem = scan.NewElements.TryGetValue(name, out var el) ? $"[{el}] " : "";
                var parts = new List<string>();
                if (skills.TryGetValue("E", out var e))
                {
                    parts.Add("E:" + FormatSkill(e));
                }

                if (skills.TryGetValue("Q", out var q))
                {
                    parts.Add("Q:" + FormatSkill(q));
                }

                lines.Add($"  + {elem}{name}  （{string.Join(" / ", parts)}）");
            }
        }

        if (scan.NewItems.Count > 0)
        {
            lines.Add($"【新增可拾取物品（{scan.NewItems.Count} 件）】");
            foreach (var item in scan.NewItems)
            {
                lines.Add($"  + {item.Name}  [{item.SourceTag}]");
            }
        }

        if (!string.IsNullOrEmpty(scan.Warning))
        {
            lines.Add("");
            lines.Add("备注：" + scan.Warning);
        }

        _detail.Text = string.Join(Environment.NewLine, lines);
        _detail.ScrollToEnd();
    }

    private void ConfirmApply()
    {
        if (_pendingScan is null)
        {
            return;
        }

        _confirmBtn.IsEnabled = false;
        var applied = ObcWikiUpdater.Apply(_configPath, _pendingScan);
        if (!applied.Ok)
        {
            _status.Foreground = Bad;
            _status.Text = applied.Error ?? "写入失败";
            Log.Fail("官方观测枢数据更新写入失败：" + applied.Error);
            _confirmBtn.IsEnabled = true;
            return;
        }

        DataUpdateHistory.Record(_configPath, "手动更新", _pendingScan, applied);
        var charNames = string.Join("、", _pendingScan.NewCharacters.Keys);
        var itemNames = string.Join("、", _pendingScan.NewItems.Select(x => x.Name));
        Log.Info($"官方观测枢数据更新已确认写入：角色 +{applied.AddedCharacters}（{(charNames.Length == 0 ? "无" : charNames)}），"
                 + $"物品 +{applied.AddedItems}（{(itemNames.Length == 0 ? "无" : itemNames)}）");

        _pendingScan = null;
        _confirmBtn.Visibility = Visibility.Collapsed;
        _actionBtn.Content = "关闭";
        _status.Foreground = Good;
        _status.Text = $"已写入并热生效：新增角色 {applied.AddedCharacters} 名、新增物品 {applied.AddedItems} 件。";
        _detail.AppendText(Environment.NewLine + Environment.NewLine + "✔ 已确认写入并立即热重载生效。");
        _detail.ScrollToEnd();
        RefreshCooldownUi();

        Updated?.Invoke();
    }

    private async Task RunFullRefreshAsync()
    {
        if (_running || RemainingCooldown() > TimeSpan.Zero || !DataUpdateHistory.TryBeginScan())
        {
            RefreshCooldownUi();
            return;
        }

        _running = true;
        _pendingScan = null;
        DataUpdateHistory.MarkScanCooldown();
        _confirmBtn.Visibility = Visibility.Collapsed;
        _actionBtn.Content = "取消";
        _actionBtn.IsEnabled = true;
        _bar.IsIndeterminate = true;
        _bar.Value = 0;
        _status.Foreground = Text;
        RefreshCooldownUi();

        _cts = new CancellationTokenSource();
        var lines = new List<string>();
        var progress = new Progress<string>(msg =>
        {
            _status.Text = msg;
            lines.Add($"[{DateTime.Now:HH:mm:ss}] {msg}");
            _detail.Text = string.Join(Environment.NewLine, lines);
            _detail.ScrollToEnd();
        });

        Log.Info("官方观测枢数据更新：开始全量刷新已有角色原值");
        ObcWikiUpdater.FullRefreshResult res;
        try
        {
            res = await ObcWikiUpdater.RefreshAllCharactersAsync(_configPath, progress, _cts.Token);
        }
        finally
        {
            DataUpdateHistory.EndScan();
            _running = false;
        }

        _bar.IsIndeterminate = false;
        _bar.Value = 100;
        _actionBtn.IsEnabled = true;
        _actionBtn.Content = "关闭";
        RefreshCooldownUi();

        if (!res.Ok)
        {
            _status.Foreground = Bad;
            _status.Text = res.Error ?? "全量刷新失败";
            Log.Warn("官方观测枢全量刷新失败：" + res.Error);
            return;
        }

        _status.Foreground = Good;
        _status.Text = $"已全量刷新 {res.RefreshedCharacters} 名角色原值并热生效（手改覆盖完好保留）。";
        Log.Info($"官方观测枢全量刷新完成：成功 {res.RefreshedCharacters} 名，失败 {res.FailedCharacters} 名");
        Updated?.Invoke();
    }

    private static string FormatSkill(SkillEntry entry)
    {
        var tap = entry.Tap;
        if (tap is null)
        {
            return "无数据";
        }

        var cd = tap.Cd.HasValue ? $"CD {tap.Cd.Value.ToString("0.#", CultureInfo.InvariantCulture)}s" : "";
        var dur = tap.Dur.HasValue ? $"持续 {tap.Dur.Value.ToString("0.#", CultureInfo.InvariantCulture)}s" : "";
        return string.Join(" ", new[] { cd, dur }.Where(s => s.Length > 0));
    }
}
