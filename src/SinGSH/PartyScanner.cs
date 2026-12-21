using System.IO;
using System.Runtime.InteropServices.WindowsRuntime;
using SinGSH.Core;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Storage.Streams;
using SD = System.Drawing;

namespace SinGSH;

/// <summary>
/// 读右侧队伍栏那四行**名字文本**，用 Windows 自带的 OCR（zh-Hans 语言包，零第三方依赖）。
///
/// 三条实测结论决定了这里的写法：
/// ① 整屏一次 OCR 会**整行漏掉**（4K 截图上第一行「沃雅妮莎」直接没了），必须逐行裁出来单独识别；
/// ② 裁出来再放大 3 倍，大部分行能读到，代价是偶有单字错（奥黛塔→奥黛答）—— 交给 NameMatcher 在
///    127 个已知名字里做封闭集合最近匹配来救；
/// ③ **名字是半透明白字，特效也接近纯白时对比度归零** —— 真机 27% 的行一个汉字都读不出来，
///    技能特效（大白球/剑光）压在名字上时连读三帧全空。所以每行**最多试三种画法**
///    （原样 → 亮字掩膜 → 自动量程，见 <see cref="OcrPreprocess"/>），
///    哪种能被匹配器认出来就用哪种，并把"靠哪种读出来的"写进日志。
///
/// 全程 async：WinRT 的 IAsyncOperation 会回到调用方的同步上下文，在 UI 线程上阻塞等待会直接死锁。
/// </summary>
internal static class PartyScanner
{
    // 队伍栏钉在窗口右上角，且随**高度**缩放，所以横向位置用「距右边缘多少个屏高」表达。
    //
    // 2026-10-17 用三张真机 4K 截图（菲谢尔/香菱/安柏/七七 两张：分别操控 3、4 号位；
    // 沃雅妮莎/奥黛塔/五郎/薇斯纳 一张：操控 4 号位）逐像素量出每一类东西各占哪几列几行：
    //
    //   名字白字 高 37~39；后台行右对齐在 3520，**操控行整条往左挪 54px**（名字后面跟着「◀」3480..3494）；
    //     一个字约 42px ⇒ 两字名左沿 3439，三字 3397，四字后台 3353，**四字操控 3299，五字操控 3256**
    //     （珊瑚宫心海 / 鹿野院平藏 / 梦见月瑞希 是表里最长的三个，都在 5 字）
    //   战技图标（彩色圆，只有后台行有）白边右边缘 ≤ 3292
    //   头像白边左边缘 ≥ 3537
    //   血条（绿）在名字下方 +41..+50（后台行）/ +49.5..+90.5（操控行），相对该行后台名字中心
    //
    // **纵向才是关键**：把框上下平移着读同一行，每 8px 一档扫一遍 ——
    //   y=1054/1062 → 「七 七」认出；y=1046 → 「，“七t」认不出；y=1070 → 「址」认不出（真机日志里那个「）址」）；
    //   操控行的七七在 y=1038/1046 直接空读「」。
    // 也就是说**框偏 8~20px 就从"认出"翻到"乱码或空读"**，而旧框的行距 0.0865h=186.8px 比实测的
    // 182.3px 大 2.4%，误差按行号累积：第 1 行差 4px、第 4 行差 13.5px —— 正好对上真机日志里
    // "前三行每次都认得出、只有第四行反复读空"。旧框高 91 还把整条血条吃了进来。
    //
    // 新框：行中心 = 后台行名字中心 +5（同时套住后台 -19..+18 和操控 -4.5..+33.5 两种字位），
    // 高 66（血条 +41 起，留 3~4px 挡在外面）；横向 3250..3528 —— 左沿按五字操控名留到 3250，
    // 右沿躲开头像。左沿会带进战技图标右缘约 40px，实测多出一个「）」噪声字，
    // NameMatcher 的噪声字上限 2 吸收得掉（三张图十二行全部第一遍「原样」距离 0 认出）。
    private static volatile PartyScanRegion _region = PartyScanRegion.Default;

    /// <summary>应用开发者模式「队伍识别」调整后的区域比例，立即对下一次队伍扫描生效。</summary>
    public static void ApplyRegion(PartyScanRegion? region)
    {
        _region = PartyScanRegion.Effective(region);
    }
    /// <summary>
    /// OCR 之前把条带放大几倍。**必须随分辨率变**（2026-10-18 用户要求兼容 4K~1K）：
    /// 低分辨率下名字的原始像素本来就少（1K 下约 10px、1080p 约 20px、4K 约 40px），
    /// 固定放大 3 倍在 1K 只有 30px，会重现"郎→印"那种笔画糊掉的错误。
    /// 4K 够用就 3 倍，往下逐级加大，把字撑回接近 4K 的信息量。
    /// </summary>
    private static int UpscaleFor(double windowHeight)
        => windowHeight >= 2000 ? 3 : windowHeight >= 1400 ? 4 : 5;

