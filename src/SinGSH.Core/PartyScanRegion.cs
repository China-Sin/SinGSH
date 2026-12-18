namespace SinGSH.Core;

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

    // 右侧 1/2/3/4 数字方块区域（相对名字框右沿与行中心，按高度比例表达）
    public const double DefaultBadgeOffsetXRatio = 0.0845;
    public const double DefaultBadgeOffsetYRatio = 0.005;
    public const double DefaultBadgeWidthRatio = 0.0255;
    public const double DefaultBadgeHeightRatio = 0.024;

    public double RightRatio { get; set; } = DefaultRightRatio;
    public double WidthRatio { get; set; } = DefaultWidthRatio;
    public double FirstRowRatio { get; set; } = DefaultFirstRowRatio;
    public double RowStepRatio { get; set; } = DefaultRowStepRatio;
    public double HeightRatio { get; set; } = DefaultHeightRatio;

    public double BadgeOffsetXRatio { get; set; } = DefaultBadgeOffsetXRatio;
    public double BadgeOffsetYRatio { get; set; } = DefaultBadgeOffsetYRatio;
    public double BadgeWidthRatio { get; set; } = DefaultBadgeWidthRatio;
    public double BadgeHeightRatio { get; set; } = DefaultBadgeHeightRatio;

    public static PartyScanRegion Default => new();

    public PartyScanRegion Clamped() => new()
    {
        RightRatio = Math.Round(Math.Clamp(RightRatio, 0.01, 0.60), 6),
        WidthRatio = Math.Round(Math.Clamp(WidthRatio, 0.03, 0.45), 6),
        FirstRowRatio = Math.Round(Math.Clamp(FirstRowRatio, 0.03, 0.70), 6),
        RowStepRatio = Math.Round(Math.Clamp(RowStepRatio, 0.02, 0.25), 6),
        HeightRatio = Math.Round(Math.Clamp(HeightRatio, 0.015, 0.20), 6),
        BadgeOffsetXRatio = Math.Round(Math.Clamp(BadgeOffsetXRatio, 0.01, 0.25), 6),
        BadgeOffsetYRatio = Math.Round(Math.Clamp(BadgeOffsetYRatio, -0.08, 0.08), 6),
        BadgeWidthRatio = Math.Round(Math.Clamp(BadgeWidthRatio, 0.008, 0.08), 6),
        BadgeHeightRatio = Math.Round(Math.Clamp(BadgeHeightRatio, 0.008, 0.08), 6),
    };

    public static PartyScanRegion Effective(PartyScanRegion? region)
        => (region ?? Default).Clamped();

    /// <summary>
    /// 按 16:9 基准视口（右侧锚定 + 高度缩放，16:10 自动纵向居中）计算第 slot（1..partySize）号位局部名字识别框。
    /// 原神 1~4 人队伍在右侧均垂直居中排布，行偏移为 (4 - partySize) * 0.5 + (slot - 1)。
    /// </summary>
    public (double X, double Y, double W, double H) ResolveSlotLocal(double winW, double winH, int slot, int partySize = 4)
    {
        var vp = UiViewport.FromWindow(winW, winH);
        var stripW = vp.RefH * WidthRatio;
        var stripH = vp.RefH * HeightRatio;
        var x = winW - vp.RefH * RightRatio - stripW;
        var clampedSize = Math.Clamp(partySize, 1, 4);
        var rowOffset = (4 - clampedSize) * 0.5 + (slot - 1);
        var center = vp.OffsetY + vp.RefH * (FirstRowRatio + rowOffset * RowStepRatio);
        return (x, center - stripH / 2.0, stripW, stripH);
    }

    /// <summary>按右侧检测到的数字方块中心 Y 反推对应左侧角色名字识别框。</summary>
    public (double X, double Y, double W, double H) ResolveSlotLocalByBadgeCenterY(double winW, double winH, double badgeCenterY)
    {
        var vp = UiViewport.FromWindow(winW, winH);
        var stripW = vp.RefH * WidthRatio;
        var stripH = vp.RefH * HeightRatio;
        var x = winW - vp.RefH * RightRatio - stripW;
        var rowCenter = badgeCenterY - vp.RefH * BadgeOffsetYRatio;
        return (x, rowCenter - stripH / 2.0, stripW, stripH);
    }

    /// <summary>计算第 slot（1..partySize）号位右侧 1/2/3/4 数字方块的局部识别框。</summary>
    public (double X, double Y, double W, double H) ResolveBadgeLocal(double winW, double winH, int slot, int partySize = 4)
    {
        var vp = UiViewport.FromWindow(winW, winH);
        var (sx, sy, sw, sh) = ResolveSlotLocal(winW, winH, slot, partySize);
        var rowCenter = sy + sh / 2.0;
        var badgeW = Math.Max(12.0, vp.RefH * BadgeWidthRatio);
        var badgeH = Math.Max(10.0, vp.RefH * BadgeHeightRatio);
        var x = sx + sw + vp.RefH * BadgeOffsetXRatio;
        var y = rowCenter + vp.RefH * BadgeOffsetYRatio - badgeH / 2.0;
        return (x, y, badgeW, badgeH);
    }

    /// <summary>
    /// 右侧整条 1~4 竖长方形数字检测带（覆盖 4 人队 1 号顶到 4 号底，1/2/3/4 人队数字方块全部落在此矩形内）。
    /// </summary>
    public (double X, double Y, double W, double H) ResolveBadgeStripLocal(double winW, double winH)
    {
        var (x1, y1, w1, h1) = ResolveBadgeLocal(winW, winH, 1, 4);
        var (_, y4, _, h4) = ResolveBadgeLocal(winW, winH, 4, 4);
        var padY = Math.Max(2.0, h1 * 0.15);
        var top = Math.Max(0.0, y1 - padY);
        var bottom = Math.Min(winH, y4 + h4 + padY);
        return (x1, top, w1, Math.Max(h1, bottom - top));
    }

    /// <summary>计算竖长方形内第 halfStepIndex（0..6，对应 0.0 / 0.5 / 1.0 / 1.5 / 2.0 / 2.5 / 3.0 行）的候选数字方块框。</summary>
    public (double X, double Y, double W, double H) ResolveHalfStepBadgeLocal(double winW, double winH, int halfStepIndex)
    {
        var vp = UiViewport.FromWindow(winW, winH);
        var stripW = vp.RefH * WidthRatio;
        var sx = winW - vp.RefH * RightRatio - stripW;
        var rowCenter = vp.OffsetY + vp.RefH * (FirstRowRatio + halfStepIndex * 0.5 * RowStepRatio);
        var badgeW = Math.Max(12.0, vp.RefH * BadgeWidthRatio);
        var badgeH = Math.Max(10.0, vp.RefH * BadgeHeightRatio);
        var x = sx + stripW + vp.RefH * BadgeOffsetXRatio;
        var y = rowCenter + vp.RefH * BadgeOffsetYRatio - badgeH / 2.0;
        return (x, y, badgeW, badgeH);
    }
}
