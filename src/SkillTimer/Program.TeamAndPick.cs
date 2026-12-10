using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Threading;
using SkillTimer.Core;
using Drawing = System.Drawing;
using Drawing2D = System.Drawing.Imaging;

namespace SkillTimer;

internal sealed partial class Host
{

    /// <summary>托盘/热键切换「自动拾取」：写盘后才改内存，失败就拨回原状态。不开启自动拾取时快速连捡不生效。</summary>
    private void ApplyAutoPick(bool want)
    {
        var r = ConfigWriter.WriteAutoPickFile(_configPath, want, S.AutoPickTestOnly, S.AutoPickFastChain,
            S.AutoPickPressCooldownMs, S.AutoPickSameNameGuardMs,
            S.AutoPickManualWhitelist, S.AutoPickBlacklist);

        if (!r.Ok)
        {
            Log.Warn($"写「自动拾取」开关失败：{r.Error}");
            ShowToast("功能 自动拾取：保存失败（详见日志）");
            RefreshControlCenter();
            return;
        }

        S.AutoPick = want;
        RefreshControlCenter();

        if (!want)
        {
            _autoPick?.Stop();
            ShowToast("功能 自动拾取：关闭");
            return;
        }

        _autoPick?.Start(S.AutoPickTestOnly, S.AutoPickFastChain,
            S.AutoPickPressCooldownMs, S.AutoPickSameNameGuardMs, S.AutoPickFMatchThreshold,
            S.AutoPickWhitelist, S.AutoPickBlacklist, AutoPickTuning.FromSettings(S));

        if (S.AutoPickTestOnly)
        {
            ShowToast("功能 自动拾取：开启（测试模式，只识别不按 F）");
        }
        else if (S.AutoPickWhitelist.Count == 0)
        {
            ShowToast("功能 自动拾取：开启（白名单为空，不会按 F）");
        }
        else
        {
            ShowToast("功能 自动拾取：开启");
        }
    }

    /// <summary>切换快速连捡：自动拾取开启时生效；开启快速连捡后自动拾取的参数失效，只识别可拾取物品并直接连发 10 次 F。</summary>
    private void ApplyAutoPickFastChain(bool want)
    {
        var r = ConfigWriter.WriteAutoPickFile(_configPath, S.AutoPick, S.AutoPickTestOnly, want,
            S.AutoPickPressCooldownMs, S.AutoPickSameNameGuardMs,
            S.AutoPickManualWhitelist, S.AutoPickBlacklist);

        if (!r.Ok)
        {
            Log.Warn($"写「快速连捡」失败：{r.Error}");
            ShowToast("功能 快速连捡：保存失败（详见日志）");
            RefreshControlCenter();
            return;
        }

        S.AutoPickFastChain = want;
        RefreshControlCenter();

        if (_autoPick is not null && _autoPick.Running)
        {
            _autoPick.Update(S.AutoPickTestOnly, want,
                S.AutoPickPressCooldownMs, S.AutoPickSameNameGuardMs, S.AutoPickFMatchThreshold,
                S.AutoPickWhitelist, S.AutoPickBlacklist, AutoPickTuning.FromSettings(S));
        }

        ShowToast($"功能 快速连捡：{(want ? "开启" : "关闭")}");
        Log.Info(want
            ? "快速连捡：已开（识别命中白名单后直接每 10ms 按一次 F、共 10 次；自动拾取防呆与复核参数失效）"
            : "快速连捡：已关（恢复使用自动拾取参数逐件识别）");
    }

    /// <summary>自动拾取名单窗（内置只读页 / 手动+黑名单页，同一扇窗）。</summary>
    private void OpenPickLists(bool manual)
    {
        if (_pickLists is not null)
        {
            _pickLists.ShowPage(manual);
            Raise(_pickLists);
            return;
        }

        var win = new AutoPickLists(_configPath, S,
            () => (S.AutoPick, S.AutoPickTestOnly, S.AutoPickFastChain,
                S.AutoPickPressCooldownMs, S.AutoPickSameNameGuardMs), manual);
        AttachOwner(win);
        CenterOnGame(win);
        _pickLists = win;
        win.Saved += () => ReloadConfig(_clock.NowMs);
        win.Closed += (_, _) => _pickLists = null;
        win.Show();
        Raise(win);   // 新窗也要抢到最前：Topmost 在独占全屏/其它置顶窗下不一定自己浮上来
        Log.Info("打开自动拾取名单（内置只读页 / 手动+黑名单页，入口：时序助手「自动拾取」）");
    }

