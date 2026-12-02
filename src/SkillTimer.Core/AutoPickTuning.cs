namespace SkillTimer.Core;

/// <summary>
/// 自动拾取的全部可调参数。开发者模式一页收齐；AutoPicker.Start/Update 用它一次性应用。
/// 数值范围集中在这里 clamp，UI 和配置写盘不会各自漂移。
/// </summary>
public sealed class AutoPickTuning
{
    public int PressCooldownMs { get; set; } = 35;
    public double MatchThreshold { get; set; } = 0.65;
    public int SameNameGuardMs { get; set; } = 70;
    public int YDecreaseGuardMs { get; set; } = 120;
    public int PpSuppressAfterPressMs { get; set; } = 30;
    public int IdleIntervalMs { get; set; } = 10;
    public int ActiveIntervalMs { get; set; } = 1;
    public int FastPollIntervalMs { get; set; } = 5;
    public int FHoldMs { get; set; } = 18;
    public int KeycapLostActiveMs { get; set; } = 81;
    public int SamePosRetryMs { get; set; } = 200;
    public int KeycapMoveThresholdPx { get; set; } = 33;
    public int FastIntervalMs { get; set; } = 17;
    public int FastHoldMs { get; set; } = 17;
    public int FastCount { get; set; } = 10;

    public static AutoPickTuning FromSettings(Settings settings) => new()
    {
        PressCooldownMs = settings.AutoPickPressCooldownMs,
        MatchThreshold = settings.AutoPickFMatchThreshold,
        SameNameGuardMs = settings.AutoPickSameNameGuardMs,
        YDecreaseGuardMs = settings.AutoPickYDecreaseGuardMs,
        PpSuppressAfterPressMs = settings.AutoPickPpSuppressAfterPressMs,
        IdleIntervalMs = settings.AutoPickIdleIntervalMs,
        ActiveIntervalMs = settings.AutoPickActiveIntervalMs,
        FastPollIntervalMs = settings.AutoPickFastPollIntervalMs,
        FHoldMs = settings.AutoPickFHoldMs,
        KeycapLostActiveMs = settings.AutoPickKeycapLostActiveMs,
        SamePosRetryMs = settings.AutoPickSamePosRetryMs,
        KeycapMoveThresholdPx = settings.AutoPickKeycapMoveThresholdPx,
        FastIntervalMs = settings.AutoPickFastIntervalMs,
        FastHoldMs = settings.AutoPickFastHoldMs,
        FastCount = settings.AutoPickFastCount,
    };

    public AutoPickTuning Clamped() => new()
    {
        PressCooldownMs = Math.Clamp(PressCooldownMs, 1, 1000),
        MatchThreshold = Math.Round(Math.Clamp(MatchThreshold, 0.01, 1.0), 3),
        SameNameGuardMs = Math.Clamp(SameNameGuardMs, 0, 2000),
        YDecreaseGuardMs = Math.Clamp(YDecreaseGuardMs, 0, 2000),
        PpSuppressAfterPressMs = Math.Clamp(PpSuppressAfterPressMs, 0, 1000),
        IdleIntervalMs = Math.Clamp(IdleIntervalMs, 5, 500),
        ActiveIntervalMs = Math.Clamp(ActiveIntervalMs, 1, 100),
        FastPollIntervalMs = Math.Clamp(FastPollIntervalMs, 1, 100),
        FHoldMs = Math.Clamp(FHoldMs, 1, 200),
        KeycapLostActiveMs = Math.Clamp(KeycapLostActiveMs, 0, 500),
        SamePosRetryMs = Math.Clamp(SamePosRetryMs, 100, 5000),
        KeycapMoveThresholdPx = Math.Clamp(KeycapMoveThresholdPx, 0, 200),
        FastIntervalMs = Math.Clamp(FastIntervalMs, 1, 200),
        FastHoldMs = Math.Clamp(FastHoldMs, 1, 200),
        FastCount = Math.Clamp(FastCount, 1, 50),
    };
}
