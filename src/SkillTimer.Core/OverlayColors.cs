using System.Globalization;

namespace SkillTimer.Core;

/// <summary>
/// overlay 段的四组颜色：E/Q 的冷却（CD）与持续（DUR）各自独立选色相；
/// 透明度由 <see cref="Alpha"/> 统一控制（0~255）。
/// 颜色值支持 #RGB / #RRGGBB；#AARRGGBB 里的 alpha 不采用，统一走 Alpha。
/// 默认值取当前实际在用的数字颜色（E 红、Q 橙、持续蓝）。
/// </summary>
public sealed class OverlayColors
{
    public string ECd { get; set; } = "#FF4D4D";
    public string EDur { get; set; } = "#5CB5FF";
    public string QCd { get; set; } = "#FAB387";
    public string QDur { get; set; } = "#5CB5FF";

    /// <summary>四组颜色共用的透明度，0=全透明、255=不透明。</summary>
    public int Alpha { get; set; } = 255;

    public OverlayColors Clone() => new() { ECd = ECd, EDur = EDur, QCd = QCd, QDur = QDur, Alpha = Alpha };
}

public static class OverlayColor
{
    /// <summary>接受 #RGB / #RRGGBB / #AARRGGBB（# 可省，大小写都行）。</summary>
    public static bool TryParse(string? text, out byte a, out byte r, out byte g, out byte b)
    {
        a = 0xFF;
        r = g = b = 0;
        var raw = (text ?? "").Trim().TrimStart('#');

        if (raw.Length == 3)
        {
            raw = $"{raw[0]}{raw[0]}{raw[1]}{raw[1]}{raw[2]}{raw[2]}";
        }

        if (raw.Length == 8)
        {
            return byte.TryParse(raw[..2], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out a)
                   && byte.TryParse(raw.Substring(2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out r)
                   && byte.TryParse(raw.Substring(4, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out g)
                   && byte.TryParse(raw.Substring(6, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out b);
        }

        return raw.Length == 6
               && byte.TryParse(raw[..2], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out r)
               && byte.TryParse(raw.Substring(2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out g)
               && byte.TryParse(raw.Substring(4, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out b);
    }

    public static bool TryParse(string? text, out byte r, out byte g, out byte b)
        => TryParse(text, out _, out r, out g, out b);

    public static string Hex(byte a, byte r, byte g, byte b)
        => a == 0xFF ? $"#{r:X2}{g:X2}{b:X2}" : $"#{a:X2}{r:X2}{g:X2}{b:X2}";

    public static string Hex(byte r, byte g, byte b) => Hex(0xFF, r, g, b);

    public static string Normalize(string? text, string fallback)
    {
        return TryParse(text, out _, out var r, out var g, out var b) ? Hex(r, g, b) : fallback;
    }

    public static OverlayColors Normalized(OverlayColors? colors)
    {
        var d = new OverlayColors();

        return colors is null
            ? d
            : new OverlayColors
            {
                ECd = Normalize(colors.ECd, d.ECd),
                EDur = Normalize(colors.EDur, d.EDur),
                QCd = Normalize(colors.QCd, d.QCd),
                QDur = Normalize(colors.QDur, d.QDur),
                Alpha = Math.Clamp(colors.Alpha, 0, 255),
            };
    }

    /// <summary>非法颜色要响亮报出来（只警告并回落默认，不让整个配置起不来）。</summary>
    public static IReadOnlyList<string> Validate(OverlayColors? colors)
    {
        if (colors is null)
        {
            return ["overlay.colors 缺失，四组颜色按默认值显示"];
        }

        var d = new OverlayColors();
        var problems = new List<string>();

        Check("eCd", "E 冷却", colors.ECd, d.ECd);
        Check("eDur", "E 持续", colors.EDur, d.EDur);
        Check("qCd", "Q 冷却", colors.QCd, d.QCd);
        Check("qDur", "Q 持续", colors.QDur, d.QDur);

        if (colors.Alpha is < 0 or > 255)
        {
            problems.Add($"overlay.colors.alpha（统一透明度）={colors.Alpha} 超出 0~255，按 255 显示");
        }

        return problems;

        void Check(string key, string label, string? text, string fallback)
        {
            if (!TryParse(text, out _, out _, out _, out _))
            {
                problems.Add($"overlay.colors.{key}（{label}）写成「{text}」不认，按默认 {fallback} 显示");
            }
        }
    }

    /// <summary>RGB → HSV（h=0~360，s/v=0~1）。</summary>
    public static void RgbToHsv(byte r, byte g, byte b, out double h, out double s, out double v)
    {
        var rf = r / 255.0;
        var gf = g / 255.0;
        var bf = b / 255.0;
        var max = Math.Max(rf, Math.Max(gf, bf));
        var min = Math.Min(rf, Math.Min(gf, bf));
        var delta = max - min;

        v = max;
        s = max <= 0 ? 0 : delta / max;

        if (delta <= 0)
        {
            h = 0;
            return;
        }

        h = max == rf
            ? 60 * (((gf - bf) / delta) % 6)
            : max == gf
                ? 60 * (((bf - rf) / delta) + 2)
                : 60 * (((rf - gf) / delta) + 4);

        if (h < 0)
        {
            h += 360;
        }
    }

    /// <summary>HSV → RGB（h=0~360，s/v=0~1）。</summary>
    public static void HsvToRgb(double h, double s, double v, out byte r, out byte g, out byte b)
    {
        h = (h % 360 + 360) % 360;
        s = Math.Clamp(s, 0, 1);
        v = Math.Clamp(v, 0, 1);

        var c = v * s;
        var x = c * (1 - Math.Abs((h / 60) % 2 - 1));
        var m = v - c;
        var (rf, gf, bf) = h switch
        {
            < 60 => (c, x, 0.0),
            < 120 => (x, c, 0.0),
            < 180 => (0.0, c, x),
            < 240 => (0.0, x, c),
            < 300 => (x, 0.0, c),
            _ => (c, 0.0, x),
        };

        r = (byte)Math.Round((rf + m) * 255);
        g = (byte)Math.Round((gf + m) * 255);
        b = (byte)Math.Round((bf + m) * 255);
    }
}