    private static readonly Lazy<OcrEngine?> Engine = new(() => OcrEngine.TryCreateFromUserProfileLanguages());

    /// <summary>一行读到的结果。Variant 是"靠哪种画法读出来的"，出问题时要能看出来。</summary>
    public sealed record Row(int Slot, string Raw, string Variant, NameMatch Match, string Where = "");

    /// <summary>一次扫描的结果。哪几行可信交给 TeamScanVoter 判，这里只负责读。</summary>
    public sealed record ScanResult(IReadOnlyList<Row> Rows)
    {
        public static ScanResult None { get; } = new(Array.Empty<Row>());
    }

    public static string UnavailableReason { get; private set; } = "";

    /// <summary>
    /// 「当前号位打分」日志的节流：判定不变时最多 5 分钟一条。
    /// 自动检查默认 5 秒一轮，以前每轮都打，真机一天 2000~3700 条，把别的诊断信息淹掉。
    /// </summary>
    private static readonly object InspectLogGate = new();
    private static string _lastInspectLogKey = "";
    private static long _lastInspectLogMs;

    /// <summary>扫一次队伍栏，返回各目标号位读数。targetSlots 不传时默认扫 1..partySize；partySize 支持 1~4 人队自动居中对齐。</summary>
    public static async Task<ScanResult> Scan(RootConfig config, int winX, int winY, int winW, int winH,
        SD.Bitmap? frame = null, IReadOnlyCollection<int>? targetSlots = null, int partySize = 4)
    {
        UnavailableReason = "";

        var upscale = UpscaleFor(winH);
        var engine = Engine.Value;

        if (engine is null)
        {
            var langs = string.Join(",", OcrEngine.AvailableRecognizerLanguages.Select(l => l.LanguageTag));
            UnavailableReason = $"系统没有可用的 OCR 语言包（识别语言：{(langs.Length == 0 ? "无" : langs)}）";
            Log.Warn(UnavailableReason + "，队伍识别不可用");
            return ScanResult.None;
        }

        var known = config.Characters.Keys.ToList();

        // 主角那一行的名字是玩家自己起的（实测有人叫「失序」），127 人表里不可能有 ——
        // 设置过就把这个名字也放进封闭集合，识别才可能认出主角；没设置就照旧整组不动并提示去填。
        var travelerName = config.Settings.TravelerName.Trim();

        if (travelerName.Length > 0 && !known.Contains(travelerName))
        {
            known.Add(travelerName);
        }

        var maxSlots = Math.Max(1, config.Settings.SwitchKeys.Count);
        var effectivePartySize = Math.Clamp(partySize, 1, maxSlots);
        var scanSlots = targetSlots is null
            ? Enumerable.Range(1, effectivePartySize).ToList()
            : targetSlots.Where(s => s >= 1 && s <= effectivePartySize).Distinct().OrderBy(s => s).ToList();

        var rows = new List<Row>();

        foreach (var slot in scanSlots)
        {
            if (BoxOf(winX, winY, winW, winH, slot, effectivePartySize) is not { } box)
            {
                rows.Add(new Row(slot, "", "", new NameMatch(null, "", "", -1, null, "裁剪框跑到窗口外")));
                continue;
            }

            byte[]? pixels;

            try
            {
                pixels = Grab(box, upscale, frame);
            }
            catch (Exception e)
            {
                Log.Fail($"队伍栏抓屏失败：{e.Message}");
                rows.Add(new Row(slot, "", "", new NameMatch(null, "", "", -1, null, "抓屏失败")));
                continue;
            }

            if (pixels is null)
            {
                rows.Add(new Row(slot, "", "", new NameMatch(null, "", "", -1, null, "抓屏或 OCR 失败")));
                continue;
            }

            rows.Add(await ReadRow(engine, box, pixels, known, slot, upscale));
        }

        return new ScanResult(rows);
    }

    private readonly record struct Box(int X, int Y, int Width, int Height);

    private static Box? BoxOf(int winX, int winY, int winW, int winH, int slot, int partySize = 4)
    {
        var (lx, ly, lw, lh) = _region.ResolveSlotLocal(winW, winH, slot, partySize);
        var stripW = (int)Math.Round(lw);
        var stripH = Math.Max(18, (int)Math.Round(lh));
        var x = winX + (int)Math.Round(lx);
        var y = winY + (int)Math.Round(ly + (lh - stripH) / 2.0);

        if (x < winX || y < winY || stripW < 10 || x + stripW > winX + winW || y + stripH > winY + winH)
        {
            Log.Warn($"队伍栏第 {slot} 行的裁剪框越界（{x},{y} {stripW}x{stripH}），不动配置");
            return null;
        }

        return new Box(x, y, stripW, stripH);
    }

