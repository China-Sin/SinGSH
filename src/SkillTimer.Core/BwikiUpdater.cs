using System.Globalization;
using System.Net;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace SkillTimer.Core;

/// <summary>
/// 客户端直连 BWIKI MediaWiki API 的增量数据更新器（路线 B）：
/// 两阶段执行：① <see cref="ScanAsync"/> 只读扫描并返回待新增的角色与物品清单（不改配置）；
/// ② 用户确认后调用 <see cref="Apply"/> 原子写入 characters.json 与 builtin-items.json。
/// 本地维护 <c>bwiki-checked.json</c> 记住已排查过的非角色/非采集词条，避免重复向 BWIKI 发批量请求触发限流。
/// </summary>
public static partial class BwikiUpdater
{
    public const string CheckedCacheFileName = "bwiki-checked.json";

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

    private sealed class CheckedCache
    {
        public HashSet<string> NonChars { get; set; } = new(StringComparer.Ordinal);
        public HashSet<string> NonItems { get; set; } = new(StringComparer.Ordinal);
    }

    private sealed record ApiResponse(JsonNode? Json, bool RateLimited, string? Error);

    private const string ApiBase = "https://wiki.biligame.com/ys/api.php?";
    private const string UserAgent = "Mozilla/5.0 (SkillTimer data sync)";
    private const int BatchSize = 8;
    private const int BatchGapMs = 2500;
    private const int ListGapMs = 2000;

