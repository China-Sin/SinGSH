namespace SinGSH.Core;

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

/// <summary>某号位识别到了右侧数字方块，但左侧名字未匹配到已知角色。</summary>
public readonly record struct UnresolvedSlot(int Slot, string OcrText, string Reason);

/// <summary>
/// 部分生效的队伍识别结论：
/// - Team：长度等于总号位数（通常 4），已识别并匹配的号位填入角色名，未识别/无方块的号位为空串 ""；
/// - Unresolved：右侧数字方块可见、但左侧文字未能匹配到已知角色的号位列表（用于下方定期提醒）；
/// - HasAnyResolved：是否至少有一个号位成功识别到已知角色。
/// </summary>
public sealed record PartialTeamDecision(
    string[] Team,
    IReadOnlyList<UnresolvedSlot> Unresolved,
    bool HasAnyResolved)
{
    /// <summary>成功识别到的已知角色数量。</summary>
    public int ResolvedCount => Team.Count(n => !string.IsNullOrEmpty(n));

    /// <summary>是否达到替换队伍的最低门槛（至少识别到 2 名已知角色，避免切页面瞬间只扫到 1 人误覆盖原队伍）。</summary>
    public bool CanApply => ResolvedCount >= TeamScanPlanner.MinResolvedForApply;
}

/// <summary>
/// 未识别角色提醒的纯逻辑：格式化提示文案 + 半小时冷却判定。
/// </summary>
public static class UnresolvedTeamReminder
{
    /// <summary>两次定期提醒之间的最小间隔：30 分钟。</summary>
    public const long IntervalMs = 30L * 60 * 1000;

    /// <summary>把未识别号位列表格式化为屏幕下方提示文案，如「1 号位：达妮卡未识别到角色，2 号位：米提亚未识别到角色」。</summary>
    public static string FormatMessage(IReadOnlyList<UnresolvedSlot> unresolved)
    {
        if (unresolved.Count == 0)
        {
            return "";
        }

        var parts = unresolved
            .OrderBy(u => u.Slot)
            .Select(u =>
            {
                var cleaned = NameMatcher.Clean(u.OcrText);
                var label = cleaned.Length > 0 ? cleaned : u.OcrText.Trim();
                return label.Length > 0
                    ? $"{u.Slot} 号位：{label}未识别到角色"
                    : $"{u.Slot} 号位：未识别到角色";
            })
            .ToList();

        if (parts.Count <= 2)
        {
            return string.Join("，", parts);
        }

        // 3~4 个号位拆成两行，避免游戏画面底部单行过长被截断
        return string.Join("，", parts.Take(2)) + "\n" + string.Join("，", parts.Skip(2));
    }

    /// <summary>生成用于判断「未识别名单有没有变化」的稳定签名。</summary>
    public static string SignatureOf(IReadOnlyList<UnresolvedSlot> unresolved)
        => string.Join("|", unresolved.OrderBy(u => u.Slot).Select(u => $"{u.Slot}:{NameMatcher.Clean(u.OcrText)}"));

    /// <summary>是否到了该弹一次定期提醒的时间（需要：开关开启、存在未识别号位、且距上次提醒满 30 分钟）。</summary>
    public static bool ShouldRemindNow(bool enabled, IReadOnlyList<UnresolvedSlot> unresolved, long nowMs, long lastRemindedMs)
        => enabled && unresolved.Count > 0 && nowMs - lastRemindedMs >= IntervalMs;
}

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
public sealed record TeamMergeResult(bool ShouldApply, string[] Team, string Reason, bool IsUnchanged = false);

public static class TeamScanPlanner
{
    /// <summary>替换队伍所需的最低已识别角色数：至少识别到 2 名已知角色才覆盖当前队伍，否则保留原队伍。</summary>
    public const int MinResolvedForApply = 2;

    /// <summary>单轮自动识别出现漏读/模糊时，最多补扫的帧数（总计最多 1 + 2 = 3 帧），防止无限补扫。</summary>
    public const int MaxRetryFrames = 2;

    /// <summary>整帧四行一个汉字都没读到 —— 多半是切场景/加载那一瞬间，不该算一次重试。</summary>
    public static bool IsBlankFrame(IReadOnlyList<ScanRow> rows)
        => rows.Count > 0 && rows.All(r => !r.Ok && NameMatcher.Clean(r.Raw).Length == 0);

