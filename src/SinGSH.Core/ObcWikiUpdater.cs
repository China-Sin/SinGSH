using System.Globalization;
using System.Net;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace SinGSH.Core;

/// <summary>
/// 客户端直连米游社官方观测枢 WIKI（baike.mihoyo.com/ys/obc）的增量数据更新器：
/// - 角色：channel 25（角色图鉴）差量比对 + 仅对新增角色拉取 hoyowiki entry_page 解析 E/Q 冷却与持续时间；
/// - 物品：channel 13（背包：普通敌人掉落 / 精英敌人掉落 / 秘境掉落 / 地图探索）+ channel 49（动物：是否可捕获/是，去【动物】后缀）
///   + channel 5（武器）+ channel 218（圣遗物套装与单件）+ 单独补充词（蝴蝶、萤火虫、晶蝶）；
/// - 本地维护 <c>obc-meta.json</c> 缓存「角色名 → content_id」（供攻略跳转）与「已解析圣遗物套装 ID」（避免重复拉圣遗物详情）。
/// </summary>
public static partial class ObcWikiUpdater
{
    public const string MetaFileName = "obc-meta.json";
    public const string CharacterMapUrl = "https://baike.mihoyo.com/ys/obc/channel/map/189/25?bbs_presentation_style=no_header&visit_device=pc";

    private const string ChannelListApi = "https://api-static.mihoyo.com/common/blackboard/ys_obc/v1/home/content/list?app_sn=ys_obc&channel_id=";
    private const string EntryPageApi = "https://api-takumi-static.mihoyo.com/hoyowiki/genshin/wapi/entry_page?entry_page_id=";
    private const string UserAgent = "Mozilla/5.0 (SinGSH OBC wiki sync)";
    private const int DetailConcurrency = 4;

    /// <summary>单独内置的大世界按 F 交互词（官方图鉴名与游戏按 F 提示不一致的补充项）。</summary>
    public static readonly string[] ExtraBuiltinItems = ["蝴蝶", "萤火虫", "晶蝶"];

    /// <summary>背包（channel 13）允许收录的获取方式标签。</summary>
    private static readonly HashSet<string> AllowedBagSources = new(StringComparer.Ordinal)
    {
        "获取方式/普通敌人掉落",
        "获取方式/精英敌人掉落",
        "获取方式/秘境掉落",
        "获取方式/地图探索",
    };

    /// <summary>按住持续输出型角色（蓝条从按下起算）：与出厂策略保持一致。</summary>
    private static readonly HashSet<string> HoldPressDurCharacters = new(StringComparer.Ordinal)
    {
        "旅行者/水",
        "琳妮特",
    };

    public sealed record ItemCandidate(string Name, string SourceTag);

    public sealed record ScanResult(
        bool Ok,
        Dictionary<string, Dictionary<string, SkillEntry>> NewCharacters,
        Dictionary<string, string> NewElements,
        List<ItemCandidate> NewItems,
        int CheckedCharPages,
        int CheckedItemPages,
        int SkippedByCache,
        bool RateLimited,
        string? Warning,
        string? Error);

    public sealed record ApplyResult(
        bool Ok,
        int AddedCharacters,
        int AddedItems,
        string? Error);

    public sealed record ChannelEntry(string ContentId, string Title, IReadOnlyList<string> FilterTags);

    public sealed class ObcMeta
    {
        public Dictionary<string, string> CharacterIds { get; set; } = new(StringComparer.Ordinal);
        public HashSet<string> ArtifactSetIds { get; set; } = new(StringComparer.Ordinal);
    }

    private static readonly HttpClient Client = CreateClient();

    private static HttpClient CreateClient()
    {
        var handler = new HttpClientHandler
        {
            UseProxy = true,
            AutomaticDecompression = DecompressionMethods.All,
        };
        var client = new HttpClient(handler)
        {
            Timeout = TimeSpan.FromSeconds(25),
        };
        client.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", UserAgent);
        client.DefaultRequestHeaders.TryAddWithoutValidation("x-rpc-language", "zh-cn");
        return client;
    }

    /// <summary>打开角色在米游社官方观测枢的词条页链接（无本地 ID 时退回官方角色图鉴总页）。</summary>
    public static string GetCharacterGuideUrl(string configPath, string characterName)
    {
        var resolved = CharacterNames.Resolve(characterName ?? "");
        var dir = Path.GetDirectoryName(Path.GetFullPath(configPath)) ?? ".";
        var meta = LoadMeta(Path.Combine(dir, MetaFileName));
        if (meta.CharacterIds.TryGetValue(resolved, out var id) && !string.IsNullOrWhiteSpace(id))
        {
            return $"https://baike.mihoyo.com/ys/obc/content/{id}/detail?bbs_presentation_style=no_header&visit_device=pc";
        }

        return CharacterMapUrl;
    }

