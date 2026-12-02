using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace SkillTimer.Core;

public sealed class DataUpdateLogEntry
{
    public string Time { get; set; } = "";
    public string Trigger { get; set; } = "";
    public string Summary { get; set; } = "";
    public List<string> AddedCharacters { get; set; } = new();
    public List<string> AddedItems { get; set; } = new();
}

public sealed class DataUpdateState
{
    public DateTimeOffset? LastCheckUtc { get; set; }
    public List<DataUpdateLogEntry> Entries { get; set; } = new();
}

/// <summary>
/// 角色与物品数据更新状态及更新日志持久化（独立存放在 <c>data-update-log.json</c>，不随纯净版覆盖丢失）。
/// 同时提供跨手动弹窗与后台自动更新的单飞锁与 5 分钟防限流冷却共享。
/// </summary>
public static class DataUpdateHistory
{
    public const string FileName = "data-update-log.json";
    public const int MaxEntries = 200;
    public static readonly TimeSpan Interval = TimeSpan.FromHours(24);
    public static readonly TimeSpan ScanCooldown = TimeSpan.FromMinutes(5);

    private static readonly object FileGate = new();
    private static int _scanning;
    private static long _cooldownUntilUtcTicks;

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        TypeInfoResolver = new DefaultJsonTypeInfoResolver(),
    };

    public static bool IsScanning => Volatile.Read(ref _scanning) != 0;

    public static bool TryBeginScan() => Interlocked.CompareExchange(ref _scanning, 1, 0) == 0;

    public static void EndScan() => Volatile.Write(ref _scanning, 0);

    public static void MarkScanCooldown()
    {
        var until = DateTimeOffset.UtcNow.Add(ScanCooldown).UtcTicks;
        Interlocked.Exchange(ref _cooldownUntilUtcTicks, until);
    }

    public static TimeSpan RemainingCooldown()
    {
        var ticks = Interlocked.Read(ref _cooldownUntilUtcTicks);
        if (ticks <= 0)
        {
            return TimeSpan.Zero;
        }

        var remain = new DateTimeOffset(ticks, TimeSpan.Zero) - DateTimeOffset.UtcNow;
        return remain > TimeSpan.Zero ? remain : TimeSpan.Zero;
    }

    public static string PathFor(string configPath)
    {
        var dir = Path.GetDirectoryName(Path.GetFullPath(configPath)) ?? ".";
        return Path.Combine(dir, FileName);
    }

    public static DataUpdateState Load(string configPath)
    {
        lock (FileGate)
        {
            return LoadUnsafe(PathFor(configPath));
        }
    }

    public static bool IsDue(string configPath, DateTimeOffset nowUtc)
    {
        var state = Load(configPath);
        return state.LastCheckUtc is null || nowUtc - state.LastCheckUtc.Value >= Interval;
    }

    public static void Record(
        string configPath,
        string trigger,
        BwikiUpdater.ScanResult scan,
        BwikiUpdater.ApplyResult? applied,
        DateTimeOffset? nowOverride = null)
    {
        var nowUtc = nowOverride ?? DateTimeOffset.UtcNow;
        var localStr = nowUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);

        var charLines = new List<string>();
        var itemLines = new List<string>();

        if (applied is { Ok: true })
        {
            foreach (var (name, skills) in scan.NewCharacters.OrderBy(kv => kv.Key, StringComparer.Ordinal))
            {
                var elem = scan.NewElements.TryGetValue(name, out var el) && !string.IsNullOrEmpty(el) ? $"[{el}] " : "";
                var parts = new List<string>();
                if (skills.TryGetValue("E", out var e)) parts.Add("E:" + FormatSkill(e));
                if (skills.TryGetValue("Q", out var q)) parts.Add("Q:" + FormatSkill(q));
                var detail = parts.Count > 0 ? $"（{string.Join(" / ", parts)}）" : "";
                charLines.Add($"{elem}{name}{detail}");
            }

            foreach (var item in scan.NewItems)
            {
                itemLines.Add($"{item.Name} [{item.SourceTag}]");
            }
        }

        var summary = applied is { Ok: true } && (applied.AddedCharacters > 0 || applied.AddedItems > 0)
            ? $"已导入新增角色 {applied.AddedCharacters} 名、新增物品 {applied.AddedItems} 件"
            : "检查完成：当前已是最新，无新增角色或物品";

        var entry = new DataUpdateLogEntry
        {
            Time = localStr,
            Trigger = trigger,
            Summary = summary,
            AddedCharacters = charLines,
            AddedItems = itemLines,
        };

        lock (FileGate)
        {
            var path = PathFor(configPath);
            var state = LoadUnsafe(path);
            state.LastCheckUtc = nowUtc;
            state.Entries.Insert(0, entry);
            if (state.Entries.Count > MaxEntries)
            {
                state.Entries.RemoveRange(MaxEntries, state.Entries.Count - MaxEntries);
            }

            SaveUnsafe(path, state);
        }
    }

    public static void ClearEntries(string configPath)
    {
        lock (FileGate)
        {
            var path = PathFor(configPath);
            var state = LoadUnsafe(path);
            state.Entries.Clear();
            SaveUnsafe(path, state);
        }
    }

    private static string FormatSkill(SkillEntry entry)
    {
        var tap = entry.Tap;
        if (tap is null)
        {
            return "无数据";
        }

        var cd = tap.Cd.HasValue ? $"CD {tap.Cd.Value.ToString("0.#", CultureInfo.InvariantCulture)}s" : "";
        var dur = tap.Dur.HasValue ? $"持续 {tap.Dur.Value.ToString("0.#", CultureInfo.InvariantCulture)}s" : "";
        return string.Join(" ", new[] { cd, dur }.Where(s => s.Length > 0));
    }

    private static DataUpdateState LoadUnsafe(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                var parsed = JsonSerializer.Deserialize<DataUpdateState>(File.ReadAllText(path), JsonOpts);
                if (parsed is not null)
                {
                    parsed.Entries ??= new List<DataUpdateLogEntry>();
                    return parsed;
                }
            }
        }
        catch
        {
            // 日志文件损坏时回退空状态
        }

        return new DataUpdateState();
    }

    private static void SaveUnsafe(string path, DataUpdateState state)
    {
        try
        {
            var dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }

            var tmp = path + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(state, JsonOpts));
            File.Move(tmp, path, overwrite: true);
        }
        catch
        {
            // 日志写入失败不影响主流程
        }
    }
}
