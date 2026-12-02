using System.Diagnostics;

namespace SkillTimer.Core;

/// <summary>单调毫秒时钟（不受系统时间调整影响）。</summary>
public sealed class MonoClock
{
    private static readonly double TicksToMs = 1000.0 / Stopwatch.Frequency;

    public long NowMs => (long)(Stopwatch.GetTimestamp() * TicksToMs);
}