    /// <summary>第一阶段：联网增量扫描（只读不改主配置），返回待确认的新角色与新物品。</summary>
    public static async Task<ScanResult> ScanAsync(
        string configPath,
        IReadOnlySet<string> existingCharacters,
        IProgress<string>? progress,
        CancellationToken ct)
    {
        var addedChars = new Dictionary<string, Dictionary<string, SkillEntry>>(StringComparer.Ordinal);
        var addedElements = new Dictionary<string, string>(StringComparer.Ordinal);
        var addedItems = new List<ItemCandidate>();
        var warnings = new List<string>();
        var checkedCharPages = 0;
        var checkedItemPages = 0;
        var skippedByCache = 0;

        var dir = Path.GetDirectoryName(Path.GetFullPath(configPath)) ?? ".";
        var metaPath = Path.Combine(dir, MetaFileName);
        var meta = LoadMeta(metaPath);
        var metaDirty = false;

        try
        {
            // ── 1. 角色列表差量检查（channel 25）────────────────────────────────
            progress?.Report("正在从米游社官方观测枢获取角色列表…");
            var charList = await FetchChannelListAsync(25, ct);
            if (charList is null)
            {
                return new ScanResult(false, addedChars, addedElements, addedItems,
                    0, 0, 0, false, null, "无法连接米游社官方观测枢（角色图鉴），请检查网络设置。");
            }

            var existingResolved = new HashSet<string>(existingCharacters, StringComparer.Ordinal);
            foreach (var c in existingCharacters)
            {
                existingResolved.Add(CharacterNames.Resolve(c));
            }

            var seenCharNames = new HashSet<string>(StringComparer.Ordinal);
            var candidateChars = new List<(string Name, string ContentId, string Element)>();

            foreach (var entry in charList)
            {
                var canonical = NormalizeCharacterName(entry.Title);
                if (canonical.Length == 0 || !seenCharNames.Add(canonical))
                {
                    continue;
                }

                if (!meta.CharacterIds.TryGetValue(canonical, out var oldId) || oldId != entry.ContentId)
                {
                    meta.CharacterIds[canonical] = entry.ContentId;
                    metaDirty = true;
                }

                if (existingResolved.Contains(canonical))
                {
                    skippedByCache++;
                    continue;
                }

                var elem = ExtractElementTag(entry.FilterTags);
                candidateChars.Add((canonical, entry.ContentId, elem));
            }

            if (candidateChars.Count > 0)
            {
                progress?.Report($"发现 {candidateChars.Count} 名新角色，正在拉取官方技能数据…");
                var gate = new SemaphoreSlim(DetailConcurrency);
                var lockObj = new object();
                var done = 0;

                var tasks = candidateChars.Select(async cand =>
                {
                    await gate.WaitAsync(ct);
                    try
                    {
                        var page = await FetchEntryPageAsync(cand.ContentId, ct);
                        lock (lockObj)
                        {
                            checkedCharPages++;
                            done++;
                        }

                        progress?.Report($"正在解析新角色（{done}/{candidateChars.Count}）：{cand.Name}…");
                        if (page is null)
                        {
                            lock (lockObj) warnings.Add($"角色「{cand.Name}」详情拉取失败");
                            return;
                        }

                        var skills = ParseCharacterEntry(cand.Name, page);
                        if (skills is not null && skills.Count > 0)
                        {
                            lock (lockObj)
                            {
                                addedChars[cand.Name] = skills;
                                if (cand.Element.Length > 0)
                                {
                                    addedElements[cand.Name] = cand.Element;
                                }
                            }
                        }
                    }
                    finally
                    {
                        gate.Release();
                    }
                });

                await Task.WhenAll(tasks);
            }

            // ── 2. 物品白名单增量检查（背包 + 动物 + 武器 + 圣遗物 + 单独补充词）───
            var itemsPath = Path.Combine(dir, AutoPickDefaults.ExternalFileName);
            AutoPickDefaults.LoadExternal(itemsPath);
            var existingItems = new HashSet<string>(AutoPickDefaults.Names, StringComparer.Ordinal);
            var seenNew = new HashSet<string>(StringComparer.Ordinal);

            void TryAddItem(string name, string sourceTag)
            {
                var trimmed = (name ?? "").Trim();
                if (trimmed.Length == 0 || existingItems.Contains(trimmed) || !seenNew.Add(trimmed))
                {
                    return;
                }

                addedItems.Add(new ItemCandidate(trimmed, sourceTag));
            }

            foreach (var extra in ExtraBuiltinItems)
            {
                TryAddItem(extra, "内置补充");
            }

            progress?.Report("正在从米游社官方观测枢获取背包 / 食物 / 动物 / 武器 / 圣遗物清单…");
            var bagTask = FetchChannelListAsync(13, ct);
            var foodTask = FetchChannelListAsync(21, ct);
            var animalTask = FetchChannelListAsync(49, ct);
            var weaponTask = FetchChannelListAsync(5, ct);
            var artifactTask = FetchChannelListAsync(218, ct);
            await Task.WhenAll(bagTask, foodTask, animalTask, weaponTask, artifactTask);

            var bagList = await bagTask;
            if (bagList is null)
            {
                warnings.Add("获取背包图鉴失败");
            }
            else
            {
                foreach (var entry in bagList)
                {
                    if (IsCollectibleBagItem(entry.FilterTags, out var sourceTag))
                    {
                        TryAddItem(entry.Title, sourceTag);
                    }
                }
            }

            var foodList = await foodTask;
            if (foodList is null)
            {
                warnings.Add("获取食物图鉴失败");
            }
            else
            {
                foreach (var entry in foodList)
                {
                    if (IsWildCollectibleFood(entry.FilterTags))
                    {
                        TryAddItem(entry.Title, "野外采集果蔬");
                    }
                }
            }

            var animalList = await animalTask;
            if (animalList is null)
            {
                warnings.Add("获取动物图鉴失败");
            }
            else
            {
                foreach (var entry in animalList)
                {
                    if (IsCapturableAnimal(entry.FilterTags))
                    {
                        var clean = NormalizeAnimalName(entry.Title);
                        if (clean.Length > 0)
                        {
                            TryAddItem(clean, "动物可捕获");
                        }
                    }
                }
            }

            var weaponList = await weaponTask;
            if (weaponList is null)
            {
                warnings.Add("获取武器图鉴失败");
            }
            else
            {
                foreach (var entry in weaponList)
                {
                    TryAddItem(entry.Title, "武器");
                }
            }

            var artifactList = await artifactTask;
            if (artifactList is null)
            {
                warnings.Add("获取圣遗物图鉴失败");
            }
            else
            {
                var newSets = new List<ChannelEntry>();
                foreach (var entry in artifactList)
                {
                    if (!meta.ArtifactSetIds.Contains(entry.ContentId))
                    {
                        newSets.Add(entry);
                    }
                    else
                    {
                        skippedByCache++;
                    }
                }

                if (newSets.Count > 0)
                {
                    progress?.Report($"发现 {newSets.Count} 套未解析的圣遗物，正在提取单件名…");
                    var gate = new SemaphoreSlim(DetailConcurrency);
                    var lockObj = new object();
                    var tasks = newSets.Select(async set =>
                    {
                        await gate.WaitAsync(ct);
                        try
                        {
                            var page = await FetchEntryPageAsync(set.ContentId, ct);
                            lock (lockObj) checkedItemPages++;
                            if (page is null)
                            {
                                return;
                            }

                            var pieces = ParseArtifactPieces(page);
                            lock (lockObj)
                            {
                                foreach (var piece in pieces)
                                {
                                    TryAddItem(piece, "圣遗物单件");
                                }

                                if (pieces.Count > 0)
                                {
                                    meta.ArtifactSetIds.Add(set.ContentId);
                                    metaDirty = true;
                                }
                            }
                        }
                        finally
                        {
                            gate.Release();
                        }
                    });
                    await Task.WhenAll(tasks);
                }
            }

            if (metaDirty)
            {
                SaveMeta(metaPath, meta);
            }

            progress?.Report($"扫描完成（新角色 {addedChars.Count} 名、新物品 {addedItems.Count} 件）。");
            return new ScanResult(
                true,
                addedChars,
                addedElements,
                addedItems.OrderBy(x => x.Name, CharacterNames.Pinyin).ToList(),
                checkedCharPages,
                checkedItemPages,
                skippedByCache,
                false,
                warnings.Count > 0 ? string.Join("；", warnings) : null,
                null);
        }
        catch (OperationCanceledException)
        {
            if (metaDirty) SaveMeta(metaPath, meta);
            return new ScanResult(false, addedChars, addedElements, addedItems,
                checkedCharPages, checkedItemPages, skippedByCache, false, null, "已取消扫描。");
        }
        catch (Exception e)
        {
            if (metaDirty) SaveMeta(metaPath, meta);
            return new ScanResult(false, addedChars, addedElements, addedItems,
                checkedCharPages, checkedItemPages, skippedByCache, false, null, "扫描出错：" + e.Message);
        }
    }

