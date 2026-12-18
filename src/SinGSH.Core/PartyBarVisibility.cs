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
    /// 竖条数字带单格判定：除了灰/白底像素达标外，还必须存在一定比例的暗笔画/边缘像素（luma &lt; 140，真实数字章约 20%~26%），
    /// 用于滤掉纯白天空/加载白屏（暗像素 0%）与纯灰墙面/菜单底色（暗像素 0%），避免 2 人队被背景误判成 4 人队。
    /// </summary>
    public static bool IsBadgeVisible(int grey, int white, int totalSamples, int minBrightPixels)
    {
        if (grey + white < minBrightPixels || totalSamples <= 0)
        {
            return false;
        }

        var nonBright = totalSamples - grey - white;
        var minContrast = Math.Max(4, totalSamples / 20); // 至少 5% 暗笔画/边界像素
        return nonBright >= minContrast;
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
