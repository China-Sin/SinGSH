using System.Diagnostics;
using System.IO;
using System.Security.Principal;
using System.Text;
using System.Xml.Linq;
using Microsoft.Win32;
using SkillTimer.Core;

namespace SkillTimer;

/// <summary>
/// 开机自启（支持管理员权限静默自启）：
/// 因程序以 requireAdministrator 运行，Windows 会忽略 HKCU\Run 中的提权程序，
/// 因此改用当前用户的计划任务（/SC ONLOGON /RL HIGHEST）；同时兼容读取并自动迁移旧版 HKCU\Run 项。
/// </summary>
internal static class AutoStart
{
    private const string TaskName = "SinGSH_AutoStart";
    private const string LegacyRunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string LegacyValueName = "SkillTimer";

    private static readonly object CacheGate = new();
    private static bool _cacheLoaded;
    private static string? _cachedCommand;
    private static bool _hasLegacyRun;

    /// <summary>当前进程是否拥有管理员权限。</summary>
    public static bool IsElevated()
    {
        try
        {
            using var identity = WindowsIdentity.GetCurrent();
            return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
        }
        catch
        {
            return false;
        }
    }

    /// <summary>当前生效的自启命令（优先计划任务，其次旧版 HKCU\Run）。首次读取后缓存，避免频繁拉起 schtasks。</summary>
    public static string? Command
    {
        get
        {
            lock (CacheGate)
            {
                if (!_cacheLoaded)
                {
                    ReloadLocked();
                }

                return _cachedCommand;
            }
        }
    }

    /// <summary>是否仍停留在旧版 HKCU\Run 注册表项（需要自动迁移到高权限计划任务）。</summary>
    public static bool NeedsMigration
    {
        get
        {
            lock (CacheGate)
            {
                if (!_cacheLoaded)
                {
                    ReloadLocked();
                }

                return _hasLegacyRun;
            }
        }
    }

    public static bool IsEnabled() => !string.IsNullOrWhiteSpace(Command);

    /// <summary>存量值指向的不是当前 exe（程序搬过家）⇒ 开机时启动的是旧位置，需要刷新。</summary>
    public static bool IsStale() => IsEnabled() && !AutoStartCommand.Matches(Command, Environment.ProcessPath);

