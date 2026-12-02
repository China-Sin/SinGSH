namespace SkillTimer.Core;

/// <summary>一个能拖/能填的显示参数。<see cref="Key"/> 就是 overlay 段里的 JSON 键名。</summary>
public sealed record OverlayKnob(string Key, string Label, double Min, double Max, string Hint)
{
    /// <summary>滑块的粗调步长（小数档用 0.001，像素档用 1）。</summary>
    public double Step => Max - Min > 3 ? 1 : 0.001;
}

/// <summary>
/// 托盘「显示设置…」背后那层：把"改 JSON + 重启一次"变成"拖一下立刻看到、点保存才写盘"。
///
/// 只放**在 numbers + party 样式下真的会影响画面的**五个数值 + 一个开关：
/// 颜色不在这里（见 <see cref="OverlayColors"/>），但显示设置窗里和这些数值一起编辑。
/// <ul>
///   <li><c>numberSize</c>：字号基准（按画面高度等比放大，再乘 scale）；</li>
///   <li><c>firstRowRatio</c> / <c>rowStepRatio</c>：1 号位行心与行距（都是"画面高度的比例"）；</li>
///   <li><c>rightEdgeRatio</c>：数字右边界（画面宽度的比例，决定离队伍栏多远）；</li>
///   <li><c>scale</c>：整体再大/小一档；</li>
///   <li><c>hideWhenGameUnfocused</c>：切出游戏要不要收起遮罩。</li>
/// </ul>
/// **故意不放** <c>widthRatio</c>/<c>barHeight</c>/<c>gap</c>/<c>style</c>/<c>anchor</c>：
/// 前三个只有 bars 样式用得到，后两个一改就换布局 —— 摆在一个"调字号"的窗里，用户改了会以为程序坏了（改了没反应或条突然变成面板）。
/// 那些要改还是走 JSON，说明文档里有。
/// </summary>
public static class OverlayTuning
{
    public static readonly IReadOnlyList<OverlayKnob> Knobs =
    [
        new("numberSize", "字号（1080p 基准）", 8, 120, "数字本身多大；画面不是 1080p 时程序会按高度等比放大，所以这里填的是 1080p 下的像素"),
        new("firstRowRatio", "1 号位行心（× 画面高度）", 0.05, 0.95, "0.25 = 第一行的中心在画面高度 25% 处。整组上下挪就改这个"),
        new("rowStepRatio", "行距（× 画面高度）", 0.01, 0.30, "相邻号位之间的间距。四行铺不开或挤在一起改这个；它同时限制字号上限，调太小数字会自动变小"),
        new("rightEdgeRatio", "数字右边界（× 画面宽度）", 0.05, 0.99, "数字右边对齐到哪里。要更贴近头像就调大，要更靠左就调小"),
        new("scale", "整体倍率", 0.2, 5, "字号和条高一起再放大/缩小一档，不动位置"),
    ];

    /// <summary>出厂默认（和 <see cref="OverlayConfig"/> 的代码默认值一致，「恢复出厂」用的就是它）。</summary>
    public static IReadOnlyDictionary<string, double> Defaults { get; } = From(new OverlayConfig());

    /// <summary>从一份配置里读出这五个数值（窗里显示的就是它）。</summary>
    public static Dictionary<string, double> From(OverlayConfig config) => Knobs.ToDictionary(k => k.Key, k => Read(config, k.Key));

    private static double Read(OverlayConfig c, string key) => key switch
    {
        "numberSize" => c.NumberSize,
        "firstRowRatio" => c.FirstRowRatio,
        "rowStepRatio" => c.RowStepRatio,
        "rightEdgeRatio" => c.RightEdgeRatio,
        "scale" => c.Scale,
        _ => double.NaN,
    };

    /// <summary>把一组数值写回内存里的配置（**只动这五个**，别的字段一概不碰）。</summary>
    public static void Apply(OverlayConfig c, IReadOnlyDictionary<string, double> numbers)
    {
        foreach (var knob in Knobs)
        {
            if (!numbers.TryGetValue(knob.Key, out var v) || !double.IsFinite(v))
            {
                continue;
            }

            switch (knob.Key)
            {
                case "numberSize": c.NumberSize = v; break;
                case "firstRowRatio": c.FirstRowRatio = v; break;
                case "rowStepRatio": c.RowStepRatio = v; break;
                case "rightEdgeRatio": c.RightEdgeRatio = v; break;
                case "scale": c.Scale = v; break;
            }
        }
    }

    /// <summary>输入框里的文字 → 数值（先归一化全角数字/小数点/空格，再解析）。打不出来就是 null。</summary>
    public static double? Parse(string? text)
    {
        var raw = OverrideValues.Normalize(text);

        return raw.Length > 0 && double.TryParse(raw, System.Globalization.NumberStyles.Float,
            System.Globalization.CultureInfo.InvariantCulture, out var v) && double.IsFinite(v)
            ? v
            : null;
    }

    /// <summary>能不能保存。空列表 = 可以写盘。越界要点名是哪个旋钮、范围是多少。</summary>
    public static IReadOnlyList<string> Validate(IReadOnlyDictionary<string, double> numbers)
    {
        var problems = new List<string>();

        foreach (var knob in Knobs)
        {
            if (!numbers.TryGetValue(knob.Key, out var v))
            {
                problems.Add($"「{knob.Label}」没填");
                continue;
            }

            if (!double.IsFinite(v))
            {
                problems.Add($"「{knob.Label}」不是个数（{v}）");
                continue;
            }

            if (v < knob.Min || v > knob.Max)
            {
                problems.Add($"「{knob.Label}」={Text(v)} 超出 {Text(knob.Min)}~{Text(knob.Max)}，这一项没改");
            }
        }

        return problems;
    }

    /// <summary>写进文件/显示在框里的统一写法：最多两位小数、去掉尾随 0（0.0865 这种要留四位才不丢精度）。</summary>
    public static string Text(double v) => v.ToString("0.####", System.Globalization.CultureInfo.InvariantCulture);
}
