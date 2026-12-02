using System.Text;
using System.Text.Json.Nodes;
using SkillTimer.Core;

namespace SkillTimer.Tests;

internal static class Program
{
    private static int _failed;
    private static int _passed;
    private static readonly StringBuilder Report = new();

    private static int Main(string[] args)
    {
        Case("迪希雅点按E → 红20 蓝12", Dehya_Tap_Shows_Red20_Blue12);
        Case("5秒后 → 红剩15 蓝剩7", Dehya_Reminder_After_5s);
        Case("沃雅妮莎E → 红16 蓝16 同步走完", Vanya_E_Seamless);
        Case("冷却期内二次按 E 不重置（迪希雅领域内剑域炽焰）", Cooldown_Repress_Does_Not_Reset);
        Case("无冷却条时靠防抖兜住手抖", Guard_Blocks_DoubleTap_Without_Cd);
        Case("冷却走完再按 → 重置为新周期", Rearm_After_Cd_Resets);
        Case("长按无独立数值时回落点按值", Hold_Falls_Back_To_Tap);
        Case("切人后各槽位计时互不干扰", Slots_Are_Independent);
        Case("切走后后台号位的条继续显示", ViewAll_Shows_Background_Slots);
        Case("ViewAll 永远包含当前号位", ViewAll_Always_Includes_Active);
        Case("空号位不占画面", ViewAll_Hides_Empty_Slots);
        Case("后台号位到期后从画面消失", ViewAll_Drops_Expired_Background);
        Case("号位顺序按 1→4 排", ViewAll_Order_Ascending);
        Case("队伍栏布局四行不越界且等距", Layout_Party_Rows_In_Bounds);
        Case("队伍栏布局右边缘对齐", Layout_Party_Right_Edge);
        Case("4K 画面按比例放大条高", Layout_Scales_With_Height);
        Case("堆叠布局行与行不重叠", Layout_Stack_No_Overlap);
        Case("数字行数变多时自动缩字号，不压到下一行", Layout_Number_Lines_Fit_Within_Row);
        Case("未配置槽位施放 → UnknownSlot + 画面提示", Unknown_Slot_Warns);
        Case("技能无数据 → NoData + 画面提示", No_Data_Warns);
        Case("到期自动消失，不留残余条", Bars_Expire);
        Case("点按/长按判定阈值 250ms", Tap_Hold_Threshold);
        Case("长按默认松手瞬间起算", Hold_Starts_At_Release);
        Case("长按可选达到阈值即起算", Hold_Starts_At_Threshold);
        Case("自动重复（按住不放）只算一次施放", Auto_Repeat_Counts_Once);
        Case("重置计数：清空所有号位当前显示的红/蓝条", Engine_ClearAllBars_ClearsEverySlot);
        Case("换队伍：条按角色名迁移（换号位跟着走、离队丢掉）", Reload_Team_Change_Moves_Or_Drops_Bars);
        Case("切人时在按中的E被强制结算", Flush_On_Switch);
        Say(string.Empty);
        Say("—— E 图标校准 ——");
        Say(string.Empty);
        Say("—— 充能/段数型角色（薇斯纳）：起飞落地不计 CD ——");
        Case("飞行中按 E 是落地（菱形全消失 2→0 颗），不许起表", Stage_Landing_Clears_Charges_Is_Not_A_Cast);
        Case("落地后立刻开对话：HUD 被收走也不许凭空起 CD", Stage_HudHidden_During_Dialog_Does_Not_Commit);
        Case("切走再切回来：旧基线不许复用，没重新学到基线前不起表", Stage_Baseline_Reset_After_Switching_Back);
        Case("按键瞬间采样不可见：没看到菱形就不计 CD", Stage_Unseen_At_Press_Does_Not_Start_Bars);
        Case("按下时三颗就已经对上（巡风余威）⇒ 不算新施放", Stage_Already_Charged_At_Press_Is_Not_New_Cast);
        Case("按下时青菱本来就是 2 颗（候选帧也算）⇒ 不是从无到有", Stage_Press_Baseline_Uses_Candidate_Too);
        Case("冷却还在走时再按（哪怕段数变了）不重置", Stage_Repress_While_Cooling_Suppressed);
        Case("非段数角色不受这套影响，照常按键即起表", Stage_Policy_Only_For_Listed_Characters);
        Case("段数判定：代码默认关、交付配置开（DPI 已修，理由换了）", Stage_Detect_Defaults_After_Dpi_Fix);
        Case("内置策略表只认薇斯纳，别谁都被它管住", Stage_Policy_Table_Is_Explicit);
        Case("F 黄圈闸门：金环+暗心+深色底才过，空/实心/偏移/亮底都拒", QuickConfirmGate_RingOnlyPasses);
        Case("写 F 黄圈开关：只改 settings.fClickConfirm", QuickConfirm_Toggle_Writer);
        Case("写屏幕下方提示开关：只改 settings.showToast", ShowToast_Toggle_Writer);
        Case("自动拾取名单：旧配置迁移成手动/排除，生效名单不变", AutoPick_Lists_Migration);
        Case("自动拾取白名单：只认拾取/采集，不认开启/对话", PromptMatcher_Whitelist_Only);
        Case("白名单命中取最长项：拾取甜甜花 → 甜甜花（不是「拾取」）", PromptMatcher_Prefers_Longest_Item_Name);
        Case("同一件东西的不同 OCR 写法归到同一把同名保护键", AutoPick_Guard_Key_Uses_Matched_Name);
        Case("普通拾取复核：同一键帽文字允许按，背景轻微变化不拦", AutoPick_Keycap_Proof_Allows_Same_Text);
        Case("普通拾取复核：文字变化、位置变化或键帽消失都禁止按", AutoPick_Keycap_Proof_Rejects_Changes);
        Case("全区域兜底：首帧和动画变化帧跳过，稳定帧才允许", AutoPick_Full_Region_Requires_Stable_Keycap);
        Case("生物白名单：BWIKI 106 条可捕捉生物全在，不能捕捉的不加", AutoPick_Wildlife_Defaults);
        Case("自动拾取出厂清单：覆盖全量采集/掉落，清理后不重复", AutoPick_Defaults);
        Case("写自动拾取设置：开关/测试/白名单/黑名单只动这几个键", AutoPick_Writer);
        Say(string.Empty);
        Say("—— 队伍栏 OCR 名字匹配（封闭集合）——");
        Case("真机 OCR 四行原文都能落回正确名字", Matcher_Real_Ocr_Strings);
        Case("错一个字可救：奥黛答 → 奥黛塔", Matcher_One_Char_Off);
        Case("噪声尾巴要去掉：薇斯纳的 → 薇斯纳", Matcher_Trailing_Noise);
        Case("两字名不许错字：安泊 必须拒绝", Matcher_Short_Name_Is_Strict);
        Case("漏读一个字时优先匹「整个包住」的那个（琳妮特读成、妮特）", Matcher_Missing_Leading_Char_Prefers_Containment);
        Case("糊到差两个字仍然拒：邓牮妮莎 不许救成沃雅妮莎", Matcher_Garbled_Long_Name_Still_Rejected);
        Case("两字名少读一个字不许救（柏 → 安柏 要拒）", Matcher_Two_Char_Name_Loses_A_Char_Rejected);
        Case("并列最近一律拒绝，不挑一个", Matcher_Tie_Is_Rejected);
        Case("读不到字就是读不到，不许匹", Matcher_Empty_Rejected);
        Case("头尾漏字算命中：沃雅 → 沃雅妮莎（旧版长度门槛会整行拒）", Matcher_Low_Contrast_Truncation_Rescued);
        Case("两头多吃噪声字算命中：一薇斯纳 / 鼕林妮特", Matcher_Leading_Icon_Noise_Rescued);
        Case("漏字只在被压住的那一头，且必须唯一：沃雅 不许硬凑", Matcher_Truncation_Must_Be_Unique);
        Case("读串比名字长出一截时不许去够单字名（沃雅妮琴 ≠ 琴）", Matcher_Noise_Cap_Blocks_Short_Name);
        Case("「◀」被读成 0 也算噪声，一律丢掉", Matcher_Digits_Are_Noise);
        Case("真机日志里那些该拒的糊字，一条都不许救", Matcher_Garbled_Reads_Still_Rejected);
        Case("拿交付表复跑真机原文：该救的救回、不该认的一条不认", Shipped_Table_Replays_Real_Log_Reads);
        Case("角色名按拼音排（下拉列表用的就是它）", Names_Sort_By_Pinyin);
        Case("交付表分得清「该角色无长按」和「长按沿用点按」", Shipped_Table_Marks_Which_Characters_Have_No_Hold);
        Case("长按动作名单：wiki 没数值行不等于游戏没长按（安柏反例）", HoldInput_List_Covers_Known_Hold_Characters);
        Case("OCR 三种画法的像素数学：亮字掩膜 / 自动量程 / 原样不动", Ocr_Preprocess_Variants);
        Case("PP-OCR 前纵向裁到文字带：字高翻倍、无字时原样退回", OcrTrim_Crops_To_Text_Band);
        Case("主角匹到「旅行者」，元素留给用户选", Matcher_Traveler_Needs_Element_Choice);

        Say(string.Empty);
        Say("—— 按号位跨帧投票（不再要求某一帧四行全对）——");
        Case("四行全对 → 可以改配置", Vote_All_Slots_From_One_Frame_Applies);
        Case("真机形状：没有任何一帧四行全对，但每行都在某帧读对过 → 拼得出整队", Vote_Rescues_When_No_Frame_Is_Perfect);
        Case("整帧一个汉字都没有 = 画面没就绪，不算一次重试", Vote_Blank_Frame_Not_Counted);
        Case("同一号位两帧认出两个人 → 判读数不一致，去问用户", Vote_Disagreement_Is_Unresolved);
        Case("投票完还有号位认不出 → 列出所有没认出的号位去问", Vote_Lists_Every_Unresolved_Slot);
        Case("两个号位读成同一个人 → 退回去问，不许写重名队伍", Vote_Duplicate_Character_Is_Unresolved);
        Case("没选元素就不给 team 名字，绝不替用户猜", Traveler_Team_Key_Never_Guesses);
        Case("弹框回答一次写完：team + 主角设置同一份文件、只备份一份 .bak", Writer_Team_And_Traveler_In_One_Go);
        Case("写队伍：同一个人占两个号位（含别名）要整次拒写", Writer_Rejects_Duplicate_Characters);
        Case("两个写并发：两边的修改都要留下（读-改-写加锁）", Writer_Concurrent_Saves_Keep_Both_Changes);
        Case("配置段写成 null：加载器归一化、不许 NRE", Loader_Normalizes_Null_Sections);

        Say(string.Empty);
        Say("—— 0.7.40：每个角色只跟 E 或 Q ——");

        Say(string.Empty);
        Say("—— 长按持续输出型（水主 / 琳妮特）：按住就走蓝条 ——");
        Case("按住过阈值就挂蓝条，松手才起红条，前后不跳数", Hold_Duration_Runs_While_Key_Is_Down);
        Case("不在白名单的角色（迪希雅）按住时画面不动", Hold_Non_Whitelist_Unaffected);
        Case("水主点按仍直接进 CD、不画蓝条", Hold_Tap_Still_Goes_Straight_To_Cd);
        Case("点按 E 一律多算 0.5 秒前摇，覆盖值和长按都不许吃掉它", Tap_Cd_Carries_The_Windup);
        Case("双风共鸣：≥2 个风才 −5%、不叠加、主角按元素数", Resonance_Double_Anemo_Rules);
        Case("先按共鸣缩再加前摇（顺序反了会削掉 0.015 秒）", Windup_Applies_After_Resonance);
        Case("元素表必须跟数值表对得上，查不到的要写死在名单里", Element_Map_Covers_Shipped_Table);
        Case("两字名那种大片留白的条带，裁边要裁得出字且不丢字", Trim_Crops_Whitespace);
        Case("交付表里带「按下起算」的角色正好等于白名单", Shipped_Press_Anchor_Is_Whitelist_Only);
        Case("迪奥娜「每个猫爪2.4秒」按枚数换算成 4.8/12 秒，不拿单价直接画", Shipped_Unit_Price_Duration_Scaled_By_Claw_Count);

        Say(string.Empty);
        Say("—— 数值覆盖层（托盘「修改角色技能时间…」写的就是这一层）——");
        Case("覆盖值解析：留空=不覆盖、「无」=不画、小数可、负数和乱码拒", Override_Parse_Rules);
        Case("覆盖只盖内存里的表，characters 段一个字不动", Override_Applies_Without_Touching_The_Table);
        Case("覆盖成「无」⇒ 那条不画（引擎侧真的没有蓝条）", Override_None_Hides_The_Bar);
        Case("覆盖写错角色/档名/秒数要响亮报出来，且不许牵连正常条目", Override_Bad_Input_Warns_Loudly);
        Case("删单条 / 清空全部 / 带时间戳备份 / 回滚 .bak", Override_Revert_And_Reset_All);
        Case("多次保存不许互相抹掉：只改 CD 时 DUR/按下触发要留着", Override_Partial_Save_Keeps_Other_Fields);
        Case("添加新角色：characters 表加空 E/Q，重复添加不重复写", Add_Character_Adds_Empty_Entry);
        Case("角色数据快照：整份写回保留覆盖/自定义角色/记 Q，其他设置不动", RoleSnapshot_Roundtrip_Keeps_User_Data_And_Other_Settings);
        Case("出厂与用户配置分离：覆盖新版 characters.json 后自定义覆盖/角色/黑白名单全保留", SplitStorage_Preserves_UserData_When_Factory_Characters_Overwritten);
        Case("备份文件校验：坏 JSON / 空内容拒解析，交付文本能读回", RoleBackup_ParseText_Rejects_Garbage);
        Case("开发者模式：F 坐标/间隔/识别度一次写入，空列表=全删", Developer_Mode_Writes_Anchors);
        Case("durFrom=press 的覆盖：蓝条从按下起算、红条仍从松手起算", Override_DurFrom_Makes_The_Bar_Start_At_Press);
        Case("框里显示什么 / 「BWIKI 原值」必须从没套覆盖的那份读", BoxText_And_Original_Table);

        Say(string.Empty);
        Say("—— 米游社自动签到 ——");
        Case("DS1 签名 / Cookie 解析 / 返回码分类", Miyoushe_Ds_Cookie_Classify);
        Case("Cookie 加密落盘、状态重载与每日判定", Miyoushe_State_Roundtrip);
        Case("米游社实时便笺：DS2 签名、JSON 解析（含历练点）与树脂推算", Miyoushe_DailyNote_Ds2_Parse_Estimate);
        Case("数据自动更新开关与 24h 周期/更新日志持久化", DataUpdateHistory_Due_Record_And_AutoUpdateSwitch);
        Case("快捷键仅前台开关、满树脂提醒开关与分离存储备份", NewSettings_Writers_And_SplitBackup);
        Case("软件版本更新检测：版本号归一化与新旧比对", AppUpdateChecker_Version_Comparison);

        Say(string.Empty);
        Say("—— 快捷键（托盘「快捷键设置…」，可改可清空）——");
        Case("六个动作、出厂全不设，F1/F24 边界算 F 键", Hotkeys_Table_And_F_Key_Bounds);
        Case("文件里缺键=吃出厂默认，显式 0=明确不设（两回事）", Hotkeys_Missing_Keeps_Default_But_Zero_Unsets);
        Case("两个动作撞键、撞 E/1234 要点名拒；全清空与字母键合法", Hotkeys_Validate_Catches_Every_Clash);
        Case("写快捷键：六个键一次写全，其余内容一个字不动", Hotkeys_Writer_Keeps_Everything_Else);
        Case("写「按下触发 CD」名单：缺键先铺出厂名单，再按角色增删", HoldInput_Writer_Seeds_Defaults_And_Edits);
        Case("覆盖写成「无」时留住最后数值，改回数值后清掉", Override_Writer_Keeps_Last_Value_For_None);
        Case("交付配置里的 hotkeys 段能解析，且等于出厂六项", Hotkeys_Shipped_Config_Parses);
        Case("删掉的 F7 校准预览：功能没了、老配置里那个键也不许报假 warning", Preview_Hotkey_Fully_Removed);
        Case("开机自启的命令行拼装与路径比对（不碰注册表）", AutoStart_Command_Path_Logic);
        Case("队伍栏可见性：真机样本（健康/半张/全黑）判定正确", PartyBar_Visibility_Real_Samples);

        Say(string.Empty);
        Say("—— 显示设置窗（托盘「显示设置…」）与写盘守门 ——");
        Case("名字在表里查不到 ⇒ 整次拒写，文件一个字不动、也不留 .bak", Team_Write_Refuses_Names_Not_In_Table);
        Case("五个可调数值：读回、只改这五个、压线放行差一格拒、全角数字认", Overlay_Tuning_Roundtrip_And_Ranges);
        Case("写 overlay 只动那五个键 + 收起开关，style/widthRatio/characters 都不碰", Writer_Overlay_Keeps_Everything_Else);
        Case("写 overlay 颜色：四色只动 colors，非法色拒", Writer_Overlay_Colors);

        Say(string.Empty);
        Say("—— 主题调色板（Catppuccin Mocha）：字色必须由底色算出来 ——");
        Case("WCAG 亮度与对比度算得对（含坏值不抛）", Palette_Luminance_And_Contrast_Math);
        Case("TextOn 在亮底/暗底/中蓝底上都挑对墨，全套色自检通过", Palette_TextOn_Picks_The_Readable_Ink);
        Case("中灰底两种墨都不够 4.5 ⇒ Audit 必须响亮报出来", Palette_Audit_Fails_Loudly_On_A_Low_Contrast_Pair);
        Case("遮罩可见性：取消「切出收起」后即使游戏不在前台也必须显示（0.7.29 的病因）", Overlay_Visibility_Rule);

        Say(string.Empty);
        Say($"通过 {_passed} / 失败 {_failed}");

        var reportPath = Path.Combine(AppContext.BaseDirectory, "testresults.txt");
        File.WriteAllText(reportPath, Report.ToString(), new UTF8Encoding(true));
        Console.WriteLine($"结果文件 {reportPath}");

        return _failed == 0 ? 0 : 1;
    }

