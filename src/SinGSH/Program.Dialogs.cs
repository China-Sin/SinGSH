using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Threading;
using SinGSH.Core;
using Drawing = System.Drawing;
using Drawing2D = System.Drawing.Imaging;

namespace SinGSH;

internal sealed partial class Host
{

    private void OpenControlCenter()
    {
        if (_controlCenter is not null)
        {
            _controlCenter.Refresh(BuildControlCenterSnapshot());
            Raise(_controlCenter);
            return;
        }

        var win = new ControlCenterWindow(_configPath, _overlay, BuildControlCenterSnapshot());
        CenterOnGame(win);
        _controlCenter = win;

        win.RescanTeamRequested += () => _ = RescanTeam();
        win.SetupTravelerRequested += OpenTravelerSettings;
        win.TeamAutoIntervalPicked += SetTeamAutoInterval;
        win.EditSkillTimeRequested += OpenSkillTimeEditor;
        win.DisplaySettingsRequested += () => OpenDisplaySettings(0);
        win.ResetBarsRequested += ResetAllBars;

        win.AutoPickToggled += () => ApplyAutoPick(!S.AutoPick);
        win.AutoPickFastChainToggled += () => ApplyAutoPickFastChain(!S.AutoPickFastChain);
        win.AutoPickListsRequested += () => OpenPickLists(false);
        win.AutoPickParamsRequested += () => OpenDeveloperSection(DeveloperSection.AutoPickParams);

        win.FClickConfirmToggled += () => ApplyFClickConfirm(!S.FClickConfirm);
        win.OverlayPinRequested += pin => _controlCenterPinOverlay = pin;
        win.AnchorsSaved += () => ReloadConfig(_clock.NowMs);

        win.MiyousheRequested += OnMiyousheClicked;
        win.MiyousheReloginRequested += OpenMiyousheLogin;
        win.DailyNoteVerifyRequested += OpenMiyousheVerify;
        win.DailyNoteRefreshRequested += () => _ = RefreshDailyNoteAsync("手动刷新", manual: true);
        win.DailyNoteRefreshIntervalPicked += ApplyDailyNoteRefreshMinutes;
        win.ResinNotifyToggled += () => ApplyResinNotify(!S.ResinNotifyEnabled);
        win.UpdateDataRequested += OpenDataUpdater;
        win.AutoUpdateDataToggled += () => ApplyAutoUpdateData(!S.AutoUpdateData);
        win.DataUpdateLogRequested += OpenDataUpdateLog;
        win.ShowToastToggled += () => ApplyShowToast(!S.ShowToast);
        win.AutoStartToggled += () => ApplyAutoStart(!AutoStart.IsEnabled());
        win.CaptureModeToggled += () => ApplyCaptureMode(Settings.NormalizeCaptureMode(S.CaptureMode) == "wgc" ? "bitblt" : "wgc");
        win.UiThemeToggled += () => ApplyUiTheme(Settings.NormalizeUiTheme(S.UiTheme) == "light" ? "dark" : "light");
        win.HotkeysOnlyInGameToggled += () => ApplyHotkeysOnlyInGame(!S.HotkeysOnlyInGame);
        win.CheckAppUpdateRequested += () => _ = CheckAppUpdateAsync(silent: false);
        win.OpenAppUpdateRequested += OpenAppUpdateDialog;
        win.ExitRequested += () => BeginShutdown(0);
        win.HotkeysChanged += SaveHotkeysInline;

        win.Closed += (_, _) =>
        {
            _controlCenter = null;
            _controlCenterPinOverlay = false;
        };
        win.Show();
        Raise(win);
        Log.Info("打开时序助手（5 分页免滚动统一设置窗）");
    }

    private void ApplyHotkeysOnlyInGame(bool want)
    {
        var r = ConfigWriter.WriteHotkeysOnlyInGameFile(_configPath, want);
        if (!r.Ok)
        {
            Log.Warn($"写「快捷键仅游戏前台生效」失败：{r.Error}");
            ShowToast("功能 快捷键仅前台：保存失败");
            RefreshControlCenter();
            return;
        }

        S.HotkeysOnlyInGame = want;
        RefreshControlCenter();
        ShowToast($"功能 快捷键仅游戏前台：{(want ? "开启" : "关闭")}");
        Log.Info(want
            ? "快捷键仅游戏前台：已开（除「打开时序助手」外，其余热键仅在原神前台响应）"
            : "快捷键仅游戏前台：已关（全部快捷键全局响应）");
    }

    private void ApplyCaptureMode(string mode)
    {
        var normalized = Settings.NormalizeCaptureMode(mode);
        if (normalized == "wgc" && !ScreenCapture.IsWgcSupported)
        {
            ShowToast("当前系统不支持 WGC 抓屏，已保持 BitBlt 兼容模式");
            Log.Warn("尝试切换 WGC 抓屏失败：系统不支持 GraphicsCaptureSession");
            RefreshControlCenter();
            return;
        }

        var r = ConfigWriter.WriteCaptureModeFile(_configPath, normalized);
        if (!r.Ok)
        {
            Log.Warn($"写「抓屏模式」失败：{r.Error}");
            ShowToast("功能 抓屏模式：保存失败");
            RefreshControlCenter();
            return;
        }

        S.CaptureMode = normalized;
        ScreenCapture.SetMode(normalized);
        RefreshControlCenter();
        ShowToast(normalized == "wgc" ? "抓屏模式：WGC 硬件抓帧（异常自动回退）" : "抓屏模式：BitBlt 兼容模式");
        Log.Info($"抓屏模式已切换为：{normalized}");
    }

