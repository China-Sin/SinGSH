namespace SinGSH.Core;

public readonly record struct Box(double X, double Y, double W, double H);

/// <summary>
/// 遮罩该不该出现在屏幕上。规则很短，但 0.7.29 就是在这里翻过车：
/// 当时把"显示"写在 <c>if (hideWhenUnfocused) { … }</c> 里面，于是用户**取消勾选**之后
/// （那一刻遮罩已经是隐藏的，因为游戏不在前台）再也没有代码会把它显示出来 —— "取消收起"变成了"永远不见"。
/// 所以这条规则单独放出来测，别再写回分支里。
/// </summary>
public static class OverlayVisibility
{
    /// <summary>
    /// 三条任一成立就显示：游戏在前台、用户关掉了"切出游戏收起"、或者有设置窗正开着要预览效果。
    /// 注意第二个条件**不依赖前台**：关掉收起的意思就是"在哪儿都看得见"。
    /// </summary>
    public static bool ShouldShow(bool gameForeground, bool hideWhenUnfocused, bool pinnedForPreview)
        => gameForeground || !hideWhenUnfocused || pinnedForPreview;
}

/// <summary>
/// 纯几何：把「第几号位」换算成画面上的一个矩形。
/// 队伍栏布局用比例描述，所以任何分辨率/窗口大小都对齐，不写死像素。
/// 比例基准取自 16:9 游戏画面右侧队伍栏实测（头像行中心 0.251 起，行距 0.0865）。
/// </summary>
public static class PartyColumnLayout
{
    /// <summary>以 1080p 为基准，按画面高度等比放大，再乘用户自己的 scale。</summary>
    public static double ResolveScale(double areaHeight, OverlayConfig config)
        => Math.Max(0.4, areaHeight / 1080d * Math.Max(0.1, config.Scale));

    public static Box Row(int slot, double areaWidth, double areaHeight, OverlayConfig config,
        int partySize = 4, PartyScanRegion? partyRegion = null)
    {
        var scale = ResolveScale(areaHeight, config);
        var blockHeight = (config.BarHeight * 2 + config.Gap) * scale;
        var rowCenter = RowCenter(slot, areaWidth, areaHeight, config, partySize, partyRegion);
        var barWidth = areaWidth * config.WidthRatio;
        var x = areaWidth * config.RightEdgeRatio - barWidth;

        return new Box(x, rowCenter - blockHeight / 2, barWidth, blockHeight);
    }

    /// <summary>单条高度与间隙（已按 scale 放大）。</summary>
    public static (double BarHeight, double Gap) BarMetrics(double areaHeight, OverlayConfig config)
    {
        var scale = ResolveScale(areaHeight, config);
        return (config.BarHeight * scale, config.Gap * scale);
    }

    /// <summary>某号位那一行的垂直中心（DIP），支持 1~4 人队自动居中对齐并与队伍识别区域（1~4 数字带）同轴。</summary>
    public static double RowCenter(int slot, double areaWidth, double areaHeight, OverlayConfig config,
        int partySize = 4, PartyScanRegion? partyRegion = null)
    {
        if (config.IsParty)
        {
            var clampedSize = Math.Clamp(partySize, 1, 4);
            var rowOffset = (4 - clampedSize) * 0.5 + (slot - 1);

            if (partyRegion is not null && areaWidth > 0 && areaHeight > 0)
            {
                var region = PartyScanRegion.Effective(partyRegion);
                var vp = UiViewport.FromWindow(areaWidth, areaHeight);
                return vp.OffsetY + vp.RefH * (region.FirstRowRatio + rowOffset * region.RowStepRatio);
            }

            return areaHeight * (config.FirstRowRatio + config.RowStepRatio * rowOffset);
        }

        var box = Stack(slot - 1, config, areaHeight);
        return box.Y + box.H / 2;
    }

    /// <summary>某号位那一行的垂直中心（DIP，旧签名兼容重载，默认 4 人队）。</summary>
    public static double RowCenter(int slot, double areaHeight, OverlayConfig config)
        => RowCenter(slot, areaHeight * 16.0 / 9.0, areaHeight, config, 4, null);

    /// <summary>
    /// 数字样式：从上往下若干行（E冷却、E持续、Q冷却、Q持续），整块以头像行中心对齐。
    /// 行数多于 2 时自动缩字号，保证不压到下一个号位那行。
    /// </summary>
    public static (double Top, double Size, double LineHeight) NumberBlock(int lineCount, int slot,
        double areaWidth, double areaHeight, OverlayConfig config,
        int partySize = 4, PartyScanRegion? partyRegion = null)
    {
        var rows = Math.Max(1, lineCount);
        var size = Math.Max(11, config.NumberSize * ResolveScale(areaHeight, config));

        if (config.IsParty)
        {
            var stepHeight = partyRegion is not null && areaWidth > 0 && areaHeight > 0
                ? UiViewport.FromWindow(areaWidth, areaHeight).RefH * PartyScanRegion.Effective(partyRegion).RowStepRatio
                : areaHeight * config.RowStepRatio;
            size = Math.Min(size, stepHeight * 0.92 / (rows * 1.08));
        }

        var lineHeight = size * 1.08;
        var center = RowCenter(slot, areaWidth, areaHeight, config, partySize, partyRegion);
        return (center - lineHeight * rows / 2, size, lineHeight);
    }

    /// <summary>数字样式（旧签名兼容重载，默认 4 人队）。</summary>
    public static (double Top, double Size, double LineHeight) NumberBlock(int lineCount, int slot, double areaHeight, OverlayConfig config)
        => NumberBlock(lineCount, slot, areaHeight * 16.0 / 9.0, areaHeight, config, 4, null);

    /// <summary>两行数字的右边界（DIP）。</summary>
    public static double RightEdge(double areaWidth, OverlayConfig config)
        => config.IsParty
            ? areaWidth * config.RightEdgeRatio
            : config.OffsetX + config.BarWidth * Math.Max(0.1, config.Scale);

    /// <summary>堆叠模式（左上角面板）：一条 = 数字行 + 红条 + 蓝条。</summary>
    /// <summary>
    /// 堆叠模式（左上角面板）。**偏移量也要跟着分辨率走**（2026-10-18 兼容 4K~1K）：
    /// 原来 offsetX/offsetY 直接按像素用，在 4K 上会缩到左上角一小坨，在 1K 上又可能顶出屏幕。
    /// </summary>
    public static Box Stack(int index, OverlayConfig config, double areaHeight)
    {
        var scale = ResolveScale(areaHeight, config);
        var rowHeight = (config.BarHeight * 2 + config.Gap + config.LabelHeight) * scale;
        return new Box(
            config.OffsetX * scale,
            config.OffsetY * scale + index * (rowHeight + config.Gap * scale),
            config.BarWidth * scale,
            rowHeight);
    }
}
