namespace SkillTimer.Core;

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
}