    private void ApplyUiTheme(string mode)
    {
        var normalized = Settings.NormalizeUiTheme(mode);
        var r = ConfigWriter.WriteUiThemeFile(_configPath, normalized);
        if (!r.Ok)
        {
            Log.Warn($"写「界面主题」失败：{r.Error}");
            ShowToast("界面主题：保存失败");
            return;
        }

        S.UiTheme = normalized;
        Theme.SetMode(_app, normalized);
        _tray?.SetLightTheme(Theme.IsLight);
        Log.Info($"设置界面主题已切换为：{(Theme.IsLight ? "白色模式（Pro Light）" : "深色模式（Pro Dark）")}");

        // 原地无缝重建控制中心并保留位置与当前页签，实现即时换肤（先解绑 Owned 子窗，避免关旧主窗把未保存编辑一起关掉）
        if (_controlCenter is { } oldWin)
        {
            var prevLeft = oldWin.Left;
            var prevTop = oldWin.Top;
            var prevPage = oldWin.CurrentPageKey;
            var ownedChildren = oldWin.OwnedWindows.Cast<Window>().ToList();
            foreach (var child in ownedChildren)
            {
                child.Owner = null;
            }

            oldWin.Close();
            OpenControlCenter();
            if (_controlCenter is { } newWin)
            {
                newWin.WindowStartupLocation = WindowStartupLocation.Manual;
                newWin.Left = prevLeft;
                newWin.Top = prevTop;
                newWin.SelectPage(prevPage);
                foreach (var child in ownedChildren)
                {
                    if (child.IsLoaded && child.IsVisible)
                    {
                        child.Owner = newWin;
                    }
                }
            }
        }
    }

    private void OpenAppUpdateDialog()
    {
        if (_appUpdateResult is not { Ok: true, HasUpdate: true } result)
        {
            _ = CheckAppUpdateAsync(silent: false);
            return;
        }

        var dlg = new AppUpdateDialog(result);
        AttachOwner(dlg);
        CenterOnGame(dlg);
        dlg.RestartRequested += () => BeginShutdown(0);
        dlg.ShowDialog();
    }

    private void ApplyResinNotify(bool want)
    {
        var r = ConfigWriter.WriteResinNotifyFile(_configPath, want);
        if (!r.Ok)
        {
            Log.Warn($"写「满树脂提醒」开关失败：{r.Error}");
            ShowToast("功能 满树脂提醒：保存失败");
            RefreshControlCenter();
            return;
        }

        S.ResinNotifyEnabled = want;
        if (_dailyNote is { } cached)
        {
            UpdateDailyNoteIndicators(cached);
        }
        else if (!want)
        {
            _tray?.SetAlertBadge(false);
        }

        RefreshControlCenter();
        ShowToast($"功能 便笺提醒：{(want ? "开启" : "关闭")}");
        Log.Info($"米游社实时便笺提醒：{(want ? $"已开启（体力 > {MiyousheService.ResinAlertThreshold} 或宝钱 > {MiyousheService.HomeCoinAlertThreshold} 时提示）" : "已关闭")}");
    }

    private void ApplyDailyNoteRefreshMinutes(int minutes)
    {
        var clamped = Math.Max(0, minutes);
        var r = ConfigWriter.WriteDailyNoteRefreshMinutesFile(_configPath, clamped);
        if (!r.Ok)
        {
            Log.Warn($"写「实时便笺自动刷新间隔」失败：{r.Error}");
            ShowToast("功能 便笺自动刷新：保存失败");
            RefreshControlCenter();
            return;
        }

        S.DailyNoteRefreshMinutes = clamped;
        RefreshControlCenter();
        ShowToast(clamped <= 0 ? "功能 便笺自动刷新：关闭" : $"功能 便笺自动刷新：每 {clamped} 分钟");
        Log.Info(clamped <= 0
            ? "米游社实时便笺自动刷新：已关闭（仅手动刷新）"
            : $"米游社实时便笺自动刷新：已设为每 {clamped} 分钟");

        if (clamped > 0 && _miyoushe is { IsLoggedIn: true }
            && (DateTimeOffset.UtcNow - _lastDailyNotePollUtc).TotalMinutes >= clamped)
        {
            _ = RefreshDailyNoteAsync("切换间隔", manual: false);
        }
    }

