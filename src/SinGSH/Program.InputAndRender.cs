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

    private void DrainKeys()
    {
        var drained = 0;
        while (drained < 256 && _hook.Queue.TryTake(out var raw))
        {
            drained++;
            Handle(raw);
        }

        if (_hook.Queue.Count > 256)
        {
            Log.Warn($"按键队列积压 {_hook.Queue.Count}，可能有事件被丢掉");
        }

        // 丢一个 keyup 就会让某个技能键/热键永久停在"按下"（钩子回调里不能写日志，只能在这里报）。
        var dropped = _hook.DroppedKeys;

        if (dropped > _lastDroppedKeys)
        {
            _lastDroppedKeys = dropped;
            var now = _clock.NowMs;

            if (now - _lastDropLogMs > 5000)
            {
                _lastDropLogMs = now;
                Log.Warn($"键盘事件已丢 {dropped} 个（队列满或回调异常）；如果某个键开始没反应，重启程序即可恢复");
            }
        }
    }

    private void Handle(in RawKey raw)
    {
        var now = _clock.NowMs;

        if (!raw.IsDown)
        {
            _hotkeyHeld.Remove(raw.Vk);
        }

        var hotkeysSuppressed = IsCapturingHotkey || now <= _suppressHotkeysUntilMs;

        // 若按下了带 Ctrl / Alt 的组合热键（如 Ctrl+F1、Alt+F、Ctrl+1），优先按组合热键响应，不落入下方的单键 E/F/切人逻辑
        if (raw.IsDown && !raw.Injected && (raw.Ctrl || raw.Alt) && !hotkeysSuppressed)
        {
            var comboCode = Hotkeys.Pack(raw.Vk, raw.Ctrl, raw.Alt, raw.Shift);
            if (_hotkeyVk.TryGetValue(comboCode, out var comboAction) && CanTriggerHotkey(comboAction))
            {
                if (_hotkeyHeld.Add(raw.Vk))
                {
                    var act = comboAction;
                    Dispatcher.CurrentDispatcher.BeginInvoke(
                        new Action(() => DispatchHotkey(act, comboCode)), DispatcherPriority.Normal);
                }

                return;
            }
        }

        // 抬头就把 Q 的按下状态清掉：万一按住 Q 时切了人，keyup 会落到下面去（那时号位已经不记 Q），
        // 不清的话 _burstHeld 会一直是 true，下次按 Q 就没反应了。
        if (raw.Vk == S.BurstKey && !raw.IsDown)
        {
            _burstHeld = false;
        }

        // E 和 Q 都要先喂给解析器：点按/长按要等 keyup 才能结算。两个键共用一个解析器是安全的，
        // 它内部按 vk 分桶，"按住 E 再按 Q"不会互相踩。
        // Q 只有在**当前号位真的记 Q**时才当技能键：不然把热键绑到 Q 的人，从此在别的号位上按 Q 就没反应了。
        var isBurstKey = raw.Vk == S.BurstKey && _engine.Config.SkillOfSlot(_engine.ActiveSlot) == "Q";

        if (raw.Vk == S.SkillKey || isBurstKey)
        {
            // **元素爆发按下即放，不进解析器**（用户 2026-10-18：「原神里 Q 不分点按长按，按下就会直接释放」）。
            // 之前把 Q 也喂给 250ms 的解析器，按住超过阈值就被判成长按 ⇒ 红条要等松手才起，
            // 按住期间画面还被上一版的 BeginHold 挂出一条半截条。
            // 现在：keydown 立刻按点按结算（红蓝都从按下算），keyup 只是清状态。
            if (isBurstKey)
            {
                if (raw.IsDown)
                {
                    if (!_burstHeld)   // 按住产生的自动重复 keydown 只认第一次
                    {
                        _burstHeld = true;
                        Commit(new ResolvedPress(raw.Vk, PressKind.Tap, raw.Ms, raw.Ms, 0, raw.Ms), "按下即放");
                    }
                }

                return;
            }

            // 按下时刻要记在**当前号位跟的那个键**上（原来只认 E）。
            // 2026-10-18 用户报「按下时一个数字都不显示，松开才一起显示」：他在琳妮特（记 Q）身上长按 Q，
            // 而这里只记 E、Render 里也只对 "E" 挂条，于是按住全程画面上什么都没有。
            // 能不能挂仍然由 BeginHold 内部把关（那档必须 durFrom=press 且 dur>0），所以放开 Q 不会画出假条。
            var trackedKey = _engine.Config.SkillOfSlot(_engine.ActiveSlot) == "Q" ? S.BurstKey : S.SkillKey;

            // 没有长按动作的角色：数值表里 Hold 为空，**并且不在手工"长按/瞄准"名单里**
            // （名单见 Core/HoldInput.cs；安柏长按瞄准就是反例：wiki 没独立数值行 ≠ 游戏没长按）。
            // 这些角色按住 E 也只是普通施放，红蓝条按下就该起，不能等到松手。
            // 有独立长按数值或属于长按名单的角色，仍等松手/按各自 durFrom 走。
            if (raw.Vk == S.SkillKey && trackedKey == S.SkillKey
                && (raw.IsDown ? IsTapOnlySkill("E") : _tapOnlyHeld))
            {
                if (!raw.IsDown)
                {
                    _tapOnlyHeld = false;
                    _skillDownMs = -1;
                    return;
                }

                if (!_tapOnlyHeld)
                {
                    _tapOnlyHeld = true;
                    Commit(new ResolvedPress(raw.Vk, PressKind.Tap, raw.Ms, raw.Ms, 0, raw.Ms), "按下即放（无长按档）");
                }

                return;
            }

            if (raw.IsDown && raw.Vk == trackedKey && _skillDownMs < 0)
            {
                _skillDownMs = raw.Ms;
            }

            var resolved = _resolver.Feed(raw);
            if (resolved.HasValue)
            {
                if (resolved.Value.Vk == S.SkillKey)
                {
                    _skillDownMs = -1;
                }

                Commit(resolved.Value, "松手");
            }

            return;
        }

        // Alt+数字：用户用「Alt+数字」快捷释放大招（游戏内改键/宏把 Q 发成 Alt+数字）。
        // 钩子只看 vkCode，原来这一按会被当成切人键：号位切了、大招却没起表。
        // 这里按当前号位的 Q 直接起表（元素爆发按下即放），不切人；没按 Alt 的数字仍走切人。
        if (raw.Vk is >= 0x30 and <= 0x39 or >= 0x60 and <= 0x69)
        {
            if (!raw.IsDown)
            {
                _altCastHeld.Remove(raw.Vk);
                return;
            }

            if (raw.Alt)
            {
                if (_altCastHeld.Add(raw.Vk) && GameWindow.IsGameForeground(S.GameProcesses))
                {
                    // Alt+数字 = 释放「那个号位」的大招：不切当前号位（E 图标仍跟当前角色），
                    // 只给目标号位单独起 Q 表，画面上照样能看到它的倒计时。
                    var altSlot = raw.Vk is >= 0x30 and <= 0x39
                        ? raw.Vk - 0x30
                        : raw.Vk - 0x60;

                    if (altSlot >= 1 && altSlot <= S.SwitchKeys.Count)
                    {
                        var altNow = _clock.NowMs;

                        // Alt+数字 = 先按数字（切人）再按 Q：切人必须照常发生。
                        // 记录为 E 的角色不画 Q 表，但切过去之后它自己的 E 计时要正常。
                        // 已经在目标号位时不切（切自己是无动作，还会白白重置图标基线），直接起 Q 表。
                        if (altSlot != _engine.ActiveSlot)
                        {
                            SwitchActiveSlot(altSlot, altNow);
                        }

                        if (_engine.Config.SkillOfSlot(altSlot) == "Q")
                        {
                            var altResult = _engine.Cast("Q", PressKind.Tap, altNow, slotOverride: altSlot, downMs: altNow);
                            Log.Info($"施放 {altResult.Character} Q/按下即放 触发方式=Alt+{Hotkeys.Name(raw.Vk)}（{altSlot}号位） => {altResult.Outcome} {altResult.Detail}；此刻 {BarsText()}");
                        }
                        else
                        {
                            Log.Info($"Alt+{Hotkeys.Name(raw.Vk)} 已切到 {altSlot}号位；记录的是 {_engine.Config.SkillOfSlot(altSlot)}，不另起 Q 表");
                        }
                    }
                }

                return;
            }
        }

        // F：额外动作，不拦截 —— 游戏照常收到 F。只在开关打开、游戏前台、按下的第一帧处理。
        // 开放世界捡材料时也会走这里，但固定位置没有弹窗金环，闸门不过就什么都不做。
        if (raw.Vk == VirtualKeyF && !raw.Injected)
        {
            if (!raw.IsDown)
            {
                _fHeld = false;
                return;
            }

            if (_fHeld)
            {
                return;   // 按住 F 的自动重复
            }

            _fHeld = true;
            _lastManualFMs = _clock.NowMs;
            _autoPick?.NotifyManualF();   // 手动 F 立刻退出快链，不跟自动按键叠加

            if (S.FClickConfirm && !hotkeysSuppressed
                && GameWindow.IsGameForeground(S.GameProcesses))
            {
                QueueQuickConfirm();
            }

            return;
        }

        if (!raw.IsDown)
        {
            return;
        }

        // 单键热键与 Shift+组合热键匹配（若在游戏冲刺按住 Shift 时按了单绑的功能键 F1~F24，且未单独绑 Shift+Fn，也贴心放行）
        if (!hotkeysSuppressed)
        {
            var packedCode = Hotkeys.Pack(raw.Vk, raw.Ctrl, raw.Alt, raw.Shift);
            var matched = _hotkeyVk.TryGetValue(packedCode, out var action);
            if (!matched && raw.Shift && !raw.Ctrl && !raw.Alt && Hotkeys.IsFKey(raw.Vk)
                && _hotkeyVk.TryGetValue(raw.Vk, out action))
            {
                packedCode = raw.Vk;
                matched = true;
            }

            if (matched && action is not null && CanTriggerHotkey(action))
            {
                if (_hotkeyHeld.Add(raw.Vk))
                {
                    var actionId = action;
                    var triggerCode = packedCode;
                    Dispatcher.CurrentDispatcher.BeginInvoke(
                        new Action(() => DispatchHotkey(actionId, triggerCode)), DispatcherPriority.Normal);
                }

                return;
            }
        }

        var switchIndex = S.SwitchKeys.IndexOf(raw.Vk);
        if (switchIndex >= 0 && !raw.Ctrl && !IsCapturingHotkey
            && (!S.RequireGameForeground || GameWindow.IsGameForeground(S.GameProcesses)))
        {
            SwitchActiveSlot(switchIndex + 1, now);
            return;
        }
    }

    private bool IsSelfForeground()
    {
        var fg = Win32.GetForegroundWindow();
        if (fg == IntPtr.Zero)
        {
            return false;
        }

        Win32.GetWindowThreadProcessId(fg, out var pid);
        return pid != 0 && (int)pid == Environment.ProcessId;
    }

    /// <summary>
    /// 快捷键触发门闸：开启「仅游戏前台生效」时，除「打开时序助手」始终全局可用外，
    /// 其余快捷键仅在原神处于前台（或再次按同一热键关闭已聚焦的设置子窗）时触发，避免聊天/办公误触。
    /// </summary>
    private bool CanTriggerHotkey(string actionId)
    {
        if (!S.HotkeysOnlyInGame || actionId == "openHub")
        {
            return true;
        }

        if (GameWindow.IsGameForeground(S.GameProcesses))
        {
            return true;
        }

        if (IsSelfForeground())
        {
            if (actionId == "skillTime" && _timeEditor is { IsLoaded: true })
            {
                return true;
            }

            if (actionId == "display" && _displayWin is { IsLoaded: true })
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// 切到某个号位：先结算两个技能键上还没松开的按键，再切引擎的当前号位，
    /// 并开一道「按键说了算」的保护窗，防止切人动画期间的旧画面把号位改回去。
    /// 普通数字键与 Alt+数字（先切人再按 Q）共用这一条路径。
    /// </summary>
    private void SwitchActiveSlot(int slot, long now)
    {
        // 两个技能键都可能正被按住（长按 E 期间切人、按住 Q 切人），都要结算掉，
        // 否则解析器会一直以为它按着，下次 keyup 变成"没有对应的 down"被丢掉。
        var pendingSkill = _resolver.Flush(S.SkillKey, now);
        if (pendingSkill.HasValue)
        {
            Commit(pendingSkill.Value, "切人结算");
        }

        var pendingBurst = _resolver.Flush(S.BurstKey, now);
        if (pendingBurst.HasValue)
        {
            Commit(pendingBurst.Value, "切人结算");
        }

        // 顺手收掉上一号位的按下状态：不清的话 BeginHold 会拿切人之前那次按下给新人挂一条假蓝条，
        // _tapOnlyHeld / _burstHeld 若残留也会影响新号位接下来的按键判定。
        _skillDownMs = -1;
        _tapOnlyHeld = false;
        _burstHeld = false;

        // 切人时会顺带结算"上一号位按了 E 还没判完"的挂单（青菱变多才起表）。
        // 必须在切之前结：切过去之后采样盯的是新号位的图标，旧号位再也判不了。
        foreach (var e in _engine.SetActiveSlot(slot, now))
        {
            Log.Info($"图标 {e.Type} {e.Slot}号{e.Character}：{e.Detail}");
        }

        Log.Info($"切人到 {slot}号位（{_engine.Config.FindSlot(slot)?.Character ?? "未配置"}，跟 {_engine.Config.SkillOfSlot(slot)}）；当前 {BarsText()}");

        // 按键说了算：开保护窗，等切人动画翻完再让画面判据复核一次（见 _slotKeyGuardUntilMs）。
        // 没有这道保护，动画期间的旧画面会把号位改回去 —— 2026-10-19 "按了三次才出 CD"的真凶。
        _slotKeyGuardUntilMs = now + SlotKeyGuardMs;
        _slotRecheckPending = true;
    }

    /// <summary>
    /// 当前号位的这个技能能不能"按下即按点按结算"：数值表里没有独立长按数据，
    /// **且**长按动作名单（可配置，见 settings.holdInputCharacters）里没有这个角色。
    /// 安柏这类长按瞄准但 wiki 没数值行的角色默认在名单里；用户在数值覆盖窗取消勾选可移出。
    /// </summary>
    private bool IsTapOnlySkill(string skillKey)
    {
        var slot = _engine.Config.FindSlot(_engine.ActiveSlot);
        var entry = slot?.Find(skillKey);

        // 长按档两格都被用户清成「无」时 HasAny=false，也按"没有长按"处理 ——
        // 和数值覆盖窗里「按下触发 CD」的可用条件（长按 CD/DUR 都是无）保持一致。
        return entry is not null
               && (entry.Hold is null || !entry.Hold.HasAny)
               && !_holdInput.Contains(CharacterNames.Resolve(slot!.Character));
    }

    /// <summary>热键按下去了。动作 id 取自 <see cref="Hotkeys.All"/>，日志里带的是用户自己配的那个键名。</summary>
    private void DispatchHotkey(string id, int vk)
    {
        var label = Hotkeys.Find(id)?.Label ?? id;
        var key = Hotkeys.Name(vk);

        // 主角设置是模态：它开着的时候别的窗就算"开"出来也是点不动的灰窗（模态挡着）。
        // 所以那会儿只放行退出，别的动作先记一笔，等关掉它再用。
        if (_travelerOpen && id != "exit")
        {
            Log.Info($"{key} 主角设置正开着（模态挡着），先关掉它才能用「{label}」");
            return;
        }

        switch (id)
        {
            case "openHub":
                ToggleWindow(_controlCenter, OpenControlCenter, key, "时序助手");
                return;

            case "autoPick":
                ApplyAutoPick(!S.AutoPick);
                return;

            case "fastPick":
                ApplyAutoPickFastChain(!S.AutoPickFastChain);
                return;

            case "resetBars":
                _resolver.Reset();
                _skillDownMs = -1;
                var cleared = _engine.ClearAllBars();
                ShowToast(cleared == 0
                    ? "功能 重置计数：当前没有 CD/DUR"
                    : $"功能 重置计数：已清空 {cleared} 条");
                Log.Info($"{key} 重置计数：清空 {cleared} 条 CD/DUR");
                return;

            case "exit":
                Log.Info($"{key} 退出");
                BeginShutdown(0);
                return;

            // 识别队伍栏是一次性动作，没有"关"这个概念；按住不放也不会重复扫（正在识别时会被挡）。
            case "teamScan":
                Log.Info($"{key} 重新识别队伍栏");
                _ = RescanTeam();
                return;

            case "skillTime":
                ToggleWindow(_timeEditor, OpenSkillTimeEditor, key, "数值覆盖窗");
                return;

            case "display":
                ToggleWindow(_displayWin, OpenDisplaySettings, key, "显示设置窗");
                return;

            case "fClick":
                ApplyFClickConfirm(!S.FClickConfirm);
                return;

            default:
                Log.Warn($"热键 {key} 指向不认识的动作「{id}」，没做任何事");
                return;
        }
    }

    /// <summary>
    /// 热键上的开关：按一次开，再按一次关，第三次又开（用户 2026-10-18 要求）。
    /// 关走的是窗自己的 <see cref="Window.Close"/>，所以和点「关闭」那一模一样 ——
    /// 显示设置的预览值照样被撤回、没保存的改动照样不落盘，这里不另写一套清理，避免两处慢慢走偏。
    /// </summary>
    private static void ToggleWindow(Window? win, Action open, string key, string what)
    {
        if (win is not { IsLoaded: true })
        {
            open();
            return;
        }

        Log.Info($"{key} 再按一次，关掉{what}（和点「关闭」一样：没保存的不落盘）");

        try
        {
            win.Close();
        }
        catch (InvalidOperationException)
        {
            // 已经在关的路上了（比如「保存并生效」那里会自己关窗），再叫一次 WPF 会抛，认了就是
        }
    }

    /// <summary>
    /// CD 显示与识别区域：**拖一下就立刻生效**（改的是内存里那份 overlay + partyScan 配置），
    /// 点保存才写盘；不保存就关窗 ⇒ 撤回预览，文件一个字节不动。
    /// </summary>
    private void OpenDisplaySettings() => OpenDisplaySettings(0);

    private void OpenDisplaySettings(int initialTab)
    {
        if (_displayWin is not null)
        {
            Raise(_displayWin);
            return;
        }

        var overlay = _engine.Config.Overlay;
        _overlayBefore = OverlayTuning.From(overlay);
        _overlayBeforeHide = overlay.HideWhenGameUnfocused;
        _overlayBeforeColors = (overlay.Colors ?? new OverlayColors()).Clone();
        _partyRegionBefore = PartyScanRegion.Effective(S.PartyScan);

        var win = new DisplaySettingsDialog(overlay, _partyRegionBefore, initialTab);
        AttachOwner(win);
        CenterOnGame(win);
        _displayWin = win;
        _pinOverlay = true;   // 窗子有焦点=游戏不在前台，不钉住的话遮罩是收着的，预览等于看不见
        _previewSample = win.SamplePreview;
        _previewStartMs = _clock.NowMs;
        win.SamplePreviewChanged += on =>
        {
            _previewSample = on;

            if (on)
            {
                _previewStartMs = _clock.NowMs;   // 每次重新勾上都从循环开头演示
            }

            Log.Info($"显示设置：位置预览{(on ? "开" : "关")}");
        };
        win.PartyRegionOverlayChanged += region => _overlay.SetDeveloperPartyRegion(region, EffectivePartySize());

        win.Preview += (numbers, hide, colors, partyRegion) => ApplyTuning(numbers, hide, colors, partyRegion);

        win.SavedOk += () =>
        {
            if (win.Chosen is not { } chosen)
            {
                return;
            }

            var written = ConfigWriter.WriteOverlayFile(_configPath, chosen, win.ChosenHide, win.ChosenColors, win.ChosenPartyRegion);

            if (!written.Ok)
            {
                Log.Fail($"写显示与识别区域设置失败，配置未改动：{written.Error}");
                _tray?.Notify("没写进去", written.Error ?? "未知原因", true);
                RollbackTuning();
                return;
            }

            ReloadConfig(_clock.NowMs);
            Log.Info($"显示与识别区域已保存：{TuningText(chosen, win.ChosenHide)}（原配置已备份 characters.json.bak）");

            if (win.ChosenColors is { } c)
            {
                Log.Info($"显示颜色：E CD={c.ECd} E DUR={c.EDur} Q CD={c.QCd} Q DUR={c.QDur}");
            }
        };

        win.Closed += (_, _) =>
        {
            _displayWin = null;
            _pinOverlay = false;
            _previewSample = false;
            _overlay.SetDeveloperPartyRegion(null);

            if (!win.Saved)
            {
                RollbackTuning();
                Log.Info("显示与识别区域设置窗被关掉，预览值已撤回，配置没动");
            }
        };

        win.Show();
        Log.Info($"打开显示与识别区域设置窗（{EntryHint("display", "时序助手「CD 显示与识别区域」")}）：当前 " + TuningText(OverlayTuning.From(overlay), overlay.HideWhenGameUnfocused));
    }

    private void ApplyTuning(IReadOnlyDictionary<string, double> numbers, bool hideWhenGameUnfocused,
        OverlayColors colors, PartyScanRegion? partyRegion = null)
    {
        OverlayTuning.Apply(_engine.Config.Overlay, numbers);
        _engine.Config.Overlay.HideWhenGameUnfocused = hideWhenGameUnfocused;
        _engine.Config.Overlay.Colors = OverlayColor.Normalized(colors);

        if (partyRegion is not null)
        {
            var effective = PartyScanRegion.Effective(partyRegion);
            S.PartyScan = effective;
            PartyScanner.ApplyRegion(effective);
        }
    }

    private void RollbackTuning()
    {
        if (_overlayBefore is { } before)
        {
            ApplyTuning(before, _overlayBeforeHide, _overlayBeforeColors ?? new OverlayColors(), _partyRegionBefore);
        }
    }

    private int EffectivePartySize()
    {
        if (_detectedPartySize is >= 1 and <= 4)
        {
            return _detectedPartySize;
        }

        var configured = _engine.Config.Team.Count(name => !string.IsNullOrWhiteSpace(name));
        return Math.Clamp(configured, 1, 4);
    }

    private static string TuningText(IReadOnlyDictionary<string, double> numbers, bool hide)
        => "字号 " + OverlayTuning.Text(numbers["numberSize"])
           + " 行心 " + OverlayTuning.Text(numbers["firstRowRatio"])
           + " 行距 " + OverlayTuning.Text(numbers["rowStepRatio"])
           + " 右边界 " + OverlayTuning.Text(numbers["rightEdgeRatio"])
           + " 倍率 " + OverlayTuning.Text(numbers["scale"])
           + " 切出游戏收起=" + (hide ? "开" : "关");

    private void Commit(ResolvedPress press, string trigger)
    {
        var now = _clock.NowMs;
        var skill = press.Vk == S.BurstKey ? "Q" : "E";
        var tracked = _engine.Config.SkillOfSlot(_engine.ActiveSlot);

        // 每个号位只跟它自己那一个技能（characters.json 的 trackSkill 段）：记 Q 的号位按 E 不放条，记 E 的按 Q 也不放。
        // 只写日志、不画提示：打团时每一下不匹配的按键都弹一行，会把真正有用的提示顶掉。
        if (skill != tracked)
        {
            if (now - _lastSkillMismatchLogMs > 1000)
            {
                _lastSkillMismatchLogMs = now;
                Log.Info($"忽略 {skill} 按键：当前 {_engine.ActiveSlot}号位跟的是 {tracked}（要改在「修改技能时间」里选）");
            }

            return;
        }

        if (S.RequireGameForeground && !GameWindow.IsGameForeground(S.GameProcesses))
        {
            // 只在日志里记：按键被忽略不再画左下角黄字（用户 2026-10-20 明确不要）。
            var fgProc = GameWindow.ForegroundProcessName();
            if (!string.Equals(fgProc, _lastIgnoreProc, StringComparison.OrdinalIgnoreCase)
                || now - _lastIgnoreLogMs > 300_000)
            {
                _lastIgnoreProc = fgProc;
                _lastIgnoreLogMs = now;
                Log.Info($"忽略 {skill} 按键：前台不是游戏进程（实际前台：{fgProc}，同进程 5 分钟内不再重复记录）");
            }

            return;
        }

        var result = _engine.Cast(skill, press.Kind, press.StartMs, downMs: press.DownMs);
        Log.Info($"施放 {result.Character} {skill}/{result.Kind} 触发方式={trigger} 重复按下={press.RepeatCount} => {result.Outcome} {result.Detail}；此刻 {BarsText()}");
    }

    /// <summary>把四个号位当前还在走的条写进日志，作为真机验收的判据。颜色词要和画面上涂的一致，否则"Q红"这种会让人以为程序画错了。</summary>
    private string BarsText()
    {
        var now = _clock.NowMs;
        var groups = _engine.ViewAll(now)
            .Where(v => v.Bars.Count > 0)
            .Select(v => $"[{v.Slot}号{v.Character} {string.Join(" ", v.Bars.Select(b => $"{b.SkillKey}{ColorWord(b)} {b.RemainingSeconds:0.0}/{b.TotalSeconds:0.##}s"))}]");

        return groups.Any() ? string.Join(" ", groups) : "无条";
    }

    private static string ColorWord(BarView b)
        => b.Kind != BarKind.Cooldown ? "蓝" : b.SkillKey == "Q" ? "橙" : "红";

    private void ReloadConfig(long now)
    {
        try
        {
            var loaded = ConfigLoader.Load(_configPath);
            _engine.Reload(loaded.Config);
            _detectedPartySize = 0; // 配置变更后清除旧缓存人数，按最新队伍人数立即居中对齐
            ApplySettings(loaded.Config.Settings);

            foreach (var warning in loaded.Warnings)
            {
                Log.Warn(warning);
            }

            Log.Info($"已重载配置，槽位 {loaded.Config.Slots.Count} 条");
        }
        catch (Exception e)
        {
            // 不只接 ConfigException：手改坏结构（某一段写成 null）会在 Loader 里抛 NRE，
            // 以前会冒到 UI 未处理异常、直接 Shutdown(6)。坏配置只该降级，不该把程序带走。
            Log.Fail($"重载配置失败，继续用旧配置：{(e is ConfigException ? e.Message : $"{e.GetType().Name}: {e.Message}")}");
        }
    }

    private void ApplySettings(Settings settings)
    {
        ScreenCapture.SetMode(settings.CaptureMode);
        PartyScanner.ApplyRegion(settings.PartyScan);
        PromptScanner.ApplyRegion(settings.AutoPickRegion);
        _resolver.HoldThresholdMs = settings.HoldThresholdMs;
        _resolver.HoldStartsOnRelease = settings.HoldStartsOnRelease;
        _sampler.IntervalMs = Math.Max(8, settings.IconSampleIntervalMs);
        _sampler.NumWhiteRatio = settings.IconNumWhiteRatio;

        if (_autoPick is not null)
        {
            if (settings.AutoPick)
            {
                if (_autoPick.Running)
                {
                    _autoPick.Update(settings.AutoPickTestOnly, settings.AutoPickFastChain,
                        settings.AutoPickPressCooldownMs, settings.AutoPickSameNameGuardMs,
                        settings.AutoPickFMatchThreshold,
                        settings.AutoPickWhitelist, settings.AutoPickBlacklist, AutoPickTuning.FromSettings(settings));
                }
                else
                {
                    _autoPick.Start(settings.AutoPickTestOnly, settings.AutoPickFastChain,
                        settings.AutoPickPressCooldownMs, settings.AutoPickSameNameGuardMs,
                        settings.AutoPickFMatchThreshold,
                        settings.AutoPickWhitelist, settings.AutoPickBlacklist, AutoPickTuning.FromSettings(settings));
                }
            }
            else if (_autoPick.Running)
            {
                _autoPick.Stop();
            }
        }

        // 采样开关不在这里一拍定死：它还要看"当前号位是谁""游戏在不在前台"，见 UpdateSamplerGate。
        // 启动这一刻先按当前状态算一次，之后 Render 每帧纠正。
        UpdateSamplerGate(GameWindow.IsGameForeground(settings.GameProcesses));

        // 热键表重建：手改的 JSON 里两个动作撞同一个键时，先到先得 + 响亮报一条，不能静默吃掉第二个
        _hotkeyVk.Clear();

        foreach (var def in Hotkeys.All)
        {
            var vk = Hotkeys.VkOf(settings.Hotkeys, def.Id);

            if (vk == Hotkeys.None)
            {
                continue;
            }

            if (!_hotkeyVk.TryAdd(vk, def.Id))
            {
                Log.Warn($"热键 {Hotkeys.Name(vk)} 被「{Hotkeys.Find(_hotkeyVk[vk])?.Label}」和「{def.Label}」同时占用，只有前者会响");
            }
        }

        _tray?.SetHotkeys(settings.Hotkeys);
        _holdInput = HoldInput.Resolve(settings.HoldInputCharacters);
        RefreshControlCenter();
    }

    /// <summary>
    /// 采样器该不该跑。两道门（2026-10-18 用户要求，把"为了一个角色常年截屏"关掉）：
    /// ① **当前号位必须是段数型角色**：站在沃雅妮莎身上时，采样框读到的是她的 E 图标，
    ///    对薇斯纳的段数判定一点用没有，却照样 33 帧/秒地抓；
    /// ② **游戏必须在前台**：切出去看网页时画面里连 HUD 都没有，采到的只有 HudHidden/BlackFrame。
    /// iconCalibration（冷却数字校准）走同一条门 —— 它读的也是画面上的图标，看不见就没得读。
    ///
    /// 关掉采样**不会丢按键**：采样一停，健康度变 Disabled，段数挂单到期就走
    /// "读不到 ⇒ 退回按键即起表"那条兜底，宁可多显示一条也不吞操作。
    /// </summary>
    private void UpdateSamplerGate(bool foreground)
    {
        var slotCharacter = _engine.Config.FindSlot(_engine.ActiveSlot)?.Character ?? "";
        var wanted = S.IconCalibration || (S.ChargeDetect && TimingEngine.IsChargeStage(slotCharacter));
        var enabled = wanted && foreground;

        if (enabled == _lastSamplerEnabled)
        {
            return;
        }

        _lastSamplerEnabled = enabled;
        _sampler.Enabled = enabled;

        // 只在翻转时记一行，免得刷屏；排查"为什么没采到"就靠它
        Log.Info(enabled
            ? $"图标采样开：当前 {slotCharacter} 要用段数判定，游戏前台={foreground}"
            : $"图标采样停（省性能）：游戏前台={foreground}，当前号位 {slotCharacter}");
    }

    private void Render()
    {
        if (_shuttingDown)
        {
            return;
        }

        var now = _clock.NowMs;
        var foreground = GameWindow.IsGameForeground(S.GameProcesses);

        // 失焦/锁屏时 keyup 可能收不到（钩子被系统摘掉、会话切换），按下状态会永久卡住：
        // 在 true→false 这一下清干净。PressSource.FlushFocusLoss 当初就是为这条留的。
        if (_lastForeground != foreground)
        {
            var was = _lastForeground;
            _lastForeground = foreground;

            if (was == true && !foreground)
            {
                FlushInputState();
            }
        }

        // 系统会在回调超时后静默摘掉低级钩子（句柄还非 0，看起来一切正常，但再也收不到键）。
        // 每 60 秒让钩子线程重装一次，代价是 1ms 的空窗，换来"不会静默失聪"。
        if (now - _lastHookCheckMs > 60_000)
        {
            _lastHookCheckMs = now;

            if (!_hook.Healthy)
            {
                Log.Warn("键盘钩子线程不在了，请求重装");
            }

            _hook.RequestReinstall();
        }

        UpdateSamplerGate(foreground);

        // 采样开着、却不知道窗口在哪 ⇒ 自己重新定位一次（限流 2 秒，免得每帧都去枚举窗口）。
        // `Reposition()` 在"弹窗开着"时会 ClearWindow，而游戏窗口矩形没变化时它不会被别的路径再调一次，
        // 于是 _hasWindow 会一直停在 false —— 2026-10-18 用户每次都撞上这个：
        // 改完数值关掉窗，薇斯纳的段数判定就哑了，落地全变成"按键即起表"。
        // 与其依赖"谁记得调 Reposition"，不如让它自己发现并自愈。
        if (_sampler.Enabled && !_sampler.HasWindow && _timeEditor is null
            && now - _lastAutoRepositionMs > 2000)
        {
            _lastAutoRepositionMs = now;
            Log.Info("采样器不知道游戏窗口在哪（段数判定此刻无效），重新定位一次");
            Reposition();
        }

        // 保护窗刚到点 ⇒ 立刻用画面复核一次号位（不等下一个 5 秒周期）。
        // 提前复核是为了"按键切过去但游戏没切成"（人倒下/切人 CD）时能被画面拉回真实号位。
        if (_slotRecheckPending && now >= _slotKeyGuardUntilMs && foreground)
        {
            _slotRecheckPending = false;

            if (GameWindow.RectOf(GameWindow.FindByProcess(S.GameProcesses)) is { } r)
            {
                AdoptDetectedActiveSlot(r.x, r.y, r.w, r.h);
            }
        }

        // 定时自动检查队伍（TeamScanIntervalSec 秒一次，0 = 关）。
        // 平时只做指纹比对（抓屏+缩放），队伍栏真变了才跑 OCR，所以常驻开销极小。
        if (S.TeamScanIntervalSec > 0 && foreground
            && now - _lastTeamAutoCheckMs > S.TeamScanIntervalSec * 1000L)
        {
            _lastTeamAutoCheckMs = now;
            _ = Task.Run(AutoCheckTeam);
        }

        // 切出游戏**不暂停计时**（用户 2026-10-17 定：倒计时照走，不考虑暂停）。
        // 遮罩本身还是会在失焦时收起来（hideWhenGameUnfocused），回来时看到的是已经走完的数。

        FeedIcon();

        // 长按进行中：给「持续时间就是这次长按本身」的档（水主 E、琳妮特 Q）挂红蓝两条。
        // 前台不是游戏时不挂 —— 那一按松手后会被丢掉，留下条就成了幽灵条。
        // **技能要看当前号位跟的是哪个**（原来是硬编码 "E"）：记 Q 的号位按住 Q 时，这里也要挂，
        // 否则按下全程画面空白、松手才一起冒出来（用户 2026-10-18 报的正是这个）。
        if (_skillDownMs >= 0 && (foreground || !S.RequireGameForeground))
        {
            _engine.BeginHold(_engine.Config.SkillOfSlot(_engine.ActiveSlot), _skillDownMs, now);
        }

        // 20s 兜底：遮罩一直没显示时别让提示永远挂着；正常收起由下面的"可见时间"判断。
        var toast = _teamToast;

        if (toast is not null && now > _teamToastDeadlineMs)
        {
            // 帧数为 0 能分清"根本没画"和"画了但不够显眼"——两种病根修法完全不同。
            Log.Info($"画面提示收掉：实际可见 {_toastVisibleMs / 1000.0:0.00} 秒（{_toastFrames} 帧），超过 20s 上限（期间遮罩基本没显示）");
            toast = null;
            _teamToast = null;
            _toastFrames = 0;
            _toastVisibleMs = 0;
            _toastLastRenderMs = 0;
        }

        // 遮罩是 Topmost 的，游戏切走后它还会压在别的程序上，所以"切出游戏收起"开着时才收。
        //
        // **显示条件必须是一条无条件的判断**，不能塞在"收起开关打开"那个分支里 ——
        // 0.7.29 就是这么写的，结果用户取消勾选时遮罩已经是隐藏状态，那个分支再也不会执行，
        // "取消收起"反而让遮罩永远不见了（他 07:0x 的截图实锤）。
        // 现在：游戏在前台 / 关掉了收起 / 有窗子正在做即时预览，三者任一成立就显示。
        var overlay = _engine.Config.Overlay;
        var isPinned = _pinOverlay || _controlCenterPinOverlay;
        var wantVisible = OverlayVisibility.ShouldShow(foreground, overlay.HideWhenGameUnfocused, isPinned);

        if (wantVisible && !_overlay.IsVisible && !_overlay.IsClosed)
        {
            _overlay.Show();
            Reposition();
        }
        else if (!wantVisible && _overlay.IsVisible && _overlay.IsLoaded)
        {
            _overlay.Hide();
            _toastLastRenderMs = 0;   // 遮罩藏起来的这段不计入提示的可见时长，回来后再接着算
        }

        if (wantVisible != _overlayVisible)
        {
            _overlayVisible = wantVisible;
            Log.Info($"遮罩{(wantVisible ? "显示" : "收起")}：游戏前台={foreground} 切出收起={overlay.HideWhenGameUnfocused} 预览钉住={isPinned}");
        }

        if (!_overlay.IsVisible)
        {
            // 遮罩收着时没有数字要画，10Hz 足够发现"游戏回到前台"并把它弹出来。
            SetRenderInterval(100);
            return;
        }

        if (toast is not null)
        {
            if (_toastLastRenderMs != 0)
            {
                _toastVisibleMs += now - _toastLastRenderMs;
            }

            _toastLastRenderMs = now;
            _toastFrames++;

            if (_toastVisibleMs >= TeamToastMs)
            {
                toast = null;
                _teamToast = null;
                _toastFrames = 0;
                _toastVisibleMs = 0;
                _toastLastRenderMs = 0;
            }
        }

        var partySize = EffectivePartySize();
        var partyRegion = PartyScanRegion.Effective(S.PartyScan);
        var views = _displayWin is not null && _previewSample
            ? OverlayPreview.Build(now, _previewStartMs, partySize)
            : _engine.ViewAll(now);
        _overlay.Apply(views, _engine.Config.Overlay, toast, partySize, partyRegion);

        // 有数字/提示时才需要 60fps；空闲时降到 30fps，采样开着时也 30fps（采样线程本身 30ms 一帧）。
        // 以前固定 16ms：即使一个条都没有，也每秒 62 次去判前台、算布局。
        var busy = _teamToast is not null
                   || _pinOverlay
                   || _previewSample
                   || views.Any(v => v.Bars.Count > 0);

        SetRenderInterval(busy ? 16 : 33);
    }

    /// <summary>渲染节拍：只在值变化时改 DispatcherTimer，避免每帧写 Interval 把计时器重置。</summary>
    private void SetRenderInterval(int ms)
    {
        if (_renderIntervalMs == ms || _render is null)
        {
            return;
        }

        _renderIntervalMs = ms;
        _render.Interval = TimeSpan.FromMilliseconds(ms);
    }

    /// <summary>把按键状态清干净：失焦/锁屏时收不到的 keyup 会让技能键或热键永久停在"按下"。</summary>
    private void FlushInputState()
    {
        _resolver.Reset();
        _skillDownMs = -1;
        _tapOnlyHeld = false;
        _burstHeld = false;
        _fHeld = false;
        _hotkeyHeld.Clear();
        _altCastHeld.Clear();
        Log.Info("游戏失去前台：已清掉按键按下状态（防止丢 keyup 把技能键/热键卡住）");
    }

    /// <summary>把采样线程的最新一帧交给引擎判相位；没有新帧就不动。</summary>
    private void FeedIcon()
    {
        var atMs = _sampler.LastAtMs;
        if (atMs == _lastIconFrameMs)
        {
            return;
        }

        _lastIconFrameMs = atMs;

        var reading = _sampler.Latest;
        var events = _engine.NoteIcon(reading.AtMs, reading);
        var now = _clock.NowMs;

        if (_engine.Health != _lastHealth)
        {
            _lastHealth = _engine.Health;

            if (now - _lastHealthLogMs > 3000)
            {
                _lastHealthLogMs = now;
                Log.Info($"E 图标采样状态 → {_lastHealth}（这一帧 纯白占比 {reading.NumWhite:0.000} / 进度环 {reading.RingMean:0.0}）");
            }
        }

        foreach (var e in events)
        {
            Log.Info($"图标 {e.Type} {e.Slot}号{e.Character}：{e.Detail}");
        }
    }

    /// <summary>整层铺满游戏窗口（找不到就退回主屏幕），号位坐标由布局比例算出。</summary>
    private void Reposition()
    {
        var now = _clock.NowMs;

        if (_shuttingDown)
        {
            return;
        }

        var gameHwnd = GameWindow.FindByProcess(S.GameProcesses);
        ScreenCapture.SetTargetWindow(gameHwnd);
        var rect = GameWindow.RectOf(gameHwnd);

        if (rect is not null)
        {
            var (rx, ry, rw, rh) = rect.Value;
            _gameRect = (rx, ry, rw, rh);

            if (_gameWindowMissing)
            {
                _gameWindowMissing = false;
                Log.Info("游戏窗口恢复：已重新按客户区定位");
            }

            // 直接按物理像素摆位并置顶，规避多显示器异构 DPI 坐标错位
            _overlay.ApplyAreaPhysical(rx, ry, rw, rh);

            var w = _overlay.ToDip(rw);
            var h = _overlay.ToDip(rh);
            var area = $"{rx},{ry} {rw}x{rh} DPI={_overlay.DpiScale:F2}";

            if (area != _lastOverlayArea)
            {
                _lastOverlayArea = area;
                Log.Info($"遮罩定位：客户区 {rx},{ry} {rw}x{rh}，DPI={_overlay.DpiScale:F2}（{w:F0}x{h:F0} DIP）");
            }

            if (!_exclusiveFullscreenWarned && GameWindow.IsGameForeground(S.GameProcesses) && GameWindow.IsExclusiveFullscreen())
            {
                _exclusiveFullscreenWarned = true;
                Log.Warn("检测到游戏处于 Direct3D 独占全屏模式：WPF 透明 CD 遮罩会被独占全屏盖住，请在游戏设置中切换为「无边框窗口」或按 Alt+Enter");
                _tray?.Notify("检测到游戏处于独占全屏", "独占全屏会盖住 CD 计时浮窗，请在游戏「设置 → 图像」切换为无边框窗口或按 Alt+Enter。", warn: true);
            }

            // 采样框只跟游戏窗口走；自己的对话框开着时不采，免得把弹窗读成冷却数字
            if (_timeEditor is null)
            {
                _sampler.SetWindow(rx, ry, rw, rh);
            }
            else
            {
                if (_sampler.HasWindow)
                {
                    Log.Info("图标采样暂停：修改技能时间窗开着（段数判定此时不生效，关掉窗口自动恢复）");
                }

                _sampler.ClearWindow();
            }
        }
        else
        {
            _overlay.RefreshDpi();
            _gameRect = null;
            _sampler.ClearWindow();

            if (!_gameWindowMissing)
            {
                _gameWindowMissing = true;
                Log.Warn($"没找到游戏窗口（进程名 {string.Join(",", S.GameProcesses)}），改用主屏幕比例定位");
            }

            _overlay.ApplyAreaDip(0, 0, SystemParameters.PrimaryScreenWidth, SystemParameters.PrimaryScreenHeight);
            _overlay.ReassertTopmost();
        }
    }
}

