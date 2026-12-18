using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace SinGSH.Core;

/// <summary>
/// 改配置里的 team，其余内容（127 个角色的数值表、注释键、顺序）原样保留。
/// 整份重排比正则替换安全：不会把 characters 段改坏。
/// </summary>
public static class ConfigWriter
{
    public sealed record Result(bool Ok, string Json, IReadOnlyList<string> Unknown, string? Error);

    private static readonly JsonSerializerOptions Pretty = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    /// <summary>整份角色数据快照序列化用：键名走 camelCase，和交付配置文件的写法保持一致。</summary>
    private static readonly JsonSerializerOptions SnapshotWrite = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    /// <summary>
    /// 所有写盘共用的锁。**读-改-写必须是一个整体**：自动识别队伍（线程池）和用户保存
    /// （UI 线程）会同时发生，各读一份旧 JSON 再各写回去，后写者会把前者的修改整段抹掉。
    /// 锁只覆盖文件操作，纯 Build* 方法不加锁（测试要直接调它们）。
    /// </summary>
    private static readonly object WriteGate = new();

    /// <summary>在写锁里完成一次「读配置 → 生成新 JSON → 原子替换」。
    /// 启用分离存储（存在 user-config.json / user-lists.json）时只写用户文件，绝不改动出厂 characters.json。</summary>
    private static Result WriteWithLock(string path, Func<string, Result> build)
    {
        lock (WriteGate)
        {
            if (!SplitStorage.IsActive(path))
            {
                var read = ReadOriginal(path);
                return read.Ok ? Save(path, read.Json, build(read.Json)) : read;
            }

            var baseRead = ReadOriginal(path);
            if (!baseRead.Ok)
            {
                return baseRead;
            }

            string merged;
            try
            {
                merged = SplitStorage.ComposeMergedJson(path);
            }
            catch (Exception e)
            {
                return new Result(false, "", [], $"读取用户配置失败：{e.Message}");
            }

            var built = build(merged);
            if (!built.Ok)
            {
                return built;
            }

            var saved = SplitStorage.SaveSplit(path, baseRead.Json, built.Json);
            return saved.Ok
                ? built
                : new Result(false, built.Json, built.Unknown, saved.Error);
        }
    }

    public static Result BuildTeamJson(string originalJson, IReadOnlyList<string> team, IReadOnlyCollection<string> knownCharacters)
    {
        JsonNode? node;
        try
        {
            node = JsonNode.Parse(originalJson);
        }
        catch (JsonException e)
        {
            return new Result(false, originalJson, [], $"配置文件不是合法 JSON，已放弃写入：{e.Message}");
        }

        if (node is not JsonObject root)
        {
            return new Result(false, originalJson, [], "配置顶层不是 JSON 对象，已放弃写入");
        }

        var names = team.Select(t => (t ?? "").Trim()).ToList();

        if (names.Count == 0 || names.All(string.IsNullOrEmpty))
        {
            return new Result(false, originalJson, [], "四个号位不能全空，至少留一个角色名");
        }

        var known = new HashSet<string>(knownCharacters, StringComparer.Ordinal);
        var unknown = names
            .Where(n => n.Length > 0 && !known.Contains(CharacterNames.Resolve(n)))
            .ToList();

        // 认不出的人**不许写进去**（0.7.27 回顾时发现的洞：以前只是"写完了再报 warning"）。
        // 真机日志 05:08 那条 `2号位「沃」在 characters 里没有条目` 就是这么进去的 ——
        // 那一格从此永远显示"无数据"，而用户以为程序算错了。宁可整次不写，也不要半份配置。
        if (unknown.Count > 0)
        {
            return new Result(false, originalJson, unknown,
                $"这几个名字在数值表里查不到：{string.Join("、", unknown)}（新出的角色要先更新数值表；旅行者要写成 水主/火主 这类）");
        }

        // 同一个人不能占两个号位（原神里也组不出来）。识别时两行被读成同一个名字是常见误判，
        // 以前会原样写进去，然后两个号位按同一个角色算冷却；这里直接整次拒写。
        var duplicates = names
            .Where(n => n.Length > 0)
            .GroupBy(CharacterNames.Resolve, StringComparer.Ordinal)
            .Where(g => g.Count() > 1)
            .Select(g => g.Key)
            .ToList();

        if (duplicates.Count > 0)
        {
            return new Result(false, originalJson, names,
                $"同一个角色不能占两个号位：{string.Join("、", duplicates)}（重新识别或手动改一下那一行）");
        }

        root["team"] = new JsonArray(names.Select(n => (JsonNode?)JsonValue.Create(n)).ToArray());

        return new Result(true, root.ToJsonString(Pretty), unknown, null);
    }

    /// <summary>先备份成 .bak，再写临时文件改名覆盖：中途崩溃也不会留下半份配置。</summary>
    public static Result WriteTeamFile(string path, IReadOnlyList<string> team, IReadOnlyCollection<string> knownCharacters)
        => WriteWithLock(path, json => BuildTeamJson(json, team, knownCharacters));

    /// <summary>
    /// 写 settings.travelerName / travelerElement（主角的名字是玩家自己起的，识别要靠它）。
    /// 和 team 那条一样：整份重排，characters 段原样保留。
    /// </summary>
    public static Result BuildTravelerJson(string originalJson, string name, string element)
    {
        JsonNode? node;
        try
        {
            node = JsonNode.Parse(originalJson);
        }
        catch (JsonException e)
        {
            return new Result(false, originalJson, [], $"配置文件不是合法 JSON，已放弃写入：{e.Message}");
        }

        if (node is not JsonObject root)
        {
            return new Result(false, originalJson, [], "配置顶层不是 JSON 对象，已放弃写入");
        }

        var trimmed = name.Trim();
        var elem = element.Trim();

        if (trimmed.Length == 0 && elem.Length == 0)
        {
            // 两个都空 = 明确取消设置，允许
        }
        else if (trimmed.Length == 0)
        {
            return new Result(false, originalJson, [], "要清掉元素就得连主角名字一起清（名字不能空着）");
        }
        else if (!CharacterNames.IsTravelerElement(elem))
        {
            return new Result(false, originalJson, [], $"元素「{elem}」不认识，只能是 {string.Join("/", CharacterNames.TravelerElements)} 之一");
        }

        if (root["settings"] is not JsonObject settings)
        {
            settings = new JsonObject();
            root["settings"] = settings;
        }

        settings["travelerName"] = trimmed;
        settings["travelerElement"] = elem;

        return new Result(true, root.ToJsonString(Pretty), [], null);
    }

    public static Result WriteTravelerFile(string path, string name, string element)
        => WriteWithLock(path, json => BuildTravelerJson(json, name, element));