    /// <summary>
    /// <c>--team-box 出图.png</c>：抓一张当前画面，把四行**真正会喂给 OCR 的那四个框**画上去存盘。
    ///
    /// 为什么要有这个：条带的对错靠日志里的「认不出」推不出来 —— 同一帧截图在离线复现里能读对，
    /// 真机却连续空读，说明差的是那几个像素，而差多少只有把框压在名字上才看得出来。
    /// 一行命令（不占单实例锁、不开日志，游戏开着也能跑）就能自证一次。
    /// </summary>
    public static string DumpStrips(string outPath, int winX, int winY, int winW, int winH)
    {
        using var shot = new SD.Bitmap(winW, winH, SD.Imaging.PixelFormat.Format32bppArgb);

        using (var g0 = SD.Graphics.FromImage(shot))
        {
            g0.CopyFromScreen(winX, winY, 0, 0, new SD.Size(winW, winH), SD.CopyPixelOperation.SourceCopy);
        }

        using var gfx = SD.Graphics.FromImage(shot);
        using var pen = new SD.Pen(SD.Color.FromArgb(0xF0, 0xFF, 0x40, 0xC0), 2f);
        using var font = new SD.Font("Segoe UI", 12f);
        using var text = new SD.SolidBrush(SD.Color.FromArgb(0xF0, 0xFF, 0x40, 0xC0));

        var lines = new List<string>();

        for (var slot = 1; slot <= 4; slot++)
        {
            if (BoxOf(winX, winY, winW, winH, slot) is not { } box)
            {
                lines.Add($"第 {slot} 行：框越界");
                continue;
            }

            var (x, y, w, h) = (box.X - winX, box.Y - winY, box.Width, box.Height);
            gfx.DrawRectangle(pen, x, y, w, h);
            gfx.DrawString($"#{slot}", font, text, x - 46, y + h / 2f - 11);
            lines.Add($"第 {slot} 行 @({box.X},{box.Y}) {w}x{h}");
        }

        // 只留右侧队伍栏那一条并放大两倍，整屏 4K 存出来有十几 MB，看不清也发不出来
        var cropX = Math.Max(0, winW - (int)(winH * 0.36));
        var crop = new SD.Rectangle(cropX, Math.Max(0, (int)(winH * 0.16)), winW - cropX, (int)(winH * 0.42));
        crop.Width = Math.Min(crop.Width, winW - crop.X);
        crop.Height = Math.Min(crop.Height, winH - crop.Y);

        using var zoomed = new SD.Bitmap(crop.Width * 2, crop.Height * 2, SD.Imaging.PixelFormat.Format32bppArgb);

        using (var gz = SD.Graphics.FromImage(zoomed))
        {
            gz.InterpolationMode = SD.Drawing2D.InterpolationMode.NearestNeighbor;
            gz.PixelOffsetMode = SD.Drawing2D.PixelOffsetMode.Half;
            gz.DrawImage(shot, new SD.Rectangle(0, 0, zoomed.Width, zoomed.Height), crop, SD.GraphicsUnit.Pixel);
        }

        zoomed.Save(outPath, SD.Imaging.ImageFormat.Png);

        return $"窗口({winX},{winY}) {winW}x{winH}；" + string.Join("；", lines) + $" 图 {outPath}";
    }

    /// <summary>
    /// 抓那一行并放大 3 倍（Windows OCR 对小字号很钝，放大是必须的）。返回 null = 抓不到。
    /// <paramref name="frame"/> 给了就从那张现成截图上裁（离线复现用，见 <c>tools/TeamScanReplay</c>），
    /// 不给就抓屏 —— 两条路共用同一份裁切和取像素代码，探针量到的才是上线行为。
    /// </summary>
    /// <summary>统一走 ScreenCapture（支持 WGC 硬件抓帧与 BitBlt 自动回退）将屏幕局部区域写入 Bitmap。</summary>
    private static void CopyScreenToBitmap(int screenX, int screenY, SD.Bitmap target)
    {
        if (ScreenCapture.IsWgcEnabled)
        {
            var rect = new SD.Rectangle(0, 0, target.Width, target.Height);
            var data = target.LockBits(rect, SD.Imaging.ImageLockMode.WriteOnly, SD.Imaging.PixelFormat.Format32bppArgb);
            try
            {
                var stride = Math.Abs(data.Stride);
                var buf = new byte[stride * target.Height];
                if (ScreenCapture.TryCopyRegionBgra(screenX, screenY, target.Width, target.Height, buf, stride))
                {
                    System.Runtime.InteropServices.Marshal.Copy(buf, 0, data.Scan0, buf.Length);
                    return;
                }
            }
            finally
            {
                target.UnlockBits(data);
            }
        }

        using var g = SD.Graphics.FromImage(target);
        g.CopyFromScreen(screenX, screenY, 0, 0, new SD.Size(target.Width, target.Height), SD.CopyPixelOperation.SourceCopy);
    }