    private async Task CheckAppUpdateAsync(bool silent)
    {
        if (_shuttingDown || Interlocked.CompareExchange(ref _appUpdateBusy, 1, 0) != 0)
        {
            return;
        }

        try
        {
            if (!silent)
            {
                _appUpdateChecking = true;
                RefreshControlCenter();
            }

            var result = await AppUpdateChecker.CheckLatestAsync(AppVersion.Text);
            if (_shuttingDown)
            {
                return;
            }

            await _app.Dispatcher.InvokeAsync(() =>
            {
                _appUpdateChecking = false;
                // 静默检查若网络失败且之前已有结果，保留之前结果不覆盖成错误提示
                if (silent && !result.Ok && _appUpdateResult is not null)
                {
                    Log.Info($"软件版本静默检查未完成：{result.Error}");
                    return;
                }

                // 静默检查失败不把界面染红，保持“当前版本 vX.Y.Z”等用户手动点检查
                if (silent && !result.Ok)
                {
                    Log.Info($"软件版本静默检查未完成：{result.Error}");
                    return;
                }

                _appUpdateResult = result;
                if (result.Ok && result.HasUpdate)
                {
                    Log.Info($"发现软件新版 v{result.LatestVersion}（当前 v{result.CurrentVersion}），已点亮侧边栏提醒");
                }
                else if (!silent)
                {
                    Log.Info(result.Ok
                        ? $"软件版本检查：当前 v{result.CurrentVersion} 已是最新"
                        : $"软件版本检查失败：{result.Error}");
                }

                RefreshControlCenter();
            });
        }
        catch (Exception e)
        {
            Log.Warn($"软件版本检查异常：{e.Message}");
            await _app.Dispatcher.InvokeAsync(() =>
            {
                _appUpdateChecking = false;
                RefreshControlCenter();
            });
        }
        finally
        {
            Interlocked.Exchange(ref _appUpdateBusy, 0);
        }
    }

    private void OpenMiyousheVerify()
    {
        if (_miyoushe is null || !_miyoushe.IsLoggedIn)
        {
            OpenMiyousheLogin();
            return;
        }

        if (_miyousheVerifyWin is not null)
        {
            Raise(_miyousheVerifyWin);
            return;
        }

        var win = new MiyousheVerifyWindow(_miyoushe);
        AttachOwner(win);
        CenterOnGame(win);
        _miyousheVerifyWin = win;
        win.Closed += (_, _) => _miyousheVerifyWin = null;

        try
        {
            win.ShowDialog();
        }
        catch (Exception e)
        {
            Log.Warn($"打开米游社人机验证窗失败：{e.Message}");
            return;
        }
        finally
        {
            _miyousheVerifyWin = null;
        }

        if (win.CapturedNote is { } captured)
        {
            _dailyNote = captured;
            _dailyNoteNeedVerify = false;
            _dailyNoteStatus = null;
            _lastDailyNotePollUtc = DateTimeOffset.UtcNow;
            _lastManualNoteRefreshUtc = DateTimeOffset.MinValue;
            UpdateDailyNoteIndicators(captured);
            RefreshControlCenter();
            Log.Info($"米游社实时便笺（官方验证页同步）：树脂 {captured.CurrentResin}/{captured.MaxResin}，"
                     + $"委托 {captured.FinishedTasks}/{captured.TotalTasks}，"
                     + $"宝钱 {captured.CurrentHomeCoin}/{captured.MaxHomeCoin}");
        }
        else if (win.VerifiedOk)
        {
            _dailyNoteNeedVerify = false;
            _dailyNoteStatus = "验证已通过，正在刷新实时便笺…";
            _lastManualNoteRefreshUtc = DateTimeOffset.MinValue;
            RefreshControlCenter();
            Log.Info("米游社实时便笺人机验证已通过，立即刷新实时便笺");
            _ = RefreshDailyNoteAsync("验证后", manual: false);
        }
    }

    private async Task RefreshDailyNoteAsync(string reason, bool manual)
    {
        if (_shuttingDown || _miyoushe is null || !_miyoushe.IsLoggedIn)
        {
            return;
        }

        var nowUtc = DateTimeOffset.UtcNow;
        if (manual && (nowUtc - _lastManualNoteRefreshUtc).TotalSeconds < 10)
        {
            _dailyNoteStatus = "刷新过于频繁，请稍候再试";
            RefreshControlCenter();
            return;
        }

        if (Interlocked.CompareExchange(ref _dailyNoteBusy, 1, 0) != 0)
        {
            return;
        }

        try
        {
            if (manual)
            {
                _lastManualNoteRefreshUtc = nowUtc;
            }

            _lastDailyNotePollUtc = nowUtc;
            _dailyNoteLoading = true;
            RefreshControlCenter();

            var res = await _miyoushe.FetchDailyNoteAsync();
            if (_shuttingDown)
            {
                return;
            }

            await _app.Dispatcher.InvokeAsync(() =>
            {
                _dailyNoteLoading = false;
                if (res.Ok && res.Note is { } note)
                {
                    _dailyNote = note;
                    _dailyNoteStatus = null;
                    _dailyNoteNeedVerify = false;
                    UpdateDailyNoteIndicators(note);
                    var transLog = note.TransformerObtained
                        ? $"，质变仪 {(note.TransformerReady ? "已就绪" : $"剩{note.TransformerDays}天{note.TransformerHours}时")}"
                        : "";
                    Log.Info($"米游社实时便笺（{reason}）：树脂 {note.CurrentResin}/{note.MaxResin}，"
                             + $"委托 {note.FinishedTasks}/{note.TotalTasks}，"
                             + $"宝钱 {note.CurrentHomeCoin}/{note.MaxHomeCoin}{transLog}");
                }
                else
                {
                    _dailyNoteStatus = res.Message;
                    _dailyNoteNeedVerify = res.NeedChallenge;
                    if (res.NeedLogin)
                    {
                        _dailyNote = null;
                        _dailyNoteNeedVerify = false;
                        _tray?.SetTooltipStatus(null);
                        _tray?.SetAlertBadge(false);
                        NotifyMiyousheExpired();
                    }
                    else if (_dailyNote is { } prevNote)
                    {
                        UpdateDailyNoteIndicators(prevNote);
                    }
                    Log.Warn($"米游社实时便笺（{reason}）：{res.Message}");
                }

                RefreshControlCenter();
            });
        }
        catch (Exception e)
        {
            Log.Warn($"米游社实时便笺（{reason}）异常：{e.Message}");
            await _app.Dispatcher.InvokeAsync(() =>
            {
                _dailyNoteLoading = false;
                _dailyNoteStatus = "获取异常：" + e.Message;
                RefreshControlCenter();
            });
        }
        finally
        {
            Interlocked.Exchange(ref _dailyNoteBusy, 0);
        }
    }

