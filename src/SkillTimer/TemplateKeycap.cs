using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;

namespace SkillTimer;

/// <summary>
/// F 键模板匹配。
///
/// 模板是 4K UI 下键帽**内部** 67×52 的灰度图（不含圆角和外框）；真实键帽约 81×66，
/// 每边差 7px，匹配到后按比例补回外框。运行时长边随窗口高度缩放，所以 1080p/2K/4K 共用一份模板。
///
/// 匹配用零均值归一化互相关（NCC）：先 4× 降采样粗搜，再全分辨率细化。F 键是不透明白底黑字，
/// 不受天气/背景影响；模板只含键帽内部，外面的草丛、石头、云都不会参与相关。
///
/// 模板缺失时返回 null，调用方退回旧的亮块判据（不会因为少一个资源就把功能弄没）。
/// </summary>
public sealed class TemplateKeycap
{
    /// <summary>模板采集时的窗口高度。模板内缩 7px 是按这个高度量的。</summary>
    public const int BaseWindowHeight = 2160;

    /// <summary>模板相对真实键帽每边内缩的像素数（4K）。</summary>
    public const int Inset = 7;

    /// <summary>F 键模板的强匹配阈值；正常扫描和快速连捡都使用它。</summary>
    public const double StrongThreshold = 0.99;

    private static readonly Lazy<TemplateKeycap?> SharedLazy = new(LoadDefault);

    /// <summary>随包模板 `assets/fkey.png`；缺失/加载失败时为 null。</summary>
    public static TemplateKeycap? Shared => SharedLazy.Value;

    [ThreadStatic] private static byte[]? _grayScratch;

    /// <summary>模板宽度（像素）。</summary>
    public int Width => _w;

    /// <summary>模板高度（像素）。</summary>
    public int Height => _h;

    private readonly byte[] _gray;
    private readonly int _w;
    private readonly int _h;
    private readonly double _mean;
    private readonly double _normSq;

    private TemplateKeycap(byte[] gray, int w, int h)
    {
        _gray = gray;
        _w = w;
        _h = h;

        var n = w * h;
        double sum = 0;

        for (var i = 0; i < n; i++)
        {
            sum += gray[i];
        }

        _mean = n == 0 ? 0 : sum / n;
        double norm = 0;

        for (var i = 0; i < n; i++)
        {
            var d = gray[i] - _mean;
            norm += d * d;
        }

        _normSq = norm;
    }

