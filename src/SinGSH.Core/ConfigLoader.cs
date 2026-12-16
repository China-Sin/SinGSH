using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace SinGSH.Core;

public sealed record ConfigLoadResult(RootConfig Config, IReadOnlyList<string> Warnings);

public static class ConfigLoader
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    /// <summary>解析失败必须响亮报错（不返回半份配置），并逐条列出结构性问题。</summary>
    public static ConfigLoadResult Load(string path) => Validate(Parse(path));

    /// <summary>
    /// 只解析、**不套覆盖层**的那份 —— 编辑窗要同时说清「BWIKI 原值是多少」和「现在生效的是多少」，
    /// 拿套完覆盖的那份去讲"原值"就会把用户自己改的数说成 BWIKI 的数（0.7.20 用户就是这么撞上的：
    /// 他自己给安柏填了 dur=8，窗子回头告诉他"BWIKI 原值 dur=8"）。
    /// 结构性校验照做，只是不套 overrides、也不报覆盖层的 warning。
    /// </summary>
    public static RootConfig LoadOriginal(string path)
    {
        var config = Parse(path);
        config.BuildSlots();
        return config;
    }

    private static RootConfig Parse(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            throw new ConfigException("配置路径为空");
        }

        if (!File.Exists(path))
        {
            throw new ConfigException($"配置文件不存在：{path}");
        }

        // 先加载同目录下的外置增量物品白名单（builtin-items.json），再合并用户配置与黑白名单。
        var dir = Path.GetDirectoryName(Path.GetFullPath(path));
        if (!string.IsNullOrEmpty(dir))
        {
            AutoPickDefaults.LoadExternal(Path.Combine(dir, AutoPickDefaults.ExternalFileName));
        }

        var json = SplitStorage.ComposeMergedJson(path);
        return ParseText(json);
    }

    /// <summary>
    /// 从一段 JSON 文本解析配置（不读盘）：导入备份文件时校验用。结构问题抛 <see cref="ConfigException"/>，
    /// 坏段交给 <see cref="NormalizeSections"/> 补空集合，再由 <see cref="Validate"/> 出提示。
    /// </summary>
    public static RootConfig ParseText(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            throw new ConfigException("备份文件内容为空");
        }

        RootConfig? config;
        try
        {
            config = JsonSerializer.Deserialize<RootConfig>(json, Options);
        }
        catch (JsonException e)
        {
            throw new ConfigException($"备份文件不是合法 JSON：{e.Message}");
        }

        if (config is null)
        {
            throw new ConfigException("备份文件解析成 null");
        }

        NormalizeSections(config);
        NormalizeAutoPickLists(config.Settings, json);
        return config;
    }

    /// <summary>
    /// 手改或外部工具把某一段写成 `null` 时，反序列化会把这些属性置空（声明上非空），
    /// 后面的 `config.Settings.X` / `config.Team.Count` 就会 NRE —— 用户看到的是程序闪退，
    /// 日志里只剩一行未处理异常。这里统一补成空对象/空集合，坏内容交给 Validate 去警告。
    /// </summary>
    private static void NormalizeSections(RootConfig config)
    {
        config.Settings ??= new Settings();
        config.Overlay ??= new OverlayConfig();
        config.Team ??= new List<string>();
        config.Characters ??= new Dictionary<string, Dictionary<string, SkillEntry>>();
        config.Overrides ??= new Dictionary<string, Dictionary<string, SkillOverride>>();
        config.TrackSkill ??= new Dictionary<string, string>();

        config.Settings.SwitchKeys ??= new List<int> { 0x31, 0x32, 0x33, 0x34 };
        config.Settings.GameProcesses ??= new List<string> { "YuanShen", "GenshinImpact" };
        config.Settings.Hotkeys ??= new Dictionary<string, int>();
        config.Settings.AutoPickWhitelist ??= new List<string>();
        config.Settings.AutoPickManualWhitelist ??= new List<string>();
        config.Settings.AutoPickBlacklist ??= new List<string>();

        // 老配置没有这些键时，属性默认值已经生效；这里只处理手改成 0/负数/过大。
        config.Settings.AutoPickPressCooldownMs = Math.Clamp(
            config.Settings.AutoPickPressCooldownMs <= 0 ? 0 : config.Settings.AutoPickPressCooldownMs, 0, 1000);
        config.Settings.AutoPickSameNameGuardMs = Math.Clamp(
            config.Settings.AutoPickSameNameGuardMs <= 0 ? 70 : config.Settings.AutoPickSameNameGuardMs, 1, 2000);
        config.Settings.AutoPickFMatchThreshold = Math.Round(Math.Clamp(
            config.Settings.AutoPickFMatchThreshold <= 0 ? 0.65 : config.Settings.AutoPickFMatchThreshold,
            0.01, 1.0), 3);
        config.Settings.AutoPickFastIntervalMs = Math.Clamp(
            config.Settings.AutoPickFastIntervalMs <= 0 ? 17 : config.Settings.AutoPickFastIntervalMs, 1, 200);
        config.Settings.AutoPickFastHoldMs = Math.Clamp(
            config.Settings.AutoPickFastHoldMs <= 0 ? 17 : config.Settings.AutoPickFastHoldMs, 1, 200);
        config.Settings.AutoPickFastCount = Math.Clamp(
            config.Settings.AutoPickFastCount <= 0 ? 10 : config.Settings.AutoPickFastCount, 1, 50);
        config.Settings.PartyScan = PartyScanRegion.Effective(config.Settings.PartyScan);
        config.Settings.AutoPickRegion = AutoPickScanRegion.Effective(config.Settings.AutoPickRegion);
        config.Overlay.Colors ??= new OverlayColors();

        // 结构版本：当前是 2（手动白名单与生效名单拆分）。老文件没有这个键时吃默认值，
        // 有意义的迁移仍在 NormalizeAutoPickLists；这里把版本写正，给以后的结构变更留路。
        if (config.Version < RootConfig.CurrentVersion)
        {
            config.Version = RootConfig.CurrentVersion;
        }
    }

    /// <summary>
    /// 旧配置只有一整份 autoPickWhitelist，无法区分内置和手动。这里把“不在内置里的名字”迁成手动项；
    /// 生效名单始终是内置 ∪ 手动，所以内置扩容后新物品会自动生效，手动项也不会被覆盖。
    /// </summary>
    private static void NormalizeAutoPickLists(Settings settings, string json)
    {
        JsonObject? savedSettings = null;

        try
        {
            savedSettings = JsonNode.Parse(json)?["settings"] as JsonObject;
        }
        catch (JsonException)
        {
            savedSettings = null;
        }

        if (savedSettings?.ContainsKey("autoPickManualWhitelist") != true)
        {
            var defaultSet = new HashSet<string>(AutoPickDefaults.Names, StringComparer.Ordinal);
            settings.AutoPickManualWhitelist = settings.AutoPickWhitelist
                .Where(x => !defaultSet.Contains(x)).ToList();
        }

        settings.AutoPickWhitelist = AutoPickDefaults.Effective(settings.AutoPickManualWhitelist);
    }

    public static ConfigLoadResult Validate(RootConfig config)
    {
        var warnings = new List<string>();

        // 用户手改层先盖到数值表上，再推导号位；哪条覆盖没生效要出现在 warnings 里，不能静默
        warnings.AddRange(config.ApplyOverrides());
        config.BuildSlots();

        if (config.Team.Count == 0)
        {
            warnings.Add("team 是空的，四个号位都不会有数据");
        }

        if (config.Characters.Count == 0)
        {
            warnings.Add("characters 是空的，先去跑 tools/fetch-chars.mjs 生成数值表");
        }

        config.Overlay ??= new OverlayConfig();
        warnings.AddRange(OverlayColor.Validate(config.Overlay.Colors));

        for (var i = 0; i < config.Team.Count; i++)
        {
            if (string.IsNullOrWhiteSpace(config.Team[i]))
            {
                continue;
            }

            if (!config.Characters.ContainsKey(CharacterNames.Resolve(config.Team[i])))
            {
                warnings.Add($"{i + 1}号位「{config.Team[i]}」在 characters 里没有条目（旅行者要写成 水主/火主 或 旅行者/水 这类带元素的形态），施放时会提示无数据");
            }
        }

        if (config.Team.Count > config.Settings.SwitchKeys.Count)
        {
            warnings.Add($"team 有 {config.Team.Count} 人，但 switchKeys 只有 {config.Settings.SwitchKeys.Count} 个键，多出来的号位进不去");
        }

        // 「这个角色跟 Q」是一条路由选择，写错了不会崩，但会静默不显示 —— 所以必须响亮报出来
        foreach (var (character, skill) in config.TrackSkill)
        {
            var key = CharacterNames.Resolve(character);

            var text = (skill ?? "").Trim().ToUpperInvariant();

            if (text is not ("E" or "Q"))
            {
                warnings.Add($"trackSkill 里「{character}」写成「{skill}」看不懂，只认 E 或 Q，这条按默认 E 处理");
                continue;
            }

            if (!config.Characters.TryGetValue(key, out var skills))
            {
                warnings.Add($"trackSkill 里的「{character}」在 characters 表里找不到，这条没意义");
                continue;
            }

            if (!skills.TryGetValue(text, out var entry) || entry.Tap is not { HasAny: true } && entry.Hold is not { HasAny: true })
            {
                warnings.Add($"{character} 跟的是 {text}，但表里 {text} 没有可用数值 —— 按 {text} 键会提示无数据，去「修改角色技能时间…」填一条");
            }
        }

        foreach (var (character, skills) in config.Characters)
        {
            if (skills.Count == 0)
            {
                warnings.Add($"{character} 一条技能都没有");
            }

            foreach (var (key, entry) in skills)
            {
                var variants = new (string, SkillVariant?)[] { ("tap", entry.Tap), ("hold", entry.Hold) };
                foreach (var (name, variant) in variants)
                {
                    if (variant is null)
                    {
                        continue;
                    }

                    if (!variant.HasAny)
                    {
                        warnings.Add($"{character} {key}/{name} 的 cd 与 dur 都空，施放时只会提示无数据");
                    }

                    if (variant.Cd is < 0 || variant.Dur is < 0)
                    {
                        warnings.Add($"{character} {key}/{name} 出现负数值");
                    }
                }
            }
        }

        if (config.Settings.HoldThresholdMs <= 0)
        {
            warnings.Add("holdThresholdMs <= 0，所有按键都会被当成长按");
        }

        if (config.Settings.RearmGuardMs < 0)
        {
            warnings.Add("rearmGuardMs 为负，防抖失效");
        }

        // 热键写坏不影响计时，所以是 warning 不是异常；但"这条永远不会生效"必须说出来，不能静默吞掉
        foreach (var id in Hotkeys.UnknownIds(config.Settings.Hotkeys))
        {
            warnings.Add($"hotkeys 里的「{id}」不是本程序认得的动作，这条没生效（可选：{string.Join("/", Hotkeys.All.Select(d => d.Id))}）");
        }

        foreach (var problem in Hotkeys.Validate(Hotkeys.Full(config.Settings.Hotkeys), config.Settings.SkillKey, config.Settings.SwitchKeys))
        {
            warnings.Add("热键：" + problem + "（可在时序助手「快捷键设置」里修改）");
        }

        // 0.7.40 起 E 之外还听一个 Q 键。两个键撞在一起时那个键只会被认成 Q（Commit 先比 burstKey），
        // 于是"按 E 完全不响" —— 这种病不报出来，用户只会以为程序坏了。
        if (config.Settings.BurstKey != 0 && config.Settings.BurstKey == config.Settings.SkillKey)
        {
            warnings.Add("skillKey 和 burstKey 撞在同一个键上了：那个键只会被当成 Q，E 永远收不到 —— 把 burstKey 改回 81（Q）或换个 skillKey");
        }

        // 热键绑到 Q 上的人：站在记 Q 的号位时那个键是元素爆发，不是热键（Program 里 Q 只在被跟时才当技能键）。
        // 这条不是错，但一定会让人以为"热键时不时失灵"，所以装载时就说清。
        var onBurst = config.Settings.BurstKey != 0
            ? Hotkeys.All.Where(d => Hotkeys.VkOf(config.Settings.Hotkeys, d.Id) == config.Settings.BurstKey).Select(d => d.Label).ToList()
            : [];

        if (onBurst.Count > 0)
        {
            warnings.Add($"热键「{string.Join("、", onBurst)}」绑在了 Q 上：当前号位记 Q 时那个键算元素爆发，热键不会响 —— 换个键或把那几个人改回记 E");
        }

        var icon = config.Settings;

        if (icon.IconNumWhiteRatio is <= 0 or > 0.3)
        {
            warnings.Add("iconNumWhiteRatio 不在 0.005~0.3 之间：门槛太低会把场景里的亮块读成冷却，太高会漏掉数字");
        }

        if (icon.IconSampleIntervalMs is < 8 or > 200)
        {
            warnings.Add("iconSampleIntervalMs 建议在 8~200 毫秒：太密白耗 CPU，太疏抓不到施放那一刻");
        }

        if (icon.IconSwitchHoldMs < 150)
        {
            warnings.Add("iconSwitchHoldMs 小于 150ms：换人时图标的淡入淡出会被当成真的进冷却");
        }

        if (icon.IconConfirmWindowMs < 150)
        {
            warnings.Add("iconConfirmWindowMs 小于 150ms：技能进冷却总要一两帧，会误撤销正常施放");
        }

        return new ConfigLoadResult(config, warnings);
    }
}

public sealed class ConfigException : Exception
{
    public ConfigException(string message) : base(message)
    {
    }
}