    /// <summary>
    /// 一次把 team 和主角设置都写掉。识别弹框里用户可能同时回答「这行是主角」和「那行是香菱」，
    /// 分两次写会备份两份 .bak（第二份会盖掉第一份），出问题就回不到弹框之前了。
    /// </summary>
    public static Result WriteTeamAndTravelerFile(string path, IReadOnlyList<string> team, IReadOnlyCollection<string> knownCharacters,
        string travelerName, string travelerElement)
        => WriteWithLock(path, json =>
        {
            var withTraveler = BuildTravelerJson(json, travelerName, travelerElement);

            return withTraveler.Ok ? BuildTeamJson(withTraveler.Json, team, knownCharacters) : withTraveler;
        });

    private static Result ReadOriginal(string path)    {
        try
        {
            if (!File.Exists(path))
            {
                return new Result(false, "", [], $"配置文件不存在：{path}");
            }

            return new Result(true, File.ReadAllText(path), [], null);
        }
        catch (Exception e)
        {
            return new Result(false, "", [], $"读配置文件失败：{e.Message}");
        }
    }

    private static Result Save(string path, string original, Result built)
    {
        if (!built.Ok)
        {
            return built;
        }

        if (built.Json.Trim() == original.Trim())
        {
            return built;
        }

        string? temp = null;

        try
        {
            // 临时文件带 GUID：即使两个进程/两条路径同时写，也不会抢同一个 .new。
            temp = $"{path}.{Guid.NewGuid():N}.new";
            File.WriteAllText(temp, built.Json.TrimEnd() + Environment.NewLine);

            try
            {
                // Replace 一次完成「备份旧文件 + 原子替换」，不会出现 .bak 写好了但正文没换的中间态。
                File.Replace(temp, path, path + ".bak", ignoreMetadataErrors: true);
            }
            catch (FileNotFoundException)
            {
                // 目标文件不存在（极少见：第一次写盘）时 Replace 会抛，退回 Move。
                File.Move(temp, path);
            }
        }
        catch (Exception e)
        {
            return new Result(false, built.Json, built.Unknown, $"写入失败（原文件未改动）：{e.Message}");
        }
        finally
        {
            if (temp is not null && File.Exists(temp))
            {
                try
                {
                    File.Delete(temp);
                }
                catch
                {
                    // 删不掉临时文件不影响这次写入的结果
                }
            }
        }

        return built;
    }

    /// <summary>文件级操作（备份 / 回滚）的结果，和上面的 Result 分开：这类操作没有"生成的 JSON"。</summary>
    public sealed record FileResult(bool Ok, string? Path, string? Error);

    /// <summary>
    /// <summary>
    /// 写/改一条覆盖：overrides.角色.档 = { cd, dur, durFrom, note, cdLast, durLast }。
    /// 空字符串的项不写（不写 = 不覆盖）；「无」要写进去（它表示"明确不画这条"，和不覆盖是两回事）。
    /// cdLast/durLast 只给编辑窗恢复原值用（设成「无」前最后显示的数字），引擎不读。
    /// </summary>
    public static Result BuildOverrideJson(string originalJson, string character, string slot, string? cd, string? dur,
        string? durFrom, string? note, string? cdLast = null, string? durLast = null)
    {
        var (root, rootError) = ParseRoot(originalJson);

        if (root is null)
        {
            return new Result(false, originalJson, [], rootError);
        }

        var characters = root["characters"] as JsonObject;

        if (characters is null || !characters.ContainsKey(character))
        {
            return new Result(false, originalJson, [], $"characters 表里没有「{character}」，不写这条覆盖（写了也不会生效）");
        }

        var overrides = root["overrides"] as JsonObject ?? new JsonObject();
        var slots = overrides[character] as JsonObject ?? new JsonObject();

        // **在已有条目上合并，不能新建空对象整条替换**（2026-10-18 用户报的 bug）：
        // 「改 DUR 保存 → 再改 CD 保存 → DUR 又变回默认值」，勾「按下触发」也会把别的项抹掉。
        // 窗口只把**改动过的**字段传进来（没改的传 null），所以 null 必须理解成"这一项不动"；
        // 要整条退回原值请走「恢复默认」（BuildRemoveOverrideJson）。
        var hadExistingEntry = slots.ContainsKey(slot);
        var entry = slots[slot] as JsonObject ?? new JsonObject();

        if (!string.IsNullOrWhiteSpace(cd))
        {
            entry["cd"] = cd.Trim();
        }

        if (!string.IsNullOrWhiteSpace(dur))
        {
            entry["dur"] = dur.Trim();
        }

        if (!string.IsNullOrWhiteSpace(durFrom))
        {
            entry["durFrom"] = durFrom.Trim();
        }

        if (note is not null)
        {
            var trimmedNote = note.Trim();
            if (trimmedNote.Length > 0)
            {
                entry["note"] = trimmedNote;
            }
            else
            {
                entry.Remove("note");
            }
        }

        // 设成「无」时顺手记下最后显示的数字；写成普通数值时这两个键就不再需要。
        if (!string.IsNullOrWhiteSpace(cdLast))
        {
            entry["cdLast"] = cdLast.Trim();
        }
        else
        {
            entry.Remove("cdLast");
        }

        if (!string.IsNullOrWhiteSpace(durLast))
        {
            entry["durLast"] = durLast.Trim();
        }
        else
        {
            entry.Remove("durLast");
        }

        var clearedNote = note is not null && note.Trim().Length == 0;
        if (entry.Count == 0)
        {
            if (hadExistingEntry && clearedNote)
            {
                slots.Remove(slot);
                if (slots.Count == 0)
                {
                    overrides.Remove(character);
                }

                if (overrides.Count == 0)
                {
                    root.Remove("overrides");
                }
                else
                {
                    root["overrides"] = overrides;
                }

                return new Result(true, root.ToJsonString(Pretty), [], null);
            }

            return new Result(false, originalJson, [], "三项都是「保持原值」，没有要改的东西");
        }

        slots[slot] = entry;
        overrides[character] = slots;
        root["overrides"] = overrides;

        return new Result(true, root.ToJsonString(Pretty), [], null);
    }

    public static Result WriteOverrideFile(string path, string character, string slot, string? cd, string? dur,
        string? durFrom, string? note, string? cdLast = null, string? durLast = null)
        => WriteWithLock(path, json =>
            BuildOverrideJson(json, character, slot, cd, dur, durFrom, note, cdLast, durLast));

    /// <summary>删掉一条覆盖（= 该档回到 BWIKI 原值）。角色/档清空后连带删掉空对象，不留垃圾。</summary>
    public static Result BuildRemoveOverrideJson(string originalJson, string character, string slot)
    {
        var (root, rootError) = ParseRoot(originalJson);

        if (root is null)
        {
            return new Result(false, originalJson, [], rootError);
        }

        if (root["overrides"] is not JsonObject overrides || overrides[character] is not JsonObject slots)
        {
            return new Result(true, originalJson, [], null);
        }

        slots.Remove(slot);

        if (slots.Count == 0)
        {
            overrides.Remove(character);
        }
        else
        {
            overrides[character] = slots;
        }

        if (overrides.Count == 0)
        {
            root.Remove("overrides");
        }
        else
        {
            root["overrides"] = overrides;
        }

        return new Result(true, root.ToJsonString(Pretty), [], null);
    }