    private static byte[]? Grab(Box box, int upscale, SD.Bitmap? frame = null)
    {
        using var small = new SD.Bitmap(box.Width, box.Height, SD.Imaging.PixelFormat.Format32bppArgb);

        if (frame is null)
        {
            CopyScreenToBitmap(box.X, box.Y, small);
        }
        else
        {
            using var g = SD.Graphics.FromImage(small);
            g.DrawImage(frame, new SD.Rectangle(0, 0, box.Width, box.Height),
                new SD.Rectangle(box.X, box.Y, box.Width, box.Height), SD.GraphicsUnit.Pixel);
        }

        var big = new SD.Bitmap(box.Width * upscale, box.Height * upscale, SD.Imaging.PixelFormat.Format32bppArgb);

        using (var g = SD.Graphics.FromImage(big))
        {
            g.InterpolationMode = SD.Drawing2D.InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = SD.Drawing2D.PixelOffsetMode.HighQuality;
            g.DrawImage(small, new SD.Rectangle(0, 0, big.Width, big.Height),
                new SD.Rectangle(0, 0, small.Width, small.Height), SD.GraphicsUnit.Pixel);
        }

        try
        {
            var rect = new SD.Rectangle(0, 0, big.Width, big.Height);
            var data = big.LockBits(rect, SD.Imaging.ImageLockMode.ReadOnly, SD.Imaging.PixelFormat.Format32bppArgb);
            var pixels = new byte[data.Stride * data.Height];
            System.Runtime.InteropServices.Marshal.Copy(data.Scan0, pixels, 0, pixels.Length);
            big.UnlockBits(data);
            return pixels;
        }
        finally
        {
            big.Dispose();
        }
    }

    /// <summary>
    /// 一种画法一种画法地试，**第一种能被匹配器认出来的就收工**。
    /// 全都不认才把"读到字最多的那一种"报出去 —— 给用户看的是它，判"要不要问人"也用它。
    ///
    /// 每种画法里两个引擎都要有机会。以前只看 PP-OCR「读没读出东西」，读出一串像模像样的乱码
    /// （真机 4 号位七七 → 「）址」）就当成功收工，Windows OCR 一次都没被问到 ——
    /// 判据换成**匹配器认不认**：PP-OCR 认不出，同一张图再交给 Windows OCR 读一遍。
    /// </summary>
    /// <summary>
    /// 在大框里找"真正有字的那几行"，把框收到文字带上下边界内。
    ///
    /// 为什么需要这个（2026-10-18 用户指出「为什么识别窗口要限制的那么死」）：
    /// 名字的垂直位置**不是固定的** —— 当前操控的那一行会多出选中标记，名字会上下偏十几像素。
    /// 用死坐标 + 紧框，一偏就整行读空；可框放大又会让字在 48px 的模型输入里变小、笔画糊掉。
    /// 所以拆成两步：**框给宽容错，裁给精确识别**。
    /// </summary>
    private static string Where(Box box) => $"@({box.X},{box.Y}) {box.Width}x{box.Height}";

    /// <summary>
    /// 队伍栏的"指纹"：把每个号位的名字条带缩成 40×20 的灰度小图，**只用来判断画面有没有变**。
    ///
    /// 为什么需要它（2026-10-18 恢复自动检查时加的）：OCR 一次要 120~400ms，定时跑太贵；
    /// 但切人时队伍栏**文字根本不变**（只是高亮换位），绝大多数检查都是白跑。
    /// 指纹只要抓屏 + 缩放（约 10ms，比 OCR 便宜一到两个数量级），先过一遍，
    /// 没变就直接回去 —— 这样即使设成"每 1 秒检查"也几乎不占资源。
    /// </summary>
    public static byte[]? Snapshot(int winX, int winY, int winW, int winH, int slots, int partySize = 4)
    {
        var count = Math.Clamp(slots, 1, 4);
        var effectivePartySize = Math.Clamp(partySize, 1, 4);
        var all = new List<byte>(count * 40 * 20);

        for (var slot = 1; slot <= count; slot++)
        {
            if (BoxOf(winX, winY, winW, winH, slot, effectivePartySize) is not { } box)
            {
                return null;
            }

            try
            {
                using var shot = new SD.Bitmap(box.Width, box.Height, SD.Imaging.PixelFormat.Format32bppArgb);
                CopyScreenToBitmap(box.X, box.Y, shot);

                // 保留原来的 GDI 双线性缩小（换成最近邻会让指纹更抖），只把 3200 次 GetPixel
                // 换成一次 LockBits 拷贝 —— 指纹形状和阈值都不变。
                using var small = new SD.Bitmap(40, 20);

                using (var g = SD.Graphics.FromImage(small))
                {
                    g.InterpolationMode = SD.Drawing2D.InterpolationMode.Low;
                    g.DrawImage(shot, new SD.Rectangle(0, 0, 40, 20));
                }

                var rect = new SD.Rectangle(0, 0, 40, 20);
                var data = small.LockBits(rect, SD.Imaging.ImageLockMode.ReadOnly, SD.Imaging.PixelFormat.Format32bppArgb);

                try
                {
                    var stride = Math.Abs(data.Stride);
                    var raw = new byte[stride * 20];
                    System.Runtime.InteropServices.Marshal.Copy(data.Scan0, raw, 0, raw.Length);

                    for (var y = 0; y < 20; y++)
                    {
                        var row = y * stride;

                        for (var x = 0; x < 40; x++)
                        {
                            var p = row + x * 4;
                            var b = raw[p];
                            var g = raw[p + 1];
                            var r = raw[p + 2];
                            var luma = (r * 299 + g * 587 + b * 114) / 1000;
                            // 只对亮白文字像素（低饱和高亮度）建指纹，过滤名字背后的 3D 跑图/战斗背景变化，大幅减少无谓重扫
                            var isBrightText = luma >= 195 && Math.Abs(r - b) <= 45;
                            all.Add(isBrightText ? (byte)255 : (byte)0);
                        }
                    }
                }
                finally
                {
                    small.UnlockBits(data);
                }
            }
            catch (Exception e)
            {
                Log.Warn($"队伍栏指纹抓屏失败：{e.Message}");
                return null;
            }
        }

        return all.ToArray();
    }

