using System.Text;
using System.Text.Json.Nodes;
using SkillTimer.Core;

namespace SkillTimer.Tests;

internal static partial class Program
{
    /// <summary>
    /// F 黄圈闸门：真机 4K 购买弹窗的局部就是「金色 O + 暗圆心 + 深色按钮底」。
    /// 只有这一组同时成立才允许点击；空画面、实心金块、偏离固定点、奶油田色背景都必须拒。
    /// </summary>
    private static void QuickConfirmGate_RingOnlyPasses()
    {
        const int w = 64;
        var ring = RingImage(0, false);
        var ok = QuickConfirmGate.Check(ring, w * 4, w, w);
        True(ok.Pass, "金环+暗心+深色按钮底应通过：" + ok.Reason + " " + ok.Detail);

        var empty = new byte[w * w * 4];
        FillBgra(empty, 49, 49, 49);
        var none = QuickConfirmGate.Check(empty, w * 4, w, w);
        True(!none.Pass, "没有金环必须拒：" + none.Reason);

        var solid = new byte[w * w * 4];
        FillBgra(solid, 49, 49, 49);
        for (var y = 0; y < w; y++)
        {
            for (var x = 0; x < w; x++)
            {
                var dx = x - w / 2;
                var dy = y - w / 2;
                if (dx * dx + dy * dy <= 20 * 20)
                {
                    SetBgra(solid, w, x, y, 255, 203, 50);
                }
            }
        }

        var solidResult = QuickConfirmGate.Check(solid, w * 4, w, w);
        True(!solidResult.Pass, "实心金块没有暗心，必须拒：" + solidResult.Reason);

        var offset = QuickConfirmGate.Check(RingImage(10, false), w * 4, w, w);
        True(!offset.Pass, "金环偏离固定点必须拒：" + offset.Reason);

        var cream = QuickConfirmGate.Check(RingImage(0, true), w * 4, w, w);
        True(!cream.Pass, "环外是亮色面板/场景时必须拒：" + cream.Reason);
    }

    private static void QuickConfirm_Toggle_Writer()
    {
        const string json = "{\"version\":2,\"settings\":{\"skillKey\":69},\"characters\":{}}";
        var r = ConfigWriter.BuildFClickConfirmJson(json, true);
        True(r.Ok, "应能写 fClickConfirm：" + r.Error);

        var root = JsonNode.Parse(r.Json)!.AsObject();
        var settings = root["settings"]!.AsObject();
        True(settings["fClickConfirm"]!.GetValue<bool>(), "fClickConfirm 应为 true");
        Equal(69, settings["skillKey"]!.GetValue<int>(), "其它设置不许动");
    }

    private static void ShowToast_Toggle_Writer()
    {
        const string json = "{\"version\":2,\"settings\":{\"skillKey\":69},\"characters\":{}}";
        var r = ConfigWriter.BuildShowToastJson(json, false);
        True(r.Ok, "应能写 showToast：" + r.Error);

        var root = JsonNode.Parse(r.Json)!.AsObject();
        var settings = root["settings"]!.AsObject();
        True(!settings["showToast"]!.GetValue<bool>(), "showToast 应为 false");
        Equal(69, settings["skillKey"]!.GetValue<int>(), "其它设置不许动");
    }

    private static void PromptMatcher_Whitelist_Only()
    {
        var whitelist = new[] { "拾取", "采集" };

        Equal("拾取", PromptMatcher.Match("F 拾取", whitelist), "拾取要命中");
        Equal("采集", PromptMatcher.Match(" 采 集 ", whitelist), "清洗后要命中采集");
        True(PromptMatcher.Match("开启", whitelist) is null, "宝箱「开启」不在白名单，不许命中");
        True(PromptMatcher.Match("对话", whitelist) is null, "NPC「对话」不许命中");
        True(PromptMatcher.Match("调查", whitelist) is null, "调查不在默认白名单，不许命中");
        True(PromptMatcher.Match("", whitelist) is null, "空文本不许命中");
        True(PromptMatcher.Match("对话：甜甜花", new[] { "甜甜花" }) is null,
            "长句里出现物品名不算提示行（防止对话选项误按）");
        Equal("甜甜花", PromptMatcher.Match("拾取 甜甜花", new[] { "甜甜花" }), "「拾取 + 名称」要命中");
        True(PromptMatcher.Match("甜甜花", new[] { "甜甜花" }, new[] { "甜甜" }) is null, "黑名单优先");
        Equal("混沌枢纽", PromptMatcher.MatchFuzzy("混沌枢幺", new[] { "混沌枢纽" }), "末字 OCR 错一个字要能救");
        True(PromptMatcher.MatchFuzzy("混沌机关", new[] { "混沌枢纽" }) is null, "差两个字不许配");
        True(PromptMatcher.MatchFuzzy("薄利", new[] { "薄荷" }) is null, "两字名不参与容错");
    }

    /// <summary>
    /// 出厂名单最前面就是「拾取 / 采集」。按"第一个命中"返回会让「拾取甜甜花」命中动作词，
    /// 同名保护键退化成「拾取」——不同物品被当成同一件，连捡 20 次后会被静默停 2 秒。
    /// </summary>
    private static void PromptMatcher_Prefers_Longest_Item_Name()
    {
        var list = new[] { "拾取", "采集", "甜甜花", "薄荷" };

        Equal("甜甜花", PromptMatcher.Match("拾取甜甜花", list), "要命中物品名而不是动作词");
        Equal("薄荷", PromptMatcher.Match("采集薄荷", list), "同长度时动作词要让位给物品名");
        Equal("拾取", PromptMatcher.Match("拾取", list), "只有动作词时就命中动作词");

        var hit = PromptMatcher.Match("拾取甜甜花", list);
        Equal("甜甜花", PromptMatcher.GuardKey("拾取甜甜花", hit), "同名保护键要用物品名");
    }