    private static readonly HashSet<string> ExcludedItems = new(StringComparer.Ordinal)
    {
        "蝴蝶翅膀",
        "晶核",
    };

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
        return client;
    }

    /// <summary>第一阶段：联网增量扫描，只读不改配置，返回待确认的新角色与新物品。</summary>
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
        var anyRateLimited = false;

        var dir = Path.GetDirectoryName(Path.GetFullPath(configPath)) ?? ".";
        var cachePath = Path.Combine(dir, CheckedCacheFileName);
        var cache = LoadCache(cachePath);
        var cacheDirty = false;

        try
        {
            // ── 1. 增量检查新角色 ───────────────────────────────────────────────
            progress?.Report("正在从 BWIKI 获取角色列表…");
            var charResp = await FetchPageLinksAsync("角色", ct);
            if (charResp.Links is null)
            {
                var err = charResp.RateLimited
                    ? "BWIKI 网关暂时限流（请等 1~2 分钟后再点更新）。"
                    : $"无法连接 BWIKI（{charResp.Error ?? "网络超时"}），请检查网络或代理设置。";
                return new ScanResult(false, addedChars, addedElements, addedItems,
                    0, 0, 0, charResp.RateLimited, null, err);
            }

            var existingResolved = new HashSet<string>(existingCharacters, StringComparer.Ordinal);
            foreach (var c in existingCharacters)
            {
                existingResolved.Add(CharacterNames.Resolve(c));
            }

            var candidateChars = new List<string>();
            foreach (var t in charResp.Links.Distinct(StringComparer.Ordinal))
            {
                if (string.IsNullOrWhiteSpace(t)
                    || NonCharTitleRegex().IsMatch(t)
                    || existingResolved.Contains(t)
                    || existingResolved.Contains(CharacterNames.Resolve(t)))
                {
                    continue;
                }

                if (cache.NonChars.Contains(t))
                {
                    skippedByCache++;
                    continue;
                }

                candidateChars.Add(t);
            }

            if (candidateChars.Count > 0)
            {
                progress?.Report($"发现 {candidateChars.Count} 个未检查的角色候选词条，正在校验…");
                var totalBatches = (candidateChars.Count + BatchSize - 1) / BatchSize;
                for (var i = 0; i < candidateChars.Count; i += BatchSize)
                {
                    ct.ThrowIfCancellationRequested();
                    var batch = candidateChars.Skip(i).Take(BatchSize).ToList();
                    var batchNo = i / BatchSize + 1;
                    progress?.Report($"正在校验新角色（{batchNo}/{totalBatches} 批，已发现 {addedChars.Count} 名）…");

                    var batchResp = await FetchWikitextBatchAsync(batch, ct);
                    if (batchResp.Pages is null)
                    {
                        if (batchResp.RateLimited)
                        {
                            anyRateLimited = true;
                            warnings.Add("BWIKI 触发限流，已提前结束本轮角色校验（已查过的已缓存，1~2 分钟后重点会接着查）");
                            break;
                        }

                        warnings.Add($"角色第 {batchNo} 批请求失败，已跳过");
                        continue;
                    }

                    foreach (var title in batch)
                    {
                        checkedCharPages++;
                        batchResp.Pages.TryGetValue(title, out var text);
                        if (string.IsNullOrWhiteSpace(text) || !text.Contains("{{天赋技能", StringComparison.Ordinal))
                        {
                            if (ShouldCacheAsNonCharacter(text))
                            {
                                cache.NonChars.Add(title);
                                cacheDirty = true;
                            }

                            continue;
                        }

                        var parsed = ParseCharacterSkills(title, text);
                        if (parsed is not null && parsed.Count > 0)
                        {
                            addedChars[title] = parsed;
                            var elem = ParseElement(text);
                            if (!string.IsNullOrEmpty(elem))
                            {
                                addedElements[title] = elem;
                            }
                        }
                        // 页面已含 {{天赋技能 但解析不到冷却/持续数值（典型场景：BWIKI 新角色刚建好骨架页、
                        // 数值尚未填写）：绝不写入 cache.NonChars，避免后续 BWIKI 补全数值后被永久缓存跳过。
                    }

                    if (i + BatchSize < candidateChars.Count)
                    {
                        await Task.Delay(BatchGapMs, ct);
                    }
                }
            }

            // ── 2. 增量检查新物品（直接读「材料图鉴」单页，已含食材/材料/培养素材子分类）────
            var itemsPath = Path.Combine(dir, AutoPickDefaults.ExternalFileName);
            AutoPickDefaults.LoadExternal(itemsPath);
            var existingItems = new HashSet<string>(AutoPickDefaults.Names, StringComparer.Ordinal);

            var candidateItems = new List<string>();
            var seenItemTitle = new HashSet<string>(StringComparer.Ordinal);

            if (!anyRateLimited)
            {
                ct.ThrowIfCancellationRequested();
                await Task.Delay(ListGapMs, ct);
                progress?.Report("正在获取材料图鉴（含食材 / 材料 / 角色与武器培养素材）…");
                var catResp = await FetchMaterialCatalogAsync(ct);
                if (catResp.Names is null)
                {
                    if (catResp.RateLimited)
                    {
                        anyRateLimited = true;
                        warnings.Add("获取材料图鉴时触发 BWIKI 限流，已提前结束");
                    }
                    else
                    {
                        warnings.Add("获取材料图鉴失败");
                    }
                }
                else
                {
                    foreach (var m in catResp.Names)
                    {
                        if (string.IsNullOrWhiteSpace(m)
                            || existingItems.Contains(m)
                            || ExcludedItems.Contains(m)
                            || !seenItemTitle.Add(m))
                        {
                            continue;
                        }

                        if (cache.NonItems.Contains(m))
                        {
                            skippedByCache++;
                            continue;
                        }

                        candidateItems.Add(m);
                    }
                }
            }

            // 单轮最多查 64 条新候选（8 批），既能秒查完大版本新增，又绝不把 BWIKI 网关打爆
            const int MaxItemCandidatesPerRun = 64;
            if (candidateItems.Count > MaxItemCandidatesPerRun)
            {
                warnings.Add($"待排查词条共 {candidateItems.Count} 条，本轮先查前 {MaxItemCandidatesPerRun} 条（已查项会自动缓存，稍后再点可继续）");
                candidateItems = candidateItems.Take(MaxItemCandidatesPerRun).ToList();
            }

            if (!anyRateLimited && candidateItems.Count > 0)
            {
                var totalBatches = (candidateItems.Count + BatchSize - 1) / BatchSize;
                for (var i = 0; i < candidateItems.Count; i += BatchSize)
                {
                    ct.ThrowIfCancellationRequested();
                    var batch = candidateItems.Skip(i).Take(BatchSize).ToList();
                    var batchNo = i / BatchSize + 1;
                    progress?.Report($"正在校验新物品来源（{batchNo}/{totalBatches} 批，已命中 {addedItems.Count} 件）…");

                    var batchResp = await FetchWikitextBatchAsync(batch, ct);
                    if (batchResp.Pages is null)
                    {
                        if (batchResp.RateLimited)
                        {
                            anyRateLimited = true;
                            warnings.Add("BWIKI 触发限流，已提前结束本轮物品校验（已查项已缓存，1~2 分钟后再点会接着查）");
                            break;
                        }

                        warnings.Add($"物品第 {batchNo} 批请求失败，已跳过");
                        continue;
                    }

                    foreach (var title in batch)
                    {
                        checkedItemPages++;
                        batchResp.Pages.TryGetValue(title, out var text);
                        var parsed = ParsePickableItem(title, text ?? "");
                        if (parsed is { } item
                            && !existingItems.Contains(item.Name)
                            && !ExcludedItems.Contains(item.Name))
                        {
                            existingItems.Add(item.Name);
                            addedItems.Add(item);
                        }
                        else
                        {
                            cache.NonItems.Add(title);
                            cacheDirty = true;
                        }
                    }

                    if (i + BatchSize < candidateItems.Count)
                    {
                        await Task.Delay(BatchGapMs, ct);
                    }
                }
            }

            // ── 3. 增量检查生物图鉴「其他」分类（单次请求，含晶蝶/蛙/蟹/蜥/鳗/虫等全部 F 拾取生物）────
            if (!anyRateLimited)
            {
                ct.ThrowIfCancellationRequested();
                await Task.Delay(ListGapMs, ct);
                progress?.Report("正在获取生物图鉴（其他分类）…");
                var bioResp = await FetchOtherCreaturesAsync(ct);
                if (bioResp.Names is null)
                {
                    if (bioResp.RateLimited)
                    {
                        anyRateLimited = true;
                        warnings.Add("获取生物图鉴时触发 BWIKI 限流，已跳过");
                    }
                    else
                    {
                        warnings.Add("获取生物图鉴失败");
                    }
                }
                else
                {
                    foreach (var bioName in bioResp.Names)
                    {
                        if (!string.IsNullOrWhiteSpace(bioName)
                            && !existingItems.Contains(bioName)
                            && !ExcludedItems.Contains(bioName))
                        {
                            existingItems.Add(bioName);
                            addedItems.Add(new ItemCandidate(bioName, "生物图鉴·其他"));
                        }
                    }
                }
            }

            if (cacheDirty)
            {
                SaveCache(cachePath, cache);
            }

            progress?.Report($"扫描完成（检查角色 {checkedCharPages} 页、物品 {checkedItemPages} 页，缓存跳过 {skippedByCache} 条）。");
            return new ScanResult(
                true,
                addedChars,
                addedElements,
                addedItems.OrderBy(x => x.Name, StringComparer.Ordinal).ToList(),
                checkedCharPages,
                checkedItemPages,
                skippedByCache,
                anyRateLimited,
                warnings.Count > 0 ? string.Join("；", warnings) : null,
                null);
        }
        catch (OperationCanceledException)
        {
            if (cacheDirty)
            {
                SaveCache(cachePath, cache);
            }

            return new ScanResult(false, addedChars, addedElements, addedItems,
                checkedCharPages, checkedItemPages, skippedByCache, anyRateLimited, null, "已取消扫描。");
        }
        catch (Exception e)
        {
            if (cacheDirty)
            {
                SaveCache(cachePath, cache);
            }

            return new ScanResult(false, addedChars, addedElements, addedItems,
                checkedCharPages, checkedItemPages, skippedByCache, anyRateLimited, null, "扫描出错：" + e.Message);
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
            // 若这些新物品原本在用户的手动白名单里，自动清理手动重复项（完成转正）
            _ = ConfigWriter.PruneManualWhitelistFile(configPath, names);
        }

        return new ApplyResult(true, addedCharCount, addedItemCount, null);
    }

    private static CheckedCache LoadCache(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                var parsed = JsonSerializer.Deserialize<CheckedCache>(File.ReadAllText(path));
                if (parsed is not null)
                {
                    parsed.NonChars ??= new HashSet<string>(StringComparer.Ordinal);
                    parsed.NonItems ??= new HashSet<string>(StringComparer.Ordinal);
                    return parsed;
                }
            }
        }
        catch
        {
            // 缓存损坏时重建，不影响主流程
        }

        return new CheckedCache();
    }

    private static void SaveCache(string path, CheckedCache cache)
    {
        try
        {
            var json = JsonSerializer.Serialize(cache, new JsonSerializerOptions
            {
                WriteIndented = false,
                Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
            });
            File.WriteAllText(path, json);
        }
        catch
        {
            // 缓存写失败不影响本次结果
        }
    }

    // ── BWIKI API 请求 ──────────────────────────────────────────────────────────

    private static async Task<ApiResponse> ApiGetAsync(string query, CancellationToken ct)
    {
        var url = ApiBase + query;
        var lastRateLimited = false;
        string? lastError = null;

        for (var attempt = 1; attempt <= 3; attempt++)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                using var resp = await Client.GetAsync(url, ct);
                var code = (int)resp.StatusCode;
                if (code is 429 or 503 or 567)
                {
                    lastRateLimited = true;
                    lastError = $"HTTP {code}";
                    await Task.Delay(4000 * attempt, ct);
                    continue;
                }

                var body = await resp.Content.ReadAsStringAsync(ct);
                if (string.IsNullOrWhiteSpace(body))
                {
                    lastError = "空响应";
                    await Task.Delay(2500 * attempt, ct);
                    continue;
                }

                if (!body.TrimStart().StartsWith('{'))
                {
                    // BWIKI 网关限流时会回 HTTP 200 的 HTML 验证/限流页
                    lastRateLimited = true;
                    lastError = "网关返回 HTML（限流）";
                    await Task.Delay(4000 * attempt, ct);
                    continue;
                }

                var node = JsonNode.Parse(body);
                if (node?["error"] is { } errNode)
                {
                    return new ApiResponse(null, false, errNode["info"]?.GetValue<string>() ?? "API 返回错误");
                }

                return new ApiResponse(node, false, null);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception e)
            {
                lastError = e.Message;
                if (attempt < 3)
                {
                    await Task.Delay(2000 * attempt, ct);
                }
            }
        }

        return new ApiResponse(null, lastRateLimited, lastError);
    }

    private static async Task<(List<string>? Links, bool RateLimited, string? Error)> FetchPageLinksAsync(
        string title, CancellationToken ct)
    {
        // 使用 action=parse 实时解析页面渲染后的链接（BWIKI「角色」页通过 SMW #ask 动态生成列表，
        // action=query&prop=links 读静态 pagelinks 缓存表会导致刚上架的新角色长时间刷不出来）。
        var resp = await ApiGetAsync(
            "action=parse&page=" + Uri.EscapeDataString(title)
            + "&prop=links&formatversion=2&format=json", ct);
        var result = ParsePageLinksResponse(resp.Json);
        if (result is null)
        {
            return (null, resp.RateLimited, resp.Error);
        }

        return (result, false, null);
    }

    public static List<string>? ParsePageLinksResponse(JsonNode? json)
    {
        if (json?["parse"]?["links"] is not JsonArray links)
        {
            return null;
        }

        var result = new List<string>();
        foreach (var l in links)
        {
            if (l is not JsonObject obj)
            {
                continue;
            }

            if ((obj["ns"]?.GetValue<int>() ?? -1) != 0)
            {
                continue;
            }

            // 仅收录已建页的词条，跳过尚未创建的红链（formatversion=2 为 bool true，v1 为存在 "" 键）
            if (!obj.TryGetPropertyValue("exists", out var existsNode))
            {
                continue;
            }

            if (existsNode is JsonValue ev && ev.TryGetValue<bool>(out var b) && !b)
            {
                continue;
            }

            var t = obj["title"]?.GetValue<string>() ?? obj["*"]?.GetValue<string>();
            if (!string.IsNullOrWhiteSpace(t))
            {
                result.Add(t);
            }
        }

        return result;
    }

    /// <summary>
    /// 仅当页面已有正文且明确不含 {{天赋技能 模板时，才将其记入 NonChars 永久跳过缓存；
    /// 空文本或已含 {{天赋技能 但数值暂未填写的新角色骨架页均不缓存，待 BWIKI 补全后可自动拉取。
    /// </summary>
    public static bool ShouldCacheAsNonCharacter(string? wikitext)
        => !string.IsNullOrWhiteSpace(wikitext)
           && !wikitext.Contains("{{天赋技能", StringComparison.Ordinal);

    private static async Task<(List<string>? Names, bool RateLimited, string? Error)> FetchMaterialCatalogAsync(
        CancellationToken ct)
    {
        var resp = await ApiGetAsync(
            "action=parse&page=" + Uri.EscapeDataString("材料图鉴") + "&prop=text&format=json", ct);
        var html = resp.Json?["parse"]?["text"]?["*"]?.GetValue<string>();
        if (string.IsNullOrEmpty(html))
        {
            return (null, resp.RateLimited, resp.Error);
        }

        var result = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (Match m in MaterialCatalogItemRegex().Matches(html))
        {
            var name = WebUtility.HtmlDecode(m.Groups[1].Value).Trim();
            if (name.Length > 0 && seen.Add(name))
            {
                result.Add(name);
            }
        }

        return (result, false, null);
    }

    private static async Task<(Dictionary<string, string>? Pages, bool RateLimited, string? Error)> FetchWikitextBatchAsync(
        IReadOnlyList<string> titles, CancellationToken ct)
    {
        var joined = string.Join("%7C", titles.Select(Uri.EscapeDataString));
        var resp = await ApiGetAsync(
            "action=query&prop=revisions&rvprop=content&rvslots=main&formatversion=2&redirects=1&format=json&titles="
            + joined, ct);
        if (resp.Json?["query"]?["pages"] is not JsonArray pages)
        {
            return (null, resp.RateLimited, resp.Error);
        }

        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var p in pages)
        {
            var title = p?["title"]?.GetValue<string>();
            if (string.IsNullOrWhiteSpace(title))
            {
                continue;
            }

            var content = p?["revisions"]?[0]?["slots"]?["main"]?["content"]?.GetValue<string>() ?? "";
            map[title] = content;
        }

        return (map, false, null);
    }

    private static async Task<(List<string>? Names, bool RateLimited, string? Error)> FetchOtherCreaturesAsync(
        CancellationToken ct)
    {
        var resp = await ApiGetAsync(
            "action=parse&page=" + Uri.EscapeDataString("生物图鉴") + "&prop=text&format=json", ct);
        var html = resp.Json?["parse"]?["text"]?["*"]?.GetValue<string>();
        if (string.IsNullOrEmpty(html))
        {
            return (null, resp.RateLimited, resp.Error);
        }

        var start = OtherSectionStartRegex().Match(html);
        if (!start.Success)
        {
            return (null, false, "生物图鉴页面未找到「其他」章节");
        }

        var rest = html[(start.Index + start.Length)..];
        var end = NextHeadingRegex().Match(rest);
        var section = end.Success ? rest[..end.Index] : rest;

        var result = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (Match m in TujianTitleRegex().Matches(section))
        {
            var name = WebUtility.HtmlDecode(m.Groups[1].Value).Trim();
            if (name.Length > 0 && seen.Add(name))
            {
                result.Add(name);
            }
        }

        return (result, false, null);
    }

    // ── Wikitext 解析（与 tools/fetch-chars.mjs & fetch-items.mjs 保持一致）──────

    private sealed class TalentBlock
    {
        public string Name { get; set; } = "";
        public Dictionary<string, Dictionary<string, string>> Props { get; } = new(StringComparer.Ordinal);
    }

    private sealed record SecProp(string Num, string Label, double First, double Last, int Stages, string Raw);

    internal static Dictionary<string, SkillEntry>? ParseCharacterSkills(string name, string wikitext)
    {
        var blocks = ExtractTalentBlocks(wikitext);
        if (blocks.Count == 0)
        {
            return null;
        }

        var eBlock = blocks.FirstOrDefault(b => ClassifyBlock(b) == "E");
        var qBlock = blocks.FirstOrDefault(b => ClassifyBlock(b) == "Q");

        var result = new Dictionary<string, SkillEntry>(StringComparer.Ordinal);
        if (eBlock is not null)
        {
            var entry = BuildSkillEntry(name, eBlock);
            if (entry.Tap is { HasAny: true } || entry.Hold is { HasAny: true })
            {
                result["E"] = entry;
            }
        }

        if (qBlock is not null)
        {
            var entry = BuildSkillEntry(name, qBlock);
            if (entry.Tap is { HasAny: true } || entry.Hold is { HasAny: true })
            {
                result["Q"] = entry;
            }
        }

        return result.Count > 0 ? result : null;
    }

    internal static string? ParseElement(string wikitext)
    {
        var m = ElementFieldRegex().Match(wikitext);
        if (!m.Success)
        {
            return null;
        }

        var raw = m.Groups[1].Value.Trim();
        foreach (var elem in new[] { "风", "岩", "雷", "草", "水", "火", "冰" })
        {
            if (raw.Contains(elem, StringComparison.Ordinal))
            {
                return elem;
            }
        }

        return null;
    }

    internal static ItemCandidate? ParsePickableItem(string title, string wikitext)
    {
        if (!wikitext.Contains("{{素材图鉴", StringComparison.Ordinal))
        {
            return null;
        }

        var name = ExtractTemplateField(wikitext, "名称");
        if (string.IsNullOrWhiteSpace(name))
        {
            name = title;
        }

        var source = ExtractTemplateField(wikitext, "来源");
        if (string.IsNullOrWhiteSpace(source))
        {
            return null;
        }

        var tags = new List<string>();
        if (GatherSourceRegex().IsMatch(source)) tags.Add("采集");
        if (DropSourceRegex().IsMatch(source)) tags.Add("怪物掉落");
        if (source.Contains("宝箱", StringComparison.Ordinal)) tags.Add("宝箱");

        return tags.Count > 0 ? new ItemCandidate(name.Trim(), string.Join("/", tags)) : null;
    }

    private static string ExtractTemplateField(string text, string fieldName)
    {
        var m = Regex.Match(text, $@"^\|{Regex.Escape(fieldName)}=([\s\S]*?)(?=\n\||\n\}})", RegexOptions.Multiline);
        return m.Success ? m.Groups[1].Value.Trim() : "";
    }

    private static List<TalentBlock> ExtractTalentBlocks(string text)
    {
        var blocks = new List<TalentBlock>();
        TalentBlock? current = null;

        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Trim();
            if (line.StartsWith("{{天赋技能", StringComparison.Ordinal))
            {
                current = new TalentBlock();
                blocks.Add(current);
                continue;
            }

            if (line == "}}" || line.StartsWith("|}", StringComparison.Ordinal))
            {
                current = null;
                continue;
            }

            if (current is null)
            {
                continue;
            }

            var nm = SkillNameRegex().Match(line);
            if (nm.Success)
            {
                current.Name = nm.Groups[1].Value.Trim();
                continue;
            }

            var lb = PropLabelRegex().Match(line);
            if (lb.Success)
            {
                current.Props[lb.Groups[1].Value] = new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["标签"] = lb.Groups[2].Value.Trim(),
                };
                continue;
            }

            var lv = PropLvRegex().Match(line);
            if (lv.Success && current.Props.TryGetValue(lv.Groups[1].Value, out var dict))
            {
                dict["LV" + lv.Groups[2].Value] = lv.Groups[3].Value.Trim();
            }
        }

        return blocks.Where(b => b.Props.Count > 0).ToList();
    }

    private static string ClassifyBlock(TalentBlock b)
    {
        var labels = b.Props.Values.Select(p => p.GetValueOrDefault("标签", "")).ToList();
        if (labels.Any(l => l.Contains("元素能量", StringComparison.Ordinal))) return "Q";
        if (labels.Any(l => AttackLabelRegex().IsMatch(l)) && !labels.Any(l => l.Contains("冷却", StringComparison.Ordinal))) return "A";
        if (labels.Any(l => l.Contains("冷却", StringComparison.Ordinal))) return "E";
        return "?";
    }

    private static List<SecProp> ExtractSecondsProps(TalentBlock b, bool isCd)
    {
        var outList = new List<SecProp>();
        foreach (var (key, entry) in b.Props)
        {
            var label = entry.GetValueOrDefault("标签", "").Trim();
            if (label.Length == 0) continue;
            if (isCd ? !label.Contains("冷却", StringComparison.Ordinal) : !DurLabelRegex().IsMatch(label)) continue;

            var raw = entry.GetValueOrDefault("LV10")
                      ?? entry.GetValueOrDefault("LV9")
                      ?? entry.GetValueOrDefault("LV1");
            if (string.IsNullOrWhiteSpace(raw)) continue;

            var nums = ParseSecondsList(raw);
            if (nums is null || nums.Count == 0) continue;
            outList.Add(new SecProp(key, label, nums[0], nums[^1], nums.Count, raw));
        }

        return outList;
    }

    private static List<double>? ParseSecondsList(string raw)
    {
        var s = raw.Trim();
        if (!s.EndsWith('秒') || NonDurationUnitRegex().IsMatch(s))
        {
            return null;
        }

        var nums = new List<double>();
        foreach (Match m in NumberRegex().Matches(s))
        {
            if (double.TryParse(m.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var v))
            {
                nums.Add(v);
            }
        }

        return nums.Count > 0 ? nums : null;
    }

    private static (SecProp? Tap, SecProp? Hold) PickTapHold(List<SecProp> props)
    {
        var useful = props.Where(p => !NoiseLabelRegex().IsMatch(p.Label)).ToList();
        var tap = useful.Where(p => TapLabelRegex().IsMatch(p.Label)).ToList();
        var hold = useful.Where(p => p.Label.Contains("长按", StringComparison.Ordinal)).ToList();
        var plain = useful.Where(p => !TapHoldBeforeRegex().IsMatch(p.Label)).ToList();
        var after = plain.Where(p => p.Label.Contains("加强后", StringComparison.Ordinal)).ToList();
        var before = useful.Where(p => p.Label.Contains("加强前", StringComparison.Ordinal)).ToList();

        var generic = (after.Count > 0 ? after : plain.Count > 0 ? plain : before)
            .OrderBy(p => p.Stages == 1 ? 0 : 1)
            .ToList();

        return (tap.Count > 0 ? tap[0] : generic.FirstOrDefault(), hold.FirstOrDefault());
    }

    private static SkillEntry BuildSkillEntry(string charName, TalentBlock block)
    {
        var (cdTap, cdHold) = PickTapHold(ExtractSecondsProps(block, isCd: true));
        var (durTap, durHold) = PickTapHold(ExtractSecondsProps(block, isCd: false));

        var cdStages = cdTap is { Stages: > 1 } ? cdTap : null;
        var durStages = durTap is { Stages: > 1 } ? durTap : null;
        static double? HoldOf(SecProp? p) => p is null ? null : (p.Stages > 1 ? p.Last : p.First);

        var tapVariant = new SkillVariant
        {
            Cd = cdTap?.First,
            Dur = durTap?.First,
            Source = $"BWIKI {charName} {block.Name}",
        };

        var hasDistinctHold = cdHold is not null || durHold is not null || cdStages is not null || durStages is not null;
        SkillVariant? holdVariant = null;
        if (hasDistinctHold)
        {
            holdVariant = new SkillVariant
            {
                Cd = cdHold is not null ? HoldOf(cdHold) : (cdStages?.Last ?? cdTap?.First),
                Dur = durHold is not null ? HoldOf(durHold) : (durStages?.Last ?? durTap?.First),
                Source = $"BWIKI {charName} {block.Name}",
            };
        }

        return new SkillEntry
        {
            Tap = tapVariant.HasAny ? tapVariant : null,
            Hold = holdVariant is { HasAny: true } ? holdVariant : null,
            NoHold = !hasDistinctHold,
        };
    }

    [GeneratedRegex(@"创建新页面|模板|帮助|分类|首页|武器|圣遗物|怪物|NPC|任务|活动|深境螺旋|祈愿|版本|图鉴|列表|攻略|一览")]
    private static partial Regex NonCharTitleRegex();

    [GeneratedRegex(@"^\|技能名=(.+)$")]
    private static partial Regex SkillNameRegex();

    [GeneratedRegex(@"^\|属性(\d+)=(.*)$")]
    private static partial Regex PropLabelRegex();

    [GeneratedRegex(@"^\|属性(\d+)LV(\d+)=(.*)$")]
    private static partial Regex PropLvRegex();

    [GeneratedRegex(@"普攻|重击|下坠|坠地|一段伤害|二段伤害")]
    private static partial Regex AttackLabelRegex();

    [GeneratedRegex(@"持续|存在时间|停留时间|维持时间|生效时间")]
    private static partial Regex DurLabelRegex();

    [GeneratedRegex(@"%|生命值|攻击力|防御力|元素精通")]
    private static partial Regex NonDurationUnitRegex();

    [GeneratedRegex(@"\d+(?:\.\d+)?")]
    private static partial Regex NumberRegex();

    [GeneratedRegex(@"协同|攻击冷却|共鸣|触发|受击|重置")]
    private static partial Regex NoiseLabelRegex();

    [GeneratedRegex(@"点按|短按")]
    private static partial Regex TapLabelRegex();

    [GeneratedRegex(@"点按|短按|长按|加强前")]
    private static partial Regex TapHoldBeforeRegex();

    [GeneratedRegex(@"^\|[^=\n\r|]*(?:神之眼|元素|月之轮|属性)[^=\n\r|]*=([^\n\r|]+)", RegexOptions.Multiline)]
    private static partial Regex ElementFieldRegex();

    [GeneratedRegex(@"野外采集|采集获得|植物采集|采集")]
    private static partial Regex GatherSourceRegex();

    [GeneratedRegex(@"动物掉落|怪物掉落|普通怪物掉落|精英怪物掉落|首领掉落|[Bb]oss掉落|击败.*掉落")]
    private static partial Regex DropSourceRegex();

    [GeneratedRegex(@"<h4\b[^>]*>[\s\S]*?id=""其他""[\s\S]*?</h4>", RegexOptions.IgnoreCase)]
    private static partial Regex OtherSectionStartRegex();

    [GeneratedRegex(@"<h[234]\b", RegexOptions.IgnoreCase)]
    private static partial Regex NextHeadingRegex();

    [GeneratedRegex(@"class=""tujian-t"">([^<]+)<", RegexOptions.IgnoreCase)]
    private static partial Regex TujianTitleRegex();

    [GeneratedRegex(@"class=""ys-iconLBottom""[^>]*>\s*<a\b[^>]*title=""([^""]+)""", RegexOptions.IgnoreCase)]
    private static partial Regex MaterialCatalogItemRegex();
}
