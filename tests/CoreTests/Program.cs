using System.Text;
using System.Text.Json.Nodes;
using SinGSH.Core;

namespace SinGSH.Tests;

internal static partial class Program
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
        Case("生物白名单：官方观测枢可捕获生物 + 蝴蝶/萤火虫/晶蝶，不含拾取/采集", AutoPick_Wildlife_Defaults);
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
        Case("实时便笺提醒：体力>150 / 宝钱>1500 阈值与 30 分钟冷却", Miyoushe_DailyNote_Alert_Thresholds_And_Cooldown);
        Case("数据自动更新开关与 24h 周期/更新日志持久化", DataUpdateHistory_Due_Record_And_AutoUpdateSwitch);
        Case("官方观测枢解析：角色名规范化、标签过滤、动物去后缀与圣遗物单件提取", ObcWikiUpdater_Parsing_Rules);
        Case("快捷键仅前台开关、满树脂提醒开关与分离存储备份", NewSettings_Writers_And_SplitBackup);
        Case("软件版本更新检测：版本号归一化与新旧比对", AppUpdateChecker_Version_Comparison);
        Case("21:9 / 16:10 视口自适应映射与抓屏模式写盘", UiViewport_And_CaptureMode_Tests);
        Case("CD 显示与 1~4 数字带纵向同轴（1~4 人队自动居中 + 合并写盘）", PartyColumnLayout_Aligns_With_PartyScanRegion_For_1To4_Party);
        Case("全量回归：拾取参数不覆盖队伍框 / 备注可清空 / 队伍一致标记 IsUnchanged", Audit_Regression_Tests);
        Case("一键在线更新：zip 资产匹配、用户数据保护与解压校验", AppUpdateInstaller_Package_And_Protection_Tests);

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
        Case("部分队伍识别：只生效已识别角色 + 30 分钟未识别提醒与开关持久化", PartialTeam_Recognition_And_Reminder);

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

}
