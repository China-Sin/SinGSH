using System.Text;
using System.Text.Json.Nodes;
using SkillTimer.Core;

namespace SkillTimer.Tests;

internal static partial class Program
{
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

}
