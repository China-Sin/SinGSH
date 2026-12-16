namespace SinGSH.Core;

public sealed class Bar
{
    public Bar(BarKind kind, string skillKey, double totalSeconds, long startMs)
    {
        Kind = kind;
        SkillKey = skillKey;
        TotalSeconds = totalSeconds;
        StartMs = startMs;
    }

    public BarKind Kind { get; }
    public string SkillKey { get; }
    public double TotalSeconds { get; }
    public long StartMs { get; set; }

    public double RemainingSeconds(long nowMs) => Math.Max(0, TotalSeconds - (nowMs - StartMs) / 1000.0);

    public double Fraction(long nowMs)
        => TotalSeconds <= 0 ? 0 : Math.Clamp(RemainingSeconds(nowMs) / TotalSeconds, 0d, 1d);

    public bool Expired(long nowMs) => nowMs - StartMs >= TotalSeconds * 1000;
}

public sealed record BarView(BarKind Kind, string SkillKey, double TotalSeconds, double RemainingSeconds, double Fraction);

public sealed record SlotView(int Slot, string Character, bool HasConfig, bool IsCurrent, IReadOnlyList<BarView> Bars, string? Warning);

/// <summary>
/// 计时核心：槽位 → 角色 → 技能数值，产出红(CD)/蓝(持续时间)两条倒计时。
/// 全部时间戳由调用方传入（单调毫秒），因此可以离线喂事件做断言。
/// 按键只负责「起表」，E 图标的相位变化负责回答「这次施放到底有没有发生」，见 NoteIcon。
/// </summary>
public sealed class TimingEngine
{
    private const long WarningMs = 2500;

    private sealed class SlotState
    {
        public List<Bar> Bars { get; } = new();
        public string? Warning { get; set; }
        public long WarningUntilMs { get; set; }
    }

    /// <summary>一次「按键已起表、还没被图标证实」的挂单。</summary>
    private sealed record PendingCast(int Slot, string SkillKey, long PressMs, long UntilMs);

    /// <summary>一次「按了 E 但段数签名还没变」的挂单 —— 可能是真施放的前摇，也可能只是起飞或落地。</summary>
    private sealed record PendingStage(
        int Slot, string SkillKey, long PressMs, long UntilMs,
        int SigAtPress, int CyanAtPress, double GlowAtPress, double SimAtPress, PressKind Kind);

    /// <summary>
    /// 内置角色策略表：E 是充能/段数型（图标不显示冷却数字，只把剩余段数画成顶部菱形），
    /// 而且空中点按 E 是位移（起飞 / 落地），不消耗战技冷却。
    /// 对这类角色，「按了 E」这个事实本身不足以起表 —— 必须看到段数签名真的变了。
    /// </summary>
    private static readonly HashSet<string> ChargeStageCharacters = new(StringComparer.Ordinal) { "薇斯纳" };

    public static bool IsChargeStage(string character) => ChargeStageCharacters.Contains(character);

    private readonly Dictionary<int, SlotState> _states = new();
    private readonly Dictionary<string, double> _measuredCd = new();

    /// <summary>
    /// 已经**亲眼见过**冷却数字的角色。图标只能证明「有」：看到数字出现=在冷却，看到数字消失=冷却结束，
    /// 这两条都成立；但「没看到数字」不能反推「没放出来」—— 充能/段数型技能（薇斯纳那类）整场都不显示数字，
    /// 只把剩余段数画成图标顶部几颗菱形。所以撤销只对已经被证明会显示数字的角色开放。
    /// </summary>
    private readonly HashSet<string> _numberProven = new();

    private IconPhase _iconPhase = IconPhase.Unknown;
    private IconPhase _iconCandidate = IconPhase.Unknown;
    private int _iconStreak;
    private long _iconHoldUntilMs;
    private IconHealth _iconHealth = IconHealth.Disabled;

    /// <summary>撤销要求整条确认窗口都干净，所以记下最近一次不健康读数的时刻。</summary>
    private long _lastUnhealthyMs = long.MinValue / 2;
    private int _readyStreak;

    private int _chargeSig;
    private bool _chargeSigKnown;

    /// <summary>
    /// 青菱颗数的基线 + 连续帧确认。签名是 6 bit，黄/灰那两位在**没有菱形**时读的是透过半透明槽位的背景色，
    /// 飞过一片亮草地就会 0B→33 这样抖一下（真机截图实证），所以只有**青菱数量**变化才算段数真的变了。
    /// </summary>
    private int _chargeCyan;
    private int _cyanCandidate;
    private int _cyanStreak;

    /// <summary>完整签名（左中右各 2 bit）的候选值与连续帧数：判据用它，颗数只写日志。</summary>
    private int _sigCandidate;
    private int _sigStreak;

    /// <summary>
    /// 图标中央亮度 / 外环亮度（最近一帧健康读数）。施放时图标自己会亮起来，中央明显亮过外环，
    /// 而就绪和起飞时两者接近 —— 用户 2026-10-18 提的「图标中间的亮色调」就是这个。
    /// 取比值而不是绝对值：背景（天空/草地/水面）同时压着中央和外环，比值把它约掉了。
    /// </summary>
    private double _numMean;
    private double _ringMean;

    /// <summary>最近一帧跟"施放模板"的相似度；-1 = 还没学过模板，判据退回"按键即起表"。</summary>
    private double _similarity = -1;
    private PendingStage? _pendingStage;
    private PendingCast? _pending;

    public TimingEngine(RootConfig config)
    {
        Config = config;
        ActiveSlot = config.Settings.InitialSlot;
    }

    public RootConfig Config { get; private set; }
    public int ActiveSlot { get; private set; }
    /// <summary>图标相位，外部只读（日志与画面角标用）。</summary>
    public IconPhase Phase => _iconPhase;

    public IconHealth Health => _iconHealth;

    /// <summary>
    /// 换一份配置（改队伍 / 改数值 / 改显示设置都会走这里）。
    /// **队伍的成员变了，条不能跟着号位留**：条是按号位存的，1 号位从芭芭拉换成钟离时，
    /// 那条 32 秒的红色会原样挂在钟离名下（用户看到的是"钟离 CD 32 秒"）。
    /// 所以这里按**角色名**对一遍：同一个人还在就留，换了号位就搬，离队就丢；
    /// 只改数值/显示设置（队伍没变）时一条都不动。
    /// </summary>
    public void Reload(RootConfig config)
    {
        var previous = Config;
        Config = config;

        if (!ReferenceEquals(previous, config))
        {
            ReconcileBars(previous, config);
        }
    }

