using SinGSH.Core;

namespace SinGSH;

/// <summary>
/// 自动拾取主循环：测试模式只记录 OCR 文本，不按 F；关掉测试模式后，
/// 白名单命中才发一次 F。
/// **节奏是自适应的**：看到提示就 5ms 后再看（连捡要快），什么都没有就 30ms 再看；
/// 真正贵的 OCR 只在有键帽时才跑。识别在后台线程做，键盘泵/遮罩渲染不受影响。
/// </summary>
internal sealed class AutoPicker
{
    // 默认值；实际值由 Start/Update 从配置传入（开发者模式「自动拾取参数」）。
    // 2026-11-24 用户把实测调好的 14 项参数定为默认，这里跟着对齐。
    private volatile int _pressCooldownMs = 35;
    private volatile int _sameNameGuardMs = 70;
    private volatile int _yDecreaseGuardMs = 120;
    private volatile int _ppSuppressAfterPressMs = 30;
    private volatile int _idleIntervalMs = 10;
    private volatile int _activeIntervalMs = 1;
    private volatile int _fHoldMs = 18;
    private volatile int _keycapLostActiveMs = 81;
    private volatile int _samePosRetryMs = 200;
    private volatile int _keycapMoveThresholdPx = 33;
    private volatile int _fastBurstIntervalMs = 17;
    private volatile int _fastBurstHoldMs = 17;
    private volatile int _fastBurstCount = 10;
    private double _fMatchThreshold = 0.65;

    // 被按键冷却挡住时，下一轮直接睡到“还差多少 ms”，不再每 5ms 白扫一遍。
    private int _nextScanDelayMs;

    private readonly Func<bool> _gameForeground;
    private readonly Func<(int x, int y, int w, int h)?> _windowRect;
    private readonly MonoClock _clock;

    private CancellationTokenSource? _cts;
    private volatile bool _testOnly = true;
    private volatile bool _fastChain;
    private volatile string[] _whitelist = [];
    private volatile string[] _blacklist = [];
    private readonly object _burstGate = new();
    private string _fastText = "";
    private int _fastPresses;
    private int _fastBurstTotal;
    private int _fastBurstRemaining;
    private long _fastNextBurstAtMs;
    private long _fUpAtMs;   // != 0：F 还按着/等抬起；下一次按下必须等它归零
    private int _scanning;
    private long _lastPressMs = long.MinValue / 2;
    private string _lastPressText = "";
    private (int X, int Y, int W, int H)? _lastPressKeycap;
    private long _lastKeycapSeenMs;

    /// <summary>上一帧看到了像提示的文字行 ⇒ 下一帧用短间隔，连续拾取更快。</summary>
    private bool _sawPrompt;
    private KeycapProof? _previousProof;

    /// <summary>心跳日志（每 5 秒一条）：键帽检测读数、扫描耗时、读到几行，排查“怎么不捡”用。</summary>
    private long _lastHeartbeatMs = long.MinValue / 2;

    private readonly Dictionary<string, long> _lastLog = new(StringComparer.Ordinal);

    public AutoPicker(Func<bool> gameForeground, Func<(int x, int y, int w, int h)?> windowRect,
        MonoClock clock)
    {
        _gameForeground = gameForeground;
        _windowRect = windowRect;
        _clock = clock;
    }

    public bool Running => _cts is not null;

