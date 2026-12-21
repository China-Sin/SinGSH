namespace SinGSH.Core;

/// <summary>
/// 弹窗黄色确认圈的小范围判据：只看固定点周围 64×64 的 BGRA 像素。
/// 真机 4K 购买弹窗实测：金环外接框 41×41、金像素 615、圆心与按钮底 49、金环 RGB≈(255,203,50)。
/// 三条同时成立才认：金环、暗色圆心、环外仍是深色按钮底（不是开放世界场景）。
/// </summary>
public readonly record struct QuickConfirmGateResult(
    bool Pass, int GoldPixels, int RingHits, int HoleLuma, int RimLuma, int BoxW, int BoxH, string Reason)
{
    public string Detail => $"gold={GoldPixels} ring={RingHits}/16 hole={HoleLuma} rim={RimLuma} box={BoxW}x{BoxH}";
}

public static class QuickConfirmGate
{
    private const int Rays = 16;

    public static QuickConfirmGateResult Check(ReadOnlySpan<byte> bgra, int stride, int width, int height)
    {
        if (width < 16 || height < 16 || stride < width * 4 || bgra.Length < stride * height)
        {
            return new QuickConfirmGateResult(false, 0, 0, 0, 0, 0, 0, "图像尺寸不足");
        }

        var cx = width / 2;
        var cy = height / 2;
        var minGold = Math.Max(40, width * height / 40);
        var minSide = Math.Max(8, width / 4);
        var maxSide = Math.Max(minSide, width - 4);
        var gold = 0;
        var minX = int.MaxValue;
        var maxX = -1;
        var minY = int.MaxValue;
        var maxY = -1;
        var hits = new bool[Rays];

        for (var y = 0; y < height; y++)
        {
            var row = y * stride;
            var dy = y - cy;

            for (var x = 0; x < width; x++)
            {
                var p = row + x * 4;
                var b = bgra[p];
                var g = bgra[p + 1];
                var r = bgra[p + 2];

                if (r < 150 || g < 110 || b > 110 || r - b < 70 || g - b < 50)
                {
                    continue;
                }

                gold++;

                if (x < minX) minX = x;
                if (x > maxX) maxX = x;
                if (y < minY) minY = y;
                if (y > maxY) maxY = y;

                var dx = x - cx;
                var dist = Math.Sqrt(dx * dx + dy * dy);

                if (dist < width * 0.14 || dist > width * 0.40)
                {
                    continue;
                }

                var angle = Math.Atan2(dy, dx);
                var idx = (int)((angle + Math.PI) / (2 * Math.PI) * Rays) % Rays;
                hits[idx < 0 ? idx + Rays : idx] = true;
            }
        }

        var ringHits = 0;
        foreach (var hit in hits)
        {
            if (hit)
            {
                ringHits++;
            }
        }

        var hole = HoleLuma(bgra, stride, cx, cy, Math.Max(2, width / 16));
        var rim = RimLuma(bgra, stride, cx, cy, width / 2 - 2);

        if (gold < minGold)
        {
            return new QuickConfirmGateResult(false, gold, ringHits, hole, rim, 0, 0, $"金环像素不足({gold}<{minGold})");
        }

        var boxW = maxX - minX + 1;
        var boxH = maxY - minY + 1;

        if (boxW < minSide || boxH < minSide || boxW > maxSide || boxH > maxSide)
        {
            return new QuickConfirmGateResult(false, gold, ringHits, hole, rim, boxW, boxH, $"金环尺寸不对({boxW}x{boxH})");
        }

        var boxCx = (minX + maxX) / 2;
        var boxCy = (minY + maxY) / 2;

        if (Math.Abs(boxCx - cx) > width / 8 || Math.Abs(boxCy - cy) > width / 8)
        {
            return new QuickConfirmGateResult(false, gold, ringHits, hole, rim, boxW, boxH, $"金环偏离中心({boxCx - cx},{boxCy - cy})");
        }

        if (ringHits < 9)
        {
            return new QuickConfirmGateResult(false, gold, ringHits, hole, rim, boxW, boxH, $"金环不完整({ringHits}/16)");
        }

        if (hole > 75)
        {
            return new QuickConfirmGateResult(false, gold, ringHits, hole, rim, boxW, boxH, $"圆心不够暗({hole})");
        }

        if (rim > 80)
        {
            return new QuickConfirmGateResult(false, gold, ringHits, hole, rim, boxW, boxH, $"环外不是深色按钮底({rim})");
        }

        return new QuickConfirmGateResult(true, gold, ringHits, hole, rim, boxW, boxH, "命中");
    }