    /// <summary>
    /// 结合当前队伍与本轮扫描结果做「不降级 + 按位补全 + 切页兜底」合并决策：
    /// 1. 同队无冲突（已识别号位全部与原队伍一致）：绝不把原队伍已有角色抹空；若原队伍有空位且本轮新认出则按位补全；
    ///    仅当右侧检测到的队伍人数变少（如 1/2/3 人队）且所有可见号位全部识别成功时，才清理多出来的空号位。
    /// 2. 出现新角色冲突（真正换队）：需至少识别到 2 名已知角色（或 1 人队识别到 1 名）才替换为新队伍，否则保留原队伍。
    /// </summary>
    public static TeamMergeResult MergeWithCurrent(
        IReadOnlyList<string> currentTeam,
        IReadOnlyList<string> scannedTeam,
        int detectedPartySize)
    {
        var count = Math.Max(currentTeam.Count, scannedTeam.Count);
        if (count == 0)
        {
            return new TeamMergeResult(false, Array.Empty<string>(), "无号位");
        }

        var cur = new string[count];
        var scan = new string[count];
        for (var i = 0; i < count; i++)
        {
            cur[i] = i < currentTeam.Count ? (currentTeam[i] ?? "") : "";
            scan[i] = i < scannedTeam.Count ? (scannedTeam[i] ?? "") : "";
        }

        var curCount = cur.Count(n => n.Length > 0);
        var scanCount = scan.Count(n => n.Length > 0);
        var partySize = Math.Clamp(detectedPartySize, 0, count);

        if (scanCount == 0)
        {
            return new TeamMergeResult(false, cur, "未识别到已知角色，保留原队伍");
        }

        var hasConflict = false;
        for (var i = 0; i < count; i++)
        {
            if (cur[i].Length > 0 && scan[i].Length > 0 && !string.Equals(cur[i], scan[i], StringComparison.Ordinal))
            {
                hasConflict = true;
                break;
            }
        }

        // 情况 A：当前已有队伍，且本轮识别到的非空角色全部与原队伍对应号位一致（同队未换人）
        if (curCount > 0 && !hasConflict)
        {
            var merged = cur.ToArray();
            var filled = 0;

            for (var i = 0; i < count; i++)
            {
                if (merged[i].Length == 0 && scan[i].Length > 0)
                {
                    merged[i] = scan[i];
                    filled++;
                }
            }

            // 仅当右侧竖条明确检测到更小人数队（1/2/3 人队）且该队伍所有号位都 100% 识别成功时，才清掉多出来的尾号位
            var shrunk = false;
            if (partySize > 0 && partySize < count && scanCount == partySize)
            {
                for (var i = partySize; i < count; i++)
                {
                    if (merged[i].Length > 0)
                    {
                        merged[i] = "";
                        shrunk = true;
                    }
                }
            }

            if (filled == 0 && !shrunk)
            {
                return new TeamMergeResult(false, cur, "已识别角色与当前队伍一致且无新增空位，不降级保留原队伍", IsUnchanged: true);
            }

            return new TeamMergeResult(true, merged, shrunk ? $"队伍人数变为 {partySize} 人" : $"同队按位补全 {filled} 个空位");
        }

        // 情况 B：真正换队（有号位变成新角色）或首次无队状态
        // 防护：2 人队（[A, B, "", ""]）若某帧上下背景误触导致按 4 人布局扫出 ["", A, B, ""]（完全相同的角色整体下移 1 格且 1/4 号位均为空），
        // 属于 2 人队布局误判，绝不能覆盖原队伍导致反复来回弹窗。
        if (curCount > 0 && cur[0].Length > 0 && scan[0].Length == 0)
        {
            var curSeq = cur.Where(n => n.Length > 0).ToArray();
            var scanSeq = scan.Where(n => n.Length > 0).ToArray();
            if (curSeq.SequenceEqual(scanSeq))
            {
                return new TeamMergeResult(false, cur, "识别结果与当前队伍角色完全一致但整体错位（首号位为空），忽略布局抖动保留原队伍");
            }
        }

        var minRequired = partySize == 1 ? 1 : MinResolvedForApply;
        if (scanCount < minRequired)
        {
            return new TeamMergeResult(false, cur, $"仅识别到 {scanCount} 名已知角色（需至少 {minRequired} 名才替换队伍，保留原配置）");
        }

        return new TeamMergeResult(true, scan, "识别到新队伍");
    }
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

    /// <summary>
    /// 按可见号位（右侧检测到 1/2/3/4 方块的号位）产出部分生效结论：
    /// - 识别成功的号位填入角色名（若两个号位撞成同一角色则都判未识别，绝不写重名）；
    /// - 右侧方块可见但未匹配到已知角色的号位，Team 留空并记入 Unresolved 供定期提醒；
    /// - 右侧未检测到方块的号位，Team 留空且不列入 Unresolved（如联机 2~3 人队）。
    /// </summary>
    public PartialTeamDecision BuildPartial(int totalSlots, IReadOnlyList<int> visibleSlots)
    {
        var count = Math.Max(1, totalSlots);
        var team = Enumerable.Repeat("", count).ToArray();
        var visibleSet = new HashSet<int>(visibleSlots);
        var winners = new Dictionary<int, string>();

        foreach (var slot in visibleSlots)
        {
            if (slot < 1 || slot > count)
            {
                continue;
            }

            if (WinnerOf(slot) is { } w)
            {
                winners[slot] = w.Name;
            }
        }

        // 两个号位读成同一个人是不可能的：都退回未识别，避免两个号位共用同一角色冷却
        var duplicateSlots = winners
            .GroupBy(kv => kv.Value, StringComparer.Ordinal)
            .Where(g => g.Count() > 1)
            .SelectMany(g => g.Select(kv => kv.Key))
            .ToHashSet();

        var unresolved = new List<UnresolvedSlot>();
        var resolvedCount = 0;

        for (var slot = 1; slot <= count; slot++)
        {
            if (!visibleSet.Contains(slot))
            {
                continue;
            }

            if (winners.TryGetValue(slot, out var name) && !duplicateSlots.Contains(slot))
            {
                team[slot - 1] = name;
                resolvedCount++;
            }
            else
            {
                var reason = duplicateSlots.Contains(slot)
                    ? $"与其他号位重复识别为「{winners[slot]}」"
                    : ReasonOf(slot);
                unresolved.Add(new UnresolvedSlot(slot, RawOf(slot), reason));
            }
        }

        return new PartialTeamDecision(team, unresolved, resolvedCount > 0);
    }
}