    /// <summary>把上一份配置里的条按角色名对齐到新配置：同人留、换位搬、离队丢。</summary>
    private void ReconcileBars(RootConfig previous, RootConfig next)
    {
        // 新队伍里每个角色在哪个号位。重名（理论上不该出现）只认第一个。
        var newSlotOf = new Dictionary<string, int>(StringComparer.Ordinal);
        var slotCount = Math.Max(next.Slots.Count, next.Team.Count);

        for (var slot = 1; slot <= slotCount; slot++)
        {
            var name = NameAt(next, slot);

            if (name.Length > 0)
            {
                newSlotOf.TryAdd(name, slot);
            }
        }

        var kept = new Dictionary<int, SlotState>();
        var moved = new List<(SlotState State, int To)>();

        foreach (var (slot, state) in _states)
        {
            var oldName = NameAt(previous, slot);
            var newName = NameAt(next, slot);

            // 同一个人还在原来号位：留着。技能路由从 E 改成 Q 时旧条说的是另一个技能，丢掉。
            if (oldName.Length > 0 && oldName == newName)
            {
                if (previous.SkillOf(oldName) == next.SkillOf(newName))
                {
                    kept[slot] = state;
                }

                continue;
            }

            // 人还在队里、只是换了号位：冷却该跟着角色走，把条搬过去。
            if (oldName.Length > 0 && newSlotOf.TryGetValue(oldName, out var to))
            {
                moved.Add((state, to));
            }

            // 否则这个人已经离队：这条不再有意义，直接丢掉。
        }

        _states.Clear();

        foreach (var (slot, state) in kept)
        {
            _states[slot] = state;
        }

        foreach (var (state, to) in moved)
        {
            if (_states.TryGetValue(to, out var existing))
            {
                existing.Bars.AddRange(state.Bars);
            }
            else
            {
                _states[to] = state;
            }
        }

        // 还没结算的按键挂单同理：只在“同一个人还在原来号位”时保留。
        if (_pending is { } pending && !SameCharacter(previous, next, pending.Slot))
        {
            _pending = null;
        }

        if (_pendingStage is { } stage && !SameCharacter(previous, next, stage.Slot))
        {
            _pendingStage = null;
        }

        // 当前号位的人换了：图标相位/段数基线属于原来那个人的图标，必须作废重学，
        // 否则新角色的第一按会拿旧角色的菱形基线去判。
        if (!SameCharacter(previous, next, ActiveSlot))
        {
            _iconPhase = IconPhase.Unknown;
            _iconCandidate = IconPhase.Unknown;
            _iconStreak = 0;
            _chargeSigKnown = false;
            _chargeCyan = 0;
            _cyanCandidate = 0;
            _cyanStreak = 0;
            _iconHoldUntilMs = long.MinValue / 2;
        }
    }

    /// <summary>某个号位上的角色显示名；配置没建 Slots 时从 Team 推（测试会这么造）。</summary>
    private static string NameAt(RootConfig config, int slot)
        => config.FindSlot(slot)?.Character
           ?? (slot >= 1 && slot <= config.Team.Count
               ? CharacterNames.Display(CharacterNames.Resolve(config.Team[slot - 1]))
               : "");

    private static bool SameCharacter(RootConfig a, RootConfig b, int slot)
    {
        var left = NameAt(a, slot);
        var right = NameAt(b, slot);
        return left.Length > 0 && left == right;
    }

    /// <summary>
    /// 切到某个号位。**返回这一下顺带结算出来的图标事件**（目前只有"段数挂单"这一种）。
    ///
    /// 为什么必须在切之前结算：采样器盯的是**当前号位**的 E 图标，切过去之后青菱读到的就是新角色的，
    /// 旧号位那一按到底算不算施放再也判不了。用户 2026-10-18 报的「飞行 E 下落后切换角色 100% 触发 CD」
    /// 就是漏了这一步：挂单一直等到确认窗到期，那时 ActiveSlot 已经变了，只能退回"按键即起表"。
    /// </summary>
    public IReadOnlyList<IconEvent> SetActiveSlot(int slot, long nowMs)
    {
        var events = new List<IconEvent>();

        if (_pendingStage is { } pending && pending.Slot != slot)
        {
            _pendingStage = null;
            events.Add(SettleStage(pending, nowMs, $"切到 {slot} 号位"));
        }

        if (slot != ActiveSlot)
        {
            // 段数基线属于「刚才那个人」的图标：切走再切回来，巡风状态早变了（菱形可能已经清空），
            // 拿旧颗数当基线就会把"起飞（0 → 2）"判成"没变多"。作废它，切回来之后重新学两帧。
            // 学满之前按 E 会走"没有基线 ⇒ 按键即起表"那条安全兜底，宁可多显示也不吞按键。
            _chargeSigKnown = false;
            _chargeCyan = 0;
            _cyanCandidate = 0;
            _cyanStreak = 0;
        }

        ActiveSlot = slot;
        ExpireAll(nowMs);

        // 换人时图标本身在淡入淡出，新号位显示的是它自己的冷却状态，跟刚才那次按键无关，
        // 所以先把相位作废，静默一段时间再重新学基线。
        _iconPhase = IconPhase.Unknown;
        _iconCandidate = IconPhase.Unknown;
        _iconStreak = 0;
        _iconHoldUntilMs = nowMs + Math.Max(0, Config.Settings.IconSwitchHoldMs);

        return events;
    }

    /// <summary>
    /// 清空所有号位当前显示的红/蓝条，并丢掉还没结算的按键挂单（「重置计数」）。
    /// 只动画面状态：数值表、实测冷却、段数基线都不碰。返回清掉的条数。
    /// </summary>
    public int ClearAllBars()
    {
        var removed = 0;

        foreach (var state in _states.Values)
        {
            removed += state.Bars.Count;
            state.Bars.Clear();
        }

        _pending = null;
        _pendingStage = null;
        return removed;
    }