    public void Start(bool testOnly, bool fastChain, int pressCooldownMs, int sameLineGuardMs,
        double fMatchThreshold, IReadOnlyList<string> whitelist, IReadOnlyList<string> blacklist,
        AutoPickTuning? tuning = null)
    {
        Stop();
        _testOnly = testOnly;
        _fastChain = fastChain;
        ApplyTuning(tuning ?? new AutoPickTuning
        {
            PressCooldownMs = pressCooldownMs,
            SameNameGuardMs = sameLineGuardMs,
            MatchThreshold = fMatchThreshold,
        });
        lock (_burstGate)
        {
            _fastBurstRemaining = 0;
            _fastNextBurstAtMs = 0;
            _fastPresses = 0;
        }
        _previousProof = null;
        _nextScanDelayMs = 0;
        _lastPressMs = long.MinValue / 2;
        _lastPressText = "";
        _lastPressKeycap = null;
        _lastKeycapSeenMs = 0;
        _whitelist = whitelist.ToArray();
        _blacklist = blacklist.ToArray();

        if (!testOnly && _whitelist.Length == 0)
        {
            Log.Warn("自动拾取：白名单为空，按安全规则不会按任何 F（要按请先在「白名单编辑」里加物品）");
        }

        _ = Win32.timeBeginPeriod(1);
        var cts = new CancellationTokenSource();
        _cts = cts;
        _ = Task.Run(() => Loop(cts.Token));
        Log.Info($"自动拾取：循环启动（{(testOnly ? "测试模式，只记录不按 F" : "命中白名单会按 F")}；"
                 + $"快速连捡={(fastChain ? $"开（间隔 {_fastBurstIntervalMs}ms、保持 {_fastBurstHoldMs}ms、连按 {_fastBurstCount} 次）" : "关")}；"
                 + $"F 间隔 {_pressCooldownMs}ms、F 识别度 {Volatile.Read(ref _fMatchThreshold):0.00}；"
                 + $"白名单 {_whitelist.Length} 条、黑名单 {_blacklist.Length} 条）");
    }

    public void Stop()
    {
        var cts = Interlocked.Exchange(ref _cts, null);

        if (cts is not null)
        {
            try
            {
                cts.Cancel();
            }
            finally
            {
                cts.Dispose();
                _ = Win32.timeEndPeriod(1);
                Log.Info("自动拾取：循环已停");
            }
        }

        lock (_burstGate)
        {
            _fastBurstRemaining = 0;
            _fastNextBurstAtMs = 0;
            _fastPresses = 0;
        }

        ReleaseF();
    }

    /// <summary>
    /// 用户手动按了 F：立刻退出连发，别和人的操作叠在一起。
    /// 手动 F 不算快链的按键，也不补剩余连发次数。
    /// </summary>
    public void NotifyManualF()
    {
        lock (_burstGate)
        {
            _fastBurstRemaining = 0;
            _fastPresses = 0;
        }
    }

    /// <summary>测试模式/黑白名单/F 间隔/F 识别度在托盘里改过：循环不停，下一次扫描用新值。</summary>
    public void Update(bool testOnly, bool fastChain, int pressCooldownMs, int sameLineGuardMs,
        double fMatchThreshold, IReadOnlyList<string> whitelist, IReadOnlyList<string> blacklist,
        AutoPickTuning? tuning = null)
    {
        _testOnly = testOnly;
        _fastChain = fastChain;
        ApplyTuning(tuning ?? new AutoPickTuning
        {
            PressCooldownMs = pressCooldownMs,
            SameNameGuardMs = sameLineGuardMs,
            MatchThreshold = fMatchThreshold,
        });
        lock (_burstGate)
        {
            _fastBurstRemaining = 0;
            _fastNextBurstAtMs = 0;
            _fastPresses = 0;
        }
        _previousProof = null;
        _whitelist = whitelist.ToArray();
        _blacklist = blacklist.ToArray();
    }

    private void ApplyTuning(AutoPickTuning tuning)
    {
        var t = tuning.Clamped();
        _pressCooldownMs = t.PressCooldownMs;
        Volatile.Write(ref _fMatchThreshold, t.MatchThreshold);
        _sameNameGuardMs = t.SameNameGuardMs;
        _yDecreaseGuardMs = t.YDecreaseGuardMs;
        _ppSuppressAfterPressMs = t.PpSuppressAfterPressMs;
        _idleIntervalMs = t.IdleIntervalMs;
        _activeIntervalMs = t.ActiveIntervalMs;
        _fHoldMs = t.FHoldMs;
        _keycapLostActiveMs = t.KeycapLostActiveMs;
        _samePosRetryMs = t.SamePosRetryMs;
        _keycapMoveThresholdPx = t.KeycapMoveThresholdPx;
        _fastBurstIntervalMs = t.FastIntervalMs;
        _fastBurstHoldMs = t.FastHoldMs;
        _fastBurstCount = t.FastCount;
    }