    public static Result WriteRemoveOverrideFile(string path, string character, string slot)
        => WriteWithLock(path, json => BuildRemoveOverrideJson(json, character, slot));

    /// <summary>
    /// 写「这个角色跟哪个技能」：trackSkill.角色 = "E" 或 "Q"。
    /// **写 E 等于删掉这条** —— E 是出厂默认，留在文件里只会让人以为"这条有什么特别的"（和"填回原值＝取消覆盖"同一条规矩）。
    /// 只认表里有的角色：写了不存在的名字，路由不会变，白白留一条垃圾。
    /// </summary>
    public static Result BuildTrackSkillJson(string originalJson, string character, string skill)
    {
        var (root, rootError) = ParseRoot(originalJson);

        if (root is null)
        {
            return new Result(false, originalJson, [], rootError);
        }

        var text = (skill ?? "").Trim().ToUpperInvariant();

        if (text is not ("E" or "Q"))
        {
            return new Result(false, originalJson, [], $"技能写成「{skill}」看不懂，只认 E 或 Q");
        }

        if (root["characters"] is not JsonObject characters || !characters.ContainsKey(character))
        {
            return new Result(false, originalJson, [], $"characters 表里没有「{character}」，不知道要给谁跟 {text}");
        }

        if (root["trackSkill"] is not JsonObject track)
        {
            track = new JsonObject();
        }

        track.Remove(character);

        if (text == "Q")
        {
            track[character] = "Q";
        }

        if (track.Count == 0)
        {
            root.Remove("trackSkill");
        }
        else
        {
            root["trackSkill"] = track;
        }

        return new Result(true, root.ToJsonString(Pretty), [], null);
    }

    public static Result WriteTrackSkillFile(string path, string character, string skill)
        => WriteWithLock(path, json => BuildTrackSkillJson(json, character, skill));

    /// <summary>
    /// 往 characters 表里加一个空角色（E/Q 都是空对象），供新角色先占位、再在数值窗里填覆盖值。
    /// element 非空时同时写 settings.customCharacterElements，双风共鸣才数得到这个新角色。
    /// 已存在时不重复建表；如果这次带了元素，就更新自定义元素。
    /// </summary>
    public static Result BuildAddCharacterJson(string originalJson, string character, string? element = null)
    {
        var (root, rootError) = ParseRoot(originalJson);

        if (root is null)
        {
            return new Result(false, originalJson, [], rootError);
        }

        var name = CharacterNames.Resolve(character ?? "").Trim();

        if (name.Length == 0)
        {
            return new Result(false, originalJson, [], "角色名不能为空");
        }

        var elem = (element ?? "").Trim();

        if (elem.Length > 0 && !CharacterNames.IsTravelerElement(elem))
        {
            return new Result(false, originalJson, [], $"元素「{elem}」不认识，只能是 {string.Join("/", CharacterNames.TravelerElements)} 之一");
        }

        if (root["characters"] is not JsonObject characters)
        {
            characters = new JsonObject();
            root["characters"] = characters;
        }

        var exists = characters.ContainsKey(name);

        if (!exists)
        {
            characters[name] = new JsonObject
            {
                ["E"] = new JsonObject(),
                ["Q"] = new JsonObject(),
            };
        }

        // 普通角色才需要自定义元素；旅行者/风 这种静态表里已有，且共鸣按 TravelerElement 数。
        if (elem.Length > 0 && !name.StartsWith("旅行者/", StringComparison.Ordinal))
        {
            if (root["settings"] is not JsonObject settings)
            {
                settings = new JsonObject();
                root["settings"] = settings;
            }

            if (settings["customCharacterElements"] is not JsonObject custom)
            {
                custom = new JsonObject();
                settings["customCharacterElements"] = custom;
            }

            custom[name] = elem;
        }
        else if (exists)
        {
            return new Result(true, originalJson, [], null);
        }

        return new Result(true, root.ToJsonString(Pretty), [], null);
    }

    public static Result WriteAddCharacterFile(string path, string character, string? element = null)
        => WriteWithLock(path, json => BuildAddCharacterJson(json, character, element));

    /// <summary>
    /// 删除手动添加的角色：characters、自定义元素、覆盖、trackSkill、长按输入名单一起清掉。
    /// 队伍里还在用这个名字时拒绝删除 —— 先让用户去队伍窗换人，避免留下空号位。
    /// </summary>
    public static Result BuildRemoveCharacterJson(string originalJson, string character)
    {
        var (root, rootError) = ParseRoot(originalJson);

        if (root is null)
        {
            return new Result(false, originalJson, [], rootError);
        }

        var name = CharacterNames.Resolve(character ?? "").Trim();
        var display = CharacterNames.Display(name);

        if (name.Length == 0)
        {
            return new Result(false, originalJson, [], "角色名不能为空");
        }

        if (root["characters"] is not JsonObject characters || !characters.ContainsKey(name))
        {
            return new Result(false, originalJson, [], $"characters 表里没有「{name}」");
        }

        if (root["team"] is JsonArray team)
        {
            foreach (var node in team)
            {
                var t = node?.GetValue<string>()?.Trim() ?? "";

                if (t == name || t == display)
                {
                    return new Result(false, originalJson, [], $"队伍里还在用「{display}」，先换掉再删");
                }
            }
        }

        characters.Remove(name);

        if (root["settings"] is JsonObject settings)
        {
            if (settings["customCharacterElements"] is JsonObject custom)
            {
                custom.Remove(name);

                if (custom.Count == 0)
                {
                    settings.Remove("customCharacterElements");
                }
            }

            if (settings["holdInputCharacters"] is JsonArray hold)
            {
                for (var i = hold.Count - 1; i >= 0; i--)
                {
                    var value = hold[i]?.GetValue<string>()?.Trim() ?? "";

                    if (value == name || value == display)
                    {
                        hold.RemoveAt(i);
                    }
                }
            }
        }

        if (root["overrides"] is JsonObject overrides)
        {
            overrides.Remove(name);

            if (overrides.Count == 0)
            {
                root.Remove("overrides");
            }
        }

        if (root["trackSkill"] is JsonObject track)
        {
            track.Remove(name);

            if (track.Count == 0)
            {
                root.Remove("trackSkill");
            }
        }

        return new Result(true, root.ToJsonString(Pretty), [], null);
    }

    public static Result WriteRemoveCharacterFile(string path, string character)
        => WriteWithLock(path, json => BuildRemoveCharacterJson(json, character));

    /// <summary>整层清空 = 「恢复初始数据」。characters 段从来没被手改过，所以这一步就足够回到 BWIKI 原值。</summary>
    public static Result BuildClearOverridesJson(string originalJson)
    {
        var (root, rootError) = ParseRoot(originalJson);

        if (root is null)
        {
            return new Result(false, originalJson, [], rootError);
        }

        root.Remove("overrides");

        // **故意不清 trackSkill**：那一层是"这个角色跟 E 还是 Q"的路由选择，不是数值。
        // 用户点「清空数值覆盖」要的是把秒数退回 BWIKI，顺手把他一个个挑出来的 Q 设置抹掉，
        // 比多留几行垃圾糟得多。窗上那颗按钮的名字也因此叫「清空数值覆盖」而不是「清空全部」。
        return new Result(true, root.ToJsonString(Pretty), [], null);
    }