    public CastResult Cast(string skillKey, PressKind kind, long startMs, int? slotOverride = null, long downMs = -1)
    {
        var slot = slotOverride ?? ActiveSlot;
        var now = startMs;
        var state = GetState(slot);
        var slotConfig = Config.FindSlot(slot);
        var character = slotConfig?.Character ?? $"槽{slot}";

        if (slotConfig is null)
        {
            Warn(state, now, $"槽{slot} 未配置角色");
            return new CastResult(CastOutcome.UnknownSlot, slot, character, skillKey, kind, now,
                $"settings 里没有 slot={slot} 的角色");
        }

        var entry = slotConfig.Find(skillKey);
        var variant = entry?.Resolve(kind);

        if (variant is null || !variant.HasAny)
        {
            // 未识别/空号位不弹「无数据」警告，做到只生效已经识别的角色
            if (!string.IsNullOrWhiteSpace(slotConfig.Character))
            {
                Warn(state, now, $"{character} {skillKey} 无数据");
            }

            return new CastResult(CastOutcome.NoData, slot, character, skillKey, kind, now,
                entry is null ? $"没有技能键 {skillKey}" : $"{skillKey}/{kind} 的 cd 与 dur 都是空");
        }

        // 采样器盯的是 E 图标，读到的数字只属于元素战技。这一按记的是 Q，图标链路上的每一条判据
        // （图标就绪、图标仍冷却、段数签名、校准挂单）说的都是别人的事，全部不参与 —— 见各处 burst。
        var burst = skillKey == "Q";

        var existing = state.Bars.FindAll(b => b.SkillKey == skillKey);
        var cdBar = existing.Find(b => b.Kind == BarKind.Cooldown);
        var cdRunning = cdBar != null && !cdBar.Expired(now);

        if (!burst && cdRunning && IconIsReady(slot))
        {
            // 表说还在冷却，图标上的数字已经没了：图标是游戏自己画的，信它。红条直接归零，
            // 这一按按新周期重开。真实长度由 Cooling→Ready 那条边沿去校正，这里不校正，免得测偏长。
            state.Bars.RemoveAll(b => b.Kind == BarKind.Cooldown && b.SkillKey == skillKey);
            existing = state.Bars.FindAll(b => b.SkillKey == skillKey);
            cdRunning = false;
        }

        if (cdRunning)
        {
            // 冷却没走完就再按，是「同一次施放的延续」（迪希雅领域内二次 E、钟离续盾这类），
            // 游戏里本来也放不出新的一次，所以绝不重置红条和蓝条。
            _pending = null;
            return new CastResult(CastOutcome.SuppressedByCooldown, slot, character, skillKey, kind, now,
                $"{skillKey} 冷却还剩 {cdBar!.RemainingSeconds(now):0.0}s，第二次按键不重置");
        }

        if (!burst && IconIsCooling(slot))
        {
            // 表里没有冷却条了，但图标还亮着冷却数字：说明表值偏短，这一按在游戏里根本放不出来。
            // 这条判据取代了「写死多少毫秒内再按不算」—— 依据是画面上的事实，不是时间窗。
            _pending = null;
            return new CastResult(CastOutcome.SuppressedByIcon, slot, character, skillKey, kind, now,
                $"{skillKey} 图标仍显示冷却数字，这一按放不出来，不重置");
        }

        // 充能/段数型角色：按了 E 不等于放了 E —— 空中点按是起飞或落地，根本不消耗冷却。
        // 这类角色必须先看到「青·青·灰」才起表；没看到就不算放。
        if (!burst
            && Config.Settings.ChargeDetect
            && IsChargeStage(character)
            && slot == ActiveSlot)
        {
            if (!_chargeSigKnown || _iconHealth != IconHealth.Ok)
            {
                // 按键瞬间就看不见图标（采样没开/窗口没找到/刚切人没基线）：没有菱形就是没放。
                // 绝不退回"按键即起表"——那会在采样坏掉时凭空起一条 CD（2026-10-19 用户定案）。
                _pending = null;
                return new CastResult(CastOutcome.ChargeUnseen, slot, character, skillKey, kind, now,
                    $"段数判定看不到图标（采样={_iconHealth}，基线={(_chargeSigKnown ? "有" : "无")}）"
                    + " ⇒ 没看到菱形，不计 CD");
            }

            _pending = null;

            // 按下瞬间的基线必须和判据用**同一个口径**（都含候选帧）。
            // 只取"已稳定确认"的 _chargeCyan 会滞后一帧：图标上明明已经是 2 颗、这里却记成 0 颗，
            // 之后随便一个候选帧就能伪造出"0 → 2 颗 = 真施放"。
            // 用户 2026-10-18 的日志 08:26:35 就是这么误起表的（`签名 05 → 05` 却判 0 → 2 颗）。
            var pressCyan = Math.Max(_chargeCyan, _cyanCandidate);

            // 连续帧计数从按下这一刻重新累计：否则"按下前就稳定了很久"会让第一帧立刻满足两帧条件，
            // 挂单还没等到画面变化就被结算掉（测试 `Stage_Changed_Starts_Bars` 抓到的就是这个）。
            _sigCandidate = _chargeSig;
            _sigStreak = 0;

            _pendingStage = new PendingStage(slot, skillKey, now,
                now + Math.Max(200, Config.Settings.IconChargeConfirmMs), _chargeSig, pressCyan,
                _ringMean > 1 ? _numMean / _ringMean : 0, _similarity, kind);

            return new CastResult(CastOutcome.AwaitingStage, slot, character, skillKey, kind, now,
                $"先不起表，等段数签名变化确认（{Config.Settings.IconChargeConfirmMs}ms 内没变 = 只是起飞或落地）");
        }

        if (existing.Count > 0)
        {
            var oldest = existing.Min(b => b.StartMs);
            if (now - oldest < Config.Settings.RearmGuardMs)
            {
                return new CastResult(CastOutcome.SuppressedByGuard, slot, character, skillKey, kind, now,
                    $"距上次 {skillKey} 施放仅 {(now - oldest)}ms，小于防抖 {Config.Settings.RearmGuardMs}ms，不重置");
            }
        }

        state.Bars.RemoveAll(b => b.SkillKey == skillKey);

        // 点按要加前摇（见 CooldownWindup）；下面若被实测值顶掉就不再加，因为实测本来就含前摇。
        // Q 两个都不加：前摇没实测过，双风共鸣缩的是元素战技冷却、跟元素爆发无关。
        double? cd = CooldownWindup.For(variant, kind, burst ? 1.0 : ResonanceFactor(), windup: !burst);
        var tuned = false;

        if (Config.Settings.IconAutoTune && _measuredCd.TryGetValue(MeasureKey(character, skillKey), out var measured))
        {
            cd = measured;
            tuned = true;
        }

        // 红条一律从**现在**（松手/确认那一刻）起算 —— 这跟游戏里"技能放完才进 CD"一致
        // （水主 E 最典型：按住期间 CD 不走，松手才开始）。另给红条锚点会算早。
        // 蓝条是否从按下算，由该档自己的 durFrom 决定（DurAnchor）。
        var started = StartBars(state, skillKey, cd, variant.Dur, now, DurAnchor(variant, downMs, now));

        if (!burst && slot == ActiveSlot && Config.Settings.IconCalibration && started.Count > 0)
        {
            _pending = new PendingCast(slot, skillKey, now, now + Math.Max(120, Config.Settings.IconConfirmWindowMs));
        }

        var detail = started.Count == 0 ? "cd 与 dur 都是 0，只记一次施放" : string.Join(" / ", started);

        // 每次施放都标出来：用户看到红条比 BWIKI 表值短，第一反应是"表错了"，得当场告诉他为什么
        if (!burst && ResonanceFactor() != 1.0 && cd.HasValue)
        {
            detail += "（双风共鸣：元素战技冷却 −5%）";
        }

        if (tuned && variant.Cd.HasValue)
        {
            detail += $"（红条用实测值，表值 {variant.Cd.Value:0.##}s）";
        }

        // 段数型角色本该先挂单等确认；走到这儿说明那条路被跳过了，把原因写进结果里，
        // 免得下次又靠猜（2026-10-18：连着几轮都在猜"是菱形没读到还是采样坏了"）。
        if (IsChargeStage(character) && kind != PressKind.Hold)
        {
            detail += $"（段数判定没介入：采样={_iconHealth}，基线={(_chargeSigKnown ? "有" : "无")}，"
                      + $"开关={(Config.Settings.ChargeDetect ? "开" : "关")}，"
                      + $"号位={(slot == ActiveSlot ? "当前" : $"非当前({ActiveSlot})")}）";
        }

        return new CastResult(CastOutcome.Started, slot, character, skillKey, kind, now, detail);
    }

