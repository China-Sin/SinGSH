namespace SkillTimer.Core;

/// <summary>
/// 按 F 后要检查/点击的确认坐标。X/Y 是相对游戏客户区的 0~1 比例，换分辨率不漂。
/// Search/MinGold/MaxGold/MaxBox 是金环校验参数；普通玩家只需要改 Name/X/Y。
/// </summary>
public sealed class FClickAnchor
{
    public string Name { get; set; } = "";
    public double X { get; set; }
    public double Y { get; set; }

    /// <summary>在坐标周围搜索金环的额外半径（像素，4K 基准）。</summary>
    public int Search { get; set; } = 40;

    public int MinGold { get; set; }

    public int MaxGold { get; set; } = int.MaxValue;

    public int MaxBox { get; set; } = 60;

    public FClickAnchor Clone() => new()
    {
        Name = Name,
        X = X,
        Y = Y,
        Search = Search,
        MinGold = MinGold,
        MaxGold = MaxGold,
        MaxBox = MaxBox,
    };
}

/// <summary>内置 F 锚点。配置里没有 fClickAnchors 时用这一份；开发者模式保存后会写整份列表。</summary>
/// <remarks>
/// 2026-11-08 用户要求「识别方式统一，位置不动」：五个锚点共用同一套金环判据
/// （MinGold/MaxGold/MaxBox 一律 450~900、外框 ≤60），Search 保留各自的位置容差，X/Y 不动。
/// 取 450~900 是按 4K 实测环 ≈615 金像素给的 ±47% 缓冲，比原来组队/锻造的 520~780 松一档。
/// 同日用户把「购买/提示确认」在游戏画面上拖到 (0.5263, 0.7236) 并采纳，内置坐标改成这份实测值。
/// </remarks>
public static class FClickAnchors
{
    /// <summary>统一后的金环像素下限。</summary>
    public const int UnifiedMinGold = 450;

    /// <summary>统一后的金环像素上限。</summary>
    public const int UnifiedMaxGold = 900;

    /// <summary>统一后的环外接框上限（判据框 64×64，超过 60 没意义）。</summary>
    public const int UnifiedMaxBox = 60;

    public static IReadOnlyList<FClickAnchor> Defaults { get; } = new List<FClickAnchor>
    {
        new() { Name = "购买/提示确认", X = 0.5263, Y = 0.7236, Search = 44, MinGold = UnifiedMinGold, MaxGold = UnifiedMaxGold, MaxBox = UnifiedMaxBox },
        new() { Name = "合成/获得确认", X = 0.4286, Y = 0.8375, Search = 36, MinGold = UnifiedMinGold, MaxGold = UnifiedMaxGold, MaxBox = UnifiedMaxBox },
        new() { Name = "组队接受确认", X = 0.7980, Y = 0.6770, Search = 40, MinGold = UnifiedMinGold, MaxGold = UnifiedMaxGold, MaxBox = UnifiedMaxBox },
        new() { Name = "锻造放入确认", X = 0.5344, Y = 0.7574, Search = 36, MinGold = UnifiedMinGold, MaxGold = UnifiedMaxGold, MaxBox = UnifiedMaxBox },
        new() { Name = "锻造交付确认", X = 0.7760, Y = 0.9444, Search = 36, MinGold = UnifiedMinGold, MaxGold = UnifiedMaxGold, MaxBox = UnifiedMaxBox },
        new() { Name = "每日委托确定", X = 0.5266, Y = 0.7009, Search = 40, MinGold = UnifiedMinGold, MaxGold = UnifiedMaxGold, MaxBox = UnifiedMaxBox },
        new() { Name = "声望任务", X = 0.4096, Y = 0.7977, Search = 40, MinGold = UnifiedMinGold, MaxGold = UnifiedMaxGold, MaxBox = UnifiedMaxBox },
    };

    public static List<FClickAnchor> CloneDefaults() => Defaults.Select(a => a.Clone()).ToList();

    /// <summary>null = 还没配置过，用内置；空列表 = 用户明确把坐标全删了。</summary>
    public static List<FClickAnchor> Effective(IReadOnlyList<FClickAnchor>? configured)
        => configured is null
            ? CloneDefaults()
            : configured.Where(a => a is not null).Select(a => a.Clone()).ToList();
}