    /// <summary>两份指纹的差异比例（0~1）。超过阈值才说明队伍栏真的变了，值得跑一次 OCR。</summary>
    public static double Diff(byte[]? a, byte[]? b)
    {
        if (a is null || b is null || a.Length != b.Length || a.Length == 0)
        {
            return 1;
        }

        var diff = 0;

        for (var i = 0; i < a.Length; i++)
        {
            if (Math.Abs(a[i] - b[i]) > 12)
            {
                diff++;
            }
        }

        return (double)diff / a.Length;
    }

    /// <summary>
    /// 找"当前操控"的那个号位：游戏在那一行名字右边画一个**白色小三角**（◀）。
    ///
    /// 为什么需要（2026-10-18 用户要求）：识别队伍只填 team，ActiveSlot 还是默认 1 号位，
    /// 于是他站在 3 号位钟离身上放 E，程序全记到 1 号位去了。识别完顺手把当前号位也定下来。
    ///
    /// 判据只看"近白"像素（luma ≥ 235）：三角是纯白；血条是绿色、背景是浅蓝，
    /// 都到不了这个亮度，所以不会误判。每 2 像素采一个点，四行合计约 8ms。
    /// </summary>
    /// <summary>
    /// 找"当前操控"的号位：看**头像右边那块数字方块的底色**。
    ///
    /// 游戏里 1/2/3/4 那块数字章：**非当前**是白底黑字，**当前那个是灰底**（半透明白压暗）。
    /// 2026-10-18 用户指出的这条判据比"名字右侧的小三角"稳得多 —— 方块大、底色差异明显，
    /// 而三角只有二十来像素，还容易跟名字的白色笔画混在一起。
    ///
    /// **几何是拿你发来的 4K 截图（按高度比例）逐像素量的**：
    ///   - 名字条带右沿 = box.X + box.Width（4K 下约 3528）。
    ///   - 头像右沿约在 3680 左右，数字章在头像右边，x 约 3710..3760，
    ///     所以采样区要从条带右沿再右移约 0.084h。
    ///   - 章的垂直中心比名字行心低约 0.017h（头像整体偏下一点）。
    ///   - 章本身约 0.025h × 0.022h。
    ///
    /// 之前把采样区放到"头像右侧 +40px"会压到头像本身（奥黛塔那类蓝灰头发
    /// 会被数成"灰底章"），于是稳定误判成 2 号位；放到头像左上角又会采到深色背景。
    ///
    /// 做法：在每行的章位置取一块，数其中"灰"像素（luma 140~225）的个数，
    /// 最多的那一行就是当前。纯白（>225）是白底章，不算；深色背景（<140）也不算。
    /// </summary>
    /// <summary>队伍栏这一帧的状态：检出的队伍人数（1~4）、可见号位列表、当前操控号位与检出的半步长索引。</summary>
    public readonly record struct PartyBarState(
        bool Visible,
        int? ActiveSlot,
        string Detail,
        IReadOnlyList<int> VisibleSlots,
        int PartySize = 4,
        IReadOnlyList<int>? VisibleHalfSteps = null);