    /// <summary>
    /// 同一件东西的不同 OCR 写法必须归到同一把"同名保护"键上。
    /// 样本全是 2026-10-25 真机日志里的原文（同一件东西被读出好几种写法）。
    /// </summary>
    private static void AutoPick_Guard_Key_Uses_Matched_Name()
    {
        // 行首的标点/数字本来就该被剥掉（Clean 只保留 CJK 汉字）
        Equal("幸运儿沙漏", PromptMatcher.Clean("。 幸 运 儿 沙 漏"), "行首标点要被剥掉");
        Equal("游医的怀钟", PromptMatcher.Clean("0 ） 游 医 的 怀 钟"), "行首数字和括号要被剥掉");
        Equal("胡萝卜", PromptMatcher.Clean("1胡萝卜"), "行首数字要被剥掉");
        Equal("攫金鸦印", PromptMatcher.Clean("（搜金鸦印"), "1080p PP 把「攫」读成「搜」时要按别名纠正");

        // 行首被读成一个汉字时（匹配器允许"多一个首字"），必须用白名单标准名当键
        var key1 = PromptMatcher.GuardKey("冒险家怀表", "冒险家怀表");
        var key2 = PromptMatcher.GuardKey("〈 0 ． 一 冒 险 家 怀 表", "冒险家怀表");
        Equal("冒险家怀表", key1, "键应该是白名单标准名");
        Equal(key1, key2, "同一件东西的两种写法要同一把键");
        Equal(key1, PromptMatcher.GuardKey("冒险家怀表", "冒险家怀表"), "自己跟自己也要同一把键");

        // 没有匹配上时退回清洗后的原文
        Equal("夕幸运儿鹰羽", PromptMatcher.GuardKey("夕 幸 运 儿 鹰 羽", null), "没匹配上就用清洗后的原文");
    }

    private static void AutoPick_Keycap_Proof_Allows_Same_Text()
    {
        var pixels = KeycapBand(
            "................",
            ".##..##..###....",
            "..#..#....#.....",
            "..#..##...#.....",
            "..#..#....#.....",
            ".###.##...#.....",
            "................");
        var before = KeycapProof.Capture(pixels, 16 * 4, 0, 0, 16, 7);

        for (var i = 0; i < pixels.Length; i += 4)
        {
            if (pixels[i] < 200)
            {
                SetBgra(pixels, 16, i / 4 % 16, i / 4 / 16, 50, 50, 50);
            }
        }

        SetBgra(pixels, 16, 15, 6, 255, 255, 255);
        var after = KeycapProof.Capture(pixels, 16 * 4, 0, 0, 16, 7);
        True(KeycapProof.Same(before, after), "同一文字只变暗背景、多一个亮点也必须放行");

        var framed = new byte[20 * 9 * 4];
        for (var row = 0; row < 7; row++)
        {
            Buffer.BlockCopy(pixels, row * 16 * 4, framed, (row + 1) * 20 * 4 + 2 * 4, 16 * 4);
        }

        var absolute = KeycapProof.Capture(framed, 20 * 4, 2, 1, 16, 7);
        True(KeycapProof.Same(absolute, after), "首次大图坐标与复核小图本地坐标不同也必须放行");
    }

    private static void AutoPick_Keycap_Proof_Rejects_Changes()
    {
        var original = KeycapBand(
            "................",
            ".##..##..###....",
            "..#..#....#.....",
            "..#..##...#.....",
            "..#..#....#.....",
            ".###.##...#.....",
            "................");
        var before = KeycapProof.Capture(original, 16 * 4, 0, 0, 16, 7);

        var shifted = KeycapBand(
            "................",
            "..##..##..###...",
            "...#..#....#....",
            "...#..##...#....",
            "...#..#....#....",
            "..###.##...#....",
            "................");
        var moved = KeycapProof.Capture(shifted, 16 * 4, 0, 0, 16, 7);
        True(!KeycapProof.Same(before, moved), "文字或位置变化必须拒按");

        var rewritten = KeycapProof.Capture(KeycapBand(
            "................",
            ".###.#...##.....",
            "...#..#..#......",
            "..#...#..#......",
            ".#....#..#......",
            ".#....#..##.....",
            "................"), 16 * 4, 0, 0, 16, 7);
        True(!KeycapProof.Same(before, rewritten), "换成另一组文字必须拒按");
        True(!KeycapProof.Same(before, default), "默认空指纹必须拒按");

        var blank = KeycapProof.Capture(KeycapBand(
            "................", "................", "................", "................",
            "................", "................", "................"), 16 * 4, 0, 0, 16, 7);
        True(!KeycapProof.Same(before, blank), "键帽文字消失必须拒按");

        var cropped = KeycapProof.Capture(original, 16 * 4, 0, 0, 15, 7);
        True(!KeycapProof.Same(before, cropped), "复核区域不一致必须拒按");
    }

    private static void AutoPick_Full_Region_Requires_Stable_Keycap()
    {
        var pixels = KeycapBand(
            "................",
            ".##..##..###....",
            "..#..#....#.....",
            "..#..##...#.....",
            "..#..#....#.....",
            ".###.##...#.....",
            "................");
        var before = KeycapProof.Capture(pixels, 16 * 4, 0, 0, 16, 7);
        var same = KeycapProof.Capture((byte[])pixels.Clone(), 16 * 4, 0, 0, 16, 7);
        True(!AutoPickScanPolicy.AllowFullRegion(null, same), "第一帧没有稳定基线，不跑全区域");
        True(!AutoPickScanPolicy.AllowFullRegion(before, null), "键帽消失，不跑全区域");
        True(AutoPickScanPolicy.AllowFullRegion(before, same), "连续两帧相同才允许全区域兜底");

        var shifted = KeycapProof.Capture(KeycapBand(
            "................",
            "..##..##..###...",
            "...#..#....#....",
            "...#..##...#....",
            "...#..#....#....",
            "..###.##...#....",
            "................"), 16 * 4, 0, 0, 16, 7);
        True(!AutoPickScanPolicy.AllowFullRegion(before, shifted), "动画/目标变化帧不跑全区域");
    }