    /// <summary>
    /// 把队伍里认出来的主角名（玩家自己起的那串，比如「失序」）换成能取到数值的键（水主/火主…）。
    ///
    /// 不换的话那一号位写盘会被数值表拦下（"这几个名字在数值表里查不到"），整队都写不进去。
    /// 手动识别（F11）和自动检查两条路都要走这一步 —— 原来只有手动那条有，
    /// 于是"换了个带主角的队伍"时自动检查永远写不成功、提示永远不弹（2026-10-19）。
    /// 元素没选时键是空的，直接不换：写了空名字同样写不进盘，不如保持原样（手动那条路会提示去选元素）。
    /// </summary>
    private void ApplyTravelerKey(string[] names, string? travelerName = null, string? travelerElement = null)
    {
        var name = (travelerName ?? S.TravelerName).Trim();
        var key = new Settings { TravelerElement = (travelerElement ?? S.TravelerElement).Trim() }.TravelerTeamKey;

        if (name.Length == 0 || key.Length == 0)
        {
            return;
        }

        for (var i = 0; i < names.Length; i++)
        {
            if (names[i] == name)
            {
                names[i] = key;
            }
        }
    }

    private async Task AutoCheckTeam()
    {
        if (!TryBeginScan())
        {
            return;
        }

        try
        {
            var rect = GameWindow.RectOf(GameWindow.FindByProcess(S.GameProcesses));

            if (rect is null)
            {
                return;
            }

            var (x, y, w, h) = rect.Value;
            var slots = Enumerable.Range(1, Math.Max(1, S.SwitchKeys.Count)).ToList();

            // 先跟一次当前号位，而且**不看队伍有没有变**。
            // 用户切人不一定按 1/2/3/4（可以鼠标点、滚轮切），那样 ActiveSlot 就停在旧值，
            // 他站在 3 号位放 E 全记到 1 号位去（2026-10-18："我是3号位"）。
            // **这一步会改引擎状态，必须回 UI 线程**：以前整段都在线程池上，和 Render/Cast
            // 并发改 _states，偶发丢条/日志刷「Collection was modified」。
            var barVisible = await _app.Dispatcher.InvokeAsync(() => AdoptDetectedActiveSlot(x, y, w, h));

            var snap = PartyScanner.Snapshot(x, y, w, h, slots.Count);

            if (snap is null)
            {
                // 抓不到（窗口最小化/切换中）：不能把指纹写成 null —— Diff(null, …) 恒等于 1，
                // 之后每一轮都会判"画面变了"再白跑一次 OCR。保留旧指纹，直接跳过。
                return;
            }

            if (PartyScanner.Diff(_teamFingerprint, snap) < 0.08)
            {
                _teamFingerprintFailures = 0;
                return;
            }

            if (!barVisible)
            {
                // 队伍栏还没画全 ⇒ 条带上读不出字，这套 OCR 必然是空的（真机一次约 0.57s，
                // 2026-10-21 一天白跑 1751 次、日志刷了 7700 多行）。这一轮直接跳过，
                // 也不提交指纹：等它画全之后还要再判一次。
                if (_clock.NowMs - _lastTeamNotReadyMs > 30_000)
                {
                    _lastTeamNotReadyMs = _clock.NowMs;
                    Log.Info("队伍栏还没画全（加载中/切屏），这一轮不做识别");
                }

                return;
            }

            Log.Info("队伍栏画面变了，自动识别一次");

            var result = await PartyScanner.Scan(_engine.Config, x, y, w, h);

            if (result.Rows.Count == 0)
            {
                TeamScanFailed(snap, "这次 OCR 一行都没读到");
                return;
            }

            var voter = new TeamScanVoter();
            var rows = ScanRows(result.Rows);

            if (!voter.Feed(rows))
            {
                TeamScanFailed(snap, "整帧没读到汉字（画面还没就绪）");
                return;
            }

            // 有认不出的号位、或两个号位读成同一个人，就整组放弃：自动检查不能弹窗问人，
            // 也不能把一半对一半错的队伍写进去。
            if (voter.Decide(slots).Verdict != ScanVerdict.Apply)
            {
                TeamScanFailed(snap, "有号位认不出来，或两个号位读成了同一个人");
                return;
            }

            // 有行是**模糊命中**（错/漏一两个字）时再读一帧确认：单帧的"首字对上差两个字"
            // 足够凑出一个 Ok，但不足以证明就是这个人。两帧读出同一组名字才写盘。
            if (rows.Any(r => r.Ok && r.Distance > 0))
            {
                await Task.Delay(Math.Max(150, S.TeamScanRetryMs));
                var again = await PartyScanner.Scan(_engine.Config, x, y, w, h);

                if (again.Rows.Count == 0
                    || !voter.Feed(ScanRows(again.Rows))
                    || voter.Decide(slots).Verdict != ScanVerdict.Apply)
                {
                    TeamScanFailed(snap, "有行是模糊认出来的，第二帧没有确认");
                    return;
                }
            }

            var names = new string[slots.Count];

            foreach (var (slot, name) in voter.Resolved)
            {
                if (slot >= 1 && slot <= names.Length)
                {
                    names[slot - 1] = name;
                }
            }

            // 主角名要换成「水主」这种能取到数值的键再写盘 —— 手动识别（F11）一直有这一步，
            // 自动检查漏了：新队伍里带主角时，写盘被"这几个名字在数值表里查不到：失序"拦下，
            // 配置永远写不进去 ⇒ 队伍提示也就永远不会弹（2026-10-19 用户："换了个队伍半天没提示"）。
            await _app.Dispatcher.InvokeAsync(() => ApplyTravelerKey(names));

            var current = await _app.Dispatcher.InvokeAsync(() => _engine.Config.Team.ToArray());

            if (names.Any(string.IsNullOrEmpty))
            {
                TeamScanFailed(snap, "主角名字设了但元素没选，team 里会写成空");
                return;
            }

            if (names.SequenceEqual(current))
            {
                _teamFingerprint = snap;
                _teamFingerprintFailures = 0;
                Log.Info($"队伍自动检查：识别结果与当前配置一致 {string.Join(" / ", names)}");
                return;
            }

            var known = await _app.Dispatcher.InvokeAsync(() => _engine.Config.Characters.Keys.ToList());
            var written = ConfigWriter.WriteTeamFile(_configPath, names, known);

            if (!written.Ok)
            {
                // 同一个失败每 5 秒刷一条会把别的诊断信息淹掉，同样的话一分钟只记一次
                if (written.Error != _lastTeamWriteError || _clock.NowMs - _lastTeamWriteErrorMs > 60_000)
                {
                    _lastTeamWriteError = written.Error;
                    _lastTeamWriteErrorMs = _clock.NowMs;
                    Log.Warn($"队伍自动检查：写配置失败 {written.Error}（同样的话一分钟内不再重复）");
                }

                TeamScanFailed(snap, "写配置失败");
                return;
            }

            Log.Info($"队伍自动识别：{string.Join(" / ", current)} → {string.Join(" / ", names)}");
            _teamFingerprint = snap;
            _teamFingerprintFailures = 0;

            // 重载配置、重新判定当前号位、弹提示都要在 UI 线程做（ApplySettings 会动热键表/采样器/托盘）。
            await _app.Dispatcher.InvokeAsync(() =>
            {
                ReloadConfig(_clock.NowMs);
                AdoptDetectedActiveSlot(x, y, w, h);
                ShowTeamToast(names);
            });
        }
        catch (Exception e)
        {
            Log.Warn($"队伍自动检查异常：{e.Message}");
        }
        finally
        {
            EndScan();
        }
    }