    /// <summary>
    /// 一次截取右侧整条 1~4 竖长方形数字检测带，扫描 7 个半步长候选题位（覆盖 1/2/3/4 人垂直居中布局），
    /// 自动推断当前队伍人数、可见号位与当前操控号位。
    /// </summary>
    public static PartyBarState InspectPartyBar(int winX, int winY, int winW, int winH, int slots)
    {
        var (slx, sly, slw, slh) = _region.ResolveBadgeStripLocal(winW, winH);
        var stripX = winX + (int)Math.Round(slx);
        var stripY = winY + (int)Math.Round(sly);
        var stripW = Math.Max(20, (int)Math.Round(slw));
        var stripH = Math.Max(20, (int)Math.Round(slh));

        if (stripX < winX || stripY < winY || stripX + stripW > winX + winW || stripY + stripH > winY + winH)
        {
            return new(false, null, "数字检测带越界", Array.Empty<int>(), 0);
        }

        if (!CaptureRegionBgra(stripX, stripY, stripW, stripH, out var raw, out var stride, out var err))
        {
            Log.Warn($"右侧数字检测带抓屏失败：{err}");
            return new(false, null, $"抓屏失败:{err}", Array.Empty<int>(), 0);
        }

        var halfStats = new BandStat[7];
        var halfVisible = new bool[7];

        for (var hs = 0; hs < 7; hs++)
        {
            var (blx, bly, blw, blh) = _region.ResolveHalfStepBadgeLocal(winW, winH, hs);
            var rx = Math.Clamp((int)Math.Round(blx - slx), 0, Math.Max(0, stripW - 1));
            var ry = Math.Clamp((int)Math.Round(bly - sly), 0, Math.Max(0, stripH - 1));
            var rw = Math.Clamp((int)Math.Round(blw), 1, stripW - rx);
            var rh = Math.Clamp((int)Math.Round(blh), 1, stripH - ry);

            var minBright = PartyBarVisibility.MinBrightPixels(rw, rh);
            var stat = CountBandInBuffer(raw, stride, rx, ry, rw, rh);
            halfStats[hs] = stat;
            halfVisible[hs] = PartyBarVisibility.IsBadgeVisible(stat.Grey, stat.White, stat.Total, minBright);
        }

        var (partySize, layoutSlots) = PartyBarVisibility.InferPartyLayout(halfVisible);
        var best = 0;
        var bestScore = 0;
        var detail = new List<string>();
        var visibleSlots = new List<int>();
        var whiteCounts = new List<int>();

        foreach (var (slot, hs) in layoutSlots)
        {
            if (slot > slots)
            {
                continue;
            }

            var stat = halfStats[hs];
            visibleSlots.Add(slot);
            whiteCounts.Add(stat.White);
            detail.Add($"{slot}:灰{stat.Grey}/白{stat.White}/均{(int)stat.Avg}");

            if (stat.Grey > bestScore)
            {
                bestScore = stat.Grey;
                best = slot;
            }
        }

        // ≥2 人队必然至少有 1 个非当前白底方块（White ≥ 50）；全是纯灰块属于菜单/过剧情界面，直接判不可见
        if (!PartyBarVisibility.HasValidWhiteBadges(whiteCounts))
        {
            return new(false, null, "纯灰底非队伍栏", Array.Empty<int>(), 0, Array.Empty<int>());
        }

        var visible = visibleSlots.Count > 0 && partySize > 0;
        var active = visible && bestScore >= 12 ? best : (int?)null;

        // 判定没变就只每 5 分钟留一条心跳；变了（换号位/可见方块或人数布局变化）立刻记。
        var key = $"{partySize}|{string.Join(",", visibleSlots)}|{active}";
        var shouldLog = false;

        lock (InspectLogGate)
        {
            var now = Environment.TickCount64;

            if (key != _lastInspectLogKey || now - _lastInspectLogMs > 300_000)
            {
                _lastInspectLogKey = key;
                _lastInspectLogMs = now;
                shouldLog = true;
            }
        }

        if (shouldLog)
        {
            Log.Info($"右侧竖条数字带检测（{partySize}人布局）{string.Join(" / ", detail)} → 可见=[{string.Join(",", visibleSlots)}] 当前={active?.ToString() ?? "无"}（灰 {bestScore}）");
        }

        var visibleHalfSteps = new List<int>(7);
        for (var hs = 0; hs < 7; hs++)
        {
            if (halfVisible[hs])
            {
                visibleHalfSteps.Add(hs);
            }
        }

        return new(visible, active, string.Join(" / ", detail), visibleSlots, partySize, visibleHalfSteps);
    }

