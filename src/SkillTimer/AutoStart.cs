using Microsoft.Win32;
using SkillTimer.Core;

namespace SkillTimer;

/// <summary>
/// 开机自启：只写当前用户的 HKCU\...\Run，不碰计划任务、不碰系统目录。
/// 值名固定 "SkillTimer"，内容是当前 exe 的绝对路径（带引号）。
/// 纯逻辑（拼路径、比路径）在 Core 的 <see cref="AutoStartCommand"/> 里，可离线测。
/// </summary>
internal static class AutoStart
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "SkillTimer";

    /// <summary>注册表里存的原始值。读失败写一条日志，不静默吞。</summary>
    public static string? Command
    {
        get
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(RunKey, writable: false);
                return key?.GetValue(ValueName) as string;
            }
            catch (Exception e)
            {
                Log.Warn($"读开机自启项失败（按未开启处理）：{e.Message}");
                return null;
            }
        }
    }

    public static bool IsEnabled() => !string.IsNullOrWhiteSpace(Command);

    /// <summary>存量值指向的不是当前 exe（程序搬过家）⇒ 开机时启动的是旧位置，需要刷新。</summary>
    public static bool IsStale() => IsEnabled() && !AutoStartCommand.Matches(Command, Environment.ProcessPath);

    public static bool TrySet(bool enabled, out string? error)
    {
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKey, writable: true);

            if (key is null)
            {
                error = "打不开 HKCU 的启动项注册表键";
                return false;
            }

            if (!enabled)
            {
                key.DeleteValue(ValueName, throwOnMissingValue: false);
                error = null;
                return true;
            }

            var exe = Environment.ProcessPath;

            if (string.IsNullOrWhiteSpace(exe)
                || !exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            {
                error = $"当前不是以 exe 方式运行，找不到自启路径（{exe ?? "空"}）";
                return false;
            }

            key.SetValue(ValueName, AutoStartCommand.For(exe), RegistryValueKind.String);
            error = null;
            return true;
        }
        catch (Exception e)
        {
            error = e.Message;
            return false;
        }
    }
}