    private static TemplateKeycap? LoadDefault()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "assets", "fkey.png");

        try
        {
            if (File.Exists(path))
            {
                using var bmp = new Bitmap(path);
                return Load(bmp);
            }

            // 文件不在（只拷了 exe/dll、或用户删了 assets）时用内嵌的那一份：
            // F 模板是硬依赖，不能因为少一个资源就退回容易误判的亮块判据。
            using var stream = typeof(TemplateKeycap).Assembly.GetManifestResourceStream("SkillTimer.assets.fkey.png");

            if (stream is not null)
            {
                using var bmp = new Bitmap(stream);
                return Load(bmp);
            }

            Log.Warn($"F 键模板不存在（{path}，内嵌资源也没有），退回旧的亮块判据");
            return null;
        }
        catch (Exception e)
        {
            Log.Warn($"F 键模板加载失败（{path}）：{e.Message}；退回旧的亮块判据");
            return null;
        }
    }

    /// <summary>从 PNG 载入模板（任意尺寸；建议就是 4K 键帽内部那 67×52）。</summary>
    public static TemplateKeycap Load(string path)
    {
        using var bmp = new Bitmap(path);
        return Load(bmp);
    }

    private static TemplateKeycap Load(Bitmap source)
    {
        using var bmp = new Bitmap(source.Width, source.Height, PixelFormat.Format32bppArgb);

        using (var g = Graphics.FromImage(bmp))
        {
            g.DrawImage(source, 0, 0, source.Width, source.Height);
        }

        var rect = new Rectangle(0, 0, bmp.Width, bmp.Height);
        var data = bmp.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        var stride = Math.Abs(data.Stride);
        var raw = new byte[stride * bmp.Height];

        try
        {
            Marshal.Copy(data.Scan0, raw, 0, raw.Length);
        }
        finally
        {
            bmp.UnlockBits(data);
        }

        var gray = new byte[bmp.Width * bmp.Height];

        for (var y = 0; y < bmp.Height; y++)
        {
            var row = y * stride;
            var dst = y * bmp.Width;

            for (var x = 0; x < bmp.Width; x++)
            {
                var p = row + x * 4;
                gray[dst + x] = (byte)((raw[p] * 114 + raw[p + 1] * 587 + raw[p + 2] * 299) / 1000);
            }
        }

        return new TemplateKeycap(gray, bmp.Width, bmp.Height);
    }

    /// <summary>
    /// 在 BGRA 画面的 `searchX..searchX+searchW`、整高范围里找 F 键帽。
    /// 返回的矩形是**这块像素缓冲的坐标**；调用方自己加捕获偏移。
    /// </summary>
    public bool TryFind(byte[] bgra, int stride, int searchX, int searchW, int h, int windowHeight,
        double minScore, out Rectangle rect, out double score)
    {
        rect = default;
        score = 0;

        if (searchW < 8 || h < 8)
        {
            return false;
        }

        var expected = windowHeight > 0 ? windowHeight / (double)BaseWindowHeight : 1.0;
        expected = Math.Clamp(expected, 0.25, 2.0);

        var need = searchW * h;
        var gray = _grayScratch is not null && _grayScratch.Length >= need
            ? _grayScratch
            : (_grayScratch = new byte[need]);

        for (var y = 0; y < h; y++)
        {
            var srcRow = y * stride;
            var dstRow = y * searchW;

            for (var x = 0; x < searchW; x++)
            {
                var p = srcRow + (searchX + x) * 4;
                gray[dstRow + x] = (byte)((bgra[p] * 114 + bgra[p + 1] * 587 + bgra[p + 2] * 299) / 1000);
            }
        }

        // 窗口高度决定键帽大小；±10% 覆盖 UI 缩放/取整误差。4 档够用，档数多了只是白算。
        ReadOnlySpan<double> relScales = [0.90, 0.97, 1.03, 1.10];

        var bestScore = -1.0;
        var bestX = 0;
        var bestY = 0;
        var bestTw = 0;
        var bestTh = 0;
        var bestScale = 1.0;
        byte[]? coarse = null;
        var coarseFactor = -1;

        foreach (var rel in relScales)
        {
            var scale = expected * rel;
            var tw = (int)Math.Round(_w * scale);
            var th = (int)Math.Round(_h * scale);

            if (tw < 12 || th < 10 || tw > searchW || th > h)
            {
                continue;
            }

            var tpl = ResizeGray(_gray, _w, _h, tw, th);
            var (tMean, tNorm) = MeanNorm(tpl);

            if (tNorm <= 1e-6)
            {
                continue;
            }

            // 粗搜：模板最小边约 12px 时开始降采样，4K 下就是 4×。
            var f = Math.Max(1, Math.Min(tw, th) / 12);
            var cw = searchW / f;
            var ch = h / f;
            var ctw = tw / f;
            var cth = th / f;

            if (cw < ctw || ch < cth || ctw < 5 || cth < 4)
            {
                continue;
            }

            if (f != coarseFactor)
            {
                coarse = Downscale(gray, searchW, h, f);
                coarseFactor = f;
            }

            var ctpl = ResizeGray(_gray, _w, _h, ctw, cth);
            var (ctMean, ctNorm) = MeanNorm(ctpl);

            if (ctNorm <= 1e-6)
            {
                continue;
            }

            var n = ctw * cth;
            var cBest = -1.0;
            var cBestX = 0;
            var cBestY = 0;

            // 粗搜隔 2 像素取点：细化窗口会覆盖回来，省 3/4 的粗算。
            for (var cy = 0; cy <= ch - cth; cy += 2)
            {
                for (var cx = 0; cx <= cw - ctw; cx += 2)
                {
                    int sum = 0;
                    int sumSq = 0;
                    int dot = 0;

                    for (var yy = 0; yy < cth; yy++)
                    {
                        var row = (cy + yy) * cw;

                        for (var xx = 0; xx < ctw; xx++)
                        {
                            int v = coarse![row + cx + xx];
                            sum += v;
                            sumSq += v * v;
                            dot += v * ctpl[yy * ctw + xx];
                        }
                    }

                    var meanI = (double)sum / n;
                    var varI = sumSq - sum * meanI;

                    if (varI <= 1e-6)
                    {
                        continue;
                    }

                    var ncc = (dot - n * meanI * ctMean) / Math.Sqrt(varI * ctNorm);

                    if (ncc > cBest)
                    {
                        cBest = ncc;
                        cBestX = cx;
                        cBestY = cy;
                    }
                }
            }

            if (cBest < 0.25)
            {
                continue;
            }

            // 细化：在粗搜位置附近按全分辨率重算 NCC（±f+2 覆盖隔点采样）。
            var x0 = Math.Max(0, cBestX * f - f - 2);
            var x1 = Math.Min(searchW - tw, cBestX * f + f + 2);
            var y0 = Math.Max(0, cBestY * f - f - 2);
            var y1 = Math.Min(h - th, cBestY * f + f + 2);

            var fullBest = -1.0;
            var fullX = 0;
            var fullY = 0;
            var fullN = tw * th;

            for (var y = y0; y <= y1; y++)
            {
                for (var x = x0; x <= x1; x++)
                {
                    int sum = 0;
                    int sumSq = 0;
                    int dot = 0;

                    for (var yy = 0; yy < th; yy++)
                    {
                        var row = (y + yy) * searchW;

                        for (var xx = 0; xx < tw; xx++)
                        {
                            int v = gray[row + x + xx];
                            sum += v;
                            sumSq += v * v;
                            dot += v * tpl[yy * tw + xx];
                        }
                    }

                    var meanI = (double)sum / fullN;
                    var varI = sumSq - sum * meanI;

                    if (varI <= 1e-6)
                    {
                        continue;
                    }

                    var ncc = (dot - fullN * meanI * tMean) / Math.Sqrt(varI * tNorm);

                    if (ncc > fullBest)
                    {
                        fullBest = ncc;
                        fullX = x;
                        fullY = y;
                    }
                }
            }

            if (fullBest > bestScore)
            {
                bestScore = fullBest;
                bestX = fullX;
                bestY = fullY;
                bestTw = tw;
                bestTh = th;
                bestScale = scale;
            }
        }

        score = bestScore;

        if (bestScore < minScore)
        {
            return false;
        }

        // 模板是键帽内部；补回外框才是交给 OCR 的键帽矩形。
        // 不强制要求外框留在搜索带内：长名字会把键帽推到带边，外框可能探出去几个像素，
        // 但仍在游戏画面里；只拒绝跑出缓冲左/上边界的匹配。
        var inset = (int)Math.Round(Inset * bestScale);
        var fullW = bestTw + inset * 2;
        var fullH = bestTh + inset * 2;
        var rx = searchX + bestX - inset;
        var ry = bestY - inset;

        if (rx < 0 || ry < 0)
        {
            return false;
        }

        rect = new Rectangle(rx, ry, fullW, fullH);
        return true;
    }

    private static (double Mean, double NormSq) MeanNorm(byte[] data)
    {
        var n = data.Length;

        if (n == 0)
        {
            return (0, 0);
        }

        double sum = 0;

        foreach (var v in data)
        {
            sum += v;
        }

        var mean = sum / n;
        double norm = 0;

        foreach (var v in data)
        {
            var d = v - mean;
            norm += d * d;
        }

        return (mean, norm);
    }

    private static byte[] ResizeGray(byte[] src, int sw, int sh, int dw, int dh)
    {
        if (dw == sw && dh == sh)
        {
            return (byte[])src.Clone();
        }

        var dst = new byte[dw * dh];

        for (var y = 0; y < dh; y++)
        {
            var sy = ((y + 0.5) * sh / dh) - 0.5;
            var y0 = Math.Clamp((int)Math.Floor(sy), 0, sh - 1);
            var y1 = Math.Min(y0 + 1, sh - 1);
            var fy = Math.Clamp(sy - y0, 0.0, 1.0);

            for (var x = 0; x < dw; x++)
            {
                var sx = ((x + 0.5) * sw / dw) - 0.5;
                var x0 = Math.Clamp((int)Math.Floor(sx), 0, sw - 1);
                var x1 = Math.Min(x0 + 1, sw - 1);
                var fx = Math.Clamp(sx - x0, 0.0, 1.0);

                var p00 = src[y0 * sw + x0];
                var p10 = src[y0 * sw + x1];
                var p01 = src[y1 * sw + x0];
                var p11 = src[y1 * sw + x1];

                var top = p00 + (p10 - p00) * fx;
                var bottom = p01 + (p11 - p01) * fx;
                dst[y * dw + x] = (byte)Math.Round(top + (bottom - top) * fy);
            }
        }

        return dst;
    }

    /// <summary>按 factor×factor 做一次盒平均降采样。</summary>
    private static byte[] Downscale(byte[] src, int w, int h, int factor)
    {
        var cw = w / factor;
        var ch = h / factor;
        var dst = new byte[cw * ch];

        for (var y = 0; y < ch; y++)
        {
            for (var x = 0; x < cw; x++)
            {
                var sum = 0;

                for (var dy = 0; dy < factor; dy++)
                {
                    var row = (y * factor + dy) * w;

                    for (var dx = 0; dx < factor; dx++)
                    {
                        sum += src[row + x * factor + dx];
                    }
                }

                dst[y * cw + x] = (byte)(sum / (factor * factor));
            }
        }

        return dst;
    }
}