    /// <summary>
    /// 自动检查失败时先别吞掉新指纹：留着一会儿重试，否则同一帧只要 OCR 失败一次就再也不会重试。
    /// 连错 3 次才认输、把指纹推进到新画面（等下一次画面变化），避免对着读不出来的画面每 5 秒烧一次 OCR。
    /// 只被 AutoCheckTeam 调用（线程池单线程），不需要锁。
    /// </summary>
    private void TeamScanFailed(byte[] snap, string reason)
    {
        _teamFingerprintFailures++;

        if (_teamFingerprintFailures < 3)
        {
            Log.Info($"队伍自动检查：{reason}，保留旧指纹，下一轮再试（第 {_teamFingerprintFailures}/3 次）");
            return;
        }

        _teamFingerprintFailures = 0;
        _teamFingerprint = snap;
        Log.Info($"队伍自动检查：{reason}，连续 3 次没结果，等画面下次变化再试");
    }

    private async Task RescanTeam()
    {
        if (!TryBeginScan())
        {
            Log.Info("队伍识别：已有一次识别在进行（自动检查或上一次 F11），这一下忽略");
            return;
        }

        try
        {
            var rect = GameWindow.RectOf(GameWindow.FindByProcess(S.GameProcesses));

            if (rect is null)
            {
                Log.Warn("队伍识别：没找到游戏窗口，保持原配置");
                _tray?.Notify("没找到游戏窗口", "请先切到原神窗口（无边框/窗口化）再点一次。", true);
                return;
            }

            var (x, y, w, h) = rect.Value;

            // 换人动画那几帧队伍栏正在缩放/高亮，OCR 会读成「邓 牮 妮 莎」「、 妮 特」这种半截字（真机日志里就这么糊）。
            // 真机单行读空的比例是 27%，所以这里**不再要求某一帧四行全对**：每个号位各自攒票，
            // 任一帧认出过就算数。整帧一个汉字都没有（切场景/加载那一瞬）不算一次重试，但总次数要封顶。
            var slots = Enumerable.Range(1, Math.Max(1, S.SwitchKeys.Count)).ToList();
            var voter = new TeamScanVoter();
            var want = Math.Max(1, S.TeamScanAttempts);
            var frames = 0;

            for (var spin = 0; spin < want * 4 && frames < want; spin++)
            {
                var result = await PartyScanner.Scan(_engine.Config, x, y, w, h);

                if (result.Rows.Count == 0)
                {
                    _tray?.Notify("这台机器用不了自动识别", PartyScanner.UnavailableReason + "。", true);
                    return;
                }

                if (!voter.Feed(ScanRows(result.Rows)))
                {
                    Log.Info($"队伍识别：这一次整帧没读到任何汉字（画面还没就绪），不算一次重试，等 {S.TeamScanRetryMs}ms 再来");
                    await Task.Delay(S.TeamScanRetryMs);
                    continue;
                }

                frames++;
                var mid = voter.Decide(slots);

                if (mid.Verdict == ScanVerdict.Apply)
                {
                    break;
                }

                if (frames < want)
                {
                    Log.Info($"队伍识别已读 {frames} 帧，还差 {string.Join("、", mid.Slots)} 号位，等 {S.TeamScanRetryMs}ms 再补一帧");
                    await Task.Delay(S.TeamScanRetryMs);
                }
            }

            if (frames == 0)
            {
                Log.Warn("队伍识别：连着几帧一个汉字都没读到（游戏没在前台？正在切场景？），保持原配置");
                _tray?.Notify("没读到队伍栏", "画面里一个名字都没认出来。等人物站定、HUD 出来了" + RescanHint + "。", true);
                return;
            }

            var decision = voter.Decide(slots);
            var names = new string[slots.Count];

            foreach (var (slot, name) in voter.Resolved)
            {
                if (slot >= 1 && slot <= names.Length)
                {
                    names[slot - 1] = name;
                }
            }

            var travelerName = S.TravelerName.Trim();
            var travelerElement = S.TravelerElement.Trim();

            if (decision.Verdict == ScanVerdict.AskUser)
            {
                // 认不出的每一行都问一次，两条路都给：可能是主角（名字玩家自己起），
                // 也可能是别的角色被云特效压糊 —— 以前只弹主角窗，用户点取消就等于整队识别失败。
                foreach (var slot in decision.Slots)
                {
                    var dialog = new RowOwnerDialog(slot, voter.RawOf(slot), voter.ReasonOf(slot),
                        travelerName, travelerElement, OwnerChoices());
                    CenterOnGame(dialog);

                    if (dialog.ShowDialog() != true || dialog.Chosen == RowOwnerDialog.Answer.None)
                    {
                        Log.Info($"队伍识别停在 {slot} 号位：那一行没确认，整组保持原配置 {string.Join(" / ", _engine.Config.Team)}");
                        return;
                    }

                    if (dialog.Chosen == RowOwnerDialog.Answer.Traveler)
                    {
                        travelerName = dialog.ChosenName;
                        travelerElement = dialog.ChosenElement;
                        names[slot - 1] = new Settings { TravelerElement = travelerElement }.TravelerTeamKey;
                        Log.Info($"{slot} 号位按主角记下：游戏里叫「{travelerName}」→ 按 {travelerElement}主 取数值");
                    }
                    else
                    {
                        names[slot - 1] = dialog.ChosenCharacter;
                        Log.Info($"{slot} 号位按你指的角色写成 {dialog.ChosenCharacter}");
                    }
                }
            }

            // 认出来的主角名字要换成「水主」这种能取到数值的键，否则那一号位查表会落空
            ApplyTravelerKey(names, travelerName, travelerElement);

            if (names.Any(string.IsNullOrEmpty))
            {
                Log.Warn($"主角名字设好了但元素没选（team 里会写成空）：请先在时序助手「技能与队伍 → 主角设置」把元素选上");
                return;
            }

            if (names.SequenceEqual(_engine.Config.Team))
            {
                Log.Info($"队伍识别：与当前配置一致 {string.Join(" / ", names)}，不动文件");
                ShowTeamToast(names);
                return;
            }

            // team 和主角设置一次写完：弹框里可能两样都答了，分两次写会留两份 .bak（后一份盖掉前一份）
            var written = ConfigWriter.WriteTeamAndTravelerFile(_configPath, names, _engine.Config.Characters.Keys.ToList(),
                travelerName, travelerElement);

            if (!written.Ok)
            {
                Log.Fail($"队伍识别：写配置失败 {written.Error}");
                _tray?.Notify("写配置失败", written.Error ?? "未知原因", true);
                return;
            }

            Log.Info($"队伍识别成功：team 改为 {string.Join(" / ", names)}"
                + (travelerName != S.TravelerName.Trim() || travelerElement != S.TravelerElement.Trim()
                    ? $"，主角设置改为「{travelerName}」/ {(travelerElement.Length == 0 ? "没选元素" : travelerElement)}"
                    : "")
                + "（原配置已备份 characters.json.bak）");
            ReloadConfig(_clock.NowMs);
            AdoptDetectedActiveSlot(x, y, w, h);
            ShowTeamToast(names);
        }
        catch (Exception e)
        {
            Log.Fail($"队伍识别异常：{e}");
        }
        finally
        {
            EndScan();
        }
    }

