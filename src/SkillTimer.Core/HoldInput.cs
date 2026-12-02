namespace SkillTimer.Core;

/// <summary>
/// 游戏里有「长按/瞄准」动作、但 BWIKI 数值表里没有独立长按行的角色。
///
/// **不能拿"有没有 hold 数值"判断有没有长按动作**：安柏 E 长按瞄准、北斗长按蓄力弹反、
/// 娜维娅长按瞄准、芙宁娜长按切换形态，表里都只有一套点按数值（hold:null），
/// 但按住 E 时游戏并没有施放，红条必须等松手再起（2026-10-19 用户用安柏抓到的反例）。
/// 名单只能手工维护；遇到新的同类角色往这里加一行，并补一条用例。
/// </summary>
public static class HoldInput
{
    public static readonly IReadOnlySet<string> Characters = new HashSet<string>(StringComparer.Ordinal)
    {
        "安柏",   // E 长按瞄准
        "北斗",   // E 长按蓄力弹反
        "娜维娅", // E 长按瞄准
        "芙宁娜", // E 长按切换阵营形态
    };

    /// <summary>
    /// 把配置里的名单规范化成集合：null = 用出厂名单；空集合 = 用户明确清空（不要回落到出厂）。
    /// </summary>
    public static IReadOnlySet<string> Resolve(IEnumerable<string>? configured)
        => new HashSet<string>((configured ?? Characters).Select(CharacterNames.Resolve), StringComparer.Ordinal);

    /// <summary>这个角色的这个技能，长按是否需要等松手再起红条（用出厂名单）。</summary>
    public static bool WaitsForRelease(string character, SkillEntry? entry)
        => entry?.Hold is not null || Characters.Contains(CharacterNames.Resolve(character));
}
