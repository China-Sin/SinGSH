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

    /// <summary>「登录自动签到」：未登录先登录；已登录时只显示状态，未签到就补签一次。</summary>
    private void OnMiyousheClicked()
    {
        if (_miyoushe is null)
        {
            return;
        }

        if (!_miyoushe.IsLoggedIn)
        {
            OpenMiyousheLogin();
            return;
        }

        if (_miyoushe.IsSignedToday(DateTime.Now))
        {
            ShowToast("功能 自动签到：今日已签到");
            Log.Info($"米游社签到：今日已签到（{_miyoushe.DisplayName} / {_miyoushe.State.Uid}）");
            return;
        }

        _ = SignMiyousheAsync("手动", checkStatusFirst: false);
    }

    /// <summary>米游社 App 扫码登录（获取长期 SToken，便笺走 widget/v2 小组件接口免 1034）。</summary>
    private void OpenMiyousheLogin()
    {
        if (_miyoushe is null)
        {
            return;
        }

        if (_miyousheQrWin is not null)
        {
            Raise(_miyousheQrWin);
            return;
        }

        var win = new MiyousheQrLoginWindow(_miyoushe);
        AttachOwner(win);
        CenterOnGame(win);
        _miyousheQrWin = win;
        win.Closed += (_, _) => _miyousheQrWin = null;

        try
        {
            win.ShowDialog();
        }
        catch (Exception e)
        {
            Log.Warn($"打开米游社扫码登录窗失败：{e.Message}");
            return;
        }
        finally
        {
            _miyousheQrWin = null;
        }

        if (win.SavedOk)
        {
            AfterMiyousheLogin();
        }
        else if (win.LoggedOut)
        {
            AfterMiyousheLogout();
        }
    }

    private void AfterMiyousheLogin()
    {
        if (_miyoushe is null)
        {
            return;
        }

        _miyousheExpiredNotifiedDate = "";
        _dailyNote = null;
        _dailyNoteStatus = null;
        _dailyNoteNeedVerify = false;
        _lastDailyNoteAlertUtc = DateTimeOffset.MinValue;
        _tray?.SetAlertBadge(false);
        UpdateMiyousheTray();
        ShowToast($"功能 自动签到：已登录 {_miyoushe.DisplayName}");
        Log.Info($"米游社登录成功：{_miyoushe.DisplayName} / UID {_miyoushe.State.Uid} / {_miyoushe.State.Region}");
        _ = SignMiyousheAsync("登录后", checkStatusFirst: true);
        _ = RefreshDailyNoteAsync("登录后", manual: false);
    }

    private void AfterMiyousheLogout()
    {
        _dailyNote = null;
        _dailyNoteStatus = null;
        _dailyNoteLoading = false;
        _dailyNoteNeedVerify = false;
        _lastDailyNoteAlertUtc = DateTimeOffset.MinValue;
        _tray?.SetTooltipStatus(null);
        _tray?.SetAlertBadge(false);
        _dailyNoteToastWin?.Hide();
        RefreshControlCenter();
        ShowToast("功能 自动签到：已退出登录");
        Log.Info("米游社登录已退出");
    }

    /// <summary>每分钟看一次日期/状态：过了 12 点会自动重新签；同时按设定间隔（默认 30 分钟）自动更新实时便笺并推算当前树脂。</summary>
    private void CheckMiyousheDaily(string reason)
    {
        if (_miyoushe is null)
        {
            return;
        }

        if (!_miyoushe.IsLoggedIn)
        {
            RefreshControlCenter();
            return;
        }

        if (_dailyNote is { } cachedNote)
        {
            UpdateDailyNoteIndicators(cachedNote);
        }

        var intervalMinutes = S.DailyNoteRefreshMinutes;
        // 待人机验证期间反复请求只会加重风控：退避到至少 2 小时一次，用户点「人机验证」后立即恢复
        if (_dailyNoteNeedVerify && intervalMinutes > 0)
        {
            intervalMinutes = Math.Max(intervalMinutes, 120);
        }

        if (intervalMinutes > 0 && (DateTimeOffset.UtcNow - _lastDailyNotePollUtc).TotalMinutes >= intervalMinutes)
        {
            _ = RefreshDailyNoteAsync(reason == "启动" ? "启动" : "定时", manual: false);
        }

        var signed = _miyoushe.IsSignedToday(DateTime.Now);
        RefreshControlCenter();

        if (signed)
        {
            return;
        }

        var today = DateTime.Now.ToString("yyyy-MM-dd");

        if (_miyoushe.State.AttemptDate == today
            && _miyoushe.State.AttemptsToday >= MiyousheService.MaxAttemptsPerDay)
        {
            return;
        }

        _ = SignMiyousheAsync(reason, checkStatusFirst: true);
    }

    private void UpdateMiyousheTray()
    {
        RefreshControlCenter();
    }

    /// <summary>
    /// Cookie 已过期：强制提示一次，**不受「屏幕下方提示显示」开关影响**
    /// （用户 2026-10-25 要求；不预存到期时间，只在接口确认过期时提示）。
    /// </summary>
    private void NotifyMiyousheExpired()
    {
        var today = DateTime.Now.ToString("yyyy-MM-dd");

        if (_miyousheExpiredNotifiedDate == today)
        {
            return;
        }

        _miyousheExpiredNotifiedDate = today;
        ShowToastForced("自动签到cookie已过期");
        Log.Warn("米游社 Cookie 已过期：自动签到已暂停，请在时序助手「系统设置 → 米游社」重新登录");
    }

    private async Task SignMiyousheAsync(string reason, bool checkStatusFirst)
    {
        if (_miyoushe is null || Interlocked.Exchange(ref _miyousheBusy, 1) != 0)
        {
            return;
        }

        try
        {
            if (checkStatusFirst)
            {
                var status = await _miyoushe.GetStatusAsync();

                if (status.Ok)
                {
                    Log.Info($"米游社签到状态（{reason}）：{status.Message}");
                    UpdateMiyousheTray();
                }
                else if (status.NeedLogin)
                {
                    Log.Warn($"米游社登录已失效（{reason}）：{status.Message}");
                    ClearMiyousheNoteCache();
                    NotifyMiyousheExpired();
                    UpdateMiyousheTray();
                    return;
                }

                if (status.Ok && status.Signed)
                {
                    ShowToast("功能 自动签到：今日已签到");
                    return;
                }
            }

            var result = await _miyoushe.SignAsync();
            Log.Info($"米游社签到（{reason}）：{result.Message}");
            ShowToast($"功能 自动签到：{result.Message}");
            UpdateMiyousheTray();

            if (result.NeedLogin)
            {
                Log.Warn("米游社登录已失效：请在时序助手「系统设置 → 米游社」重新登录");
                ClearMiyousheNoteCache();
                NotifyMiyousheExpired();
                UpdateMiyousheTray();
            }
        }
        catch (Exception e)
        {
            Log.Warn($"米游社签到异常：{e.Message}");
        }
        finally
        {
            Interlocked.Exchange(ref _miyousheBusy, 0);
        }
    }

    private void ClearMiyousheNoteCache()
    {
        _dailyNote = null;
        _dailyNoteNeedVerify = false;
        _tray?.SetTooltipStatus(null);
        _tray?.SetAlertBadge(false);
        RefreshControlCenter();
    }
}