    /// <summary>第二阶段：用户确认后，原子写入新角色到 characters.json，新物品到 builtin-items.json。</summary>
    public static ApplyResult Apply(string configPath, ScanResult scan)
    {
        var addedCharCount = 0;
        var addedItemCount = 0;

        if (scan.NewCharacters.Count > 0)
        {
            var merge = ConfigWriter.MergeNewCharactersFile(configPath, scan.NewCharacters, scan.NewElements);
            if (!merge.Ok)
            {
                return new ApplyResult(false, 0, 0, "写入新角色失败：" + merge.Error);
            }

            addedCharCount = scan.NewCharacters.Count;
        }

        if (scan.NewItems.Count > 0)
        {
            var dir = Path.GetDirectoryName(Path.GetFullPath(configPath)) ?? ".";
            var itemsPath = Path.Combine(dir, AutoPickDefaults.ExternalFileName);
            var names = scan.NewItems.Select(x => x.Name).ToList();
            var saved = AutoPickDefaults.SaveExternal(itemsPath, names);
            if (!saved.Ok)
            {
                return new ApplyResult(false, addedCharCount, 0, "写入外置物品清单失败：" + saved.Error);
            }

            addedItemCount = saved.Added;
            _ = ConfigWriter.PruneManualWhitelistFile(configPath, names);
        }

        return new ApplyResult(true, addedCharCount, addedItemCount, null);
    }

