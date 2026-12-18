using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using SinGSH.Core;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;

namespace SinGSH;

/// <summary>
/// 自动拾取的“找提示”一步（2026-10-27 起）：**F 键模板匹配 → 键帽右侧紧裁单行 → Windows OCR/PP-OCR → 黑白名单**。
/// 正常模式只读键帽那一行，不再跑全区域三画法；测试模式（<c>--scan-prompt</c>）保留全区域，
/// 方便离线把所有行都打出来。模板缺失时自动退回旧的亮块判据。
/// </summary>
internal static class PromptScanner
{
    // 交互提示（单个物品名 / 右侧那列多物品）都在画面中央偏右。
    // 三张真机 3840×2160 截图量出来的范围：文字 x 0.60~0.67、F 键帽 x 0.574~0.594；
    // **纵向差别很大** —— 六件掉落顶行 0.33、四件齿轮顶行 0.26、单个鸟蛋约 0.44
    // （提示跟着世界里的物品位置走，不是固定锚点）。所以上边留到 0.20。
    // 左右只留到 0.55~0.75：再宽就会把左侧任务栏/战斗数字框进来，三遍 OCR 也更贵。
    internal const double KeycapBandLeftRatio = 0.02;
    internal const double KeycapBandWidthRatio = 0.18;
    internal const double TextOffsetKeycapWidthRatio = 1.75;

    private static volatile AutoPickScanRegion _region = AutoPickScanRegion.Default;

    /// <summary>应用开发者模式「自动拾取参数」调整后的识别总区，立即对下一次扫描生效。</summary>
    public static void ApplyRegion(AutoPickScanRegion? region)
    {
        _region = AutoPickScanRegion.Effective(region);
    }

    private static readonly Lazy<OcrEngine?> Engine = new(() => OcrEngine.TryCreateFromUserProfileLanguages());

    public static string UnavailableReason { get; private set; } = "";

    /// <summary>上一次键帽检测的读数，--scan-prompt 里打出来调阈值用。</summary>
    public static string KeycapDebug { get; private set; } = "";

    /// <summary>
    /// 抓屏缓冲复用。自动拾取空闲 40ms 一轮、快链 5ms 一轮，每轮都新建
    /// 「768×1339×4 ≈ 4.1MB 的 Bitmap + 同尺寸 byte[]」会直接把 LOH 当垃圾桶。
    /// 单缓冲 + busy 标志：同一时刻只借给一个调用方；真有并发就退化成私有分配。
    /// </summary>
    private sealed class CaptureSlot
    {
        public Bitmap? Bitmap;
        public byte[]? Pixels;
        public bool Busy;
    }

    private static readonly object CaptureGate = new();
    private static readonly CaptureSlot[] SharedSlots = [new(), new()];