    private void UpdateDailyNoteIndicators(MiyousheDailyNote rawNote)
    {
        var now = DateTimeOffset.Now;
        var nowUtc = now.ToUniversalTime();
        var est = MiyousheService.EstimateCurrentNote(rawNote, now);
        var stale = _dailyNoteNeedVerify || !string.IsNullOrWhiteSpace(_dailyNoteStatus);
        _tray?.SetTooltipStatus(MiyousheService.FormatTrayTooltip(rawNote, now, stale));

        // 同步失败（如 1034 待验证）或关闭提醒时清除角标且不弹窗，避免误报
        var alert = MiyousheService.EvaluateDailyNoteAlert(
            est,
            S.ResinNotifyEnabled,
            stale,
            nowUtc,
            _lastDailyNoteAlertUtc);

        _tray?.SetAlertBadge(alert.HasAlert);

        if (alert.ShouldPopup)
        {
            _lastDailyNoteAlertUtc = nowUtc;
            ShowDailyNoteAlertToast(alert.Title, alert.Message, MiyousheService.DailyNoteAlertDisplayMs);
            Log.Info($"米游社实时便笺提醒已发送（{alert.Title}）：{alert.Message}");
        }
    }

    private void ShowDailyNoteAlertToast(string title, string message, int durationMs)
    {
        try
        {
            _dailyNoteToastWin ??= new DailyNoteToastWindow();
            _dailyNoteToastWin.ShowAlert(title, message, durationMs);
        }
        catch (Exception e)
        {
            Log.Warn($"实时便笺浮层提示显示失败：{e.Message}");
        }
    }

    private void SaveHotkeysInline(IReadOnlyDictionary<string, int> chosen)
    {
        // 录制完成瞬间，底层键盘钩子队列里可能还躺着刚才那一下按下的 RawKey：
        // 开 350ms 静默窗并把此刻正按住的键加入 _hotkeyHeld，防止录制的那一下当场触发刚绑好的动作（如关闭助手或退出）。
        _suppressHotkeysUntilMs = _clock.NowMs + 350;
        foreach (var code in chosen.Values)
        {
            var baseVk = code & 0xFF;
            if (baseVk != 0 && (Win32.GetAsyncKeyState(baseVk) & 0x8000) != 0)
            {
                _hotkeyHeld.Add(baseVk);
            }
        }

        var written = ConfigWriter.WriteHotkeysFile(_configPath, chosen);
        if (!written.Ok)
        {
            Log.Fail($"写快捷键失败，配置未改动：{written.Error}");
            _tray?.Notify("没写进去", written.Error ?? "未知原因", true);
            RefreshControlCenter();
            return;
        }

        ReloadConfig(_clock.NowMs);
        Log.Info($"时序助手已更新快捷键：{Hotkeys.Summary(chosen)}");
    }

    private void ResetAllBars()
    {
        _resolver.Reset();
        _skillDownMs = -1;
        var cleared = _engine.ClearAllBars();
        ShowToast(cleared == 0
            ? "功能 重置计数：当前没有 CD/DUR"
            : $"功能 重置计数：已清空 {cleared} 条");
        Log.Info($"重置计数：清空 {cleared} 条 CD/DUR");
    }

