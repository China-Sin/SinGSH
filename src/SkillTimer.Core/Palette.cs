namespace SkillTimer.Core;

/// <summary>
/// Catppuccin Mocha 调色板（色值逐条取自 github.com/catppuccin/catppuccin 的官方 palette，不是凭印象配的）。
///
/// 这个类存在的理由不只是"放色值"，而是那条<b>用血换来的规则</b>：
/// <b>字色必须由底色算出来，不许手填。</b>本项目已经为此翻车两次 ——
/// 0.7.23 深色窗里给按钮设了浅色 Foreground，而 WPF 默认按钮模板把字色钉成黑色，浅字压浅底完全看不见（用户截图实锤）；
/// 0.7.28 做 HTML 对比页时又踩一次，Nord 的中蓝底配白字只有 4.03:1。
/// 所以这里把"挑黑字还是白字"做成一个函数，UI 侧一律调它，CoreTests 直接对着 WCAG 比值断言。
/// </summary>
public static class Palette
{
    public const string Crust = "#11111b";
    public const string Mantle = "#181825";
    public const string Base = "#1e1e2e";
    public const string Surface0 = "#313244";
    public const string Surface1 = "#45475a";
    public const string Surface2 = "#585b70";
    public const string Overlay0 = "#6c7086";
    public const string Text = "#cdd6f4";
    public const string Subtext0 = "#a6adc8";
    public const string Subtext1 = "#bac2de";

    public const string Blue = "#89b4fa";
    public const string Sapphire = "#74c7ec";
    public const string Lavender = "#b4befe";
    public const string Teal = "#94e2d5";
    public const string Green = "#a6e3a1";
    public const string Yellow = "#f9e2af";
    public const string Peach = "#fab387";
    public const string Red = "#f38ba8";
    public const string Maroon = "#eba0ac";
    public const string Mauve = "#cba6f7";
    public const string Flamingo = "#f2cdcd";

    /// <summary>两种"墨"：深字与浅字。取的是 Mocha 自己的 Crust 与白，避免纯黑纯白的生硬感。</summary>
    public const string InkDark = "#11111b";
    public const string InkLight = "#ffffff";

    /// <summary>WCAG 相对亮度（0=纯黑，1=纯白）。认 #rgb 与 #rrggbb，其它一律按 0 处理。</summary>
    public static double Luminance(string? hex)
    {
        var s = (hex ?? "").Trim();

        if (s.Length == 0)
        {
            return 0;
        }

        if (s[0] == '#')
        {
            s = s[1..];
        }

        if (s.Length == 3)
        {
            s = $"{s[0]}{s[0]}{s[1]}{s[1]}{s[2]}{s[2]}";
        }

        if (s.Length != 6 || !int.TryParse(s, System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture, out var n))
        {
            return 0;
        }

        return 0.2126 * Channel(n >> 16 & 0xFF) + 0.7152 * Channel(n >> 8 & 0xFF) + 0.0722 * Channel(n & 0xFF);
    }

    private static double Channel(int v8)
    {
        var v = v8 / 255.0;
        return v <= 0.03928 ? v / 12.92 : System.Math.Pow((v + 0.055) / 1.055, 2.4);
    }

    /// <summary>WCAG 对比度（1~21）。对称，且不关心谁亮谁暗。</summary>
    public static double Contrast(string? fore, string? back)
    {
        var a = Luminance(fore);
        var b = Luminance(back);
        return (System.Math.Max(a, b) + 0.05) / (System.Math.Min(a, b) + 0.05);
    }

    /// <summary>
    /// 这块底色上该用哪种墨。<b>不是"亮底用黑字"这种阈值猜法</b>，而是两种墨各算一次对比度、取高的那个 ——
    /// 中灰/中蓝这种"两头都不靠"的底（例：Nord 的 #5e81ac）用阈值会判错，实测错过一次。
    /// </summary>
    public static string TextOn(string? background)
        => Contrast(InkDark, background) >= Contrast(InkLight, background) ? InkDark : InkLight;

    /// <summary>正文级文字要求 ≥4.5:1（WCAG AA）。</summary>
    public const double BodyRatio = 4.5;

    /// <summary>
    /// 自检：这套颜色里所有"会被当底用"的档位，配上自动选出来的墨，对比度够不够正文用。
    /// 启动时打一条日志、离线用例直接断言它 —— 免得又等用户截图才发现"字看不见"。
    /// </summary>
    public static IReadOnlyList<string> Audit(IReadOnlyCollection<string> backgrounds, double need = BodyRatio)
    {
        var bad = new List<string>();

        foreach (var back in backgrounds)
        {
            var ink = TextOn(back);
            var ratio = Contrast(ink, back);

            if (ratio < need)
            {
                bad.Add($"{back} 上用 {ink} 只有 {ratio:0.00}:1（要求 ≥{need:0.##}）");
            }
        }

        return bad;
    }

    /// <summary>会被拿去当底的颜色（窗、面板、行、胶囊、主按钮）。</summary>
    public static IReadOnlyList<string> Surfaces { get; } =
        [Crust, Mantle, Base, Surface0, Surface1, Surface2, Overlay0, Blue, Sapphire, Lavender, Teal, Green, Yellow, Peach, Red, Maroon, Mauve, Flamingo, InkDark, InkLight];
}
