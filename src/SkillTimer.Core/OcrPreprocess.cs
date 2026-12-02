namespace SkillTimer.Core;

/// <summary>
/// 喂给 OCR 之前的一种画法。**名字是半透明白字，压在流动的云/水/剑光特效上就没了对比度** ——
/// 真机日志里 27% 的行一个汉字都读不出来，其中有一种是技能特效（接近纯白的大球）整个盖住名字，
/// 连读三帧全空（2026-10-17 用户截图，2 号位奥黛塔）。
///
/// 拿那张截图逐变体试过（<c>tools/OcrProbe</c>，结果记在使用说明 2.1）：
///
/// | 变体 | 沃雅妮莎 | 奥黛塔（被白球盖） | 安柏 | 薇斯纳（操控行） |
/// | --- | --- | --- | --- | --- |
/// | 原样 | ✓ | ✗ 只读到「塔 亳」 | ✓ | ✗ |
/// | 暗像素掩膜 | ✓（但墨量 83%，等于把背景涂黑） | ✗ |  | ✗ |
/// | **亮像素掩膜** | ✓ | **✓ 奥 黛 塔** | ✓ | ✗ |
/// | 自动量程 | ✓ | ✗ | ✓ | **✓ 薇 斯 纳** |
///
/// 所以没有"一个通吃"的预处理 —— 正确做法是**一行最多试三种画法，哪种能被匹配器认出来就用哪种**。
/// 这里只负责像素变换，判"认没认出来"归 <see cref="NameMatcher"/>。
/// </summary>
public static class OcrPreprocess
{
    /// <summary>变体名，写进日志，出问题时能看出这行是靠哪种画法读出来的。</summary>
    public const string Raw = "原样";
    public const string Light = "亮字掩膜";
    public const string Stretch = "自动量程";

    /// <summary>试的顺序。原样最保真放第一；亮字掩膜专治白特效；自动量程兜最淡的操控行。</summary>
    public static readonly string[] VariantOrder = [Raw, Light, Stretch];

    /// <summary>亮度（BT.601，和 Windows OCR 自己那套接近就够了，我们要的只是相对对比）。</summary>
    public static double[] Luminance(byte[] bgra)
    {
        var lum = new double[bgra.Length / 4];

        for (var i = 0; i < lum.Length; i++)
        {
            var o = i * 4;
            lum[i] = 0.114 * bgra[o] + 0.587 * bgra[o + 1] + 0.299 * bgra[o + 2];
        }

        return lum;
    }

    /// <summary>
    /// 分位数（0~1）。用来取"最亮的那一撮像素"和黑白场，不靠手调固定阈值。
    ///
    /// 用 256 桶直方图而不是「克隆 + 全排序」：自动拾取每帧在约 100 万像素上跑这个，
    /// 排序既 O(n log n) 又要多分配 8MB；这里 O(n)、零分配，精度损失不到 1 个亮度级。
    /// </summary>
    public static double Percentile(double[] lum, double q)
    {
        if (lum.Length == 0)
        {
            return 0;
        }

        var hist = new int[256];

        foreach (var v in lum)
        {
            hist[(int)Math.Clamp(v, 0, 255)]++;
        }

        var rank = Math.Clamp((int)Math.Round(q * (lum.Length - 1)), 0, lum.Length - 1);
        var seen = 0;

        for (var i = 0; i < hist.Length; i++)
        {
            seen += hist[i];

            if (seen > rank)
            {
                return i;
            }
        }

        return 255;
    }

    /// <summary>
    /// 亮字掩膜：把最亮的 <paramref name="topRatio"/>（默认 10%）像素涂黑、其余涂白 ⇒ 黑字白底。
    /// 白球特效本身也亮，但它是一整片渐变，取到 90 分位以上时只剩字的芯子和描边内侧，
    /// 实测正好能把被特效盖住的名字分出来。
    /// </summary>
    public static byte[] LightMask(byte[] bgra, double topRatio = 0.10)
    {
        var lum = Luminance(bgra);
        var cut = Percentile(lum, 1.0 - topRatio);
        return Threshold(bgra, lum, v => v >= cut);
    }

    /// <summary>自动量程：1/99 分位当黑白场拉满，不强行二值化 —— 最淡的操控行靠它。</summary>
    public static byte[] AutoLevels(byte[] bgra)
    {
        var lum = Luminance(bgra);
        var lo = Percentile(lum, 0.01);
        var hi = Percentile(lum, 0.99);
        var span = Math.Max(1.0, hi - lo);
        var outPx = new byte[bgra.Length];

        for (var i = 0; i < lum.Length; i++)
        {
            var v = (byte)Math.Clamp(Math.Round((lum[i] - lo) / span * 255.0), 0, 255);
            Write(outPx, i, v);
        }

        return outPx;
    }

    /// <summary>按条件把像素涂黑或涂白（true = 笔画）。</summary>
    public static byte[] Threshold(byte[] bgra, double[] lum, Func<double, bool> isStroke)
    {
        var outPx = new byte[bgra.Length];

        for (var i = 0; i < lum.Length; i++)
        {
            Write(outPx, i, isStroke(lum[i]) ? (byte)0 : (byte)255);
        }

        return outPx;
    }

    /// <summary>黑像素占比，用来在日志里看出"这张图被涂了多少"（掩膜做坏了会接近 100%）。</summary>
    public static double InkRatio(byte[] bgra)
    {
        var dark = 0;

        for (var i = 0; i < bgra.Length / 4; i++)
        {
            if (bgra[i * 4] < 128)
            {
                dark++;
            }
        }

        return bgra.Length == 0 ? 0 : (double)dark / (bgra.Length / 4);
    }

    /// <summary>按名字取一种画法。<see cref="Raw"/> 原样返回（调用方已经是不透明 BGRA）。</summary>
    public static byte[] Apply(string variant, byte[] bgra) => variant switch
    {
        Light => LightMask(bgra),
        Stretch => AutoLevels(bgra),
        _ => bgra,
    };

    private static void Write(byte[] px, int i, byte v)
    {
        var o = i * 4;
        px[o] = v;
        px[o + 1] = v;
        px[o + 2] = v;
        px[o + 3] = 255;
    }
}
