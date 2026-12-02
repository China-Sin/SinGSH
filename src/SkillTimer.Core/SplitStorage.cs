using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization.Metadata;

namespace SkillTimer.Core;

/// <summary>
/// 出厂数据与用户配置分离存储：
/// ① <c>characters.json</c>：出厂基础角色表（随新版发布，覆盖升级完全安全）；
/// ② <c>user-config.json</c>：用户个人数据（team / overrides / trackSkill / overlay / settings / customCharacters），不随安装包发布；
/// ③ <c>user-lists.json</c>：用户手动白名单与黑名单（manualWhitelist / blacklist），与内置白名单 builtin-items.json 彻底分离。
/// </summary>
public static class SplitStorage
{
    public const string UserConfigFileName = "user-config.json";
    public const string UserListsFileName = "user-lists.json";

    private static readonly JsonSerializerOptions Pretty = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        TypeInfoResolver = new DefaultJsonTypeInfoResolver(),
    };

    private static readonly JsonDocumentOptions ParseOpts = new()
    {
        CommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, string> ResolvedDataDirs = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// 统一用户数据目录：优先 <paramref name="baseDir"/>\Data（绿色便携）；
    /// 目录不可写时自动回退至 %APPDATA%\SinGSH\。
    /// 首次切入 Data\ 时自动迁移根目录旧的 user-config.json / user-lists.json / miyoushe.json。
    /// </summary>
    public static string ResolveDataDirectory(string baseDir)
    {
        var fullBase = string.IsNullOrWhiteSpace(baseDir) ? "." : Path.GetFullPath(baseDir);
        return ResolvedDataDirs.GetOrAdd(fullBase, static dir =>
        {
            var portable = Path.Combine(dir, "Data");
            try
            {
                Directory.CreateDirectory(portable);
                var probe = Path.Combine(portable, ".write-probe");
                File.WriteAllText(probe, string.Empty);
                File.Delete(probe);

                foreach (var name in new[] { UserConfigFileName, UserListsFileName, "miyoushe.json" })
                {
                    try
                    {
                        var oldPath = Path.Combine(dir, name);
                        var newPath = Path.Combine(portable, name);
                        if (File.Exists(oldPath) && !File.Exists(newPath))
                        {
                            File.Copy(oldPath, newPath, overwrite: false);
                        }
                    }
                    catch { }
                }

                return portable;
            }
            catch
            {
                var roaming = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SinGSH");
                try { Directory.CreateDirectory(roaming); } catch { }
                return roaming;
            }
        });
    }

    public static string UserConfigPath(string baseConfigPath)
        => Path.Combine(ResolveDataDirectory(Path.GetDirectoryName(Path.GetFullPath(baseConfigPath)) ?? "."), UserConfigFileName);

    public static string UserListsPath(string baseConfigPath)
        => Path.Combine(ResolveDataDirectory(Path.GetDirectoryName(Path.GetFullPath(baseConfigPath)) ?? "."), UserListsFileName);

    public static bool IsActive(string baseConfigPath)
        => File.Exists(UserConfigPath(baseConfigPath)) || File.Exists(UserListsPath(baseConfigPath));

    /// <summary>
    /// 启动时自动初始化双文件/名单分离：若本地尚无 user-config.json 或 user-lists.json，
    /// 从现有 characters.json 无损迁出个人设置与黑白名单；已有则原样保留。
    /// </summary>
    public static void EnsureInitialized(string baseConfigPath)
    {
        if (string.IsNullOrWhiteSpace(baseConfigPath) || !File.Exists(baseConfigPath))
        {
            return;
        }

        var userPath = UserConfigPath(baseConfigPath);
        var listsPath = UserListsPath(baseConfigPath);
        if (File.Exists(userPath) && File.Exists(listsPath))
        {
            return;
        }

        try
        {
            var merged = ComposeMergedJson(baseConfigPath);
            var baseJson = File.ReadAllText(baseConfigPath);
            SaveSplit(baseConfigPath, baseJson, merged, forceCreateMissing: true);
        }
        catch
        {
            // 启动迁移失败不影响按单文件正常加载
        }
    }

    /// <summary>
    /// 把「出厂 characters.json + 本地 user-config.json + 本地 user-lists.json」在内存中合成为完整配置 JSON。
    /// 若尚未启用分离存储（如单元测试临时文件），直接返回原文件内容。
    /// </summary>
    public static string ComposeMergedJson(string baseConfigPath)
    {
        var baseJson = File.ReadAllText(baseConfigPath);
        var userPath = UserConfigPath(baseConfigPath);
        var listsPath = UserListsPath(baseConfigPath);
        var hasUser = File.Exists(userPath);
        var hasLists = File.Exists(listsPath);

        if (!hasUser && !hasLists)
        {
            return baseJson;
        }

        if (JsonNode.Parse(baseJson, documentOptions: ParseOpts) is not JsonObject root)
        {
            return baseJson;
        }

        if (hasUser)
        {
            try
            {
                if (JsonNode.Parse(File.ReadAllText(userPath), documentOptions: ParseOpts) is JsonObject user)
                {
                    if (user["team"] is JsonArray team && team.Count > 0)
                    {
                        root["team"] = team.DeepClone();
                    }

                    if (user["overrides"] is JsonObject overrides)
                    {
                        root["overrides"] = overrides.DeepClone();
                    }

                    if (user["trackSkill"] is JsonObject track)
                    {
                        root["trackSkill"] = track.DeepClone();
                    }

                    if (user["overlay"] is JsonObject overlay)
                    {
                        root["overlay"] = overlay.DeepClone();
                    }

                    if (user["settings"] is JsonObject userSettings)
                    {
                        var mergedSettings = root["settings"] as JsonObject ?? new JsonObject();
                        foreach (var kv in userSettings)
                        {
                            mergedSettings[kv.Key] = kv.Value?.DeepClone();
                        }

                        root["settings"] = mergedSettings;
                    }

                    var chars = root["characters"] as JsonObject ?? new JsonObject();
                    if (user["customCharacters"] is JsonObject customChars)
                    {
                        foreach (var kv in customChars)
                        {
                            if (!chars.ContainsKey(kv.Key))
                            {
                                chars[kv.Key] = kv.Value?.DeepClone();
                            }
                        }
                    }

                    if (user["removedCharacters"] is JsonArray removedChars)
                    {
                        foreach (var node in removedChars)
                        {
                            var name = node?.GetValue<string>();
                            if (!string.IsNullOrEmpty(name))
                            {
                                chars.Remove(name);
                            }
                        }
                    }

                    root["characters"] = chars;
                }
            }
            catch
            {
                // user-config.json 损坏时不拖垮基础表加载
            }
        }

        if (hasLists)
        {
            try
            {
                if (JsonNode.Parse(File.ReadAllText(listsPath), documentOptions: ParseOpts) is JsonObject lists)
                {
                    var settings = root["settings"] as JsonObject ?? new JsonObject();
                    var manual = lists["manualWhitelist"] as JsonArray ?? new JsonArray();
                    var black = lists["blacklist"] as JsonArray ?? new JsonArray();
                    settings["autoPickManualWhitelist"] = manual.DeepClone();
                    settings["autoPickBlacklist"] = black.DeepClone();

                    var manualNames = manual
                        .Select(n => n?.GetValue<string>()?.Trim() ?? "")
                        .Where(s => s.Length > 0)
                        .ToList();
                    var effectiveArr = new JsonArray();
                    foreach (var item in AutoPickDefaults.Effective(manualNames))
                    {
                        effectiveArr.Add(item);
                    }

                    settings["autoPickWhitelist"] = effectiveArr;
                    root["settings"] = settings;
                }
            }
            catch
            {
                // user-lists.json 损坏时回落默认名单
            }
        }

        return root.ToJsonString(Pretty);
    }

    /// <summary>
    /// 把修改后的完整配置 JSON 拆回 user-config.json 与 user-lists.json 原子落盘，绝不修改出厂 characters.json。
    /// </summary>
    public static (bool Ok, string? Error) SaveSplit(
        string baseConfigPath,
        string baseJson,
        string mergedJson,
        bool forceCreateMissing = false)
    {
        if (JsonNode.Parse(baseJson, documentOptions: ParseOpts) is not JsonObject baseRoot
            || JsonNode.Parse(mergedJson, documentOptions: ParseOpts) is not JsonObject mergedRoot)
        {
            return (false, "配置 JSON 解析失败，已放弃写入。");
        }

        var userPath = UserConfigPath(baseConfigPath);
        var listsPath = UserListsPath(baseConfigPath);

        // 1. 提取 user-lists.json（手动白名单 + 黑名单，与内置白名单彻底分离）
        var mergedSettings = (mergedRoot["settings"] as JsonObject)?.DeepClone() as JsonObject ?? new JsonObject();
        var manualArr = ExtractManualWhitelist(mergedSettings);
        var blackArr = ExtractStringArray(mergedSettings["autoPickBlacklist"] as JsonArray);

        var listsObj = new JsonObject
        {
            ["manualWhitelist"] = manualArr,
            ["blacklist"] = blackArr,
        };

        // user-config.json 里不再重复存黑白名单，单一数据源
        mergedSettings.Remove("autoPickWhitelist");
        mergedSettings.Remove("autoPickManualWhitelist");
        mergedSettings.Remove("autoPickBlacklist");

        // 2. 提取相对出厂 characters.json 的新增/删除角色差集
        var baseChars = baseRoot["characters"] as JsonObject ?? new JsonObject();
        var mergedChars = mergedRoot["characters"] as JsonObject ?? new JsonObject();
        var customChars = new JsonObject();
        var removedChars = new JsonArray();

        foreach (var kv in mergedChars)
        {
            if (!baseChars.ContainsKey(kv.Key))
            {
                customChars[kv.Key] = kv.Value?.DeepClone();
            }
        }

        foreach (var kv in baseChars)
        {
            if (!mergedChars.ContainsKey(kv.Key))
            {
                removedChars.Add(kv.Key);
            }
        }

        var userObj = new JsonObject
        {
            ["version"] = mergedRoot["version"]?.DeepClone() ?? RootConfig.CurrentVersion,
            ["team"] = mergedRoot["team"]?.DeepClone() ?? new JsonArray(),
            ["overrides"] = mergedRoot["overrides"]?.DeepClone() ?? new JsonObject(),
            ["trackSkill"] = mergedRoot["trackSkill"]?.DeepClone() ?? new JsonObject(),
            ["overlay"] = mergedRoot["overlay"]?.DeepClone() ?? new JsonObject(),
            ["settings"] = mergedSettings,
        };

        if (customChars.Count > 0)
        {
            userObj["customCharacters"] = customChars;
        }

        if (removedChars.Count > 0)
        {
            userObj["removedCharacters"] = removedChars;
        }

        var userJson = userObj.ToJsonString(Pretty);
        var listsJson = listsObj.ToJsonString(Pretty);

        var r1 = WriteAtomic(userPath, userJson, forceCreateMissing);
        if (!r1.Ok)
        {
            return r1;
        }

        var r2 = WriteAtomic(listsPath, listsJson, forceCreateMissing);
        return r2;
    }

    private static JsonArray ExtractManualWhitelist(JsonObject settings)
    {
        if (settings["autoPickManualWhitelist"] is JsonArray manual)
        {
            return ExtractStringArray(manual);
        }

        // 兼容老配置：没有 autoPickManualWhitelist 时，从 autoPickWhitelist 里筛出不在内置白名单里的项
        if (settings["autoPickWhitelist"] is JsonArray legacy)
        {
            var builtin = new HashSet<string>(AutoPickDefaults.Names, StringComparer.Ordinal);
            var arr = new JsonArray();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var n in legacy)
            {
                var s = n?.GetValue<string>()?.Trim();
                if (!string.IsNullOrEmpty(s) && !builtin.Contains(s) && seen.Add(s))
                {
                    arr.Add(s);
                }
            }

            return arr;
        }

        return new JsonArray();
    }

    private static JsonArray ExtractStringArray(JsonArray? src)
    {
        var arr = new JsonArray();
        if (src is null)
        {
            return arr;
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var n in src)
        {
            var s = n?.GetValue<string>()?.Trim();
            if (!string.IsNullOrEmpty(s) && seen.Add(s))
            {
                arr.Add(s);
            }
        }

        return arr;
    }

    private static (bool Ok, string? Error) WriteAtomic(string targetPath, string newJson, bool forceCreateMissing)
    {
        var existing = File.Exists(targetPath) ? File.ReadAllText(targetPath) : null;
        if (existing is not null && existing.Trim() == newJson.Trim())
        {
            return (true, null);
        }

        if (existing is null && !forceCreateMissing && newJson.Length == 0)
        {
            return (true, null);
        }

        var temp = $"{targetPath}.{Guid.NewGuid():N}.new";
        try
        {
            File.WriteAllText(temp, newJson.TrimEnd() + Environment.NewLine);
            try
            {
                File.Replace(temp, targetPath, targetPath + ".bak", ignoreMetadataErrors: true);
            }
            catch (FileNotFoundException)
            {
                File.Move(temp, targetPath);
            }

            return (true, null);
        }
        catch (Exception e)
        {
            return (false, $"写入 {Path.GetFileName(targetPath)} 失败：{e.Message}");
        }
        finally
        {
            if (File.Exists(temp))
            {
                try { File.Delete(temp); } catch { }
            }
        }
    }
}