    private static void Say(string line)
    {
        Console.WriteLine(line);
        Report.AppendLine(line);
    }

    private static void Case(string name, Action test)
    {
        try
        {
            test();
            _passed++;
            Say($"[通过] {name}");
        }
        catch (Exception e)
        {
            _failed++;
            Say($"[失败] {name}\n       {e.Message}");
        }
    }

    private static RootConfig Cfg()
    {
        var config = new RootConfig();
        config.Settings.RearmGuardMs = 350;
        config.Settings.HoldThresholdMs = 250;
        config.Settings.SwitchKeys = new List<int> { 0x31, 0x32, 0x33, 0x34 };

        config.Characters["沃雅妮莎"] = new Dictionary<string, SkillEntry>
        {
            ["E"] = new SkillEntry { Tap = new SkillVariant { Cd = 16, Dur = 16 } },
            ["Q"] = new SkillEntry { Tap = new SkillVariant { Cd = 15 } },
        };
        config.Characters["迪希雅"] = new Dictionary<string, SkillEntry>
        {
            ["E"] = new SkillEntry { Tap = new SkillVariant { Cd = 20, Dur = 12 } },
        };
        config.Characters["琳妮特"] = new Dictionary<string, SkillEntry>
        {
            // 长按期间持续奔跑、松手才释放进 CD ⇒ 和白名单里同一类
            ["E"] = new SkillEntry
            {
                Tap = new SkillVariant { Cd = 12 },
                Hold = new SkillVariant { Cd = 12, Dur = 2.5, DurFrom = "press" },
            },
        };

        // 水主：长按期间就是持续输出（蓝条从按下起算），点按直接进 CD（tap 没有 dur）。
        // 表里的键用真名「旅行者/水」，team 里写别名「水主」—— 和交付配置的实际形态一致
        config.Characters["旅行者/水"] = new Dictionary<string, SkillEntry>
        {
            ["E"] = new SkillEntry
            {
                Tap = new SkillVariant { Cd = 10 },
                Hold = new SkillVariant { Cd = 10, Dur = 6, DurFrom = "press" },
            },
        };

        config.Team.AddRange(new[] { "沃雅妮莎", "迪希雅", "琳妮特", "水主" });
        config.BuildSlots();
        return config;
    }

