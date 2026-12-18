using System.IO;
using System.Text;
using System.Threading;
using SinGSH.Core;
using SD = System.Drawing;

namespace SinGSH;

/// <summary>
/// 盯原神右下角 E 图标的那个小采样器。图标本身半透明，场景会透出来，所以亮度绝对值不可信；
/// 可信的是「图标中央有没有那串纯白冷却数字」—— 实测就绪 0.000、冷却 0.140（占比），中间留了 0.02 的门槛。
/// 线程只算特征，判断与撤销全在 TimingEngine.NoteIcon 里。
/// </summary>
internal sealed class IconSampler : IDisposable
{
    // 图标位置相对游戏窗口的比例：中心 = (宽×0.8849, 高×0.9157)，半径 = 高×0.0338（4K 实测 3398,1978 r73）
    private const double CenterXRatio = 0.8849;
    private const double CenterYRatio = 0.9157;
    private const double RadiusRatio = 0.0338;

    private const double WhiteLuma = 240;
    private const double BlackLuma = 8;

    /// <summary>
    /// 中央那条带的平均亮度上限。图标半透明，正对着落日时场景会整片透出来，
    /// 光看「有多少纯白像素」会把亮块读成数字；数字是「暗底上的细笔画」，均值压不高。
    /// 实测冷却时均值 84，门槛放到 180 只拦亮场景，不会误伤真数字。
    /// </summary>
    private const double MaxNumMean = 180;

    // 图标正下方那块白底黑字「E」键帽：HUD 在，它就在；开大动画把 HUD 整片收走，它就没了。
    // 用它当「HUD 到底在不在屏幕上」的门卫，不然动画里的白闪会被读成冷却数字。
    private const double KeyMinDx = 0.35;
    private const double KeyMinDy = 1.10;
    private const double KeyMaxDy = 1.72;

    /// <summary>键帽带纯白占比低于这个值 = HUD 不在这块屏幕上，这一帧不作数。</summary>
    private const double HudWhiteFloor = 0.15;

    // 充能/段数型角色（薇斯纳那类）的段数菱形：钉在图标顶部弧上三个固定槽位。
    //
    // 判据取槽位**正中心 7×7**，不取整窗均值也不数窗口内达标像素 —— 因为图标半透明，
    // 她自己放技能时的风特效就是饱和青色，整窗统计会把「没有菱形」误读成「有菱形」
    // （实测 d1809087 那张只有 1 颗黄菱 + 2 颗灰，窗口法报成 3 颗青）。
    // 菱形是不透明 UI，中心必然是它自己的颜色；没有菱形时中心就是透进来的背景。
    //
    // 实测四类中心色互不重叠：青(13,188,215) 黄(181,212,136) 灰(127,144,147) 背景(54,118,169)。
    // 黄色是什么意思我们不需要知道：三个槽各编 2 bit 拼成一个「段数签名」，
    // 按键后签名变了 = 真的消耗/获得了一段，签名没变 = 那只是起飞或落地。
    // 槽位表。**2026-10-18 用 --dump-box 把采样框画到真实画面上才量准**：
    // 原来写的是 (-0.46,-0.92) (0,-1.05) (0.45,-0.92)，画出来三个准星全都压在菱形**上边缘之上**，
    // 采样点实际落在图标外的背景上 —— 这就是"三颗永远读成 无/黄"的真正原因（错位的不是判据，是坐标）。
    // 按 dump 图量：圆盘中心到菱形是 0.75~0.86r，水平 0.42r 左右。菱形本身只有 19px，
    // 中心偏 11px 就整个落空，所以这组数必须准。
    // 槽位表（2026-10-18 用 --dump-box 的划框图量定）：
    // 用户指出「菱形是在圆上，不在圆内」——对，三颗都压在图标的圆周上（到圆心正好 1.00r）。
    // 实测三颗水平间距 0.46r，于是垂直分量取 sqrt(1-0.46²)=0.89 才会落在圆周；
    // 中间那颗在正上方，就是 (0, -1.00)。
    // 原表写 (-0.46,-0.92)/(0,-1.05)/(0.45,-0.92)，距离 1.03~1.05r，压在圆环外沿偏上，
    // 采样点擦着菱形边缘——这就是三颗老读成 无/黄 的原因（菱形只有 19px，差几像素就落空）。
    private static readonly (double Dx, double Dy)[] ChargeSlots =
    {
        (-0.46, -0.89),
        (0.00, -1.00),
        (+0.46, -0.89),
    };