    private async Task Loop(CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            try
            {
                // 连发期间按目标时刻精确等待；快速连捡开启后忽略自动拾取参数，发完连发立即进入下一轮识别。
                int burstRemain;
                long burstNextAt;
                lock (_burstGate)
                {
                    burstRemain = _fastBurstRemaining;
                    burstNextAt = _fastNextBurstAtMs;
                }

                var burstActive = _fastChain && !_testOnly && burstRemain > 0;
                int nextDelay;
                if (burstActive)
                {
                    var remain = (int)(burstNextAt - _clock.NowMs);
                    nextDelay = Math.Clamp(remain, 1, _fastBurstHoldMs + _fastBurstIntervalMs);
                }
                else
                {
                    var activeWait = _fastChain ? 5 : _activeIntervalMs;
                    var idleWait = _fastChain ? 30 : _idleIntervalMs;
                    nextDelay = Math.Max(1, _nextScanDelayMs > 0 ? _nextScanDelayMs
                        : _sawPrompt ? activeWait : idleWait);
                }
                _nextScanDelayMs = 0;

                await Task.Delay(nextDelay, token);
            }
            catch (OperationCanceledException)
            {
                return;
            }

            if (!_gameForeground())
            {
                var canceledBurst = false;
                lock (_burstGate)
                {
                    if (_fastBurstRemaining > 0)
                    {
                        _fastBurstRemaining = 0;
                        _fastPresses = 0;
                        canceledBurst = true;
                    }
                }
                if (canceledBurst)
                {
                    LogOnce("fast-blur-cancel", "自动拾取：切出游戏，已终止剩余快速连捡", 3000);
                }
                _sawPrompt = false;
                _previousProof = null;
                continue;
            }

            if (_windowRect() is not { } rect)
            {
                _previousProof = null;
                continue;
            }

            // 白名单空 ⇒ 一定不会命中；正常模式连截图/OCR 都不做（测试模式仍要看日志）。
            if (!_testOnly && _whitelist.Length == 0)
            {
                continue;
            }

            // 连发段：刚验证过一个白名单顶行，按计划补完连发；不看键帽、不续窗。
            // 发完剩余次数就落回普通识别，下一件重新 OCR 判白名单，非名单物品不会按。
            int snapRemain;
            long snapNextAt;
            string snapText;
            int snapTotal;
            lock (_burstGate)
            {
                snapRemain = _fastBurstRemaining;
                snapNextAt = _fastNextBurstAtMs;
                snapText = _fastText;
                snapTotal = _fastBurstTotal;
            }

            if (_fastChain && !_testOnly && snapRemain > 0)
            {
                var now = _clock.NowMs;
                var holdMs = _fastBurstHoldMs;
                var intervalMs = _fastBurstIntervalMs;

                if (now >= snapNextAt && _gameForeground() && PressF(holdMs))
                {
                    int pressesNow;
                    int remainNow;
                    lock (_burstGate)
                    {
                        if (_fastBurstRemaining > 0)
                        {
                            _fastBurstRemaining--;
                            _fastNextBurstAtMs = _lastPressMs + holdMs + intervalMs;
                            _fastPresses++;
                        }
                        pressesNow = _fastPresses;
                        remainNow = _fastBurstRemaining;
                    }
                    if (pressesNow > 0)
                    {
                        Log.Info($"自动拾取：快速连捡连发 F（复用「{snapText}」，第 {pressesNow}/{snapTotal} 次）");
                    }
                    // 连发最后一发刚按完：保持 _sawPrompt=true，5ms 后立刻识别还没捡完的剩余物品，别睡 30ms 空闲间隔。
                    _sawPrompt = remainNow == 0;
                }
                else
                {
                    _sawPrompt = false;
                }

                continue;
            }

            // 正常模式先做键帽预检：没有键帽就别抓 4MB 整区（Scan 里虽然也判，但那时截图已经发生了）。
            // 测试模式要看所有行、不做这个提前退。
            var preKeycap = default((int x, int y, int w, int h));
            var matchThreshold = Volatile.Read(ref _fMatchThreshold);

            if (!_testOnly)
            {
                bool hasKeycap;
                try
                {
                    hasKeycap = PromptScanner.QuickKeycap(rect.x, rect.y, rect.w, rect.h,
                        matchThreshold, out preKeycap);
                }
                catch (Exception e)
                {
                    LogOnce("quick-keycap-error", $"自动拾取键帽预检异常（已跳过本帧）：{e.Message}", 5000);
                    _sawPrompt = false;
                    continue;
                }

                if (!hasKeycap)
                {
                    // 按下 F 后键帽常消失一下；60ms 内仍用 5ms 活跃扫描，抓到下一件更快，
                    // 60ms 后确实没有才回 30ms 空闲。
                    var lostGraceMs = _fastChain ? 60 : _keycapLostActiveMs;
                    _sawPrompt = _lastKeycapSeenMs != 0
                                 && _clock.NowMs - _lastKeycapSeenMs <= lostGraceMs;
                    continue;
                }
            }

            _lastKeycapSeenMs = _clock.NowMs;

            // 普通拾取下，刚按完、F 还停在上次位置附近：先只跑 Windows，PP 等 80ms/等 F 跳走后再上。
            // 开启快速连捡后自动拾取的抑制参数失效，每轮识别都允许 PP，确保能立刻认出可拾取物品。
            var allowPp = _testOnly
                          || _fastChain
                          || _lastPressKeycap is not { } lastKeycap
                          || Math.Abs(preKeycap.y - lastKeycap.Y) > _keycapMoveThresholdPx
                          || _clock.NowMs - _lastPressMs > _ppSuppressAfterPressMs;

            if (Interlocked.Exchange(ref _scanning, 1) != 0)
            {
                continue;
            }

            try
            {
                var watch = System.Diagnostics.Stopwatch.StartNew();
                var previousProof = _previousProof;
                // 正常模式已由 QuickKeycap 定位到 F 键帽，直接只抓键帽右侧小文字条跑 OCR，
                // 省去 4MB 整区重抓 + 重复键帽模板搜索；测试模式仍走全区扫描以输出所有文字行。
                var scan = _testOnly
                    ? await PromptScanner.Scan(rect.x, rect.y, rect.w, rect.h,
                        true, _whitelist, _blacklist,
                        current => AutoPickScanPolicy.AllowFullRegion(previousProof, current),
                        matchThreshold, allowPp)
                    : await PromptScanner.ScanAtKeycap(rect.x, rect.y, rect.w, rect.h,
                        preKeycap, _whitelist, _blacklist, allowPp);
                token.ThrowIfCancellationRequested();
                watch.Stop();

                if (!_gameForeground() || _windowRect() is not { } currentRect || currentRect != rect)
                {
                    _sawPrompt = false;
                    _previousProof = null;
                    continue;
                }

                if (scan.Error is not null)
                {
                    _sawPrompt = false;
                    _previousProof = null;
                    LogOnce(scan.Error, "自动拾取：" + scan.Error);
                    continue;
                }

                _previousProof = scan.Proof;

                // 这一帧有没有“像提示的文字行”：决定了下一帧用 5ms 还是 30ms 后再看。
                _sawPrompt = scan.Lines.Count > 0;

                if (_clock.NowMs - _lastHeartbeatMs > 30_000)
                {
                    _lastHeartbeatMs = _clock.NowMs;
                    Log.Info($"自动拾取：心跳 扫描 {watch.ElapsedMilliseconds}ms"
                             + $"（Win {scan.WinMs}ms / PP {scan.PpMs}ms） 键帽={PromptScanner.KeycapDebug} "
                             + $"行={scan.Lines.Count}" + (scan.Hit is null ? "" : $" 命中={scan.Hit}"));
                }

                // 键帽在、却一个文字行都没读到：提示在画面上，是 OCR 没认出来（移动模糊/背景太亮）。
                var keycapDebug = PromptScanner.KeycapDebug;

                if (scan.Lines.Count == 0
                    && (keycapDebug.StartsWith("blob", StringComparison.Ordinal)
                        || keycapDebug.StartsWith("template-hit", StringComparison.Ordinal)
                        || keycapDebug.StartsWith("template-weak", StringComparison.Ordinal)))
                {
                    LogOnce("keycap-no-text",
                        $"自动拾取：看到键帽但没读到文字（{keycapDebug}，"
                        + $"扫描 {watch.ElapsedMilliseconds}ms，Win {scan.WinMs}ms / PP {scan.PpMs}ms）",
                        10000);
                }

                if (scan.Hit is { } hit && scan.HitLine is { } hitLine)
                {
                    // 开启快速连捡后：自动拾取的参数（同名保护、Y 减少保护、F 间隔冷却、二次截图复核）全部失效！
                    // 只要识别到可拾取物品，立即开始每隔 10ms 按一次 F，连按 10 次。
                    if (_fastChain && !_testOnly)
                    {
                        var holdMs = _fastBurstHoldMs;
                        var intervalMs = _fastBurstIntervalMs;
                        var fastPressed = false;
                        if (!token.IsCancellationRequested && _gameForeground())
                        {
                            fastPressed = PressF(holdMs);
                            if (fastPressed)
                            {
                                _lastPressText = PromptMatcher.GuardKey(hitLine.Best, hit);
                                _lastPressKeycap = (hitLine.X, hitLine.Y, hitLine.W, hitLine.H);
                            }
                        }

                        var fastAction = fastPressed ? "已按 F" : "没按";
                        Log.Info($"自动拾取：命中「{hit}」 OCR=[{hitLine.Best}] 画法={hitLine.Variant} "
                                 + $"@({hitLine.X},{hitLine.Y}) → {fastAction}（扫描 {watch.ElapsedMilliseconds}ms，"
                                 + $"Win {scan.WinMs}ms / PP {scan.PpMs}ms）");

                        if (fastPressed)
                        {
                            var burstTotal = _fastBurstCount;
                            _previousProof = null;
                            int burstRemaining;
                            lock (_burstGate)
                            {
                                _fastText = hit;
                                _fastPresses = 1;
                                _fastBurstTotal = burstTotal;
                                _fastBurstRemaining = Math.Max(0, burstTotal - 1);
                                _fastNextBurstAtMs = _lastPressMs + holdMs + intervalMs;
                                burstRemaining = _fastBurstRemaining;
                            }
                            if (burstRemaining > 0)
                            {
                                Log.Info($"自动拾取：进入快速连捡（已识别「{hit}」，第 1/{burstTotal} 次已按，后续每 {intervalMs}ms 按下保持 {holdMs}ms 连按至 {burstTotal} 次）");
                            }
                        }

                        continue;
                    }

                    // 普通自动拾取：先做轻量判断；本来就会被同名/坐标/冷却挡住的命中，不要白跑一次复核。
                    var now = _clock.NowMs;
                    var hitKey = PromptMatcher.GuardKey(hitLine.Best, hit);
                    var hitDelta = _lastPressKeycap is { } last ? hitLine.Y - last.Y : int.MaxValue;
                    var hitTextChanged = hitKey != _lastPressText;
                    // 同名物品：Y 向下增加 >22px 算下一件；Y 减少只在按完后 200ms 内挡，超过就正常按。
                    var hitMoved = !hitTextChanged && hitDelta > _keycapMoveThresholdPx;
                    var hitYDecreased = !hitTextChanged && hitDelta < -_keycapMoveThresholdPx;
                    var hitSameNameBlocked = !hitTextChanged && now - _lastPressMs < _sameNameGuardMs;
                    var hitYDecreaseBlocked = hitYDecreased && now - _lastPressMs < _yDecreaseGuardMs;
                    var hitSamePosRetry = !hitTextChanged && !hitMoved
                                          && Math.Abs(hitDelta) <= _keycapMoveThresholdPx
                                          && _lastPressKeycap is not null
                                          && now - _lastPressMs >= _samePosRetryMs;
                    var cooldownWait = _pressCooldownMs - (now - _lastPressMs);

                    if (hitSameNameBlocked)
                    {
                        LogOnce("press-same-name",
                            $"自动拾取：命中「{hitKey}」没按：同名保护 {_sameNameGuardMs}ms 内（已过 {now - _lastPressMs}ms）",
                            2000);
                        continue;
                    }

                    if (hitYDecreaseBlocked)
                    {
                        LogOnce("press-y-down",
                            $"自动拾取：命中「{hitKey}」没按：按完后 {_yDecreaseGuardMs}ms 内 F 的 Y 减少（delta={hitDelta}px）",
                            2000);
                        continue;
                    }

                    if ((!hitTextChanged && !hitMoved && !hitSamePosRetry && !hitYDecreased) || cooldownWait > 0)
                    {
                        if (cooldownWait > 0)
                        {
                            _nextScanDelayMs = (int)Math.Max(_nextScanDelayMs, cooldownWait);
                        }

                        continue;
                    }

                    var confirmWatch = System.Diagnostics.Stopwatch.StartNew();
                    var confirmed = false;

                    if (!_testOnly && !token.IsCancellationRequested && _gameForeground())
                    {
                        // 按下前用扫描到的当前 F 键帽位置，重读它右边那行：调查/烹饪/换行时旧文字框不能用。
                        // 传入本次扫描的像素指纹：若文字条像素未变直接 <1ms 通过，仅变化时才回退重跑 OCR。
                        confirmed = await PromptScanner.ConfirmKeycap(rect.x, rect.y, rect.w, rect.h,
                            hit, (hitLine.X, hitLine.Y, hitLine.W, hitLine.H),
                            string.Equals(hitLine.Variant, "键帽区PP", StringComparison.Ordinal),
                            _whitelist, _blacklist, scan.Proof);
                    }

                    confirmWatch.Stop();

                    var pressed = false;

                    if (confirmed && !token.IsCancellationRequested && _gameForeground())
                    {
                        pressed = TryPress(hitLine.Best, scan.Hit,
                            (hitLine.X, hitLine.Y, hitLine.W, hitLine.H));
                    }

                    var action = _testOnly
                        ? "测试模式，不按 F"
                        : !confirmed ? "复核未过，重扫" : pressed ? "已按 F" : "没按";

                    Log.Info($"自动拾取：命中「{hit}」 OCR=[{hitLine.Best}] 画法={hitLine.Variant} "
                             + $"@({hitLine.X},{hitLine.Y}) → {action}（扫描 {watch.ElapsedMilliseconds}ms，"
                             + $"Win {scan.WinMs}ms / PP {scan.PpMs}ms"
                             + (_testOnly ? "" : $" / 复核 {confirmWatch.ElapsedMilliseconds}ms") + "）");
                }

                // 测试模式把没命中的行也打出来，方便看提示到底在哪、OCR 读成了什么。
                // 同一段文字 3 秒内只打一次，避免每轮刷屏。
                if (_testOnly)
                {
                    foreach (var line in scan.Lines)
                    {
                        var best = line.Best;

                        if (PromptMatcher.Clean(best).Length == 0)
                        {
                            continue;
                        }

                        LogOnce($"{line.Variant}|{line.X},{line.Y} {best}",
                            $"自动拾取 OCR [{line.Variant}] @({line.X},{line.Y}) [{best}]", 3000);
                    }
                }
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception e)
            {
                _previousProof = null;
                LogOnce(e.Message, "自动拾取扫描失败：" + e.Message, 5000);
            }
            finally
            {
                Volatile.Write(ref _scanning, 0);
            }
        }
    }

    private bool TryPress(string text, string? matchedItem, (int X, int Y, int W, int H) keycap)
    {
        var now = _clock.NowMs;

        // 同一件东西 OCR 的多种写法归到同一个标准名。
        var key = PromptMatcher.GuardKey(text, matchedItem);

        // 目标有没有变：
        // 1) 物品名变了 → 直接算新目标，允许按；
        // 2) 物品名没变，且 F 键帽的 Y **向下增加**超过 22px → 当作下一件（同名堆叠）；
        // 3) 物品名没变、Y 增加 >22px → 下一件；Y 减少只在按完后 200ms 内挡，超过正常按；
        // 4) Y 基本没变且停留 >400ms → 兜底重按。
        var textChanged = key != _lastPressText;
        var delta = _lastPressKeycap is { } last ? keycap.Y - last.Y : int.MaxValue;
        var threshold = _keycapMoveThresholdPx;
        var moved = !textChanged && delta > threshold;
        var yDecreased = !textChanged && delta < -threshold;
        var sameNameBlocked = !textChanged && now - _lastPressMs < _sameNameGuardMs;
        var yDecreaseBlocked = yDecreased && now - _lastPressMs < _yDecreaseGuardMs;
        // 同文本同位置卡住超过 400ms：重按一次兜底；Y 明显减少不算同位置。
        var samePosRetry = !textChanged && !moved
                           && Math.Abs(delta) <= threshold
                           && _lastPressKeycap is not null
                           && now - _lastPressMs >= _samePosRetryMs;

        if (sameNameBlocked)
        {
            LogOnce("press-same-name",
                $"自动拾取：命中「{text}」没按：同名保护 {_sameNameGuardMs}ms 内（已过 {now - _lastPressMs}ms）",
                2000);
            return false;
        }

        if (yDecreaseBlocked)
        {
            LogOnce("press-y-down",
                $"自动拾取：命中「{text}」没按：按完后 {_yDecreaseGuardMs}ms 内 F 的 Y 减少（delta={delta}px）",
                2000);
            return false;
        }

        if (!textChanged && !moved && !samePosRetry && !yDecreased)
        {
            LogOnce("press-same-pos",
                $"自动拾取：命中「{text}」没按：同名且 F 的 Y 未向下变化（delta={delta}px，阈值 {threshold}px）",
                2000);
            return false;
        }

        if (samePosRetry)
        {
            LogOnce("press-same-retry",
                $"自动拾取：命中「{text}」同位置停留 {now - _lastPressMs}ms，重按一次",
                2000);
        }

        var cooldownRemaining = _pressCooldownMs - (now - _lastPressMs);

        if (cooldownRemaining > 0)
        {
            _nextScanDelayMs = (int)Math.Max(_nextScanDelayMs, cooldownRemaining);
            LogOnce("press-cd", $"自动拾取：命中「{text}」没按：按 F 冷却还差 {cooldownRemaining}ms", 2000);
            return false;
        }

        if (PressF(_fastChain ? _fastBurstHoldMs : _fHoldMs))
        {
            _lastPressText = key;
            _lastPressKeycap = keycap;
            return true;
        }

        return false;
    }

    private long _fGeneration;

    /// <summary>
    /// 发一次 F：只发“按下”，holdMs 后由线程池补“抬起”，主循环不再 Sleep 等按键保持。
    /// 上一键还没抬起时返回 false，保证按下/抬起严格配对，不会让 F 一直按着。
    /// </summary>
    private bool PressF(int holdMs)
    {
        var clampedHold = Math.Max(1, holdMs);
        if (Interlocked.Read(ref _fUpAtMs) != 0)
        {
            return false;
        }

        if (!Win32.SendScanCodeDown(0x46))
        {
            return false;
        }

        _lastPressMs = _clock.NowMs;
        var gen = Interlocked.Increment(ref _fGeneration);
        Interlocked.Exchange(ref _fUpAtMs, _lastPressMs + clampedHold);

        ThreadPool.QueueUserWorkItem(_ =>
        {
            Thread.Sleep(clampedHold);
            if (Volatile.Read(ref _fGeneration) != gen)
            {
                return;
            }

            Win32.SendScanCodeUp(0x46);
            if (Volatile.Read(ref _fGeneration) == gen)
            {
                Interlocked.Exchange(ref _fUpAtMs, 0);
            }
        });

        return true;
    }

    /// <summary>停循环时把还按着的 F 松开，别把键留在按下状态。</summary>
    private void ReleaseF()
    {
        Interlocked.Increment(ref _fGeneration);
        if (Interlocked.Read(ref _fUpAtMs) == 0)
        {
            return;
        }

        Win32.SendScanCodeUp(0x46);
        Interlocked.Exchange(ref _fUpAtMs, 0);
    }

    private void LogOnce(string key, string message, int intervalMs = 5000)
    {
        var now = _clock.NowMs;

        if (_lastLog.TryGetValue(key, out var last) && now - last < intervalMs)
        {
            return;
        }

        _lastLog[key] = now;
        Log.Info(message);

        if (_lastLog.Count > 200)
        {
            _lastLog.Clear();
        }
    }
}

