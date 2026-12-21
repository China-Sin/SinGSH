namespace SinGSH.Core;

/// <summary>
/// 队伍栏「这一帧画全了没有」的判据（纯逻辑，不碰屏幕）。
///
/// 2026-10-25 真机日志（20261021 一天 1751 次）：加载中/切屏那几帧，队伍栏是**半张**的 ——
/// 有的行全黑、有的行还留着上一帧的章。那种帧上有两个后果：
/// ① 名字条带读出来是空的，一整套 OCR 白跑（真机一次约 0.57s）；
/// ② 章的底色分布会把"只剩一行的半张队伍栏"判成当前号位（那一帧灰 648 就锁到 2 号），
///    于是接下来按的 E 全记到错的角色头上。
///
/// 判据：每个号位的数字章都算出足够的"亮像素"（灰底章 + 白底章）才算画出来；
/// 采样是每 2px 取一个点，样本数 ≈ 章面积/4，所以门槛按章面积给（约 12% 的样本）。
/// </summary>
public static class PartyBarVisibility
{
    /// <summary>一个号位的数字章要亮到多少像素才算"画出来了"。</summary>
    public static int MinBrightPixels(int badgeWidth, int badgeHeight)
        => Math.Max(6, badgeWidth * badgeHeight / 32);

    /// <summary>某一行画出来了没有（灰底章 + 白底章的像素数达标即可）。</summary>
    public static bool IsRowVisible(int grey, int white, int minBrightPixels)
        => grey + white >= minBrightPixels;

    /// <summary>
    /// 竖条数字带单格判定：除了灰/白底像素达标外，还必须存在一定比例的暗笔画/边缘像素（luma &lt; 140），
    /// 滤掉纯白天空/加载白屏（暗像素 0%）与纯灰墙面/菜单底色（暗像素 0%），同时兼容雪地上的半透明灰底当前号位章。
    /// </summary>
    public static bool IsBadgeVisible(int grey, int white, int totalSamples, int minBrightPixels)
    {
        if (grey + white < minBrightPixels || totalSamples <= 0)
        {
            return false;
        }

        var nonBright = totalSamples - grey - white;
        var minContrast = Math.Max(4, totalSamples / 100); // 至少 1%（且 ≥4 像素）暗笔画/边界像素
        return nonBright >= minContrast;
    }