    private ControlCenterSnapshot BuildControlCenterSnapshot()
    {
        var tName = S.TravelerName.Trim();
        var tElem = S.TravelerElement.Trim();
        var travelerSummary = tName.Length == 0
            ? "主角：未设置"
            : $"主角：{tName} · {(tElem.Length == 0 ? "未选元素" : tElem + "主")}";

        var loggedIn = _miyoushe?.IsLoggedIn ?? false;
        var signedToday = loggedIn && (_miyoushe?.IsSignedToday(DateTime.Now) ?? false);
        var account = loggedIn && _miyoushe is not null
            ? $"{_miyoushe.DisplayName}（UID {_miyoushe.State.Uid}）"
            : "";

        var dataState = DataUpdateHistory.Load(_configPath);
        var lastCheckText = dataState.LastCheckUtc.HasValue
            ? dataState.LastCheckUtc.Value.ToLocalTime().ToString("MM-dd HH:mm", System.Globalization.CultureInfo.InvariantCulture)
            : null;

        return new ControlCenterSnapshot(
            Version: AppVersion.Text,
            Team: _engine.Config.Team,
            TeamScanIntervalSec: S.TeamScanIntervalSec,
            TravelerSummary: travelerSummary,
            AutoPick: S.AutoPick,
            AutoPickFastChain: S.AutoPickFastChain,
            FastCount: S.AutoPickFastCount,
            FastIntervalMs: S.AutoPickFastIntervalMs,
            FastHoldMs: S.AutoPickFastHoldMs,
            BuiltinItemCount: AutoPickDefaults.Names.Count,
            ManualItemCount: S.AutoPickManualWhitelist.Count,
            BlacklistCount: S.AutoPickBlacklist.Count,
            FClickConfirm: S.FClickConfirm,
            FAnchors: FClickAnchors.Effective(S.FClickAnchors),
            MiyousheLoggedIn: loggedIn,
            MiyousheSignedToday: signedToday,
            MiyousheAccount: account,
            DailyNote: loggedIn ? _dailyNote : null,
            DailyNoteStatus: loggedIn ? _dailyNoteStatus : null,
            DailyNoteLoading: loggedIn && _dailyNoteLoading,
            DailyNoteNeedVerify: loggedIn && _dailyNoteNeedVerify,
            ResinNotifyEnabled: S.ResinNotifyEnabled,
            DailyNoteRefreshMinutes: Math.Max(0, S.DailyNoteRefreshMinutes),
            CharacterCount: _engine.Config.Characters.Count,
            AutoUpdateData: S.AutoUpdateData,
            LastDataCheckText: lastCheckText,
            ShowToast: S.ShowToast,
            AutoStartEnabled: AutoStart.IsEnabled(),
            CaptureMode: Settings.NormalizeCaptureMode(S.CaptureMode),
            UiTheme: Settings.NormalizeUiTheme(S.UiTheme),
            HotkeysOnlyInGame: S.HotkeysOnlyInGame,
            AppUpdateChecking: _appUpdateChecking,
            AppUpdateResult: _appUpdateResult,
            Hotkeys: S.Hotkeys,
            SkillKey: S.SkillKey,
            SwitchKeys: S.SwitchKeys);
    }

    private void RefreshControlCenter()
    {
        if (_shuttingDown)
        {
            return;
        }

        void UpdateUi()
        {
            _controlCenter?.Refresh(BuildControlCenterSnapshot());
            _dataUpdateLogWin?.Refresh();
        }

        if (_app.Dispatcher.CheckAccess())
        {
            UpdateUi();
        }
        else
        {
            _ = _app.Dispatcher.InvokeAsync(UpdateUi);
        }
    }

    private void OpenDataUpdater()
    {
        try
        {
            var existing = new HashSet<string>(_engine.Config.Characters.Keys, StringComparer.Ordinal);
            var win = new DataUpdateDialog(_configPath, existing);
            AttachOwner(win);
            CenterOnGame(win);
            win.Updated += () =>
            {
                ReloadConfig(_clock.NowMs);
                RefreshControlCenter();
                Log.Info("数据更新完成并已热重载配置。");
            };
            win.ShowDialog();
        }
        catch (Exception e)
        {
            Log.Fail($"打开数据更新窗失败：{e.GetType().Name}: {e.Message}");
        }
    }

    private void OpenDataUpdateLog()
    {
        if (_dataUpdateLogWin is not null)
        {
            _dataUpdateLogWin.Refresh();
            Raise(_dataUpdateLogWin);
            return;
        }

        var win = new DataUpdateLogDialog(_configPath, () => S.AutoUpdateData);
        AttachOwner(win);
        CenterOnGame(win);
        _dataUpdateLogWin = win;
        win.Cleared += RefreshControlCenter;
        win.Closed += (_, _) => _dataUpdateLogWin = null;
        win.Show();
        Raise(win);
    }

    private void ApplyAutoUpdateData(bool want)
    {
        var r = ConfigWriter.WriteAutoUpdateDataFile(_configPath, want);
        if (!r.Ok)
        {
            Log.Warn($"写「角色与物品自动更新」开关失败：{r.Error}");
            ShowToast("功能 数据自动更新：保存失败");
            RefreshControlCenter();
            return;
        }

        S.AutoUpdateData = want;
        RefreshControlCenter();
        ShowToast($"功能 数据自动更新：{(want ? "开启" : "关闭")}");
        Log.Info($"角色与物品数据自动更新：{(want ? "已开启（每 24 小时检查并默认导入）" : "已关闭")}");

        if (want)
        {
            _nextAutoUpdateRetryUtc = DateTimeOffset.MinValue;
            CheckAutoUpdateData("手动开启");
        }
    }

