namespace SkillTimer.Core;

/// <summary>
/// 自动拾取的交互提示识别总区（按游戏窗口宽/高 0~1 比例表达）。
/// 开发者模式「自动拾取参数」页可实时预览、微调位置与大小并保存。
/// </summary>
public sealed class AutoPickScanRegion
{
    public const double DefaultLeftRatio = 0.565;
    public const double DefaultTopRatio = 0.30;
    public const double DefaultWidthRatio = 0.195;
    public const double DefaultHeightRatio = 0.40;

    public double LeftRatio { get; set; } = DefaultLeftRatio;
    public double TopRatio { get; set; } = DefaultTopRatio;
    public double WidthRatio { get; set; } = DefaultWidthRatio;
    public double HeightRatio { get; set; } = DefaultHeightRatio;

    public static AutoPickScanRegion Default => new();

    public AutoPickScanRegion Clamped()
    {
        var w = Math.Round(Math.Clamp(WidthRatio, 0.08, 0.55), 4);
        var h = Math.Round(Math.Clamp(HeightRatio, 0.10, 0.85), 4);
        var l = Math.Round(Math.Clamp(LeftRatio, 0.05, Math.Max(0.05, 1.0 - w)), 4);
        var t = Math.Round(Math.Clamp(TopRatio, 0.02, Math.Max(0.02, 1.0 - h)), 4);
        return new AutoPickScanRegion
        {
            LeftRatio = l,
            TopRatio = t,
            WidthRatio = w,
            HeightRatio = h,
        };
    }

    public static AutoPickScanRegion Effective(AutoPickScanRegion? region)
        => (region ?? Default).Clamped();

    /// <summary>按 16:9 基准视口映射为窗口内局部矩形，原生兼容 16:9 / 21:9 带鱼屏 / 16:10 屏。</summary>
    public (double X, double Y, double W, double H) ResolveLocal(double winW, double winH)
    {
        var vp = UiViewport.FromWindow(winW, winH);
        return vp.CenterRect(LeftRatio, TopRatio, WidthRatio, HeightRatio);
    }
}