    /// <summary>
    /// 真实队伍栏的白色方块校验：只要队伍人数 ≥ 2，必然只有 1 个当前操控号位是灰底，
    /// 其余非当前号位都是纯白底（White ≥ 50）；若检出 ≥ 2 个方块却全部是 White &lt; 50 的纯灰块，
    /// 说明是菜单/对话/过剧情的灰底界面而非队伍栏，直接过滤避免无谓跑数字 OCR。
    /// 1 人队仅 1 个当前灰底方块，直接放行。
    /// </summary>
    public static bool HasValidWhiteBadges(IReadOnlyList<int> whiteCounts)
    {
        if (whiteCounts.Count == 0)
        {
            return false;
        }

        if (whiteCounts.Count == 1)
        {
            return true;
        }

        for (var i = 0; i < whiteCounts.Count; i++)
        {
            if (whiteCounts[i] >= 50)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// 根据竖条数字带内各半步长位置（0..6）实际 OCR 读出的数字（1..4）精确判定队伍人数布局：
    /// 所有 (半步长索引, 数字) 组合在 1/2/3/4 人队间互不重叠：
    /// - 4人队：(0→1), (2→2), (4→3), (6→4) —— 只要任一格确认属于 4 人队，即按 4 人队精准扫描 [1,2,3,4]；
    /// - 3人队：(1→1), (3→2), (5→3) —— 必须读到数字 1（「没有 1 就没有 2、3」）；
    /// - 2人队：(2→1), (4→2) —— 必须读到数字 1；
    /// - 1人队：(3→1) —— 必须读到数字 1。
    /// </summary>
    public static (bool Confirmed, int PartySize, IReadOnlyList<int> TargetSlots) ResolveLayoutFromDigits(
        IReadOnlyList<(int HalfStepIndex, int? Digit)> reads)
    {
        var votes = new int[5]; // 1..4
        var hasOneFor = new bool[5];

        foreach (var (hs, digit) in reads)
        {
            if (digit is null or < 1 or > 4)
            {
                continue;
            }

            var matchedSize = (hs, digit.Value) switch
            {
                (0, 1) or (2, 2) or (4, 3) or (6, 4) => 4,
                (1, 1) or (3, 2) or (5, 3) => 3,
                (2, 1) or (4, 2) => 2,
                (3, 1) => 1,
                _ => 0,
            };

            if (matchedSize == 0)
            {
                continue;
            }

            votes[matchedSize]++;
            if (digit.Value == 1)
            {
                hasOneFor[matchedSize] = true;
            }
        }

        var bestSize = 0;
        var bestVotes = 0;
        for (var size = 4; size >= 1; size--)
        {
            if (votes[size] > bestVotes)
            {
                bestVotes = votes[size];
                bestSize = size;
            }
        }

        if (bestSize == 0 || bestVotes == 0)
        {
            return (false, 0, Array.Empty<int>());
        }

        // 1~3 人队必须识别到 1 号位数字（「没有 1 就没有 2、3」）；
        // 4 人队只要确认是 4 人布局（例如中间两格读出 2、3 或底格读出 4），直接精准扫描 4 个号位。
        if (bestSize < 4 && !hasOneFor[bestSize])
        {
            return (false, 0, Array.Empty<int>());
        }

        var slots = Enumerable.Range(1, bestSize).ToArray();
        return (true, bestSize, slots);
    }

    /// <summary>四行都画出来了才算队伍栏这一帧可用。空列表按"不可用"处理。</summary>
    public static bool IsBarVisible(IReadOnlyList<(int Grey, int White)> rows, int minBrightPixels)
    {
        if (rows.Count == 0)
        {
            return false;
        }

        foreach (var (grey, white) in rows)
        {
            if (!IsRowVisible(grey, white, minBrightPixels))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// 从右侧竖长方形数字带的 7 个半步长采样位（0.0, 0.5, 1.0, 1.5, 2.0, 2.5, 3.0 行）推断当前队伍人数布局（1/2/3/4 人队）
    /// 以及每个可见数字方块对应的真实号位（1..partySize）与半步长索引。
    /// </summary>
    public static (int PartySize, IReadOnlyList<(int Slot, int HalfStepIndex)> VisibleSlots) InferPartyLayout(
        IReadOnlyList<bool> halfStepVisible)
    {
        if (halfStepVisible.Count < 7)
        {
            return (0, Array.Empty<(int, int)>());
        }

        // 原神 1~4 人队均垂直居中：4人={0,2,4,6}、3人={1,3,5}、2人={2,4}、1人={3}
        var layouts = new (int PartySize, int[] Indices)[]
        {
            (4, [0, 2, 4, 6]),
            (3, [1, 3, 5]),
            (2, [2, 4]),
            (1, [3]),
        };

        var totalVisible = 0;
        for (var i = 0; i < 7; i++)
        {
            if (halfStepVisible[i]) totalVisible++;
        }

        if (totalVisible == 0)
        {
            return (0, Array.Empty<(int, int)>());
        }

        var bestSize = 0;
        var bestScore = int.MinValue;
        int[]? bestIndices = null;

        foreach (var (partySize, indices) in layouts)
        {
            var hits = 0;
            foreach (var idx in indices)
            {
                if (halfStepVisible[idx]) hits++;
            }

            if (hits == 0)
            {
                continue;
            }

            var misses = indices.Length - hits;
            var outside = totalVisible - hits;
            var score = hits * 3 - misses * 2 - outside * 2;

            if (score > bestScore)
            {
                bestScore = score;
                bestSize = partySize;
                bestIndices = indices;
            }
        }

        if (bestIndices is null || bestSize == 0)
        {
            return (0, Array.Empty<(int, int)>());
        }

        var result = new List<(int Slot, int HalfStepIndex)>(bestIndices.Length);
        for (var i = 0; i < bestIndices.Length; i++)
        {
            if (halfStepVisible[bestIndices[i]])
            {
                result.Add((i + 1, bestIndices[i]));
            }
        }

        return (bestSize, result);
    }
}