    /// <summary>这支队伍当前这帧的双风共鸣倍率（≥2 个风才不是 1.0）。</summary>
    private double ResonanceFactor() => Resonance.CooldownFactor(Config.Team, Config.Settings.TravelerElement,
        Config.Settings.CustomCharacterElements);

    /// <summary>
    /// 只按共鸣缩、不加前摇的那份冷却 —— 给「没收到按键、由图标反推起表」和「段数变化才起表」这两条路用。
    /// 那两条路起表的时刻游戏 CD 已经在走，再加前摇就是凭空多等；但共鸣缩的是冷却本身，该缩还得缩。
    /// </summary>
    /// <summary>
    /// 表里的冷却 + 共鸣缩放 + **前摇 0.3 秒**。
    ///
    /// 前摇这一项**所有路径一律加**（用户 2026-10-18 定：「计时永远在最后 +0.3，不考虑菱形」）：
    /// 之前这条路径不加，理由是"等菱形已经补偿过了"，结果红条总长比游戏少一截，
    /// 而且要和"起算时刻"配套才成立 —— 太绕。统一 +0.3 之后，两条路径的算法一样，容易核对。
    /// </summary>
    private double? TableCd(SkillVariant? variant)
    {
        var raw = variant?.Cd;

        return raw is null || raw.Value <= 0
            ? raw
            : raw.Value * ResonanceFactor() + CooldownWindup.Seconds;
    }