    private void CheckAutoUpdateData(string reason)
    {
        if (!S.AutoUpdateData || _shuttingDown)
        {
            return;
        }

        var nowUtc = DateTimeOffset.UtcNow;
        if (nowUtc < _nextAutoUpdateRetryUtc)
        {
            return;
        }

        if (!DataUpdateHistory.IsDue(_configPath, nowUtc))
        {
            return;
        }

        if (DataUpdateHistory.RemainingCooldown() > TimeSpan.Zero || !DataUpdateHistory.TryBeginScan())
        {
            return;
        }

        DataUpdateHistory.MarkScanCooldown();
        var existing = new HashSet<string>(_engine.Config.Characters.Keys, StringComparer.Ordinal);
        _ = RunAutoUpdateDataAsync(reason, existing);
    }

    private async Task RunAutoUpdateDataAsync(string reason, IReadOnlySet<string> existing)
    {
        try
        {
            Log.Info($"官方观测枢自动更新（{reason}）：距上次检查已满 24 小时，后台静默扫描并默认导入…");
            var scan = await ObcWikiUpdater.ScanAsync(_configPath, existing, null, CancellationToken.None);
            if (!scan.Ok)
            {
                _nextAutoUpdateRetryUtc = DateTimeOffset.UtcNow.AddMinutes(30);
                Log.Warn($"官方观测枢自动更新（{reason}）扫描未完成：{scan.Error}（30 分钟后重试）");
                return;
            }

            _nextAutoUpdateRetryUtc = DateTimeOffset.MinValue;
            var hasNew = scan.NewCharacters.Count > 0 || scan.NewItems.Count > 0;
            if (!hasNew)
            {
                DataUpdateHistory.Record(_configPath, "自动更新", scan, null);
                Log.Info($"官方观测枢自动更新（{reason}）：检查完成，当前已是最新，无新增角色或物品");
                RefreshControlCenter();
                return;
            }

            var applied = ObcWikiUpdater.Apply(_configPath, scan);
            if (!applied.Ok)
            {
                _nextAutoUpdateRetryUtc = DateTimeOffset.UtcNow.AddMinutes(30);
                Log.Fail($"官方观测枢自动更新（{reason}）写入失败：{applied.Error}");
                return;
            }

            DataUpdateHistory.Record(_configPath, "自动更新", scan, applied);
            var charNames = string.Join("、", scan.NewCharacters.Keys);
            var itemNames = string.Join("、", scan.NewItems.Select(x => x.Name));
            Log.Info($"官方观测枢自动更新（{reason}）已默认导入：角色 +{applied.AddedCharacters}（{(charNames.Length == 0 ? "无" : charNames)}），"
                     + $"物品 +{applied.AddedItems}（{(itemNames.Length == 0 ? "无" : itemNames)}）");

            await _app.Dispatcher.InvokeAsync(() =>
            {
                if (_shuttingDown) return;
                ReloadConfig(_clock.NowMs);
                RefreshControlCenter();
                ShowToast($"功能 数据自动更新：新增角色 {applied.AddedCharacters} 名、物品 {applied.AddedItems} 件");
            });
        }
        catch (Exception e)
        {
            _nextAutoUpdateRetryUtc = DateTimeOffset.UtcNow.AddMinutes(30);
            Log.Warn($"官方观测枢自动更新（{reason}）异常：{e.Message}");
        }
        finally
        {
            DataUpdateHistory.EndScan();
        }
    }

    private void OpenDeveloperSection(DeveloperSection section)
    {
        var wasPinned = _pinOverlay;
        _pinOverlay = true;

        try
        {
            var win = new DeveloperModeDialog(_configPath, S, _overlay, section);
            AttachOwner(win);
            CenterOnGame(win);
            win.Saved += () => ReloadConfig(_clock.NowMs);
            win.ShowDialog();
        }
        catch (Exception e)
        {
            Log.Fail($"打开高级配置窗（{section}）失败：{e.GetType().Name}: {e.Message}");
        }
        finally
        {
            _pinOverlay = wasPinned;
            if (section == DeveloperSection.AutoPickParams)
            {
                _overlay.SetDeveloperScanRegion(null);
            }
            else if (section == DeveloperSection.PartyRegion)
            {
                _overlay.SetDeveloperPartyRegion(null);
            }
        }
    }

    /// <summary>让子弹窗以「时序助手」主界面为 Owner，保证子弹窗永远浮在主界面上方，不会互相遮挡。</summary>
    private void AttachOwner(Window child)
    {
        if (_controlCenter is { IsLoaded: true, IsVisible: true } cc && !ReferenceEquals(cc, child))
        {
            child.Owner = cc;
        }
    }

    /// <summary>
    /// 入口提示：这个动作现在绑了哪个键就报哪个键（没绑就只说主界面入口）。
    /// </summary>
    private string EntryHint(string id, string trayEntry)
    {
        var vk = Hotkeys.VkOf(S.Hotkeys, id);
        return vk == Hotkeys.None ? trayEntry : $"{trayEntry} / {Hotkeys.Name(vk)}";
    }