    public static bool TrySet(bool enabled, out string? error)
    {
        if (!enabled)
        {
            DeleteLegacyRunValue();
            var del = RunSchtasks($"/Delete /TN \"{TaskName}\" /F");
            // 计划任务本来就不存在也视为关闭成功
            if (!del.Ok && !del.Output.Contains("找不到", StringComparison.OrdinalIgnoreCase)
                && !del.Output.Contains("cannot find", StringComparison.OrdinalIgnoreCase)
                && !del.Output.Contains("does not exist", StringComparison.OrdinalIgnoreCase))
            {
                error = $"删除开机自启计划任务失败：{del.Output}";
                return false;
            }

            lock (CacheGate)
            {
                _cacheLoaded = true;
                _cachedCommand = null;
                _hasLegacyRun = false;
            }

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

        var cmd = AutoStartCommand.For(exe);
        // 清理旧版 HKCU\Run，防止登录时被 UAC 拦截或重复启动
        DeleteLegacyRunValue();

        var xmlPath = Path.Combine(Path.GetTempPath(), $"singh-autostart-{Environment.ProcessId}.xml");
        try
        {
            var workDir = Path.GetDirectoryName(exe) ?? "";
            var xml = BuildTaskXml(exe, workDir);
            File.WriteAllText(xmlPath, xml, Encoding.Unicode);

            var create = RunSchtasks($"/Create /TN \"{TaskName}\" /XML \"{xmlPath}\" /F");
            if (!create.Ok)
            {
                error = $"创建高权限开机自启计划任务失败：{create.Output}";
                return false;
            }

            lock (CacheGate)
            {
                _cacheLoaded = true;
                _cachedCommand = cmd;
                _hasLegacyRun = false;
            }

            error = null;
            return true;
        }
        catch (Exception e)
        {
            error = e.Message;
            return false;
        }
        finally
        {
            try { File.Delete(xmlPath); } catch { }
        }
    }

    private static void ReloadLocked()
    {
        _cacheLoaded = true;
        var legacy = ReadLegacyRunValue();
        _hasLegacyRun = !string.IsNullOrWhiteSpace(legacy);

        var taskCmd = ReadTaskCommand();
        _cachedCommand = !string.IsNullOrWhiteSpace(taskCmd) ? taskCmd : legacy;
    }

    private static string? ReadTaskCommand()
    {
        var query = RunSchtasks($"/Query /TN \"{TaskName}\" /XML");
        if (!query.Ok || string.IsNullOrWhiteSpace(query.Output))
        {
            return null;
        }

        try
        {
            var doc = XDocument.Parse(query.Output);
            var cmd = doc.Descendants().FirstOrDefault(e => e.Name.LocalName == "Command")?.Value?.Trim();
            if (string.IsNullOrWhiteSpace(cmd))
            {
                return null;
            }

            return AutoStartCommand.For(cmd.Trim('"'));
        }
        catch
        {
            return null;
        }
    }

    private static string BuildTaskXml(string exePath, string workingDir)
    {
        var userId = WindowsIdentity.GetCurrent().Name;
        var ns = XNamespace.Get("http://schemas.microsoft.com/windows/2004/02/mit/task");
        var doc = new XDocument(
            new XDeclaration("1.0", "UTF-16", null),
            new XElement(ns + "Task",
                new XAttribute("version", "1.2"),
                new XElement(ns + "RegistrationInfo",
                    new XElement(ns + "Description", "SinGSH · 时序原神助手开机自启（管理员权限）")),
                new XElement(ns + "Triggers",
                    new XElement(ns + "LogonTrigger",
                        new XElement(ns + "Enabled", "true"),
                        new XElement(ns + "UserId", userId))),
                new XElement(ns + "Principals",
                    new XElement(ns + "Principal",
                        new XAttribute("id", "Author"),
                        new XElement(ns + "UserId", userId),
                        new XElement(ns + "LogonType", "InteractiveToken"),
                        new XElement(ns + "RunLevel", "HighestAvailable"))),
                new XElement(ns + "Settings",
                    new XElement(ns + "MultipleInstancesPolicy", "IgnoreNew"),
                    new XElement(ns + "DisallowStartIfOnBatteries", "false"),
                    new XElement(ns + "StopIfGoingOnBatteries", "false"),
                    new XElement(ns + "AllowHardTerminate", "false"),
                    new XElement(ns + "StartWhenAvailable", "true"),
                    new XElement(ns + "ExecutionTimeLimit", "PT0S"),
                    new XElement(ns + "Enabled", "true")),
                new XElement(ns + "Actions",
                    new XAttribute("Context", "Author"),
                    new XElement(ns + "Exec",
                        new XElement(ns + "Command", exePath),
                        string.IsNullOrWhiteSpace(workingDir) ? null : new XElement(ns + "WorkingDirectory", workingDir)))));
        return doc.ToString();
    }

    private static (bool Ok, string Output) RunSchtasks(string arguments)
    {
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = "schtasks.exe",
                Arguments = arguments,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            using var proc = Process.Start(psi);
            if (proc is null)
            {
                return (false, "无法启动 schtasks.exe");
            }

            var stdout = proc.StandardOutput.ReadToEnd();
            var stderr = proc.StandardError.ReadToEnd();
            if (!proc.WaitForExit(5000))
            {
                try { proc.Kill(); } catch { }
                return (false, "schtasks.exe 执行超时");
            }

            var text = string.IsNullOrWhiteSpace(stdout) ? stderr.Trim() : stdout.Trim();
            return (proc.ExitCode == 0, text);
        }
        catch (Exception e)
        {
            return (false, e.Message);
        }
    }

    private static string? ReadLegacyRunValue()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(LegacyRunKey, writable: false);
            return key?.GetValue(LegacyValueName) as string;
        }
        catch
        {
            return null;
        }
    }

    private static void DeleteLegacyRunValue()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(LegacyRunKey, writable: true);
            key?.DeleteValue(LegacyValueName, throwOnMissingValue: false);
        }
        catch
        {
            // 忽略旧键删除异常
        }
    }
}