    /// <summary>
    /// 当右侧竖条只检出 1~3 个方块（队伍不全或可能是 1~3 人队）时，对检出的方块真正做一次数字 OCR（1/2/3/4）：
    /// - 确认是 4 人队（如中间读出 2、3 或读出 4）→ 直接按 4 人布局精准扫描 [1,2,3,4]；
    /// - 确认是 1~3 人队（且包含 1，「没有 1 就没有 2、3」）→ 按对应人数正常识别；
    /// - 未读出有效数字或缺 1 → 判为无效帧，跳过不覆盖原队伍。
    /// </summary>
    public static PartyBarState ConfirmPartyBarWithDigits(int winX, int winY, int winW, int winH, int slots, PartyBarState initial)
    {
        if (!initial.Visible || initial.VisibleSlots.Count >= slots || !PpOcr.Available)
        {
            return initial;
        }

        var (slx, sly, slw, slh) = _region.ResolveBadgeStripLocal(winW, winH);
        var stripX = winX + (int)Math.Round(slx);
        var stripY = winY + (int)Math.Round(sly);
        var stripW = Math.Max(20, (int)Math.Round(slw));
        var stripH = Math.Max(20, (int)Math.Round(slh));

        if (stripX < winX || stripY < winY || stripX + stripW > winX + winW || stripY + stripH > winY + winH)
        {
            return initial;
        }

        if (!CaptureRegionBgra(stripX, stripY, stripW, stripH, out var raw, out var stride, out _))
        {
            return initial;
        }

        var candidates = initial.VisibleHalfSteps is { Count: > 0 } hsList
            ? hsList
            : Enumerable.Range(0, 7).ToList();

        var reads = new List<(int HalfStepIndex, int? Digit)>(candidates.Count);
        var logParts = new List<string>(candidates.Count);

        foreach (var hs in candidates)
        {
            var (blx, bly, blw, blh) = _region.ResolveHalfStepBadgeLocal(winW, winH, hs);
            var rx = Math.Clamp((int)Math.Round(blx - slx), 0, Math.Max(0, stripW - 1));
            var ry = Math.Clamp((int)Math.Round(bly - sly), 0, Math.Max(0, stripH - 1));
            var rw = Math.Clamp((int)Math.Round(blw), 1, stripW - rx);
            var rh = Math.Clamp((int)Math.Round(blh), 1, stripH - ry);

            var digit = ReadBadgeDigit(raw, stride, rx, ry, rw, rh);
            reads.Add((hs, digit));
            logParts.Add($"hs{hs}→{(digit.HasValue ? digit.Value.ToString() : "?")}");
        }

        var (confirmed, partySize, targetSlots) = PartyBarVisibility.ResolveLayoutFromDigits(reads);
        Log.Info($"右侧数字方块 OCR 二次确认：{string.Join(" / ", logParts)} → {(confirmed ? $"{partySize}人布局 [{string.Join(",", targetSlots)}]" : "未通过（缺1或无有效数字）")}");

        if (!confirmed)
        {
            return new(false, null, initial.Detail, Array.Empty<int>(), 0, initial.VisibleHalfSteps);
        }

        var clampedSlots = targetSlots.Where(s => s <= slots).ToArray();
        return new(clampedSlots.Length > 0, initial.ActiveSlot, initial.Detail, clampedSlots, Math.Min(partySize, slots), initial.VisibleHalfSteps);
    }

    private static int? ReadBadgeDigit(byte[] stripBgra, int stripStride, int rx, int ry, int rw, int rh)
    {
        if (rw < 6 || rh < 6)
        {
            return null;
        }

        // 裁出小方块并周围加一圈白色留白，便于 PP-OCRv4 稳定读出单个数字 1/2/3/4
        var pad = 6;
        var outW = rw + pad * 2;
        var outH = rh + pad * 2;
        var outStride = outW * 4;
        var buf = new byte[outStride * outH];
        Array.Fill(buf, (byte)255);

        for (var y = 0; y < rh; y++)
        {
            var srcOff = (ry + y) * stripStride + rx * 4;
            var dstOff = (y + pad) * outStride + pad * 4;
            System.Buffer.BlockCopy(stripBgra, srcOff, buf, dstOff, rw * 4);
        }

        var text = (PpOcr.Read(buf, outStride, outW, outH) ?? "").Trim();
        foreach (var ch in text)
        {
            if (ch is >= '1' and <= '4')
            {
                return ch - '0';
            }
        }

        return null;
    }

    public static int? DetectActiveSlot(int winX, int winY, int winW, int winH, int slots)
        => InspectPartyBar(winX, winY, winW, winH, slots).ActiveSlot;

    /// <summary>一块区域里的亮暗分布。当前号位判据看的就是这个分布。</summary>
    public readonly record struct BandStat(int Grey, int White, int Dark, double Avg, int Total = 0);