    private static List<ScanRow> ScanRows(IReadOnlyList<PartyScanner.Row> rows)
        => rows.Select(r => new ScanRow(r.Slot, r.Raw, r.Match.Ok, r.Match.Distance, r.Match.Reason, r.Match.Name)).ToList();

    /// <summary>弹框里「是其他角色」那条路能选的人：用画面上的短名（旅行者/水 → 水主），和 team 里存的写法一致；按拼音排。</summary>
    private List<string> OwnerChoices() => CharacterNames.SortedByPinyin(_engine.Config.Characters.Keys.Select(CharacterNames.Display));

    /// <summary>
    /// 托盘那个「主角信息修改」：只走主角那条路，写完立刻生效。
    /// 识别流程里认不出的行用的是 <see cref="RowOwnerDialog"/>（两条路都给），不经过这里。
    /// </summary>
    private void OpenTravelerSettings()
    {
        // 模态窗也只允许一个：已经开着就直接忽略重复触发，不往上叠第二个
        if (_travelerOpen)
        {
            return;
        }

        _travelerOpen = true;
        try
        {
            var dialog = new RowOwnerDialog(0, null, "", S.TravelerName, S.TravelerElement, OwnerChoices());
            AttachOwner(dialog);
            CenterOnGame(dialog);

            if (dialog.ShowDialog() != true || dialog.Chosen != RowOwnerDialog.Answer.Traveler)
            {
                Log.Info("主角设置窗被取消，配置没动");
                return;
            }

            var written = ConfigWriter.WriteTravelerFile(_configPath, dialog.ChosenName, dialog.ChosenElement);

            if (!written.Ok)
            {
                Log.Fail($"写主角设置失败，配置未改动：{written.Error}");
                _tray?.Notify("没写进去", written.Error ?? "未知原因", true);
                return;
            }

            Log.Info(dialog.ChosenName.Length == 0
                ? "主角设置已清空（原来：" + S.TravelerName + "/" + S.TravelerElement + "）"
                : $"主角设置已保存：游戏里叫「{dialog.ChosenName}」→ 按 {dialog.ChosenElement}主 取数值（原配置已备份 characters.json.bak）");

            ReloadConfig(_clock.NowMs);
        }
        finally
        {
            _travelerOpen = false;
        }
    }