    /// <summary>抓一块屏幕到 BGRA 字节。返回的缓冲要在用完后调用 <see cref="ReturnCapture"/>。</summary>
    private static (byte[] Pixels, int Stride, int SlotIndex) CaptureBgra(int x, int y, int w, int h)
    {
        Bitmap? bitmap = null;
        byte[]? sharedPixels = null;
        var slotIndex = -1;

        lock (CaptureGate)
        {
            // 优先匹配已有相同尺寸的空闲槽（键帽竖带与单行文字条尺寸不同，2 槽可完全消除每轮 Dispose/重分配）
            for (var i = 0; i < SharedSlots.Length; i++)
            {
                var s = SharedSlots[i];
                if (!s.Busy && s.Bitmap is not null && s.Bitmap.Width == w && s.Bitmap.Height == h)
                {
                    s.Busy = true;
                    bitmap = s.Bitmap;
                    sharedPixels = s.Pixels;
                    slotIndex = i;
                    break;
                }
            }

            if (slotIndex < 0)
            {
                for (var i = 0; i < SharedSlots.Length; i++)
                {
                    var s = SharedSlots[i];
                    if (!s.Busy)
                    {
                        s.Bitmap?.Dispose();
                        s.Bitmap = new Bitmap(w, h, PixelFormat.Format32bppArgb);
                        s.Pixels = new byte[w * h * 4];
                        s.Busy = true;
                        bitmap = s.Bitmap;
                        sharedPixels = s.Pixels;
                        slotIndex = i;
                        break;
                    }
                }
            }
        }

        bitmap ??= new Bitmap(w, h, PixelFormat.Format32bppArgb);

        try
        {
            var fastStride = w * 4;
            var fastNeed = fastStride * h;
            var fastPixels = sharedPixels is not null && sharedPixels.Length >= fastNeed
                ? sharedPixels
                : new byte[fastNeed];
            if (ScreenCapture.TryCopyRegionBgra(x, y, w, h, fastPixels, fastStride))
            {
                return (fastPixels, fastStride, slotIndex);
            }

            using (var g = Graphics.FromImage(bitmap))
            {
                g.CopyFromScreen(x, y, 0, 0, new Size(w, h), CopyPixelOperation.SourceCopy);
            }

            var data = bitmap.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);

            try
            {
                var stride = Math.Abs(data.Stride);
                var need = stride * h;
                var pixels = sharedPixels is not null && sharedPixels.Length >= need
                    ? sharedPixels
                    : new byte[need];
                Marshal.Copy(data.Scan0, pixels, 0, need);
                return (pixels, stride, slotIndex);
            }
            finally
            {
                bitmap.UnlockBits(data);
            }
        }
        catch
        {
            ReturnCapture(slotIndex);
            throw;
        }
        finally
        {
            if (slotIndex < 0)
            {
                bitmap.Dispose();
            }
        }
    }

    private static void ReturnCapture(int slotIndex)
    {
        if (slotIndex < 0 || slotIndex >= SharedSlots.Length)
        {
            return;
        }

        lock (CaptureGate)
        {
            SharedSlots[slotIndex].Busy = false;
        }
    }

    public readonly record struct Line(string Variant, string Text, string PpText, int X, int Y, int W, int H,
        bool Exact = false)
    {
        public string Best => PpText.Length > 0 ? PpText : Text;
    }

    /// <summary>WinMs / PpMs：这一轮里 Windows OCR 和 PP-OCR 各自花的毫秒（不含截图/键帽检测/预处理）。</summary>
    public readonly record struct Result(IReadOnlyList<Line> Lines, string? Hit, Line? HitLine, string? Error,
        int WinMs, int PpMs, KeycapProof? Proof = null);

    /// <summary>快速的“键帽还在不在”检查（只截图 + 键帽像素判定，不跑 OCR）。连按补刀用。</summary>
    public static bool QuickKeycap(int winX, int winY, int winW, int winH, double minScore,
        out (int x, int y, int w, int h) rect)
    {
        var (x, y, w, h) = RegionOf(winX, winY, winW, winH);
        rect = default;

        // 键帽只会出现在整区 2%~20% 宽那一条竖带里（X: 0.569~0.604）。
        var bandX = (int)(w * KeycapBandLeftRatio);
        var bandW = Math.Max(32, (int)(w * KeycapBandWidthRatio));

        var (pixels, stride, shared) = CaptureBgra(x + bandX, y, bandW, h);

        try
        {
            // F 键模板匹配；模板缺失时才退回旧的亮块判据。
            if (!TryFindKeycap(pixels, stride, bandW, h, 0, bandW, winH,
                    minScore, out var inBand))
            {
                return false;
            }

            rect = (inBand.x + bandX, inBand.y, inBand.w, inBand.h);
            return true;
        }
        finally
        {
            ReturnCapture(shared);
        }
    }

    /// <summary>
    /// 按下前复核：用**扫描时命中的 F 键帽位置**，重新截当前屏幕的文字条带。
    /// 优化：先做 <1ms 的亮字像素指纹比对（<see cref="KeycapProof.Same"/>）；如果文字条带亮字没变
    /// （没换行、没变成调查/烹饪），直接放行按 F，省掉 30~38ms 的二次 PP-OCR！
    /// 只有亮字像素真的变了（列表滑动或目标切换），才重跑一次 OCR 确认是否仍是目标物品。
    /// </summary>
    public static async Task<bool> ConfirmKeycap(int winX, int winY, int winW, int winH,
        string expected, (int x, int y, int w, int h) keycap, bool preferPp,
        IReadOnlyList<string> whitelist, IReadOnlyList<string> blacklist,
        KeycapProof? expectedProof = null)
    {
        if (string.IsNullOrWhiteSpace(expected))
        {
            return false;
        }

        var engine = Engine.Value;

        if (engine is null)
        {
            return false;
        }

        var (regionX, regionY, regionW, regionH) = RegionOf(winX, winY, winW, winH);

        bool Matches(string? text)
        {
            if (string.IsNullOrWhiteSpace(text) || PromptMatcher.Blocked(text, blacklist))
            {
                return false;
            }

            var match = PromptMatcher.Match(text, whitelist)
                ?? PromptMatcher.MatchFuzzy(text, whitelist, blacklist);

            if (string.Equals(match, expected, StringComparison.Ordinal))
            {
                return true;
            }

            // 两行同名物品紧挨着时，文字条带会把「日落果」读成「日落果日落果」。
            // Match 因多出字符拒绝；这里允许包含 expected，但长度最多 2 倍，避免整句对话混进来。
            var cleaned = PromptMatcher.Clean(text);
            var wanted = PromptMatcher.Clean(expected);
            return wanted.Length > 0
                   && cleaned.Contains(wanted, StringComparison.Ordinal)
                   && cleaned.Length <= wanted.Length * 2 + 2;
        }

        // 用扫描时的键帽位置读一次文字条带；失败直接下一帧，不重抓全区域。
        var textRect = KeycapTextRect(regionW, regionH, keycap);

        if (textRect.w < 20 || textRect.h < 10)
        {
            return false;
        }

        var ocrFrameProof = default(KeycapProof);
        var ocrMatched = false;

        var (pixels, stride, shared) = CaptureBgra(regionX + textRect.x, regionY + textRect.y, textRect.w, textRect.h);

        try
        {
            ocrFrameProof = CaptureTextProof(pixels, stride, textRect.w, textRect.h);

            // 快速通道：和扫描时抓到的文字核心区指纹比对（耗时 <1ms）；没变化直接放行，无需再跑 30ms PP-OCR。
            if (expectedProof is { } prev && KeycapProof.Same(prev, ocrFrameProof))
            {
                return true;
            }

            if (stride != textRect.w * 4)
            {
                var tight = new byte[textRect.w * textRect.h * 4];

                for (var row = 0; row < textRect.h; row++)
                {
                    Buffer.BlockCopy(pixels, row * stride, tight, row * textRect.w * 4, textRect.w * 4);
                }

                pixels = tight;
            }

            if (preferPp)
            {
                // 扫描本来就是 PP 认出来的（Windows 读不出），复核先 PP；Windows 只作兜底。
                ocrMatched = Matches(PpOcr.Read(pixels, textRect.w * 4, textRect.w, textRect.h))
                             || Matches(await RecognizeWindowsCrop(engine, pixels, textRect.w, textRect.h));
            }
            else
            {
                ocrMatched = Matches(await RecognizeWindowsCrop(engine, pixels, textRect.w, textRect.h))
                             || Matches(PpOcr.Read(pixels, textRect.w * 4, textRect.w, textRect.h));
            }
        }
        finally
        {
            ReturnCapture(shared);
        }

        if (!ocrMatched)
        {
            return false;
        }

        // 终检：OCR 耗时 6~32ms，期间物品可能已消失、黑名单/地脉花可能已顶上 F 键位。
        // 按 F 前最后 <1ms 再抓一次当前文字条快照，和送进 OCR 的那一帧比对亮字指纹：变了直接拦截不按。
        var (finalPixels, finalStride, finalShared) = CaptureBgra(
            regionX + textRect.x, regionY + textRect.y, textRect.w, textRect.h);

        try
        {
            var finalProof = CaptureTextProof(finalPixels, finalStride, textRect.w, textRect.h);
            return KeycapProof.Same(ocrFrameProof, finalProof);
        }
        finally
        {
            ReturnCapture(finalShared);
        }
    }

    /// <summary>
    /// 已知 F 键帽坐标（由 <see cref="QuickKeycap"/> 刚定位出来）时的极速单行扫描：
    /// 只截取键帽右侧那一小条文字区（约 0.12MB，而不是整区 4.1MB），不再重复找 F 键帽，
    /// 单次截图 + 定位直接省掉 12~18ms，同时附带整条文字带的亮字指纹供 <see cref="ConfirmKeycap"/> 快速复核。
    /// </summary>
    public static async Task<Result> ScanAtKeycap(int winX, int winY, int winW, int winH,
        (int x, int y, int w, int h) keycap,
        IReadOnlyList<string> whitelist, IReadOnlyList<string> blacklist,
        bool allowPp = true)
    {
        var engine = Engine.Value;

        if (engine is null)
        {
            var langs = string.Join(",", OcrEngine.AvailableRecognizerLanguages.Select(l => l.LanguageTag));
            UnavailableReason = $"系统没有可用的 OCR 语言包（识别语言：{(langs.Length == 0 ? "无" : langs)}）";
            return new Result([], null, null, UnavailableReason, 0, 0);
        }

        var (regionX, regionY, regionW, regionH) = RegionOf(winX, winY, winW, winH);
        var textRect = KeycapTextRect(regionW, regionH, keycap);

        if (textRect.w < 20 || textRect.h < 10)
        {
            return new Result([], null, null, null, 0, 0);
        }

        var (pixels, stride, shared) = CaptureBgra(regionX + textRect.x, regionY + textRect.y, textRect.w, textRect.h);
        var lines = new List<Line>();
        var win = new Stopwatch();
        var pp = new Stopwatch();

        try
        {
            if (stride != textRect.w * 4)
            {
                var tight = new byte[textRect.w * textRect.h * 4];

                for (var row = 0; row < textRect.h; row++)
                {
                    Buffer.BlockCopy(pixels, row * stride, tight, row * textRect.w * 4, textRect.w * 4);
                }

                pixels = tight;
                stride = textRect.w * 4;
            }

            string? AddBand(string variant, string? text)
            {
                if (string.IsNullOrWhiteSpace(text))
                {
                    return null;
                }

                var exact = PromptMatcher.Blocked(text, blacklist)
                    ? null
                    : PromptMatcher.Match(text, whitelist);
                var hit = exact ?? PromptMatcher.MatchFuzzy(text, whitelist, blacklist);

                var entry = new Line(variant, text, text, keycap.x, keycap.y, keycap.w, keycap.h,
                    exact is not null);
                lines.Add(entry);
                return hit;
            }

            win.Start();
            var bandText = await RecognizeWindowsCrop(engine, pixels, textRect.w, textRect.h);
            win.Stop();
            var bandHit = AddBand("键帽区Win", bandText);

            if (bandHit is not null)
            {
                var proof = CaptureTextProof(pixels, stride, textRect.w, textRect.h);
                return new Result(lines, bandHit, lines[^1], null,
                    (int)win.ElapsedMilliseconds, (int)pp.ElapsedMilliseconds, proof);
            }

            if (allowPp)
            {
                pp.Start();
                var ppText = PpOcr.Read(pixels, stride, textRect.w, textRect.h);
                pp.Stop();

                if (!string.IsNullOrWhiteSpace(ppText) && ppText != bandText)
                {
                    bandHit = AddBand("键帽区PP", ppText);

                    if (bandHit is not null)
                    {
                        var proof = CaptureTextProof(pixels, stride, textRect.w, textRect.h);
                        return new Result(lines, bandHit, lines[^1], null,
                            (int)win.ElapsedMilliseconds, (int)pp.ElapsedMilliseconds, proof);
                    }
                }
            }

            return new Result(lines, null, null, null,
                (int)win.ElapsedMilliseconds, (int)pp.ElapsedMilliseconds, null);
        }
        finally
        {
            ReturnCapture(shared);
        }
    }

    /// <summary>交互提示那块区域在给定窗口矩形里的像素位置（扫描和离线探针共用，自动兼容 16:9 / 21:9 / 16:10）。</summary>
    public static (int x, int y, int w, int h) RegionOf(int winX, int winY, int winW, int winH)
    {
        var (rx, ry, rw, rh) = _region.ResolveLocal(winW, winH);
        return (winX + (int)Math.Round(rx),
            winY + (int)Math.Round(ry),
            Math.Max(32, (int)Math.Round(rw)),
            Math.Max(32, (int)Math.Round(rh)));
    }

    /// <summary>
    /// 扫一次。命中返回 <see cref="Result.Hit"/>（白名单里那一项）和对应行；
    /// 测试模式（<paramref name="testMode"/> = true）会保留所有文本行并把两种画法都跑一遍，方便看日志。
    /// </summary>
    public static async Task<Result> Scan(int winX, int winY, int winW, int winH, bool testMode,
        IReadOnlyList<string> whitelist, IReadOnlyList<string> blacklist,
        Func<KeycapProof?, bool>? fullRegionAllowed = null,
        double fMatchThreshold = TemplateKeycap.StrongThreshold,
        bool allowPp = true)
    {
        var (x, y, w, h) = RegionOf(winX, winY, winW, winH);
        var (pixels, stride, shared) = CaptureBgra(x, y, w, h);

        try
        {
            // 这块缓冲要一直用到 ScanPixels 里的逐行 OCR 结束，所以 Return 放在最外层。
            return await ScanPixels(pixels, stride, w, h, testMode, whitelist, blacklist,
                fullRegionAllowed, winH, fMatchThreshold, allowPp);
        }
        finally
        {
            ReturnCapture(shared);
        }
    }

    /// <summary>
    /// 对已抓好的像素跑识别 + 判定。抽出来是为了 <c>--scan-prompt 截图.png</c> 离线自检
    /// 能走**和上线完全同一份逻辑**，而不是探针另写一套。
    /// </summary>
    public static async Task<Result> ScanPixels(byte[] pixels, int stride, int w, int h, bool testMode,
        IReadOnlyList<string> whitelist, IReadOnlyList<string> blacklist,
        Func<KeycapProof?, bool>? fullRegionAllowed = null, int windowHeight = 0,
        double fMatchThreshold = TemplateKeycap.StrongThreshold, bool allowPp = true)
    {
        var engine = Engine.Value;

        if (engine is null)
        {
            var langs = string.Join(",", OcrEngine.AvailableRecognizerLanguages.Select(l => l.LanguageTag));
            UnavailableReason = $"系统没有可用的 OCR 语言包（识别语言：{(langs.Length == 0 ? "无" : langs)}）";
            return new Result([], null, null, UnavailableReason, 0, 0);
        }

        if (stride != w * 4)
        {
            var tight = new byte[w * h * 4];

            for (var row = 0; row < h; row++)
            {
                Buffer.BlockCopy(pixels, row * stride, tight, row * w * 4, w * 4);
            }

            pixels = tight;
            stride = w * 4;
        }

        var lines = new List<Line>();
        var entries = new List<(Line Line, string? Hit)>();

        // **没有 F 键帽就不做 OCR**：交互提示必定带一个 F 键帽，没它说明画面里没有可交互提示。
        // 键帽用模板匹配（兼容透明度/天气/背景）；模板缺失时才退回旧的亮块判据。
        (int x, int y, int w, int h) keycap = default;

        if (!testMode)
        {
            if (!TryFindKeycap(pixels, stride, w, h, (int)(w * 0.04), Math.Max(32, (int)(w * 0.24)),
                    windowHeight, fMatchThreshold, out keycap))
            {
                return new Result([], null, null, null, 0, 0);
            }
        }
        else
        {
            KeycapDebug = "test-mode";
        }

        // 正常模式下，顶行必须锚定键帽的 Y；测试模式没有键帽，退回“最高的行”。
        int? anchorY = keycap.w > 0 ? keycap.y : null;
        KeycapProof? proof = null;
        var ocrRect = keycap.w > 0 ? KeycapTextRect(w, h, keycap) : default;

        // 只截“文字 ROI”做按下前复核：不含物品图标、半透明行背景和行右侧背景。
        // Windows OCR 命中时用词框进一步收紧；PP 命中时用整条 OCR 文字带（OCR 不受背景影响，避免切字）。
        KeycapProof? CaptureProof((int x, int y, int w, int h) r)
        {
            if (r.w < 20 || r.h < 10)
            {
                return null;
            }

            var x = Math.Clamp(r.x, 0, w - 1);
            var y = Math.Clamp(r.y, 0, h - 1);
            var x2 = Math.Clamp(r.x + r.w, x + 1, w);
            var y2 = Math.Clamp(r.y + r.h, y + 1, h);

            return x2 - x >= 20 && y2 - y >= 10
                ? KeycapProof.Capture(pixels, stride, x, y, x2 - x, y2 - y)
                : null;
        }

        // 键帽那一行的文字：加进结果并按白/黑名单判定，返回命中的白名单项。
        string? AddBand(string variant, string? text)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                return null;
            }

            // 键帽行用**容错匹配**：OCR 常把最后一个字读错（纽→幺/红），
            // 等长、只差 1 个字、首字对、且唯一命中才算；避免为了这点误差退回 150ms 的全区域扫描。
            var exact = PromptMatcher.Blocked(text, blacklist)
                ? null
                : PromptMatcher.Match(text, whitelist);
            var hit = exact ?? PromptMatcher.MatchFuzzy(text, whitelist, blacklist);

            var entry = new Line(variant, text, text, keycap.x, keycap.y, keycap.w, keycap.h,
                exact is not null);
            lines.Add(entry);
            entries.Add((entry, hit));
            return hit;
        }

        var win = new Stopwatch();
        var pp = new Stopwatch();

        try
        {
            // **先只读键帽右边那一行**：Windows OCR（小条带，快且对游戏字体更准）→ PP-OCR。
            // 顶行命中就立刻按，不用跑全区域三遍 —— 路过时每一毫秒都影响还在不在范围里。
            if (!testMode && keycap.w > 0)
            {
                win.Start();
                var (bandText, textBounds) = await ReadKeycapWindows(engine, pixels, w, h, keycap);
                win.Stop();
                var bandHit = AddBand("键帽区Win", bandText);

                if (bandHit is not null)
                {
                    // 用 OCR 词框做 proof：复核只看文字，不把图标/背景算进去。
                    proof = CaptureProof(textBounds ?? ocrRect);

                    return new Result(lines, bandHit, lines[^1], null,
                        (int)win.ElapsedMilliseconds, (int)pp.ElapsedMilliseconds, proof);
                }

                if (allowPp)
                {
                    pp.Start();
                    var ppText = ReadKeycapPrompt(pixels, w, h, keycap);
                    pp.Stop();

                    // PP 没有词框，用整条 OCR 文字带；复审仍然是 OCR，不会比较背景像素。
                    proof = CaptureProof(ocrRect);

                    if (!string.IsNullOrWhiteSpace(ppText) && ppText != bandText)
                    {
                        bandHit = AddBand("键帽区PP", ppText);

                        if (bandHit is not null)
                        {
                            return new Result(lines, bandHit, lines[^1], null,
                                (int)win.ElapsedMilliseconds, (int)pp.ElapsedMilliseconds, proof);
                        }
                    }
                }
            }

            // 只做键帽右侧紧裁单行：这一行没命中就结束，不再跑全区域 Raw/Light/White 三遍。
            // 这是 2026-10-27 用户指定的行为（F 键模板 + 单行 OCR），速度从 200~350ms 降到几十毫秒。
            // 测试模式（--scan-prompt）才往下走全区域三画法，方便离线把所有行都打出来。
            if (!testMode)
            {
                return new Result(lines, null, null, null,
                    (int)win.ElapsedMilliseconds, (int)pp.ElapsedMilliseconds, proof);
            }

            // 原样 + 亮字掩膜先跑。六件掉落/四件齿轮这两张真机截图靠它们就能读出全部行。
            foreach (var variant in new[] { OcrPreprocess.Raw, OcrPreprocess.Light })
            {
                win.Start();
                var result = await Recognize(engine, pixels, w, h, variant);
                win.Stop();
                AddLines(lines, entries, pixels, stride, result, variant, testMode, whitelist, blacklist, pp);
            }

            // 测试模式再跑白字阈值（固定亮度切黑白）。
            var white = WhiteMask(pixels);
            win.Start();
            var whiteResult = await Recognize(engine, pixels, w, h, WhiteVariant, white);
            win.Stop();
            AddLines(lines, entries, pixels, stride, whiteResult, WhiteVariant, testMode, whitelist, blacklist, pp);

            // F 只作用于列表最上面那一行：所有画法读到的行合起来、**锚定键帽那一行**，命中才按。
            return TopRow(entries, anchorY) is { Hit: not null } top
                ? new Result(lines, top.Hit, top.Line, null,
                    (int)win.ElapsedMilliseconds, (int)pp.ElapsedMilliseconds, proof)
                : new Result(lines, null, null, null,
                    (int)win.ElapsedMilliseconds, (int)pp.ElapsedMilliseconds, proof);
        }
        catch (Exception e)
        {
            return new Result(lines, null, null, "OCR 失败：" + e.Message,
                (int)win.ElapsedMilliseconds, (int)pp.ElapsedMilliseconds);
        }
    }

    private const string WhiteVariant = "白字阈值";

    private static void AddLines(List<Line> lines, List<(Line Line, string? Hit)> entries,
        byte[] pixels, int stride, List<OcrLine> ocrLines, string variant, bool testMode,
        IReadOnlyList<string> whitelist, IReadOnlyList<string> blacklist, Stopwatch ppSw)
    {
        foreach (var line in ocrLines)
        {
            if (!testMode && !LooksLikePrompt(line.Text))
            {
                continue;
            }

            var hit = AddLine(lines, pixels, stride, line, variant, testMode, whitelist, blacklist, ppSw);
            entries.Add((lines[^1], hit));
        }
    }

    /// <summary>
    /// 找 F 键帽：优先模板匹配，模板缺失才退回旧的亮块判据。
    /// 返回坐标相对传入的像素缓冲，调用方自己加捕获偏移。
    /// </summary>
    private static bool TryFindKeycap(byte[] pixels, int stride, int w, int h, int searchX, int searchW,
        int windowHeight, double minScore, out (int x, int y, int w, int h) keycap)
    {
        if (TemplateKeycap.Shared is { } tpl)
        {
            if (tpl.TryFind(pixels, stride, searchX, searchW, h, windowHeight, minScore, out var r, out var score))
            {
                keycap = (r.X, r.Y, r.Width, r.Height);
                var weak = score < TemplateKeycap.StrongThreshold;
                KeycapDebug = $"{(weak ? "template-weak" : "template-hit")}={score:0.00} "
                              + $"@({r.X},{r.Y}) {r.Width}x{r.Height}";
                return true;
            }

            keycap = default;
            KeycapDebug = $"template-miss={score:0.00}";
            return false;
        }

        // 模板缺失：整区扫 4%~28%；QuickKeycap 只抓了那一条带时扫整条。
        return searchX == 0 && searchW == w
            ? HasPromptKeycap(pixels, w, h, out keycap, 0.0, 1.0, 0.0, 1.0)
            : HasPromptKeycap(pixels, w, h, out keycap);
    }

    /// <summary>
    /// <c>--fkey-file 截图.png [--window-height 2160]</c>：离线看 F 模板匹配到哪、分数多少，
    /// 并把框画到同目录的 `.fkey.png` 上。换分辨率/UI 缩放后先用它验模板。
    /// </summary>
    public static string ProbeFKey(string path, int windowHeight)
    {
        if (TemplateKeycap.Shared is not { } tpl)
        {
            return "F 键模板缺失：assets/fkey.png（放回去再试，或先用 --scan-prompt）";
        }

        using var source = new Bitmap(path);
        using var bmp = new Bitmap(source.Width, source.Height, PixelFormat.Format32bppArgb);

        using (var g = Graphics.FromImage(bmp))
        {
            g.DrawImage(source, 0, 0, source.Width, source.Height);
        }

        var rect = new Rectangle(0, 0, bmp.Width, bmp.Height);
        var data = bmp.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        var stride = Math.Abs(data.Stride);
        var pixels = new byte[stride * bmp.Height];

        try
        {
            Marshal.Copy(data.Scan0, pixels, 0, pixels.Length);
        }
        finally
        {
            bmp.UnlockBits(data);
        }

        var ok = tpl.TryFind(pixels, stride, 0, bmp.Width, bmp.Height, windowHeight,
            0.99, out var hit, out var score);

        using (var g = Graphics.FromImage(bmp))
        using (var pen = new Pen(Color.FromArgb(0xFF, 0x3B, 0x30), 3))
        {
            if (ok)
            {
                g.DrawRectangle(pen, hit);
            }
        }

        var outPath = path + ".fkey.png";
        bmp.Save(outPath, ImageFormat.Png);

        return ok
            ? $"F 键模板 @({hit.X},{hit.Y}) {hit.Width}x{hit.Height} score={score:0.000}（窗口高 {windowHeight}）→ {outPath}"
            : $"没匹配到 F 键（最高 score={score:0.000}，窗口高 {windowHeight}）→ {outPath}";
    }

    /// <summary>
    /// 找 F 键帽：交互提示左边那个亮色小方块。裁剪区左缘 0~35% 宽、整高搜索。
    /// 判据是“亮 + 紧凑成块 + 近似方形”，不是找某个固定像素 —— 键帽的纵向位置随掉落物位置变。
    /// 找不到就当画面里没有交互提示，直接跳过 OCR（空闲时最贵的一步）。
    /// </summary>
    private static bool HasPromptKeycap(byte[] bgra, int w, int h,
        out (int x, int y, int w, int h) rect,
        double fromRatio = 0.04, double toRatio = 0.28, double minRatio = 0.05, double maxRatio = 0.25)
    {
        const double bright = 215;
        // 键帽实测固定在裁剪区 11%~14% 宽；只扫 4%~28%，比原来 0~35% 少约 30% 的像素，
        // 单次键帽检查压到 ~5-10ms，空闲采样才能提到 40ms。
        // QuickKeycap 只抓了这一条带时传 fromRatio=0/toRatio=1，左右闸按原比例换算后传进来。
        var fromX = (int)(w * fromRatio);
        var toX = (int)(w * toRatio);
        var minSide = Math.Max(28, h / 37);   // 裁剪高 1339 → 36px；1080 档 → 28px
        rect = default;
        var cell = Math.Max(2, h / 540);          // 2160 → 4px，1080 → 2px
        var gw = Math.Max(1, (toX - fromX) / cell);
        var gh = Math.Max(1, h / cell);
        var mask = new bool[gw * gh];

        // 按 cell 分块：块里一半以上是亮像素才算“亮块”。键帽是实心亮块，衣服/灯光会被切成别的形状。
        for (var gy = 0; gy < gh; gy++)
        {
            for (var gx = 0; gx < gw; gx++)
            {
                var lit = 0;
                var total = 0;

                for (var dy = 0; dy < cell; dy++)
                {
                    var row = (gy * cell + dy) * w * 4;

                    for (var dx = 0; dx < cell; dx++)
                    {
                        var o = row + (fromX + gx * cell + dx) * 4;
                        var lum = 0.114 * bgra[o] + 0.587 * bgra[o + 1] + 0.299 * bgra[o + 2];
                        total++;

                        if (lum >= bright)
                        {
                            lit++;
                        }
                    }
                }

                mask[gy * gw + gx] = total > 0 && lit * 2 >= total;
            }
        }

        // 连通块里找“紧凑、近似方形、实心”的那一块。
        var seen = new bool[mask.Length];
        var queue = new Queue<int>();
        KeycapDebug = "no-blob";

        for (var start = 0; start < mask.Length; start++)
        {
            if (!mask[start] || seen[start])
            {
                continue;
            }

            seen[start] = true;
            queue.Clear();
            queue.Enqueue(start);

            int x0 = int.MaxValue, x1 = -1, y0 = int.MaxValue, y1 = -1, count = 0;

            while (queue.Count > 0)
            {
                var index = queue.Dequeue();
                var cx = index % gw;
                var cy = index / gw;
                count++;
                if (cx < x0) x0 = cx;
                if (cx > x1) x1 = cx;
                if (cy < y0) y0 = cy;
                if (cy > y1) y1 = cy;

                void Visit(int nx, int ny)
                {
                    if (nx < 0 || ny < 0 || nx >= gw || ny >= gh)
                    {
                        return;
                    }

                    var ni = ny * gw + nx;

                    if (mask[ni] && !seen[ni])
                    {
                        seen[ni] = true;
                        queue.Enqueue(ni);
                    }
                }

                Visit(cx - 1, cy);
                Visit(cx + 1, cy);
                Visit(cx, cy - 1);
                Visit(cx, cy + 1);
            }

            var bw = (x1 - x0 + 1) * cell;
            var bh = (y1 - y0 + 1) * cell;
            var bx = fromX + x0 * cell;
            var fill = (double)count / Math.Max(1, (x1 - x0 + 1) * (y1 - y0 + 1));
            var aspect = (double)bw / Math.Max(1, bh);

            // 真键帽实测 82×66；**淡入中的帧 fill 只有 0.78**（0.7.152 日志 18:54:41.477 实锤），
            // 门槛 0.82 会把它拒掉、晚 180ms 才按。收到 0.72：淡入帧能过，x 4%~28% 的约束仍挡边缘噪声。
            if (bw >= minSide && bw <= 180 && bh >= minSide && bh <= 180
                && bx >= w * minRatio && bx <= w * maxRatio
                && fill >= 0.72 && aspect is >= 0.6 and <= 1.6)
            {
                KeycapDebug = $"blob={bw}x{bh} @({bx},{y0 * cell}) fill={fill:F2} aspect={aspect:F2}";
                rect = (bx, y0 * cell, bw, bh);
                return true;
            }

            if (count > 20 && KeycapDebug == "no-blob")
            {
                KeycapDebug = $"reject={bw}x{bh} @({bx},{y0 * cell}) fill={fill:F2} count={count}";
            }
        }

        return false;
    }

    /// <summary>
    /// 三种画法都没读到行时的兜底：**按 F 键帽的位置**切键帽右边那条文字带，直接跑 PP-OCR。
    /// 提示淡入/移动时 Windows OCR 常见整块读空，PP 对游戏字体更稳；一次只读一行，成本可控。
    /// </summary>
    /// <summary>键帽右边那条文字带的矩形（PP 和 Windows OCR 共用同一块）。</summary>
    private static (int x, int y, int w, int h) KeycapTextRect(int w, int h,
        (int x, int y, int w, int h) keycap)
    {
        // 跳过 F 键帽、小三角与物品图标/数量角标（实测文字起点在键帽右缘再往右 ~2.0 个键帽宽，留 1.75 倍保底不切首字）。
        var offset = Math.Max(12, (int)Math.Round(keycap.w * TextOffsetKeycapWidthRatio));
        var x = keycap.x + keycap.w + offset;
        var y = Math.Max(0, keycap.y + 2);

        // **紧裁单行**：高度只给键帽那么高，不带入上下行；宽度一直吃到总区右边缘（X=0.760），覆盖最长物品名。
        var cw = Math.Max(0, w - x);
        var ch = Math.Max(0, Math.Min(h - y, keycap.h));
        return (x, y, cw, ch);
    }

    /// <summary>
    /// 提取文字条核心区的字形指纹：只取左侧 36%（前 2~3 个汉字，处于深色胶囊保护内）与纵向中段 70%，
    /// 排除短物品名（如「鸟蛋」）右侧无胶囊遮挡的亮水/天空背景，防止移动或飞行时被背景晃动误杀复核。
    /// </summary>
    private static KeycapProof CaptureTextProof(byte[] pixels, int stride, int w, int h)
    {
        var pw = Math.Max(20, Math.Min(w, (int)Math.Round(w * 0.36)));
        var py = Math.Max(0, (int)Math.Round(h * 0.15));
        var ph = Math.Max(10, Math.Min(h - py, (int)Math.Round(h * 0.70)));
        return KeycapProof.Capture(pixels, stride, 0, py, pw, ph);
    }

    private static byte[]? Crop(byte[] bgra, int w, int h, (int x, int y, int w, int h) rect)
    {
        if (rect.w < 20 || rect.h < 10 || rect.x < 0 || rect.y < 0)
        {
            return null;
        }

        var crop = new byte[rect.w * rect.h * 4];

        for (var row = 0; row < rect.h; row++)
        {
            Buffer.BlockCopy(bgra, (rect.y + row) * w * 4 + rect.x * 4, crop, row * rect.w * 4, rect.w * 4);
        }

        return crop;
    }

    /// <summary>键帽那一行直接喂 Windows OCR：小条带、比 PP 快，游戏字体也读得准。</summary>
    private static async Task<(string? Text, (int x, int y, int w, int h)? Bounds)> ReadKeycapWindows(
        OcrEngine engine, byte[] bgra, int w, int h, (int x, int y, int w, int h) keycap)
    {
        var rect = KeycapTextRect(w, h, keycap);

        if (Crop(bgra, w, h, rect) is not { } crop)
        {
            return (null, null);
        }

        using var bitmap = SoftwareBitmap.CreateCopyFromBuffer(crop.AsBuffer(), BitmapPixelFormat.Bgra8,
            rect.w, rect.h, BitmapAlphaMode.Premultiplied);
        var result = await engine.RecognizeAsync(bitmap);
        var text = string.Concat(result.Lines.Select(l => l.Text));

        if (string.IsNullOrWhiteSpace(text))
        {
            return (null, null);
        }

        // 词框相对裁剪图；并集后加上边距，作为“只含文字”的复核 ROI。
        double x0 = double.MaxValue, y0 = double.MaxValue, x1 = double.MinValue, y1 = double.MinValue;
        var any = false;

        foreach (var line in result.Lines)
        {
            foreach (var word in line.Words)
            {
                var r = word.BoundingRect;

                if (r.Width <= 0 || r.Height <= 0)
                {
                    continue;
                }

                x0 = Math.Min(x0, r.X);
                y0 = Math.Min(y0, r.Y);
                x1 = Math.Max(x1, r.X + r.Width);
                y1 = Math.Max(y1, r.Y + r.Height);
                any = true;
            }
        }

        if (!any)
        {
            return (text, null);
        }

        const int pad = 10;
        var bx = Math.Max(rect.x, (int)Math.Floor(x0) - pad);
        var by = Math.Max(rect.y, (int)Math.Floor(y0) - pad);
        var bx2 = Math.Min(rect.x + rect.w, (int)Math.Ceiling(x1) + pad);
        var by2 = Math.Min(rect.y + rect.h, (int)Math.Ceiling(y1) + pad);

        return bx2 - bx >= 20 && by2 - by >= 10
            ? (text, (bx, by, bx2 - bx, by2 - by))
            : (text, null);
    }

    private static async Task<string?> RecognizeWindowsCrop(OcrEngine engine, byte[] crop, int w, int h)
    {
        var len = w * h * 4;
        using var bitmap = SoftwareBitmap.CreateCopyFromBuffer(crop.AsBuffer(0, len), BitmapPixelFormat.Bgra8,
            w, h, BitmapAlphaMode.Premultiplied);
        var result = await engine.RecognizeAsync(bitmap);
        var text = string.Concat(result.Lines.Select(l => l.Text));
        return string.IsNullOrWhiteSpace(text) ? null : text;
    }

    private static string? ReadKeycapPrompt(byte[] bgra, int w, int h, (int x, int y, int w, int h) keycap)
    {
        var rect = KeycapTextRect(w, h, keycap);

        if (Crop(bgra, w, h, rect) is not { } crop)
        {
            return null;
        }

        var text = PpOcr.Read(crop, rect.w * 4, rect.w, rect.h);
        return string.IsNullOrWhiteSpace(text) ? null : text;
    }

    /// <summary>固定亮度阈值：亮的算笔画（黑）、其余涂白 ⇒ 白字提示变成黑字白底。</summary>
    private static byte[] WhiteMask(byte[] bgra, double cut = 168)
    {
        var outPx = new byte[bgra.Length];

        for (var i = 0; i < bgra.Length / 4; i++)
        {
            var o = i * 4;
            var lum = 0.114 * bgra[o] + 0.587 * bgra[o + 1] + 0.299 * bgra[o + 2];
            var v = (byte)(lum >= cut ? 0 : 255);
            outPx[o] = v;
            outPx[o + 1] = v;
            outPx[o + 2] = v;
            outPx[o + 3] = 255;
        }

        return outPx;
    }

    /// <summary>
    /// 取**键帽所在那一行**（不论命中与否）。两套画法可能各读到同一行（Y 差几像素），
    /// 所以把 Y 最接近顶部的前几行算作同一行：其中任意一行命中都算顶行命中。
    ///
    /// **必须锚定键帽的 Y**：如果顶行是「调查」而 OCR 没读出来，旧逻辑会拿下面那行掉落当顶行，
    /// 按 F 后游戏执行的却是顶行的「调查」（用户 2026-10-20 实测）。锚定后，键帽那一行没有
    /// 白名单命中就什么都不按，下面的行再像也不按。
    /// </summary>
    private static (Line Line, string? Hit)? TopRow(List<(Line Line, string? Hit)> entries, int? anchorY = null)
    {
        var pool = anchorY is { } y
            ? entries.Where(e => Math.Abs(e.Line.Y - y) <= 60).ToList()
            : entries;

        if (pool.Count == 0)
        {
            return null;
        }

        var topY = pool.Min(e => e.Line.Y);
        var row = pool.Where(e => e.Line.Y <= topY + 24).ToList();
        return row.FirstOrDefault(e => e.Hit is not null) is { Hit: not null } hit ? hit : row[0];
    }

    /// <summary>PP-OCR 复核这一行并追加到结果里；命中黑白名单时返回命中的白名单项。</summary>
    private static string? AddLine(List<Line> lines, byte[] rawPixels, int stride, OcrLine line, string variant,
        bool testMode, IReadOnlyList<string> whitelist, IReadOnlyList<string> blacklist, Stopwatch ppSw)
    {
        // **Windows OCR 先比**：命中就不再跑 PP。PP 是逐行最慢的一步（真机实测十几行会让一轮扫描超过 1 秒）。
        // 只有 Windows OCR 读错/读漏时才让 PP 复核（「褪色红绸」被读成「褪色红维」这类）。
        if (!testMode)
        {
            var rawEntry = new Line(variant, line.Text, "", line.X, line.Y, line.W, line.H);

            if (PromptMatcher.Blocked(line.Text, blacklist))
            {
                lines.Add(rawEntry);
                return null;
            }

            var rawHit = PromptMatcher.Match(line.Text, whitelist);

            if (rawHit is not null)
            {
                lines.Add(rawEntry);
                return rawHit;
            }
        }

        ppSw.Start();
        var pp = ReadPp(rawPixels, stride, line.X, line.Y, line.W, line.H);
        ppSw.Stop();
        var entry = new Line(variant, line.Text, pp ?? "", line.X, line.Y, line.W, line.H);
        lines.Add(entry);

        // **两套识别结果都要比**：PP-OCR 偶尔把首字读错，而 Windows OCR 同一行是对的。哪套命中都算命中。
        // 黑名单对两套都生效：任意一套读到黑名单词，这一行就整行放过。
        if (PromptMatcher.Blocked(line.Text, blacklist) || PromptMatcher.Blocked(pp, blacklist))
        {
            return null;
        }

        return PromptMatcher.Match(pp, whitelist) ?? PromptMatcher.Match(line.Text, whitelist);
    }

    private readonly record struct OcrLine(string Text, int X, int Y, int W, int H);

    private static async Task<List<OcrLine>> Recognize(OcrEngine engine, byte[] bgra, int w, int h,
        string variant, byte[]? prepared = null)
    {
        var drawn = prepared ?? (variant == OcrPreprocess.Raw ? bgra : OcrPreprocess.Apply(variant, bgra));

        using var bitmap = SoftwareBitmap.CreateCopyFromBuffer(drawn.AsBuffer(), BitmapPixelFormat.Bgra8,
            w, h, BitmapAlphaMode.Premultiplied);
        var result = await engine.RecognizeAsync(bitmap);
        var lines = new List<OcrLine>();

        foreach (var line in result.Lines)
        {
            var words = line.Words;

            if (words.Count == 0)
            {
                continue;
            }

            var lx = words.Min(v => v.BoundingRect.X);
            var ly = words.Min(v => v.BoundingRect.Y);
            var rx = words.Max(v => v.BoundingRect.X + v.BoundingRect.Width);
            var by = words.Max(v => v.BoundingRect.Y + v.BoundingRect.Height);

            lines.Add(new OcrLine(line.Text,
                (int)Math.Round(lx), (int)Math.Round(ly),
                Math.Max(1, (int)Math.Round(rx - lx)), Math.Max(1, (int)Math.Round(by - ly))));
        }

        return lines;
    }

    /// <summary>提示行都是短中文（物品名 2~10 个字）；伤害数字、英文和整句对话先在这里排掉。</summary>
    private static bool LooksLikePrompt(string? text)
    {
        var clean = PromptMatcher.Clean(text);
        return clean.Length is >= 1 and <= 12;
    }

    private static string? ReadPp(byte[] bgra, int stride, int x, int y, int w, int h)
    {
        const int pad = 2;
        x = Math.Max(0, x - pad);
        y = Math.Max(0, y - pad);
        w = Math.Min(stride / 4 - x, w + pad * 2);
        h = Math.Min(bgra.Length / stride - y, h + pad * 2);

        if (w <= 0 || h <= 0)
        {
            return null;
        }

        var crop = new byte[w * h * 4];

        for (var row = 0; row < h; row++)
        {
            Buffer.BlockCopy(bgra, (y + row) * stride + x * 4, crop, row * w * 4, w * 4);
        }

        return PpOcr.Read(crop, w * 4, w, h);
    }
}
