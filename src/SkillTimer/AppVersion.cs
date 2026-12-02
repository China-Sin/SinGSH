namespace SkillTimer;

/// <summary>程序版本号的唯一来源：托盘署名、启动日志都用它，不再各写一份。</summary>
internal static class AppVersion
{
    public static string Text => typeof(AppVersion).Assembly.GetName().Version?.ToString(3) ?? "未知";
}