    /// <summary>
    /// 喂一帧 E 图标读数，返回这一帧引起的动作（可能多条），调用方只管写日志/画提示。
    /// 相位判定与撤销策略全在这里，采样器只负责回答「图标中央有没有那串白数字」。
    /// </summary>
    public IReadOnlyList<IconEvent> NoteIcon(long nowMs, IconReading reading)
    {
        var s = Config.Settings;
        var events = new List<IconEvent>();

        // 当前号位记的是 Q：这帧图标是 E 的冷却数字，拿它去否证/确认/反推 Q 全是错的，
        // 整条图标链路直接不进（相位保持 Unknown，Cast 里的图标判据也读不到东西）。
        if (Config.SkillOfSlot(ActiveSlot) == "Q")
        {
            _iconHealth = IconHealth.Disabled;
            _iconPhase = IconPhase.Unknown;
            _iconCandidate = IconPhase.Unknown;
            _iconStreak = 0;
            _readyStreak = 0;
            _lastUnhealthyMs = nowMs;

            // 校准挂单也是 E 那条链路上的东西：切到 Q 号位就当场作废，留着它到切回来那一刻，
            // 下面那道过期判定会拿一次很久以前的按键去撤现在的红条。
            _pending = null;
            _pendingStage = null;
            return events;
        }

        // 健康度是两件功能共用的前提：冷却数字校准、段数判定，任一开着就如实记
        _iconHealth = s.IconCalibration || s.ChargeDetect ? reading.Health : IconHealth.Disabled;

        // 施放时图标自己会亮起来：中央明显亮过外环。这两个数只在对得上健康时才更新，
        // 不健康时保留上一次的，免得一瞬间的黑帧把亮度比拉到 0。
        if (_iconHealth == IconHealth.Ok)
        {
            _numMean = reading.NumMean;
            _ringMean = reading.RingMean;
            _similarity = reading.Similarity;
        }

        if (_iconHealth != IconHealth.Ok)
        {
            _lastUnhealthyMs = nowMs;
            _readyStreak = 0;
        }
        else if (reading.Phase == IconPhase.Ready)
        {
            _readyStreak++;
        }
        else
        {
            _readyStreak = 0;
        }

        if (_pending != null && nowMs >= _pending.UntilMs)
        {
            var pending = _pending;
            _pending = null;

            // 撤销是这套校准里唯一「用图标的沉默去否定按键」的动作，条件一律往严里配：
            // ① 这个角色已经被证明会在图标上显示冷却数字（没数字不等于没施放，见 _numberProven）；
            // ② 挂单属于当前号位（切走之后图标说的是别人的事）；
            // ③ 整条确认窗口每一帧都是健康读数（中途出现 HudHidden/BlackFrame 说明画面根本不在图标上）；
            // ④ 连续健康就绪帧数够多（单帧噪声不算证据）。
            // 任一不满足就保留按键 + 表的结果 —— 宁可留一条偏的条，也不能把好端端的施放撤没。
            var wholeWindowClean = nowMs - _lastUnhealthyMs >= pending.UntilMs - pending.PressMs;
            var steadyReady = _readyStreak >= Math.Max(4, s.IconSettleSamples * 2);

            if (_iconHealth == IconHealth.Ok
                && _iconPhase == IconPhase.Ready
                && _numberProven.Contains(NameOf(pending.Slot))
                && pending.Slot == ActiveSlot
                && wholeWindowClean
                && steadyReady)
            {
                var state = GetState(pending.Slot);

                // 只撤红条。持续时间游戏里根本不显示，图标无从否证，删掉它就是纯丢信息。
                var removed = state.Bars.RemoveAll(b => b.Kind == BarKind.Cooldown && b.SkillKey == pending.SkillKey && b.StartMs == pending.PressMs);

                if (removed > 0)
                {
                    events.Add(new IconEvent(
                        IconEventType.Cancelled,
                        pending.Slot,
                        NameOf(pending.Slot),
                        $"按键后 {pending.UntilMs - pending.PressMs}ms 内 E 图标没进冷却 => 这一按没放出来（打断/空中/对话），已撤掉红条"));
                }
            }
        }

        // 段数判定与冷却数字判定是两件独立的事：前者只管充能/段数型角色，
        // 且必须在下面那道 iconCalibration 闸门之前跑（关掉数字校准时段数判定还要能用）。
        events.AddRange(NoteStage(nowMs, reading, s));

        if (!s.IconCalibration || _iconHealth != IconHealth.Ok)
        {
            _iconPhase = IconPhase.Unknown;
            _iconCandidate = IconPhase.Unknown;
            _iconStreak = 0;
            return events;
        }

        if (nowMs < _iconHoldUntilMs)
        {
            _iconCandidate = IconPhase.Unknown;
            _iconStreak = 0;
            _readyStreak = 0;
            _lastUnhealthyMs = nowMs;
            return events;
        }

        if (reading.Phase != _iconCandidate)
        {
            _iconCandidate = reading.Phase;
            _iconStreak = 1;
        }
        else
        {
            _iconStreak++;
        }

        if (_iconStreak < Math.Max(1, s.IconSettleSamples) || _iconCandidate == _iconPhase)
        {
            return events;
        }

        var from = _iconPhase;
        _iconPhase = _iconCandidate;

        // 这一帧亲眼看到图标上有冷却数字 —— 这个角色的图标是会说谎以外的实话的，从此才允许用「沉默」做撤销
        if (_iconPhase == IconPhase.Cooling)
        {
            _numberProven.Add(NameOf(ActiveSlot));
        }

        // Unknown → 有相位：只是学到当前号位的基线，不代表刚刚发生了什么，不出动作
        if (from == IconPhase.Unknown)
        {
            return events;
        }

        if (_iconPhase == IconPhase.Cooling)
        {
            events.AddRange(OnIconEnteredCooling(nowMs));
        }
        else
        {
            events.AddRange(OnIconReturnedReady(nowMs));
        }

        return events;
    }

    private IEnumerable<IconEvent> OnIconEnteredCooling(long nowMs)
    {
        var events = new List<IconEvent>();
        var pending = _pending;

        if (pending != null && pending.Slot == ActiveSlot)
        {
            _pending = null;
            events.Add(new IconEvent(IconEventType.Confirmed, pending.Slot, NameOf(pending.Slot),
                $"按键后 {nowMs - pending.PressMs}ms 图标进入冷却 => 施放确认"));
            return events;
        }

        // 挂单还在但属于别的号位（刚切人），或者压根没挂单
        if (pending != null)
        {
            return events;
        }

        // 没收到按键但图标进了冷却：钩子漏了，或者施放发生在别的窗口焦点下。按表补一条，
        // 等 Cooling→Ready 的边沿再把它校正准。
        var state = GetState(ActiveSlot);
        if (state.Bars.Any(b => b.Kind == BarKind.Cooldown && !b.Expired(nowMs)))
        {
            return events;
        }

        var slotConfig = Config.FindSlot(ActiveSlot);
        var variant = slotConfig?.Find("E")?.Resolve(PressKind.Tap);

        if (slotConfig is null || variant is null)
        {
            return events;
        }

        var cd = _measuredCd.TryGetValue(MeasureKey(slotConfig.Character, "E"), out var measured) ? measured : TableCd(variant);
        var started = StartBars(state, "E", cd, null, nowMs);

        if (started.Count > 0)
        {
            events.Add(new IconEvent(IconEventType.CastDetected, ActiveSlot, slotConfig.Character,
                $"没收到按键但图标进了冷却，按表补 {started[0]}（这一按钩子没收到）"));
        }

        return events;
    }