    /// <summary>数值覆盖窗：改完直接写盘 + 重载，不用重启。</summary>
    private void OpenSkillTimeEditor()
    {
        if (_timeEditor is not null)
        {
            Raise(_timeEditor);
            return;
        }

        var win = new SkillTimeEditor(_configPath, _engine.Config, _engine.Config.FindSlot(_engine.ActiveSlot)?.Character);
        AttachOwner(win);
        CenterOnGame(win);
        _timeEditor = win;   // 必须回写字段，否则判空永远为 null，重复按热键会一直新开第二个
        win.Changed += () => ReloadConfig(_clock.NowMs);

        win.Closed += (_, _) =>
        {
            _timeEditor = null;
            Reposition();
        };
        win.Show();
        Raise(win);
        Log.Info($"打开数值覆盖窗（{EntryHint("skillTime", "时序助手「修改技能时间」")}）");
    }

    /// <summary>
    /// 读队伍栏四行名字：按号位攒票，认得出的号位直接写进 team，认不出的**弹框问那一行是谁**
    /// （是别的角色就从名单里选，是主角就填名字选元素），问完一次写完。
    /// 认错人比不认错更糟 —— 所以匹配器不确定就不写，弹框被取消就整组保持原样。
    /// **只有托盘那一项和 F11 会调它**：程序自己不会定时去读队伍栏（用户 2026-10-17 明确要求的）。
    /// </summary>
    /// <summary>
    /// 定时自动检查队伍（**全程静默**）。
    ///
    /// 用户 2026-10-18 定的规矩：**队伍没变、或检测不到 ⇒ 一点提示都不给**；
    /// 只有确认成员真的变了才写配置并重载。绝不弹窗（那会打断游戏）、绝不出气泡。
    ///
    /// 省资源的关键：先比指纹（抓屏+缩放约 10ms），只有队伍栏真变了才跑 OCR（120~400ms）。
    /// 切人时队伍栏文字不变、只是高亮换位，这一步能滤掉绝大多数无谓的 OCR。
    /// </summary>
    /// <summary>
    /// 识别完队伍后，顺手把"当前是几号位"也定下来。
    ///
    /// 用户 2026-10-18 的要求：站在 3 号位钟离身上放 E，程序却记到 1 号位去了
    /// （因为 ActiveSlot 一直是配置里的 initialSlot）。
    /// **必须放在 ReloadConfig 之后调**——重载会把 ActiveSlot 重置回 initialSlot。
    /// </summary>
    /// <returns>队伍栏这一帧的检测状态（包含右侧检测到 1/2/3/4 方块的号位列表与当前操控号位）。</returns>
    private PartyScanner.PartyBarState AdoptDetectedActiveSlot(int x, int y, int w, int h)
    {
        var slots = Math.Max(1, S.SwitchKeys.Count);
        var state = PartyScanner.InspectPartyBar(x, y, w, h, slots);

        if (state.VisibleSlots.Count > 0 && state.VisibleSlots.Count == state.PartySize)
        {
            _detectedPartySize = Math.Clamp(state.PartySize, 1, 4);
        }

        var active = state.ActiveSlot;

        if (active is not { } slot || slot == _engine.ActiveSlot)
        {
            return state;
        }

        // 刚按过切人键 ⇒ 画面判据先让位（见 _slotKeyGuardUntilMs 的说明）：
        // 此刻抓到的还是切人动画前的旧画面，让它改号位会把这一按（和后面几秒内的按键）记到旧角色头上。
        if (_clock.NowMs < _slotKeyGuardUntilMs)
        {
            if (_lastSlotGuardLogMs != _slotKeyGuardUntilMs)
            {
                _lastSlotGuardLogMs = _slotKeyGuardUntilMs;
                Log.Info($"画面判据让位：刚按过切人键，{(_slotKeyGuardUntilMs - _clock.NowMs)}ms 内不覆盖号位（现在是 {_engine.ActiveSlot} 号）");
            }

            return state;
        }

        _engine.SetActiveSlot(slot, _clock.NowMs);
        Log.Info($"当前号位设为 {slot} 号（{_engine.Config.Team.ElementAtOrDefault(slot - 1)}）");
        return state;
    }

    /// <summary>下拉里选了新的检测间隔：写盘并立即生效。</summary>
    private void SetTeamAutoInterval(int seconds)
    {
        var r = ConfigWriter.WriteTeamScanIntervalFile(_configPath, seconds);

        if (!r.Ok)
        {
            Log.Warn($"写队伍自动检测档位失败：{r.Error}");
            RefreshControlCenter();
            return;
        }

        S.TeamScanIntervalSec = seconds;
        RefreshControlCenter();
        _lastTeamAutoCheckMs = 0;   // 换档后立刻按新间隔算，不用等旧的那个周期走完
        Log.Info(seconds <= 0 ? "队伍自动检测已关闭" : $"队伍自动检测改为每 {seconds} 秒");
    }