    private static TimingEngine Engine() => new(Cfg());

    private static double Remaining(TimingEngine engine, long now, BarKind kind, string skill = "E")
    {
        var bar = engine.View(now).Bars.FirstOrDefault(b => b.Kind == kind && b.SkillKey == skill);
        if (bar is null)
        {
            throw new Exception($"槽{engine.ActiveSlot} 在 {now}ms 没有 {skill}/{kind} 条");
        }

        return Math.Round(bar.RemainingSeconds, 3);
    }

    private static void Equal(double expected, double actual, string what)
    {
        if (Math.Abs(expected - actual) > 0.001)
        {
            throw new Exception($"{what}：期望 {expected}，实际 {actual}");
        }
    }

    private static void Equal<T>(T expected, T actual, string what)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
        {
            throw new Exception($"{what}：期望 {expected}，实际 {actual}");
        }
    }

    private static void True(bool condition, string what)
    {
        if (!condition)
        {
            throw new Exception($"{what}：条件不成立");
        }
    }

    /// <summary>这批事件里必须出现某一类，否则报"没有 X 动作，实际 Y"。</summary>
    private static void Has(IReadOnlyList<IconEvent> events, IconEventType type, string what)
        => True(events.Any(e => e.Type == type),
            $"{what}：没有 {type} 动作，实际 {string.Join("、", events.Select(e => e.Type).Distinct())}");

    private static void Dehya_Tap_Shows_Red20_Blue12()
    {
        var engine = Engine();
        engine.SetActiveSlot(2, 0);
        var result = engine.Cast("E", PressKind.Tap, 0);

        Equal(CastOutcome.Started, result.Outcome, "施放结果");
        Equal(1, engine.View(0).Bars.Count(b => b.Kind == BarKind.Cooldown), "红条数量");
        Equal(1, engine.View(0).Bars.Count(b => b.Kind == BarKind.Duration), "蓝条数量");
        Equal(20 + CooldownWindup.Seconds, Remaining(engine, 0, BarKind.Cooldown), "红条总长");
        Equal(12, Remaining(engine, 0, BarKind.Duration), "蓝条总长");
    }

    private static void Dehya_Reminder_After_5s()
    {
        var engine = Engine();
        engine.SetActiveSlot(2, 0);
        engine.Cast("E", PressKind.Tap, 0);

        Equal(15 + CooldownWindup.Seconds, Remaining(engine, 5000, BarKind.Cooldown), "5秒后红条");
        Equal(7, Remaining(engine, 5000, BarKind.Duration), "5秒后蓝条");
    }

    private static void Vanya_E_Seamless()
    {
        var engine = Engine();
        engine.SetActiveSlot(1, 0);
        engine.Cast("E", PressKind.Tap, 0);

        Equal(16 + CooldownWindup.Seconds, Remaining(engine, 0, BarKind.Cooldown), "沃雅妮莎红条");
        Equal(16, Remaining(engine, 0, BarKind.Duration), "沃雅妮莎蓝条");
        Equal(11 + CooldownWindup.Seconds, Remaining(engine, 5000, BarKind.Cooldown), "5秒后红条");
        Equal(11, Remaining(engine, 5000, BarKind.Duration), "5秒后蓝条");
    }

    private static void Cooldown_Repress_Does_Not_Reset()
    {
        // 迪希雅：领域 12 秒持续内可以再放一次「剑域炽焰」，那是同一次施放的延续，
        // 既不能重置 20 秒冷却，也不能重置 12 秒持续。
        var engine = Engine();
        engine.SetActiveSlot(2, 0);
        engine.Cast("E", PressKind.Tap, 0);
        var second = engine.Cast("E", PressKind.Hold, 5000);

        Equal(CastOutcome.SuppressedByCooldown, second.Outcome, "冷却期内第二次按 E");
        Equal(15 + CooldownWindup.Seconds, Remaining(engine, 5000, BarKind.Cooldown), "红条仍从第一次起算");
        Equal(7, Remaining(engine, 5000, BarKind.Duration), "蓝条仍从第一次起算");

        var third = engine.Cast("E", PressKind.Tap, 11000);
        Equal(CastOutcome.SuppressedByCooldown, third.Outcome, "持续将尽时再按也不重置");
        Equal(9 + CooldownWindup.Seconds, Remaining(engine, 11000, BarKind.Cooldown), "红条继续走");
    }

    private static void Guard_Blocks_DoubleTap_Without_Cd()
    {
        // 只有持续时间、没有冷却的技能：靠 rearmGuardMs 兜住手抖重复按键
        var config = Cfg();
        config.Slots[0].Skills["E"] = new SkillEntry { Tap = new SkillVariant { Cd = null, Dur = 16 } };
        var engine = new TimingEngine(config);

        engine.Cast("E", PressKind.Tap, 0);
        var second = engine.Cast("E", PressKind.Tap, 100);

        Equal(CastOutcome.SuppressedByGuard, second.Outcome, "无冷却条时 100ms 内的抖动");
        Equal(15.9, Math.Round(engine.View(100).Bars.First(b => b.Kind == BarKind.Duration).RemainingSeconds, 1), "蓝条仍从第一次起算");
    }

    private static void Rearm_After_Cd_Resets()
    {
        var engine = Engine();
        engine.Cast("E", PressKind.Tap, 0);
        var second = engine.Cast("E", PressKind.Tap, 17000);

        Equal(CastOutcome.Started, second.Outcome, "冷却走完再按 → 新周期");
        Equal(16 + CooldownWindup.Seconds, Remaining(engine, 17000, BarKind.Cooldown), "重置后红条");
        Equal(16, Remaining(engine, 17000, BarKind.Duration), "重置后蓝条");
    }

    private static void Hold_Falls_Back_To_Tap()
    {
        var engine = Engine();
        engine.SetActiveSlot(2, 0);
        var result = engine.Cast("E", PressKind.Hold, 0);

        Equal(CastOutcome.Started, result.Outcome, "长按迪希雅E");
        Equal(20, Remaining(engine, 0, BarKind.Cooldown), "长按回落到点按冷却");
        Equal(12, Remaining(engine, 0, BarKind.Duration), "长按回落到点按持续");
    }

    private static void Slots_Are_Independent()
    {
        var engine = Engine();
        engine.Cast("E", PressKind.Tap, 0);
        engine.SetActiveSlot(2, 1000);

        Equal(0, engine.View(1000).Bars.Count, "切到2号位不该带着1号位的条");

        engine.Cast("E", PressKind.Tap, 1000);
        engine.SetActiveSlot(1, 6000);

        Equal(10 + CooldownWindup.Seconds, Remaining(engine, 6000, BarKind.Cooldown), "切回1号位仍按第一次施放倒计时");
    }

    private static double RemainingOf(SlotView view, BarKind kind, string skill = "E")
    {
        var bar = view.Bars.FirstOrDefault(b => b.Kind == kind && b.SkillKey == skill);
        if (bar is null)
        {
            throw new Exception($"号位{view.Slot} 没有 {skill}/{kind} 条");
        }

        return Math.Round(bar.RemainingSeconds, 1);
    }

    private static void ViewAll_Shows_Background_Slots()
    {
        var engine = Engine();
        engine.Cast("E", PressKind.Tap, 0);
        engine.SetActiveSlot(2, 1000);
        engine.Cast("E", PressKind.Tap, 1000);

        var views = engine.ViewAll(6000);

        var s1 = views.FirstOrDefault(v => v.Slot == 1) ?? throw new Exception("切走后 1号位从画面消失了");
        var s2 = views.FirstOrDefault(v => v.Slot == 2) ?? throw new Exception("当前 2号位没在画面里");

        Equal(10 + CooldownWindup.Seconds, RemainingOf(s1, BarKind.Cooldown), "1号位红条在后台继续走");
        Equal(10, RemainingOf(s1, BarKind.Duration), "1号位蓝条在后台继续走");
        Equal(15 + CooldownWindup.Seconds, RemainingOf(s2, BarKind.Cooldown), "2号位红条");
        Equal(7, RemainingOf(s2, BarKind.Duration), "2号位蓝条");
        True(!s1.IsCurrent, "1号位不该标成当前");
        True(s2.IsCurrent, "2号位应标成当前");
    }

    private static void ViewAll_Always_Includes_Active()
    {
        var engine = Engine();
        engine.SetActiveSlot(3, 0);

        var views = engine.ViewAll(0);

        Equal(1, views.Count, "只该有当前号位");
        Equal(3, views[0].Slot, "当前号位");
        True(views[0].IsCurrent, "当前标记");
        Equal(0, views[0].Bars.Count, "没施放就不该有条");
    }

    private static void ViewAll_Hides_Empty_Slots()
    {
        var engine = Engine();
        engine.Cast("E", PressKind.Tap, 0);
        engine.SetActiveSlot(2, 100);

        Equal(2, engine.ViewAll(100).Count, "1号位有条 + 2号位当前，3/4号位空着不该占画面");
    }

    private static void ViewAll_Drops_Expired_Background()
    {
        var engine = Engine();
        engine.Cast("E", PressKind.Tap, 0);
        engine.SetActiveSlot(2, 500);
        engine.Cast("E", PressKind.Tap, 500);

        var views = engine.ViewAll(17000);

        True(!views.Any(v => v.Slot == 1), "1号位两条都到期后不该继续占画面");
        True(views.Any(v => v.Slot == 2), "2号位红条还在 20 秒内");
    }

    private static void ViewAll_Order_Ascending()
    {
        var engine = Engine();
        engine.SetActiveSlot(2, 0);
        engine.Cast("E", PressKind.Tap, 0);
        engine.SetActiveSlot(1, 0);
        engine.Cast("E", PressKind.Tap, 0);

        Equal("1,2", string.Join(",", engine.ViewAll(1000).Select(v => v.Slot)), "号位顺序");
    }

    private static void Layout_Party_Rows_In_Bounds()
    {
        var config = new OverlayConfig();
        var sizes = new[] { (1920d, 1080d), (3840d, 2160d), (1280d, 720d), (2560d, 1080d) };

        foreach (var (w, h) in sizes)
        {
            var boxes = Enumerable.Range(1, 4).Select(s => PartyColumnLayout.Row(s, w, h, config)).ToList();

            for (var i = 0; i < boxes.Count; i++)
            {
                var b = boxes[i];
                True(b.X > 0 && b.Y > 0, $"{w:0}x{h:0} 第{i + 1}行应在画面内，实际 X={b.X:0.#} Y={b.Y:0.#}");
                True(b.X + b.W < w * 0.9, $"{w:0}x{h:0} 第{i + 1}行不该压到右侧头像列");
                True(b.Y + b.H < h, $"{w:0}x{h:0} 第{i + 1}行超出画面高度");

                if (i > 0)
                {
                    Equal(h * config.RowStepRatio, boxes[i].Y - boxes[i - 1].Y, $"{w:0}x{h:0} 行距");
                }
            }
        }
    }

    private static void Layout_Party_Right_Edge()
    {
        var config = new OverlayConfig();
        var first = PartyColumnLayout.Row(1, 1920, 1080, config);
        var last = PartyColumnLayout.Row(4, 1920, 1080, config);

        Equal(1920 * config.RightEdgeRatio, first.X + first.W, "1号位右边缘");
        Equal(1920 * config.RightEdgeRatio, last.X + last.W, "四行右边缘必须对齐成一条竖线");
    }

    private static void Layout_Scales_With_Height()
    {
        var config = new OverlayConfig();
        var hd = PartyColumnLayout.Row(1, 1920, 1080, config);
        var uhd = PartyColumnLayout.Row(1, 3840, 2160, config);

        Equal(2, uhd.H / hd.H, "4K 条块高度应是 1080p 的两倍");
        Equal(2, uhd.W / hd.W, "4K 条宽应随画面翻倍");
        Equal(2, uhd.Y / hd.Y, "4K 行位置也应等比下移");
    }

    private static void Layout_Stack_No_Overlap()
    {
        var config = new OverlayConfig { Anchor = "stack" };
        var boxes = Enumerable.Range(0, 4).Select(i => PartyColumnLayout.Stack(i, config, 1080)).ToList();

        for (var i = 1; i < boxes.Count; i++)
        {
            True(boxes[i].Y >= boxes[i - 1].Y + boxes[i - 1].H, $"第{i + 1}行与上一行重叠");
        }
    }

    private static void Layout_Number_Lines_Fit_Within_Row()
    {
        var config = new OverlayConfig();

        var two = PartyColumnLayout.NumberBlock(2, 1, 1080, config);
        Equal(26, two.Size, "两行时用设定字号");

        var four = PartyColumnLayout.NumberBlock(4, 1, 1080, config);
        True(four.Size < 26, $"四行应自动缩字号，实际 {four.Size:0.#}");
        True(four.LineHeight * 4 <= 1080 * config.RowStepRatio, "四行不能超出一个头像行的行距");

        var uhd = PartyColumnLayout.NumberBlock(2, 1, 2160, config);
        Equal(2, uhd.Size / two.Size, "4K 下字号翻倍");
    }

    private static void Unknown_Slot_Warns()
    {
        var engine = Engine();
        engine.SetActiveSlot(5, 0);
        var result = engine.Cast("E", PressKind.Tap, 0);

        Equal(CastOutcome.UnknownSlot, result.Outcome, "未配置槽位");
        Equal("槽5 未配置角色", engine.View(0).Warning, "画面提示");
        Equal(0, engine.View(0).Bars.Count, "不该画出条");

        True(engine.View(3000).Warning is null, "2.5秒后提示应自动消失");
    }

    private static void No_Data_Warns()
    {
        var engine = Engine();
        engine.SetActiveSlot(2, 0);
        var result = engine.Cast("Q", PressKind.Tap, 0);

        Equal(CastOutcome.NoData, result.Outcome, "2号位没配Q");
        Equal("迪希雅 Q 无数据", engine.View(0).Warning, "画面提示");
    }

    private static void Bars_Expire()
    {
        var engine = Engine();
        engine.SetActiveSlot(2, 0);
        engine.Cast("E", PressKind.Tap, 0);

        Equal(1, engine.View(11999).Bars.Count(b => b.Kind == BarKind.Duration), "蓝条 12s 到期前仍在");
        Equal(0, engine.View(12000).Bars.Count(b => b.Kind == BarKind.Duration), "蓝条到期后消失");
        Equal(1, engine.View(19999).Bars.Count(b => b.Kind == BarKind.Cooldown), "红条 20s 到期前仍在");
        // 红条现在要走 20 + 前摇，所以"全部到期"的时刻也要往后挪同样一段 —— 不是把断言放宽，是这一条测的就是"到点没到点"
        Equal(1, engine.View(20000).Bars.Count(b => b.Kind == BarKind.Cooldown), "刚过表值 20s 还在前摇里，红条不该已经消失");
        Equal(0, engine.View(20500).Bars.Count, "全部到期后不该有残余");
    }

    private static void Tap_Hold_Threshold()
    {
        var resolver = new PressResolver { HoldThresholdMs = 250 };

        resolver.Feed(new RawKey(0x45, true, 0));
        var quick = resolver.Feed(new RawKey(0x45, false, 100));

        True(quick.HasValue, "100ms 松手应结算");
        Equal(PressKind.Tap, quick!.Value.Kind, "100ms 判定点按");
        Equal(0, quick.Value.StartMs, "点按起算取按下时刻");

        resolver.Feed(new RawKey(0x45, true, 1000));
        var long_ = resolver.Feed(new RawKey(0x45, false, 1600));

        Equal(PressKind.Hold, long_!.Value.Kind, "600ms 判定长按");
    }

    private static void Hold_Starts_At_Release()
    {
        var resolver = new PressResolver { HoldThresholdMs = 250, HoldStartsOnRelease = true };
        resolver.Feed(new RawKey(0x45, true, 0));
        var press = resolver.Feed(new RawKey(0x45, false, 800));

        Equal(800, press!.Value.StartMs, "长按起算=松手时刻");
    }

    private static void Hold_Starts_At_Threshold()
    {
        var resolver = new PressResolver { HoldThresholdMs = 250, HoldStartsOnRelease = false };
        resolver.Feed(new RawKey(0x45, true, 0));
        var press = resolver.Feed(new RawKey(0x45, false, 800));

        Equal(250, press!.Value.StartMs, "长按起算=按下+阈值");
    }

    private static void Auto_Repeat_Counts_Once()
    {
        var resolver = new PressResolver { HoldThresholdMs = 250 };
        resolver.Feed(new RawKey(0x45, true, 0));
        True(resolver.Feed(new RawKey(0x45, true, 50)) is null, "系统自动重复不该产生新施放");
        True(resolver.Feed(new RawKey(0x45, true, 100)) is null, "第二次自动重复同样忽略");

        var press = resolver.Feed(new RawKey(0x45, false, 120));
        Equal(2, press!.Value.RepeatCount, "自动重复次数被记录");
        Equal(PressKind.Tap, press.Value.Kind, "仍是点按");
    }

    private static void Engine_ClearAllBars_ClearsEverySlot()
    {
        var engine = new TimingEngine(Cfg());
        engine.SetActiveSlot(1, 0);
        engine.Cast("E", PressKind.Tap, 1000);
        engine.SetActiveSlot(2, 1100);
        engine.Cast("E", PressKind.Tap, 1200);

        var before = engine.ViewAll(1300).Sum(v => v.Bars.Count);
        True(before >= 2, $"两个号位都该有红/蓝条，实际 {before} 条");

        var removed = engine.ClearAllBars();
        Equal(before, removed, "返回值就是清掉的条数");
        Equal(0, engine.ViewAll(1300).Sum(v => v.Bars.Count), "清空后画面上不许还有条");
    }

    /// <summary>
    /// 换队伍后条要按**角色名**对齐：同一个人还在原号位就留，换号位就搬，离队就丢。
    /// 以前 Reload 只换 Config，1 号位从芭芭拉换成钟离时，那条 32 秒的红条会原样挂在钟离名下。
    /// </summary>
    private static void Reload_Team_Change_Moves_Or_Drops_Bars()
    {
        var config = Cfg();
        var engine = new TimingEngine(config);
        engine.SetActiveSlot(2, 0);
        engine.Cast("E", PressKind.Tap, 0);   // 2 号位迪希雅：红 20.3 / 蓝 12

        // 1) 2 号位和 3 号位对调：条要跟着迪希雅搬到 3 号位
        var swapped = Cfg();
        (swapped.Team[1], swapped.Team[2]) = (swapped.Team[2], swapped.Team[1]);
        swapped.BuildSlots();
        engine.Reload(swapped);

        var slot2 = engine.ViewAll(1000).Single(v => v.Slot == 2);
        var slot3 = engine.ViewAll(1000).Single(v => v.Slot == 3);
        Equal("琳妮特", slot2.Character, "2 号位现在是琳妮特");
        Equal(0, slot2.Bars.Count, "迪希雅走了，2 号位不该留着她的条");
        Equal("迪希雅", slot3.Character, "3 号位现在是迪希雅");
        Equal(2, slot3.Bars.Count, "红蓝两条都要跟着人搬过去");

        // 2) 迪希雅离队：条直接丢掉
        var gone = Cfg();
        gone.Team[2] = "钟离";
        gone.Characters["钟离"] = new Dictionary<string, SkillEntry>
        {
            ["E"] = new SkillEntry { Tap = new SkillVariant { Cd = 12 } },
        };
        gone.BuildSlots();
        engine.Reload(gone);

        engine.SetActiveSlot(3, 1000);
        var after = engine.View(1000);
        Equal("钟离", after.Character, "3 号位现在是钟离");
        Equal(0, after.Bars.Count, "离队角色的条必须清掉");
    }

    private static void Flush_On_Switch()
    {
        var resolver = new PressResolver { HoldThresholdMs = 250 };
        resolver.Feed(new RawKey(0x45, true, 0));

        True(resolver.Flush(0x51, 50) is null, "没按住的键不该被结算");

        var press = resolver.Flush(0x45, 80);
        Equal(PressKind.Tap, press!.Value.Kind, "切人时按住的E被结算成点按");
        Equal(0, press.Value.StartMs, "点按起算仍是按下时刻");
        True(resolver.Flush(0x45, 90) is null, "结算后不重复触发");

        // 长按期间切人：StartMs 必须按松手（切人那一刻）算，DownMs 仍保留按下时刻供 durFrom=press 使用
        resolver.Feed(new RawKey(0x45, true, 100));
        var holdPress = resolver.Flush(0x45, 500);
        Equal(PressKind.Hold, holdPress!.Value.Kind, "按住超过阈值后切人应结算成长按");
        Equal(500, holdPress.Value.StartMs, "长按切人结算的冷却起算时刻应为切人时刻");
        Equal(100, holdPress.Value.DownMs, "DownMs 保留按下时刻");
    }

    /// <summary>写盘类用例用的示例配置：直接拿交付那份当模板（复制到临时目录后再改，不碰原件）。</summary>
    private static readonly string SampleJson = File.ReadAllText(ShippedConfigPath());

    /// <summary>带 overlay 段的版本：在交付配置后面补一个 overlay 对象（写盘用例要用）。</summary>
    private static readonly string SampleJsonWithOverlay = SampleJson;

    /// <summary>交付用的 characters.json（从测试的 bin 目录往上找仓库里的那份）。</summary>
    private static string ShippedConfigPath()
    {
        var fromBin = Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "SkillTimer", "characters.json"));

        return File.Exists(fromBin) ? fromBin : Path.Combine(AppContext.BaseDirectory, "characters.json");
    }

    /// <summary>建一个"3 号位站薇斯纳、段数判定开着"的引擎。</summary>
    private static TimingEngine StageEngine()
    {
        var config = Cfg();
        config.Characters["薇斯纳"] = new Dictionary<string, SkillEntry>
        {
            ["E"] = new SkillEntry { Tap = new SkillVariant { Cd = 18, Dur = 15 } },
        };
        config.Team[2] = "薇斯纳";
        config.BuildSlots();
        config.Settings.ChargeDetect = true;
        return new TimingEngine(config);
    }

    /// <summary>
    /// 喂一帧带段数签名的读数。签名编码：每个菱形槽 2 bit，0=无 1=青 2=黄 3=灰。
    /// <paramref name="lit"/> 真施放时图标会亮（中央/外环更大），只影响日志里的亮度字段。
    /// </summary>
    private static IReadOnlyList<IconEvent> Sig(TimingEngine engine, long nowMs, int sig, bool lit = false)
        => engine.NoteIcon(nowMs, new IconReading(IconPhase.Ready, IconHealth.Ok, 0, 100, nowMs)
        {
            ChargeSig = sig,
            HudWhite = 0.83,
            NumMean = lit ? 140 : 90,
        });

    /// <summary>对话/菜单/过场：整片 HUD 被收走，图标区读到什么都不是段数。</summary>
    private static IReadOnlyList<IconEvent> Hidden(TimingEngine engine, long nowMs)
        => engine.NoteIcon(nowMs, new IconReading(IconPhase.Unknown, IconHealth.HudHidden, 0, 0, nowMs));

    /// <summary>
    /// 巡风余威：按下时三颗本来就已经对上（上一轮还没结束），随后一直没变 —— 不算新施放。
    /// 不拦的话，站在残留的段数里随便按 E 都会起一条新 CD。
    /// </summary>
    private static void Stage_Already_Charged_At_Press_Is_Not_New_Cast()
    {
        var engine = StageEngine();
        engine.SetActiveSlot(3, 0);
        Sig(engine, 500, 0x35);
        Sig(engine, 530, 0x35);
        engine.Cast("E", PressKind.Tap, 1000);

        var events = new List<IconEvent>();
        for (long t = 1030; t <= 1900; t += 30)
        {
            events.AddRange(Sig(engine, t, 0x35));
        }

        Has(events, IconEventType.StageUnchanged, "按下时就已是三颗 ⇒ 不是新施放，不计 CD");
        Equal(0, engine.View(1900).Bars.Count, "不该冒出倒计时");
    }

    /// <summary>
    /// 真实日志 2026-10-18 08:26:35：`签名 05 → 05`（青菱从头到尾都是 2 颗）却判成"0 → 2 颗"起表。
    ///
    /// 病根是口径不一致：按下时取的是**已稳定确认**的 `_chargeCyan`（滞后一帧，还是 0），
    /// 而判据里的 `seen` 取的是**含候选帧**的值（已经是 2）——一个滞后的 0 加一个灵敏的 2，
    /// 就伪造出了"从无到有"。现在两边都用 `max(确认值, 候选值)`。
    /// </summary>
    private static void Stage_Press_Baseline_Uses_Candidate_Too()
    {
        var engine = StageEngine();
        engine.SetActiveSlot(3, 0);
        Sig(engine, 500, 0x00);
        Sig(engine, 530, 0x00);
        Sig(engine, 560, 0x05);   // 只喂一帧：图标上已经有 2 颗，但确认值还没跟上

        engine.Cast("E", PressKind.Tap, 600);   // 按下时图标本来就是 2 颗

        // 挂单现在只在「青菱真的够了」或「900ms 确认窗到期」时才结算，所以这里要喂过到期点
        var events = new List<IconEvent>();
        for (long t = 630; t <= 1500; t += 30)
        {
            events.AddRange(Sig(engine, t, 0x05));
        }

        Has(events, IconEventType.StageUnchanged, "按下时就是 2 颗（哪怕只是候选帧）⇒ 不是从无到有，不计 CD");
        Equal(0, engine.View(1500).Bars.Count, "这一按不该冒出倒计时");
    }

    /// <summary>
    /// 切走再切回来，段数基线必须作废（0.7.47）。
    /// 巡风状态在后台早变了（菱形可能已经清空），拿切走前的颗数当基线，
    /// 就会把"起飞 = 0 → 2 颗"判成"没变多" —— 那是漏报，比误报更难发现。
    /// 0.7.120 起，没基线时不再"按键即起表"，而是按「没看到菱形 = 没放」直接不计；
    /// 重新读到健康帧、学到新基线后才能正常判。
    /// </summary>
    private static void Stage_Baseline_Reset_After_Switching_Back()
    {
        var engine = StageEngine();
        engine.SetActiveSlot(3, 0);
        Sig(engine, 500, 0x35);   // 建基线：青 2 颗
        Sig(engine, 530, 0x35);

        engine.SetActiveSlot(1, 600);   // 切走
        engine.SetActiveSlot(3, 700);   // 切回来 —— 基线必须已经作废

        var early = engine.Cast("E", PressKind.Tap, 800);
        Equal(CastOutcome.ChargeUnseen, early.Outcome, "还没重新学到基线 ⇒ 没看到菱形，不计 CD");
        Equal(0, engine.View(800).Bars.Count, "旧基线不许复用，也不许凭空起表");

        // 重新学到 0x00 基线后，正常的 0x35 仍要能判成真施放。
        Sig(engine, 820, 0x00);
        Sig(engine, 850, 0x00);
        Equal(CastOutcome.AwaitingStage, engine.Cast("E", PressKind.Tap, 1000).Outcome, "有新基线 ⇒ 正常挂单等菱形");

        var events = Sig(engine, 1200, 0x35);
        Has(events, IconEventType.StageChanged, "新基线是 0x00 ⇒ 0x35 算真施放");
        True(engine.View(1200).Bars.Count > 0, "真施放要起表");
    }

    /// <summary>
    /// 用户 2026-10-18：「飞行中按 E 是落地，会恢复初始的 E 技能图标，没有顶部菱形」+「飞行 E 落地偶尔会出现 CD」。
    ///
    /// 落地在采样上表现为青菱**全部消失**（2 → 0），是"变少"不是"变多" ——
    /// 旧判据"颗数变了"会把它当成施放，这就是"落地偶尔冒出 CD"的来源。
    /// </summary>
    private static void Stage_Landing_Clears_Charges_Is_Not_A_Cast()
    {
        var engine = StageEngine();
        engine.SetActiveSlot(3, 0);
        Sig(engine, 500, 0x35);   // 青 2 颗：巡风里还剩两段
        Sig(engine, 530, 0x35);
        engine.Cast("E", PressKind.Tap, 1000);   // 飞行中按 E = 落地

        var events = new List<IconEvent>();
        for (long t = 1030; t <= 1900; t += 30)
        {
            events.AddRange(Sig(engine, t, t < 1300 ? 0x35 : 0x00));   // 菱形全部消失，回到初始图标
        }

        Has(events, IconEventType.StageUnchanged, "落地后菱形全消失（青 2 → 0 颗）⇒ 只少不多，不许起表");
        Equal(0, engine.View(1900).Bars.Count, "落地不计 CD");
    }

    /// <summary>
    /// 用户 2026-10-19：飞行落地后立刻和 NPC 对话，画面里根本没有技能图标，却起了一条 CD。
    /// 真机日志：05:25:48.173 按 E（AwaitingStage）→ 05:25:48.559 HUD 被对话收走（HudHidden）
    /// → 05:25:49.020 确认窗到期，旧逻辑把「读不到」当成「按键即起表」，凭空起 17.4/15 秒。
    /// 判据按用户定案：**没看到菱形就是没放** —— HUD 被收走时立刻结掉，不等、不兜底。
    /// </summary>
    private static void Stage_HudHidden_During_Dialog_Does_Not_Commit()
    {
        var engine = StageEngine();
        engine.SetActiveSlot(3, 0);
        Sig(engine, 500, 0x35);
        Sig(engine, 530, 0x35);
        engine.Cast("E", PressKind.Tap, 1000);   // 飞行中按 E = 落地，随后立刻开对话

        var events = new List<IconEvent>();
        for (long t = 1030; t <= 1900; t += 30)
        {
            events.AddRange(Hidden(engine, t));
        }

        Has(events, IconEventType.StageUnchanged, "HUD 被对话收走 ⇒ 立刻按「没看到菱形」结掉");
        Equal(0, engine.View(1900).Bars.Count, "不准凭空起表");

        // 对话结束、HUD 回来：挂单已经结掉，更不可能补一条 CD。
        for (long t = 1930; t <= 2800; t += 30)
        {
            events.AddRange(Sig(engine, t, 0x00));
        }

        Equal(0, engine.View(2800).Bars.Count, "整段对话前后都不冒 CD");
    }

    /// <summary>
    /// 按键瞬间采样就不可见：没基线，或采样已失效（Disabled / NoGameWindow / HudHidden…）。
    /// 按用户定案「没看到菱形就是没放」，这里必须直接不计 CD ——
    /// 旧逻辑会退回"按键即起表"，等于在采样坏掉时凭空起一条。
    /// </summary>
    private static void Stage_Unseen_At_Press_Does_Not_Start_Bars()
    {
        var engine = StageEngine();
        engine.SetActiveSlot(3, 0);

        var noBaseline = engine.Cast("E", PressKind.Tap, 1000);
        Equal(CastOutcome.ChargeUnseen, noBaseline.Outcome, "没有基线 ⇒ 没看到菱形，不计 CD");
        Equal(0, engine.View(1000).Bars.Count, "不许按键即起表");

        // 有基线，但按键那一瞬采样已经不可见。
        Sig(engine, 1100, 0x00);
        Sig(engine, 1130, 0x00);
        Hidden(engine, 1160);

        var noSight = engine.Cast("E", PressKind.Tap, 1200);
        Equal(CastOutcome.ChargeUnseen, noSight.Outcome, "采样不可见 ⇒ 没看到菱形，不计 CD");
        Equal(0, engine.View(1200).Bars.Count, "采样坏掉时也不许凭空起表");
    }

    private static void Stage_Repress_While_Cooling_Suppressed()
    {
        var engine = StageEngine();
        engine.SetActiveSlot(3, 0);
        Sig(engine, 500, 0x00);
        Sig(engine, 530, 0x00);

        engine.Cast("E", PressKind.Tap, 1000);
        Sig(engine, 1200, 0x35, lit: true);
        Sig(engine, 1230, 0x35, lit: true);

        var again = engine.Cast("E", PressKind.Tap, 2000);

        Equal(CastOutcome.SuppressedByCooldown, again.Outcome, "冷却期内再按（哪怕又换了一段）不重置");
        Equal(17.3, Remaining(engine, 2000, BarKind.Cooldown), "红条 18×1+0.3 从按下那一刻（1000ms）起算：2000ms 时已走 1 秒剩 17.3");
    }

    private static void Stage_Policy_Only_For_Listed_Characters()
    {
        var engine = StageEngine();
        engine.SetActiveSlot(1, 0);
        Sig(engine, 500, 0x00);
        Sig(engine, 530, 0x00);

        var press = engine.Cast("E", PressKind.Tap, 1000);

        Equal(CastOutcome.Started, press.Outcome, "沃雅妮莎不在段数策略表里，照常按键即起表");
        Equal(16 + CooldownWindup.Seconds, Remaining(engine, 1000, BarKind.Cooldown), "红条立刻起");
    }

    private static void Stage_Detect_Defaults_After_Dpi_Fix()
    {
        Equal(false, new Settings().ChargeDetect, "代码默认值该保持保守：判据只在策略表角色上生效，出厂不擅自开");
        True(File.ReadAllText(ShippedConfigPath()).Contains("\"chargeDetect\": true"),
            "交付配置里要开：进程已经声明 PerMonitorV2，采样是物理分辨率，之前关它的理由没了");

        var engine = StageEngine();
        engine.Config.Settings.ChargeDetect = false;
        engine.SetActiveSlot(3, 0);
        Sig(engine, 500, 0x00);
        Sig(engine, 530, 0x00);

        Equal(CastOutcome.Started, engine.Cast("E", PressKind.Tap, 1000).Outcome, "关掉时段数判定完全不参与，退回按键即起表");
        Equal(18 + CooldownWindup.Seconds, Remaining(engine, 1000, BarKind.Cooldown), "红条照常起");
    }

    private static void Stage_Policy_Table_Is_Explicit()
    {
        True(TimingEngine.IsChargeStage("薇斯纳"), "薇斯纳该在策略表里");
        True(!TimingEngine.IsChargeStage("沃雅妮莎"), "沃雅妮莎不该在策略表里");
        True(!TimingEngine.IsChargeStage("迪希雅"), "迪希雅不该在策略表里");

        var off = StageEngine();
        off.Config.Settings.ChargeDetect = false;
        off.SetActiveSlot(3, 0);
        Sig(off, 500, 0x00);
        Sig(off, 530, 0x00);

        Equal(CastOutcome.Started, off.Cast("E", PressKind.Tap, 1000).Outcome, "chargeDetect=false 时段数判定必须完全失效");
    }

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
        var dir = Path.Combine(Path.GetTempPath(), "skilltimer-miyoushe-" + Guid.NewGuid().ToString("N"));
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
        var dir = Path.Combine(Path.GetTempPath(), "skilltimer-last-" + Guid.NewGuid().ToString("N"));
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
        var dir = Path.Combine(Path.GetTempPath(), "skilltimer-holdinput-" + Guid.NewGuid().ToString("N"));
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
    {        var dir = Path.Combine(Path.GetTempPath(), "skilltimer-hotkeys-" + Guid.NewGuid().ToString("N"));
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

        var dir = Path.Combine(Path.GetTempPath(), "skilltimer-unknown-" + Guid.NewGuid().ToString("N"));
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
        var dir = Path.Combine(Path.GetTempPath(), "skilltimer-overlay-" + Guid.NewGuid().ToString("N"));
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
        var dir = Path.Combine(Path.GetTempPath(), "skilltimer-colors-" + Guid.NewGuid().ToString("N"));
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
        var exe = @"C:\Program Files\SkillTimer\SkillTimer.exe";
        var command = AutoStartCommand.For(exe);
        Equal($"\"{exe}\"", command, "Run 值要给路径加引号（路径里有空格）");
        Equal(exe, AutoStartCommand.ExtractPath(command), "从 Run 值里要能取回原路径");
        Equal(exe, AutoStartCommand.ExtractPath(exe), "没加引号的路径也要能取回");
        True(AutoStartCommand.Matches(command, exe), "指向当前 exe 的值算有效");
        True(AutoStartCommand.Matches(command, exe.ToUpperInvariant()), "路径比较忽略大小写");
        True(!AutoStartCommand.Matches(command, @"C:\Old\SkillTimer.exe"), "指向旧位置的值必须判为不匹配（要刷新）");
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

        var dir = Path.Combine(Path.GetTempPath(), "skilltimer-retired-" + Guid.NewGuid().ToString("N"));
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

        Equal(30.7, CooldownWindup.For(tap, PressKind.Tap, 0.95) ?? -1, "32 × 0.95 + 0.3 = 30.7（芭芭拉双风点按）");
        Equal(30.4, CooldownWindup.For(hold, PressKind.Hold, 0.95) ?? -1, "长按吃共鸣缩、不吃前摇");
        Equal(32.3, CooldownWindup.For(tap, PressKind.Tap, 1.0) ?? -1, "没触发共鸣时就是表值 + 前摇");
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
        Equal("奇偶", string.Join(",", unknown), "元素查不到的角色只有这一份名单（新增了就要么补数据、要么写清理由）");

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
        var dir = Path.Combine(Path.GetTempPath(), "skilltimer-split-" + Guid.NewGuid().ToString("N"));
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
        var dir = Path.Combine(Path.GetTempPath(), "skilltimer-datalogs-" + Guid.NewGuid().ToString("N"));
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
            var newItems = new List<BwikiUpdater.ItemCandidate> { new("冰魄虫", "生物图鉴·其他") };
            var scan = new BwikiUpdater.ScanResult(true, newChars, newElems, newItems, 1, 1, 0, false, null, null);
            var applied = new BwikiUpdater.ApplyResult(true, 1, 1, null);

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

    private static void AppUpdateChecker_Version_Comparison()
    {
        Equal("0.7.301", AppUpdateChecker.NormalizeVersionText("v0.7.301"), "应去掉前导 v");
        Equal("0.7.301", AppUpdateChecker.NormalizeVersionText("v0.7.301+abc123"), "应去掉构建元数据后缀");
        True(AppUpdateChecker.IsNewer("v0.7.302", "0.7.301"), "0.7.302 应判定为新于 0.7.301");
        True(!AppUpdateChecker.IsNewer("v0.7.301", "0.7.301"), "相同版本不应提示更新");
        True(!AppUpdateChecker.IsNewer("v0.7.300", "0.7.301"), "旧版本不应提示更新");
        True(AppUpdateChecker.IsNewer("v0.8.0", "0.7.301"), "次版本升级应判定为更新");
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

        var stokenDir = Path.Combine(Path.GetTempPath(), "skilltimer-stoken-" + Guid.NewGuid().ToString("N"));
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
        var dir = Path.Combine(Path.GetTempPath(), "skilltimer-newsettings-" + Guid.NewGuid().ToString("N"));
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

}
