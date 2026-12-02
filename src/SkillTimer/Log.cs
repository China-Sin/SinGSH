using System.Globalization;
using System.IO;

namespace SkillTimer;

internal static class Log
{
    private static readonly object Gate = new();
    private static StreamWriter? _writer;
    private static string _directory = "";
    private static string _currentDay = "";
    private static long _lastFlushMs;

    /// <summary>日志保留天数。启动时自动清理，不占托盘入口（用户 2026-10-27 要求）。</summary>
    private const int KeepDays = 30;

    public static string FilePath { get; private set; } = "";

    public static void Open(string directory)
    {
        lock (Gate)
        {
            _directory = directory;
            Directory.CreateDirectory(directory);
            OpenWriterForDate(DateTime.Now);

            CleanupOldLogs(directory);
            Write($"==== 启动 {DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} ====");
            _writer?.Flush();
        }
    }

    private static void OpenWriterForDate(DateTime now)
    {
        _writer?.Flush();
        _writer?.Dispose();

        _currentDay = now.ToString("yyyyMMdd", CultureInfo.InvariantCulture);
        FilePath = Path.Combine(_directory, $"skilltimer-{_currentDay}.log");

        // 必须 FileShare.ReadWrite：诊断模式（--icon-file）会和常驻实例共用同一个日志文件，
        // 独占打开会让诊断直接 IOException 崩掉
        var stream = new FileStream(FilePath, FileMode.Append, FileAccess.Write, FileShare.ReadWrite);
        // 不逐行 flush：正常信息最多攒 1 秒再落盘；警告/错误立即 flush。
        _writer = new StreamWriter(stream) { AutoFlush = false };
        _lastFlushMs = Environment.TickCount64;
    }

    /// <summary>删掉 30 天前的 `skilltimer-YYYYMMDD.log`。文件名解析不出来的文件一律不碰。</summary>
    private static void CleanupOldLogs(string directory)
    {
        try
        {
            var cutoff = DateTime.Now.Date.AddDays(-KeepDays);

            foreach (var path in Directory.EnumerateFiles(directory, "skilltimer-*.log"))
            {
                var name = Path.GetFileNameWithoutExtension(path);
                const string prefix = "skilltimer-";

                if (!name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
                    || !DateTime.TryParseExact(name[prefix.Length..], "yyyyMMdd", CultureInfo.InvariantCulture,
                        DateTimeStyles.None, out var day)
                    || day >= cutoff)
                {
                    continue;
                }

                try
                {
                    File.Delete(path);
                }
                catch (Exception e)
                {
                    Write($"[警告] 删旧日志失败 {Path.GetFileName(path)}：{e.Message}");
                }
            }
        }
        catch (Exception e)
        {
            Write($"[警告] 清理旧日志失败：{e.Message}");
        }
    }

    public static void Info(string message) => Write(message);

    public static void Warn(string message) => Write($"[警告] {message}");

    public static void Error(string message) => Write($"[错误] {message}");

    /// <summary>关键异常：既进日志也回显到控制台（如果有的话），不要静默。</summary>
    public static void Fail(string message)
    {
        Write($"[失败] {message}");
        try
        {
            Console.Error.WriteLine(message);
        }
        catch
        {
            // stdout/stderr 被重定向句柄失效时不影响日志
        }
    }

    public static void Close()
    {
        lock (Gate)
        {
            _writer?.Flush();
            _writer?.Dispose();
            _writer = null;
        }
    }

    private static void Write(string message)
    {
        lock (Gate)
        {
            if (_writer is null)
            {
                return;
            }

            var clockNow = DateTime.Now;
            var day = clockNow.ToString("yyyyMMdd", CultureInfo.InvariantCulture);

            if (day != _currentDay && _directory.Length > 0)
            {
                try
                {
                    OpenWriterForDate(clockNow);
                    CleanupOldLogs(_directory);
                }
                catch
                {
                    // 跨天切文件失败时继续用原文件句柄，不丢日志
                }
            }

            _writer?.WriteLine($"{clockNow:HH:mm:ss.fff} {message}");

            var now = Environment.TickCount64;
            var urgent = message.StartsWith("[警告]", StringComparison.Ordinal)
                         || message.StartsWith("[错误]", StringComparison.Ordinal)
                         || message.StartsWith("[失败]", StringComparison.Ordinal);

            if (urgent || now - _lastFlushMs >= 1000)
            {
                _writer?.Flush();
                _lastFlushMs = now;
            }
        }
    }
}