    public static Result WriteClearOverridesFile(string path)
        => WriteWithLock(path, BuildClearOverridesJson);

    /// <summary>
    /// 写 settings.hotkeys：所有动作**每次都写全**（没绑的写 0）。
    /// 只写"改过的那几条"会让文件里同时存在"缺键=吃默认"和"0=明确不设"两种含糊状态，
    /// 用户下次看到 F12 没了却查不到是谁关的。
    /// </summary>
    public static Result BuildHotkeysJson(string originalJson, IReadOnlyDictionary<string, int> hotkeys)
    {
        var (root, rootError) = ParseRoot(originalJson);

        if (root is null)
        {
            return new Result(false, originalJson, [], rootError);
        }

        if (root["settings"] is not JsonObject settings)
        {
            settings = new JsonObject();
            root["settings"] = settings;
        }

        var map = new JsonObject();

        foreach (var def in Hotkeys.All)
        {
            map[def.Id] = Hotkeys.VkOf(hotkeys, def.Id);
        }

        settings["hotkeys"] = map;

        return new Result(true, root.ToJsonString(Pretty), [], null);
    }

    /// <summary>写 settings.teamScanIntervalSec：自动检查队伍栏的间隔（秒），0 = 关。</summary>
    public static Result WriteTeamScanIntervalFile(string path, int seconds)
        => WriteWithLock(path, json => BuildTeamScanIntervalJson(json, seconds));

    public static Result BuildTeamScanIntervalJson(string originalJson, int seconds)
    {
        var (root, rootError) = ParseRoot(originalJson);

        if (root is null)
        {
            return new Result(false, originalJson, [], rootError);
        }

        var settings = root["settings"] as JsonObject ?? new JsonObject();
        settings["teamScanIntervalSec"] = seconds;
        root["settings"] = settings;

        return new Result(true, root.ToJsonString(Pretty), [], null);
    }

    /// <summary>写 settings.fClickConfirm：托盘「更多」里的「按 F 点击黄圈」开关。</summary>
    public static Result WriteFClickConfirmFile(string path, bool enabled)
        => WriteWithLock(path, json => BuildFClickConfirmJson(json, enabled));

    public static Result BuildFClickConfirmJson(string originalJson, bool enabled)
    {
        var (root, rootError) = ParseRoot(originalJson);

        if (root is null)
        {
            return new Result(false, originalJson, [], rootError);
        }

        var settings = root["settings"] as JsonObject ?? new JsonObject();
        settings["fClickConfirm"] = enabled;
        root["settings"] = settings;

        return new Result(true, root.ToJsonString(Pretty), [], null);
    }

    /// <summary>
    /// 开发者模式一次写自动拾取全部参数 + F 坐标 + 点击开关。只读-改-写一次，避免连续写盘把 .bak 顶掉。
    /// </summary>
    public static Result WriteDeveloperFile(string path, AutoPickTuning tuning, IReadOnlyList<FClickAnchor> anchors,
        bool fClickConfirm, PartyScanRegion? partyScan = null, AutoPickScanRegion? autoPickRegion = null)
        => WriteWithLock(path, json => BuildDeveloperJson(json, tuning, anchors, fClickConfirm, partyScan, autoPickRegion));

    /// <summary>仅写入自动拾取参数与识别区域，绝不覆盖 partyScan / fClickAnchors / fClickConfirm。</summary>
    public static Result WriteAutoPickParamsFile(string path, AutoPickTuning tuning, AutoPickScanRegion autoPickRegion)
        => WriteWithLock(path, json => BuildAutoPickParamsJson(json, tuning, autoPickRegion));

    public static Result BuildAutoPickParamsJson(string originalJson, AutoPickTuning tuning, AutoPickScanRegion autoPickRegion)
    {
        var (root, rootError) = ParseRoot(originalJson);

        if (root is null)
        {
            return new Result(false, originalJson, [], rootError);
        }

        var t = (tuning ?? new AutoPickTuning()).Clamped();
        var a = (autoPickRegion ?? AutoPickScanRegion.Default).Clamped();
        var settings = root["settings"] as JsonObject ?? new JsonObject();
        settings["autoPickRegion"] = new JsonObject
        {
            ["leftRatio"] = a.LeftRatio,
            ["topRatio"] = a.TopRatio,
            ["widthRatio"] = a.WidthRatio,
            ["heightRatio"] = a.HeightRatio,
        };
        settings["autoPickPressCooldownMs"] = t.PressCooldownMs;
        settings["autoPickFMatchThreshold"] = t.MatchThreshold;
        settings["autoPickSameNameGuardMs"] = t.SameNameGuardMs;
        settings["autoPickYDecreaseGuardMs"] = t.YDecreaseGuardMs;
        settings["autoPickPpSuppressAfterPressMs"] = t.PpSuppressAfterPressMs;
        settings["autoPickIdleIntervalMs"] = t.IdleIntervalMs;
        settings["autoPickActiveIntervalMs"] = t.ActiveIntervalMs;
        settings["autoPickFastPollIntervalMs"] = t.FastPollIntervalMs;
        settings["autoPickFHoldMs"] = t.FHoldMs;
        settings["autoPickKeycapLostActiveMs"] = t.KeycapLostActiveMs;
        settings["autoPickSamePosRetryMs"] = t.SamePosRetryMs;
        settings["autoPickKeycapMoveThresholdPx"] = t.KeycapMoveThresholdPx;
        settings["autoPickFastIntervalMs"] = t.FastIntervalMs;
        settings["autoPickFastHoldMs"] = t.FastHoldMs;
        settings["autoPickFastCount"] = t.FastCount;
        root["settings"] = settings;

        return new Result(true, root.ToJsonString(Pretty), [], null);
    }

