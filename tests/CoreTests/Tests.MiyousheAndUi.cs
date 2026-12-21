using System.Text;
using System.Text.Json.Nodes;
using SinGSH.Core;

namespace SinGSH.Tests;

internal static partial class Program
{
    // —— 米游社自动签到：DS / Cookie / 状态 / 每日判定 ——

    private static void Miyoushe_Ds_Cookie_Classify()
    {
        Equal("1700000000,abc123,3dc5f59e828eca9355cba8d1eb327a5a",
            MiyousheService.BuildDs("test", 1700000000, "abc123"), "DS1 要按 salt&t&r 做 MD5");

        True(MiyousheService.NormalizeCookie("ltoken=abc; ltuid=123") is not null, "ltoken + ltuid 应接受");
        True(MiyousheService.NormalizeCookie("ltoken_v2=abc; ltuid_v2=123; account_id=1") is not null,
            "v2 Cookie + account_id 应接受");
        True(MiyousheService.NormalizeCookie("ltoken=abc") is null, "缺 UID 要拒");
        True(MiyousheService.NormalizeCookie("") is null, "空 Cookie 要拒");

        var parsed = MiyousheService.ParseCookie("LTOKEN=x; Ltuid=1");
        Equal("x", parsed["ltoken"], "Cookie 键名大小写不敏感");

        var masked = MiyousheService.MaskCookie("ltoken=secret-token; ltuid=987654");
        True(!masked.Contains("secret-token") && !masked.Contains("987654"), "掩码不能带任何值");
        True(masked.Contains("ltoken=***"), "掩码要保留键名");

        var ok = MiyousheService.Classify(0, "OK", null, false);
        True(ok.Ok && !ok.AlreadySigned, "retcode 0 应成功");

        var already = MiyousheService.Classify(-5003, "已签到", null, false);
        True(already.Ok && already.AlreadySigned, "-5003 应算今日已签");

        var expired = MiyousheService.Classify(-100, "登录失效", null, false);
        True(expired.NeedLogin, "-100 应要求重新登录");

        var risk = MiyousheService.Classify(0, "OK", null, true);
        True(!risk.Ok && risk.Message.Contains("人机验证"), "带 gt/challenge 不能当成成功");
    }