    private static bool CaptureRegionBgra(int x, int y, int w, int h, out byte[] raw, out int stride, out string? error)
    {
        error = null;
        stride = w * 4;
        raw = new byte[stride * h];

        try
        {
            if (ScreenCapture.TryCopyRegionBgra(x, y, w, h, raw, stride))
            {
                return true;
            }

            using var shot = new SD.Bitmap(w, h, SD.Imaging.PixelFormat.Format32bppArgb);
            using (var g = SD.Graphics.FromImage(shot))
            {
                g.CopyFromScreen(x, y, 0, 0, new SD.Size(w, h), SD.CopyPixelOperation.SourceCopy);
            }

            var rect = new SD.Rectangle(0, 0, w, h);
            var data = shot.LockBits(rect, SD.Imaging.ImageLockMode.ReadOnly, SD.Imaging.PixelFormat.Format32bppArgb);
            try
            {
                stride = Math.Abs(data.Stride);
                raw = new byte[stride * h];
                System.Runtime.InteropServices.Marshal.Copy(data.Scan0, raw, 0, raw.Length);
                return true;
            }
            finally
            {
                shot.UnlockBits(data);
            }
        }
        catch (Exception e)
        {
            error = e.Message;
            return false;
        }
    }

    /// <summary>在已抓取的 BGRA 缓冲区内统计子矩形的灰/白/暗像素分布。</summary>
    private static BandStat CountBandInBuffer(byte[] raw, int stride, int rx, int ry, int rw, int rh)
    {
        var grey = 0;
        var white = 0;
        var dark = 0;
        long sum = 0;
        var n = 0;

        var endY = ry + rh;
        var endX = rx + rw;

        for (var py = ry; py < endY; py += 2)
        {
            var row = py * stride;

            for (var px = rx; px < endX; px += 2)
            {
                var p = row + px * 4;
                var luma = (raw[p + 2] * 299 + raw[p + 1] * 587 + raw[p] * 114) / 1000;

                sum += luma;
                n++;

                if (luma is >= 140 and <= 225)
                {
                    grey++;
                }
                else if (luma > 225)
                {
                    white++;
                }
                else if (luma < 90)
                {
                    dark++;
                }
            }
        }

        return new BandStat(grey, white, dark, n == 0 ? 0 : (double)sum / n, n);
    }

    private static async Task<Row> ReadRow(OcrEngine engine, Box box, byte[] pixels, IReadOnlyList<string> known, int slot, int upscale)
    {
        (string Text, NameMatch Match)? best = null;

        foreach (var variant in OcrPreprocess.VariantOrder)
        {
            var drawn = OcrPreprocess.Apply(variant, pixels);

            var w = box.Width * upscale;
            var h = box.Height * upscale;

            var reads = new List<(string Text, string Engine, NameMatch Match)>();

            // 先走 PP-OCR（同一张真机截图上它把 Windows OCR 认不出的丽莎/雷泽都读对了）
            var pp = PpOcr.Read(drawn, w * 4, w, h);

            if (pp is { Length: > 0 })
            {
                reads.Add((pp, "PP-OCR", NameMatcher.Match(pp, known)));
            }

            // 模型没装上、读空、或者读出来的东西匹配器不认 —— 都再问一次 Windows OCR，谁认用谁
            if (reads.Count == 0 || !reads[0].Match.Ok)
            {
                var win = await WindowsRead(engine, drawn, w, h, variant);

                if (win is { Length: > 0 })
                {
                    reads.Add((win, "Windows OCR", NameMatcher.Match(win, known)));
                }
            }

            foreach (var (text, _, match) in reads)
            {
                if (match.Ok)
                {
                    return new Row(slot, text, variant, match, Where(box));
                }

                var chars = NameMatcher.Clean(text).Length;

                if (chars > 0 && (best is null || chars > NameMatcher.Clean(best.Value.Text).Length))
                {
                    best = (text, match);
                }
            }
        }

        var fallback = best ?? (string.Empty, new NameMatch(null, string.Empty, string.Empty, -1, null, "这一行没读到任何汉字"));
        Log.Info($"队伍栏 OCR 第 {slot} 行 @({box.X},{box.Y}) {box.Width}x{box.Height} → [{fallback.Item1}] 三种画法都没认出来：{fallback.Item2.Reason}");
        return new Row(slot, fallback.Item1, "都没认出", fallback.Item2, Where(box));
    }

    /// <summary>Windows 自带 OCR —— PP-OCR 的退回通道。抛错只当这一行没读到，绝不让一次识别把整次扫描带崩。</summary>
    private static async Task<string?> WindowsRead(OcrEngine engine, byte[] drawn, int w, int h, string variant)
    {
        // 屏幕抓出来是不带透明的，必须按 Premultiplied 交给 OCR，否则它按预乘再除一次 alpha 会读空
        using var bitmap = SoftwareBitmap.CreateCopyFromBuffer(drawn.AsBuffer(), BitmapPixelFormat.Bgra8,
            w, h, BitmapAlphaMode.Premultiplied);

        try
        {
            var result = await engine.RecognizeAsync(bitmap);
            return string.Join(" ", result.Lines.Select(l => l.Text));
        }
        catch (Exception e)
        {
            Log.Fail($"队伍栏 OCR 失败（{variant}）：{e.Message}");
            return null;
        }
    }
}