    private const double ChargeCore = 3.0;

    private readonly MonoClock _clock;
    private readonly object _gate = new();

    private SD.Bitmap? _bmp;
    private SD.Graphics? _gfx;

    /// <summary>每帧 LockBits 拷贝用的缓冲。266×266×4 ≈ 283KB，30ms 一帧会持续进 LOH，复用即可。</summary>
    private byte[]? _scratch;
    private Thread? _thread;
    private ManualResetEventSlim? _wake;
    private volatile bool _running;

    private int _winX;
    private int _winY;
    private int _winW;
    private int _winH;
    private bool _hasWindow;

    private IconReading _latest;
    private StreamWriter? _probe;
    private long _droppedFrames;

    public IconSampler(MonoClock clock)
    {
        _clock = clock;
        SetLatest(new IconReading(IconPhase.Unknown, IconHealth.Disabled, 0, 0, 0));
    }

    public int IntervalMs { get; set; } = 30;

    public double NumWhiteRatio { get; set; } = 0.02;

    /// <summary>关掉校准时就别每 30ms 抓一次屏幕了 —— 既不必要也白耗电。</summary>
    private volatile bool _enabled;

    public bool Enabled
    {
        get => _enabled;
        set => _enabled = value;
    }

    /// <summary>采样器现在知不知道游戏窗口在哪。false 时读数全是 NoGameWindow，段数判定整条失效。</summary>
    public bool HasWindow => _hasWindow;

    /// <summary>最近一帧的产出时刻；Host 用它判断有没有新读数。</summary>
    public long LastAtMs
    {
        get
        {
            lock (_gate)
            {
                return _latest.AtMs;
            }
        }
    }

    public IconReading Latest
    {
        get
        {
            lock (_gate)
            {
                return _latest;
            }
        }
    }

    /// <summary>IconReading 是 60 字节的结构体，直接让 UI 线程读字段可能读到半新半旧的组合；统一加锁写/读。</summary>
    private void SetLatest(IconReading reading)
    {
        lock (_gate)
        {
            _latest = reading;
        }
    }

    public long DroppedFrames => Interlocked.Read(ref _droppedFrames);

    public void SetWindow(int x, int y, int w, int h)
    {
        lock (_gate)
        {
            _winX = x;
            _winY = y;
            _winW = w;
            _winH = h;
            _hasWindow = w > 200 && h > 200;
        }
    }

    public void ClearWindow()
    {
        lock (_gate)
        {
            _hasWindow = false;
        }
    }

