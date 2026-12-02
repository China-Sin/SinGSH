namespace SkillTimer.Core;

/// <summary>
/// 队伍共鸣里**会影响冷却**的那一条：双风（队伍里 ≥2 个风元素角色）⇒ 元素战技冷却时间缩短 5%。
///
/// 为什么要有它（用户 2026-10-17 实测发现）：芭芭拉点按 E 表值 32 秒，游戏里那一圈只有 ~30.5 秒，
/// 差的 1.5 秒就是 32 × 0.05。他队里两个风（梦见月瑞希 + 砂糖）⇒ 触发共鸣。
///
/// 三条口径：
/// ① **≥2 才算，3 个、4 个风也只算一次 5%**（共鸣不叠加，这是游戏本身的规则）；
/// ② 主角按 <see cref="GameSettings.TravelerElement"/> 数，不按游戏里那个玩家自取的名字 ——
///    名字是「失序」这种 BWIKI 查不到的词，只有元素是确定的；
/// ③ 元素查不到的角色（目前只有「奇偶」，页面上写「与旅行者相同」）**不计入**，
///    宁可少减这 5%，也不要凭猜多减 —— 多减会让红条比游戏早结束，那正是用户最烦的错法。
///
/// 顺序也要钉死：**先按共鸣缩，再加前摇**（<c>cd × 0.95 + 0.3</c>）。
/// 反过来把前摇也乘进 0.95，等于偷偷把用户要的那 0.3 秒削成 0.285 秒。
/// </summary>
public static class Resonance
{
    /// <summary>双风给元素战技的冷却缩减。只有这一档共鸣动冷却，其它六对都不动。</summary>
    public const double AnemoCooldownFactor = 0.95;

    /// <summary>这支队伍里有几个风。空名字（那一格没配人）和元素未知的都不算。</summary>
    public static int CountAnemo(IReadOnlyList<string> team, string travelerElement,
        IReadOnlyDictionary<string, string>? customElements = null)
    {
        var elem = travelerElement.Trim();
        var travelerKey = elem.Length == 0 ? "" : elem + "主";
        var n = 0;

        foreach (var name in team)
        {
            var t = name?.Trim() ?? "";

            if (t.Length == 0)
            {
                continue;
            }

            // 主角在 team 里就写成「水主 / 风主」这种两字键，它不在 127 人表里，得单独认
            var isTraveler = t == travelerKey || (t.Length == 2 && t[1] == '主' && CharacterNames.TravelerElements.Contains(t[..1]));
            var resolved = isTraveler
                ? elem
                : customElements is not null && customElements.TryGetValue(t, out var custom)
                    ? custom.Trim()
                    : CharacterElements.Of(t);

            if (resolved == CharacterElements.Anemo)
            {
                n++;
            }
        }

        return n;
    }

    /// <summary>这一队的元素战技冷却倍率：双风及以上 0.95，否则 1.0。</summary>
    public static double CooldownFactor(IReadOnlyList<string> team, string travelerElement,
        IReadOnlyDictionary<string, string>? customElements = null)
        => CountAnemo(team, travelerElement, customElements) >= 2 ? AnemoCooldownFactor : 1.0;

    public static bool HasAnemoResonance(IReadOnlyList<string> team, string travelerElement,
        IReadOnlyDictionary<string, string>? customElements = null)
        => CooldownFactor(team, travelerElement, customElements) != 1.0;
}