    private IEnumerable<IconEvent> OnIconReturnedReady(long nowMs)
    {
        var events = new List<IconEvent>();
        var s = Config.Settings;
        var character = NameOf(ActiveSlot);

        // 冷却极短时，挂单还没来得及结算图标就回到就绪了：算确认，不算撤销
        if (_pending != null && _pending.Slot == ActiveSlot)
        {
            events.Add(new IconEvent(IconEventType.Confirmed, _pending.Slot, character, "图标进过冷却又回到就绪 => 施放确认（极短冷却）"));
            _pending = null;
        }

        var state = GetState(ActiveSlot);

        foreach (var bar in state.Bars.Where(b => b.Kind == BarKind.Cooldown).ToList())
        {
            state.Bars.Remove(bar);

            var measured = Math.Round((nowMs - bar.StartMs) / 1000.0, 2);
            var diff = measured - bar.TotalSeconds;

            events.Add(new IconEvent(IconEventType.CdEnded, ActiveSlot, character,
                $"{bar.SkillKey} 图标回到就绪，红条归零：实测 {measured:0.0}s / 红条值 {bar.TotalSeconds:0.##}s（差 {diff:+0.0;-0.0}）"));

            if (s.IconAutoTune && Math.Abs(diff) > s.IconCdTolerance && measured > 0.2)
            {
                // 只肯在表值附近校正。差出一倍以上的「实测」多半不是冷却长度，而是画面被别的东西
                // 冒充了图标（开大动画、白闪、弹窗），拿它覆盖表值会把这条技能的冷却彻底改坏。
                if (measured < bar.TotalSeconds * 0.5 || measured > bar.TotalSeconds * 1.5)
                {
                    events.Add(new IconEvent(IconEventType.TableCorrected, ActiveSlot, character,
                        $"{bar.SkillKey} 实测 {measured:0.0}s 与红条值 {bar.TotalSeconds:0.##}s 差得太远，判定为误读，不改表"));
                }
                else
                {
                    _measuredCd[MeasureKey(character, bar.SkillKey)] = measured;
                    events.Add(new IconEvent(IconEventType.TableCorrected, ActiveSlot, character,
                        $"{bar.SkillKey} 之后改用实测 {measured:0.0}s"));
                }
            }
        }

        return events;
    }

    /// <summary>
    /// 充能/段数型角色的「这一按到底算不算施放」判定：**只在看到「青·青·灰」时起表**。
    /// 到期还没看到、HUD 被对话/菜单收走、切人时没看到 —— 一律不算放，绝不拿「读不到」当起表理由。
    /// </summary>
    private IEnumerable<IconEvent> NoteStage(long nowMs, IconReading reading, Settings s)
    {
        var events = new List<IconEvent>();

        if (!s.ChargeDetect)
        {
            _pendingStage = null;
            return events;
        }

        var healthy = reading.Health == IconHealth.Ok;

        if (healthy)
        {
            var cyan = reading.CyanCharges;
            var wasCyan = _chargeCyan;

            if (!_chargeSigKnown)
            {
                _chargeSig = reading.ChargeSig;
                _chargeCyan = cyan;
                _cyanCandidate = cyan;
                _cyanStreak = 1;
                _chargeSigKnown = true;
            }
            else
            {
                _chargeSig = reading.ChargeSig;

                // 签名（左中右各 2 bit）连续两帧一致 ⇒ 画面稳住了，可以判。
                // 用签名而不是"青菱颗数"：颗数只说得出"有几颗青"，说不出第三颗到底是灰还是背景。
                if (reading.ChargeSig == _sigCandidate)
                {
                    _sigStreak++;
                }
                else
                {
                    _sigCandidate = reading.ChargeSig;
                    _sigStreak = 1;
                }

                if (cyan == _chargeCyan)
                {
                    _cyanCandidate = cyan;
                    _cyanStreak = 0;
                }
                else if (cyan != _cyanCandidate)
                {
                    _cyanCandidate = cyan;
                    _cyanStreak = 1;
                }
                else if (++_cyanStreak >= Math.Max(2, s.IconSettleSamples))
                {
                    _chargeCyan = cyan;
                    _cyanStreak = 0;
                }
            }

            // 只在**三颗菱形同时对成「青·青·灰」**时当场结算（用户 2026-10-18：「严格限制三个菱形的颜色
            // 同时出现才会计时」）。0.7.54 的日志把三种读数分得很清楚：
            //   真施放 → [青·青·灰]；落地 → [无·无·无]；
            //   误报两种 → [青·青·无]（第三颗没读到）、[青·青·青]（第三颗被背景染青）。
            // 所以"够 2 颗青"不够，必须是 0x35 那一种。
            //
            // 另外：**别用"签名稳定两帧"当结算条件**（0.7.52 这么写过，全线漏报）——
            // 菱形要按键后 300~500ms 才画出来，而两帧只要 60ms，挂单会在菱形出现前就被结掉。
            if (_pendingStage is { } burst && burst.Slot == ActiveSlot
                && !IsFullCastSignature(burst.SigAtPress)
                && IsFullCastSignature(reading.ChargeSig))
            {
                _pendingStage = null;
                events.Add(SettleStage(burst, nowMs,
                    $"三颗对上了 [{SlotsText(reading.ChargeSig)}]（按键后 {(nowMs - burst.PressMs) / 1000.0:0.00}s）"));
            }
        }

        // HUD 被对话 / 菜单 / 过场收走：后面不可能再看到菱形，立刻按「没看到 = 没放」结掉。
        // 不等确认窗，也不走「读不到 ⇒ 起表」的兜底 —— 那会在飞行落地后开对话时凭空起一条 CD
        // （2026-10-19 日志 05:25:48 按键 → 05:25:48.559 HudHidden → 05:25:49.020 起表 17.4/15）。
        if (_pendingStage is { } hidden && hidden.Slot == ActiveSlot
            && reading.Health == IconHealth.HudHidden)
        {
            _pendingStage = null;
            events.Add(new IconEvent(IconEventType.StageUnchanged, hidden.Slot, NameOf(hidden.Slot),
                "HUD 被对话/菜单收走，没看到「青·青·灰」⇒ 这一按不计 CD"));
        }

        if (_pendingStage != null && nowMs >= _pendingStage.UntilMs)
        {
            var ps = _pendingStage;
            _pendingStage = null;

            // 到期还没看到菱形就是没放。不再拿「读不到」当起表理由 ——
            // 那会把采样异常 / 画面被挡变成一条凭空的 CD。
            events.Add(healthy
                ? SettleStage(ps, nowMs, "确认窗到期")
                : new IconEvent(IconEventType.StageUnchanged, ps.Slot, NameOf(ps.Slot),
                    $"确认窗到期时读不到段数（{reading.Health}），没看到菱形 ⇒ 这一按不计 CD"));
        }

        return events;
    }