    public void StartProbe(string path)
    {
        // 显式要探针 = 显式要采样，不管配置里 iconCalibration 是真是假
        Enabled = true;

        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }
        _probe = new StreamWriter(path, false, new UTF8Encoding(false)) { AutoFlush = true };
        _probe.WriteLine("atMs,numWhite,numMean,ringMean,hudWhite,phase,health");
        Log.Info($"图标采样写入 {path}");
    }

    public void Start()
    {
        if (_running)
        {
            return;
        }

        _running = true;
        _wake = new ManualResetEventSlim(false);
        _thread = new Thread(Loop)
        {
            IsBackground = true,
            Name = "IconSampler",
            Priority = ThreadPriority.BelowNormal,
        };
        _thread.Start();
    }

    private void Loop()
    {
        var wake = _wake!;

        while (_running)
        {
            var began = _clock.NowMs;

            try
            {
                Sample();
            }
            catch (Exception e)
            {
                Interlocked.Increment(ref _droppedFrames);
                SetLatest(new IconReading(IconPhase.Unknown, IconHealth.BlackFrame, 0, 0, _clock.NowMs));

                if (_droppedFrames is 1 or 30)
                {
                    Log.Fail($"图标采样失败（第 {_droppedFrames} 次）：{e.Message}");
                }
            }

            var cost = _clock.NowMs - began;
            wake.Wait(Math.Max(1, IntervalMs - (int)cost));
        }
    }

    private void Sample()
    {
        if (!Enabled)
        {
            SetLatest(new IconReading(IconPhase.Unknown, IconHealth.Disabled, 0, 0, _clock.NowMs));
            return;
        }

        int x;
        int y;
        int w;
        int h;

        lock (_gate)
        {
            if (!_hasWindow)
            {
                SetLatest(new IconReading(IconPhase.Unknown, IconHealth.NoGameWindow, 0, 0, _clock.NowMs));
                return;
            }

            x = _winX;
            y = _winY;
            w = _winW;
            h = _winH;
        }

        var box = BoxOf(x, y, w, h);

        if (box is null)
        {
            SetLatest(new IconReading(IconPhase.Unknown, IconHealth.OutOfBounds, 0, 0, _clock.NowMs));
            return;
        }

        var b = box.Value;

        if (_bmp is null || _bmp.Width != b.Side)
        {
            _gfx?.Dispose();
            _bmp?.Dispose();
            _bmp = new SD.Bitmap(b.Side, b.Side, SD.Imaging.PixelFormat.Format32bppRgb);
            _gfx = SD.Graphics.FromImage(_bmp);
            _scratch = new byte[b.Side * b.Side * 4];
        }

        _gfx!.CopyFromScreen(b.SrcX, b.SrcY, 0, 0, new SD.Size(b.Side, b.Side), SD.CopyPixelOperation.SourceCopy);

        var reading = Scan(_bmp!, b, NumWhiteRatio, _clock.NowMs, _scratch);
        SetLatest(reading);
        _probe?.WriteLine($"{reading.AtMs},{reading.NumWhite:F4},{reading.NumMean:F1},{reading.RingMean:F1},{reading.HudWhite:F3},{reading.ChargeSig:X2},{reading.CyanCharges},{reading.Similarity:F3},{reading.Phase},{reading.Health}");
    }

    internal readonly record struct Box(int SrcX, int SrcY, int Side, double R);

    /// <summary>图标框只由游戏窗口矩形推出：HUD 钉在窗口右下角，尺寸跟窗口高度等比。</summary>
    internal static Box? BoxOf(int x, int y, int w, int h)
    {
        var vp = UiViewport.FromWindow(w, h);
        var (lx, ly) = vp.BottomRightPoint(CenterXRatio, CenterYRatio);
        var cx = x + (int)Math.Round(lx);
        var cy = y + (int)Math.Round(ly);
        var r = Math.Max(12, vp.RefH * RadiusRatio);
        var half = (int)Math.Ceiling(r * 1.80) + 1;
        var side = half * 2;
        var srcX = cx - half;
        var srcY = cy - half;

        // 图标框跑出游戏窗口外 = 这个分辨率下比例对不上（或窗口被裁），别硬猜
        if (srcX < x || srcY < y || srcX + side > x + w || srcY + side > y + h)
        {
            return null;
        }

        return new Box(srcX, srcY, side, r);
    }

    /// <summary>算特征：图标中央纯白占比 + 进度环均值。真机和离线读同一份代码。</summary>
    internal static IconReading Scan(SD.Bitmap bmp, Box box, double numWhiteRatio, long atMs,
        byte[]? scratch = null)
    {
        var side = box.Side;
        var r = box.R;
        var half = side / 2;

        var rect = new SD.Rectangle(0, 0, side, side);
        var data = bmp.LockBits(rect, SD.Imaging.ImageLockMode.ReadOnly, SD.Imaging.PixelFormat.Format32bppArgb);
        var stride = data.Stride;
        var bytes = scratch is not null && scratch.Length >= stride * side ? scratch : new byte[stride * side];
        System.Runtime.InteropServices.Marshal.Copy(data.Scan0, bytes, 0, bytes.Length);
        bmp.UnlockBits(data);

        var numR = r * 0.55;
        var numH = r * 0.30;
        var ringIn = r * 0.84;
        var ringOut = r * 1.02;
        var disc = r * 0.95;

        var numTotal = 0;
        var numWhite = 0;
        var numSum = 0.0;
        var ringSum = 0.0;
        var ringCount = 0;
        var maxLuma = 0.0;
        var keyTotal = 0;
        var keyWhite = 0;

        for (var py = 0; py < side; py++)
        {
            var dy = py - half + 0.5;
            var row = py * stride;

            for (var px = 0; px < side; px++)
            {
                var dx = px - half + 0.5;
                var i = row + px * 4;
                var luma = 0.299 * bytes[i + 2] + 0.587 * bytes[i + 1] + 0.114 * bytes[i];

                var adx = Math.Abs(dx);
                var ady = Math.Abs(dy);

                if (adx <= numR && ady <= numH)
                {
                    numTotal++;
                    numSum += luma;
                    if (luma >= WhiteLuma)
                    {
                        numWhite++;
                    }
                }

                if (adx <= KeyMinDx * r && dy >= KeyMinDy * r && dy <= KeyMaxDy * r)
                {
                    keyTotal++;
                    if (luma >= WhiteLuma)
                    {
                        keyWhite++;
                    }
                }

                var dist = Math.Sqrt(dx * dx + dy * dy);

                if (dist <= disc && luma > maxLuma)
                {
                    maxLuma = luma;
                }

                if (dist >= ringIn && dist <= ringOut)
                {
                    ringSum += luma;
                    ringCount++;
                }
            }
        }

        if (maxLuma < BlackLuma)
        {
            // 整块全黑：独占全屏抓不到、或者窗口被别的东西挡住，这时候任何判断都不能信
            return new IconReading(IconPhase.Unknown, IconHealth.BlackFrame, 0, 0, atMs);
        }

        var keyRatio = keyTotal == 0 ? 0 : (double)keyWhite / keyTotal;

        if (keyRatio < HudWhiteFloor)
        {
            // 开大动画 / ESC 菜单 / 过场：整片 HUD 被收走，此刻图标区里看到什么都不是冷却数字
            return new IconReading(IconPhase.Unknown, IconHealth.HudHidden, 0, 0, atMs)
                with { NumMean = 0, HudWhite = Math.Round(keyRatio, 3) };
        }

        var ratio = numTotal == 0 ? 0 : (double)numWhite / numTotal;
        var numMean = numTotal == 0 ? 0 : numSum / numTotal;
        var ringMean = ringCount == 0 ? 0 : ringSum / ringCount;
        var phase = ratio >= numWhiteRatio && numMean <= MaxNumMean ? IconPhase.Cooling : IconPhase.Ready;
        var charges = ChargeSignature(bytes, stride, side, half, r);

        return new IconReading(phase, IconHealth.Ok, Math.Round(ratio, 4), Math.Round(ringMean, 1), atMs)
            with
            {
                NumMean = Math.Round(numMean, 1),
                HudWhite = Math.Round(keyRatio, 3),
                ChargeSig = charges,
            };
    }

    /// <summary>
    /// 三个菱形槽位各读一个 2 bit 类别（0=无/背景、1=青、2=黄、3=灰），拼成 6 bit 签名。
    /// 签名变化 = 段数状态真的变了；签名不变 = 这一按既没消耗也没获得段数（起飞、落地、空按）。
    /// </summary>
    internal static int ChargeSignature(byte[] bytes, int stride, int side, int half, double r)
    {
        var core = Math.Max(1, (int)Math.Round(ChargeCore * (r / 73.0)));
        var sig = 0;

        for (var i = 0; i < ChargeSlots.Length; i++)
        {
            var cx = (int)Math.Round(half + ChargeSlots[i].Dx * r);
            var cy = (int)Math.Round(half + ChargeSlots[i].Dy * r);

            var sr = 0.0;
            var sg = 0.0;
            var sb = 0.0;
            var n = 0;

            for (var y = Math.Max(0, cy - core); y <= Math.Min(side - 1, cy + core); y++)
            {
                var row = y * stride;

                for (var x = Math.Max(0, cx - core); x <= Math.Min(side - 1, cx + core); x++)
                {
                    var p = row + x * 4;
                    sb += bytes[p];
                    sg += bytes[p + 1];
                    sr += bytes[p + 2];
                    n++;
                }
            }

            if (n == 0)
            {
                continue;
            }

            sig |= ClassifyCharge(sr / n, sg / n, sb / n) << (i * 2);
        }

        return sig;
    }

    /// <summary>中心色 → 类别。阈值按 4K 实测四类中心色的间隙定的，彼此都留了一倍以上余量。</summary>
    internal static int ClassifyCharge(double r, double g, double b)
    {
        if (r < 60 && g > 165 && b > 180)
        {
            return 1;
        }

        if (r > 150 && g > 170 && b < 165)
        {
            return 2;
        }

        if (r > 105 && Math.Abs(r - g) < 25 && Math.Abs(g - b) < 25)
        {
            return 3;
        }

        return 0;
    }

    /// <summary>
    /// --dump-box：抓一张游戏窗口，把运行时算出来的每个采样区域画上去存成图。
    /// 离线用截图自证时框是按整屏推的，运行时是按游戏窗口推的 —— 两者不一致时只有这张图能看出来。
    /// </summary>
    public static string DumpBox(string outPath, int winX, int winY, int winW, int winH)
    {
        var box = BoxOf(winX, winY, winW, winH);

        if (box is null)
        {
            return $"图标框在窗口 ({winX},{winY}) {winW}x{winH} 之外，比例对不上";
        }

        var b = box.Value;
        using var shot = new SD.Bitmap(winW, winH, SD.Imaging.PixelFormat.Format32bppArgb);
        using (var g0 = SD.Graphics.FromImage(shot))
        {
            g0.CopyFromScreen(winX, winY, 0, 0, new SD.Size(winW, winH), SD.CopyPixelOperation.SourceCopy);
        }

        var cx = b.SrcX - winX + b.Side / 2;
        var cy = b.SrcY - winY + b.Side / 2;
        var r = b.R;

        using var gfx = SD.Graphics.FromImage(shot);
        using var white = new SD.Pen(SD.Color.FromArgb(0xC8, 0xFF, 0xFF, 0xFF), 2f);
        using var red = new SD.Pen(SD.Color.FromArgb(0xE0, 0xFF, 0x40, 0x40), 2f);
        using var lime = new SD.Pen(SD.Color.FromArgb(0xE0, 0x40, 0xFF, 0x60), 2f);
        using var cyan = new SD.Pen(SD.Color.FromArgb(0xE0, 0x40, 0xC0, 0xFF), 2f);
        using var yellow = new SD.Pen(SD.Color.FromArgb(0xE0, 0xFF, 0xE0, 0x40), 2f);

        gfx.DrawEllipse(white, (float)(cx - r), (float)(cy - r), (float)(2 * r), (float)(2 * r));
        gfx.DrawEllipse(red, (float)(cx - r * 0.55), (float)(cy - r * 0.30), (float)(r * 1.1), (float)(r * 0.6));
        gfx.DrawEllipse(lime, (float)(cx - r * 0.95), (float)(cy - r * 0.95), (float)(r * 1.9), (float)(r * 1.9));
        gfx.DrawRectangle(cyan, (float)(cx - KeyMinDx * r), (float)(cy + KeyMinDy * r), (float)(KeyMinDx * 2 * r), (float)((KeyMaxDy - KeyMinDy) * r));

        for (var i = 0; i < ChargeSlots.Length; i++)
        {
            var sx = cx + ChargeSlots[i].Dx * r;
            var sy = cy + ChargeSlots[i].Dy * r;
            gfx.DrawEllipse(yellow, (float)(sx - 8), (float)(sy - 8), 16, 16);
            gfx.DrawLine(yellow, (float)(sx - 14), (float)sy, (float)(sx + 14), (float)sy);
            gfx.DrawLine(yellow, (float)sx, (float)(sy - 14), (float)sx, (float)(sy + 14));
        }

        var crop = new SD.Rectangle(Math.Max(0, cx - 200), Math.Max(0, cy - 200), 400, 400);
        if (crop.X + crop.Width > shot.Width)
        {
            crop.Width = shot.Width - crop.X;
        }

        if (crop.Y + crop.Height > shot.Height)
        {
            crop.Height = shot.Height - crop.Y;
        }

        using var zoomed = new SD.Bitmap(crop.Width * 3, crop.Height * 3, SD.Imaging.PixelFormat.Format32bppArgb);

        using (var gz = SD.Graphics.FromImage(zoomed))
        {
            gz.InterpolationMode = SD.Drawing2D.InterpolationMode.NearestNeighbor;
            gz.PixelOffsetMode = SD.Drawing2D.PixelOffsetMode.Half;
            gz.DrawImage(shot, new SD.Rectangle(0, 0, zoomed.Width, zoomed.Height), crop, SD.GraphicsUnit.Pixel);
        }

        zoomed.Save(outPath, SD.Imaging.ImageFormat.Png);

        using var cropBmp = shot.Clone(new SD.Rectangle(b.SrcX - winX, b.SrcY - winY, b.Side, b.Side), SD.Imaging.PixelFormat.Format32bppArgb);
        var reading = Scan(cropBmp, new Box(0, 0, b.Side, b.R), NumWhiteRatioStatic, 0);

        return $"窗口({winX},{winY}) {winW}x{winH} 图标中心=({cx + winX},{cy + winY}) r={b.R:0.#} "
             + $"→ 相位 {reading.Phase}/{reading.Health} 纯白 {reading.NumWhite:0.000} 中央均值 {reading.NumMean:0.0} "
             + $"进度环 {reading.RingMean:0.0} 键帽白 {reading.HudWhite:0.000} 签名 {reading.ChargeSig:X2} [{reading.ChargeSlots}] "
             + $"放大图 {outPath}";
    }

    private const double NumWhiteRatioStatic = 0.02;

    /// <summary>--icon-file：拿一张桌面截图当输入跑同一份判据，用来在真机之外先自证一次。</summary>
    public static string MeasureFile(string path, double numWhiteRatio)
    {
        using var img = new SD.Bitmap(path);
        var box = BoxOf(0, 0, img.Width, img.Height);

        if (box is null)
        {
            return $"{Path.GetFileName(path)}: 图标框在 {img.Width}x{img.Height} 外，比例对不上";
        }

        var b = box.Value;
        using var crop = img.Clone(new SD.Rectangle(b.SrcX, b.SrcY, b.Side, b.Side), SD.Imaging.PixelFormat.Format32bppArgb);
        var reading = Scan(crop, b, numWhiteRatio, 0);

        return $"{Path.GetFileName(path)}: {img.Width}x{img.Height} 框=({b.SrcX},{b.SrcY}) {b.Side}px r={b.R:0.#} "
             + $"→ {reading.Phase}/{reading.Health} 段数签名={reading.ChargeSig:X2} 青菱={reading.CyanCharges}"
             + $"（纯白占比 {reading.NumWhite:0.000}，中央均值 {reading.NumMean:0.0}，进度环 {reading.RingMean:0.0}，"
             + $"键帽白 {reading.HudWhite:0.000}，门槛 {numWhiteRatio:0.000}）";
    }

    public void Dispose()
    {
        _running = false;
        _wake?.Set();
        var joined = _thread is null || _thread.Join(500);
        _wake?.Dispose();
        _probe?.Dispose();
        if (joined)
        {
            _gfx?.Dispose();
            _bmp?.Dispose();
        }
    }
}