    private static byte[] KeycapBand(params string[] rows)
    {
        var w = rows.Max(r => r.Length);
        var pixels = new byte[w * rows.Length * 4];

        for (var y = 0; y < rows.Length; y++)
        {
            for (var x = 0; x < w; x++)
            {
                var ink = x < rows[y].Length && rows[y][x] == '#';
                var v = ink ? 255 : 20;
                SetBgra(pixels, w, x, y, v, v, v);
            }
        }

        return pixels;
    }

    private static void AutoPick_Wildlife_Defaults()
    {
        string[] wildlife =
        [
            "白鸽", "薄红蟹", "碧团雀", "冰晶蝶", "草晶蝶", "赤腹兰鸻", "赤鹳", "赤鳍陆鳗鳗",
            "赤团雀", "赤尾蜥", "赤胁鸽", "赤棕伞雀", "赤鬃古林猪", "丛林树蛙", "钝角犀", "飞鼯",
            "风晶蝶", "浮流鸟", "古石螺", "冠饰鹰", "海蓝蟹", "海崖鹦", "黑王鸽", "红冠雀",
            "红狐", "红角蜥", "红尾鼬", "厚羽围脖雉", "狐", "琥珀猎犬", "黄金蟹", "灰颈鹳",
            "灰蓝伞雀", "灰雪猫", "灰羽鸽", "火晶蝶", "吉光虫", "极地熊", "戟冠鸟", "将军蟹",
            "金鳅鳅", "金团雀", "菫鹮", "空羽蛾", "苦苦羊", "蓝宝石", "蓝角蜥", "蓝蛙",
            "雷晶蝶", "璃冠鸽", "栗栗羊", "亮灰猎犬", "流沙鳗鳗", "绿角蜥", "落日鳅鳅", "芒脊守宫",
            "绵驮兽", "面具鼬", "珉光虫", "暝彩鸟", "暮暮羊", "泥蛙", "帔髦獾", "平冠鹱",
            "青冠雀", "青雷鼬", "青蛙", "晴天鳅鳅", "茸茸獾", "柔柔羊", "软猬兽", "沙狐",
            "珊瑚蝶", "深海鳗鳗", "深栗猎犬", "圣鹮", "圣金虫", "嗜髓蜥", "双辉长翎鹮", "水晶蝶",
            "松鼠", "太阳蟹", "藤纹陆鳗鳗", "驼角鹿", "乌翅雁", "靴子鼬", "雪翅雁", "雪地犬",
            "雪狐", "雪团雀", "雪驼鹿", "雪隐鼬", "雪猪", "巡风渔鸥", "蕈猪", "鸦",
            "岩晶蝶", "岩居蟹", "洋红扇尾鸽", "叶绿扇尾鸽", "夜角鸮", "朱喙鹈鹕", "朱羽古团雀", "子探测单元",
            "紫金渔鸥", "棕鹿",
        ];

        foreach (var name in wildlife)
        {
            True(AutoPickDefaults.Names.Contains(name), $"BWIKI 可捕捉生物缺 {name}");
        }

        True(!AutoPickDefaults.Names.Contains("黑猫"), "黑猫明确不能捕捉，不许加入");
        True(!AutoPickDefaults.Names.Contains("海涛斧枪鱼"), "海涛斧枪鱼明确不能捕捉，不许加入");
        True(AutoPickDefaults.Names.Contains("蝴蝶"), "真机 F 提示是蝴蝶，名单里必须有");
        True(!AutoPickDefaults.Names.Contains("蝴蝶翅膀"), "蝴蝶翅膀是捕捉后入包的物品、从不出现在 F 提示里，不许占位");
        True(!AutoPickDefaults.Names.Contains("晶核"), "晶核靠捕捉晶蝶获得、F 提示是晶蝶名，不许占位");
        True(AutoPickDefaults.Names.Contains("土豆"), "土豆是真机 F 提示（农田/木箱拾取），WIKI 来源字段漏写也要在");
        True(AutoPickDefaults.Names.Contains("番茄"), "番茄是真机 F 提示（农田/菜地拾取），WIKI 来源只写杂货店购买也要在");
        True(AutoPickDefaults.Names.Contains("固晶甲虫"), "固晶甲虫是真机 F 提示；WIKI 写「不能捕捉」只代表进不了壶，不等于不出提示");
        True(AutoPickDefaults.Names.Contains("月萤虫"), "挪德卡莱萤类的 WIKI 正名是月萤虫，必须按正名占位");
        True(AutoPickDefaults.Names.Contains("萤火虫"), "用户口径「萤火虫」也留一条，实机提示是哪个写法都不会漏");
    }

    private static void AutoPick_Defaults()
    {
        var names = AutoPickDefaults.Names;
        True(names.Count >= 1200, $"出厂清单应覆盖采集/掉落 + 培养素材 + 圣遗物 + 武器，实际只有 {names.Count} 条");
        True(names.Contains("落落莓"), "WIKI 漏写的落落莓要补回来");
        True(names.Contains("琉璃百合"), "WIKI 漏写的琉璃百合要补回来");
        True(names.Contains("猎兵祭刀"), "至冬新掉落要在清单里");
        True(names.Contains("自在松石"), "角色突破用的元素宝石要在清单里");
        True(names.Contains("「自由」的教导"), "角色天赋书要在清单里");
        True(names.Contains("高塔孤王的破瓦"), "武器突破素材要在清单里");
        True(names.Contains("智识之冕"), "天赋皇冠要在清单里");
        True(names.Contains("教官的胸花"), "会掉在地上的圣遗物单件要在清单里");
        True(names.Contains("战狂的鬼面"), "低星圣遗物单件也要覆盖");
        True(names.Contains("铁尖枪"), "地上会掉落的武器也要在清单里");

        var cleaned = names.Select(PromptMatcher.Clean).ToList();
        Equal(0, cleaned.Count(x => x.Length == 0), "每一条都要读到汉字");
        Equal(names.Count, cleaned.Distinct(StringComparer.Ordinal).Count(), "清理后不许有重复项");
    }