    public static Result BuildDeveloperJson(string originalJson, AutoPickTuning tuning,
        IReadOnlyList<FClickAnchor> anchors, bool fClickConfirm,
        PartyScanRegion? partyScan = null, AutoPickScanRegion? autoPickRegion = null)
    {
        var (root, rootError) = ParseRoot(originalJson);

        if (root is null)
        {
            return new Result(false, originalJson, [], rootError);
        }

        var t = (tuning ?? new AutoPickTuning()).Clamped();
        var settings = root["settings"] as JsonObject ?? new JsonObject();
        if (partyScan is not null)
        {
            settings["partyScan"] = BuildPartyScanObject(partyScan);
        }

        if (autoPickRegion is not null)
        {
            var a = autoPickRegion.Clamped();
            settings["autoPickRegion"] = new JsonObject
            {
                ["leftRatio"] = a.LeftRatio,
                ["topRatio"] = a.TopRatio,
                ["widthRatio"] = a.WidthRatio,
                ["heightRatio"] = a.HeightRatio,
            };
        }
        settings["autoPickPressCooldownMs"] = t.PressCooldownMs;
        settings["autoPickFMatchThreshold"] = t.MatchThreshold;
        settings["autoPickSameNameGuardMs"] = t.SameNameGuardMs;
        settings["autoPickYDecreaseGuardMs"] = t.YDecreaseGuardMs;
        settings["autoPickPpSuppressAfterPressMs"] = t.PpSuppressAfterPressMs;
        settings["autoPickIdleIntervalMs"] = t.IdleIntervalMs;
        settings["autoPickActiveIntervalMs"] = t.ActiveIntervalMs;
        settings["autoPickFastPollIntervalMs"] = t.FastPollIntervalMs;
        settings["autoPickFHoldMs"] = t.FHoldMs;
        settings["autoPickKeycapLostActiveMs"] = t.KeycapLostActiveMs;
        settings["autoPickSamePosRetryMs"] = t.SamePosRetryMs;
        settings["autoPickKeycapMoveThresholdPx"] = t.KeycapMoveThresholdPx;
        settings["autoPickFastIntervalMs"] = t.FastIntervalMs;
        settings["autoPickFastHoldMs"] = t.FastHoldMs;
        settings["autoPickFastCount"] = t.FastCount;
        settings["fClickConfirm"] = fClickConfirm;

        settings["fClickAnchors"] = BuildAnchorsArray(anchors);
        root["settings"] = settings;

        return new Result(true, root.ToJsonString(Pretty), [], null);
    }

    public static Result WriteFClickAnchorsFile(string path, IReadOnlyList<FClickAnchor> anchors)
        => WriteWithLock(path, json => BuildFClickAnchorsJson(json, anchors));

    public static Result BuildFClickAnchorsJson(string originalJson, IReadOnlyList<FClickAnchor>? anchors)
    {
        var (root, rootError) = ParseRoot(originalJson);
        if (root is null)
        {
            return new Result(false, originalJson, [], rootError);
        }

        var settings = root["settings"] as JsonObject ?? new JsonObject();
        settings["fClickAnchors"] = BuildAnchorsArray(anchors);
        root["settings"] = settings;
        return new Result(true, root.ToJsonString(Pretty), [], null);
    }

    private static JsonArray BuildAnchorsArray(IReadOnlyList<FClickAnchor>? anchors)
    {
        var list = new JsonArray();
        foreach (var anchor in anchors ?? Array.Empty<FClickAnchor>())
        {
            if (anchor is null)
            {
                continue;
            }

            var name = (anchor.Name ?? "").Trim();
            if (name.Length == 0)
            {
                continue;
            }

            list.Add(new JsonObject
            {
                ["name"] = name,
                ["x"] = Math.Round(Math.Clamp(anchor.X, 0, 1), 4),
                ["y"] = Math.Round(Math.Clamp(anchor.Y, 0, 1), 4),
                ["search"] = Math.Clamp(anchor.Search, 1, 200),
                ["minGold"] = Math.Max(0, anchor.MinGold),
                ["maxGold"] = Math.Max(0, anchor.MaxGold),
                ["maxBox"] = Math.Clamp(anchor.MaxBox, 8, 200),
            });
        }

        return list;
    }

    /// <summary>写 settings.showToast：托盘「更多」里的「屏幕下方提示显示」开关。</summary>
    public static Result WriteShowToastFile(string path, bool enabled)
        => WriteWithLock(path, json => BuildShowToastJson(json, enabled));

    /// <summary>写 settings.unresolvedTeamRemind：未识别角色定期提醒（半小时一次）开关。</summary>
    public static Result WriteUnresolvedTeamRemindFile(string path, bool enabled)
        => WriteWithLock(path, json => BuildUnresolvedTeamRemindJson(json, enabled));

    public static Result BuildUnresolvedTeamRemindJson(string originalJson, bool enabled)
    {
        var (root, rootError) = ParseRoot(originalJson);

        if (root is null)
        {
            return new Result(false, originalJson, [], rootError);
        }

        var settings = root["settings"] as JsonObject ?? new JsonObject();
        settings["unresolvedTeamRemind"] = enabled;
        root["settings"] = settings;

        return new Result(true, root.ToJsonString(Pretty), [], null);
    }

    public static Result BuildShowToastJson(string originalJson, bool enabled)
    {
        var (root, rootError) = ParseRoot(originalJson);

        if (root is null)
        {
            return new Result(false, originalJson, [], rootError);
        }

        var settings = root["settings"] as JsonObject ?? new JsonObject();
        settings["showToast"] = enabled;
        root["settings"] = settings;

        return new Result(true, root.ToJsonString(Pretty), [], null);
    }

    /// <summary>写 settings.autoUpdateData：控制中心「系统设置」里的 24 小时自动更新角色与物品数据开关。</summary>
    public static Result WriteAutoUpdateDataFile(string path, bool enabled)
        => WriteWithLock(path, json => BuildAutoUpdateDataJson(json, enabled));

    public static Result BuildAutoUpdateDataJson(string originalJson, bool enabled)
    {
        var (root, rootError) = ParseRoot(originalJson);
        if (root is null)
        {
            return new Result(false, originalJson, [], rootError);
        }

        var settings = root["settings"] as JsonObject ?? new JsonObject();
        settings["autoUpdateData"] = enabled;
        root["settings"] = settings;
        return new Result(true, root.ToJsonString(Pretty), [], null);
    }

    /// <summary>写 settings.hotkeysOnlyInGame：除「打开时序助手」外，其余快捷键是否仅在原神前台生效。</summary>
    public static Result WriteHotkeysOnlyInGameFile(string path, bool enabled)
        => WriteWithLock(path, json => BuildHotkeysOnlyInGameJson(json, enabled));

    public static Result BuildHotkeysOnlyInGameJson(string originalJson, bool enabled)
    {
        var (root, rootError) = ParseRoot(originalJson);
        if (root is null)
        {
            return new Result(false, originalJson, [], rootError);
        }

        var settings = root["settings"] as JsonObject ?? new JsonObject();
        settings["hotkeysOnlyInGame"] = enabled;
        root["settings"] = settings;
        return new Result(true, root.ToJsonString(Pretty), [], null);
    }

    /// <summary>写 settings.resinNotifyEnabled：米游社实时便笺满树脂提醒开关。</summary>
    public static Result WriteResinNotifyFile(string path, bool enabled)
        => WriteWithLock(path, json => BuildResinNotifyJson(json, enabled));

    public static Result WriteCaptureModeFile(string path, string mode)
        => WriteWithLock(path, json => BuildCaptureModeJson(json, mode));

