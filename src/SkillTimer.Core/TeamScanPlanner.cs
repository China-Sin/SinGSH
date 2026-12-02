namespace SkillTimer.Core;

public enum ScanVerdict
{
    /// <summary>四行都认出来了，可以改 team。</summary>
    Apply,

    /// <summary>投票完仍有号位认不出来 —— 弹框问用户那一行是谁（主角或某个角色），不要自己猜。</summary>
    AskUser,
}

/// <summary>
/// 一行读数的判定输入。Name 是匹配器认出的角色名（没认出来为 null），
/// Distance 是离那个名字差几个字（换字或漏字都算），不可比时为 -1。
/// </summary>
public readonly record struct ScanRow(int Slot, string Raw, bool Ok, int Distance, string Reason, string? Name = null);

public readonly record struct ScanDecision(ScanVerdict Verdict, IReadOnlyList<int> Slots, string Reason);

/// <summary>
/// 「四行全对才改」这条不放宽，但**不再要求某一帧四行同时全对**。
///
/// 真机日志里单行读空的比例是 27%（白字压在流动的云/水特效上，操控行最严重），
/// 于是「一帧四行全对」的概率只有四成上下 —— 用户按十几次 F11 有一半以上整组失败，
/// 而失败的那些次里，其实每一行都在**别的帧**里读对过。
/// 所以改成每个号位各自攒票：任一帧认出来就算数，几帧认出不一样的人则判「读数不一致」。
///
/// 主角是结构性例外：游戏里主角那一行显示的是**玩家自己起的名字**（实测有人叫「失序」），
/// 封闭集合里永远没有它。但认不出的一行不一定是主角 —— 也可能是别的角色被读糊了，
/// 所以 AskUser 的弹框要两条路都给（是主角 / 是其他角色），不能默认扣到主角头上。
/// </summary>
public static class TeamScanPlanner
{
    /// <summary>整帧四行一个汉字都没读到 —— 多半是切场景/加载那一瞬间，不该算一次重试。</summary>
    public static bool IsBlankFrame(IReadOnlyList<ScanRow> rows)
        => rows.Count > 0 && rows.All(r => !r.Ok && NameMatcher.Clean(r.Raw).Length == 0);
}

/// <summary>
/// 攒若干帧的读数，按号位投票。不是线程安全的：识别流程本来就是一条 async 串下来的。
/// </summary>
public sealed class TeamScanVoter
{
    private readonly Dictionary<int, List<(string Name, int Distance)>> _votes = [];
    private readonly Dictionary<int, string> _displayRaw = [];
    private readonly Dictionary<int, string> _lastReason = [];

    /// <summary>喂进一帧。返回 false = 整帧空白（画面没就绪），调用方可以不消耗重试次数。</summary>
    public bool Feed(IReadOnlyList<ScanRow> rows)
    {
        foreach (var row in rows)
        {
            if (NameMatcher.Clean(row.Raw).Length > 0
                && (!_displayRaw.TryGetValue(row.Slot, out var held)
                    || NameMatcher.Clean(row.Raw).Length > NameMatcher.Clean(held).Length))
            {
                _displayRaw[row.Slot] = row.Raw;
            }

            if (row.Ok && row.Name is { Length: > 0 } name)
            {
                if (!_votes.TryGetValue(row.Slot, out var list))
                {
                    list = [];
                    _votes[row.Slot] = list;
                }

                list.Add((name, row.Distance));
            }
            else
            {
                _lastReason[row.Slot] = row.Reason;
            }
        }

        return !TeamScanPlanner.IsBlankFrame(rows);
    }

    /// <summary>对哪些号位投过票（按号位升序），给日志和弹框用。</summary>
    public IReadOnlyList<int> Slots => _votes.Keys.OrderBy(s => s).ToList();

    public ScanDecision Decide(IReadOnlyList<int> expectedSlots)
    {
        var unresolved = new List<int>();
        var why = new List<string>();

        foreach (var slot in expectedSlots)
        {
            var winner = WinnerOf(slot);

            if (winner is null)
            {
                unresolved.Add(slot);
                why.Add($"{slot}号位「{(RawOf(slot).Length == 0 ? "读不到" : RawOf(slot))}」{ReasonOf(slot)}");
            }
        }

        // 两个号位读出同一个人是不可能的（游戏里组不出来）：这不是"认出来了"，是至少一行读错。
        // 以前只判"有没有认不出"，于是换队动画里行在滑动时可以两行读成同一个名字、原样写进配置，
        // 之后两个号位按同一个角色算冷却。这里把它们都退回收不到 ⇒ 去问用户。
        var byName = new Dictionary<string, List<int>>(StringComparer.Ordinal);

        foreach (var (slot, name) in Resolved)
        {
            if (!byName.TryGetValue(name, out var list))
            {
                list = [];
                byName[name] = list;
            }

            list.Add(slot);
        }

        foreach (var (name, slots) in byName.Where(kv => kv.Value.Count > 1))
        {
            foreach (var slot in slots)
            {
                if (!unresolved.Contains(slot))
                {
                    unresolved.Add(slot);
                    why.Add($"{slot}号位和其它号位都读成「{name}」，一个人不能占两个号位");
                }
            }
        }

        unresolved.Sort();

        return unresolved.Count == 0
            ? new ScanDecision(ScanVerdict.Apply, [], "")
            : new ScanDecision(ScanVerdict.AskUser, unresolved, string.Join("；", why));
    }

    /// <summary>认出的名字 → 号位。没投出来的号位不在里面。</summary>
    public IReadOnlyDictionary<int, string> Resolved => _votes
        .Where(kv => WinnerOf(kv.Key) is not null)
        .ToDictionary(kv => kv.Key, kv => WinnerOf(kv.Key)!.Value.Name);

    /// <summary>
    /// 票数最多的那个名字。平票（两帧认出两个不一样的人且票数相同）判不确定 ——
    /// 这时候多半是用户在换人动画中间按了 F11，或者那一行真的被读成了别人的名字。
    /// </summary>
    private (string Name, int Distance)? WinnerOf(int slot)
    {
        if (!_votes.TryGetValue(slot, out var list) || list.Count == 0)
        {
            return null;
        }

        var grouped = list
            .GroupBy(v => v.Name)
            .Select(g => (Name: g.Key, Votes: g.Count(), Best: g.Min(v => v.Distance)))
            .OrderByDescending(x => x.Votes)
            .ThenBy(x => x.Best)
            .ToList();

        if (grouped.Count > 1 && grouped[0].Votes == grouped[1].Votes)
        {
            return null;
        }

        return (grouped[0].Name, grouped[0].Best);
    }

    /// <summary>这一号位几帧里读到的最长一串（给弹框显示「你刚才那行读到的是这个」）。</summary>
    public string RawOf(int slot) => _displayRaw.TryGetValue(slot, out var held) ? held.Trim() : "";

    /// <summary>这一号位为什么认不出来（不带号位前缀，弹框里自己拼句子）。</summary>
    public string ReasonOf(int slot)
        => _votes.TryGetValue(slot, out var list) && list.Count > 0
            ? "几帧读出来的人不一样（" + string.Join("、", list.Select(v => v.Name).Distinct()) + "）"
            : _lastReason.TryGetValue(slot, out var reason) && reason.Length > 0 ? reason : "认不出来";
}