    /// <summary>
    /// 识别成功后的画面提示：白字压暗底、底部居中、自己消失，不需要谁去点。
    ///
    /// 2026-10-18 用户要求加第二行「当前角色是 N 号位：XXX」—— 当前号位一直没生效，
    /// 靠这一行才能当场看出"到底识没识别到当前在玩谁"。等判据稳了这一行可以考虑拿掉。
    /// </summary>
    private void ShowTeamToast(IReadOnlyList<string> names)
    {
        var slot = _engine.ActiveSlot;
        var who = slot >= 1 && slot <= names.Count ? names[slot - 1] : "";

        ShowToast("队伍 " + string.Join("  ", names.Select((n, i) => $"{i + 1} {n}"))
                  + $"\n当前角色是 {slot} 号位：{(who.Length == 0 ? "（没定下来）" : who)}");
    }

    /// <summary>
    /// 画面底部提示：白字压暗底、自己消失。队伍识别和「功能开关：开启/关闭」共用这一条通道。
    /// 时限从「第一帧真的画在屏幕上」开始按墙钟累计；遮罩没显示时最多挂 20 秒。
    /// </summary>
    private void ShowToast(string text)
    {
        if (!S.ShowToast)
        {
            Log.Info($"画面提示已关闭，不显示：{text}");
            return;
        }

        _teamToast = text;
        _toastFrames = 0;
        _toastVisibleMs = 0;
        _toastLastRenderMs = 0;
        _teamToastDeadlineMs = _clock.NowMs + TeamToastMaxPendingMs;
    }