    private static int HoleLuma(ReadOnlySpan<byte> bgra, int stride, int cx, int cy, int radius)
    {
        var sum = 0;
        var n = 0;

        for (var y = cy - radius; y <= cy + radius; y++)
        {
            var dy = y - cy;

            for (var x = cx - radius; x <= cx + radius; x++)
            {
                var dx = x - cx;

                if (dx * dx + dy * dy > radius * radius)
                {
                    continue;
                }

                var p = y * stride + x * 4;
                sum += (bgra[p] * 29 + bgra[p + 1] * 150 + bgra[p + 2] * 77) >> 8;
                n++;
            }
        }

        return n == 0 ? 255 : sum / n;
    }

    private static int RimLuma(ReadOnlySpan<byte> bgra, int stride, int cx, int cy, int radius)
    {
        var sum = 0;
        var n = 0;

        for (var i = 0; i < Rays; i++)
        {
            var a = i * 2 * Math.PI / Rays;
            var x = (int)Math.Round(cx + Math.Cos(a) * radius);
            var y = (int)Math.Round(cy + Math.Sin(a) * radius);

            if (x < 0 || y < 0 || y * stride + x * 4 + 2 >= bgra.Length)
            {
                continue;
            }

            var p = y * stride + x * 4;
            sum += (bgra[p] * 29 + bgra[p + 1] * 150 + bgra[p + 2] * 77) >> 8;
            n++;
        }

        return n == 0 ? 255 : sum / n;
    }

    /// <summary>
    /// 按已识别的金环真实中心与直径，精准定位按钮左下角游戏原生 [F] 键帽内部区域（避开键帽外浅色弹窗背景）。
    /// 实测 4K 截图（D=42）：F 字中心相对金环中心偏移 (-1.00D, +0.98D)，取 0.90D 正方形刚好落在深蓝灰键帽内部。
    /// </summary>
    public static (int X, int Y, int W, int H) ResolveNativeKeycapRect(int ringCenterX, int ringCenterY, int ringDiameter)
    {
        var d = Math.Max(16, ringDiameter);
        var size = Math.Max(18, (int)Math.Round(d * 0.90));
        var cx = ringCenterX - (int)Math.Round(d * 1.00);
        var cy = ringCenterY + (int)Math.Round(d * 0.98);
        return (cx - size / 2, cy - size / 2, size, size);
    }

    /// <summary>
    /// 初筛金环左下角小块是否像原神原生深蓝灰底白字 [F] 键帽：
    /// 需同时具备一定比例的深蓝灰键帽底（luma 35~125）与亮白字形笔画（luma ≥ 190，占比 2%~45%）。
    /// </summary>
    public static bool LooksLikeNativeKeycap(ReadOnlySpan<byte> bgra, int stride, int width, int height)
    {
        if (width < 12 || height < 12 || stride < width * 4 || bgra.Length < stride * height)
        {
            return false;
        }

        var total = width * height;
        var darkBg = 0;
        var whiteStroke = 0;

        for (var y = 0; y < height; y++)
        {
            var row = y * stride;
            for (var x = 0; x < width; x++)
            {
                var p = row + x * 4;
                var b = bgra[p];
                var g = bgra[p + 1];
                var r = bgra[p + 2];
                var luma = (b * 29 + g * 150 + r * 77) >> 8;

                if (luma >= 190 && Math.Abs(r - b) <= 45)
                {
                    whiteStroke++;
                }
                else if (luma is >= 35 and <= 125 && b >= r - 12)
                {
                    darkBg++;
                }
            }
        }

        return darkBg * 100 >= total * 18
            && whiteStroke * 100 >= total * 2
            && whiteStroke * 100 <= total * 45;
    }

    /// <summary>判断键帽小块 OCR 文本是否为原生 F 快捷键标识。</summary>
    public static bool IsNativeFKeycapText(string? ocrText)
    {
        var s = (ocrText ?? "").Trim();
        if (s.Length == 0 || s.Length > 3)
        {
            return false;
        }

        return s.IndexOf('F') >= 0 || s.IndexOf('f') >= 0;
    }
}
