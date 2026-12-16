using System.Runtime.CompilerServices;

namespace SinGSH.Core;

/// <summary>
/// 自动拾取的提示词匹配：**白名单模式**，OCR 文字清洗后包含任一条白名单才算命中。
/// 不做"没匹配上就放行"——那会把「对话」「开启」也按出去。
/// 黑名单优先：命中黑名单的行一律放过，哪怕同时命中白名单。
/// </summary>
public static class PromptMatcher
{
    /// <summary>带「拾取 / 采集」动作词的提示行，最多比物品名多几个字（动作词 + 少量噪声）。</summary>
    public const int VerbExtraChars = 4;

    /// <summary>纯名称提示最多比物品名多几个字 —— 只给 OCR 两头的噪声留一点余量。</summary>
    public const int BareExtraChars = 1;

    private static readonly string[] Verbs = ["拾取", "采集"];

    // 1080p 下 PP-OCR 把「攫」读成「搜」；按整名纠正，只影响这一件，避免放宽首字匹配误伤其它物品。
    private static readonly Dictionary<string, string> OcrAliases = new(StringComparer.Ordinal)
    {
        ["搜金鸦印"] = "攫金鸦印",
    };

    public static string Clean(string? text)
    {
        var clean = NameMatcher.Clean(text);
        return OcrAliases.TryGetValue(clean, out var canonical) ? canonical : clean;
    }

    /// <summary>
    /// 「同一件东西」的判定键：优先用**匹配到的白名单标准名**，没有匹配上才退回 OCR 原文。
    ///
    /// 为什么（2026-10-25 真机日志）：同一件东西被 OCR 读出好几种写法
    /// （「冒险家怀表」/「〈 0 ． 一 冒 险 家 怀 表」/「1胡萝卜」/「0 ） 游 医 的 怀 钟」），
    /// 其中行首的标点数字 <see cref="NameMatcher.Clean"/> 已经剥掉了，但**被读成一个汉字**的行首
    /// （一 / 夕 / 衤）留着 —— 匹配器允许"多一个首字"所以照样认得出，可同名保护拿原文当键，
    /// 就把同一件东西当成了好几件，一堆物品里连按好几次 F。
    /// 用标准名当键 ⇒ 同一件东西的所有写法归到一把键上，150ms 的同名保护按设计生效。
    /// </summary>
    public static string GuardKey(string? rawText, string? matchedItem)
        => Clean(string.IsNullOrWhiteSpace(matchedItem) ? rawText : matchedItem);

    private readonly record struct PreparedItem(string Raw, string Cleaned);

    /// <summary>按列表实例缓存预清洗后的 (原文, 清洗后汉字)，避免 1500+ 条白名单在高频轮询里每次重复分配字符串。</summary>
    private static readonly ConditionalWeakTable<IReadOnlyList<string>, PreparedItem[]> PreparedCache = new();

    private static PreparedItem[] Prepare(IReadOnlyList<string> items)
    {
        if (PreparedCache.TryGetValue(items, out var cached) && cached.Length == items.Count)
        {
            return cached;
        }

        var list = new PreparedItem[items.Count];
        for (var i = 0; i < items.Count; i++)
        {
            var raw = items[i];
            list[i] = new PreparedItem(raw, Clean(raw));
        }

        PreparedCache.AddOrUpdate(items, list);
        return list;
    }

    /// <summary>这一行是否被黑名单挡住（黑名单优先于白名单）。</summary>
    public static bool Blocked(string? text, IReadOnlyList<string>? blacklist)
    {
        var clean = Clean(text);

        if (clean.Length == 0 || blacklist is null || blacklist.Count == 0)
        {
            return false;
        }

        foreach (var entry in Prepare(blacklist))
        {
            if (entry.Cleaned.Length > 0 && clean.Contains(entry.Cleaned, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// 只给“键帽那一行”用的容错匹配：OCR 常把最后一个字读错
    /// （真机「混沌枢纽」被读成「混沌枢幺」「混沌枢红」）。
    /// 规则收得很紧：**等长、只差 1 个字、首字必须对、且只能命中一个**；
    /// 黑名单同样按“差 1 个字”拦截。2 字名不参与，避免「薄荷」误配「薄利」。
    /// </summary>
    public static string? MatchFuzzy(string? text, IReadOnlyList<string>? whitelist,
        IReadOnlyList<string>? blacklist = null)
    {
        var clean = Clean(text);

        if (clean.Length < 3 || whitelist is null || Blocked(text, blacklist))
        {
            return null;
        }

        if (blacklist is { Count: > 0 })
        {
            foreach (var entry in Prepare(blacklist))
            {
                var blocked = entry.Cleaned;
                if (blocked.Length == clean.Length && WithinOneChar(clean, blocked) && clean[0] == blocked[0])
                {
                    return null;
                }
            }
        }

        string? hit = null;

        foreach (var entry in Prepare(whitelist))
        {
            var wanted = entry.Cleaned;

            if (wanted.Length != clean.Length || clean[0] != wanted[0] || !WithinOneChar(clean, wanted))
            {
                continue;
            }

            if (hit is not null)
            {
                return null;   // 两个都像：不敢猜
            }

            hit = entry.Raw;
        }

        return hit;
    }

    private static bool WithinOneChar(string a, string b)
    {
        var diff = 0;

        for (var i = 0; i < a.Length; i++)
        {
            if (a[i] != b[i] && ++diff > 1)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>返回命中的白名单项；没命中返回 null。</summary>
    public static string? Match(string? text, IReadOnlyList<string>? whitelist, IReadOnlyList<string>? blacklist = null)
    {
        var clean = Clean(text);

        if (clean.Length == 0 || whitelist is null || Blocked(text, blacklist))
        {
            return null;
        }

        var hasVerb = Verbs.Any(v => clean.Contains(v, StringComparison.Ordinal));
        string? best = null;
        var bestLength = -1;
        var bestIsVerb = true;

        foreach (var entry in Prepare(whitelist))
        {
            var wanted = entry.Cleaned;

            if (wanted.Length == 0 || !clean.Contains(wanted, StringComparison.Ordinal))
            {
                continue;
            }

            // 单字白名单项（如「狐」「鸦」）在无动作词时要求整行完全相等（extra=0），避免误触 2 字 NPC 名字；
            // 其余名称行允许多 1 个首尾噪声字，带动作词的提示行允许多 4 个字。
            var maxExtra = hasVerb ? VerbExtraChars : (wanted.Length <= 1 ? 0 : BareExtraChars);
            if (clean.Length > wanted.Length + maxExtra)
            {
                continue;
            }

            // **取最长的那个**：长度一样时优先选不是动作词的那个。
            var isVerb = Verbs.Contains(wanted, StringComparer.Ordinal);

            if (wanted.Length > bestLength || (wanted.Length == bestLength && bestIsVerb && !isVerb))
            {
                best = entry.Raw;
                bestLength = wanted.Length;
                bestIsVerb = isVerb;
            }
        }

        return best;
    }
}