    private static void Miyoushe_State_Roundtrip()
    {
        var dir = Path.Combine(Path.GetTempPath(), "singsh-miyoushe-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, "miyoushe.json");

        try
        {
            var service = new MiyousheService(path);
            service.Load();
            True(!service.IsLoggedIn, "新状态应是未登录");

            var role = new MiyousheRole("123456789", "cn_gf01", "失序");
            var error = service.SaveLogin("ltoken=secret-token; ltuid=987654; account_id=987654", role);
            True(error is null, "保存登录失败：" + error);
            True(service.IsLoggedIn, "保存后应已登录");
            Equal("失序", service.DisplayName, "昵称要读回来");

            var json = File.ReadAllText(path);
            True(!json.Contains("secret-token"), "落盘不能出现明文 ltoken");
            True(!json.Contains("987654"), "落盘不能出现明文 ltuid");

            var reloaded = new MiyousheService(path);
            reloaded.Load();
            True(reloaded.IsLoggedIn, "重载后应仍登录");
            Equal("123456789", reloaded.State.Uid, "UID 要保留");
            Equal("cn_gf01", reloaded.State.Region, "区服要保留");

            var today = new DateTime(2026, 10, 22, 10, 0, 0);
            True(reloaded.ShouldSignToday(today), "今天没签且已登录 ⇒ 应自动签");
            reloaded.State.LastSignDate = today.ToString("yyyy-MM-dd");
            True(reloaded.IsSignedToday(today), "本机今天签过 ⇒ 已签到");
            True(!reloaded.ShouldSignToday(today), "今天已签 ⇒ 不再签");

            reloaded.State.LastSignDate = "";
            reloaded.State.StatusDate = today.ToString("yyyy-MM-dd");
            reloaded.State.StatusSigned = true;
            True(reloaded.IsSignedToday(today), "状态接口说今天已签 ⇒ 已签到");
            True(!reloaded.ShouldSignToday(today), "状态已签 ⇒ 不再签");
            True(!reloaded.IsSignedToday(today.AddDays(1)), "到了第二天要重新判定");

            reloaded.Logout();
            True(!reloaded.IsLoggedIn, "退出后应未登录");
            var after = File.ReadAllText(path);
            True(!after.Contains("secret-token") && !after.Contains("987654"), "退出后文件里也不能留 Cookie");
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    // —— 快捷键：0.7.26 起每个动作可单独设、也可为空；0.7.27 删掉了 F7 校准预览 ——

    private static void Hotkeys_Table_And_F_Key_Bounds()
    {
        Equal("openHub,teamScan,skillTime,display,resetBars,autoPick,fastPick,fClick,exit", string.Join(",", Hotkeys.All.Select(d => d.Id)),
            "快捷键设置页九个动作（含打开时序助手，不含黑白名单）");

        foreach (var def in Hotkeys.All)
        {
            Equal(Hotkeys.None, def.DefaultVk, $"{def.Id} 出厂必须不设（2026-10-19 用户要求）");
        }

        Equal(Hotkeys.None, Hotkeys.VkOf(null, "teamScan"), "出厂：识别队伍栏也不设");
        Equal(Hotkeys.None, Hotkeys.VkOf(null, "exit"), "出厂：退出也不设");
        Equal(Hotkeys.None, Hotkeys.VkOf(null, "traveler"), "主角设置的热键动作已删除");
        Equal(Hotkeys.None, Hotkeys.VkOf(null, "teamEdit"), "修改队伍角色的热键动作已删除");
        Equal(Hotkeys.None, Hotkeys.VkOf(null, "pickLists"), "黑白名单不需要快捷键");
        True(Hotkeys.Retired.Contains("traveler") && Hotkeys.Retired.Contains("teamEdit")
             && Hotkeys.Retired.Contains("pureMode") && Hotkeys.Retired.Contains("pickLists"),
            "删掉的动作要标成退役，老配置里残留的值不许被报成打错字");
        True(Hotkeys.Find("fastPick") is not null && Hotkeys.Find("display") is not null
             && Hotkeys.Find("fClick") is not null, "核心开关与设置必须能绑快捷键");
        True(Hotkeys.Find("pureMode") is null && Hotkeys.Find("pickLists") is null, "退役动作不许出现在动作表里");
        Equal(Hotkeys.None, Hotkeys.VkOf(null, "乱写的动作"), "不认得的动作名不许凭空造出一个键");

        // 组合键编码与格式化验证（Ctrl / Alt / Shift + 按键）
        var ctrlF1 = Hotkeys.Pack(Hotkeys.FirstF, ctrl: true);
        Equal("Ctrl+F1", Hotkeys.Name(ctrlF1), "Ctrl+F1 名称格式化");
        var ctrlAltShiftZ = Hotkeys.Pack(0x5A, ctrl: true, alt: true, shift: true);
        Equal("Ctrl+Alt+Shift+Z", Hotkeys.Name(ctrlAltShiftZ), "三修饰组合键名称格式化");
        True(Hotkeys.IsBindable(ctrlF1) && Hotkeys.IsBindable(ctrlAltShiftZ), "组合键应可绑定");
        True(Hotkeys.FeatureReservedReason(Hotkeys.Pack(0x46, ctrl: true)) is null, "Ctrl+F 允许绑定，不与单按 F 冲突");
        True(Hotkeys.FeatureReservedReason(0x46) is not null, "单按 F 仍保留给游戏与 F 确认");

        Equal("F1", Hotkeys.Name(Hotkeys.FirstF), "边界：F1");
        Equal("F24", Hotkeys.Name(Hotkeys.LastF), "边界：F24");
        True(Hotkeys.IsFKey(0x70) && Hotkeys.IsFKey(0x87), "F1 和 F24 都算功能键");
        True(!Hotkeys.IsFKey(0x6F) && !Hotkeys.IsFKey(0x88), "差一格的两个方向都不算（0x6F 在 F1 前、0x88 在 F24 后）");
        True(!Hotkeys.IsFKey(Hotkeys.None), "「不设」不是一个键");
        Equal("不设", Hotkeys.Name(0), "0 要打成「不设」，托盘和窗里都靠它");
        Equal("E", Hotkeys.Name(0x45), "全键盘化后字母键要打出字母");
        Equal("键码 254", Hotkeys.Name(0xFE), "认不出的键码要照实打出来，方便查手改坏的文件");
    }

    private static void Hotkeys_Missing_Keeps_Default_But_Zero_Unsets()
    {
        // 「缺失」和「显式 0」必须能分开：现在出厂默认全部不设，缺键只是没配过；
        // 显式 0 是"我明确不要"，两者都不响，但写盘时要把所有动作都写全。
        Equal(Hotkeys.None, Hotkeys.VkOf(new Dictionary<string, int>(), "teamScan"), "老配置里没这段 ⇒ 出厂默认=不设");
        Equal(Hotkeys.None, Hotkeys.VkOf(new Dictionary<string, int> { ["exit"] = 0x70 }, "teamScan"), "只改一个键，别的仍不设");
        Equal(Hotkeys.None, Hotkeys.VkOf(new Dictionary<string, int> { ["teamScan"] = 0 }, "teamScan"), "显式 0 = 明确不要这个快捷键");

        var full = Hotkeys.Full(new Dictionary<string, int> { ["exit"] = 0 });
        Equal(Hotkeys.All.Count, full.Count, "补齐成全部动作再写盘，文件里不许留「缺键」这种含糊状态");
        Equal(0, full["exit"], "清空的那条写 0");
        Equal(0, full["teamScan"], "没提的那条写出厂默认 0");
    }

    private static void Hotkeys_Validate_Catches_Every_Clash()
    {
        var slots = new[] { 49, 50, 51, 52 };

        Equal(0, Hotkeys.Validate(Hotkeys.Full(null), 0x45, slots).Count, "出厂那份不该报任何问题");
        Equal(0, Hotkeys.Validate(Hotkeys.All.ToDictionary(d => d.Id, _ => Hotkeys.None), 0x45, slots).Count,
            "六个全清空是合法状态（用户要求「快捷键要可以为空」）");

        var reservedF = Hotkeys.All.ToDictionary(d => d.Id, _ => Hotkeys.None);
        reservedF["teamScan"] = 0x46;
        True(Hotkeys.Validate(reservedF, 0x45, slots).Any(p => p.Contains("F 键点击确认")),
            "F 已经被「F 键点击确认」占用，不许再绑给别的动作");

        var reservedSpace = Hotkeys.All.ToDictionary(d => d.Id, _ => Hotkeys.None);
        reservedSpace["teamScan"] = 0x20;
        True(Hotkeys.Validate(reservedSpace, 0x45, slots).Any(p => p.Contains("空格不适合做全局热键")),
            "空格不适合做全局热键，不许绑给任何动作");

        var letter = Hotkeys.Full(null);
        letter["teamScan"] = 0x41;   // A
        Equal(0, Hotkeys.Validate(letter, 0x45, slots).Count, "全键盘放开后字母键是合法热键（0.7.19 起）");

        var clash = Hotkeys.Full(null);
        clash["teamScan"] = 0x7A;
        clash["exit"] = 0x7A;
        var msgs = Hotkeys.Validate(clash, 0x45, slots);
        Equal(1, msgs.Count, $"撞键要报且只报一条：{string.Join(" | ", msgs)}");
        True(msgs[0].Contains("退出") && msgs[0].Contains("识别队伍栏角色"), "得点名是哪两个动作：" + msgs[0]);

        // 抢计时链路的键：这两种只有在用户手改 JSON 把 skillKey/switchKeys 挪到 F 键上才会出现
        var stealsSlot = Hotkeys.Full(null);
        stealsSlot["fastPick"] = 0x70;
        True(Hotkeys.Validate(stealsSlot, 0x45, new[] { 0x70, 50, 51, 52 }).Any(p => p.Contains("切号位")), "和切号位撞要拒");
        stealsSlot["fastPick"] = Hotkeys.Pack(0x70, ctrl: true);
        Equal(0, Hotkeys.Validate(stealsSlot, 0x45, new[] { 0x70, 50, 51, 52 }).Count, "加了 Ctrl 组合（Ctrl+切人键）不冲突应放行");

        var stealsSkill = Hotkeys.Full(null);
        stealsSkill["fastPick"] = 0x70;
        True(Hotkeys.Validate(stealsSkill, 0x70, slots).Any(p => p.Contains("战技键")), "和战技键撞要拒");
        stealsSkill["fastPick"] = Hotkeys.Pack(0x70, ctrl: true);
        Equal(0, Hotkeys.Validate(stealsSkill, 0x70, slots).Count, "加了 Ctrl 组合（Ctrl+战技键）不冲突应放行");

        Equal(1, Hotkeys.UnknownIds(new Dictionary<string, int> { ["teamscan"] = 122, ["skillTime"] = 122 }).Count,
            "动作名打错（大小写也算）要报出来，否则那条永远不生效");
    }

    /// <summary>
    /// 「按下触发 CD」名单的写盘契约：文件里没有这个键时，先按出厂名单铺开再增删；
    /// 否则用户取消安柏会得到"只剩安柏"这种反直觉结果。其余内容一律不动。
    /// </summary>
    /// <summary>
    /// 「设成无」时把最后显示的数字写进 cdLast/durLast；改成普通数值时把这两个键清掉。
    /// 这样用户改过 12→11、再点无并保存，重新打开仍能显示 11（而不是退回 BWIKI 的 12）。
    /// </summary>
    private static void Override_Writer_Keeps_Last_Value_For_None()
    {
        var dir = Path.Combine(Path.GetTempPath(), "singsh-last-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, "characters.json");

        try
        {
            File.WriteAllText(path, SampleJson);
            var r = ConfigWriter.WriteOverrideFile(path, "沃雅妮莎", "E/tap", null, "无", null, null, null, "11");
            True(r.Ok && r.Error is null, "写「无」+ durLast 被拒：" + r.Error);

            var cfg = ConfigLoader.Load(path).Config;
            var o = cfg.Overrides["沃雅妮莎"]["E/tap"];
            Equal("无", o.Dur, "dur 应写成无");
            Equal("11", o.DurLast, "设成无之前的值 11 要留在 durLast");

            True(ConfigWriter.WriteOverrideFile(path, "沃雅妮莎", "E/tap", null, "11", null, null).Ok, "改回 11 被拒");
            var o2 = ConfigLoader.Load(path).Config.Overrides["沃雅妮莎"]["E/tap"];
            Equal("11", o2.Dur, "改回数值后 dur=11");
            True(o2.DurLast is null, "改回普通数值后 durLast 应被清掉，避免下次误用旧值");
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    private static void HoldInput_Writer_Seeds_Defaults_And_Edits()    {
        var dir = Path.Combine(Path.GetTempPath(), "singsh-holdinput-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, "characters.json");

        try
        {
            File.WriteAllText(path, SampleJson);
            var remove = ConfigWriter.WriteHoldInputFile(path, "安柏", holdInput: false);
            True(remove.Ok && remove.Error is null, "取消安柏写入被拒：" + remove.Error);

            var cfg = ConfigLoader.Load(path).Config;
            var set = HoldInput.Resolve(cfg.Settings.HoldInputCharacters);
            True(!set.Contains("安柏"), "取消勾选后安柏应移出名单（按下起算）");
            True(set.Contains("北斗") && set.Contains("娜维娅") && set.Contains("芙宁娜"),
                "没动过的出厂名单要保留，不能被一次取消清空");
            Equal(16, cfg.Characters["沃雅妮莎"]["E"].Tap!.Cd!.Value, "characters 段不许被碰");
            Equal("迪希雅", cfg.FindSlot(2)!.Character, "team 不许被碰");

            True(ConfigWriter.WriteHoldInputFile(path, "迪希雅", holdInput: true).Ok, "加迪希雅写入被拒");
            var set2 = HoldInput.Resolve(ConfigLoader.Load(path).Config.Settings.HoldInputCharacters);
            True(set2.Contains("迪希雅") && !set2.Contains("安柏"), "加迪希雅后安柏仍应为不在名单");
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    private static void Hotkeys_Writer_Keeps_Everything_Else()
    {        var dir = Path.Combine(Path.GetTempPath(), "singsh-hotkeys-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, "characters.json");

        try
        {
            File.WriteAllText(path, SampleJson);
            var r = ConfigWriter.WriteHotkeysFile(path, new Dictionary<string, int> { ["teamScan"] = 0x71, ["exit"] = Hotkeys.None });
            True(r.Ok && r.Error is null, "写入被拒：" + r.Error);

            var cfg = ConfigLoader.Load(path).Config;
            Equal(0x71, cfg.Settings.Hotkeys["teamScan"], "识别队伍改成 F2");
            Equal(0, cfg.Settings.Hotkeys["exit"], "退出清空 = 文件里写 0，不是删掉这个键");
            Equal(Hotkeys.All.Count, cfg.Settings.Hotkeys.Count, "全部热键一次写全（退役的 traveler/teamEdit/pureMode 被冲掉）");
            Equal(16, cfg.Characters["沃雅妮莎"]["E"].Tap!.Cd!.Value, "characters 段不许被碰");
            Equal("迪希雅", cfg.FindSlot(2)!.Character, "team 不许被碰");
            True(File.ReadAllText(path).Contains("team 只填 4 个名字"), "// 注释键被丢了");
            True(File.ReadAllText(path + ".bak").Contains("\"skillKey\": 69"), ".bak 得是改键之前那份");

            var brokenPath = Path.Combine(dir, "broken.json");
            // 出厂配置本身已经有一段 hotkeys，直接再插一段会变成重复键（解析器取最后一段）
            // 先把它改名成 //hotkeys 当注释，再插入这份手改坏的。
            var brokenSource = SampleJson.Replace("\"hotkeys\"", "\"//hotkeys\"")
                .Replace("\"skillKey\": 69",
                    "\"skillKey\": 69, \"hotkeys\": { \"teamscan\": 122, \"autoPick\": 122, \"skillTime\": 122 }");
            File.WriteAllText(brokenPath, brokenSource);
            var warns = ConfigLoader.Load(brokenPath).Warnings;
            True(warns.Any(w => w.Contains("teamscan")), $"写错动作名要响亮报出来：{string.Join(" | ", warns)}");
            True(warns.Any(w => w.Contains("同一个键")), $"手改撞键要报出来：{string.Join(" | ", warns)}");
            Equal(122, ConfigLoader.Load(brokenPath).Config.Settings.Hotkeys.GetValueOrDefault("autoPick", 0),
                "报 warning 的同时正常那几条值还在");
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    private static void Hotkeys_Shipped_Config_Parses()
    {
        var loaded = ConfigLoader.Load(ShippedConfigPath());

        // 交付配置里 hotkeys 段一旦塞进非数字的键（比如注释 "//"），整份配置会解析失败 —— 程序直接起不来
        Equal(Hotkeys.All.Count, loaded.Config.Settings.Hotkeys.Count, "出厂配置要把全部热键写全");

        foreach (var def in Hotkeys.All)
        {
            Equal(def.DefaultVk, Hotkeys.VkOf(loaded.Config.Settings.Hotkeys, def.Id),
                $"{def.Id} 的出厂键和代码里说得不一样（托盘菜单、日志、窗里显示的就不是真在响的那个键）");
        }

        Equal(0, loaded.Warnings.Count(w => w.StartsWith("热键", StringComparison.Ordinal)),
            "出厂配置自己不该报热键问题：" + string.Join(" | ", loaded.Warnings));
    }

    /// <summary>
    /// 0.7.27 用户说「删除掉F7的功能和设置」⇒ 校准预览整条撤掉。
    /// 这条用例锁三件事：动作表里不能有它、老配置里残留的那个键不许变成天天报的假 warning、下次保存要把它冲掉。
    /// </summary>
    /// <summary>
    /// 0.7.28：名字在表里查不到 ⇒ 整次拒写。真机日志 05:08 那条 `2号位「沃」在 characters 里没有条目`
    /// 是旧版"写进去 + 事后报 warning"留下的，那一格从此永远显示无数据。
    /// </summary>
    private static void Team_Write_Refuses_Names_Not_In_Table()
    {
        var known = new[] { "香菱", "班尼特", "琳妮特", "旅行者/水", "沃雅妮莎", "迪希雅" };
        var r = ConfigWriter.BuildTeamJson(SampleJson, new[] { "香菱", "沃", "班尼特", "水主" }, known);

        True(!r.Ok, "表里没有的名字必须整次拒，不能写进去再报 warning");
        True(r.Error!.Contains("沃"), $"要点名是哪个名字：{r.Error}");
        Equal("沃", r.Unknown[0], "Unknown 列表也要带着它");

        var dir = Path.Combine(Path.GetTempPath(), "singsh-unknown-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, "characters.json");

        try
        {
            File.WriteAllText(path, SampleJson);
            True(!ConfigWriter.WriteTeamFile(path, new[] { "香菱", "沃", "班尼特", "水主" }, known).Ok, "文件级也要拒");
            Equal(SampleJson.Trim(), File.ReadAllText(path).Trim(), "被拒的那次文件必须一个字没动");
            True(!File.Exists(path + ".bak"), "被拒的那次不许留 .bak（留了会把下一次正常保存的备份盖掉，回滚就回到错的那份）");

            True(ConfigWriter.WriteTeamFile(path, new[] { "香菱", "班尼特", "琳妮特", "水主" }, known).Ok, "四个名字都在表里时被误拒");
            Equal("香菱", ConfigLoader.Load(path).Config.FindSlot(1)!.Character, "正常那条得真写进去");
            Equal("水主", ConfigLoader.Load(path).Config.FindSlot(4)!.Character, "旅行者/水 这类别名要认得（不能当成查无此人）");
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    /// <summary>显示设置那五个数值：读回来、只改这五个、边界与脏输入。</summary>
    private static void Overlay_Tuning_Roundtrip_And_Ranges()
    {
        var c = new OverlayConfig
        {
            NumberSize = 30, FirstRowRatio = 0.26, RowStepRatio = 0.08, RightEdgeRatio = 0.81, Scale = 1.2,
            Style = "numbers", Anchor = "party", WidthRatio = 0.07,
        };

        var read = OverlayTuning.From(c);
        Equal(5, read.Count, "五个数值（widthRatio 那种 bars 才用的不许进来）");
        Equal(30, read["numberSize"], "字号读错了");
        Equal(0.0844, OverlayTuning.Defaults["rowStepRatio"], "出厂值必须等于代码默认（「恢复出厂」按的就是它）");
        Equal(0, OverlayTuning.Validate(read).Count, "刚从配置读出来的那份得判为合法，否则窗子一开就报错");

        OverlayTuning.Apply(c, new Dictionary<string, double> { ["numberSize"] = 44, ["scale"] = 0.8 });
        Equal(44, c.NumberSize, "Apply 没改字号");
        Equal(0.8, c.Scale, "Apply 没改倍率");
        Equal("numbers", c.Style, "Apply 不许碰 style");
        Equal("party", c.Anchor, "Apply 不许碰 anchor");
        Equal(0.07, c.WidthRatio, "Apply 不许碰没给的键");
        Equal(0.26, c.FirstRowRatio, "Apply 不许碰没给的键");
        OverlayTuning.Apply(c, new Dictionary<string, double> { ["numberSize"] = double.NaN });
        // 注意：这里不能用 Equal(double) —— Equal 里是 Math.Abs(a-b)>0.001，而任何与 NaN 的比较都是 false，
        // NaN 会被判成"和 44 相等"，用例照样绿（变异测试当场抓出来的）
        True(!double.IsNaN(c.NumberSize) && c.NumberSize == 44, $"NaN 不许盖进配置（会把数字画成看不见），实际 NumberSize={c.NumberSize}");

        var edge = OverlayTuning.From(new OverlayConfig());
        edge["numberSize"] = 8;
        edge["scale"] = 5;
        Equal(0, OverlayTuning.Validate(edge).Count, "正好压线（min / max）要放行");
        edge["numberSize"] = 7.9;
        edge["scale"] = 5.1;
        Equal(2, OverlayTuning.Validate(edge).Count, $"两个方向各差一格都要拒：{string.Join(" | ", OverlayTuning.Validate(edge))}");
        True(OverlayTuning.Validate(edge).All(p => p.Contains("没改")), "越界的说明要讲清「这一项没改」，别让人以为整体生效了");

        edge["numberSize"] = 26;
        edge["scale"] = 1;
        edge["rowStepRatio"] = double.NaN;
        True(OverlayTuning.Validate(edge).Any(p => p.Contains("不是个数")), "NaN 要点名");
        edge["rowStepRatio"] = 0.0865;
        edge.Remove("firstRowRatio");
        True(OverlayTuning.Validate(edge).Any(p => p.Contains("没填")), "缺一项要点名，不许静默按默认写盘");

        Equal(12.5, OverlayTuning.Parse("１２．５") ?? -1, "全角数字要认（中文输入法打出来的就是这个）");
        Equal(26, OverlayTuning.Parse(" 26 ") ?? -1, "前后空格要吞");
        True(OverlayTuning.Parse("") is null && OverlayTuning.Parse("乱填") is null && OverlayTuning.Parse("1e999") is null,
            "空 / 脏字 / 无穷大 都算「打不出来」，返回 null 而不是 0");
    }

    /// <summary>写 overlay：只动那五个键 + 收起开关，其余（含注释键、style、characters）原样。</summary>
    private static void Writer_Overlay_Keeps_Everything_Else()
    {
        var dir = Path.Combine(Path.GetTempPath(), "singsh-overlay-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, "characters.json");

        try
        {
            File.WriteAllText(path, SampleJsonWithOverlay);
            var numbers = OverlayTuning.From(new OverlayConfig { NumberSize = 34, FirstRowRatio = 0.24, RowStepRatio = 0.09, RightEdgeRatio = 0.83, Scale = 1.1 });
            var r = ConfigWriter.WriteOverlayFile(path, numbers, false);
            True(r.Ok && r.Error is null, "写入被拒：" + r.Error);

            var back = ConfigLoader.Load(path).Config;
            Equal(34, back.Overlay.NumberSize, "字号没写进去");
            Equal(0.09, back.Overlay.RowStepRatio, "行距没写进去");
            True(!back.Overlay.HideWhenGameUnfocused, "收起开关要写成 false");
            Equal("numbers", back.Overlay.Style, "style 被顺手改了");
            Equal(0.09, back.Overlay.WidthRatio, "widthRatio 被顺手改了");
            Equal(16, back.Characters["沃雅妮莎"]["E"].Tap!.Cd!.Value, "characters 段被碰了");
            Equal("迪希雅", back.FindSlot(2)!.Character, "team 被碰了");
            True(File.ReadAllText(path).Contains("team 只填 4 个名字"), "overlay 里/顶层的注释键被丢了");
            True(File.ReadAllText(path + ".bak").Contains("\"style\": \"numbers\""), ".bak 得是改之前那份");

            var bad = OverlayTuning.From(new OverlayConfig());
            bad["scale"] = 99;
            var refused = ConfigWriter.BuildOverlayJson(File.ReadAllText(path + ".bak"), bad, true);
            True(!refused.Ok && refused.Error!.Contains("整体倍率"), $"越界值要整次拒并点名：{refused.Error}");
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    private static void Writer_Overlay_Colors()
    {
        var dir = Path.Combine(Path.GetTempPath(), "singsh-colors-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, "characters.json");

        try
        {
            File.WriteAllText(path, SampleJsonWithOverlay);
            var numbers = OverlayTuning.From(new OverlayConfig());
            var colors = new OverlayColors
            {
                ECd = "#abc",
                EDur = "#112233",
                QCd = "#445566",
                QDur = "#778899",
                Alpha = 180,
            };

            var r = ConfigWriter.WriteOverlayFile(path, numbers, true, colors);
            True(r.Ok && r.Error is null, "写颜色被拒：" + r.Error);

            var back = ConfigLoader.Load(path).Config;
            Equal("#AABBCC", back.Overlay.Colors.ECd, "#abc 要归一化成 #AABBCC");
            Equal("#112233", back.Overlay.Colors.EDur, "E DUR 没写进去");
            Equal("#445566", back.Overlay.Colors.QCd, "Q CD 没写进去");
            Equal("#778899", back.Overlay.Colors.QDur, "Q DUR 没写进去");
            Equal(180, back.Overlay.Colors.Alpha, "统一透明度没写进去");

            var bad = ConfigWriter.BuildOverlayJson(File.ReadAllText(path + ".bak"), numbers, true,
                new OverlayColors { ECd = "red" });
            True(!bad.Ok && bad.Error!.Contains("eCd"), $"非法颜色要整次拒并点名：{bad.Error}");
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    /// <summary>开机自启的命令行拼装与路径比对（只测纯逻辑，不碰注册表）。</summary>
    private static void AutoStart_Command_Path_Logic()
    {
        var exe = @"C:\Program Files\SinGSH\SinGSH.exe";
        var command = AutoStartCommand.For(exe);
        Equal($"\"{exe}\"", command, "Run 值要给路径加引号（路径里有空格）");
        Equal(exe, AutoStartCommand.ExtractPath(command), "从 Run 值里要能取回原路径");
        Equal(exe, AutoStartCommand.ExtractPath(exe), "没加引号的路径也要能取回");
        True(AutoStartCommand.Matches(command, exe), "指向当前 exe 的值算有效");
        True(AutoStartCommand.Matches(command, exe.ToUpperInvariant()), "路径比较忽略大小写");
        True(!AutoStartCommand.Matches(command, @"C:\Old\SinGSH.exe"), "指向旧位置的值必须判为不匹配（要刷新）");
        True(!AutoStartCommand.Matches(null, exe) && !AutoStartCommand.Matches("", exe), "没有值时不算开着");
        True(AutoStartCommand.ExtractPath("\"\"") is null, "空引号不算路径");
    }

    /// <summary>
    /// 队伍栏「这一帧画全了没有」的判据。样本全部取自真机日志（2026-10-25 抓的 20261021 那批），
    /// 判据错了就有两种病：整套 OCR 白跑，或者把"只剩一行"的半张队伍栏判成当前号位。
    /// </summary>
    private static void PartyBar_Visibility_Real_Samples()
    {
        var min4k = PartyBarVisibility.MinBrightPixels(54, 47);    // 4K：章 54×47
        var min1080 = PartyBarVisibility.MinBrightPixels(27, 24); // 1080p：章 27×24

        // 健康帧（20261021 15:28:07）：四行章都画着（当前号位是灰底章：白 0、灰 422）
        var healthy = new List<(int, int)> { (4, 455), (19, 409), (422, 0), (14, 423) };
        True(PartyBarVisibility.IsBarVisible(healthy, min4k), "四行章都在 ⇒ 队伍栏算画全了");
        True(PartyBarVisibility.IsRowVisible(422, 0, min4k), "当前号位是灰底章（白 0）也算画出来");

        // 半张帧（20261021 15:28:17）：只有第 2 行还留着上一帧的章（灰 648）
        var half = new List<(int, int)> { (0, 0), (648, 0), (18, 0), (0, 0) };
        True(!PartyBarVisibility.IsBarVisible(half, min4k), "半张队伍栏 ⇒ 不可用（否则号位会被判成 2 号）");
        True(!PartyBarVisibility.IsRowVisible(0, 0, min4k), "整行全黑 ⇒ 那行没画出来");
        True(PartyBarVisibility.IsRowVisible(648, 0, min4k), "这一行自己算画出来了，但整条队伍栏仍不可用");

        // 全黑帧（20261021 15:28:27）
        var black = new List<(int, int)> { (0, 0), (0, 0), (0, 0), (0, 0) };
        True(!PartyBarVisibility.IsBarVisible(black, min4k), "全黑 ⇒ 不可用");

        // 门槛边界与分辨率缩放
        True(PartyBarVisibility.IsRowVisible(min4k, 0, min4k), "刚好压线算画出来");
        True(!PartyBarVisibility.IsRowVisible(min4k - 1, 0, min4k), "差一格就不算");
        True(!PartyBarVisibility.IsBarVisible(new List<(int, int)>(), min4k), "没有样本按不可用处理");
        True(PartyBarVisibility.IsRowVisible(120, 100, min1080), "1080p 的门槛按章面积缩放");
    }

    /// <summary>
    /// 0.7.29 的病根：用户取消勾选「切出游戏收起遮罩」之后遮罩再也不出现 —— 因为"显示"那句
    /// 被写在 <c>if (hideWhenUnfocused)</c> 里面，取消后那个分支永远不进。
    /// 八种组合逐个钉死，尤其是"游戏不在前台 + 已取消收起"这一格。
    /// </summary>
    private static void Overlay_Visibility_Rule()
    {
        True(OverlayVisibility.ShouldShow(true, true, false), "游戏在前台：该显示");
        True(OverlayVisibility.ShouldShow(true, false, false), "在前台且没开收起：该显示");
        True(!OverlayVisibility.ShouldShow(false, true, false), "切出游戏且开着收起：该藏起来（这是这个开关唯一该藏人的情况）");
        True(OverlayVisibility.ShouldShow(false, false, false), "切出游戏但**取消了收起**：必须显示 —— 0.7.29 就是这里错了");
        True(OverlayVisibility.ShouldShow(false, true, true), "开着预览窗：即使游戏不在前台也得显示，否则拖滑块看不到效果");
        True(OverlayVisibility.ShouldShow(false, false, true), "预览钉住 + 取消收起：显示");
        True(OverlayVisibility.ShouldShow(true, true, true), "三种条件同时成立：显示");
        True(!OverlayVisibility.ShouldShow(false, true, false), "同一条重复一次：只有这一种组合该藏");
    }

    private static void Palette_Luminance_And_Contrast_Math()
    {
        Equal(0, Palette.Luminance("#000000"), "纯黑亮度得是 0");
        Equal(1, Palette.Luminance("#ffffff"), "纯白亮度得是 1");
        Equal(0.2159, Palette.Luminance("#808080"), "中灰按 WCAG 曲线是 0.216，不是 0.5");
        Equal(Palette.Luminance("#880088"), Palette.Luminance("#808"), "三位缩写按 CSS 规则逐位复制（#808 = #880088，不是 #888888）");
        Equal(0, Palette.Luminance("乱写"), "认不了的串按 0 处理，不许抛");
        Equal(0, Palette.Luminance(null), "null 也不许抛");
        Equal(0, Palette.Luminance(""), "空串也不许抛");

        Equal(21, Palette.Contrast("#000000", "#ffffff"), "黑白对比度得是 21");
        Equal(1, Palette.Contrast("#1e1e2e", "#1e1e2e"), "自己跟自己比得是 1");
        Equal(Palette.Contrast(Palette.Text, Palette.Base), Palette.Contrast(Palette.Base, Palette.Text), "对比度要对称（谁亮谁暗无所谓）");
        True(Palette.Contrast(Palette.Text, Palette.Base) > 10, $"正文 Text 压 Base 得有 10:1 以上，实测 {Palette.Contrast(Palette.Text, Palette.Base):0.0}");
    }

    private static void Palette_TextOn_Picks_The_Readable_Ink()
    {
        Equal(Palette.InkDark, Palette.TextOn(Palette.Yellow), "亮底（黄）该用深墨");
        Equal(Palette.InkDark, Palette.TextOn(Palette.Lavender), "亮底（淡紫胶囊）该用深墨");
        Equal(Palette.InkLight, Palette.TextOn(Palette.Base), "暗底该用白墨");
        Equal(Palette.InkLight, Palette.TextOn(Palette.Surface0), "行底（surface0）该用白墨");

        // 中间态：阈值判法最容易在这里翻车（HTML 对比页实测：中蓝底配白字只有 4.03:1）
        Equal(Palette.InkDark, Palette.TextOn("#5e81ac"), "中蓝底要挑对比度更高的那个，不是按「亮不亮」猜");
        True(Palette.Contrast(Palette.TextOn("#5e81ac"), "#5e81ac") >= 4.5, "挑完的那个墨必须真够正文用");

        var bad = Palette.Audit(Palette.Surfaces);
        Equal(0, bad.Count, "整套 Mocha 色当底时有一种配不出可读墨 ⇒ " + string.Join(" | ", bad));

        foreach (var back in Palette.Surfaces)
        {
            True(Palette.Contrast(Palette.TextOn(back), back) >= 4.5, $"{back} 上自动选的墨不够 4.5:1");
        }
    }

    private static void Palette_Audit_Fails_Loudly_On_A_Low_Contrast_Pair()
    {
        // 中灰：深墨白墨都不到 4.5 —— Audit 必须报，不能返回空（返回空就等于这条自检没牙）
        var mid = "#797979";
        True(Palette.Contrast(Palette.InkDark, mid) < 4.5 && Palette.Contrast(Palette.InkLight, mid) < 4.5,
            $"先确认这块底确实两种墨都不够（深 {Palette.Contrast(Palette.InkDark, mid):0.00} / 浅 {Palette.Contrast(Palette.InkLight, mid):0.00}）");

        var bad = Palette.Audit([mid]);
        Equal(1, bad.Count, "这种底必须被点名");
        True(bad[0].Contains(mid), "报告里要带上是哪块底：" + bad[0]);
        Equal(0, Palette.Audit([Palette.Base, Palette.Surface0]).Count, "正常的底不许误报");
    }

    /// <summary>
    /// 0.7.27 用户说「删除掉F7的功能和设置」⇒ 校准预览整条撤掉。
    /// 这条用例锁三件事：动作表里不能有它、老配置里残留的那个键不许变成天天报的假 warning、下次保存要把它冲掉。
    /// </summary>
    private static void Preview_Hotkey_Fully_Removed()
    {
        True(Hotkeys.Find("preview") is null, "「preview」还挂在动作表上 = 没删净");
        Equal(Hotkeys.None, Hotkeys.VkOf(null, "preview"), "删掉的动作不该还有出厂键");
        True(Hotkeys.Retired.Contains("preview"), "要标成「已退役」，否则 0.7.26 那份配置里的 preview 键会被报成「打错字」");
        True(!Hotkeys.All.Any(d => d.Label.Contains("校准")), "托盘窗里也不许再出现校准预览那一行");

        var dir = Path.Combine(Path.GetTempPath(), "singsh-retired-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, "characters.json");

        try
        {
            // 0.7.26 出厂配置长这样：里面还带着 "preview": 118。
            // 先把当前出厂配置自带的 hotkeys 改成注释键，避免 JSON 重复键让解析器取到后面那段全 0。
            var legacy = SampleJson.Replace("\"hotkeys\"", "\"//hotkeys\"")
                .Replace("\"skillKey\": 69",
                    "\"skillKey\": 69, \"hotkeys\": { \"teamScan\": 122, \"preview\": 118, \"exit\": 123 }");
            File.WriteAllText(path, legacy);

            var loaded = ConfigLoader.Load(path);
            Equal(0x7A, Hotkeys.VkOf(loaded.Config.Settings.Hotkeys, "teamScan"), "残留 preview 键不许牵连正常的 F11");
            Equal(0, loaded.Warnings.Count(w => w.Contains("preview")),
                $"已退役的键不该报 warning（用户什么都没做错）：{string.Join(" | ", loaded.Warnings)}");
            True(loaded.Warnings.Count(w => w.StartsWith("热键", StringComparison.Ordinal)) == 0, "残留 preview 也不该报撞键");

            True(ConfigWriter.WriteHotkeysFile(path, loaded.Config.Settings.Hotkeys).Ok, "保存被拒");
            var text = File.ReadAllText(path);
            True(!text.Contains("\"preview\""), "保存一次就要把退役键从文件里冲掉，别让它永远躺在配置里");
            Equal(Hotkeys.All.Count, ConfigLoader.Load(path).Config.Settings.Hotkeys.Count, "写回去的是全部动作键那份（退役的那个被冲掉）");
            Equal(0x7A, ConfigLoader.Load(path).Config.Settings.Hotkeys["teamScan"], "冲掉退役键时不许把用户配的 F11 一起弄丢");
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }
    /// <summary>双风共鸣：≥2 个风才 −5%，且不叠加；主角按元素数，不按玩家自取的名字。</summary>
    private static void Resonance_Double_Anemo_Rules()
    {
        Equal(1.0, Resonance.CooldownFactor(["芭芭拉", "莫娜", "安柏", "凯亚"], ""), "四个非风 ⇒ 不动冷却");
        Equal(1.0, Resonance.CooldownFactor(["砂糖", "芭芭拉", "莫娜", "安柏"], ""), "只有一个风 ⇒ 不触发（这条是反面）");
        Equal(0.95, Resonance.CooldownFactor(["梦见月瑞希", "砂糖", "芭芭拉", "莫娜"], ""), "两个风 ⇒ ×0.95");
        Equal(0.95, Resonance.CooldownFactor(["砂糖", "枫原万叶", "流浪者", "琴"], ""), "四个风也只减一次 5%，不会变成 ×0.857");
        Equal(0.95, Resonance.CooldownFactor(["风主", "砂糖", "芭芭拉", "莫娜"], "风"), "主角那格写「风主」且元素设成风 ⇒ 算两个风");
        Equal(1.0, Resonance.CooldownFactor(["水主", "砂糖", "芭芭拉", "莫娜"], "水"), "水主 + 一个风 ⇒ 只有一个风，不触发");
        Equal(1.0, Resonance.CooldownFactor(["", "砂糖", "芭芭拉", "莫娜"], ""), "空着的那一格不算人");
        Equal(1.0, Resonance.CooldownFactor(["奇偶", "砂糖", "芭芭拉", "莫娜"], ""), "元素查不到的角色（奇偶）不猜它是风 ⇒ 宁可少减");
        Equal(2, Resonance.CountAnemo(["砂糖", "枫原万叶", "菲谢尔", "香菱"], ""), "顺手钉一下计数本身");
        Equal(0, Resonance.CountAnemo(["菲谢尔", "香菱", "安柏", "七七"], ""), "一队里一个风都没有 ⇒ 计数必须是 0");
    }

    /// <summary>共鸣和前摇的先后顺序：先缩再加。反过来会把 0.3 秒削成 0.285 秒。</summary>
    private static void Windup_Applies_After_Resonance()
    {
        var tap = new SkillVariant { Cd = 32 };
        var hold = new SkillVariant { Cd = 32 };

        Equal(30.6, CooldownWindup.For(tap, PressKind.Tap, 0.95) ?? -1, "32 × 0.95 + 0.2 = 30.6（芭芭拉双风点按）");
        Equal(30.4, CooldownWindup.For(hold, PressKind.Hold, 0.95) ?? -1, "长按吃共鸣缩、不吃前摇");
        Equal(32.2, CooldownWindup.For(tap, PressKind.Tap, 1.0) ?? -1, "没触发共鸣时就是表值 + 前摇");
        Equal(32.0, CooldownWindup.For(hold, PressKind.Hold, 1.0) ?? -1, "没共鸣、长按 ⇒ 原样");
        Equal(null, CooldownWindup.For(new SkillVariant { Cd = null }, PressKind.Tap, 0.95), "没冷却值不该被共鸣造出一条");
        Equal(0.0, CooldownWindup.For(new SkillVariant { Cd = 0 }, PressKind.Tap, 0.95) ?? -99, "cd=0（明确不画）不该被加成 0.3");
    }

    /// <summary>
    /// 元素表和数值表必须对得上 —— 两张表分开维护，早晚会漂；这条就是那根钉子。
    /// 允许「未知」（空串）的名单写死在这里，新增角色没元素时会红，而不是悄悄不算风。
    /// </summary>
    private static void Element_Map_Covers_Shipped_Table()
    {
        var cfg = ConfigLoader.Load(ShippedConfigPath()).Config;
        var unknown = cfg.Characters.Keys.Where(n => CharacterElements.Of(n).Length == 0).OrderBy(n => n, StringComparer.Ordinal).ToList();
        Equal("奇偶·女性,奇偶·男性", string.Join(",", unknown), "元素查不到的角色只有这一份名单（新增了就要么补数据、要么写清理由）");

        var bogus = cfg.Characters.Keys.Select(CharacterElements.Of)
            .Where(e => e.Length > 0 && !CharacterNames.TravelerElements.Contains(e)).ToList();
        Equal(0, bogus.Count, "元素值只能是那七个字");

        var anemo = cfg.Characters.Keys.Count(n => CharacterElements.Of(n) == CharacterElements.Anemo);
        True(anemo >= 15, $"风属性角色数量看着不对（{anemo} 个），像是抓漏了");
        True(cfg.Characters.Count >= 120, $"表里只剩 {cfg.Characters.Count} 个人，元素表覆盖不该跟着塌");
    }

    /// <summary>裁边：两字名那种"大片留白 + 一小截字"必须被裁出来，且不能把字裁掉。</summary>
    private static void Trim_Crops_Whitespace()
    {
        const int W = 200;
        const int H = 40;
        var buf = new byte[W * H * 4];

        for (var i = 0; i < buf.Length; i += 4)
        {
            buf[i] = 20; buf[i + 1] = 20; buf[i + 2] = 24; buf[i + 3] = 255;
        }

        // 右边一小块白字（七七那种：只有两个字、还靠右）
        for (var y = 10; y < 30; y++)
        {
            for (var x = 150; x < 172; x++)
            {
                var i = (y * W + x) * 4;
                buf[i] = 240; buf[i + 1] = 240; buf[i + 2] = 240;
            }
        }

        var (px, w, h) = OcrTrim.ToContent(buf, W, H);

        True(w < 60, $"宽度该从 {W} 收到几十（实得 {w}），否则等于没裁");
        True(h < 40, $"高度该从 {H} 收到几十（实得 {h}）");
        True(w >= 22 && h >= 20, $"不能把字裁掉（{w}x{h} 至少容得下 22x20）");

        var white = 0;

        for (var i = 0; i < px.Length; i += 4)
        {
            if (px[i] > 200 && px[i + 1] > 200 && px[i + 2] > 200)
            {
                white++;
            }
        }

        Equal(22 * 20, white, "白字像素一个都没丢");

        // 反面：整条都是字时不该乱裁；整条没字时原样退回（不能返回空图）
        var full = new byte[100 * 20 * 4];
        for (var i = 0; i < full.Length; i += 4)
        {
            full[i] = (byte)(i % 251); full[i + 1] = 250; full[i + 2] = 250; full[i + 3] = 255;
        }

        var (_, fw, _) = OcrTrim.ToContent(full, 100, 20);
        True(fw > 90, $"内容铺满时不该裁（宽 {fw}）");

        var blank = new byte[100 * 20 * 4];
        for (var i = 0; i < blank.Length; i += 4)
        {
            blank[i] = 30; blank[i + 1] = 30; blank[i + 2] = 30; blank[i + 3] = 255;
        }

        var (_, bw, bh) = OcrTrim.ToContent(blank, 100, 20);
        Equal(100, bw, "整条没字 ⇒ 原样退回，绝不返回空图");
        Equal(20, bh, "整条没字 ⇒ 高度也原样");
    }

    private static void SplitStorage_Preserves_UserData_When_Factory_Characters_Overwritten()
    {
        var dir = Path.Combine(Path.GetTempPath(), "singsh-split-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var basePath = Path.Combine(dir, "characters.json");
            var factoryJson = File.ReadAllText(ShippedConfigPath());
            File.WriteAllText(basePath, factoryJson);

            SplitStorage.EnsureInitialized(basePath);
            True(File.Exists(SplitStorage.UserConfigPath(basePath)), "应自动生成 user-config.json");
            True(File.Exists(SplitStorage.UserListsPath(basePath)), "应自动生成 user-lists.json");

            // 写入自定义覆盖（迪希雅 E dur=121）、手动黑白名单、自定义角色
            var ovRes = ConfigWriter.WriteOverrideFile(basePath, "迪希雅", "E/tap", null, "121", null, "测试覆盖");
            True(ovRes.Ok, $"写入覆盖应成功：{ovRes.Error}");
            True(ConfigWriter.WriteAutoPickFile(basePath, true, false, false, 35, 70,
                new[] { "自定义测试物" }, new[] { "测试黑名单" }).Ok, "写入黑白名单应成功");
            True(ConfigWriter.WriteAddCharacterFile(basePath, "九九", "风").Ok, "新增自定义角色应成功");

            // 验证出厂 characters.json 一字节都没被改动
            Equal(factoryJson.Trim(), File.ReadAllText(basePath).Trim(), "启用分离存储后绝不修改出厂 characters.json");

            // 模拟用户下载新版纯净版，直接覆盖 characters.json（点击“全部替换”）
            File.WriteAllText(basePath, factoryJson);

            var reloaded = ConfigLoader.Load(basePath).Config;
            Equal(121.0, reloaded.Characters["迪希雅"]["E"].Tap?.Dur ?? -1, "覆盖新版 characters.json 后迪希雅 dur=121 必须保留");
            True(reloaded.Settings.AutoPickManualWhitelist.Contains("自定义测试物"), "手动白名单必须保留");
            True(reloaded.Settings.AutoPickWhitelist.Contains("自定义测试物"), "生效白名单必须包含手动项");
            True(reloaded.Settings.AutoPickBlacklist.Contains("测试黑名单"), "黑名单必须保留");
            True(reloaded.Characters.ContainsKey("九九"), "自定义角色必须保留");
        }
        finally
        {
            try { Directory.Delete(dir, recursive: true); } catch { }
        }
    }

    private static void DataUpdateHistory_Due_Record_And_AutoUpdateSwitch()
    {
        var dir = Path.Combine(Path.GetTempPath(), "singsh-datalogs-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var cfgPath = Path.Combine(dir, "characters.json");
            File.WriteAllText(cfgPath, SampleJson);

            var t0 = new DateTimeOffset(2026, 11, 25, 6, 0, 0, TimeSpan.Zero);
            True(DataUpdateHistory.IsDue(cfgPath, t0), "从未检查过时应立即判定到期执行更新");

            var newChars = new Dictionary<string, Dictionary<string, SkillEntry>>
            {
                ["瓦列里"] = new()
                {
                    ["E"] = new SkillEntry { Tap = new SkillVariant { Cd = 8, Dur = 12 } },
                    ["Q"] = new SkillEntry { Tap = new SkillVariant { Cd = 15 } },
                },
            };
            var newElems = new Dictionary<string, string> { ["瓦列里"] = "雷" };
            var newItems = new List<ObcWikiUpdater.ItemCandidate> { new("冰魄虫", "动物可捕获") };
            var scan = new ObcWikiUpdater.ScanResult(true, newChars, newElems, newItems, 1, 1, 0, false, null, null);
            var applied = new ObcWikiUpdater.ApplyResult(true, 1, 1, null);

            DataUpdateHistory.Record(cfgPath, "自动更新", scan, applied, nowOverride: t0);

            True(!DataUpdateHistory.IsDue(cfgPath, t0.AddHours(23.9)), "未满 24 小时不应重复自动更新");
            True(DataUpdateHistory.IsDue(cfgPath, t0.AddHours(24.0)), "满 24 小时后打开或巡检应直接启动更新");

            var state = DataUpdateHistory.Load(cfgPath);
            Equal(1, state.Entries.Count, "应写入 1 条更新日志");
            Equal("自动更新", state.Entries[0].Trigger, "触发来源应记录为自动更新");
            True(state.Entries[0].AddedCharacters.Any(c => c.Contains("瓦列里") && c.Contains("[雷]")), "日志应记录新增角色及元素");
            True(state.Entries[0].AddedItems.Any(i => i.Contains("冰魄虫")), "日志应记录新增物品");

            DataUpdateHistory.ClearEntries(cfgPath);
            var afterClear = DataUpdateHistory.Load(cfgPath);
            Equal(0, afterClear.Entries.Count, "清空日志后列表应为空");
            True(afterClear.LastCheckUtc.HasValue, "清空日志不应抹掉上次 24h 检查时间戳");

            True(ConfigWriter.WriteAutoUpdateDataFile(cfgPath, false).Ok, "应能关闭自动更新开关");
            True(!ConfigLoader.Load(cfgPath).Config.Settings.AutoUpdateData, "重载后 autoUpdateData 应为 false");
            True(ConfigWriter.WriteAutoUpdateDataFile(cfgPath, true).Ok, "应能重新开启自动更新开关");
            True(ConfigLoader.Load(cfgPath).Config.Settings.AutoUpdateData, "重载后 autoUpdateData 应为 true");
        }
        finally
        {
            try { Directory.Delete(dir, recursive: true); } catch { }
        }
    }

    private static void ObcWikiUpdater_Parsing_Rules()
    {
        Equal("旅行者/风", ObcWikiUpdater.NormalizeCharacterName("旅行者·风"), "旅行者·风 应规范为 旅行者/风");
        Equal("达妮卡", ObcWikiUpdater.NormalizeCharacterName("达妮卡"), "普通角色名应保持不变");
        Equal("", ObcWikiUpdater.NormalizeCharacterName("旅行者"), "不带元素的旅行者应跳过");
        Equal("空羽蛾", ObcWikiUpdater.NormalizeAnimalName("空羽蛾【动物】"), "动物展示后缀应剥离");

        var tags = ObcWikiUpdater.ExtractFilterTags(
            "{\"c_13\":{\"filter\":{\"text\":\"[\\\"道具类型/食材\\\",\\\"获取方式/地图探索\\\"]\"}}}", "c_13");
        True(ObcWikiUpdater.IsCollectibleBagItem(tags, out var src) && src == "地图探索", "地图探索应命中");

        var animalTags = ObcWikiUpdater.ExtractFilterTags(
            "{\"c_49\":{\"filter\":{\"text\":\"[\\\"动物类型/其他\\\",\\\"是否可捕获/是\\\"]\"}}}", "c_49");
        True(ObcWikiUpdater.IsCapturableAnimal(animalTags), "是否可捕获/是 应命中");

        var artPage = System.Text.Json.Nodes.JsonNode.Parse("""
        {
          "retcode": 0,
          "data": {
            "page": {
              "modules": [
                {
                  "components": [
                    { "component_id": "artifact_list_v2", "data": "{\"name\":{\"key\":\"生之花：\",\"value\":[\"尘露一捻\"]}}" },
                    { "component_id": "artifact_list_v2", "data": "{\"name\":{\"key\":\"死之羽：\",\"value\":[\"清溪拾羽\"]}}" }
                  ]
                }
              ]
            }
          }
        }
        """)!;
        var pieces = ObcWikiUpdater.ParseArtifactPieces(artPage);
        Equal(2, pieces.Count, "应提取 2 个圣遗物单件名");
        True(pieces.Contains("尘露一捻") && pieces.Contains("清溪拾羽"), "单件名不匹配");

        // 全量出厂角色守门：每个角色都必须同时具备 E 与 Q 的冷却时间（杜绝莫娜/神里绫华因替代冲刺错位缺 Q）
        var shipped = ConfigLoader.Load(ShippedConfigPath()).Config;
        var missingEq = shipped.Characters
            .Where(kv => kv.Value.GetValueOrDefault("E")?.Tap?.Cd is not > 0
                      || kv.Value.GetValueOrDefault("Q")?.Tap?.Cd is not > 0)
            .Select(kv => kv.Key)
            .ToList();
        Equal(0, missingEq.Count, "存在缺 E 或缺 Q 冷却的角色：" + string.Join("、", missingEq));
    }

    private static void AppUpdateChecker_Version_Comparison()
    {
        Equal("0.7.301", AppUpdateChecker.NormalizeVersionText("v0.7.301"), "应去掉前导 v");
        Equal("0.7.301", AppUpdateChecker.NormalizeVersionText("v0.7.301+abc123"), "应去掉构建元数据后缀");
        True(AppUpdateChecker.IsNewer("v0.7.302", "0.7.301"), "0.7.302 应判定为新于 0.7.301");
        True(!AppUpdateChecker.IsNewer("v0.7.301", "0.7.301"), "相同版本不应提示更新");
        True(!AppUpdateChecker.IsNewer("v0.7.300", "0.7.301"), "旧版本不应提示更新");
        True(AppUpdateChecker.IsNewer("v0.8.0", "0.7.301"), "次版本升级应判定为更新");
    }

    private static void UiViewport_And_CaptureMode_Tests()
    {
        // 16:9（3840x2160）：映射应与原始比例完全一致
        var r169 = AutoPickScanRegion.Default.ResolveLocal(3840, 2160);
        Equal(3840 * AutoPickScanRegion.DefaultLeftRatio, r169.X, "16:9 拾取区 X 应与原公式完全等价");
        Equal(2160 * AutoPickScanRegion.DefaultTopRatio, r169.Y, "16:9 拾取区 Y 应与原公式完全等价");
        Equal(3840 * AutoPickScanRegion.DefaultWidthRatio, r169.W, "16:9 拾取区宽度应与原公式完全等价");

        // 21:9（3440x1440）：RefH=1440, RefW=2560, OffsetX=440
        var r219 = AutoPickScanRegion.Default.ResolveLocal(3440, 1440);
        Equal(440 + 2560 * AutoPickScanRegion.DefaultLeftRatio, r219.X, "21:9 拾取区应按 16:9 安全区居中偏移");
        Equal(2560 * AutoPickScanRegion.DefaultWidthRatio, r219.W, "21:9 拾取区宽度应按 RefW=2560 缩放");

        var p219 = PartyScanRegion.Default.ResolveSlotLocal(3440, 1440, 1);
        Equal(3440 - 1440 * PartyScanRegion.DefaultRightRatio - 1440 * PartyScanRegion.DefaultWidthRatio, p219.X,
            "21:9 队伍栏应保持锚定右侧边缘");

        // 16:10（2560x1600）：RefW=2560, RefH=1440, OffsetY=80
        var r1610 = AutoPickScanRegion.Default.ResolveLocal(2560, 1600);
        Equal(80 + 1440 * AutoPickScanRegion.DefaultTopRatio, r1610.Y, "16:10 拾取区应纵向居中偏移");
        Equal(1440 * AutoPickScanRegion.DefaultHeightRatio, r1610.H, "16:10 拾取区高度应按 RefH=1440 缩放");

        var p1610 = PartyScanRegion.Default.ResolveSlotLocal(2560, 1600, 1);
        Equal(80 + 1440 * PartyScanRegion.DefaultFirstRowRatio - (1440 * PartyScanRegion.DefaultHeightRatio) / 2.0, p1610.Y,
            "16:10 队伍栏应按 RefH=1440 纵向居中");

        // 抓屏模式与界面主题归一化及配置写入
        Equal("bitblt", Settings.NormalizeCaptureMode(null), "默认抓屏模式应为 bitblt");
        Equal("wgc", Settings.NormalizeCaptureMode(" WGC "), "WGC 应忽略大小写与空白");
        Equal("bitblt", Settings.NormalizeCaptureMode("unknown"), "未知抓屏模式应回退 bitblt");
        Equal("dark", Settings.NormalizeUiTheme(null), "默认界面主题应为 dark");
        Equal("light", Settings.NormalizeUiTheme(" Light "), "Light 应忽略大小写与空白");
        Equal("dark", Settings.NormalizeUiTheme("unknown"), "未知界面主题应回退 dark");

        var built = ConfigWriter.BuildCaptureModeJson(SampleJson, "wgc");
        True(built.Ok, "写入 captureMode 应成功：" + built.Error);
        var builtTheme = ConfigWriter.BuildUiThemeJson(built.Json!, "light");
        True(builtTheme.Ok, "写入 uiTheme 应成功：" + builtTheme.Error);
        var tmpDir = Path.Combine(Path.GetTempPath(), "singh-cap-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(tmpDir);
        try
        {
            var cfgPath = Path.Combine(tmpDir, "characters.json");
            File.WriteAllText(cfgPath, builtTheme.Json!, new UTF8Encoding(false));
            var loaded = ConfigLoader.Load(cfgPath);
            Equal("wgc", loaded.Config.Settings.CaptureMode, "重载后 captureMode 应为 wgc");
            Equal("light", loaded.Config.Settings.UiTheme, "重载后 uiTheme 应为 light");
        }
        finally
        {
            try { Directory.Delete(tmpDir, recursive: true); } catch { }
        }
    }

    private static void AppUpdateInstaller_Package_And_Protection_Tests()
    {
        const string releaseJson = """
        {
          "assets": [
            { "name": "checksums.txt", "browser_download_url": "https://example.com/checksums.txt" },
            { "name": "other.zip", "browser_download_url": "https://example.com/other.zip" },
            { "name": "SinGSH-v0.7.317-win-x64.zip", "browser_download_url": "https://example.com/SinGSH-v0.7.317-win-x64.zip" }
          ]
        }
        """;
        using (var doc = System.Text.Json.JsonDocument.Parse(releaseJson))
        {
            var (url, name) = AppUpdateChecker.PickZipAsset(doc.RootElement);
            Equal("SinGSH-v0.7.317-win-x64.zip", name, "应优先选中 SinGSH 开头的 zip 资产");
            Equal("https://example.com/SinGSH-v0.7.317-win-x64.zip", url, "应提取对应下载 URL");
        }

        True(AppUpdateInstaller.ShouldPreserveRelativePath("user-config.json"), "应保护 user-config.json");
        True(AppUpdateInstaller.ShouldPreserveRelativePath("miyoushe.json"), "应保护 miyoushe.json");
        True(AppUpdateInstaller.ShouldPreserveRelativePath("Data/user-lists.json"), "应保护 Data/ 下用户文件");
        True(AppUpdateInstaller.ShouldPreserveRelativePath("logs/20261210.log"), "应保护 logs/");
        True(!AppUpdateInstaller.ShouldPreserveRelativePath("SinGSH.exe"), "SinGSH.exe 应允许更新覆盖");
        True(!AppUpdateInstaller.ShouldPreserveRelativePath("characters.json"), "出厂 characters.json 应允许更新覆盖");

        var dir = Path.Combine(Path.GetTempPath(), "singh-upd-test-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(dir);
        try
        {
            var zipPath = Path.Combine(dir, "SinGSH-v0.7.317.zip");
            using (var zip = System.IO.Compression.ZipFile.Open(zipPath, System.IO.Compression.ZipArchiveMode.Create))
            {
                static void AddText(System.IO.Compression.ZipArchive z, string entryName, string content)
                {
                    var e = z.CreateEntry(entryName);
                    using var w = new StreamWriter(e.Open(), new UTF8Encoding(false));
                    w.Write(content);
                }
                AddText(zip, "SinGSH-v0.7.317/SinGSH.exe", "FAKE_EXE");
                AddText(zip, "SinGSH-v0.7.317/characters.json", "{}");
                AddText(zip, "SinGSH-v0.7.317/user-config.json", "SHOULD_BE_STRIPPED");
                AddText(zip, "SinGSH-v0.7.317/Data/miyoushe.json", "SHOULD_BE_STRIPPED");
            }

            var staging = Path.Combine(dir, "staging");
            var res = AppUpdateInstaller.ExtractAndValidatePackage(zipPath, staging);
            True(res.Ok && res.PayloadRoot is not null, "有效更新包应解压校验通过：" + res.Error);
            True(File.Exists(Path.Combine(res.PayloadRoot!, "SinGSH.exe")), "应自动定位到 SinGSH.exe 所在目录");
            True(File.Exists(Path.Combine(res.PayloadRoot!, "characters.json")), "应保留出厂 characters.json");
            True(!File.Exists(Path.Combine(res.PayloadRoot!, "user-config.json")), "暂存目录应剔除 user-config.json");
            True(!File.Exists(Path.Combine(res.PayloadRoot!, "Data", "miyoushe.json")), "暂存目录应剔除 Data/miyoushe.json");
        }
        finally
        {
            try { Directory.Delete(dir, recursive: true); } catch { }
        }
    }

    private static void Miyoushe_DailyNote_Ds2_Parse_Estimate()
    {
        var ds2 = MiyousheService.BuildDs2("xV8v4Qu54lUKrEYFZkJhB8cuOh9Asafs", 1700000000, 123456, "", "role_id=10001&server=cn_gf01");
        var parts = ds2.Split(',');
        Equal(3, parts.Length, "DS2 必须是 t,r,md5 三段");
        Equal("1700000000", parts[0], "DS2 第一段应为时间戳");
        Equal("123456", parts[1], "DS2 第二段应为随机数");
        Equal(32, parts[2].Length, "DS2 第三段应为 32 位小写 MD5");

        const string sample = """
        {
          "current_resin": 162,
          "max_resin": 200,
          "resin_recovery_time": "18240",
          "finished_task_num": 0,
          "total_task_num": 4,
          "is_extra_task_reward_received": false,
          "current_home_coin": 1820,
          "max_home_coin": 2400,
          "home_coin_recovery_time": "7200",
          "daily_task": {
            "total_num": 4,
            "finished_num": 0,
            "is_extra_reward_received": true,
            "attendance_rewards": [
              { "status": "AttendanceRewardStatusTakenAward" },
              { "status": "AttendanceRewardStatusTakenAward" },
              { "status": "AttendanceRewardStatusTakenAward" },
              { "status": "AttendanceRewardStatusTakenAward" }
            ]
          },
          "transformer": {
            "obtained": true,
            "recovery_time": { "Day": 0, "Hour": 0, "Minute": 0, "Second": 0, "reached": true }
          }
        }
        """;

        using var doc = System.Text.Json.JsonDocument.Parse(sample);
        var t0 = new DateTimeOffset(2026, 11, 27, 10, 0, 0, TimeSpan.FromHours(8));
        var note = MiyousheService.ParseDailyNote(doc.RootElement, t0);
        True(note is not null, "应成功解析实时便笺 JSON");
        Equal(162, note!.CurrentResin, "当前树脂应为 162");
        Equal(200, note.MaxResin, "树脂上限应为 200");
        Equal(18240, note.ResinRecoverySeconds, "树脂恢复秒数应兼容字符串格式");
        Equal(4, note.FinishedTasks, "使用历练点领满 4 次应识别为 4/4");
        True(note.ExtraTaskRewardReceived, "daily_task 额外奖励已领状态应生效");
        Equal(1820, note.CurrentHomeCoin, "洞天宝钱应为 1820");
        True(note.TransformerObtained && note.TransformerReady, "参量质变仪已就绪状态应解析正确");

        // 过 16 分钟（960s）应自然恢复 2 点树脂
        var est = MiyousheService.EstimateCurrentNote(note, t0.AddMinutes(16));
        Equal(164, est.CurrentResin, "经过 16 分钟应推算出 164 树脂");
        Equal(18240 - 960, est.ResinRecoverySeconds, "剩余恢复秒数应相应减少");
        Equal("1h05m", MiyousheService.FormatDurationShort(3900), "短时长格式化应正确");
        Equal("已满", MiyousheService.FormatDurationShort(0), "0 秒应格式化为已满");

        // 托盘悬停多行便笺摘要：包含树脂/委托/宝钱/质变仪，且长度不超过 NotifyIcon 127 字符上限
        var tooltip = MiyousheService.FormatTrayTooltip(note, t0.AddMinutes(16), stale: false);
        True(tooltip.Contains("树脂 164/200") && tooltip.Contains("委托 4/4（已领）") && tooltip.Contains("宝钱 1820/") && tooltip.Contains("质变仪 已就绪"),
            "托盘悬停便笺应包含树脂、委托、宝钱与质变仪四项");
        True(tooltip.Length <= 127, $"托盘悬停便笺长度不应超过 127 字符，实际 {tooltip.Length}");
        var staleTip = MiyousheService.FormatTrayTooltip(note, t0.AddMinutes(16), stale: true);
        True(staleTip.Contains("（待验证）") && staleTip.Length <= 127, "待验证态托盘悬停便笺应带待验证标记且不超限");
        var noTransTip = MiyousheService.FormatTrayTooltip(note with { TransformerObtained = false }, t0.AddMinutes(16), stale: false);
        True(!noTransTip.Contains("质变仪"), "质变仪未获取时托盘悬停便笺应自动隐藏该行");

        // 新版安卓设备画像（platform=2）与 WebView2 桥接 DS1/DS2 参数排序校验
        var profile = MiyousheDeviceProfile.CreateRandom();
        True(profile.IsValid, "随机生成的安卓设备画像应有效");
        Equal(16, profile.AndroidId.Length, "androidId 应为 16 位十六进制");
        True(Guid.TryParse(profile.BbsDeviceId, out _), "bbs_device_id 应为有效 UUID");
        True(profile.GetUserAgent(MiyousheService.HyperionAppVersion).Contains("miHoYoBBS/" + MiyousheService.HyperionAppVersion),
            "设备 UA 应包含当前 Hyperion 版本号");
        True(profile.GetRpcDeviceName().Length > 0, "x-rpc-device_name 不应为空");
        using (var extDoc = System.Text.Json.JsonDocument.Parse(profile.BuildExtFieldsJson(MiyousheService.HyperionSdkVersion)))
        {
            Equal("com.mihoyo.hyperion", extDoc.RootElement.GetProperty("packageName").GetString(), "ext_fields 应包含正确包名");
            Equal(MiyousheService.HyperionSdkVersion, extDoc.RootElement.GetProperty("packageVersion").GetString(), "ext_fields 应包含当前 SDK 版本");
        }

        Equal("role_id=10001&server=cn_gf01", MiyousheService.SortQueryString("server=cn_gf01&role_id=10001"),
            "DS2 查询参数应按字典序稳定排序");
        Equal(3, MiyousheService.CreateWebDs1().Split(',').Length, "Web DS1 应为三段格式");
        Equal(3, MiyousheService.CreateWebDs2("", "server=cn_gf01&role_id=10001").Split(',').Length, "Web DS2 应为三段格式");

        var appDs1 = MiyousheService.CreateAppDs1().Split(',');
        Equal(3, appDs1.Length, "App DS1 应为三段格式");
        Equal(32, appDs1[2].Length, "App DS1 摘要应为 32 位小写 MD5");

        var appDs2 = MiyousheService.CreateAppDs2("", "").Split(',');
        Equal(3, appDs2.Length, "App DS2 应为三段格式");
        Equal(32, appDs2[2].Length, "App DS2 摘要应为 32 位小写 MD5");

        var passDs = MiyousheService.CreatePassportDs("{}").Split(',');
        Equal(3, passDs.Length, "Passport DS 应为三段格式");
        Equal(6, passDs[1].Length, "Passport DS 随机串应为 6 位");
        Equal(32, passDs[2].Length, "Passport DS 摘要应为 32 位小写 MD5");

        var stokenDir = Path.Combine(Path.GetTempPath(), "singsh-stoken-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(stokenDir);
        try
        {
            var stokenPath = Path.Combine(stokenDir, "miyoushe.json");
            var svc = new MiyousheService(stokenPath);
            svc.Load();
            var saveErr = svc.SaveStokenLogin("99887766", "v2_secret_stoken_xyz", "mid_secret_123",
                "ltoken=abc; ltuid=99887766; cookie_token=def", new MiyousheRole("123456789", "cn_gf01", "失序"));
            True(saveErr is null, "保存 SToken 登录不应失败：" + saveErr);
            True(svc.IsLoggedIn && svc.HasStoken, "保存后应同时具有 IsLoggedIn 与 HasStoken");

            var rawDisk = File.ReadAllText(stokenPath);
            True(!rawDisk.Contains("v2_secret_stoken_xyz") && !rawDisk.Contains("mid_secret_123"),
                "miyoushe.json 落盘严禁包含明文 SToken 或 mid");

            var reloadedSvc = new MiyousheService(stokenPath);
            reloadedSvc.Load();
            True(reloadedSvc.IsLoggedIn && reloadedSvc.HasStoken, "重载后应保留 SToken 登录态");

            reloadedSvc.Logout();
            True(!reloadedSvc.IsLoggedIn && !reloadedSvc.HasStoken, "退出登录应清空 SToken 与 Cookie");
        }
        finally
        {
            try { Directory.Delete(stokenDir, recursive: true); } catch { }
        }
    }

    private static void NewSettings_Writers_And_SplitBackup()
    {
        var dir = Path.Combine(Path.GetTempPath(), "singsh-newsettings-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var cfgPath = Path.Combine(dir, "characters.json");
            File.WriteAllText(cfgPath, SampleJson);
            SplitStorage.EnsureInitialized(cfgPath);

            True(ConfigLoader.Load(cfgPath).Config.Settings.HotkeysOnlyInGame, "快捷键仅游戏前台默认应为开启");
            True(ConfigLoader.Load(cfgPath).Config.Settings.ResinNotifyEnabled, "满树脂提醒默认应为开启");
            Equal(30, ConfigLoader.Load(cfgPath).Config.Settings.DailyNoteRefreshMinutes, "实时便笺自动刷新默认应为 30 分钟");

            True(ConfigWriter.WriteHotkeysOnlyInGameFile(cfgPath, false).Ok, "应能关闭快捷键仅前台开关");
            True(!ConfigLoader.Load(cfgPath).Config.Settings.HotkeysOnlyInGame, "重载后 hotkeysOnlyInGame 应为 false");

            True(ConfigWriter.WriteResinNotifyFile(cfgPath, false).Ok, "应能关闭满树脂提醒开关");
            True(!ConfigLoader.Load(cfgPath).Config.Settings.ResinNotifyEnabled, "重载后 resinNotifyEnabled 应为 false");

            True(ConfigWriter.WriteDailyNoteRefreshMinutesFile(cfgPath, 60).Ok, "应能保存实时便笺刷新间隔 60 分钟");
            Equal(60, ConfigLoader.Load(cfgPath).Config.Settings.DailyNoteRefreshMinutes, "重载后应为 60 分钟");
            True(ConfigWriter.WriteDailyNoteRefreshMinutesFile(cfgPath, -10).Ok, "负数间隔应自动归零关闭");
            Equal(0, ConfigLoader.Load(cfgPath).Config.Settings.DailyNoteRefreshMinutes, "重载后负数应归零为关闭");

            var bak = ConfigWriter.BackupStamped(cfgPath);
            True(bak.Ok && bak.Path is not null && bak.Path.Contains("user-config.json.bak-"),
                $"分离存储下 BackupStamped 应备份 user-config.json 而非出厂 characters.json，实得：{bak.Path}");
        }
        finally
        {
            try { Directory.Delete(dir, recursive: true); } catch { }
        }
    }

    private static void Miyoushe_DailyNote_Alert_Thresholds_And_Cooldown()
    {
        var t0 = new DateTimeOffset(2026, 12, 8, 7, 0, 0, TimeSpan.Zero);
        MiyousheDailyNote Note(int resin, int coin, int maxCoin = 2200) => new(
            CurrentResin: resin,
            MaxResin: 200,
            ResinRecoverySeconds: Math.Max(0, (200 - resin) * 480),
            FinishedTasks: 0,
            TotalTasks: 4,
            ExtraTaskRewardReceived: false,
            CurrentHomeCoin: coin,
            MaxHomeCoin: maxCoin,
            HomeCoinRecoverySeconds: coin >= maxCoin ? 0 : 7200,
            TransformerObtained: false,
            TransformerReady: false,
            TransformerDays: 0,
            TransformerHours: 0,
            TransformerMinutes: 0,
            FetchedAt: t0);

        // 边界值 150 / 1500 不触发（要求"超过"）
        var atBoundary = MiyousheService.EvaluateDailyNoteAlert(Note(150, 1500), enabled: true, stale: false, t0, DateTimeOffset.MinValue);
        True(!atBoundary.HasAlert && !atBoundary.ShouldPopup, "体力 150、宝钱 1500 刚好等于阈值，不应触发");

        // 仅体力 > 150
        var resinOnly = MiyousheService.EvaluateDailyNoteAlert(Note(151, 1200), enabled: true, stale: false, t0, DateTimeOffset.MinValue);
        True(resinOnly.ResinHigh && !resinOnly.HomeCoinHigh && resinOnly.HasAlert && resinOnly.ShouldPopup, "体力 151 应触发角标与首次弹窗");
        Equal("体力提醒", resinOnly.Title, "仅体力超标标题应为体力提醒");
        True(resinOnly.Message.Contains("体力 151/200"), "消息应包含当前体力：" + resinOnly.Message);

        // 仅宝钱 > 1500
        var coinOnly = MiyousheService.EvaluateDailyNoteAlert(Note(39, 1950), enabled: true, stale: false, t0, DateTimeOffset.MinValue);
        True(!coinOnly.ResinHigh && coinOnly.HomeCoinHigh && coinOnly.HasAlert && coinOnly.ShouldPopup, "宝钱 1950 应触发角标与首次弹窗");
        Equal("宝钱提醒", coinOnly.Title, "仅宝钱超标标题应为宝钱提醒");
        True(coinOnly.Message.Contains("宝钱 1950/2200"), "消息应包含当前宝钱：" + coinOnly.Message);

        // 同时超标
        var both = MiyousheService.EvaluateDailyNoteAlert(Note(165, 1950), enabled: true, stale: false, t0, DateTimeOffset.MinValue);
        True(both.ResinHigh && both.HomeCoinHigh && both.HasAlert && both.ShouldPopup, "体力与宝钱同时超标应合并提醒");
        Equal("体力与宝钱提醒", both.Title, "双超标标题应为体力与宝钱提醒");
        True(both.Message.Contains("体力 165/200") && both.Message.Contains("宝钱 1950/2200"), "消息应同时包含体力与宝钱：" + both.Message);

        // 半小时冷却内：图标角标常亮，但不再弹文字提示
        var withinCooldown = MiyousheService.EvaluateDailyNoteAlert(Note(165, 1950), enabled: true, stale: false, t0.AddMinutes(29), t0);
        True(withinCooldown.HasAlert && !withinCooldown.ShouldPopup, "29 分钟内应保持图标提示但不重复弹窗");

        // 满 30 分钟后允许再次弹窗
        var afterCooldown = MiyousheService.EvaluateDailyNoteAlert(Note(165, 1950), enabled: true, stale: false, t0.AddMinutes(30), t0);
        True(afterCooldown.HasAlert && afterCooldown.ShouldPopup, "满 30 分钟后应允许再次弹窗");

        // 关闭开关或数据过期时清除角标且不弹窗
        var disabled = MiyousheService.EvaluateDailyNoteAlert(Note(200, 2200), enabled: false, stale: false, t0, DateTimeOffset.MinValue);
        True(!disabled.HasAlert && !disabled.ShouldPopup, "关闭提醒开关时不应提示");
        var staleAlert = MiyousheService.EvaluateDailyNoteAlert(Note(200, 2200), enabled: true, stale: true, t0, DateTimeOffset.MinValue);
        True(!staleAlert.HasAlert && !staleAlert.ShouldPopup, "同步失败旧数据不应误报");

        // 未开启尘歌壶（MaxHomeCoin = 0）不误报宝钱
        var noTeapot = MiyousheService.EvaluateDailyNoteAlert(Note(50, 2000, maxCoin: 0), enabled: true, stale: false, t0, DateTimeOffset.MinValue);
        True(!noTeapot.HasAlert, "未开启尘歌壶时不应误报宝钱");

        // widget/v2 不返回 home_coin_recovery_time（为 0），未满时不能误显示“已满”
        var widgetCoin = Note(39, 1980) with { HomeCoinRecoverySeconds = 0 };
        var widgetAlert = MiyousheService.EvaluateDailyNoteAlert(widgetCoin, enabled: true, stale: false, t0, DateTimeOffset.MinValue);
        True(widgetAlert.HomeCoinHigh && !widgetAlert.Message.Contains("已满") && widgetAlert.Message.Contains("请及时收取"),
            "宝钱 1980/2200 且无恢复秒数时不应误显示已满：" + widgetAlert.Message);

        var fullCoin = Note(39, 2200) with { HomeCoinRecoverySeconds = 0 };
        var fullAlert = MiyousheService.EvaluateDailyNoteAlert(fullCoin, enabled: true, stale: false, t0, DateTimeOffset.MinValue);
        True(fullAlert.Message.Contains("已满"), "宝钱达到上限 2200/2200 时应显示已满：" + fullAlert.Message);

        Equal(5000, MiyousheService.DailyNoteAlertDisplayMs, "文字提示持续时间应为 5 秒");
    }

    /// <summary>按右侧 1/2/3/4 方块部分识别队伍：只生效已识别角色，未识别的生成文案并每 30 分钟提醒一次。</summary>
    private static void PartialTeam_Recognition_And_Reminder()
    {
        var voter = new TeamScanVoter();
        voter.Feed(new[]
        {
            new ScanRow(1, "达妮卡", false, -1, "表里没有"),
            new ScanRow(2, "米提亚", false, -1, "表里没有"),
            new ScanRow(3, "迪奥娜", true, 0, "完全一致", "迪奥娜"),
            new ScanRow(4, "安娜丝塔夏", false, -1, "表里没有"),
        });

        var partial = voter.BuildPartial(4, new[] { 1, 2, 3, 4 });
        True(partial.HasAnyResolved, "3 号位迪奥娜应识别成功");
        Equal(1, partial.ResolvedCount, "仅 1 个号位识别成功");
        True(!partial.CanApply, "仅识别到 1 名角色时不得替换原队伍（需至少 2 名）");
        Equal("", partial.Team[0], "1 号位未识别应为空");
        Equal("", partial.Team[1], "2 号位未识别应为空");
        Equal("迪奥娜", partial.Team[2], "3 号位应写入迪奥娜");
        Equal("", partial.Team[3], "4 号位未识别应为空");
        Equal(3, partial.Unresolved.Count, "应收集 1/2/4 三个未识别号位");

        // 至少识别到 2 名已知角色时才允许替换队伍
        var voter2 = new TeamScanVoter();
        voter2.Feed(new[]
        {
            new ScanRow(1, "安柏", true, 0, "", "安柏"),
            new ScanRow(2, "达妮卡", false, -1, "表里没有"),
            new ScanRow(3, "迪奥娜", true, 0, "", "迪奥娜"),
            new ScanRow(4, "安娜丝塔夏", false, -1, "表里没有"),
        });
        var partial2 = voter2.BuildPartial(4, new[] { 1, 2, 3, 4 });
        Equal(2, partial2.ResolvedCount, "应识别到 2 名已知角色");
        True(partial2.CanApply, "识别到 2 名已知角色时应允许替换队伍");

        var msg = UnresolvedTeamReminder.FormatMessage(partial.Unresolved);
        Equal("1 号位：达妮卡未识别到角色，2 号位：米提亚未识别到角色\n4 号位：安娜丝塔夏未识别到角色", msg, "未识别提醒文案格式不对");

        // 仅检测到 1、3 号位右侧方块时，2/4 不应列入未识别
        var twoSlots = voter.BuildPartial(4, new[] { 1, 3 });
        Equal(1, twoSlots.Unresolved.Count, "未检测到右侧方块的号位不列入未识别");
        Equal("1 号位：达妮卡未识别到角色", UnresolvedTeamReminder.FormatMessage(twoSlots.Unresolved), "单行未识别文案格式不对");

        // 半小时冷却与开关控制
        True(UnresolvedTeamReminder.ShouldRemindNow(true, partial.Unresolved, 30L * 60 * 1000, 0), "满 30 分钟应提醒");
        True(!UnresolvedTeamReminder.ShouldRemindNow(true, partial.Unresolved, 29L * 60 * 1000, 0), "未满 30 分钟不应提醒");
        True(!UnresolvedTeamReminder.ShouldRemindNow(false, partial.Unresolved, 60L * 60 * 1000, 0), "开关关闭时不应提醒");
        True(!UnresolvedTeamReminder.ShouldRemindNow(true, Array.Empty<UnresolvedSlot>(), 60L * 60 * 1000, 0), "无未识别号位不应提醒");

        // 开关写盘持久化
        var built = ConfigWriter.BuildUnresolvedTeamRemindJson(SampleJson, false);
        True(built.Ok, "写 unresolvedTeamRemind 开关失败：" + built.Error);
        var parsed = ConfigLoader.ParseText(built.Json);
        True(!parsed.Settings.UnresolvedTeamRemind, "读回 unresolvedTeamRemind 应为 false");

        // 右侧竖条数字带：1/2/3/4 人垂直居中布局推断
        var (p4, s4) = PartyBarVisibility.InferPartyLayout([true, false, true, false, true, false, true]);
        Equal(4, p4, "4 人队应推断为 4 人布局");
        Equal(4, s4.Count, "4 人队应检出 4 个可见号位");

        var (p3, s3) = PartyBarVisibility.InferPartyLayout([false, true, false, true, false, true, false]);
        Equal(3, p3, "3 人队（半步长居中）应推断为 3 人布局");
        Equal(3, s3.Count, "3 人队应检出 1/2/3 号位");
        Equal(1, s3[0].Slot, "3 人队首行应映射为 1 号位");

        var (p2, s2) = PartyBarVisibility.InferPartyLayout([false, false, true, false, true, false, false]);
        Equal(2, p2, "2 人队应推断为 2 人布局");
        Equal(2, s2.Count, "2 人队应检出 1/2 号位");
        Equal(1, s2[0].Slot, "2 人队首行应映射为 1 号位而非 2 号位");

        var (p1, s1) = PartyBarVisibility.InferPartyLayout([false, false, false, true, false, false, false]);
        Equal(1, p1, "1 人队应推断为 1 人布局");
        Equal(1, s1.Count, "1 人队应检出 1 号位");

        // 同队不降级 + 按位补全 + 缩队 + 真换队保护
        var cur4 = new[] { "沃雅妮莎", "安娜丝塔夏", "琳妮特", "薇斯纳" };
        var subset = TeamScanPlanner.MergeWithCurrent(cur4, ["", "安娜丝塔夏", "琳妮特", ""], 4);
        True(!subset.ShouldApply, "同队漏读 2 人（其余角色/位置未变）绝不降级抹空");

        var fill = TeamScanPlanner.MergeWithCurrent(["沃雅妮莎", "安娜丝塔夏", "", "薇斯纳"], ["沃雅妮莎", "", "琳妮特", "薇斯纳"], 4);
        True(fill.ShouldApply, "同队新补出空位应合并生效");
        Equal("安娜丝塔夏", fill.Team[1], "按位补全时不得抹掉原有 2 号位");
        Equal("琳妮特", fill.Team[2], "按位补全应填入新认出的 3 号位");

        var shrink2 = TeamScanPlanner.MergeWithCurrent(cur4, ["沃雅妮莎", "安娜丝塔夏", "", ""], 2);
        True(shrink2.ShouldApply, "检测到 2 人队且 2/2 全认出时应正常缩为 2 人队");
        Equal("", shrink2.Team[2], "2 人队 3 号位应清空");
        Equal("", shrink2.Team[3], "2 人队 4 号位应清空");

        var badSwitch = TeamScanPlanner.MergeWithCurrent(cur4, ["", "迪奥娜", "", ""], 4);
        True(!badSwitch.ShouldApply, "4 人队里仅 1 个冲突角色不得覆盖原队伍");

        var realSwitch = TeamScanPlanner.MergeWithCurrent(cur4, ["安柏", "迪奥娜", "", ""], 4);
        True(realSwitch.ShouldApply, "新队伍识别到 2 名以上已知角色应允许切换");

        // 纯白/纯灰背景（暗笔画像素=0）必须被 IsBadgeVisible 拒绝，真实数字章（约 22% 暗像素）放行
        True(!PartyBarVisibility.IsBadgeVisible(0, 728, 728, 36), "纯白加载屏/亮天空不得误判为数字方块");
        True(!PartyBarVisibility.IsBadgeVisible(718, 10, 728, 36), "纯灰墙面/菜单底不得误判为数字方块");
        True(PartyBarVisibility.IsBadgeVisible(21, 522, 728, 36), "真实白底数字章应放行");
        True(PartyBarVisibility.IsBadgeVisible(542, 0, 728, 36), "真实灰底当前号位章应放行");

        // 2 人队整体错位成 4 人队 2/3 号位时不得来回覆写弹窗
        var shifted = TeamScanPlanner.MergeWithCurrent(["冰主", "安娜丝塔夏", "", ""], ["", "冰主", "安娜丝塔夏", ""], 4);
        True(!shifted.ShouldApply, "2 人队误判为 4 人队 2/3 号位时不得覆写原队伍");

        // 数字方块 OCR 二次确认：没有 1 就没有 2、3；确认是 4 人队时直接扫描全部 4 个号位
        var (ok4From23, sz4From23, slots4From23) = PartyBarVisibility.ResolveLayoutFromDigits([(2, 2), (4, 3)]);
        True(ok4From23, "中间两格读出 2、3 应确认为 4 人队");
        Equal(4, sz4From23, "中间两格读出 2、3 应判定为 4 人布局");
        Equal(4, slots4From23.Count, "确认 4 人队后应精准扫描全部 4 个号位");

        var (ok2Real, sz2Real, slots2Real) = PartyBarVisibility.ResolveLayoutFromDigits([(2, 1), (4, 2)]);
        True(ok2Real, "中间两格读出 1、2 应确认为 2 人队");
        Equal(2, sz2Real, "中间两格读出 1、2 应判定为 2 人布局");
        Equal(2, slots2Real.Count, "2 人队应扫描 1、2 号位");

        var (ok3Real, sz3Real, _) = PartyBarVisibility.ResolveLayoutFromDigits([(1, 1), (3, 2), (5, 3)]);
        True(ok3Real, "半步长读出 1、2、3 应确认为 3 人队");
        Equal(3, sz3Real, "应判定为 3 人布局");

        var (okNo1, _, _) = PartyBarVisibility.ResolveLayoutFromDigits([(3, 2), (5, 3)]);
        True(!okNo1, "3 人队未读到数字 1 时不得通过（没有 1 就没有 2、3）");

        var (okNo21, _, _) = PartyBarVisibility.ResolveLayoutFromDigits([(4, 2)]);
        True(!okNo21, "2 人队仅读到数字 2、未读到 1 时不得通过");

        // F 键确认防重复触发：金环左下角原生 [F] 键帽区域定位、颜色初筛与文本判定
        var (kx, ky, kw, kh) = QuickConfirmGate.ResolveNativeKeycapRect(1000, 500, 40);
        True(kx < 1000 && ky > 500 && kw >= 30 && kh >= 30, "原生 F 键帽区域应位于金环左下方");

        var keycapBuf = new byte[40 * 40 * 4];
        for (var y = 0; y < 40; y++)
        {
            for (var x = 0; x < 40; x++)
            {
                var p = (y * 40 + x) * 4;
                var isLetter = (x is >= 14 and <= 17 && y is >= 10 and <= 30)
                               || (y is >= 10 and <= 13 && x is >= 14 and <= 26)
                               || (y is >= 19 and <= 22 && x is >= 14 and <= 24);
                keycapBuf[p] = (byte)(isLetter ? 245 : 85);     // B
                keycapBuf[p + 1] = (byte)(isLetter ? 245 : 70); // G
                keycapBuf[p + 2] = (byte)(isLetter ? 245 : 62); // R
                keycapBuf[p + 3] = 255;
            }
        }
        True(QuickConfirmGate.LooksLikeNativeKeycap(keycapBuf, 40 * 4, 40, 40), "深蓝灰底 + 亮白 F 字形应通过原生键帽初筛");

        var plainWhite = new byte[40 * 40 * 4];
        Array.Fill(plainWhite, (byte)255);
        True(!QuickConfirmGate.LooksLikeNativeKeycap(plainWhite, 40 * 4, 40, 40), "纯白背景不应误判为原生 F 键帽");

        True(QuickConfirmGate.IsNativeFKeycapText("F"), "OCR 读出 F 应判定为原生键帽");
        True(QuickConfirmGate.IsNativeFKeycapText("[f]"), "OCR 读出 [f] 应判定为原生键帽");
        True(!QuickConfirmGate.IsNativeFKeycapText("E"), "非 F 字母不应误判");
        True(!QuickConfirmGate.IsNativeFKeycapText("确认购买"), "长文案不应误判");

        // ≥2 人队必须至少有 1 个白底非当前方块，过滤菜单/过剧情纯灰误触
        True(!PartyBarVisibility.HasValidWhiteBadges([0, 0, 0]), "3 个纯灰块（白=0）不得判为有效队伍栏");
        True(!PartyBarVisibility.HasValidWhiteBadges([0, 4]), "2 个纯灰块不得判为有效队伍栏");
        True(PartyBarVisibility.HasValidWhiteBadges([0, 522, 525, 535]), "含白底非当前方块应放行");
        True(PartyBarVisibility.HasValidWhiteBadges([0]), "1 人队单个灰底当前方块应放行");
    }

    private static void PartyColumnLayout_Aligns_With_PartyScanRegion_For_1To4_Party()
    {
        var overlay = new OverlayConfig();
        var region = PartyScanRegion.Default;

        foreach (var (w, h) in new[] { (1920.0, 1080.0), (2560.0, 1600.0), (3440.0, 1440.0) })
        {
            for (var partySize = 1; partySize <= 4; partySize++)
            {
                for (var slot = 1; slot <= partySize; slot++)
                {
                    var (_, sy, _, sh) = region.ResolveSlotLocal(w, h, slot, partySize);
                    var expectedCenter = sy + sh / 2.0;
                    var actualCenter = PartyColumnLayout.RowCenter(slot, w, h, overlay, partySize, region);
                    True(Math.Abs(actualCenter - expectedCenter) < 0.01,
                        $"{w}x{h} {partySize}人队 {slot}号位 CD 行心({actualCenter:F2})应与队伍识别框中心({expectedCenter:F2})同轴");
                }
            }
        }

        // 3 人队第 1 行比 4 人队第 1 行下移半行
        var y4 = PartyColumnLayout.RowCenter(1, 1920, 1080, overlay, 4, region);
        var y3 = PartyColumnLayout.RowCenter(1, 1920, 1080, overlay, 3, region);
        var halfStep = 1080.0 * region.RowStepRatio * 0.5;
        True(Math.Abs((y3 - y4) - halfStep) < 0.01, "3 人队第 1 行应比 4 人队第 1 行精确下移半个行距");

        // 合并写盘：BuildOverlayJson 传入 PartyScanRegion 时同步写入 settings.partyScan 与 overlay 行心/行距
        var customRegion = new PartyScanRegion { FirstRowRatio = 0.255, RowStepRatio = 0.086 };
        var numbers = OverlayTuning.From(overlay);
        var built = ConfigWriter.BuildOverlayJson("{\"overlay\":{},\"settings\":{}}", numbers, true, overlay.Colors, customRegion);
        True(built.Ok, "合并保存 overlay + partyScan 应成功：" + built.Error);
        var parsed = System.Text.Json.Nodes.JsonNode.Parse(built.Json)!;
        True(Math.Abs((double)parsed["settings"]!["partyScan"]!["firstRowRatio"]! - 0.255) < 1e-6, "settings.partyScan.firstRowRatio 应落盘");
        True(Math.Abs((double)parsed["overlay"]!["firstRowRatio"]! - 0.255) < 1e-6, "overlay.firstRowRatio 应同步落盘");
    }

    private static void Audit_Regression_Tests()
    {
        // 1) BuildAutoPickParamsJson 只写拾取参数与 autoPickRegion，绝不覆盖已有 partyScan / fClickConfirm
        var seed = """
        {
          "settings": {
            "fClickConfirm": false,
            "partyScan": { "firstRowRatio": 0.261, "rowStepRatio": 0.088 }
          }
        }
        """;
        var tune = new AutoPickTuning { PressCooldownMs = 150, FastPollIntervalMs = 7 };
        var pickRes = ConfigWriter.BuildAutoPickParamsJson(seed, tune, new AutoPickScanRegion { LeftRatio = 0.52 });
        True(pickRes.Ok, "BuildAutoPickParamsJson 应成功：" + pickRes.Error);
        var pNode = System.Text.Json.Nodes.JsonNode.Parse(pickRes.Json)!;
        True((bool)pNode["settings"]!["fClickConfirm"]! == false, "不得覆盖 fClickConfirm");
        True(Math.Abs((double)pNode["settings"]!["partyScan"]!["firstRowRatio"]! - 0.261) < 1e-6, "不得覆盖 partyScan");
        Equal(7, (int)pNode["settings"]!["autoPickFastPollIntervalMs"]!, "应保留 FastPollIntervalMs");

        // 2) BuildOverrideJson：note="" 清空备注，note=null 保留备注
        var ovSeed = """{"characters":{"安柏":{"E":{"tap":{"cd":15}}}},"overrides":{"安柏":{"E/tap":{"cd":"12","note":"旧备注"}}}}""";
        var kept = ConfigWriter.BuildOverrideJson(ovSeed, "安柏", "E/tap", "13", null, null, null);
        True(kept.Ok, "note=null 应成功");
        var kNode = System.Text.Json.Nodes.JsonNode.Parse(kept.Json)!;
        Equal("旧备注", (string)kNode["overrides"]!["安柏"]!["E/tap"]!["note"]!, "note=null 应保留原备注");

        var cleared = ConfigWriter.BuildOverrideJson(kept.Json, "安柏", "E/tap", null, null, null, "");
        True(cleared.Ok, "note=\"\" 应成功");
        var cNode = System.Text.Json.Nodes.JsonNode.Parse(cleared.Json)!;
        True(cNode["overrides"]!["安柏"]!["E/tap"]!["note"] is null, "note=\"\" 应删除旧备注");

        // 2b) 纯备注覆盖清空后应自动删除空槽位与空 overrides，返回 Ok=true
        var noteOnlySeed = """{"characters":{"安柏":{"E":{"tap":{"cd":15}}}},"overrides":{"安柏":{"E/tap":{"note":"仅备注"}}}}""";
        var noteOnlyCleared = ConfigWriter.BuildOverrideJson(noteOnlySeed, "安柏", "E/tap", null, null, null, "");
        True(noteOnlyCleared.Ok, "纯备注覆盖清空应成功：" + noteOnlyCleared.Error);
        var ncNode = System.Text.Json.Nodes.JsonNode.Parse(noteOnlyCleared.Json)!;
        True(ncNode["overrides"] is null, "纯备注覆盖清空后空 overrides 节点应一并清理");

        // 3) 队伍一致时 IsUnchanged = true
        var unchanged = TeamScanPlanner.MergeWithCurrent(["安柏", "香菱", "七七", ""], ["安柏", "香菱", "七七", ""], 3);
        True(!unchanged.ShouldApply && unchanged.IsUnchanged, "队伍完全一致时应标记 IsUnchanged=true");
    }

}
