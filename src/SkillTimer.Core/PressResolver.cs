namespace SkillTimer.Core;

/// <summary>
/// 把 keydown/keyup 原始事件结算成「点按 / 长按 + 起始时刻」。纯逻辑，不含 Win32。
/// 长按阈值与「长按何时算作施放」都可配，因为这两点必须真机校准。
/// </summary>
public sealed class PressResolver
{
    private sealed class Pending
    {
        public long DownMs;
        public int Repeats;
    }

    private readonly Dictionary<int, Pending> _pending = new();

    public int HoldThresholdMs { get; set; } = 250;

    /// <summary>true = 长按在松手瞬间施放（StartMs 取 keyup）；false = 达到阈值即施放。</summary>
    public bool HoldStartsOnRelease { get; set; } = true;

    public ResolvedPress? Feed(in RawKey k)
    {
        if (k.IsDown)
        {
            if (_pending.TryGetValue(k.Vk, out var existing))
            {
                existing.Repeats++;
                return null;
            }

            _pending[k.Vk] = new Pending { DownMs = k.Ms };
            return null;
        }

        if (!_pending.TryGetValue(k.Vk, out var pend))
        {
            return null;
        }

        _pending.Remove(k.Vk);

        var held = k.Ms - pend.DownMs;
        if (held >= HoldThresholdMs)
        {
            var start = HoldStartsOnRelease ? k.Ms : pend.DownMs + HoldThresholdMs;
            return new ResolvedPress(k.Vk, PressKind.Hold, start, k.Ms, pend.Repeats, pend.DownMs);
        }

        return new ResolvedPress(k.Vk, PressKind.Tap, pend.DownMs, k.Ms, pend.Repeats, pend.DownMs);
    }

    /// <summary>结算一个还没松开的键（切人 / 失焦时用），避免状态卡在「按下」。</summary>
    public ResolvedPress? Flush(int vk, long nowMs)
    {
        if (!_pending.TryGetValue(vk, out var pend))
        {
            return null;
        }

        _pending.Remove(vk);
        var held = nowMs - pend.DownMs;
        if (held >= HoldThresholdMs)
        {
            var start = HoldStartsOnRelease ? nowMs : pend.DownMs + HoldThresholdMs;
            return new ResolvedPress(vk, PressKind.Hold, start, nowMs, pend.Repeats, pend.DownMs);
        }

        return new ResolvedPress(vk, PressKind.Tap, pend.DownMs, nowMs, pend.Repeats, pend.DownMs);
    }

    /// <summary>丢掉所有还按着的键（「重置计数」时用）：之后的 keyup 不会再结算出一条新条。</summary>
    public void Reset() => _pending.Clear();
}