    /// <summary>托盘/热键切换「按 F 点击黄圈」：写盘后才改内存，失败就拨回原状态。</summary>
    private void ApplyFClickConfirm(bool want)
    {
        var r = ConfigWriter.WriteFClickConfirmFile(_configPath, want);

        if (!r.Ok)
        {
            Log.Warn($"写「F 键点击确认」开关失败：{r.Error}");
            ShowToast("功能 F 键点击确认：保存失败（详见日志）");
            RefreshControlCenter();
            return;
        }

        S.FClickConfirm = want;
        RefreshControlCenter();
        ShowToast($"功能 F 键点击确认：{(want ? "开启" : "关闭")}");
        Log.Info(want
            ? "F 键点击确认：已开（固定位置认到金环+暗心+深色按钮底才会点）"
            : "F 键点击确认：已关");
    }

    /// <summary>「系统设置」→「开机自启」：写 HKCU 的 Run 项，不碰计划任务/系统目录。</summary>
    private void ApplyAutoStart(bool want)
    {
        if (!AutoStart.TrySet(want, out var error))
        {
            Log.Warn($"写开机自启失败：{error}");
            ShowToast("功能 开机自启：设置失败（详见日志）");
            RefreshControlCenter();
            return;
        }

        RefreshControlCenter();
        ShowToast($"功能 开机自启：{(want ? "开启" : "关闭")}");
        Log.Info(want
            ? $"开机自启：已开启（{AutoStart.Command ?? "路径未知"}）"
            : "开机自启：已关闭（只删本程序的 Run 值）");
    }

    /// <summary>
    /// 开机自启状态。存量值指向的不是当前 exe（程序搬过家）时刷新成当前路径 ——
    /// 否则菜单上写着「已开」，开机启动的却是旧位置。
    /// </summary>
    private void RefreshAutoStart()
    {
        var current = AutoStart.Command;

        if (!string.IsNullOrWhiteSpace(current)
            && (AutoStart.NeedsMigration || !AutoStartCommand.Matches(current, Environment.ProcessPath)))
        {
            var old = current;
            var reason = AutoStart.NeedsMigration ? "旧版注册表项已自动迁移为高权限计划任务" : "原来指向旧位置，已刷新为当前 exe";

            if (AutoStart.TrySet(true, out var error))
            {
                current = AutoStart.Command;
                Log.Info($"开机自启：{reason}（原值：{old}）");
            }
            else
            {
                Log.Warn($"开机自启：刷新/迁移失败（原值：{old}）：{error}");
            }
        }

        var enabled = !string.IsNullOrWhiteSpace(current);
        RefreshControlCenter();
        Log.Info(enabled ? $"开机自启：已开（{current}）" : "开机自启：未开启");
    }

    /// <summary>
    /// F 黄圈确认的入口：把截图/识别/点击丢到后台线程，键盘泵不在这里做任何耗时操作。
    /// 120ms 防抖 + 260ms 点击冷却 + 单飞标志，连按 F 不会堆任务、不会连点同一个弹窗。
    /// </summary>
    private void QueueQuickConfirm()
    {
        var now = _clock.NowMs;

        if (now - _lastFCheckMs < 120 || now - Volatile.Read(ref _lastFClickMs) < 260)
        {
            return;
        }

        _lastFCheckMs = now;

        if (Interlocked.CompareExchange(ref _quickConfirmBusy, 1, 0) != 0)
        {
            return;
        }

        Task.Run(() =>
        {
            try
            {
                var (clicked, detail) = _quickConfirm.TryClick(S.GameProcesses, S.FClickAnchors);

                if (clicked)
                {
                    Volatile.Write(ref _lastFClickMs, _clock.NowMs);
                    Log.Info($"F 黄圈确认：{detail}");
                }
                else if (_clock.NowMs - _lastFLogMs > 5000)
                {
                    _lastFLogMs = _clock.NowMs;
                    Log.Info($"F 黄圈确认：{detail}");
                }
            }
            catch (Exception e)
            {
                Log.Warn($"F 黄圈确认失败：{e.Message}");
            }
            finally
            {
                Volatile.Write(ref _quickConfirmBusy, 0);
            }
        });
    }

    /// <summary>托盘「更多」里的「屏幕下方提示显示」开关：只控制画面提示，日志照写。</summary>
    private void ApplyShowToast(bool want)
    {
        var r = ConfigWriter.WriteShowToastFile(_configPath, want);

        if (!r.Ok)
        {
            Log.Warn($"写「屏幕下方提示显示」开关失败：{r.Error}");
            RefreshControlCenter();
            return;
        }

        S.ShowToast = want;
        RefreshControlCenter();

        if (!want)
        {
            // 关掉时把正在显示的提示立刻收走，不要等它自然消失。
            _teamToast = null;
            _toastFrames = 0;
            _toastVisibleMs = 0;
            _toastLastRenderMs = 0;
            Log.Info("屏幕下方提示显示：已关（当前提示已清掉）");
            return;
        }

        ShowToast("功能 屏幕下方提示显示：开启");
        Log.Info("屏幕下方提示显示：已开");
    }
}
