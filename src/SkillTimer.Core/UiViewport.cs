namespace SkillTimer.Core;

/// <summary>
/// 原神 HUD 的 16:9 基准视口映射：
/// <list type="bullet">
///   <item>16:9（1920×1080 / 3840×2160 等）：<c>RefW = W, RefH = H, OffsetX = 0, OffsetY = 0</c>，与原有比例完全等价。</item>
///   <item>超宽屏（21:9 / 32:9 等，宽/高 &gt; 16/9）：UI 按高度缩放（<c>RefH = H, RefW = H × 16/9</c>），居中元素按 16:9 安全区偏移，右侧队伍栏/右下技能图标保持锚定右缘。</item>
///   <item>偏高屏（16:10 / 4:3 等，宽/高 &lt; 16/9）：UI 按宽度缩放（<c>RefW = W, RefH = W × 9/16</c>），纵向居中偏移，避免识别框在 2560×1600 / 1920×1200 上整体偏高或拉长。</item>
/// </list>
/// </summary>
public readonly record struct UiViewport(double Width, double Height, double RefW, double RefH, double OffsetX, double OffsetY)
{
    public const double ReferenceAspect = 16.0 / 9.0;

    public static UiViewport FromWindow(double width, double height)
    {
        if (width <= 0 || height <= 0)
        {
            return new UiViewport(0, 0, 0, 0, 0, 0);
        }

        var aspect = width / height;
        if (Math.Abs(aspect - ReferenceAspect) < 1e-4)
        {
            return new UiViewport(width, height, width, height, 0, 0);
        }

        if (aspect > ReferenceAspect)
        {
            var refW = height * ReferenceAspect;
            return new UiViewport(width, height, refW, height, (width - refW) / 2.0, 0);
        }

        var refH = width / ReferenceAspect;
        return new UiViewport(width, height, width, refH, 0, (height - refH) / 2.0);
    }

    /// <summary>将 16:9 居中坐标系下的归一化点（如确认弹窗按钮）映射到窗口内局部坐标。</summary>
    public (double X, double Y) CenterPoint(double normX, double normY)
        => (OffsetX + RefW * normX, OffsetY + RefH * normY);

    /// <summary>将 16:9 居中坐标系下的归一化矩形（如自动拾取提示区）映射到窗口内局部坐标。</summary>
    public (double X, double Y, double W, double H) CenterRect(double leftRatio, double topRatio, double widthRatio, double heightRatio)
        => (OffsetX + RefW * leftRatio, OffsetY + RefH * topRatio, RefW * widthRatio, RefH * heightRatio);

    /// <summary>将右下角锚定的 16:9 归一化点（如 E 技能图标）映射到窗口内局部坐标。</summary>
    public (double X, double Y) BottomRightPoint(double normX, double normY)
        => (Width - RefW * (1.0 - normX), Height - RefH * (1.0 - normY));
}