    /// <summary>
    /// 把一次「按了 E、但还不知道算不算施放」的挂单结掉。
    ///
    /// 判据只有一条：**青菱颗数变多才算真施放**。依据是用户 2026-10-18 的三张截图 ——
    /// 就绪时一颗菱形都没有、起飞那一刻也没有，只有真按出技能后才在图标顶部出现「青、青、灰」；
    /// 而飞行中按 E 是**落地**（用户 2026-10-18 确认）：菱形全部消失、图标回到初始形态，颗数只会**变少**。
    /// 早先判的是"颗数变了"，于是落地（2→0）也被当成施放 —— 那就是"飞行 E 落地偶尔出现 CD"的来源。
    ///
    /// 注意：这里的判据完全不看背景色。技能图标的底色是**透明的**，读到的只是身后的天空/草地/水面，
    /// 所以只有"青=有段 / 黄=某种满段 / 灰=已用"这三类**不透明菱形本身**的颜色可信，
    /// 没有菱形时槽位中心是背景，那一律当"无"，不参与比较。
    /// </summary>
    private IconEvent SettleStage(PendingStage ps, long atMs, string why)
    {
        var sig = _chargeSig;
        var seenCyan = Math.Max(_chargeCyan, _cyanCandidate);
        var glow = _ringMean > 1 ? _numMean / _ringMean : 0;
        var sim = _similarity;

        // 判据（2026-10-18 用户定案）：**拿这一帧的图标跟"施放时"的模板比图案像不像**。
        //   就绪花纹 / 起飞剪影 / 施放高亮三种图案差异极大，逐像素相似度过四成就认。
        //   要求"按下那一刻还不太像"才排除巡风余威（那时图标一直是施放态）。
        //
        // 为什么不用菱形、也不用亮度：
        //   · 菱形：三个槽位坐标一直对不准（--dump-box 实锤偏了 0.15r），读到的大多是背景；
        //   · 亮度：真机上就绪态中央/外环就已经 1.3~1.6，和施放态重叠，分不开。
        // 两个读数现在只写进日志，供以后调参。
        // 判据（2026-10-18）：**青菱从"不到 2 颗"变成"≥2 颗"**。
        //   菱形槽位已经在同一版修准（--dump-box 实锤原来三个准星偏到圆盘外的背景上，
        //   偏了 0.15r；修正后就绪态读 [无·无·无]、施放态读 [青·青·灰] 或 [青·青·无]）。
        //   不要求第三颗灰：那颗一直在 无/灰 之间抖，拿它当必需会把真施放判成不计（0.7.50 的漏报）。
        //   要求"按下时不到 2 颗"：排除巡风余威和"2→3 颗"那种段数自己在变的情况。
        // 判据：三颗同时对成「青·青·灰」（0x35），且按下那一刻还没对上。
        var full = IsFullCastSignature(sig);
        var wasFull = IsFullCastSignature(ps.SigAtPress);
        var detail = $"现在 [{SlotsText(sig)}]、按下时 [{SlotsText(ps.SigAtPress)}]"
                     + $"（青菱 {ps.CyanAtPress} → {seenCyan} 颗；亮度 {glow:0.00}，中央 {_numMean:0} / 外环 {_ringMean:0}）";

        if (!wasFull && full)
        {
            return CommitStage(ps, atMs, $"{why}，{detail} = 真施放");
        }

        var missed = wasFull
            ? $"按下时就已经是「青·青·灰」（{detail}），不是新施放"
            : $"没等到「青·青·灰」（{detail}）";

        return new IconEvent(IconEventType.StageUnchanged, ps.Slot, NameOf(ps.Slot),
            $"{why}，{missed} => 这一按不计 CD");
    }

    /// <summary>三颗菱形同时对上才算施放：左青(01)、中青(01)、右灰(11) ⇒ 签名 0x35。</summary>
    private static bool IsFullCastSignature(int sig)
        => (sig & 3) == 1 && ((sig >> 2) & 3) == 1 && ((sig >> 4) & 3) == 3;

    /// <summary>把签名写成「左·中·右」，日志里一眼看出是哪颗不对。</summary>
    private static string SlotsText(int sig)
    {
        const string Labels = "无青黄灰";
        return string.Join("·", Enumerable.Range(0, 3).Select(i => Labels[(sig >> (i * 2)) & 3]));
    }

    private IconEvent CommitStage(PendingStage ps, long nowMs, string why)
    {
        var state = GetState(ps.Slot);
        var slotConfig = Config.FindSlot(ps.Slot);
        var variant = slotConfig?.Find(ps.SkillKey)?.Resolve(ps.Kind);

        state.Bars.RemoveAll(b => b.SkillKey == ps.SkillKey);

        double? cd = TableCd(variant);

        if (Config.Settings.IconAutoTune && slotConfig is not null
            && _measuredCd.TryGetValue(MeasureKey(slotConfig.Character, ps.SkillKey), out var measured))
        {
            cd = measured;
        }

        // 起表锚回**按下那一刻**，把"按下 → 菱形画出来"这 0.48 秒减掉。
        //
        // 用户 2026-10-18 纠正：薇斯纳的 E 是**在地上释放的战技，不是起飞动作**，
        // 那 0.48 秒只是"程序检测到菱形"的滞后，不是游戏里的动画；冷却从按下就开始走了。
        // 我之前按"起飞动画"解释过一次，是错的 —— 那解释会把这 0.48 当成必须补偿的量，
        // 实际它只是检测延迟，扣掉才对得上游戏（实测：减掉后剩 12.9，和游戏图标一致）。
        // 总长那边另加的 0.3 前摇照旧（用户定：计时永远 +0.3）。
        var started = StartBars(state, ps.SkillKey, cd, variant?.Dur, ps.PressMs);

        return new IconEvent(IconEventType.StageChanged, ps.Slot, NameOf(ps.Slot),
            $"{why} => 起表 {string.Join(" / ", started)}（按键后 {(nowMs - ps.PressMs) / 1000.0:0.00}s 确认并起算）");
    }

