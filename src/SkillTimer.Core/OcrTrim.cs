namespace SkillTimer.Core;

/// <summary>
/// 把一条文字带裁到**真的有字的那一段**。
///
/// 为什么要这一步：PP-OCR 的 rec 模型按高度缩放后看整条带，队伍栏那条带固定两百多宽 ——
/// 三字名（菲谢尔）几乎填满它，两字名（七七）只有两个字还右对齐，左半边全是背景。
/// 缩到 48 高之后字被大片留白稀释，模型直接返回空串，日志里就是「这一行没读到任何汉字」。
///
/// **但要说清楚它在三种画法里各顶多少用**（2026-10-17 拿真机 4K 截图实测，<c>tools/TeamScanReplay trim</c>）：
/// 「亮字掩膜」把背景涂成一片白之后，这一步能真的收到字上；
/// 而「原样」这张图背景是流动的云和水，几乎每一列都和"四条边的均值"差得超过阈值，
/// 量下来内容宽占整条带的 98~100% —— **等于没裁**。所以别把"读空"都指望它救，
/// 条带本身要裁得准（<c>PartyScanner</c> 的那几个比例）才是治本。
///
/// 背景色取四条边的均值，阈值按"三通道差之和 > 60"判，
/// 是"明显不是背景"而不是"有一点差"，免得把半透明字的抗锯齿边当成内容把框又撑回去。
/// </summary>
public static class OcrTrim
{
    /// <summary>找不到任何内容时原样返回（绝不返回空图 —— 空图会让识别彻底没结果）。</summary>
    public static (byte[] Pixels, int W, int H) ToContent(byte[] bgra, int w, int h)
    {
        if (w < 8 || h < 8 || bgra.Length < w * h * 4)
        {
            return (bgra, w, h);
        }

        var (br, bg, bb) = BorderAverage(bgra, w, h);
        var cols = new bool[w];
        var rows = new bool[h];

        for (var y = 0; y < h; y++)
        {
            for (var x = 0; x < w; x++)
            {
                var i = (y * w + x) * 4;
                var d = Math.Abs(bgra[i + 2] - br) + Math.Abs(bgra[i + 1] - bg) + Math.Abs(bgra[i] - bb);

                if (d > 60)
                {
                    cols[x] = true;
                    rows[y] = true;
                }
            }
        }

        var x0 = Array.FindIndex(cols, c => c);
        var x1 = Array.FindLastIndex(cols, c => c);
        var y0 = Array.FindIndex(rows, r => r);
        var y1 = Array.FindLastIndex(rows, r => r);

        if (x0 < 0 || y0 < 0)
        {
            return (bgra, w, h);
        }

        const int pad = 4;
        x0 = Math.Max(0, x0 - pad);
        y0 = Math.Max(0, y0 - pad);
        x1 = Math.Min(w - 1, x1 + pad);
        y1 = Math.Min(h - 1, y1 + pad);

        // 只裁掉一点点就没必要重排像素，省一次分配
        if (x0 == 0 && y0 == 0 && x1 == w - 1 && y1 == h - 1)
        {
            return (bgra, w, h);
        }

        var nw = x1 - x0 + 1;
        var nh = y1 - y0 + 1;
        var dst = new byte[nw * nh * 4];

        for (var y = 0; y < nh; y++)
        {
            Buffer.BlockCopy(bgra, ((y0 + y) * w + x0) * 4, dst, y * nw * 4, nw * 4);
        }

        return (dst, nw, nh);
    }

    /// <summary>
    /// 把条带纵向裁到"真的有字的那几行"。
    ///
    /// 为什么需要：PP-OCR 的 rec 输入固定 48 高，而队伍栏条带是 119 高 —— 整条缩下去
    /// 字高只剩 ~16px（4K 实测字高 37~39），3 倍放大被这次缩放完全抵消。
    /// 先按行能量收紧再缩到 48，字高能翻一倍多，这是单字错（奥黛塔→奥黛答）的余量所在。
    ///
    /// 行能量用**水平梯度**（相邻像素亮度差）而不是亮度：名字是半透明白字，背景是流动的
    /// 云/水，亮度会和云重叠，但云是平滑渐变、字是高频笔画。取能量最大的一串连续区间，
    /// 两端各留 3px；找不到（整条都平滑）或裁不出明显收益时原样返回，**绝不返回空图**。
    /// </summary>
    public static (byte[] Pixels, int W, int H) ToTextBand(byte[] bgra, int w, int h)
    {
        if (w < 8 || h < 12 || bgra.Length < w * h * 4)
        {
            return (bgra, w, h);
        }

        var energy = new double[h];
        var max = 0.0;

        for (var y = 0; y < h; y++)
        {
            var row = y * w * 4;
            var sum = 0.0;

            for (var x = 1; x < w; x++)
            {
                var i = row + x * 4;
                var j = i - 4;
                var lumA = 0.114 * bgra[i] + 0.587 * bgra[i + 1] + 0.299 * bgra[i + 2];
                var lumB = 0.114 * bgra[j] + 0.587 * bgra[j + 1] + 0.299 * bgra[j + 2];
                sum += Math.Abs(lumA - lumB);
            }

            energy[y] = sum;

            if (sum > max)
            {
                max = sum;
            }
        }

        if (max <= 0)
        {
            return (bgra, w, h);
        }

        // 25% 是"明显有笔画"而不是"有一点噪声"；阈值再低会把整条半透明条带都算进来。
        var threshold = max * 0.25;
        var bestStart = -1;
        var bestEnd = -1;
        var bestSum = 0.0;
        var start = -1;

        for (var y = 0; y <= h; y++)
        {
            var hit = y < h && energy[y] >= threshold;

            if (hit && start < 0)
            {
                start = y;
            }

            if (hit || start < 0)
            {
                continue;
            }

            var end = y - 1;
            var sum = 0.0;

            for (var k = start; k <= end; k++)
            {
                sum += energy[k];
            }

            if (end - start + 1 >= 4 && sum > bestSum)
            {
                bestSum = sum;
                bestStart = start;
                bestEnd = end;
            }

            start = -1;
        }

        if (bestStart < 0)
        {
            return (bgra, w, h);
        }

        const int pad = 3;
        var y0 = Math.Max(0, bestStart - pad);
        var y1 = Math.Min(h - 1, bestEnd + pad);
        var nh = y1 - y0 + 1;

        // 裁得太狠（更像误判）或几乎没裁（没收益）都不动。
        if (nh < 12 || nh > h - 6)
        {
            return (bgra, w, h);
        }

        var dst = new byte[w * nh * 4];

        for (var y = 0; y < nh; y++)
        {
            Buffer.BlockCopy(bgra, (y0 + y) * w * 4, dst, y * w * 4, w * 4);
        }

        return (dst, w, nh);
    }

    private static (int R, int G, int B) BorderAverage(byte[] bgra, int w, int h)
    {
        long sr = 0, sg = 0, sb = 0, n = 0;

        void Add(int x, int y)
        {
            var i = (y * w + x) * 4;
            sr += bgra[i + 2];
            sg += bgra[i + 1];
            sb += bgra[i];
            n++;
        }

        for (var x = 0; x < w; x++)
        {
            Add(x, 0);
            Add(x, h - 1);
        }

        for (var y = 0; y < h; y++)
        {
            Add(0, y);
            Add(w - 1, y);
        }

        return ((int)(sr / n), (int)(sg / n), (int)(sb / n));
    }
}