    public sealed record FullRefreshResult(bool Ok, int RefreshedCharacters, int FailedCharacters, string? Error);

    /// <summary>
    /// 全量刷新所有角色在米游社官方观测枢的基础技能原值（只更新基础 characters 段与 obc-meta.json，
    /// 绝不覆盖用户手改的 overrides、队伍、记 Q 设置与黑白名单）。
    /// </summary>
    public static async Task<FullRefreshResult> RefreshAllCharactersAsync(
        string configPath,
        IProgress<string>? progress,
        CancellationToken ct)
    {
        try
        {
            progress?.Report("正在从米游社官方观测枢获取全部角色列表…");
            var charList = await FetchChannelListAsync(25, ct);
            if (charList is null)
            {
                return new FullRefreshResult(false, 0, 0, "无法连接米游社官方观测枢（角色图鉴），请检查网络设置。");
            }

            var dir = Path.GetDirectoryName(Path.GetFullPath(configPath)) ?? ".";
            var metaPath = Path.Combine(dir, MetaFileName);
            var meta = LoadMeta(metaPath);

            var unique = new List<(string Name, string ContentId)>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var entry in charList)
            {
                var canonical = NormalizeCharacterName(entry.Title);
                if (canonical.Length == 0 || !seen.Add(canonical))
                {
                    continue;
                }

                meta.CharacterIds[canonical] = entry.ContentId;
                unique.Add((canonical, entry.ContentId));
            }

            progress?.Report($"共找到 {unique.Count} 名角色，正在并发拉取官方技能原值…");
            var refreshed = new Dictionary<string, Dictionary<string, SkillEntry>>(StringComparer.Ordinal);
            var gate = new SemaphoreSlim(DetailConcurrency);
            var lockObj = new object();
            var done = 0;
            var failed = 0;

            await Task.WhenAll(unique.Select(async item =>
            {
                await gate.WaitAsync(ct);
                try
                {
                    var page = await FetchEntryPageAsync(item.ContentId, ct);
                    var skills = page is null ? null : ParseCharacterEntry(item.Name, page);
                    lock (lockObj)
                    {
                        done++;
                        if (skills is not null && skills.Count > 0)
                        {
                            refreshed[item.Name] = skills;
                        }
                        else
                        {
                            failed++;
                        }
                    }

                    if (done % 10 == 0 || done == unique.Count)
                    {
                        progress?.Report($"正在刷新角色原值（{done}/{unique.Count}）…");
                    }
                }
                finally
                {
                    gate.Release();
                }
            }));

            SaveMeta(metaPath, meta);
            if (refreshed.Count == 0)
            {
                return new FullRefreshResult(false, 0, failed, "未能解析到任何角色技能数据，未改动本地文件。");
            }

            var written = ConfigWriter.RefreshBaseCharactersFile(configPath, refreshed);
            if (!written.Ok)
            {
                return new FullRefreshResult(false, 0, failed, "写回角色原值失败：" + written.Error);
            }

            progress?.Report($"已刷新 {refreshed.Count} 名角色的官方技能原值（用户手改覆盖完好保留）。");
            return new FullRefreshResult(true, refreshed.Count, failed, null);
        }
        catch (OperationCanceledException)
        {
            return new FullRefreshResult(false, 0, 0, "已取消刷新。");
        }
        catch (Exception e)
        {
            return new FullRefreshResult(false, 0, 0, "全量刷新失败：" + e.Message);
        }
    }

    // ── 纯解析逻辑（公开，供 CoreTests 单测与离线全量导出共用） ─────────────────

    /// <summary>规范化角色名：旅行者·风 → 旅行者/风，其它角色保持原名。</summary>
    public static string NormalizeCharacterName(string? raw)
    {
        var s = (raw ?? "").Trim();
        if (s.Length == 0)
        {
            return "";
        }

        var m = TravelerDotRegex().Match(s);
        if (m.Success)
        {
            var elem = m.Groups[1].Value;
            return CharacterNames.IsTravelerElement(elem) ? $"旅行者/{elem}" : "";
        }

        if (s == "旅行者")
        {
            return "";
        }

        return CharacterNames.Resolve(s);
    }

    /// <summary>从角色 ext 筛选标签提取元素（如「元素/雷」→「雷」）。</summary>
    public static string ExtractElementTag(IReadOnlyList<string> filterTags)
    {
        foreach (var tag in filterTags)
        {
            if (tag.StartsWith("元素/", StringComparison.Ordinal))
            {
                var elem = tag["元素/".Length..].Trim();
                if (CharacterNames.IsTravelerElement(elem))
                {
                    return elem;
                }
            }
        }

        return "";
    }

    /// <summary>判断背包词条是否命中允许的 4 种获取方式（普通/精英敌人掉落、秘境掉落、地图探索）。</summary>
    public static bool IsCollectibleBagItem(IReadOnlyList<string> filterTags, out string sourceTag)
    {
        foreach (var tag in filterTags)
        {
            if (AllowedBagSources.Contains(tag))
            {
                sourceTag = tag["获取方式/".Length..];
                return true;
            }
        }

        sourceTag = "";
        return false;
    }

    /// <summary>判断食物词条是否为大世界直接采集的生食野果/菌类（食物星级/其他，如苹果、日落果、泡泡桔、星蕈、烛伞蘑菇）。</summary>
    public static bool IsWildCollectibleFood(IReadOnlyList<string> filterTags)
        => filterTags.Any(t => string.Equals(t, "食物星级/其他", StringComparison.Ordinal));

    /// <summary>判断动物词条是否为可拾取/可捕获生物（是否可捕获/是 或 动物类型/其他，含固晶甲虫、蓝蛙、黄金蟹等）。</summary>
    public static bool IsCapturableAnimal(IReadOnlyList<string> filterTags)
        => filterTags.Any(t =>
            string.Equals(t, "是否可捕获/是", StringComparison.Ordinal)
            || string.Equals(t, "动物类型/其他", StringComparison.Ordinal));

    /// <summary>去掉动物词条末尾的「【动物】」展示后缀。</summary>
    public static string NormalizeAnimalName(string? raw)
        => AnimalSuffixRegex().Replace((raw ?? "").Trim(), "").Trim();

    /// <summary>从官方观测枢 entry_page JSON 中提取角色的 E / Q 技能冷却与持续时间。</summary>
    public static Dictionary<string, SkillEntry>? ParseCharacterEntry(string canonicalName, JsonNode pageRoot)
    {
        var modules = pageRoot["data"]?["page"]?["modules"] as JsonArray;
        if (modules is null)
        {
            return null;
        }

        var talents = new List<JsonObject>();
        foreach (var mod in modules)
        {
            if (mod?["components"] is not JsonArray comps)
            {
                continue;
            }

            foreach (var comp in comps)
            {
                if (!string.Equals(comp?["component_id"]?.GetValue<string>(), "role_talent", StringComparison.Ordinal))
                {
                    continue;
                }

                var dataText = comp?["data"]?.GetValue<string>();
                if (string.IsNullOrWhiteSpace(dataText))
                {
                    continue;
                }

                JsonNode? dataNode;
                try { dataNode = JsonNode.Parse(dataText); } catch { continue; }
                if (dataNode?["list"] is not JsonArray list)
                {
                    continue;
                }

                foreach (var item in list)
                {
                    if (item is JsonObject obj && !string.IsNullOrWhiteSpace(obj["title"]?.GetValue<string>()))
                    {
                        talents.Add(obj);
                    }
                }
            }
        }

        if (talents.Count < 2)
        {
            return null;
        }

        // 优先按官方 tab_name（「元素战技」/「元素爆发」）定位，避免莫娜/神里绫华等带替代冲刺的角色错位；
        // 若个别页面未标 tab_name，则退回属性行特征（含「元素能量」= Q）与默认顺序。
        var eTalent = talents.FirstOrDefault(t => (t["tab_name"]?.GetValue<string>() ?? "").Contains("元素战技", StringComparison.Ordinal))
                      ?? (talents.Count > 1 ? talents[1] : null);
        var qTalent = talents.FirstOrDefault(t => (t["tab_name"]?.GetValue<string>() ?? "").Contains("元素爆发", StringComparison.Ordinal))
                      ?? talents.FirstOrDefault(t => !ReferenceEquals(t, eTalent)
                          && ExtractAttrRows(t["attr"]).Any(r => r.Key.Contains("元素能量", StringComparison.Ordinal)))
                      ?? (talents.Count > 2 ? talents[2] : null);

        var result = new Dictionary<string, SkillEntry>(StringComparer.Ordinal);
        if (eTalent is not null && ParseSingleTalent(canonicalName, "E", eTalent) is { } eEntry)
        {
            result["E"] = eEntry;
        }

        if (qTalent is not null && ParseSingleTalent(canonicalName, "Q", qTalent) is { } qEntry)
        {
            result["Q"] = qEntry;
        }

        return result.Count > 0 ? result : null;
    }

    /// <summary>从圣遗物 entry_page JSON 中提取 5 个单件名称（artifact_list_v2）。</summary>
    public static List<string> ParseArtifactPieces(JsonNode pageRoot)
    {
        var pieces = new List<string>();
        var modules = pageRoot["data"]?["page"]?["modules"] as JsonArray;
        if (modules is null)
        {
            return pieces;
        }

        foreach (var mod in modules)
        {
            if (mod?["components"] is not JsonArray comps)
            {
                continue;
            }

            foreach (var comp in comps)
            {
                var cid = comp?["component_id"]?.GetValue<string>() ?? "";
                if (!cid.StartsWith("artifact_list", StringComparison.Ordinal))
                {
                    continue;
                }

                var dataText = comp?["data"]?.GetValue<string>();
                if (string.IsNullOrWhiteSpace(dataText))
                {
                    continue;
                }

                JsonNode? dataNode;
                try { dataNode = JsonNode.Parse(dataText); } catch { continue; }

                if (dataNode?["name"]?["value"] is JsonArray vals)
                {
                    foreach (var v in vals)
                    {
                        var name = StripHtml(v?.GetValue<string>() ?? "");
                        if (name.Length > 0 && !pieces.Contains(name))
                        {
                            pieces.Add(name);
                        }
                    }
                }
            }
        }

        return pieces;
    }

    private static SkillEntry? ParseSingleTalent(string canonicalName, string skillKey, JsonObject talent)
    {
        var title = (talent["title"]?.GetValue<string>() ?? "").Trim();
        var desc = StripHtml(talent["desc"]?.GetValue<string>() ?? "");
        var attrRows = ExtractAttrRows(talent["attr"]);

        double? tapCd = null;
        double? holdCd = null;
        double? tapDur = null;
        double? holdDur = null;
        var hasHoldAttr = false;
        var sourceBits = new List<string>();

        // 优先精确匹配冷却与持续时间行
        var cdRows = new List<(string Key, string Val)>();
        var durRows = new List<(string Key, string Val)>();

        foreach (var (k, v) in attrRows)
        {
            if (k.Contains("长按", StringComparison.Ordinal) || k.Contains("蓄力", StringComparison.Ordinal))
            {
                hasHoldAttr = true;
            }

            if (k.Contains("冷却", StringComparison.Ordinal))
            {
                cdRows.Add((k, v));
            }
            else if ((k.Contains("持续时间", StringComparison.Ordinal) || k.Contains("存在时间", StringComparison.Ordinal))
                     && !k.Contains("伤害", StringComparison.Ordinal)
                     && !k.Contains("治疗", StringComparison.Ordinal)
                     && !k.Contains("消耗", StringComparison.Ordinal))
            {
                durRows.Add((k, v));
            }
        }

        // 解析冷却时间
        foreach (var (k, v) in cdRows)
        {
            var nums = ExtractSeconds(v);
            if (nums.Count == 0) continue;

            if (k.Contains("点按", StringComparison.Ordinal) || k.Contains("基础冷却", StringComparison.Ordinal))
            {
                tapCd ??= nums[0];
                sourceBits.Add($"{k} {v}");
            }
            else if (k.Contains("长按", StringComparison.Ordinal) || k.Contains("最大蓄力", StringComparison.Ordinal))
            {
                holdCd ??= nums[^1];
                sourceBits.Add($"{k} {v}");
            }
            else if (nums.Count >= 2 && (k.Contains("点按", StringComparison.Ordinal) || k.Contains("长按", StringComparison.Ordinal) || v.Contains('/')))
            {
                tapCd ??= nums[0];
                holdCd ??= nums[1];
                sourceBits.Add($"{k} {v}");
            }
        }

        // 兜底：若无点按专用行，优先取标准「冷却时间 / 技能冷却时间」，再取第一条冷却行
        if (tapCd is null && cdRows.Count > 0)
        {
            var preferred = cdRows.FirstOrDefault(r => r.Key is "冷却时间" or "技能冷却时间");
            var pick = preferred.Key is not null ? preferred : cdRows[0];
            var nums = ExtractSeconds(pick.Val);
            if (nums.Count >= 2 && pick.Val.Contains('到'))
            {
                tapCd = nums[0];
                holdCd ??= nums[1];
                sourceBits.Add($"{pick.Key} {pick.Val}");
            }
            else if (nums.Count >= 1)
            {
                tapCd = nums[0];
                if (nums.Count >= 2 && holdCd is null && hasHoldAttr)
                {
                    holdCd = nums[1];
                }

                sourceBits.Add($"{pick.Key} {pick.Val}");
            }
        }

        // 解析持续时间（含迪奥娜猫爪单价特例，以及按点按/长按描述段落自动归类状态持续时间）
        var (tapDesc, holdDesc) = SplitTapHoldDesc(desc);
        foreach (var (k, v) in durRows)
        {
            if (canonicalName == "迪奥娜" && skillKey == "E" && v.Contains("每个猫爪", StringComparison.Ordinal))
            {
                var per = ExtractSeconds(v);
                if (per.Count > 0)
                {
                    tapDur = Math.Round(per[0] * 2, 2);
                    holdDur = Math.Round(per[0] * 5, 2);
                    sourceBits.Add($"{k} {v}（点按二枚={tapDur}s / 长按五枚={holdDur}s）");
                    continue;
                }
            }

            var nums = ExtractSeconds(v);
            if (nums.Count == 0) continue;

            if (k.Contains("点按", StringComparison.Ordinal))
            {
                tapDur ??= nums[0];
                sourceBits.Add($"{k} {v}");
            }
            else if (k.Contains("长按", StringComparison.Ordinal))
            {
                holdDur ??= nums[^1];
                sourceBits.Add($"{k} {v}");
            }
            else if (skillKey == "E" && tapDesc.Length > 0 && holdDesc.Length > 0)
            {
                var stem = DurKeywordRegex().Replace(k, "").Trim();
                var inTap = MatchesSection(tapDesc, stem);
                var inHold = MatchesSection(holdDesc, stem);

                if (inHold && !inTap)
                {
                    holdDur ??= nums[0];
                    sourceBits.Add($"{k} {v}（长按）");
                }
                else if (inTap && !inHold)
                {
                    tapDur ??= nums[0];
                    sourceBits.Add($"{k} {v}（点按）");
                }
                else if (tapDur is null)
                {
                    tapDur = nums[0];
                    if (nums.Count >= 2 && holdDur is null && (k.Contains('/') || v.Contains('/')))
                    {
                        holdDur = nums[1];
                    }

                    sourceBits.Add($"{k} {v}");
                }
            }
            else if (tapDur is null)
            {
                tapDur = nums[0];
                if (nums.Count >= 2 && holdDur is null && (k.Contains('/') || v.Contains('/')))
                {
                    holdDur = nums[1];
                }

                sourceBits.Add($"{k} {v}");
            }
        }

        if (tapCd is null && tapDur is null && holdCd is null && holdDur is null)
        {
            return null;
        }

        var srcText = $"观测枢 {canonicalName} {title}：" + string.Join("；", sourceBits.Distinct());
        var tap = new SkillVariant
        {
            Cd = tapCd,
            Dur = tapDur,
            Source = srcText,
        };

        SkillVariant? hold = null;
        if (holdCd is not null || holdDur is not null)
        {
            hold = new SkillVariant
            {
                Cd = holdCd ?? tapCd,
                Dur = holdDur ?? tapDur,
                DurFrom = HoldPressDurCharacters.Contains(canonicalName) && skillKey == "E" ? "press" : "release",
                Source = srcText,
            };
        }

        return new SkillEntry
        {
            Tap = tap,
            Hold = hold,
            NoHold = hold is null && !hasHoldAttr,
        };
    }

    private static List<(string Key, string Value)> ExtractAttrRows(JsonNode? attrNode)
    {
        var list = new List<(string Key, string Value)>();
        if (attrNode is null)
        {
            return list;
        }

        IEnumerable<JsonNode?> tables = attrNode is JsonArray arr ? arr : new[] { attrNode };
        foreach (var table in tables)
        {
            if (table?["row"] is not JsonArray rows)
            {
                continue;
            }

            foreach (var rowNode in rows)
            {
                if (rowNode is not JsonArray cells || cells.Count < 2)
                {
                    continue;
                }

                var key = StripHtml(cells[0]?.GetValue<string>() ?? "");
                if (key.Length == 0)
                {
                    continue;
                }

                // 优先取 LV10（索引 10），不足或为空则取最后一个非空等级列
                string val = "";
                if (cells.Count > 10)
                {
                    val = StripHtml(cells[10]?.GetValue<string>() ?? "");
                }

                if (val.Length == 0)
                {
                    for (var i = cells.Count - 1; i >= 1; i--)
                    {
                        var candidate = StripHtml(cells[i]?.GetValue<string>() ?? "");
                        if (candidate.Length > 0 && candidate != "-" && !candidate.Contains("命之座", StringComparison.Ordinal))
                        {
                            val = candidate;
                            break;
                        }
                    }
                }

                if (val.Length > 0)
                {
                    list.Add((key, val));
                }
            }
        }

        return list;
    }

    private static List<double> ExtractSeconds(string text)
    {
        var nums = new List<double>();
        foreach (Match m in NumberRegex().Matches(text))
        {
            if (double.TryParse(m.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && v > 0 && v <= 300)
            {
                nums.Add(Math.Round(v, 2));
            }
        }

        return nums;
    }

    private static string StripHtml(string html)
    {
        if (string.IsNullOrEmpty(html))
        {
            return "";
        }

        var plain = HtmlTagRegex().Replace(html, " ");
        plain = WebUtility.HtmlDecode(plain);
        return WhitespaceRegex().Replace(plain, " ").Trim();
    }

    // ── 网络请求 ────────────────────────────────────────────────────────────────

    public static async Task<List<ChannelEntry>?> FetchChannelListAsync(int channelId, CancellationToken ct)
    {
        var json = await GetJsonAsync(ChannelListApi + channelId, ct);
        if (json is null || json["retcode"]?.GetValue<int>() != 0)
        {
            return null;
        }

        var result = new List<ChannelEntry>();
        var listArr = json["data"]?["list"] as JsonArray;
        if (listArr is null || listArr.Count == 0)
        {
            return result;
        }

        var items = listArr[0]?["list"] as JsonArray;
        if (items is null)
        {
            return result;
        }

        var extKey = $"c_{channelId}";
        foreach (var item in items)
        {
            var id = item?["content_id"]?.ToString()?.Trim() ?? "";
            var title = (item?["title"]?.GetValue<string>() ?? "").Trim();
            if (id.Length == 0 || title.Length == 0)
            {
                continue;
            }

            var tags = ExtractFilterTags(item?["ext"]?.GetValue<string>(), extKey);
            result.Add(new ChannelEntry(id, title, tags));
        }

        return result;
    }

    public static IReadOnlyList<string> ExtractFilterTags(string? extJson, string channelKey)
    {
        if (string.IsNullOrWhiteSpace(extJson))
        {
            return Array.Empty<string>();
        }

        try
        {
            var extNode = JsonNode.Parse(extJson);
            var text = extNode?[channelKey]?["filter"]?["text"]?.GetValue<string>();
            if (string.IsNullOrWhiteSpace(text))
            {
                return Array.Empty<string>();
            }

            if (JsonNode.Parse(text) is JsonArray arr)
            {
                var list = new List<string>(arr.Count);
                foreach (var n in arr)
                {
                    var s = n?.GetValue<string>()?.Trim();
                    if (!string.IsNullOrEmpty(s))
                    {
                        list.Add(s);
                    }
                }

                return list;
            }
        }
        catch
        {
            // ext 缺失或格式异常时返回空标签集
        }

        return Array.Empty<string>();
    }

    public static async Task<JsonNode?> FetchEntryPageAsync(string contentId, CancellationToken ct)
    {
        var json = await GetJsonAsync(EntryPageApi + Uri.EscapeDataString(contentId), ct);
        return json is not null && json["retcode"]?.GetValue<int>() == 0 ? json : null;
    }

    private static async Task<JsonNode?> GetJsonAsync(string url, CancellationToken ct)
    {
        for (var attempt = 1; attempt <= 3; attempt++)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                using var resp = await Client.GetAsync(url, ct);
                if (!resp.IsSuccessStatusCode)
                {
                    await Task.Delay(500 * attempt, ct);
                    continue;
                }

                var body = await resp.Content.ReadAsStringAsync(ct);
                if (string.IsNullOrWhiteSpace(body))
                {
                    await Task.Delay(500 * attempt, ct);
                    continue;
                }

                return JsonNode.Parse(body);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch
            {
                if (attempt < 3)
                {
                    await Task.Delay(500 * attempt, ct);
                }
            }
        }

        return null;
    }

    // ── 元数据缓存（obc-meta.json） ─────────────────────────────────────────────

    public static ObcMeta LoadMeta(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                var parsed = JsonSerializer.Deserialize<ObcMeta>(File.ReadAllText(path));
                if (parsed is not null)
                {
                    parsed.CharacterIds ??= new Dictionary<string, string>(StringComparer.Ordinal);
                    parsed.ArtifactSetIds ??= new HashSet<string>(StringComparer.Ordinal);
                    return parsed;
                }
            }
        }
        catch
        {
        }

        return new ObcMeta();
    }

    public static void SaveMeta(string path, ObcMeta meta)
    {
        try
        {
            var json = JsonSerializer.Serialize(meta, new JsonSerializerOptions
            {
                WriteIndented = true,
                Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
            });
            File.WriteAllText(path, json);
        }
        catch
        {
        }
    }

    private static (string TapDesc, string HoldDesc) SplitTapHoldDesc(string desc)
    {
        if (string.IsNullOrEmpty(desc))
        {
            return ("", "");
        }

        // 查找独立的「点按」与「长按」分段标题（避免误命中开头总述「依据点按、长按…」）
        var holdIdx = desc.LastIndexOf("长按", StringComparison.Ordinal);
        if (holdIdx < 0)
        {
            return ("", "");
        }

        var tapIdx = desc.LastIndexOf("点按", holdIdx, StringComparison.Ordinal);
        if (tapIdx < 0 || holdIdx - tapIdx < 6)
        {
            return ("", "");
        }

        return (desc[tapIdx..holdIdx], desc[holdIdx..]);
    }

    private static bool MatchesSection(string section, string stem)
    {
        if (stem.Length < 2)
        {
            return false;
        }

        if (section.Contains(stem, StringComparison.Ordinal))
        {
            return true;
        }

        // 支持「荣耀加护」匹配描述中的「荣耀」
        if (stem.Length >= 4 && section.Contains(stem[..2], StringComparison.Ordinal))
        {
            return true;
        }

        return false;
    }

    [GeneratedRegex(@"(持续时间|存在时间|最长持续时间|最大持续时间)$")]
    private static partial Regex DurKeywordRegex();

    [GeneratedRegex(@"^旅行者[·・/](\S+)$")]
    private static partial Regex TravelerDotRegex();

    [GeneratedRegex(@"【动物】$")]
    private static partial Regex AnimalSuffixRegex();

    [GeneratedRegex(@"<[^>]+>")]
    private static partial Regex HtmlTagRegex();

    [GeneratedRegex(@"\s+")]
    private static partial Regex WhitespaceRegex();

    [GeneratedRegex(@"\d+(?:\.\d+)?")]
    private static partial Regex NumberRegex();
}