    public static Result BuildCaptureModeJson(string originalJson, string mode)
    {
        var (root, rootError) = ParseRoot(originalJson);
        if (root is null)
        {
            return new Result(false, originalJson, [], rootError);
        }

        var settings = root["settings"] as JsonObject ?? new JsonObject();
        settings["captureMode"] = Settings.NormalizeCaptureMode(mode);
        root["settings"] = settings;
        return new Result(true, root.ToJsonString(Pretty), [], null);
    }

    public static Result WriteUiThemeFile(string path, string theme)
        => WriteWithLock(path, json => BuildUiThemeJson(json, theme));

    public static Result BuildUiThemeJson(string originalJson, string theme)
    {
        var (root, rootError) = ParseRoot(originalJson);
        if (root is null)
        {
            return new Result(false, originalJson, [], rootError);
        }

        var settings = root["settings"] as JsonObject ?? new JsonObject();
        settings["uiTheme"] = Settings.NormalizeUiTheme(theme);
        root["settings"] = settings;
        return new Result(true, root.ToJsonString(Pretty), [], null);
    }

    public static Result BuildResinNotifyJson(string originalJson, bool enabled)
    {
        var (root, rootError) = ParseRoot(originalJson);
        if (root is null)
        {
            return new Result(false, originalJson, [], rootError);
        }

        var settings = root["settings"] as JsonObject ?? new JsonObject();
        settings["resinNotifyEnabled"] = enabled;
        root["settings"] = settings;
        return new Result(true, root.ToJsonString(Pretty), [], null);
    }

    /// <summary>写 settings.dailyNoteRefreshMinutes：米游社实时便笺自动刷新间隔（分钟），0 = 关。</summary>
    public static Result WriteDailyNoteRefreshMinutesFile(string path, int minutes)
        => WriteWithLock(path, json => BuildDailyNoteRefreshMinutesJson(json, minutes));

    public static Result BuildDailyNoteRefreshMinutesJson(string originalJson, int minutes)
    {
        var (root, rootError) = ParseRoot(originalJson);
        if (root is null)
        {
            return new Result(false, originalJson, [], rootError);
        }

        var settings = root["settings"] as JsonObject ?? new JsonObject();
        settings["dailyNoteRefreshMinutes"] = Math.Max(0, minutes);
        root["settings"] = settings;
        return new Result(true, root.ToJsonString(Pretty), [], null);
    }

    /// <summary>只写 F 模板最低匹配分，不动其它自动拾取字段。</summary>
    public static Result WriteAutoPickThresholdFile(string path, double threshold)
        => WriteWithLock(path, json => BuildAutoPickThresholdJson(json, threshold));

    public static Result BuildAutoPickThresholdJson(string originalJson, double threshold)
    {
        var (root, rootError) = ParseRoot(originalJson);

        if (root is null)
        {
            return new Result(false, originalJson, [], rootError);
        }

        var settings = root["settings"] as JsonObject ?? new JsonObject();
        settings["autoPickFMatchThreshold"] = Math.Round(Math.Clamp(threshold, 0.01, 1.0), 3);
        root["settings"] = settings;

        return new Result(true, root.ToJsonString(Pretty), [], null);
    }

    /// <summary>写自动拾取设置：总开关、测试模式、快链、F 间隔、同名保护、手动白名单、黑名单。</summary>
    public static Result WriteAutoPickFile(string path, bool enabled, bool testOnly, bool fastChain,
        int pressCooldownMs, int sameLineGuardMs,
        IReadOnlyList<string> manualWhitelist, IReadOnlyList<string> blacklist)
        => WriteWithLock(path, json =>
            BuildAutoPickJson(json, enabled, testOnly, fastChain, pressCooldownMs, sameLineGuardMs,
                manualWhitelist, blacklist));

    public static Result BuildAutoPickJson(string originalJson, bool enabled, bool testOnly, bool fastChain,
        int pressCooldownMs, int sameLineGuardMs,
        IReadOnlyList<string> manualWhitelist, IReadOnlyList<string> blacklist)
    {
        var (root, rootError) = ParseRoot(originalJson);

        if (root is null)
        {
            return new Result(false, originalJson, [], rootError);
        }

        var settings = root["settings"] as JsonObject ?? new JsonObject();
        settings["autoPick"] = enabled;
        settings["autoPickTestOnly"] = testOnly;
        settings["autoPickFastChain"] = fastChain;
        settings["autoPickPressCooldownMs"] = Math.Clamp(pressCooldownMs, 0, 1000);
        settings["autoPickSameNameGuardMs"] = Math.Clamp(sameLineGuardMs, 1, 2000);
        settings["autoPickManualWhitelist"] = ToNameArray(manualWhitelist);
        settings["autoPickWhitelist"] = ToNameArray(AutoPickDefaults.Effective(manualWhitelist));
        settings["autoPickBlacklist"] = ToNameArray(blacklist);
        root["settings"] = settings;

        return new Result(true, root.ToJsonString(Pretty), [], null);
    }

    private static JsonArray ToNameArray(IReadOnlyList<string> names)
    {
        var array = new JsonArray();

        foreach (var name in names
                     .Select(x => (x ?? "").Trim())
                     .Where(x => x.Length > 0)
                     .Distinct(StringComparer.Ordinal))
        {
            // 显式包成 JsonValue：JsonArray.Add(string) 会走泛型序列化路径，
            // 在只读的默认 JsonSerializerOptions 上会抛 "must specify a TypeInfoResolver"。
            array.Add((JsonNode?)JsonValue.Create(name));
        }

        return array;
    }

    public static Result WriteHotkeysFile(string path, IReadOnlyDictionary<string, int> hotkeys)
        => WriteWithLock(path, json => BuildHotkeysJson(json, hotkeys));

    /// <summary>写「按下触发 CD」的例外名单：<paramref name="holdInput"/> = true 表示该角色长按要等松手。</summary>
    public static Result WriteHoldInputFile(string path, string character, bool holdInput)
        => WriteWithLock(path, json => BuildHoldInputJson(json, character, holdInput));

    /// <summary>
    /// 改 settings.holdInputCharacters。
    /// 文件里**没有这个键**时先铺上出厂名单再增删 —— 否则用户取消一个（比如安柏），
    /// 反而会得到"只剩安柏"的名单。文件里已有（包括空数组）就按用户的现状改。
    /// </summary>
    public static Result BuildHoldInputJson(string originalJson, string character, bool holdInput)
    {
        var (root, rootError) = ParseRoot(originalJson);

        if (root is null)
        {
            return new Result(false, originalJson, [], rootError);
        }

        var settings = root["settings"] as JsonObject ?? new JsonObject();
        var list = settings["holdInputCharacters"] as JsonArray;

        var names = list is null
            ? HoldInput.Characters.Select(CharacterNames.Resolve).ToList()
            : list.Select(n => n?.GetValue<string>())
                .Where(n => !string.IsNullOrWhiteSpace(n))
                .Select(n => CharacterNames.Resolve(n!))
                .ToList();

        var key = CharacterNames.Resolve(character);
        names.RemoveAll(n => string.Equals(n, key, StringComparison.Ordinal));

        if (holdInput)
        {
            names.Add(key);
        }

        settings["holdInputCharacters"] = new JsonArray(
            names.Distinct(StringComparer.Ordinal).Select(n => (JsonNode?)JsonValue.Create(n)).ToArray());
        root["settings"] = settings;

        return new Result(true, root.ToJsonString(Pretty), [], null);
    }

