namespace SkillTimer.Core;

/// <summary>
/// 一次 OCR 结果的匹配结论。Name 为 null 表示这一行不能用，Reason 说明为什么 ——
/// 识别不到就保持原配置或去问用户，绝不能猜一个填进去。
/// </summary>
public sealed record NameMatch(string? Name, string Raw, string Cleaned, int Distance, string? RunnerUp, string Reason)
{
    public bool Ok => Name is not null;
}

/// <summary>
/// 队伍栏名字 → 表内角色名。这是**封闭集合**匹配，不是通用 OCR：
/// 认错的单个汉字可以救回来，但救不回来时必须拒绝，而不是挑一个最像的。
///
/// 真机日志（0.7.18，160 行读数）里失败的读法只有三种形状，所以打分就按这三条来：
/// ① 整名读对了，只是**两头多吃了噪声字** ——「一薇斯纳」「鼕林妮特」「薇斯纳，的」。
///    那些「一 丶 〗 0」是条带左沿的战技图标边缘和名字后面的「◀」被读出来的。
///    ⇒ 在读串上滑一个和名字等长的窗口，取最小编辑距离，噪声字白送。
/// ② **头或尾漏了字** ——「沃雅」（沃雅妮莎）、「斯纳」（薇斯纳）、「妮特」（琳妮特）。
///    旧版有个「长度差超过 1 就判不可比」的门槛，于是「沃雅」根本没跟四字名比过，
///    反而去跟温迪/千织这种两字名并列，整行被拒。
///    ⇒ 读串是名字的**前缀或后缀**（漏字只发生在被图标/箭头压住的那一头，中间不会断）就当命中。
/// ③ 真的糊了 ——「邓牮妮莎」「沃世」「产斯纳」。这类必须继续拒，所以容错是有上限的：
///    换字最多 1 个，漏字最多 2 个，而且**只要有两个名字同时过线就整行作废**。
/// </summary>
public static class NameMatcher
{
    /// <summary>
    /// 整名窗口里最多允许换几个字：**大致按字数的一半**。
    ///   2 字给 0（换一个字就等于换个人）、3 字给 1、4 字给 2。
    /// 2026-10-18 真机：PP-OCR 把「荒泷一斗」读成「荒成一年」——四个字里只对两个，
    /// 而旧规则 4 字名也只许换 1 个，于是整行判成认不出、弹窗要用户手选。
    /// 四字名换掉两个仍然只可能命中同一个名字（其余四字名会差得更远），
    /// 而且下游还有「两个名字同时过线就整行作废」兜底，所以放到 2 是安全的。
    /// </summary>
    public static int SubstitutionAllowance(string name) => name.Length >= 3 ? 1 : 0;

    /// <summary>前缀/后缀漏字最多允许漏几个。再多就不是「少读一个字」而是认错人了。</summary>
    public const int MaxMissingChars = 2;

    /// <summary>
    /// 读串比名字多出来的噪声字最多容忍几个。没有这条，滑窗会让「沃雅妮琴」这种长读串
    /// 撞上单字名（琴）—— 名字越短越容易被吃进去，所以按多出来的字数封顶。
    /// </summary>
    public const int MaxNoiseChars = 2;

    /// <summary>
    /// OCR 会把字间距拆开、把「◀」和图标边缘读成怪字，先只留汉字 ——
    /// 角色名里没有数字和字母，留着只会当噪声参与比对（真机把「◀」读成 0，「沃雅0」因此少匹一次）。
    /// </summary>
    public static string Clean(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return "";
        }