    /// <summary>
    /// 蓝条该锚在哪一刻：凡是标成 <c>DurFrom == "press"</c> 的那一档，都从**按下**起算。
    ///
    /// 两种情况都用得上：
    ///   · 长按 —— 按住期间就是持续输出（水主、芙宁娜那类），松手才算结束；
    ///   · 点按 —— 用户在「修改技能时间」窗里勾了「按下触发」（琳妮特 Q 这类：动画一开就进持续段，
    ///     等到松手才起算会白丢 0~0.25 秒）。
    ///
    /// 2026-10-18 修：之前这里多了一个 <c>kind == PressKind.Hold</c> 的条件，导致**点按勾了完全没效果**
    /// （保存进配置了、引擎不认）。点按的 <c>DownMs</c> 本来就是按下时刻（见 PressResolver），
    /// 所以把那个条件去掉即可，不需要额外参数。
    /// 护盾/领域（钟离、迪奥娜）仍是默认的 release，锚在松手 —— 这是每档自己的 durFrom 决定的。
    /// </summary>
    private static long DurAnchor(SkillVariant variant, long downMs, long now)
        => variant.DurFrom == "press" && downMs >= 0 ? Math.Min(downMs, now) : now;

    /// <summary>
    /// 长按进行中先把蓝条挂上（红条仍等松手再起）。只对 <c>DurFrom == "press"</c> 的角色生效（白名单，目前是水主），
    /// 其它角色按住时画面不动 —— 它们的持续时间要到松手才存在。
    /// 松手时 Cast 会按同一个锚点重建这条，所以数值不会跳。
    /// </summary>
    public void BeginHold(string skillKey, long downMs, long nowMs)
    {
        if (nowMs - downMs < Config.Settings.HoldThresholdMs)
        {
            return;
        }

        var variant = Config.FindSlot(ActiveSlot)?.Find(skillKey)?.Resolve(PressKind.Hold);

        if (variant is null || variant.DurFrom != "press" || variant.Dur is not { } dur || dur <= 0)
        {
            return;
        }

        var state = GetState(ActiveSlot);

        if (state.Bars.Exists(b => b.Kind == BarKind.Duration && b.SkillKey == skillKey))
        {
            return;
        }

        // 按住期间**只挂蓝条**（持续输出型：水主、琳妮特 Q）。
        //
        // **红条不能在这儿挂**（2026-10-18 用户实测纠正）：水主的 E 是「释放完」才进 CD，
        // 按住期间 CD 根本还没开始走，挂上一条倒计时会让他看到红条在按住时就在减少 —— 那是错的。
        // 0.7.56 曾在这里连红条一起挂（想解决"按住时没有数字"，但那个问题其实出在 Q 上，
        // Q 现在按下即结算，根本不会走到这条长按路径）。
        var from = Math.Min(downMs, nowMs);
        state.Bars.Add(new Bar(BarKind.Duration, skillKey, dur, from));
    }

    private List<string> StartBars(SlotState state, string skillKey, double? cd, double? dur, long now,
        long? durStart = null)
    {
        var started = new List<string>();

        if (cd.HasValue && cd.Value > 0)
        {
            state.Bars.Add(new Bar(BarKind.Cooldown, skillKey, cd.Value, now));
            started.Add($"红 {cd.Value:0.##}s");
        }

        if (dur.HasValue && dur.Value > 0)
        {
            var from = durStart ?? now;
            state.Bars.Add(new Bar(BarKind.Duration, skillKey, dur.Value, from));
            started.Add(from == now
                ? $"蓝 {dur.Value:0.##}s"
                : $"蓝 {dur.Value:0.##}s（从按下起算，已走 {(now - from) / 1000.0:0.0}s）");
        }

        return started;
    }

    /// <summary>实测值按「角色+技能」存，不区点按/长按：同一技能冷却通常一样，只有持续时间不同。</summary>
    private static string MeasureKey(string character, string skillKey) => $"{character}|{skillKey}";

    private string NameOf(int slot) => Config.FindSlot(slot)?.Character ?? $"槽{slot}";

    private bool IconTrusts(int slot)
        => Config.Settings.IconCalibration
           && slot == ActiveSlot
           && _iconHealth == IconHealth.Ok
           && _iconPhase != IconPhase.Unknown;

    private bool IconIsCooling(int slot) => IconTrusts(slot) && _iconPhase == IconPhase.Cooling;

    private bool IconIsReady(int slot) => IconTrusts(slot) && _iconPhase == IconPhase.Ready;

    public SlotView View(long nowMs) => ViewAt(ActiveSlot, nowMs);

    /// <summary>
    /// 全部号位一起出画面：切走的角色冷却/持续时间照样在走。
    /// 非当前号位只在「还有条」或「有提示」时才占一行，避免画面堆满空行。
    /// </summary>
    public IReadOnlyList<SlotView> ViewAll(long nowMs)
    {
        ExpireAll(nowMs);
        var now = nowMs;

        var slots = new List<int>();
        for (var i = 1; i <= Config.Settings.SwitchKeys.Count; i++)
        {
            slots.Add(i);
        }

        slots.AddRange(_states.Keys);

        var views = new List<SlotView>();
        foreach (var slot in slots.Distinct().OrderBy(s => s))
        {
            var view = ViewAt(slot, now);
            if (slot != ActiveSlot && view.Bars.Count == 0 && view.Warning is null)
            {
                continue;
            }

            views.Add(view);
        }

        return views;
    }

    private SlotView ViewAt(int slot, long now)
    {
        var state = GetState(slot);
        var slotConfig = Config.FindSlot(slot);
        var bars = state.Bars
            .Where(b => !b.Expired(now))
            .OrderBy(b => b.Kind == BarKind.Cooldown ? 0 : 1)
            .ThenBy(b => b.SkillKey)
            .Select(b => new BarView(b.Kind, b.SkillKey, b.TotalSeconds, b.RemainingSeconds(now), b.Fraction(now)))
            .ToList();

        var warning = state.WarningUntilMs >= now ? state.Warning : null;

        return new SlotView(slot, slotConfig?.Character ?? $"槽{slot}", slotConfig is not null, slot == ActiveSlot, bars, warning);
    }

    private SlotState GetState(int slot)
    {
        if (!_states.TryGetValue(slot, out var state))
        {
            state = new SlotState();
            _states[slot] = state;
        }

        return state;
    }

    private void ExpireAll(long now)
    {
        foreach (var state in _states.Values)
        {
            state.Bars.RemoveAll(b => b.Expired(now));
        }
    }

    private static void Warn(SlotState state, long nowMs, string text)
    {
        state.Warning = text;
        state.WarningUntilMs = nowMs + WarningMs;
    }
}