    private static JsonObject BuildPartyScanObject(PartyScanRegion partyScan)
    {
        var p = partyScan.Clamped();
        return new JsonObject
        {
            ["rightRatio"] = p.RightRatio,
            ["widthRatio"] = p.WidthRatio,
            ["firstRowRatio"] = p.FirstRowRatio,
            ["rowStepRatio"] = p.RowStepRatio,
            ["heightRatio"] = p.HeightRatio,
            ["badgeOffsetXRatio"] = p.BadgeOffsetXRatio,
            ["badgeOffsetYRatio"] = p.BadgeOffsetYRatio,
            ["badgeWidthRatio"] = p.BadgeWidthRatio,
            ["badgeHeightRatio"] = p.BadgeHeightRatio,
        };
    }

    /// <summary>
    /// 写 overlay 段里那五个显示数值 + hideWhenGameUnfocused + colors，以及可选的 settings.partyScan。
    /// **只改这几个键**：style / anchor / barHeight / widthRatio / 注释键 "//" 等一律原样留着，
    /// 否则一个"调字号"的操作会把用户的布局改没。
    /// </summary>
    public static Result BuildOverlayJson(string originalJson, IReadOnlyDictionary<string, double> numbers,
        bool hideWhenGameUnfocused, OverlayColors? colors = null, PartyScanRegion? partyScan = null)
    {
        var (root, rootError) = ParseRoot(originalJson);

        if (root is null)
        {
            return new Result(false, originalJson, [], rootError);
        }

        var problems = OverlayTuning.Validate(numbers);

        if (problems.Count > 0)
        {
            return new Result(false, originalJson, [], string.Join("；", problems));
        }

        if (colors is not null)
        {
            var colorProblems = OverlayColor.Validate(colors);

            if (colorProblems.Count > 0)
            {
                return new Result(false, originalJson, [], string.Join("；", colorProblems));
            }
        }

        if (root["overlay"] is not JsonObject overlay)
        {
            overlay = new JsonObject();
            root["overlay"] = overlay;
        }

        // 0.7.180 删掉计时提醒后，旧配置里可能还留着 overlay.alert / colors.alert；
        // 下一次保存显示设置时顺手清掉，别让删掉的功能在文件里留尾巴。
        overlay.Remove("alert");

        if (overlay["colors"] is JsonObject overlayColors)
        {
            overlayColors.Remove("alert");
        }

        foreach (var knob in OverlayTuning.Knobs)
        {
            overlay[knob.Key] = numbers[knob.Key];
        }

        overlay["hideWhenGameUnfocused"] = hideWhenGameUnfocused;

        if (colors is not null)
        {
            var c = OverlayColor.Normalized(colors);
            overlay["colors"] = new JsonObject
            {
                ["eCd"] = c.ECd,
                ["eDur"] = c.EDur,
                ["qCd"] = c.QCd,
                ["qDur"] = c.QDur,
                ["alpha"] = c.Alpha,
            };
        }

        if (partyScan is not null)
        {
            var p = partyScan.Clamped();
            var settings = root["settings"] as JsonObject ?? new JsonObject();
            settings["partyScan"] = BuildPartyScanObject(p);
            root["settings"] = settings;
            overlay["firstRowRatio"] = p.FirstRowRatio;
            overlay["rowStepRatio"] = p.RowStepRatio;
        }

        return new Result(true, root.ToJsonString(Pretty), [], null);
    }

    public static Result WriteOverlayFile(string path, IReadOnlyDictionary<string, double> numbers,
        bool hideWhenGameUnfocused, OverlayColors? colors = null, PartyScanRegion? partyScan = null)
        => WriteWithLock(path, json => BuildOverlayJson(json, numbers, hideWhenGameUnfocused, colors, partyScan));

    /// <summary>带时间戳的备份（每次保存自动留的 .bak 只有一份，会被下次保存覆盖）。分离存储时备份 user-config.json。</summary>
    public static FileResult BackupStamped(string path)
    {
        lock (WriteGate)
        {
            try
            {
                var source = SplitStorage.IsActive(path) ? SplitStorage.UserConfigPath(path) : path;
                if (!File.Exists(source))
                {
                    return new FileResult(false, null, $"文件不存在：{source}");
                }

                var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss");
                var target = $"{source}.bak-{stamp}";

                // **每次点都生成新文件**（不覆盖旧的），但时间戳只到秒 —— 同一秒里连点两下会撞名。
                // 撞了就加 -2 / -3 后缀继续，而不是报"备份失败"把用户挡在那儿。
                for (var n = 2; File.Exists(target); n++)
                {
                    target = $"{source}.bak-{stamp}-{n}";
                }

                File.Copy(source, target, overwrite: false);
                return new FileResult(true, target, null);
            }
            catch (Exception e)
            {
                return new FileResult(false, null, $"备份失败：{e.Message}");
            }
        }
    }

    /// <summary>用 .bak 盖回当前文件 = 「恢复上一次修改」（回到上一次保存之前）。</summary>
    public static FileResult RestoreBackup(string path)
    {
        lock (WriteGate)
        {
            try
            {
                var target = SplitStorage.IsActive(path) ? SplitStorage.UserConfigPath(path) : path;
                var backup = target + ".bak";

                if (!File.Exists(backup))
                {
                    return new FileResult(false, null, "还没有 .bak（至少保存过一次才会有），这次没动文件");
                }

                File.Copy(backup, target, overwrite: true);
                return new FileResult(true, backup, null);
            }
            catch (Exception e)
            {
                return new FileResult(false, null, $"回滚失败：{e.Message}");
            }
        }
    }

    /// <summary>把整份内存配置序列化成备份 JSON（导出角色数据用；文件本身仍是标准 characters.json 结构）。</summary>
    public static string ExportSnapshotJson(RootConfig table)
        => JsonSerializer.Serialize(table, SnapshotWrite);

    /// <summary>
    /// 导入校验通过后，把内存里的整份角色数据写回配置文件：只替换 team / characters / overrides /
    /// trackSkill / 长按名单 / 自定义元素这几段，其余设置（overlay、热键、自动拾取等）原样保留。
    /// 走和其他写盘一样的「读原文件 → 临时文件 → File.Replace 留 .bak」原子流程。
    /// </summary>
    public static Result WriteRoleSnapshotFile(string path, RootConfig table)
        => WriteWithLock(path, json => BuildRoleSnapshotJson(json, table));

