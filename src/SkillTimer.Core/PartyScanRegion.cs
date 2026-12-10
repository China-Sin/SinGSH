namespace SkillTimer.Core;

/// <summary>
/// 右侧队伍栏 4 个角色名字的 OCR 识别区域（全部按窗口高度比例表达，自动适配 16:9 / 16:10 / 带鱼屏 / 不同 DPI）。
/// 开发者模式「队伍识别」页可实时预览、微调并保存。
/// </summary>
public sealed class PartyScanRegion
{
    public const double DefaultRightRatio = 0.14244;
    public const double DefaultWidthRatio = 0.131704;
    public const double DefaultFirstRowRatio = 0.2477;
    public const double DefaultRowStepRatio = 0.084413;
    public const double DefaultHeightRatio = 0.039093;

    public double RightRatio { get; set; } = DefaultRightRatio;
    public double WidthRatio { get; set; } = DefaultWidthRatio;
    public double FirstRowRatio { get; set; } = DefaultFirstRowRatio;
    public double RowStepRatio { get; set; } = DefaultRowStepRatio;
    public double HeightRatio { get; set; } = DefaultHeightRatio;

    public static PartyScanRegion Default => new();

    public PartyScanRegion Clamped() => new()
    {
        RightRatio = Math.Round(Math.Clamp(RightRatio, 0.01, 0.60), 6),
        WidthRatio = Math.Round(Math.Clamp(WidthRatio, 0.03, 0.45), 6),
        FirstRowRatio = Math.Round(Math.Clamp(FirstRowRatio, 0.03, 0.70), 6),
        RowStepRatio = Math.Round(Math.Clamp(RowStepRatio, 0.02, 0.25), 6),
        HeightRatio = Math.Round(Math.Clamp(HeightRatio, 0.015, 0.20), 6),
    };

    public static PartyScanRegion Effective(PartyScanRegion? region)
        => (region ?? Default).Clamped();

    /// <summary>按 16:9 基准视口（右侧锚定 + 高度缩放，16:10 自动纵向居中）计算第 slot（1..4）号位局部识别框。</summary>
    public (double X, double Y, double W, double H) ResolveSlotLocal(double winW, double winH, int slot)
    {
        var vp = UiViewport.FromWindow(winW, winH);
        var stripW = vp.RefH * WidthRatio;
        var stripH = vp.RefH * HeightRatio;
        var x = winW - vp.RefH * RightRatio - stripW;
        var center = vp.OffsetY + vp.RefH * (FirstRowRatio + (slot - 1) * RowStepRatio);
        return (x, center - stripH / 2.0, stripW, stripH);
    }
}
