using System.Text;
using System.Text.Json.Nodes;
using SkillTimer.Core;

namespace SkillTimer.Tests;

internal static partial class Program
{
    private static string OverrideDir()
    {
        var dir = Path.Combine(Path.GetTempPath(), "skilltimer-ov-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }

    private static void Override_Parse_Rules()
    {
        var blank = OverrideValues.Parse("");
        True(blank.Valid && !blank.Present, "留空 = 不覆盖这一项");

        var none = OverrideValues.Parse(OverrideValues.None);
        True(none.Valid && none.Present && none.Seconds is null, "「无」= 明确不要这条（和留空是两回事）");

        var dec = OverrideValues.Parse("1.2");
        True(dec.Valid && dec.Seconds == 1.2, "要支持小数：" + dec.Seconds);

        foreach (var bad in new[] { "-3", "abc", "1.2.3", "12秒" })
        {
            True(!OverrideValues.Parse(bad).Valid, $"「{bad}」必须判成非法");
        }

        True(OverrideValues.LooksNumeric("1.2") && !OverrideValues.LooksNumeric("1.2.3") && !OverrideValues.LooksNumeric("-1"),
            "输入框层面的数字校验");
    }

    private static void Override_Applies_Without_Touching_The_Table()
    {
        var dir = OverrideDir();
        var path = Path.Combine(dir, "characters.json");

        try
        {
            File.WriteAllText(path, SampleJson);
            var r = ConfigWriter.WriteOverrideFile(path, "沃雅妮莎", "E/tap", null, "25", null, "自己调着玩");
            True(r.Ok, "写入被拒：" + r.Error);

            var cfg = ConfigLoader.Load(path).Config;

            Equal(25, cfg.FindSlot(1)!.Find("E")!.Resolve(PressKind.Tap)!.Dur, "覆盖后画面该用 25 秒");
            Equal(16, cfg.FindSlot(1)!.Find("E")!.Resolve(PressKind.Tap)!.Cd, "没写的那一项保持原值");
            True(File.ReadAllText(path).Contains("\"dur\": 16"), "characters 段必须一个字没动（原值还在文件里）");
            True((cfg.FindSlot(1)!.Find("E")!.Tap!.Note ?? "").Contains("自己调着玩"), "备注要写进 note");
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    private static void Override_None_Hides_The_Bar()
    {
        var dir = OverrideDir();
        var path = Path.Combine(dir, "characters.json");

        try
        {
            File.WriteAllText(path, SampleJson);
            True(ConfigWriter.WriteOverrideFile(path, "沃雅妮莎", "E/tap", null, OverrideValues.None, null, null).Ok, "写入被拒");

            var cfg = ConfigLoader.Load(path).Config;
            var engine = new TimingEngine(cfg);
            engine.Cast("E", PressKind.Tap, 1000);

            Equal(16 + CooldownWindup.Seconds, Remaining(engine, 1000, BarKind.Cooldown), "红条照常");
            True(!engine.View(1000).Bars.Any(b => b.Kind == BarKind.Duration), "被标成「无」的蓝条不该出现");
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    private static void Override_Bad_Input_Warns_Loudly()
    {
        True(!ConfigWriter.BuildOverrideJson(SampleJson, "查无此人", "E/tap", null, "9", null, null).Ok,
            "给表里根本没有的角色写覆盖必须被拒 —— 写了也不会生效，静默收下最坑");
        var dir = OverrideDir();
        var path = Path.Combine(dir, "characters.json");

        try
        {
            File.WriteAllText(path, SampleJson);
            True(ConfigWriter.WriteOverrideFile(path, "沃雅妮莎", "E/tap", "16", "25", null, null).Ok, "先写一条正常的");
            True(ConfigWriter.WriteOverrideFile(path, "沃雅妮莎", "E/hold", null, "1.5", null, null).Ok, "再写长按档");

            // 手工往 overrides 段塞两条坏的：不存在的角色 + 看不懂的档名（只动 overrides，别碰 characters）
            var node = JsonNode.Parse(File.ReadAllText(path))!.AsObject();
            var ovs = node["overrides"]!.AsObject();
            ovs["查无此人"] = JsonNode.Parse("""{ "E/tap": { "dur": "9" } }""");
            ovs["沃雅妮莎"]!.AsObject()["乱写的档"] = JsonNode.Parse("""{ "dur": "9" }""");
            File.WriteAllText(path, node.ToJsonString());

            var loaded = ConfigLoader.Load(path);
            var bad = loaded.Warnings.Where(w => w.Contains("overrides")).ToList();
            True(bad.Count >= 2, "两条坏覆盖都该被报出来：" + string.Join(" | ", loaded.Warnings));
            var cfg = loaded.Config;
            Equal(16, cfg.FindSlot(1)!.Find("E")!.Tap!.Cd, "坏条目不许影响别的覆盖");
            Equal(25, cfg.FindSlot(1)!.Find("E")!.Tap!.Dur, "正常那条照常生效");
            Equal(1.5, cfg.FindSlot(1)!.Find("E")!.Hold!.Dur, "长按档覆盖也生效");
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    private static void Override_Revert_And_Reset_All()
    {
        var dir = OverrideDir();
        var path = Path.Combine(dir, "characters.json");

        try
        {
            File.WriteAllText(path, SampleJson);
            True(ConfigWriter.WriteOverrideFile(path, "沃雅妮莎", "E/tap", null, "25", null, null).Ok, "写点按档被拒");
            True(ConfigWriter.WriteOverrideFile(path, "沃雅妮莎", "E/hold", "30", null, null, null).Ok, "写长按档被拒");

            True(ConfigWriter.WriteRemoveOverrideFile(path, "沃雅妮莎", "E/tap").Ok, "删单条失败");
            var half = ConfigLoader.Load(path).Config;
            Equal(16, half.FindSlot(1)!.Find("E")!.Tap!.Dur, "删掉之后该档回到 BWIKI 原值");
            Equal(30, half.FindSlot(1)!.Find("E")!.Hold!.Cd, "另一档的覆盖不该被牵连");

            True(ConfigWriter.WriteClearOverridesFile(path).Ok, "清空失败");
            var clean = ConfigLoader.Load(path).Config;
            Equal(0, clean.Overrides.Count, "恢复初始数据 = 覆盖层清空");
            Equal(16, clean.FindSlot(1)!.Find("E")!.Tap!.Cd, "数值表原样还在");
            True(File.ReadAllText(path).Contains("\"characters\""), "characters 段不许被顺手删掉");

            var bak = ConfigWriter.BackupStamped(path);
            True(bak.Ok && File.Exists(bak.Path), "带时间戳的备份没生成");
            True(ConfigWriter.RestoreBackup(path).Ok, "回滚失败");
            True(!ConfigWriter.RestoreBackup(Path.Combine(dir, "不存在.json")).Ok, "没有 .bak 时要报错而不是静默");
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    /// <summary>
    /// 编辑窗那四个框显示什么、"BWIKI 原值"从哪读 —— 两条都是 0.7.20 用户撞出来的：
    /// 只填了 dur=8 之后 cd 那格空了（以为保存擦掉了数据），而且窗子回头告诉他"BWIKI 原值 dur=8"
    /// （那是他自己填的）。所以：没覆盖的那一栏要回落到原值，"原值"只能从没套覆盖的那份读。
    /// </summary>
    private static void BoxText_And_Original_Table()
    {
        Equal("15", OverrideValues.BoxText(null, 15), "这一栏没覆盖 ⇒ 显示 BWIKI 原值，不许空着");
        Equal("15", OverrideValues.BoxText("  ", 15), "空白字符串也不算覆盖");
        Equal("8", OverrideValues.BoxText("8", 15), "这一栏覆盖过就显示覆盖值");
        Equal("无", OverrideValues.BoxText("无", null), "明确不画要看得见");
        Equal("无", OverrideValues.BoxText(null, null), "BWIKI 本来就没这项也不留空 —— 空着就只剩「你没填」一种含义");

        // 中文输入法很容易打出全角数字和全角小数点：不归一化就是「我明明填了却报我乱填」
        Equal("12.5", OverrideValues.Normalize("１２．５"), "全角数字 + 全角小数点要归一化");
        Equal("8", OverrideValues.Normalize(" 8 "), "前后的空格要丢掉");
        Equal("12.5", OverrideValues.Normalize("１２ ．５"), "夹在中间的空格也要丢掉（只 trim 两头不算过）");
        Equal("", OverrideValues.Normalize(null), "没输入就是空串，不是 null");
        True(OverrideValues.LooksNumeric("１２．５"), "归一化之后全角也算合法数字");
        True(!OverrideValues.LooksNumeric("1.2.3"), "两个小数点仍然拒");
        True(!OverrideValues.LooksNumeric("８秒"), "带汉字照样拒");
        Equal(12.5, OverrideValues.Parse("１２．５").Seconds, "解析也要吃全角");
        True(!OverrideValues.Parse("-3").Valid, "负数照样拒");
        True(!OverrideValues.Parse("abc").Valid, "乱码要拒，但不许抛异常");

        var dir = OverrideDir();
        var path = Path.Combine(dir, "characters.json");

        try
        {
            File.WriteAllText(path, SampleJson);
            True(ConfigWriter.WriteOverrideFile(path, "沃雅妮莎", "E/tap", null, "25", null, null).Ok, "写覆盖被拒");

            var live = ConfigLoader.Load(path).Config;
            var raw = ConfigLoader.LoadOriginal(path);

            Equal(25, live.Characters["沃雅妮莎"]["E"].Tap!.Dur, "套了覆盖的那份 = 画面在用的数");
            Equal(16, raw.Characters["沃雅妮莎"]["E"].Tap!.Dur, "没套的那份才是 BWIKI 原值");
            Equal(16, raw.Characters["沃雅妮莎"]["E"].Tap!.Cd, "没被覆盖的那一栏两边一样");
            Equal(1, raw.Overrides.Count, "覆盖层照样读得进来，只是没套到数值表上");
            True(File.ReadAllText(path).Contains("\"dur\": \"25\""), "覆盖层还得原样留在文件里（下一轮编辑要看得到）");
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    /// <summary>
    /// 用户 2026-10-18：「修改 DUR 保存后再修改 CD 保存，DUR 又恢复成默认值了；勾按下触发也会把别的恢复默认」。
    /// 病根：`BuildOverrideJson` 每次 new 一个空 entry 再 `slots[slot] = entry` **整条替换**，
    /// 而窗口只把"改动过的"字段传进来（没改的传 null）⇒ 后一次保存把前一次的字段抹掉。
    /// 现在改成在已有条目上合并：null = 这一项不动。
    /// </summary>
    private static void Override_Partial_Save_Keeps_Other_Fields()
    {
        static string Read(string json, string field) => System.Text.Json.Nodes.JsonNode
            .Parse(json)!["overrides"]?["沃雅妮莎"]?["E/tap"]?[field]?.GetValue<string>() ?? "";

        var r1 = ConfigWriter.BuildOverrideJson(SampleJson, "沃雅妮莎", "E/tap", null, "18", null, null);
        True(r1.Ok, "第一次写 DUR 应成功");

        var r2 = ConfigWriter.BuildOverrideJson(r1.Json, "沃雅妮莎", "E/tap", "20", null, null, null);
        Equal("18", Read(r2.Json, "dur"), "第二次只改 CD ⇒ DUR 必须还在");
        Equal("20", Read(r2.Json, "cd"), "CD 要写进去");

        var r3 = ConfigWriter.BuildOverrideJson(r2.Json, "沃雅妮莎", "E/tap", null, null, "press", null);
        Equal("18", Read(r3.Json, "dur"), "第三次只勾按下触发 ⇒ DUR 还在");
        Equal("20", Read(r3.Json, "cd"), "第三次只勾按下触发 ⇒ CD 还在");
        Equal("press", Read(r3.Json, "durFrom"), "按下触发要写进去");
    }

    private static void Add_Character_Adds_Empty_Entry()
    {
        var first = ConfigWriter.BuildAddCharacterJson(SampleJson, "新角色");
        True(first.Ok, "添加新角色应成功");

        var root = System.Text.Json.Nodes.JsonNode.Parse(first.Json)!;
        var entry = root["characters"]!["新角色"];

        True(entry is System.Text.Json.Nodes.JsonObject, "characters 表里应有新角色");
        True(entry!["E"] is System.Text.Json.Nodes.JsonObject, "新角色应有空 E 表");
        True(entry["Q"] is System.Text.Json.Nodes.JsonObject, "新角色应有空 Q 表");

        var second = ConfigWriter.BuildAddCharacterJson(first.Json, "新角色");
        True(second.Ok, "重复添加不应报错");
        Equal(first.Json, second.Json, "重复添加不应改动 JSON");

        var withWind = ConfigWriter.BuildAddCharacterJson(SampleJson, "新风角色", "风");
        True(withWind.Ok, "带元素添加应成功");
        var windRoot = System.Text.Json.Nodes.JsonNode.Parse(withWind.Json)!;
        Equal("风", windRoot["settings"]!["customCharacterElements"]!["新风角色"]!.GetValue<string>(),
            "新角色的元素要写进 customCharacterElements");

        var custom = new Dictionary<string, string> { ["新风角色"] = "风" };
        Equal(2, Resonance.CountAnemo(["新风角色", "砂糖"], "", custom),
            "新加的风角色 + 砂糖应算双风");
        Equal(0.95, Resonance.CooldownFactor(["新风角色", "砂糖"], "", custom),
            "双风共鸣要缩到 0.95");

        var removed = ConfigWriter.BuildRemoveCharacterJson(withWind.Json, "新风角色");
        True(removed.Ok, "删除手动添加的角色应成功");
        var removedRoot = System.Text.Json.Nodes.JsonNode.Parse(removed.Json)!;
        True(removedRoot["characters"]!["新风角色"] is null, "characters 表里应删掉");
        True(removedRoot["settings"]!["customCharacterElements"]?["新风角色"] is null,
            "自定义元素也应删掉");

        // 新角色的 E/Q 是空对象（Tap/Hold 都是 null）；覆盖层必须能凭空建出 Tap。
        var blank = new RootConfig();
        blank.Characters["八八"] = new Dictionary<string, SkillEntry>
        {
            ["E"] = new(),
            ["Q"] = new(),
        };
        blank.Overrides["八八"] = new Dictionary<string, SkillOverride>
        {
            ["E/tap"] = new() { Cd = "16", Dur = "20" },
        };
        blank.ApplyOverrides();
        Equal(16.0, blank.Characters["八八"]["E"].Tap?.Cd, "新角色的 E/tap 覆盖要能建出 Tap");
        Equal(20.0, blank.Characters["八八"]["E"].Tap?.Dur, "新角色的 E/tap DUR 也要生效");
    }

    private static void RoleSnapshot_Roundtrip_Keeps_User_Data_And_Other_Settings()
    {
        var dir = Path.Combine(Path.GetTempPath(), "skilltimer-snapshot-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, "characters.json");

        try
        {
            File.WriteAllText(path, SampleJson);

            True(ConfigWriter.WriteAddCharacterFile(path, "八八", "风").Ok, "先加一个自定义角色");
            True(ConfigWriter.WriteOverrideFile(path, "沃雅妮莎", "E/tap", null, "25", null, "快照测试").Ok, "写一条覆盖");
            True(ConfigWriter.WriteTrackSkillFile(path, "沃雅妮莎", "Q").Ok, "记 Q");

            var before = ConfigLoader.Load(path).Config;
            var shippedToast = before.Settings.ShowToast;

            var r = ConfigWriter.WriteRoleSnapshotFile(path, before);
            True(r.Ok, "整份快照写回应成功：" + r.Error);

            var after = ConfigLoader.Load(path).Config;
            True(after.Characters.ContainsKey("八八"), "自定义角色要随快照保留");
            Equal("风", after.Settings.CustomCharacterElements["八八"], "自定义元素要保留");
            True(after.Overrides.ContainsKey("沃雅妮莎"), "覆盖层要保留");
            Equal("Q", after.TrackSkill["沃雅妮莎"], "记 Q 设置要保留");
            Equal(shippedToast, after.Settings.ShowToast, "快照不许动 showToast 这类其他设置");
            Equal(before.Team.Count, after.Team.Count, "队伍人数要保留");

            // 导出文本能再解析回来（导出/导入闭环）。
            var exported = ConfigWriter.ExportSnapshotJson(after);
            var back = ConfigLoader.ParseText(exported);
            True(back.Characters.ContainsKey("八八"), "导出文本再解析，自定义角色还在");
            Equal("Q", back.TrackSkill["沃雅妮莎"], "导出文本再解析，记 Q 还在");
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    private static void RoleBackup_ParseText_Rejects_Garbage()
    {
        var threw = false;
        try { ConfigLoader.ParseText("<<< not json >>>"); }
        catch (ConfigException) { threw = true; }
        True(threw, "坏 JSON 必须抛 ConfigException");

        threw = false;
        try { ConfigLoader.ParseText("   "); }
        catch (ConfigException) { threw = true; }
        True(threw, "空内容必须抛 ConfigException");

        var ok = ConfigLoader.ParseText(SampleJson);
        True(ok.Characters.Count > 0, "交付配置文本要能正常解析");
    }

    private static void Developer_Mode_Writes_Anchors()
    {
        var anchors = new[]
        {
            new FClickAnchor
            {
                Name = "测试确认",
                X = 0.25,
                Y = 0.75,
                Search = 40,
                MinGold = 0,
                MaxGold = 100,
                MaxBox = 60,
            },
        };

        var tuning = new AutoPickTuning
        {
            PressCooldownMs = 26,
            MatchThreshold = 0.70,
            SameNameGuardMs = 75,
            YDecreaseGuardMs = 200,
            PpSuppressAfterPressMs = 80,
            IdleIntervalMs = 30,
            ActiveIntervalMs = 5,
            FastPollIntervalMs = 5,
            FHoldMs = 30,
            KeycapLostActiveMs = 60,
            SamePosRetryMs = 400,
            KeycapMoveThresholdPx = 22,
        };

        var r = ConfigWriter.BuildDeveloperJson(SampleJson, tuning, anchors, true);
        True(r.Ok, "开发者模式写入应成功");
        var root = System.Text.Json.Nodes.JsonNode.Parse(r.Json)!;
        Equal(26, root["settings"]!["autoPickPressCooldownMs"]!.GetValue<int>(), "F 间隔要写进去");
        Equal(0.7, root["settings"]!["autoPickFMatchThreshold"]!.GetValue<double>(), "F 识别度要写进去");
        Equal(75, root["settings"]!["autoPickSameNameGuardMs"]!.GetValue<int>(), "同名保护要写进去");
        Equal(200, root["settings"]!["autoPickYDecreaseGuardMs"]!.GetValue<int>(), "Y 减少保护要写进去");
        Equal(80, root["settings"]!["autoPickPpSuppressAfterPressMs"]!.GetValue<int>(), "PP 抑制窗口要写进去");
        Equal(30, root["settings"]!["autoPickIdleIntervalMs"]!.GetValue<int>(), "空闲轮询要写进去");
        True(root["settings"]!["fClickConfirm"]!.GetValue<bool>(), "自动点击开关要写进去");
        Equal(1, root["settings"]!["fClickAnchors"]!.AsArray().Count, "坐标列表要写进去");

        var cleared = ConfigWriter.BuildDeveloperJson(r.Json, tuning, Array.Empty<FClickAnchor>(), true);
        Equal(0, System.Text.Json.Nodes.JsonNode.Parse(cleared.Json)!["settings"]!["fClickAnchors"]!
            .AsArray().Count, "空列表要写成空数组，不能回退内置");

        Equal(5, FClickAnchors.Effective(null).Count, "null 配置用内置 5 个");
        Equal(0, FClickAnchors.Effective(Array.Empty<FClickAnchor>()).Count, "空配置表示全删");

        // 2026-11-08 用户要求「识别方式统一，位置不动」：五个锚点共用一套金环判据，X/Y 各自保留。
        foreach (var a in FClickAnchors.Defaults)
        {
            Equal(FClickAnchors.UnifiedMinGold, a.MinGold, $"「{a.Name}」金环下限要统一");
            Equal(FClickAnchors.UnifiedMaxGold, a.MaxGold, $"「{a.Name}」金环上限要统一");
            Equal(FClickAnchors.UnifiedMaxBox, a.MaxBox, $"「{a.Name}」金环外框上限要统一");
        }

        Equal(0.5263, FClickAnchors.Defaults[0].X, "购买锚点用真机拖出的 X");
        Equal(0.7236, FClickAnchors.Defaults[0].Y, "购买锚点用真机拖出的 Y");
        Equal(44, FClickAnchors.Defaults[0].Search, "购买锚点搜索窗不动");
        Equal(0.7760, FClickAnchors.Defaults[4].X, "锻造交付锚点 X 不动");
    }

    private static void Override_DurFrom_Makes_The_Bar_Start_At_Press()
    {
        var dir = OverrideDir();
        var path = Path.Combine(dir, "characters.json");

        try
        {
            File.WriteAllText(path, SampleJson);
            True(ConfigWriter.WriteOverrideFile(path, "沃雅妮莎", "E/tap", null, null, "press", null).Ok, "写入被拒");

            var engine = new TimingEngine(ConfigLoader.Load(path).Config);
            engine.Cast("E", PressKind.Hold, 1000, downMs: 400);

            Equal(15.4, Remaining(engine, 1000, BarKind.Duration), "按住起算：蓝条从 400ms 开始走，到 1000ms 只剩 15.4");
            Equal(16.0, Remaining(engine, 1000, BarKind.Cooldown), "红条仍从松手算：技能放完才进 CD（水主 E 就是这样）");
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    private static void Matcher_Tie_Is_Rejected()
    {
        var m = NameMatcher.Match("迪西雅", KnownNames);

        True(!m.Ok, "两个名字一样近时不许挑一个：" + m.Reason);
        True(m.Reason.Contains("并列"), $"要说清是并列：{m.Reason}");
        Equal("", m.Name ?? "", "并列时不给名字");
        True(m.RunnerUp is { Length: > 0 }, "并列时要把另一个候选报出来，方便人判断");
    }

    private static void Matcher_Empty_Rejected()
    {
        foreach (var raw in new[] { "", "   ", "，。·", "16 · 3" })
        {
            var m = NameMatcher.Match(raw, KnownNames);
            True(!m.Ok, $"「{raw}」不该匹出名字：{m.Reason}");
        }
    }

    /// <summary>真机 27% 的行只读到头一两个字（白字被云压住）。旧版「长度差 >1 不可比」把这类整行拒了。</summary>
    private static void Matcher_Low_Contrast_Truncation_Rescued()
    {
        Equal("沃雅妮莎", NameMatcher.Match("沃 雅", KnownNames).Name, "前两字被读到就该落回四字名：" + NameMatcher.Match("沃 雅", KnownNames).Reason);
        Equal("薇斯纳", NameMatcher.Match("斯 纳", KnownNames).Name, "后两字被读到同理");
        Equal(2, NameMatcher.Match("沃 雅", KnownNames).Distance, "漏两个字算差两个字（不是换字，门槛另算）");
        True(!NameMatcher.Match("沃", KnownNames).Ok, "单字不算漏字，太容易撞车");
    }

    /// <summary>条带左沿的战技图标边缘和名字后面的「◀」会被读成怪字，滑窗要能把它们甩掉。</summary>
    private static void Matcher_Leading_Icon_Noise_Rescued()
    {
        Equal("薇斯纳", NameMatcher.Match("一 薇 斯 纳", KnownNames).Name, "前面多吃一个怪字：" + NameMatcher.Match("一 薇 斯 纳", KnownNames).Reason);
        Equal("琳妮特", NameMatcher.Match("鼕 林 妮 特", KnownNames).Name, "第一个字糊成真汉字也要能滑出来：" + NameMatcher.Match("鼕 林 妮 特", KnownNames).Reason);
    }

    /// <summary>漏字要救就得唯一：两个名字有同样的头（或同样的尾）时一律不许猜。</summary>
    private static void Matcher_Truncation_Must_Be_Unique()
    {
        var twins = new[] { "沃雅妮莎", "沃雅妮可", "奥黛塔" };
        var m = NameMatcher.Match("沃 雅", twins);

        True(!m.Ok, "两个四字名同头，少读两个字不许挑一个：" + m.Reason);
        True(!NameMatcher.Match("沃雅妮", twins).Ok, "只差一个字时同样是并列：" + NameMatcher.Match("沃雅妮", twins).Reason);
        Equal("沃雅妮莎", NameMatcher.Match("沃 雅", new[] { "沃雅妮莎", "奥黛塔" }).Name, "表里只有一个能装下它才收");
    }

    /// <summary>滑窗按名字长度取窗口，单字名会被长读串里任意一个字命中 —— 靠「多出来的噪声字数」封顶。</summary>
    private static void Matcher_Noise_Cap_Blocks_Short_Name()
    {
        var m = NameMatcher.Match("沃 雅 妮 琴", KnownNames);

        Equal("沃雅妮莎", m.Name, "长读串要落回四字名，不是里面那个「琴」：" + m.Reason);
        True(!NameMatcher.Match("沃雅妮琴", new[] { "琴" }).Ok, "读串比名字长出三个字时，单字名根本不可比");
        Equal("琴", NameMatcher.Match("、 琴", KnownNames).Name, "只多一个噪声字时单字名照常认");
    }

    /// <summary>真机把「◀」读成 0 / · 这类字符，清洗阶段就该丢掉，别让它参与比对。</summary>
    private static void Matcher_Digits_Are_Noise()
    {
        Equal("薇斯纳", NameMatcher.Match("0 薇 斯 纳 0", KnownNames).Name, "两头各一个 0 也要认得出来：" + NameMatcher.Match("0 薇 斯 纳 0", KnownNames).Reason);
        Equal("沃雅妮莎", NameMatcher.Match("沃 雅 0", KnownNames).Name, "「沃雅0」= 沃雅 + 箭头，按漏字处理：" + NameMatcher.Match("沃 雅 0", KnownNames).Reason);
    }

    /// <summary>救字的规则放宽了，这些真机糊字必须仍然被拒 —— 放宽规则不是一句口号。</summary>
    private static void Matcher_Garbled_Reads_Still_Rejected()
    {
        foreach (var raw in new[] { "邓 牮 妮 莎", "沃 世", "一 兯 其 纳", "琳 匕", "薇 绅", "柏", "、 口 匚" })
        {
            var m = NameMatcher.Match(raw, KnownNames);
            True(!m.Ok, $"「{raw}」不该匹出名字，却给了 {m.Name}（{m.Reason}）");
        }
    }

    /// <summary>
    /// 拿交付用的 127 人表复跑真机日志里的原文（0.7.18，用户按了十几次 F11 的那些读数）：
    /// 该救回来的必须救回来，同时**不许把糊字认成表里另一个角色** —— 放宽规则的另一半证明。
    /// </summary>
    private static void Shipped_Table_Replays_Real_Log_Reads()
    {
        var known = ConfigLoader.Load(ShippedConfigPath()).Config.Characters.Keys.ToList();
        known.Add("失序");

        var cases = new (string Raw, string? Want)[]
        {
            ("沃 雅 妮 莎", "沃雅妮莎"), ("沃 雅", "沃雅妮莎"), ("沃 雅 0", "沃雅妮莎"), ("沃 雅 '", "沃雅妮莎"),
            ("奥 黛 塔", "奥黛塔"), ("亠 亩 黛 塔", "奥黛塔"), ("赏 亠 黛 塔", "奥黛塔"), ("。 过 奥 黛 塔", "奥黛塔"),
            ("琳 妮 特", "琳妮特"), ("一 琳 妮 特", "琳妮特"), ("彡 琳 妮 特", "琳妮特"), ("鼕 林 妮 特", "琳妮特"),
            ("薇 斯 纳", "薇斯纳"), ("\\ 薇 斯 纳", "薇斯纳"), ("0 薇 斯 纳 0", "薇斯纳"), ("匆 0 一 斯 纳", "薇斯纳"),
            ("斯 纳", "薇斯纳"), ("艹 斯 纳", "薇斯纳"), ("产 斯 纳", "薇斯纳"), ("00 斯 纳 0", "薇斯纳"),
            ("", null), ("、 口 匚", null), ("沃 世", null), ("琳 匕", null), ("薇 绅", null),
            ("一 兯 其 纳", null), ("邓 牮 妮 莎", null),
        };

        foreach (var (raw, want) in cases)
        {
            var m = NameMatcher.Match(raw, known);

            if (want is null)
            {
                True(!m.Ok, $"「{raw}」不该认成任何人，却给了 {m.Name}（{m.Reason}）");
                continue;
            }

            True(m.Ok, $"「{raw}」该救回成 {want}，却被拒：" + m.Reason);
            Equal(want, m.Name, $"「{raw}」救回成谁");
        }
    }

    /// <summary>下拉列表按拼音排（用户点名要的）：码点序排出来「安柏」掉到一百多名之后，等于随机。</summary>
    private static void Names_Sort_By_Pinyin()
    {
        var sorted = CharacterNames.SortedByPinyin(new[]
        {
            "安柏", "芭芭拉", "北斗", "琴", "七七", "丽莎", "可莉", "迪卢克", "旅行者/水", "爱可菲",
        });

        var head = string.Join("、", sorted.Take(6));
        Say($"   拼音序前六个：{head}");

        Equal("爱可菲", sorted[0], "ài 排在最前");
        True(Index(sorted, "安柏") < Index(sorted, "芭芭拉"), "ān 该在 bà 前面");
        True(Index(sorted, "芭芭拉") < Index(sorted, "北斗"), "bà 该在 běi 前面（码点序会排反）");
        True(Index(sorted, "迪卢克") < Index(sorted, "可莉"), "dí 该在 kě 前面");
        True(Index(sorted, "可莉") < Index(sorted, "丽莎"), "kě 该在 lì 前面");
        True(Index(sorted, "丽莎") < Index(sorted, "七七"), "lì 该在 qī 前面");
        True(Index(sorted, "七七") < Index(sorted, "琴"), "qī 该在 qín 前面");
        Equal("旅行者/水", CharacterNames.SortedByPinyin(new[] { "旅行者/水", "琴" })[0], "带斜杠的键也要能排（lǚ 在 qín 前面）");
        Equal(2, CharacterNames.SortedByPinyin(new[] { "安柏", "安柏", "琴", " " }).Count, "重复要去掉、空白项要丢掉");
    }

    private static int Index(List<string> list, string item) => list.IndexOf(item);

    /// <summary>
    /// 「该角色无长按」和「长按沿用点按」是两回事，只能靠表里的 noHold 分开 ——
    /// 两者在表里都是 hold:null，混为一谈就会对着有长按的角色说"你不需要填"。
    /// </summary>
    private static void Shipped_Table_Marks_Which_Characters_Have_No_Hold()
    {
        var cfg = ConfigLoader.Load(ShippedConfigPath()).Config;

        True(cfg.Characters["安柏"]["E"].NoHold, "安柏 E 那页没有长按属性行 ⇒ 该角色无长按");
        True(cfg.Characters["安柏"]["E"].Hold is null, "无长按档就不该有 hold 数据");
        True(!cfg.Characters["钟离"]["E"].NoHold && cfg.Characters["钟离"]["E"].Hold is not null, "钟离有长按独立数值");
        True(cfg.Characters["旅行者/水"]["E"].Hold is not null, "水主长按数据不能被这个改动弄丢");
        True(cfg.Characters["迪奥娜"]["E"].Hold is not null, "迪奥娜长按 12 秒（五枚猫爪）还在");

        var sameHold = cfg.Characters
            .Where(kv => kv.Value.TryGetValue("E", out var e) && e.Hold is null && !e.NoHold)
            .Select(kv => kv.Key)
            .OrderBy(k => k, StringComparer.Ordinal)
            .ToList();

        Say($"   有长按字样但没独立数值（沿用点按）：{string.Join("、", sameHold)}");
        True(sameHold.Count > 0 && sameHold.Count < 20, "这一类应该是极少数，突然变多说明抓取或标记错了");

        var noHold = cfg.Characters.Count(kv => kv.Value.TryGetValue("E", out var e) && e.NoHold);
        True(noHold >= 100, $"大部分角色的 E 本来就没有长按档，现在只标了 {noHold} 个 ⇒ 标记没生效");
    }

    /// <summary>
    /// 2026-10-19 用户用安柏抓到的反例：wiki 没有独立长按数值行，不代表游戏里没有长按动作。
    /// 长按瞄准/蓄力/切形态的角色必须等松手；这条名单是手工维护的，新角色遇到就补一行。
    /// </summary>
    private static void HoldInput_List_Covers_Known_Hold_Characters()
    {
        var cfg = ConfigLoader.Load(ShippedConfigPath()).Config;

        True(HoldInput.WaitsForRelease("安柏", cfg.Characters["安柏"]["E"]), "安柏长按瞄准 ⇒ 红条等松手");
        True(HoldInput.WaitsForRelease("北斗", cfg.Characters["北斗"]["E"]), "北斗长按蓄力 ⇒ 红条等松手");
        True(HoldInput.WaitsForRelease("娜维娅", cfg.Characters["娜维娅"]["E"]), "娜维娅长按瞄准 ⇒ 红条等松手");
        True(HoldInput.WaitsForRelease("芙宁娜", cfg.Characters["芙宁娜"]["E"]), "芙宁娜长按切形态 ⇒ 红条等松手");
        True(HoldInput.WaitsForRelease("琳妮特", cfg.Characters["琳妮特"]["E"]), "有独立长按数值 ⇒ 等松手");
        True(!HoldInput.WaitsForRelease("迪希雅", cfg.Characters["迪希雅"]["E"]), "迪希雅没有长按动作 ⇒ 按下即结算");
    }

    /// <summary>
    /// 预处理变体的像素数学。"能不能真把被白球盖住的名字读出来"不靠这里证明 ——
    /// 那是拿用户那张截图跑 tools/OcrProbe 量的（结果记在使用说明 2.1 的表里）；
    /// 这里锁的是契约：亮字掩膜只留下最亮那一撮、自动量程真的拉满黑白场、原样不许被改动。
    /// </summary>
    private static void Ocr_Preprocess_Variants()
    {
        // 40x10 的图，照真机那一行的比例来：左边蓝天、中间白球（亮度是连续渐变，最高 235）、
        // 右边一小撮最亮的字芯（255，占 10%）。做成渐变是因为亮度全挤在几个整数值上时，
        // 分位数会正好压在边界上，测出来的是"并列"而不是"最亮那一撮"。
        var w = 40;
        var h = 10;
        var px = new byte[w * h * 4];

        for (var y = 0; y < h; y++)
        {
            for (var x = 0; x < w; x++)
            {
                var o = (y * w + x) * 4;
                var (r, g, b) = x switch
                {
                    < 24 => (60, 170, 220),
                    < 36 => (225 + (x * 7 + y * 3) % 10, 232 + (x * 5 + y * 2) % 4, 238),
                    _ => (255, 255, 255),
                };
                px[o] = (byte)b;
                px[o + 1] = (byte)g;
                px[o + 2] = (byte)r;
                px[o + 3] = 255;
            }
        }

        var lum = OcrPreprocess.Luminance(px);
        Equal(w * h, lum.Length, "每个像素一个亮度值");
        True(OcrPreprocess.Percentile(lum, 0.0) <= OcrPreprocess.Percentile(lum, 1.0), "分位数得单调");
        True(OcrPreprocess.Percentile(lum, 0.95) > 250, "最亮那撮就是字芯（255）");

        var light = OcrPreprocess.LightMask(px, 0.10);
        var ink = OcrPreprocess.InkRatio(light);
        True(ink > 0.08 && ink < 0.16, $"亮字掩膜只该留下最亮那一撮（~10%），实测 {ink:P1}");

        // 字芯（最亮）必须被留下，白球主体和蓝天必须被丢掉 —— 这就是"白球里认出字"的全部机制
        True(light[((5 * w) + 38) * 4] == 0, "字芯该被涂黑");
        True(light[((5 * w) + 30) * 4] == 255, "白球主体不该被涂黑");
        True(light[((5 * w) + 5) * 4] == 255, "蓝天不该被涂黑");
        True(ink < 0.5, "不许像「暗像素掩膜」那样把整片背景涂黑（真机试过，墨量 83%，OCR 直接读不出）");

        var flat = new byte[w * h * 4];

        for (var i = 0; i < w * h; i++)
        {
            var v = (byte)(200 + i % 30);
            flat[i * 4] = v;
            flat[i * 4 + 1] = v;
            flat[i * 4 + 2] = v;
            flat[i * 4 + 3] = 255;
        }

        var stretched = OcrPreprocess.AutoLevels(flat);
        var min = byte.MaxValue;
        var max = (byte)0;

        for (var i = 0; i < w * h; i++)
        {
            min = Math.Min(min, stretched[i * 4]);
            max = Math.Max(max, stretched[i * 4]);
        }

        Equal(0, min, "自动量程得把黑场拉到 0（最淡的操控行就靠这个）");
        Equal(255, max, "白场拉到 255");

        True(ReferenceEquals(px, OcrPreprocess.Apply(OcrPreprocess.Raw, px)), "「原样」不许复制、不许改动");

        // PartyScanner 只按名字调 Apply，名字接错画法 = 整条预处理白做，这里必须锁住
        True(OcrPreprocess.Apply(OcrPreprocess.Light, px).SequenceEqual(OcrPreprocess.LightMask(px)), "Apply(亮字掩膜) 得真走 LightMask");
        True(OcrPreprocess.Apply(OcrPreprocess.Stretch, px).SequenceEqual(OcrPreprocess.AutoLevels(px)), "Apply(自动量程) 得真走 AutoLevels");
        True(!OcrPreprocess.Apply(OcrPreprocess.Light, px).SequenceEqual(px), "Apply 不许把请求吞掉原样返回");
        Equal("原样,亮字掩膜,自动量程", string.Join(",", OcrPreprocess.VariantOrder), "试的顺序：先最保真，再专治白特效，最后兜最淡的行");
        Equal(0.0, OcrPreprocess.InkRatio(Enumerable.Repeat((byte)255, 40).ToArray()), "全白 = 零墨");
        Equal(1.0, OcrPreprocess.InkRatio(Enumerable.Repeat((byte)0, 40).ToArray()), "全黑 = 满墨");
    }

    /// <summary>
    /// PP-OCR 输入固定 48 高：整条 119 高的条带缩下去字高只剩 ~16px。
    /// 纵向裁到文字带后，同样的 48 高能装下大得多的字。
    /// </summary>
    private static void OcrTrim_Crops_To_Text_Band()
    {
        const int W = 200;
        const int H = 120;
        var buf = new byte[W * H * 4];

        // 背景：每行同色、行间平滑渐变（水平梯度≈0）
        for (var y = 0; y < H; y++)
        {
            var v = (byte)(40 + y * 120 / H);

            for (var x = 0; x < W; x++)
            {
                var i = (y * W + x) * 4;
                buf[i] = v;
                buf[i + 1] = v;
                buf[i + 2] = v;
                buf[i + 3] = 255;
            }
        }

        // 文字带 y=50..70：白字竖笔画（水平梯度很高）
        for (var y = 50; y <= 70; y++)
        {
            for (var x = 40; x < 160; x++)
            {
                if ((x / 4) % 2 == 0)
                {
                    var i = (y * W + x) * 4;
                    buf[i] = 240;
                    buf[i + 1] = 240;
                    buf[i + 2] = 240;
                }
            }
        }

        var (px, w, h) = OcrTrim.ToTextBand(buf, W, H);

        True(!ReferenceEquals(px, buf), "应该真的裁了一刀");
        Equal(W, w, "横向不动");
        True(h < 60 && h >= 20, $"高度应收到文字带附近（实得 {h}）");

        var white = 0;

        for (var i = 0; i < px.Length; i += 4)
        {
            if (px[i] > 200)
            {
                white++;
            }
        }

        True(white > 0, "白字像素不能被裁掉");

        // 全平滑背景：没有字就原样退回，绝不返回空图
        var flat = new byte[W * H * 4];

        for (var i = 0; i < flat.Length; i += 4)
        {
            flat[i] = 100;
            flat[i + 1] = 100;
            flat[i + 2] = 100;
            flat[i + 3] = 255;
        }

        var (same, fw, fh) = OcrTrim.ToTextBand(flat, W, H);
        True(ReferenceEquals(same, flat), "没有字要原样退回");
        Equal(W, fw, "退回时宽度不变");
        Equal(H, fh, "退回时高度不变");
    }

    private static void Matcher_Traveler_Needs_Element_Choice()
    {
        var m = NameMatcher.Match("旅行者", KnownNames);

        Equal("旅行者", m.Name, "游戏里主角只显示「旅行者」，元素分不出来");
        True(m.Ok && m.Name == "旅行者", "匹到旅行者后必须由调用方弹框问元素");
    }

}
