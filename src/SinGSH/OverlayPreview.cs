using SinGSH.Core;

namespace SinGSH;

/// <summary>
/// 显示设置窗的「位置预览」内容：1/2 号位固定，3/4 号位循环倒计时。
/// 固定两个号位是为了保留"正常时长"的对照；3/4 每轮冷却走完后会空一段再开始下一轮，
/// 那一段空档就是"这一轮结束了"的信号，不是卡住。
/// </summary>
internal static class OverlayPreview
{
    public static IReadOnlyList<SlotView> Build(long nowMs, long startMs, int partySize = 4)
    {
        var count = Math.Clamp(partySize, 1, 4);
        var seconds = Math.Max(0, nowMs - startMs) / 1000.0;
        var views = new List<SlotView>
        {
            new(1, "示例", true, true,
                [new BarView(BarKind.Cooldown, "E", 12, 8.4, 0.70),
                 new BarView(BarKind.Duration, "E", 10, 6.5, 0.65)], null),
        };

        if (count >= 2)
        {
            views.Add(new(2, "示例", true, false,
                [new BarView(BarKind.Cooldown, "Q", 15, 11.2, 0.75),
                 new BarView(BarKind.Duration, "Q", 8, 3.2, 0.40)], null));
        }

        if (count >= 3)
        {
            AddDemoSlot(views, 3, "E", seconds, 6.0, 4.0, 8.0);
        }

        if (count >= 4)
        {
            AddDemoSlot(views, 4, "Q", seconds, 5.0, 3.5, 7.0);
        }

        return views;
    }

    private static void AddDemoSlot(List<SlotView> views, int slot, string skill, double seconds,
        double cdTotal, double durTotal, double cycleSeconds)
    {
        var phase = seconds % cycleSeconds;
        var bars = new List<BarView>();

        if (phase < cdTotal)
        {
            var cd = cdTotal - phase;
            bars.Add(new BarView(BarKind.Cooldown, skill, cdTotal, cd, cd / cdTotal));

            var dur = durTotal - phase;

            if (dur > 0)
            {
                bars.Add(new BarView(BarKind.Duration, skill, durTotal, dur, dur / durTotal));
            }
        }

        views.Add(new SlotView(slot, "示例", true, false, bars, null));
    }
}