        return new string(raw.Where(c => c >= 0x4E00 && c <= 0x9FFF).ToArray());
    }

    public static NameMatch Match(string raw, IReadOnlyCollection<string> known)
    {
        var cleaned = Clean(raw);

        if (cleaned.Length == 0)
        {
            return new NameMatch(null, raw, cleaned, -1, null, "这一行没读到任何汉字");
        }

        var accepted = new List<(string Name, int Distance)>();
        (string Name, int Distance, int Allowance)? nearest = null;

        foreach (var name in known)
        {
            var score = Score(cleaned, name);

            if (score is null)
            {
                continue;
            }

            // 两条规则各有各的门槛：换字只许 1 个（两字名 0 个），漏字是整段没读到，另算。
            if (score.Value.Distance <= score.Value.Allowance)
            {
                accepted.Add((name, score.Value.Distance));
            }
            else if (nearest is null || score.Value.Distance - score.Value.Allowance < nearest.Value.Distance - nearest.Value.Allowance)
            {
                nearest = (name, score.Value.Distance, score.Value.Allowance);
            }
        }

        if (accepted.Count == 0)
        {
            if (nearest is null)
            {
                return new NameMatch(null, raw, cleaned, -1, null, "表里没有一个名字可比对");
            }

            return new NameMatch(null, raw, cleaned, nearest.Value.Distance, nearest.Value.Name,
                $"最近的是 {nearest.Value.Name}，但差 {nearest.Value.Distance} 个字，超出允许范围 {nearest.Value.Allowance}");
        }

        var best = accepted.Min(x => x.Distance);
        var winners = accepted.Where(x => x.Distance == best).ToList();

        if (winners.Count > 1)
        {
            return new NameMatch(null, raw, cleaned, best, winners[1].Name,
                $"并列最近（{winners[0].Name} 与 {winners[1].Name} 距离都是 {best}），不敢猜");
        }

        return new NameMatch(winners[0].Name, raw, cleaned, best, null,
            best == 0 ? "完全一致" : $"与 {winners[0].Name} 差 {best} 个字");
    }

    /// <summary>
    /// 这一行读到 <paramref name="read"/> 时，离 <paramref name="name"/> 有多远、允许差到多少。
    /// 两条规则各打一个分，取**余量**（差多少字 vs 允许多少字）更大的那个；
    /// 都不适用返回 null = 连比都没法比。
    /// </summary>
    private static (int Distance, int Allowance)? Score(string read, string name)
    {
        (int Distance, int Allowance)? best = null;

        // ① 等长滑窗：读串比名字长（两头多吃了噪声字）时，逐个位置试一遍。
        if (read.Length >= name.Length && read.Length - name.Length <= MaxNoiseChars)
        {
            for (var i = 0; i + name.Length <= read.Length; i++)
            {
                var window = read.Substring(i, name.Length);
                var d = Distance(window, name);
                var allowance = SubstitutionAllowance(name);

                // 四字名的额外宽容：**首字对上**才允许差 2 个字。
                // 2026-10-18 真机：PP-OCR 把「荒泷一斗」读成「荒成一年」（荒 ✓ 成✗ 一 ✓ 年✗），
                // 只许差 1 就整行拒掉、弹窗要用户手选。而「邓牮妮莎 → 沃雅妮莎」也是差 2 个字，
                // 但首字「邓」≠「沃」，那是真的认错人，必须继续拒。
                // 中文名首字（姓/名首）在画面上笔画最重、最不容易糊，拿它当"确实是这个人"的凭证。
                if (name.Length >= 4 && window.Length > 0 && window[0] == name[0] && d == 2)
                {
                    allowance = 2;
                }

                var option = (Distance: d, Allowance: allowance);

                if (best is null || Margin(option) > Margin(best.Value))
                {
                    best = option;
                }
            }
        }

        // ② 头尾漏字：读串是名字的前缀或后缀。漏几个字就是差几个字（不是换字，是整段没读到）。
        if (read.Length >= 2 && read.Length <= name.Length - 1
            && (name.StartsWith(read, StringComparison.Ordinal) || name.EndsWith(read, StringComparison.Ordinal)))
        {
            var option = (Distance: name.Length - read.Length, Allowance: MaxMissingChars);

            if (option.Distance <= option.Allowance && (best is null || Margin(option) > Margin(best.Value)))
            {
                best = option;
            }
        }

        return best;
    }

    /// <summary>余量 = 还容得下几个字。负数 = 已经超了，越接近 0 越可惜。</summary>
    private static int Margin((int Distance, int Allowance) option) => option.Allowance - option.Distance;

    private static int Distance(string a, string b)
    {
        var prev = new int[b.Length + 1];
        var curr = new int[b.Length + 1];

        for (var j = 0; j <= b.Length; j++)
        {
            prev[j] = j;
        }

        for (var i = 1; i <= a.Length; i++)
        {
            curr[0] = i;

            for (var j = 1; j <= b.Length; j++)
            {
                var cost = a[i - 1] == b[j - 1] ? 0 : 1;
                curr[j] = Math.Min(Math.Min(curr[j - 1] + 1, prev[j] + 1), prev[j - 1] + cost);
            }

            (prev, curr) = (curr, prev);
        }

        return prev[b.Length];
    }
}