    private static void AutoPick_Writer()
    {
        const string json = "{\"version\":2,\"settings\":{\"skillKey\":69},\"characters\":{}}";
        var r = ConfigWriter.BuildAutoPickJson(json, true, false, true, 37, 75,
            new[] { " 自定义花 ", "自定义花" }, new[] { " 史莱姆凝液 ", "" });
        True(r.Ok, "应能写自动拾取设置：" + r.Error);

        var root = JsonNode.Parse(r.Json)!.AsObject();
        var settings = root["settings"]!.AsObject();
        True(settings["autoPick"]!.GetValue<bool>(), "autoPick 应为 true");
        True(!settings["autoPickTestOnly"]!.GetValue<bool>(), "autoPickTestOnly 应为 false");
        True(settings["autoPickFastChain"]!.GetValue<bool>(), "autoPickFastChain 应为 true");
        Equal(37, settings["autoPickPressCooldownMs"]!.GetValue<int>(), "F 间隔默认/写入值应为 37ms");
        Equal(75, settings["autoPickSameNameGuardMs"]!.GetValue<int>(), "同名保护默认/写入值应为 75ms");

        var effective = settings["autoPickWhitelist"]!.AsArray().Select(x => x!.GetValue<string>()).ToList();
        True(effective.Contains("自定义花"), "手动项要进生效名单");
        True(effective.Contains("落落莓"), "内置项要进生效名单");
        True(effective.Contains("青蛙"), "内置新增的生物也要在生效名单里");
        Equal(AutoPickDefaults.Names.Count + 1, effective.Count, "生效名单 = 内置 ∪ 手动");

        Equal(1, settings["autoPickManualWhitelist"]!.AsArray().Count, "手动名单要去空白/重复");
        Equal("自定义花", settings["autoPickManualWhitelist"]![0]!.GetValue<string>(), "手动项");
        True(!settings.ContainsKey("autoPickExcludedDefaults"), "排除项概念已删除，不许再写这个键");

        var black = settings["autoPickBlacklist"]!.AsArray();
        Equal(1, black.Count, "黑名单同样去空白");
        Equal("史莱姆凝液", black[0]!.GetValue<string>(), "黑名单项");
        Equal(69, settings["skillKey"]!.GetValue<int>(), "其它设置不许动");

        var tr = ConfigWriter.BuildAutoPickThresholdJson(json, 0.8);
        True(tr.Ok, "应能单独写 F 识别度：" + tr.Error);
        var tsettings = JsonNode.Parse(tr.Json)!.AsObject()["settings"]!.AsObject();
        Equal(0.8, tsettings["autoPickFMatchThreshold"]!.GetValue<double>(), "F 识别度应写成 0.80");
    }

