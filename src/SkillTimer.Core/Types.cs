namespace SkillTimer.Core;

public enum PressKind
{
    Tap,
    Hold
}

public enum BarKind
{
    Cooldown,
    Duration
}

public enum CastOutcome
{
    Started,
    /// <summary>冷却条还在走时的重复按键：同一次施放的延续，不重置。</summary>
    SuppressedByCooldown,
    /// <summary>没有冷却条可依据时，靠 rearmGuardMs 兜住的抖动。</summary>
    SuppressedByGuard,
    /// <summary>E 图标实测还在冷却（数字还亮着），这一按游戏里放不出来。</summary>
    SuppressedByIcon,
    /// <summary>充能/段数型角色：这一按还没让段数签名变化，先挂着，可能是起飞或落地。</summary>
    AwaitingStage,
    /// <summary>充能/段数型角色：按键瞬间采样不可用或没基线，没看到菱形 ⇒ 不计 CD。</summary>
    ChargeUnseen,
    NoData,
    UnknownSlot
}

public readonly record struct RawKey(
    int Vk,
    bool IsDown,
    long Ms,
    bool Injected = false,
    bool Alt = false,
    bool Ctrl = false,
    bool Shift = false);

/// <summary>由 PressResolver 结算出的一次技能按下：StartMs 是游戏内真正开始计时的时刻。</summary>
/// <summary>
/// StartMs = 引擎该把这次施放当作发生在哪一刻（长按默认取松手）；
/// DownMs = 键真正按下的时刻 —— 「长按持续时间」这类技能要按按下起算蓝条，靠这个字段传进来。
/// </summary>
public readonly record struct ResolvedPress(int Vk, PressKind Kind, long StartMs, long ResolveMs, int RepeatCount, long DownMs = -1);

public readonly record struct CastResult(CastOutcome Outcome, int Slot, string Character, string? SkillKey, PressKind Kind, long StartMs, string Detail);

/// <summary>E 图标当前相位：图标中央有没有那串纯白冷却数字。</summary>
public enum IconPhase
{
    /// <summary>抓不到、刚切人还在静默、或采样器不健康 —— 此时引擎不做任何撤销。</summary>
    Unknown,
    Ready,
    Cooling,
}

public enum IconHealth
{
    Ok,
    Disabled,
    NoGameWindow,
    /// <summary>整块区域全黑：独占全屏或窗口被遮，读不到 HUD。</summary>
    BlackFrame,
    /// <summary>图标框跑到画面外（游戏窗口被挪出屏幕）。</summary>
    OutOfBounds,
    /// <summary>「E」键帽不见了 = HUD 整片被收走（开大动画、ESC 菜单、过场），此刻的读数一律不作数。</summary>
    HudHidden,
}

/// <summary>
/// 采样器交给引擎的一帧读数。NumWhite 是图标中央纯白像素占比（判相位用），
/// ChargeSig 是顶部三颗段数菱形各 2 bit 拼成的签名（判「这一按有没有真的改变段数」），
/// RingMean / NumMean / HudWhite 只进日志，用来真机定阈值。
/// </summary>
public readonly record struct IconReading(IconPhase Phase, IconHealth Health, double NumWhite, double RingMean, long AtMs)
{
    public double NumMean { get; init; }

    public double HudWhite { get; init; }

    public int ChargeSig { get; init; }

    /// <summary>
    /// 这一帧的图标跟"施放模板"的相似度（0~1，逐像素亮度差 ≤24 的比例）。
    /// **-1 = 还没学过模板**，此时段数判定退回"按键即起表"，绝不因为没模板就吞按键。
    /// </summary>
    public double Similarity { get; init; } = -1;

    /// <summary>把段数签名里「青色」槽位数出来，只给日志和画面用；判变化要用签名本身。</summary>
    public int CyanCharges
    {
        get
        {
            var n = 0;
            for (var i = 0; i < 3; i++)
            {
                if (((ChargeSig >> (i * 2)) & 3) == 1)
                {
                    n++;
                }
            }

            return n;
        }
    }

    /// <summary>三个槽位的分类写成「左,中,右」，只为日志可读：0=无 1=青 2=黄 3=灰。</summary>
    public string ChargeSlots
    {
        get
        {
            const string Labels = "无青黄灰";
            var sig = ChargeSig;
            return string.Join(",", Enumerable.Range(0, 3).Select(i => Labels[(sig >> (i * 2)) & 3]));
        }
    }
}

public enum IconEventType
{
    /// <summary>按键后图标进入冷却：这次施放是真的，计时保留。</summary>
    Confirmed,
    /// <summary>确认窗口内图标始终是就绪：这一按没放出来（被打断/空中/对话），撤销计时。</summary>
    Cancelled,
    /// <summary>图标从冷却回到就绪：当前号位的冷却真的走完了，红条归零。</summary>
    CdEnded,
    /// <summary>没收到按键但图标进入冷却：漏按，按表补一条。</summary>
    CastDetected,
    /// <summary>实测 CD 与表值差太多，之后改用实测值。</summary>
    TableCorrected,
    /// <summary>段数签名变了 = 这一按真的消耗/获得了一段，起表。</summary>
    StageChanged,
    /// <summary>段数签名没变 = 那只是起飞或落地，这一按不计。</summary>
    StageUnchanged,
}

public readonly record struct IconEvent(IconEventType Type, int Slot, string Character, string Detail);