    /// <summary>不受「屏幕下方提示显示」开关影响的提示，只给必须看到的警告用。</summary>
    private void ShowToastForced(string text)
    {
        _teamToast = text;
        _toastFrames = 0;
        _toastVisibleMs = 0;
        _toastLastRenderMs = 0;
        _teamToastDeadlineMs = _clock.NowMs + TeamToastMaxPendingMs;
        Log.Info($"画面提示（强制） {TeamToastMs / 1000.0:0.0} 秒（按屏幕可见时间）：{text}");
    }

    private const int TeamToastMs = 1500;
    private const int TeamToastMaxPendingMs = 20000;

    /// <summary>CenterScreen 会按「前台窗口所在屏」居中，多屏时会弹到你看不见的屏上，所以显式定到游戏窗口正中。
    /// 游戏最小化时 Windows 会报 (-32000,-32000,0,0)，此时退回主屏居中，绝不把弹窗放到屏幕外。</summary>
    private void CenterOnGame(Window window)
    {
        var rect = GameWindow.RectOf(GameWindow.FindByProcess(S.GameProcesses));
        if (rect is null)
        {
            window.WindowStartupLocation = WindowStartupLocation.CenterScreen;
            return;
        }

        var (x, y, w, h) = rect.Value;
        if (w < 200 || h < 200 || x <= -10000 || y <= -10000)
        {
            window.WindowStartupLocation = WindowStartupLocation.CenterScreen;
            return;
        }

        var left = _overlay.ToDip(x + w / 2d) - (double.IsNaN(window.Width) ? 260 : window.Width / 2d);
        var top = _overlay.ToDip(y + h / 2d) - 160;
        var minLeft = SystemParameters.VirtualScreenLeft;
        var minTop = SystemParameters.VirtualScreenTop;
        var maxLeft = minLeft + SystemParameters.VirtualScreenWidth - 160;
        var maxTop = minTop + SystemParameters.VirtualScreenHeight - 120;

        window.WindowStartupLocation = WindowStartupLocation.Manual;
        window.Left = Math.Clamp(left, minLeft, Math.Max(minLeft, maxLeft));
        window.Top = Math.Clamp(top, minTop, Math.Max(minTop, maxTop));
    }