    private static void AutoPick_Lists_Migration()
    {
        var dir = Path.Combine(Path.GetTempPath(), "skilltimer-autopick-lists-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, "characters.json");

        try
        {
            File.WriteAllText(path,
                "{\"version\":2,\"settings\":{\"autoPick\":true,"
                + "\"autoPickWhitelist\":[\"拾取\",\"采集\",\"落落莓\",\"自定义花\"],"
                + "\"autoPickBlacklist\":[\"史莱姆凝液\"]},\"characters\":{}}");

            var cfg = ConfigLoader.Load(path).Config.Settings;
            Equal(1, cfg.AutoPickManualWhitelist.Count, "旧名单里不在内置中的名字要迁成手动项");
            Equal("自定义花", cfg.AutoPickManualWhitelist[0], "手动项内容");
            True(cfg.AutoPickWhitelist.Contains("落落莓") && cfg.AutoPickWhitelist.Contains("自定义花"),
                "旧配置保留的项迁移后必须还在生效名单里");
            True(cfg.AutoPickWhitelist.Contains("青蛙"), "迁移后内置新增的生物要自动进生效名单");
            Equal(AutoPickDefaults.Names.Count + 1, cfg.AutoPickWhitelist.Count, "生效名单 = 内置 ∪ 手动");

            var w = ConfigWriter.WriteAutoPickFile(path, true, false, false, 37, 75,
                cfg.AutoPickManualWhitelist, cfg.AutoPickBlacklist);
            True(w.Ok, "应能写回新格式：" + w.Error);

            var cfg2 = ConfigLoader.Load(path).Config.Settings;
            Equal(cfg.AutoPickWhitelist.Count, cfg2.AutoPickWhitelist.Count, "写回后生效名单不许变");
            Equal("自定义花", cfg2.AutoPickManualWhitelist[0], "写回后手动项不许丢");
            Equal(37, cfg2.AutoPickPressCooldownMs, "写回后 F 间隔应为 37ms");
            Equal(75, cfg2.AutoPickSameNameGuardMs, "写回后同名保护应为 75ms");
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    private static byte[] RingImage(int offsetX, bool cream)
    {
        const int w = 64;
        var b = new byte[w * w * 4];
        FillBgra(b, cream ? 229 : 49, cream ? 226 : 49, cream ? 220 : 49);

        for (var y = 0; y < w; y++)
        {
            for (var x = 0; x < w; x++)
            {
                var dx = x - (w / 2 + offsetX);
                var dy = y - w / 2;
                var d = Math.Sqrt(dx * dx + dy * dy);

                if (d >= 13 && d <= 20)
                {
                    SetBgra(b, w, x, y, 255, 203, 50);
                }
            }
        }

        return b;
    }

    private static void FillBgra(byte[] b, int r, int g, int blue)
    {
        for (var i = 0; i < b.Length; i += 4)
        {
            b[i] = (byte)blue;
            b[i + 1] = (byte)g;
            b[i + 2] = (byte)r;
            b[i + 3] = 255;
        }
    }

    private static void SetBgra(byte[] b, int width, int x, int y, int r, int g, int blue)
    {
        var p = (y * width + x) * 4;
        b[p] = (byte)blue;
        b[p + 1] = (byte)g;
        b[p + 2] = (byte)r;
        b[p + 3] = 255;
    }

    private static readonly string[] KnownNames =
    {
        "沃雅妮莎", "奥黛塔", "安柏", "薇斯纳", "琴", "七七", "旅行者", "钟离",
        "迪希雅", "琳妮特", "八重神子", "纳西妲", "迪书雅", "妮露", "香菱",
    };

    private static void Matcher_Real_Ocr_Strings()
    {
        // 这四条是 tools/OcrProbe 在用户真机截图上逐行裁+3倍放大后实际打出来的原文
        var rows = new[] { "沃 雅 妮 莎", "奥 黛 答", "安 柏", "薇 斯 纳 琴" };
        var want = new[] { "沃雅妮莎", "奥黛塔", "安柏", "薇斯纳" };

        for (var i = 0; i < rows.Length; i++)
        {
            var m = NameMatcher.Match(rows[i], KnownNames);
            True(m.Ok, $"第{i + 1}行「{rows[i]}」没匹上：{m.Reason}");
            Equal(want[i], m.Name, $"第{i + 1}行匹配结果");
        }
    }

    private static void Matcher_One_Char_Off()
    {
        var m = NameMatcher.Match("奥黛答", KnownNames);

        True(m.Ok, "错一个字应该靠封闭集合救回来：" + m.Reason);
        Equal("奥黛塔", m.Name, "救回成谁");
        Equal(1, m.Distance, "编辑距离");
    }

    private static void Matcher_Trailing_Noise()
    {
        var m = NameMatcher.Match("薇 斯 纳 ， 的", KnownNames);

        Equal("薇斯纳", m.Name, "OCR 把「◀」读成怪字也要能落回：" + m.Reason);
        Equal("薇斯纳的", m.Cleaned, "清洗后只剩汉字");
    }

    private static void Matcher_Short_Name_Is_Strict()
    {
        var m = NameMatcher.Match("安泊", KnownNames);

        True(!m.Ok, "两字名错一个字就等于换个人，必须拒绝：" + m.Reason);
        True(m.Reason.Contains("超出允许范围"), $"拒绝理由要说清：{m.Reason}");
        Equal("安柏", NameMatcher.Match("安柏", KnownNames).Name, "完全一致才收");
    }

    /// <summary>真机日志原文：换人动画那一帧把「琳妮特」读成「、 妮 特」，编辑距离 1 同时命中 琳妮特 和 妮露。</summary>
    private static void Matcher_Missing_Leading_Char_Prefers_Containment()
    {
        var m = NameMatcher.Match("、 妮 特", KnownNames);

        Equal("琳妮特", m.Name, "少读一个字时，被名字整个包住的那个才该赢：" + m.Reason);
        Equal(1, m.Distance, "靠的是「包含」这一档分出胜负，不是把容错门槛放宽");
        Equal("妮露", NameMatcher.Match("妮露", KnownNames).Name, "反过来读全了也不许被长名抢走");
    }

    /// <summary>同一段日志的另一半：1 号位被读成「邓 牮 妮 莎」，差两个字，必须仍然整组不动。</summary>
    private static void Matcher_Garbled_Long_Name_Still_Rejected()
    {
        var m = NameMatcher.Match("邓 牮 妮 莎", KnownNames);

        True(!m.Ok, "糊到差两个字还不拒就是认错人：" + m.Reason);
        True(m.Reason.Contains("超出允许范围"), $"要说清超范围：{m.Reason}");
    }

    private static void Matcher_Two_Char_Name_Loses_A_Char_Rejected()
    {
        True(!NameMatcher.Match("柏", KnownNames).Ok, "两字名少读一个字不许救（安柏、七七这类）");
        Equal("香菱", NameMatcher.Match("香 菱", KnownNames).Name, "两字名读全了照常收");
    }

    private static ScanRow RowOf(int slot, string raw, bool ok, int distance, string? name = null)
        => new(slot, raw, ok, distance, ok ? "完全一致" : distance >= 2 ? $"最近的名字也差 {distance} 个字" : "并列最近，不敢猜", name);

    private static readonly int[] FourSlots = [1, 2, 3, 4];

    private static ScanDecision RunVoter(params ScanRow[][] frames)
    {
        var voter = new TeamScanVoter();

        foreach (var frame in frames)
        {
            voter.Feed(frame);
        }

        return voter.Decide(FourSlots);
    }

    /// <summary>四行全对 ⇒ 可以改配置。</summary>
    private static void Vote_All_Slots_From_One_Frame_Applies()
    {
        var d = RunVoter([RowOf(1, "沃雅妮莎", true, 0, "沃雅妮莎"), RowOf(2, "迪希雅", true, 0, "迪希雅"),
            RowOf(3, "琳妮特", true, 0, "琳妮特"), RowOf(4, "香菱", true, 0, "香菱")]);

        Equal(ScanVerdict.Apply, d.Verdict, "四行全对就该改：" + d.Reason);
        True(d.Reason.Length == 0, "全对时不该有理由");
        True(d.Slots.Count == 0, "全对时没有要问的号位");
    }

    /// <summary>
    /// 真机 02:19:02 那一段的形状：没有任何一帧四行全对，但每一行都在某一帧里读对过。
    /// 旧规则三次重试全废、整组不动；按号位攒票才拼得出整队。
    /// </summary>
    private static void Vote_Rescues_When_No_Frame_Is_Perfect()
    {
        var d = RunVoter(
            [RowOf(1, "", false, -1), RowOf(2, "奥 黛 塔", true, 0, "奥黛塔"), RowOf(3, "", false, -1), RowOf(4, "0 薇 斯 纳", true, 0, "薇斯纳")],
            [RowOf(1, "沃 雅 妮 莎", true, 0, "沃雅妮莎"), RowOf(2, "奥 黛 塔", true, 0, "奥黛塔"), RowOf(3, "", false, -1), RowOf(4, "薇 斯 纳", true, 0, "薇斯纳")],
            [RowOf(1, "沃 雅 妮 莎", true, 0, "沃雅妮莎"), RowOf(2, "奥 黛 塔", true, 0, "奥黛塔"), RowOf(3, "琳 妮 特", true, 0, "琳妮特"), RowOf(4, "薇 斯 纳", true, 0, "薇斯纳")]);

        Equal(ScanVerdict.Apply, d.Verdict, "每行都在某一帧读对过就该改：" + d.Reason);
    }

    /// <summary>整帧空白（切场景/加载那一瞬）不算一次重试，别拿它把三次机会烧光。</summary>
    private static void Vote_Blank_Frame_Not_Counted()
    {
        var voter = new TeamScanVoter();

        True(!voter.Feed([RowOf(1, "", false, -1), RowOf(2, "", false, -1), RowOf(3, "，。·", false, -1), RowOf(4, "", false, -1)]),
            "四行一个汉字都没读到 = 画面没就绪");
        True(voter.Feed([RowOf(1, "", false, -1), RowOf(2, "奥 黛 塔", true, 0, "奥黛塔"),
            RowOf(3, "、 妮 特", true, 1, "琳妮特"), RowOf(4, "薇 斯 纳", true, 0, "薇斯纳")]),
            "只空一两行的帧是真帧（真机最常见就是这个形状），必须照常算一次投票");
        True(voter.Feed([RowOf(1, "沃 雅 妮 莎", true, 0, "沃雅妮莎"), RowOf(2, "奥 黛 塔", true, 0, "奥黛塔"),
            RowOf(3, "琳 妮 特", true, 0, "琳妮特"), RowOf(4, "薇 斯 纳", true, 0, "薇斯纳")]), "读到字了才算真帧");
    }

    /// <summary>同一号位两帧认出两个不一样的人 —— 宁可去问，不许挑票数一样多里的那个。</summary>
    private static void Vote_Disagreement_Is_Unresolved()
    {
        var d = RunVoter(
            [RowOf(1, "香 菱", true, 0, "香菱"), RowOf(2, "迪 希 雅", true, 0, "迪希雅"), RowOf(3, "琳 妮 特", true, 0, "琳妮特"), RowOf(4, "薇 斯 纳", true, 0, "薇斯纳")],
            [RowOf(1, "琴", true, 0, "琴"), RowOf(2, "迪 希 雅", true, 0, "迪希雅"), RowOf(3, "琳 妮 特", true, 0, "琳妮特"), RowOf(4, "薇 斯 纳", true, 0, "薇斯纳")]);

        Equal(ScanVerdict.AskUser, d.Verdict, "1 号位两帧各认一个，平票不算数");
        Equal("1", string.Join(",", d.Slots), "要问的号位");
        True(d.Reason.Contains("几帧读出来的人不一样") && d.Reason.Contains("香菱") && d.Reason.Contains("琴"), $"理由要把两个候选都报出来：{d.Reason}");
    }

    /// <summary>投票完仍有号位认不出 ⇒ 把所有没认出的号位列出来去问（主角或某个角色，由用户判）。</summary>
    private static void Vote_Lists_Every_Unresolved_Slot()
    {
        var d = RunVoter(
            [RowOf(1, "邓 牮 妮 莎", false, 2), RowOf(2, "迪希雅", true, 0, "迪希雅"), RowOf(3, "磊 琳 妮 特", false, 2), RowOf(4, "香菱", true, 0, "香菱")]);

        Equal(ScanVerdict.AskUser, d.Verdict, "认不出就该问，不是整组闷掉");
        Equal("1,3", string.Join(",", d.Slots), "两个号位都要问");
        True(d.Reason.Contains("1号位") && d.Reason.Contains("3号位"), "理由里两行都要列出来：" + d.Reason);
    }

    /// <summary>
    /// 换队动画里行在滑动，两行可能被读成同一个名字。游戏里组不出重名队伍，
    /// 这不是"认出来了"，是至少一行读错 —— 必须退回去问，不能原样写盘。
    /// </summary>
    private static void Vote_Duplicate_Character_Is_Unresolved()
    {
        var d = RunVoter([RowOf(1, "香 菱", true, 0, "香菱"), RowOf(2, "香 菱", true, 0, "香菱"),
            RowOf(3, "琳 妮 特", true, 0, "琳妮特"), RowOf(4, "薇 斯 纳", true, 0, "薇斯纳")]);

        Equal(ScanVerdict.AskUser, d.Verdict, "两个号位读成同一个人不能算 Apply");
        Equal("1,2", string.Join(",", d.Slots), "两个重复号位都要列出来");
        True(d.Reason.Contains("一个人不能占两个号位"), "理由要说清重名：" + d.Reason);
    }

    private static void Traveler_Team_Key_Never_Guesses()
    {
        Equal("", new Settings { TravelerElement = "" }.TravelerTeamKey, "没选元素就不给名字，宁可让那号位响亮地报无数据");
        Equal("火主", new Settings { TravelerElement = " 火 " }.TravelerTeamKey, "带空格也要能认");
        True(CharacterNames.IsTravelerElement("冰") && !CharacterNames.IsTravelerElement("星"), "元素清单以外的一律拒");
    }

    /// <summary>
    /// 识别弹框里用户可能一次回答两件事（「3 号位是主角」+「1 号位是香菱」），
    /// 必须一次写完、只留一份 .bak —— 分两次写的话第二份 .bak 会盖掉第一份，回不去弹框之前。
    /// </summary>
    private static void Writer_Team_And_Traveler_In_One_Go()
    {
        var dir = Path.Combine(Path.GetTempPath(), "skilltimer-combined-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, "characters.json");

        try
        {
            File.WriteAllText(path, SampleJson);
            var known = new[] { "香菱", "班尼特", "琳妮特", "旅行者/水", "沃雅妮莎", "迪希雅" };

            var r = ConfigWriter.WriteTeamAndTravelerFile(path, new[] { "香菱", "班尼特", "琳妮特", "水主" }, known, "失序", "水");
            True(r.Ok && r.Error is null, "一次写完被拒：" + r.Error);

            var cfg = ConfigLoader.Load(path).Config;
            Equal("香菱", cfg.FindSlot(1)!.Character, "team 写进去了");
            Equal("失序", cfg.Settings.TravelerName, "主角名字写进去了");
            Equal("水", cfg.Settings.TravelerElement, "主角元素写进去了");
            Equal(16, cfg.Characters["沃雅妮莎"]["E"].Tap!.Cd!.Value, "characters 段必须原样还在");
            True(File.ReadAllText(path + ".bak").Contains("沃雅妮莎") && File.ReadAllText(path + ".bak").Contains("\"skillKey\": 69"),
                ".bak 里应是弹框之前那份（旧 team + 旧主角设置）");

            var bad = ConfigWriter.BuildTravelerJson(SampleJson, "失序", "星");
            True(!ConfigWriter.WriteTeamAndTravelerFile(path, new[] { "香菱" }, known, "失序", "星").Ok, "坏元素要整次拒绝");
            Equal("班尼特", ConfigLoader.Load(path).Config.FindSlot(2)!.Character, "被拒的那次不许把 team 截成一格（宁可整次不写）");
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    /// <summary>
    /// 同一个人不能占两个号位（游戏里组不出来）。识别时两行读成同一个名字是常见误判，
    /// 必须在写盘前整次拒掉，而不是写进去之后两个号位按同一个角色算冷却。
    /// </summary>
    private static void Writer_Rejects_Duplicate_Characters()
    {
        var known = new[] { "香菱", "钟离", "旅行者/水", "水主", "琳妮特" };

        var dup = ConfigWriter.BuildTeamJson(SampleJson, new[] { "香菱", "香菱", "", "" }, known);
        True(!dup.Ok, "同一个人占两个号位必须整次拒写");
        True(dup.Error?.Contains("不能占两个号位") == true, "错误要说清重名：" + dup.Error);

        // 别名和真名解析成同一个人，也算重名
        var alias = ConfigWriter.BuildTeamJson(SampleJson, new[] { "水主", "旅行者/水", "", "" }, known);
        True(!alias.Ok, "「水主」和「旅行者/水」是同一个角色，不能各占一格：" + alias.Error);
    }

    /// <summary>
    /// 自动识别队伍（线程池）和用户保存（UI）会同时写 characters.json。
    /// 两个写都成功、且两边的修改都还在，才算没有丢更新。
    /// </summary>
    private static void Writer_Concurrent_Saves_Keep_Both_Changes()
    {
        var dir = Path.Combine(Path.GetTempPath(), "skilltimer-concurrent-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, "characters.json");

        try
        {
            File.WriteAllText(path, SampleJson);

            var a = Task.Run(() => ConfigWriter.WriteShowToastFile(path, false));
            var b = Task.Run(() => ConfigWriter.WriteTeamScanIntervalFile(path, 30));
            Task.WaitAll(a, b);

            True(a.Result.Ok && b.Result.Ok, $"两次写都该成功：{a.Result.Error} / {b.Result.Error}");

            var cfg = ConfigLoader.Load(path).Config;
            True(!cfg.Settings.ShowToast, "showToast 的修改被另一个写覆盖了");
            Equal(30, cfg.Settings.TeamScanIntervalSec, "检测间隔的修改被另一个写覆盖了");
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    /// <summary>
    /// 手改/外部工具把某一段写成 null 时，加载器不能 NRE —— 以前会一路冒到 UI 未处理异常，
    /// 用户看到的是"闪退 + 日志里一行堆栈"。
    /// </summary>
    private static void Loader_Normalizes_Null_Sections()
    {
        var dir = Path.Combine(Path.GetTempPath(), "skilltimer-nullcfg-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, "characters.json");

        try
        {
            File.WriteAllText(path, """
{
  "version": 1,
  "team": null,
  "characters": null,
  "settings": null,
  "overlay": null
}
""");

            var loaded = ConfigLoader.Load(path);

            True(loaded.Config.Settings is not null, "settings=null 要归一化成空对象");
            True(loaded.Config.Team is not null, "team=null 要归一化成空列表");
            True(loaded.Config.Characters is not null, "characters=null 要归一化成空表");
            True(loaded.Config.Overlay is not null, "overlay=null 要归一化成默认配置");
            Equal(RootConfig.CurrentVersion, loaded.Config.Version, "版本要升到当前结构版本");
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    private static bool HasBar(TimingEngine engine, long now, BarKind kind, string skill = "E")
        => engine.View(now).Bars.Any(b => b.Kind == kind && b.SkillKey == skill);

    /// <summary>水主 / 琳妮特：按住期间蓝条就在走，松手才起红条（用户真机确认的行为）。</summary>
    private static void Hold_Duration_Runs_While_Key_Is_Down()
    {
        var engine = Engine();
        engine.SetActiveSlot(4, 0);

        engine.BeginHold("E", 1000, 1100);
        True(!HasBar(engine, 1100, BarKind.Duration), "还没到长按阈值就画蓝条 ⇒ 点按会闪一条假的");

        engine.BeginHold("E", 1000, 1300);
        Equal(5.7, Remaining(engine, 1300, BarKind.Duration), "按住过了阈值：蓝条从按下(1000)起算，6 秒剩 5.7");

        // 2026-10-18 用户实测纠正：水主的 E 是「释放完」才进 CD，
        // 按住期间红条**不该**在走（0.7.56 曾让它从按下起，被用户当场指出）。
        True(!HasBar(engine, 1300, BarKind.Cooldown), "按住期间红条不起：技能还没放完，CD 没开始");

        engine.BeginHold("E", 1000, 3000);
        Equal(4.0, Remaining(engine, 3000, BarKind.Duration), "每帧重复调用不该叠出第二条");

        var cast = engine.Cast("E", PressKind.Hold, 4000, downMs: 1000);
        Equal(CastOutcome.Started, cast.Outcome, "松手正常结算");
        Equal(10.0, Remaining(engine, 4000, BarKind.Cooldown), "红条从松手(4000)起算：技能放完才进 CD");
        Equal(3.0, Remaining(engine, 4000, BarKind.Duration), "蓝条仍按按下起算（已走 3 秒），松手前后不跳数");
    }

    /// <summary>没进白名单的角色按住时画面不动，蓝条仍旧从松手起算。</summary>
    private static void Hold_Non_Whitelist_Unaffected()
    {
        var engine = Engine();
        engine.SetActiveSlot(2, 0);

        engine.BeginHold("E", 1000, 3000);
        True(!HasBar(engine, 3000, BarKind.Duration), "迪希雅不在白名单，按住时不该提前挂蓝条");

        engine.Cast("E", PressKind.Hold, 3000, downMs: 1000);
        Equal(12, Remaining(engine, 3000, BarKind.Duration), "松手才起蓝条（领域 12 秒）");
    }

    private static void Tap_Cd_Carries_The_Windup()
    {
        // 故意不拿任何角色名当锚点：表里有「丽莎/莉」这种极易写混的字形，用例一旦依赖它就先炸在字面上。
        var tap = new SkillVariant { Cd = 1 };
        var hold = new SkillVariant { Cd = 1 };
        var none = new SkillVariant { Cd = null };
        var zero = new SkillVariant { Cd = 0 };

        Equal(1.3, CooldownWindup.For(tap, PressKind.Tap) ?? -1, "点按要加 0.3 秒前摇（用户实测 0.5 太久，收到 0.3）");
        Equal(1, CooldownWindup.For(hold, PressKind.Hold) ?? -1, "长按不该加：松手才起算，那一刻 CD 已经在走");
        Equal(null, CooldownWindup.For(none, PressKind.Tap), "没冷却值的档位不该被凭空造出一条");
        Equal(0, CooldownWindup.For(zero, PressKind.Tap) ?? -1, "cd=0（明确不画冷却）不许被加成 0.3");
        Equal(null, CooldownWindup.For(null, PressKind.Tap), "整档缺失就原样返回 null");

        // 覆盖层改的是游戏数值，不能被这段前摇吃掉：把 cd 覆盖成 3 ⇒ 红条 3.3
        var cfg = ConfigLoader.Load(ShippedConfigPath()).Config;
        var slot = cfg.Team.Select((t, i) => (t, i)).FirstOrDefault(x => x.t.Length > 0).t;
        var key = cfg.Characters.Keys.First();
        var table = ConfigLoader.Load(ShippedConfigPath()).Config;
        var entry = table.Characters[key]["E"];
        True(entry?.Tap is not null, $"{key} 该有 E 点按档，拿来验覆盖层不被吃掉");
        table.Overrides[key] = new Dictionary<string, SkillOverride> { ["E/tap"] = new SkillOverride { Cd = "7" } };
        table.ApplyOverrides();
        Equal(7, table.Characters[key]["E"].Tap!.Cd ?? -1, "覆盖值本身写进去了");
        Equal(7.3, CooldownWindup.For(table.Characters[key]["E"].Tap, PressKind.Tap) ?? -1, "覆盖之后仍然再加 0.3 秒前摇");
    }

    private static void Hold_Tap_Still_Goes_Straight_To_Cd()
    {
        var engine = Engine();
        engine.SetActiveSlot(4, 0);
        engine.Cast("E", PressKind.Tap, 1000, downMs: 1000);

        Equal(10 + CooldownWindup.Seconds, Remaining(engine, 1000, BarKind.Cooldown), "水主点按直接进 CD");
        True(!HasBar(engine, 1000, BarKind.Duration), "点按没有持续时间，不该画蓝条");
    }

    /// <summary>交付表里带 press 的角色必须正好是白名单那两个 —— 别人被误标要当场看见。</summary>
    private static void Shipped_Press_Anchor_Is_Whitelist_Only()
    {
        var cfg = ConfigLoader.Load(ShippedConfigPath()).Config;
        var flagged = cfg.Characters
            .Where(kv => kv.Value.Any(s => s.Value.Tap?.DurFrom == "press" || s.Value.Hold?.DurFrom == "press"))
            .Select(kv => kv.Key)
            .OrderBy(x => x, StringComparer.Ordinal)
            .ToList();

        Equal("旅行者/水,琳妮特", string.Join(",", flagged), "标了「蓝条从按下起算」的角色");
        Equal("release", cfg.Characters["钟离"]["E"].Hold!.DurFrom, "钟离长按是松手生成护盾，不能被顺手推广");
    }

    /// <summary>迪奥娜属性表那条「每个猫爪2.4秒」是单价：蓝条要按枚数换算（点按 2 枚、长按 5 枚），不能直接拿 2.4 画。</summary>
    private static void Shipped_Unit_Price_Duration_Scaled_By_Claw_Count()
    {
        var cfg = ConfigLoader.Load(ShippedConfigPath()).Config;
        var diona = cfg.Characters["迪奥娜"]["E"];

        Equal(6, diona.Tap!.Cd, "点按冷却照常");
        Equal(15, diona.Hold!.Cd, "长按冷却照常");
        Equal(4.8, diona.Tap!.Dur, "点按二枚 × 2.4 = 4.8 秒");
        Equal(12, diona.Hold!.Dur, "长按五枚 × 2.4 = 12 秒");
        True(diona.Tap!.Dur != 2.4 && diona.Hold!.Dur != 2.4, "单价那个数绝不该直接当持续时间");
        True((diona.Tap!.Source ?? "").Contains("二枚") || (diona.Tap!.Note ?? "").Length > 0, "推导过程要留在表里，别只留个数字");
        Equal(10, cfg.Characters["瑶瑶"]["E"].Tap!.Dur, "瑶瑶「月桂·抛掷型持续时间 10秒」是真状态时长，不许被一起清掉");
    }

}