    public static Result BuildRoleSnapshotJson(string originalJson, RootConfig table)
    {
        var (root, rootError) = ParseRoot(originalJson);

        if (root is null)
        {
            return new Result(false, originalJson, [], rootError);
        }

        root["team"] = JsonSerializer.SerializeToNode(table.Team, SnapshotWrite);
        root["characters"] = JsonSerializer.SerializeToNode(table.Characters, SnapshotWrite);
        root["overrides"] = JsonSerializer.SerializeToNode(table.Overrides, SnapshotWrite);
        root["trackSkill"] = JsonSerializer.SerializeToNode(table.TrackSkill, SnapshotWrite);

        if (root["settings"] is not JsonObject settings)
        {
            settings = new JsonObject();
            root["settings"] = settings;
        }

        if (table.Settings.HoldInputCharacters is { } hold)
        {
            settings["holdInputCharacters"] = JsonSerializer.SerializeToNode(hold, SnapshotWrite);
        }
        else
        {
            settings.Remove("holdInputCharacters");
        }

        settings["customCharacterElements"] =
            JsonSerializer.SerializeToNode(table.Settings.CustomCharacterElements, SnapshotWrite);

        return new Result(true, root.ToJsonString(Pretty), [], null);
    }

    /// <summary>
    /// 增量合入官方观测枢新抓到的角色技能与元素（只补本地没有的角色，不覆盖已有角色、overrides、队伍与任何设置）。
    /// </summary>
    public static Result MergeNewCharactersFile(
        string path,
        IReadOnlyDictionary<string, Dictionary<string, SkillEntry>> newChars,
        IReadOnlyDictionary<string, string>? newElements = null)
        => WriteWithLock(path, original => BuildMergedCharactersJson(original, newChars, newElements));

    /// <summary>
    /// 全量刷新出厂 <c>characters.json</c> 中的基础角色技能原值（绝不改动 <c>user-config.json</c> 里的手改覆盖 overrides、队伍与设置）。
    /// </summary>
    public static Result RefreshBaseCharactersFile(
        string baseConfigPath,
        IReadOnlyDictionary<string, Dictionary<string, SkillEntry>> refreshedChars)
    {
        lock (WriteGate)
        {
            var read = ReadOriginal(baseConfigPath);
            if (!read.Ok)
            {
                return read;
            }

            var built = BuildRefreshedCharactersJson(read.Json, refreshedChars);
            return Save(baseConfigPath, read.Json, built);
        }
    }

    public static Result BuildRefreshedCharactersJson(
        string originalJson,
        IReadOnlyDictionary<string, Dictionary<string, SkillEntry>> refreshedChars)
    {
        var (root, rootError) = ParseRoot(originalJson);
        if (root is null)
        {
            return new Result(false, originalJson, [], rootError);
        }

        if (root["characters"] is not JsonObject chars)
        {
            chars = new JsonObject();
            root["characters"] = chars;
        }

        var changed = false;
        foreach (var (name, skills) in refreshedChars)
        {
            var key = (name ?? "").Trim();
            if (key.Length == 0 || skills.Count == 0)
            {
                continue;
            }

            chars[key] = JsonSerializer.SerializeToNode(skills, SnapshotWrite);
            changed = true;
        }

        return changed
            ? new Result(true, root.ToJsonString(Pretty), [], null)
            : new Result(true, originalJson, [], null);
    }

    public static Result BuildMergedCharactersJson(
        string originalJson,
        IReadOnlyDictionary<string, Dictionary<string, SkillEntry>> newChars,
        IReadOnlyDictionary<string, string>? newElements = null)
    {
        var (root, rootError) = ParseRoot(originalJson);
        if (root is null)
        {
            return new Result(false, originalJson, [], rootError);
        }

        if (root["characters"] is not JsonObject chars)
        {
            chars = new JsonObject();
            root["characters"] = chars;
        }

        var changed = false;
        foreach (var (name, skills) in newChars)
        {
            var key = (name ?? "").Trim();
            if (key.Length == 0 || chars.ContainsKey(key))
            {
                continue;
            }

            chars[key] = JsonSerializer.SerializeToNode(skills, SnapshotWrite);
            changed = true;
        }

        if (newElements is { Count: > 0 })
        {
            if (root["settings"] is not JsonObject settings)
            {
                settings = new JsonObject();
                root["settings"] = settings;
            }

            if (settings["customCharacterElements"] is not JsonObject elems)
            {
                elems = new JsonObject();
                settings["customCharacterElements"] = elems;
            }

            foreach (var (name, element) in newElements)
            {
                var key = (name ?? "").Trim();
                var val = (element ?? "").Trim();
                if (key.Length == 0 || val.Length == 0 || elems.ContainsKey(key))
                {
                    continue;
                }

                elems[key] = val;
                changed = true;
            }
        }

        return changed
            ? new Result(true, root.ToJsonString(Pretty), [], null)
            : new Result(true, originalJson, [], null);
    }

    /// <summary>
    /// 物品已“转正”进入内置白名单（builtin-items.json）后，自动清理手动白名单里的同名重复项。
    /// </summary>
    public static Result PruneManualWhitelistFile(string path, IEnumerable<string> promotedItems)
        => WriteWithLock(path, original => BuildPrunedManualWhitelistJson(original, promotedItems));

    public static Result BuildPrunedManualWhitelistJson(string originalJson, IEnumerable<string> promotedItems)
    {
        var promoted = new HashSet<string>(
            promotedItems.Select(x => (x ?? "").Trim()).Where(x => x.Length > 0),
            StringComparer.Ordinal);
        if (promoted.Count == 0)
        {
            return new Result(true, originalJson, [], null);
        }

        var (root, rootError) = ParseRoot(originalJson);
        if (root is null)
        {
            return new Result(false, originalJson, [], rootError);
        }

        if (root["settings"] is not JsonObject settings
            || settings["autoPickManualWhitelist"] is not JsonArray manualArr
            || manualArr.Count == 0)
        {
            return new Result(true, originalJson, [], null);
        }

        var kept = new List<string>();
        var removed = 0;
        foreach (var node in manualArr)
        {
            var s = node?.GetValue<string>()?.Trim();
            if (string.IsNullOrEmpty(s))
            {
                continue;
            }

            if (promoted.Contains(s))
            {
                removed++;
                continue;
            }

            kept.Add(s);
        }

        if (removed == 0)
        {
            return new Result(true, originalJson, [], null);
        }

        var nextManual = new JsonArray();
        foreach (var item in kept)
        {
            nextManual.Add(item);
        }

        settings["autoPickManualWhitelist"] = nextManual;
        var effectiveArr = new JsonArray();
        foreach (var item in AutoPickDefaults.Effective(kept))
        {
            effectiveArr.Add(item);
        }

        settings["autoPickWhitelist"] = effectiveArr;
        return new Result(true, root.ToJsonString(Pretty), [], null);
    }

    private static (JsonObject? Root, string? Error) ParseRoot(string originalJson)
    {
        try
        {
            return JsonNode.Parse(originalJson) is JsonObject obj
                ? (obj, null)
                : (null, "配置顶层不是 JSON 对象，已放弃写入");
        }
        catch (JsonException e)
        {
            return (null, $"配置文件不是合法 JSON，已放弃写入：{e.Message}");
        }
    }
}