    /// <summary>窗口已经开过就只把它提到最前：还原最小化、拉回可视屏内、临时置顶、激活并聚焦，绝不 new 第二个。临时置顶结束后还原窗原本的 Topmost。</summary>
    private static void Raise(Window w)
    {
        if (w.WindowState == WindowState.Minimized)
        {
            w.WindowState = WindowState.Normal;
        }

        var minLeft = SystemParameters.VirtualScreenLeft - 100;
        var minTop = SystemParameters.VirtualScreenTop - 100;
        var maxLeft = SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth - 80;
        var maxTop = SystemParameters.VirtualScreenTop + SystemParameters.VirtualScreenHeight - 80;
        if (double.IsNaN(w.Left) || double.IsNaN(w.Top)
            || w.Left < minLeft || w.Top < minTop || w.Left > maxLeft || w.Top > maxTop)
        {
            var wa = SystemParameters.WorkArea;
            var ww = w.ActualWidth > 10 ? w.ActualWidth : (double.IsNaN(w.Width) ? 520 : w.Width);
            var wh = w.ActualHeight > 10 ? w.ActualHeight : (double.IsNaN(w.Height) ? 420 : w.Height);
            w.Left = wa.Left + Math.Max(0, (wa.Width - ww) / 2d);
            w.Top = wa.Top + Math.Max(0, (wa.Height - wh) / 2d);
        }

        var wasTopmost = w.Topmost;
        w.Topmost = true;
        w.Activate();
        w.Focus();
        w.Dispatcher.BeginInvoke(new Action(() => w.Topmost = wasTopmost), DispatcherPriority.Background);
    }

    private DispatcherTimer BuildTimer(int intervalMs, Action tick)
    {
        var timer = new DispatcherTimer(DispatcherPriority.Render)
        {
            Interval = TimeSpan.FromMilliseconds(intervalMs),
        };
        timer.Tick += (_, _) => Safe(tick);
        timer.Start();
        return timer;
    }

    private void Safe(Action action)
    {
        try
        {
            action();
        }
        catch (Exception e)
        {
            Log.Fail($"{action.Method.Name} 异常：{e}");
        }
    }

    /// <summary>
    /// 收摊：**先**停掉所有定时器和自动拾取，**再**让 WPF 关闭。
    /// 反过来做（先 Shutdown、等 Application.Run 返回后再 Stop）会让关闭期间的渲染 tick 继续跑，
    /// 撞上已经被关掉的遮罩窗口 ⇒ 每 16ms 抛一次「关闭窗口后，无法设置可见性…」
    /// （真机日志里一次退出刷了 73 条 [失败] Render 异常）。
    /// </summary>
    private void BeginShutdown(int exitCode)
    {
        if (_shuttingDown)
        {
            return;
        }

        _shuttingDown = true;
        _pump?.Stop();
        _render?.Stop();
        _place?.Stop();
        _alive?.Stop();
        _miyousheTimer?.Stop();
        _dataUpdateTimer?.Stop();
        _autoPick?.Stop();
        ScreenCapture.Shutdown();
        _dailyNoteToastWin?.Close();
        _app.Shutdown(exitCode);
    }

    /// <summary>遮罩（=主窗口）被关掉：程序没有遮罩就没东西可显示了，自己收摊，别变成僵尸进程。</summary>
    private void OnOverlayClosed()
    {
        if (_shuttingDown)
        {
            return;
        }

        Log.Warn("遮罩窗口被关闭（主窗口被关），程序随之退出");
        BeginShutdown(0);
    }
}
