namespace SkillTimer.Core;

/// <summary>
/// 开机自启的**纯逻辑**部分：拼 Run 值、比较存量值是不是指向当前这个 exe。
/// 放在 Core 里是为了能被 CoreTests 直接测 —— 注册表那一半只在真机上跑。
/// </summary>
public static class AutoStartCommand
{
    /// <summary>Run 值的内容：带引号的 exe 绝对路径（路径里有空格时 Windows 才认得住）。</summary>
    public static string For(string exePath) => $"\"{exePath.Trim().Trim('"')}\"";

    /// <summary>从 Run 值里取出 exe 路径（剥掉外层引号）；空值返回 null。</summary>
    public static string? ExtractPath(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var text = value.Trim();

        if (text.Length >= 2 && text[0] == '"' && text[^1] == '"')
        {
            text = text[1..^1];
        }

        return text.Length == 0 ? null : text;
    }

    /// <summary>存量值是否指向当前这个 exe（路径比较忽略大小写）。</summary>
    public static bool Matches(string? value, string? currentExePath)
    {
        var stored = ExtractPath(value);
        var current = ExtractPath(currentExePath);

        return stored is not null
            && current is not null
            && string.Equals(stored, current, StringComparison.OrdinalIgnoreCase);
    }
}
