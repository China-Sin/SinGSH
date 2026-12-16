using System.Globalization;
using System.Text.Json.Serialization;

namespace SinGSH.Core;

/// <summary>角色名的别名与显示名。旅行者按元素分列，配置里写「水主」也能认。</summary>
public static class CharacterNames
{
    private static readonly Dictionary<string, string> Aliases = new()
    {
        ["风主"] = "旅行者/风",
        ["岩主"] = "旅行者/岩",
        ["雷主"] = "旅行者/雷",
        ["草主"] = "旅行者/草",
        ["水主"] = "旅行者/水",
        ["火主"] = "旅行者/火",
        ["冰主"] = "旅行者/冰",
    };

    /// <summary>主角可选元素。选择窗、配置写入、识别回填都用这一份，别各写一遍再漂移。</summary>
    public static readonly string[] TravelerElements = ["风", "岩", "雷", "草", "水", "火", "冰"];

    public static bool IsTravelerElement(string element) => Array.IndexOf(TravelerElements, element.Trim()) >= 0;

    public static string Resolve(string name)
    {
        var trimmed = name.Trim();
        return Aliases.TryGetValue(trimmed, out var hit) ? hit : trimmed;
    }

    /// <summary>画面上的短名：旅行者/水 → 水主。</summary>
    public static string Display(string name)
    {
        var slash = name.IndexOf('/');
        return slash > 0 && name.StartsWith("旅行者") ? name[(slash + 1)..] + "主" : name;
    }

    /// <summary>
    /// 按**拼音**比名字。汉字码点序（StringComparer.Ordinal）排出来对人来说等于随机 ——
    /// 「安柏」会掉到一百多名之后，用户按自己知道的顺序根本找不到。
    /// .NET 8 的中文比较走 ICU，zh-CN 的默认序就是拼音序；拿不到该区域时退回码点序，至少不抛。
    /// </summary>
    public static IComparer<string> Pinyin { get; } = CreatePinyinComparer();

    private static IComparer<string> CreatePinyinComparer()
    {
        try
        {
            return StringComparer.Create(new CultureInfo("zh-CN"), false);
        }
        catch (Exception)
        {
            return StringComparer.Ordinal;
        }
    }

    /// <summary>按拼音排序并去重（下拉列表用的就是这个，别再用 Ordinal）。</summary>
    public static List<string> SortedByPinyin(IEnumerable<string> names)
        => names.Where(n => n.Trim().Length > 0).Distinct(StringComparer.Ordinal).OrderBy(n => n, Pinyin).ToList();
}

public sealed class SkillVariant
{
    /// <summary>冷却秒数。null = 无数据或该技能没有冷却，不画红条。</summary>
    public double? Cd { get; set; }

    /// <summary>持续时间秒数。null = 无持续时间，不画蓝条。</summary>
    public double? Dur { get; set; }

    /// <summary>
    /// 蓝条从哪一刻起算。<c>"release"</c>（默认）= 松手那刻，护盾/领域这类"松手才生成"的状态用它；
    /// <c>"press"</c> = 从按下起算，按住期间就能看到蓝条在走。
    ///
    /// **只有用户实测确认「长按期间就是持续输出、点按直接进 CD」的角色才标 press**（目前只有水主）。
    /// 不按 BWIKI 标签里出现「长按持续时间」就自动推广 —— 琳妮特那条「长按最大持续时间 2.5 秒」
    /// 语义是不是同一回事没验证过，猜错就会给别的角色挂上假蓝条。名单在 build-characters.mjs 的
    /// HOLD_OUTPUT_CHARACTERS。
    /// </summary>
    public string DurFrom { get; set; } = "release";

    public string? Source { get; set; }
    public string? Note { get; set; }

    [JsonIgnore]
    public bool HasAny => Cd.HasValue || Dur.HasValue;
}

public sealed class SkillEntry
{
    public SkillVariant? Tap { get; set; }
    public SkillVariant? Hold { get; set; }

    /// <summary>
    /// BWIKI 那一页**根本没有长按这一档**（整页属性行里没出现过「长按」字样）。
    /// 和「有长按档但没给独立数值」（<see cref="Hold"/> 为 null 但本项为 false）不是一回事：
    /// 前者是"这角色没有长按功能"，后者是"长按沿用点按值"。编辑窗要分开说，否则用户会以为数据丢了。
    /// 老配置里没这个键 = false，行为与之前一致。
    /// </summary>
    public bool NoHold { get; set; }

    /// <summary>长按没有单独数据时退回点按值（原神多数点/长按共用冷却）。</summary>
    public SkillVariant? Resolve(PressKind kind)
        => kind == PressKind.Hold ? (Hold ?? Tap) : (Tap ?? Hold);
}

/// <summary>
/// 点按 E 的**前摇**（用户 2026-10-17 提的规矩）：按下之后游戏还要一小段时间才真正开始走冷却，
/// 所以红条必须比表值多算这一段 —— 丽莎点按 E 表值 1 秒，只按 1 秒计就会比游戏早归零，
/// 看着像"CD 已经转完、实际还不能放"。
///
/// 数值定在 **0.3 秒**：我先按 0.5 做的，用户实测后说「0.5 对有些角色太久了」⇒ 收到 0.3。
/// 这一条是全局常量，不写进数值表、也不给单独角色开洞（要开洞得先有实测依据）。
///
/// 三条边界，都是"少加"比"多加"容易，所以逐条写死：
/// ① **只加在按键起表这一条路上**。图标自己进了冷却（钩子没收到按键）和段数起表，那一刻游戏 CD
///    已经在走了，再补就变成凭空多等；
/// ② **不加在实测值上**。实测是从按键量到图标就绪，本来就含着这段前摇，再加就是双算；
/// ③ **加在覆盖层之后**（这里读的是套完 overrides 的 <see cref="SkillVariant.Cd"/>）。
///    你在「修改角色技能时间…」里填的是游戏数值，不该把这段前摇吃掉。
/// </summary>
public static class CooldownWindup
{
    public const double Seconds = 0.2;

    /// <summary>
    /// 这一档红条该走多少秒：**先按共鸣缩（双风 0.95），点按再加前摇**。
    /// 顺序不能反 —— 反了就把用户要的那 0.3 秒偷偷削成 0.285 秒。
    /// 共鸣对点按和长按都生效（它缩的是元素战技冷却本身），前摇只给点按。
    ///
    /// <paramref name="windup"/> 给 **Q 传 false**：那 0.3 秒是按"点按 E"实测出来的，
    /// 元素爆发是动画演出、前摇明显不一样，没实测过就不照搬（用户 2026-10-17：「Q 先不加，不知道有没有延迟，测出来再说」）。
    /// </summary>
    public static double? For(SkillVariant? variant, PressKind kind, double resonanceFactor = 1.0, bool windup = true)
    {
        var raw = variant?.Cd;

        if (raw is null || raw <= 0)
        {
            return raw;
        }

        var scaled = raw.Value * resonanceFactor;
        return kind == PressKind.Tap && windup ? scaled + Seconds : scaled;
    }
}

/// <summary>
/// 用户手改的一档数值。**单独一层，不写进 characters 段** —— 那张表是 BWIKI 生成的，
/// 每次重新生成都会整段覆盖，手改混在里面就会被冲掉；分成两层之后，
/// 「恢复初始数据」= 清空覆盖层，永远不可能弄坏数值表。
/// 值一律写成字符串（"25"、"1.2"、"无"），是为了让"没有这一条"和"明确不要这一条"能区分开。
/// </summary>
public sealed class SkillOverride
{
    public string? Cd { get; set; }
    public string? Dur { get; set; }

    /// <summary>"press" = 按住就开始走蓝条；"release" = 松手才起。留空表示不覆盖。</summary>
    public string? DurFrom { get; set; }

    /// <summary>
    /// 设成「无」之前最后显示的数字（只在编辑窗里用来把原值放回框里，引擎不读）。
    /// 没有它的话，保存「无」再打开只能退回 BWIKI 原值，用户自己改过的 11 就丢了。
    /// </summary>
    public string? CdLast { get; set; }
    public string? DurLast { get; set; }

    public string? Note { get; set; }
}

/// <summary>覆盖层取值的解析结果。</summary>
public readonly record struct OverrideValue(bool Valid, bool Present, double? Seconds);

public static class OverrideValues
{
    /// <summary>写成这个值 = 明确「不画这条」（留空则是「不覆盖」，两者语义不同）。</summary>
    public const string None = "无";

    public static string Format(double? seconds) => seconds.HasValue
        ? seconds.Value.ToString("0.##", CultureInfo.InvariantCulture)
        : None;

    /// <summary>
    /// 输入框里该显示什么：这一栏覆盖过就显示覆盖值；**没覆盖的那一栏回落到 BWIKI 原值**，不许留空 ——
    /// 0.7.20 用户只填了 dur=8，回来发现 cd 那格空了，以为保存把数据弄丢了。
    /// BWIKI 本来就没这项也**不空着**，显示「无」（= 这条不画），这样"框里空着"就只剩一种含义：你还没填 ⇒ 不许保存。
    /// </summary>
    public static string BoxText(string? overridden, double? effective)
        => string.IsNullOrWhiteSpace(overridden) ? Format(effective) : Normalize(overridden);

    /// <summary>
    /// 把中文输入法容易打出来的全角数字、全角小数点、全角/半角空格统一成 ASCII。
    /// 全角「１２」拿去 <c>double.TryParse</c> 会直接失败，用户看到的是"我明明填了数却报我乱填"。
    /// </summary>
    public static string Normalize(string? text)
    {
        var raw = (text ?? "").Trim();

        if (raw.Length == 0)
        {
            return "";
        }

        var chars = new List<char>(raw.Length);

        foreach (var c in raw)
        {
            var mapped = c switch
            {
                >= '０' and <= '９' => (char)('0' + (c - '０')),
                '．' or '。' or '･' => '.',
                '　' => ' ',
                _ => c,
            };

            if (mapped != ' ')
            {
                chars.Add(mapped);
            }
        }

        return new string(chars.ToArray());
    }

    public static OverrideValue Parse(string? text)
    {
        var t = Normalize(text);

        if (t.Length == 0)
        {
            return new OverrideValue(true, false, null);
        }

        if (t is None or "-" or "不画")
        {
            return new OverrideValue(true, true, null);
        }

        if (!double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out var v)
            || !double.IsFinite(v) || v < 0)
        {
            return new OverrideValue(false, false, null);
        }

        return new OverrideValue(true, true, v);
    }

    /// <summary>输入框只该收数字和一个小数点，别让"1.2.3"或负数走到解析这一步才报错。先归一化，全角数字算合法。</summary>
    public static bool LooksNumeric(string? text)
    {
        var t = Normalize(text);
        var dots = 0;

        return t.Length > 0 && t.All(c =>
        {
            if (c == '.') { return ++dots <= 1; }
            return c >= '0' && c <= '9';
        });
    }
}

public sealed class SlotConfig
{
    public int Slot { get; set; }
    public string Character { get; set; } = "";
    public Dictionary<string, SkillEntry> Skills { get; set; } = new();

    public SkillEntry? Find(string skillKey)
        => Skills.TryGetValue(skillKey.ToUpperInvariant(), out var e) ? e : null;
}

public sealed class OverlayConfig
{
    /// <summary>party=贴着右侧队伍栏每行一条；stack=左上角堆叠面板。</summary>
    public string Anchor { get; set; } = "party";

    /// <summary>numbers=上下两个描边数字（上红冷却/下蓝持续，不画条）；bars=实心进度条。</summary>
    public string Style { get; set; } = "numbers";

    /// <summary>数字字号，以 1080p 为基准，随画面高度等比放大。</summary>
    public double NumberSize { get; set; } = 26;

    /// <summary>游戏窗口不在前台时自动隐藏遮罩（否则会盖在你别的程序上）。</summary>
    public bool HideWhenGameUnfocused { get; set; } = true;

    /// <summary>单条高度（1080p 基准 DIP），会随画面高度等比放大。仅 bars 用。</summary>
    public double BarHeight { get; set; } = 14;

    public double Gap { get; set; } = 4;

    /// <summary>stack 模式用：条长、文字行高、面板左上角。</summary>
    public double BarWidth { get; set; } = 220;

    public double LabelHeight { get; set; } = 18;
    public int OffsetX { get; set; } = 36;
    public int OffsetY { get; set; } = 220;

    /// <summary>在分辨率自适应之上再手动乘一档。</summary>
    public double Scale { get; set; } = 1.0;

    /// <summary>party 模式用：相对画面宽高的比例。基准取自 16:9 画面右侧队伍栏实测——
    /// 2026-10-19 用户在「显示设置…」里拖定并要求定为出厂默认：
    /// 行心 0.253、右边界 0.8163（比几何极值 0.236/0.83 略低略左，是用户肉眼看着舒服的位置）。</summary>
    public double FirstRowRatio { get; set; } = 0.253;    // 用户定稿（2026-10-19），旧实测值 0.236

    public double RowStepRatio { get; set; } = 0.0844;    // 实测行距 182.3px（旧值 0.0865 会让第 4 行偏 14px）
    public double RightEdgeRatio { get; set; } = 0.8163;  // 用户定稿（2026-10-19），旧实测值 0.83
    public double WidthRatio { get; set; } = 0.09;

    /// <summary>E/Q 的 CD 与 DUR 四组颜色（数字与 bar 填充共用）。</summary>
    public OverlayColors Colors { get; set; } = new();

    public bool IsParty => !string.Equals(Anchor, "stack", System.StringComparison.OrdinalIgnoreCase);
}

public sealed class Settings
{
    public int SkillKey { get; set; } = 0x45;

    /// <summary>
    /// 元素爆发（Q）的按键。默认 Q = 原神出厂键。
    /// 0.7.40 起它才真正被监听：以前只跟 E，Q 的数据留在表里不显示；现在每个角色自己决定跟哪个，
    /// **跟 Q 的号位只听这一颗键、按 E 不再起表**（用户 2026-10-17：「默认监听E，只有在修改页面改成Q之后才监听且只监听Q」）。
    /// </summary>
    public int BurstKey { get; set; } = 0x51;

    public List<int> SwitchKeys { get; set; } = new() { 0x31, 0x32, 0x33, 0x34 };
    public int InitialSlot { get; set; } = 1;

    /// <summary>
    /// 本程序自己的热键：动作 id → 虚拟键码，**0 = 明确不设**。
    /// 出厂只给两个（识别队伍 F11 / 退出 F12），其余留空；
    /// 老配置里没这一段 ⇒ 解析出来是空字典，取值时按动作回落到出厂键（见 <see cref="Hotkeys.VkOf"/>）。
    /// 在托盘「快捷键设置…」里改，不用手写 JSON。
    /// </summary>
    public Dictionary<string, int> Hotkeys { get; set; } = new();

    /// <summary>按住超过这个时长算长按（毫秒）。原神长按阈值需真机校准，见使用说明。</summary>
    public int HoldThresholdMs { get; set; } = 250;

    /// <summary>同一技能在此间隔内的重复按键不重置倒计时（对应 issue #3282 的防抖需求）。</summary>
    public int RearmGuardMs { get; set; } = 350;

    // 这里原来有个 pauseOnFocusLoss（切出游戏自动停表）。用户 2026-10-17 明确说「切换窗口的时候倒计时依然继续，
    // 不考虑暂停」⇒ 连同引擎里的 Pause/Resume/EffectiveNow 一起删净，不留没人调用的暂停状态。
    // 老配置里残留的 "pauseOnFocusLoss" 键会被 JSON 解析忽略，不用清文件。

    /// <summary>前台不是游戏窗口时忽略按键，避免在浏览器里打字也触发倒计时。</summary>
    public bool RequireGameForeground { get; set; } = true;

    /// <summary>
    /// 除「打开时序助手」始终全局生效外，其余快捷键是否仅在原神处于前台时触发（默认开启，防聊天/办公打字误触）。
    /// </summary>
    public bool HotkeysOnlyInGame { get; set; } = true;

    /// <summary>米游社实时便笺：原粹树脂接近上限（≥180）时是否弹出提醒（默认开启）。</summary>
    public bool ResinNotifyEnabled { get; set; } = true;

    /// <summary>米游社实时便笺自动刷新间隔（分钟），0 = 关闭自动刷新，默认 30 分钟。</summary>
    public int DailyNoteRefreshMinutes { get; set; } = 30;

    /// <summary>实时便笺自动刷新可选档位（分钟）。0 表示关闭。</summary>
    public static readonly int[] DailyNoteRefreshChoices = [0, 15, 30, 60, 120];

    /// <summary>抓屏后端模式：bitblt（默认 GDI 兼容）或 wgc（Windows.Graphics.Capture 硬件抓帧，异常自动回退 bitblt）。</summary>
    public string CaptureMode { get; set; } = "bitblt";

    public static string NormalizeCaptureMode(string? raw)
        => string.Equals(raw?.Trim(), "wgc", StringComparison.OrdinalIgnoreCase) ? "wgc" : "bitblt";

    /// <summary>设置界面主题模式：dark（默认深色）或 light（白色/浅色模式）；游戏内 CD 浮窗不受影响。</summary>
    public string UiTheme { get; set; } = "dark";

    public static string NormalizeUiTheme(string? raw)
        => string.Equals(raw?.Trim(), "light", StringComparison.OrdinalIgnoreCase) ? "light" : "dark";

    /// <summary>长按是否在松手瞬间算施放（原神长按多为松手施放，需真机校准）。</summary>
    public bool HoldStartsOnRelease { get; set; } = true;

    /// <summary>
    /// 长按有独立动作（瞄准/蓄力/切形态）的角色名单：按住 E 要等松手再起红条。
    /// **null = 还没写过**，使用 <see cref="HoldInput.Characters"/> 的出厂名单；**空数组 = 用户明确清空**。
    /// 数值覆盖窗里的「按下触发 CD」复选框会改这里（取消勾选 = 加进名单）。
    /// </summary>
    public List<string>? HoldInputCharacters { get; set; }

    public List<string> GameProcesses { get; set; } = new()
    {
        "YuanShen",
        "GenshinImpact",
        "Genshin Impact Cloud Game",
        "YuanShenCloud",
    };

    /// <summary>
    /// 读 E 图标做校准。**默认关闭** —— 2026-10-15 真机证伪：
    /// 「数图标中央纯白像素占比」不是普适判据。旅行者（暗背景）就绪 0.000 / 冷却 0.133 看着很干净，
    /// 但沃雅妮莎就绪 0.388 / 冷却 0.181 方向直接反了（她就绪态那个白色徽记本身就是一大块白，
    /// 穿过中央带的白像素比冷却数字还多），进度环也分不开（185.8 vs 202.3）。
    /// 图标半透明 + 徽记美术因角色而异 ⇒ 任何亮度/占比阈值都会在某些角色上失效。
    /// 真要做稳只能上字形级识别（切出数字、按 0-9 模板匹配），那是另一个功能。
    /// 打开它只对「图标是深色底、冷却时才出现白数字」的角色有效，且撤销已限定为亲眼见过数字的角色。
    /// </summary>
    public bool IconCalibration { get; set; } = false;

    /// <summary>图标采样间隔（毫秒）。原神 60fps 一帧 16.7ms，30ms 足够抓到相位跳变。</summary>
    public int IconSampleIntervalMs { get; set; } = 30;

    /// <summary>
    /// 按键后多久之内图标必须出现冷却数字，否则判定「这一按没放出来」并撤掉红条。
    /// 只有已经被亲眼证明「这个角色的图标会显示数字」的角色才会走这条撤销，
    /// 充能/段数型（薇斯纳那类整场只有菱形、没有数字）永远不撤 —— 见 TimingEngine._numberProven。
    /// </summary>
    public int IconConfirmWindowMs { get; set; } = 900;

    /// <summary>切人后静默多久再采信图标读数：图标会淡入淡出，且新号位的相位跟这次按键无关。</summary>
    public int IconSwitchHoldMs { get; set; } = 450;

    /// <summary>连续几帧读数一致才认这次相位变化，防单帧噪声。</summary>
    public int IconSettleSamples { get; set; } = 2;

    /// <summary>图标中央纯白像素占比超过这个值就算「数字在显示」= 冷却中。实测就绪 0.000 / 冷却 0.140。</summary>
    public double IconNumWhiteRatio { get; set; } = 0.02;

    /// <summary>实测 CD 与表值差多少秒才改用实测值。</summary>
    public double IconCdTolerance { get; set; } = 0.4;

    /// <summary>把实测到的真实冷却写回内存里的数值表（不落盘），修掉 BWIKI 点按/长按取错档的问题。</summary>
    public bool IconAutoTune { get; set; } = true;

    /// <summary>
    /// 段数菱形判定：只对内置策略表里的充能/段数角色（薇斯纳）生效，
    /// 用来把「起飞 / 落地」那几下 E 按键排除掉。判据是色相不是亮度，且与 iconCalibration 彼此独立。
    ///
    /// 默认关，但 2026-10-16 起因变了：之前必须关是因为进程 DPI-UNAWARE，抓屏被整机降采样，
    /// 菱形中心只剩 5x5 且颜色被插值洗平，「青」一次都没判出来（现已在启动时申请 PerMonitorV2，
    /// 采样按物理分辨率拿）。现在留关的理由只剩一个：物理分辨率下的判据还没在真机跑过一轮，
    /// 所以出厂配置默认开给用户试、代码默认值保守 —— 关掉时行为退回「按键即起表」，不会更糟。
    /// </summary>
    public bool ChargeDetect { get; set; } = false;

    /// <summary>按下 E 之后，允许段数签名在多长时间内发生变化；超时仍不变就判定这一按是位移，不计 CD。</summary>
    public int IconChargeConfirmMs { get; set; } = 900;

    /// <summary>
    /// 按 F 时若固定位置上是弹窗的黄色确认圈，就自动点一下（商店购买、烹饪等只能鼠标点的确认框）。
    /// 默认关；托盘「更多」里开。只截固定点周围 64×64，金环/暗心/暗底三条都过才点，
    /// 开放世界捡材料时按 F 不会触发。
    /// </summary>
    public bool FClickConfirm { get; set; } = false;

    /// <summary>
    /// 按 F 后检查/点击的确认坐标。null = 用内置 5 个；开发者模式保存后写整份列表（空数组=全删）。
    /// </summary>
    public List<FClickAnchor>? FClickAnchors { get; set; }

    /// <summary>
    /// 屏幕下方的 1.5 秒提示（队伍识别、功能开关、重置计数）是否显示。默认开；
    /// 托盘「更多」里可关。关掉只影响画面提示，日志照写。
    /// </summary>
    public bool ShowToast { get; set; } = true;

    /// <summary>自动拾取总开关（默认关）。启用后按白名单识别交互提示文字，命中才按 F。</summary>
    public bool AutoPick { get; set; } = false;

    /// <summary>
    /// 测试模式：只把 OCR 到的提示写日志，不真的按 F。
    /// 2026-10-20 起**出厂关**、托盘不再给入口（成品直接能用）；排查问题时手改 JSON 置 true 即可。
    /// </summary>
    public bool AutoPickTestOnly { get; set; } = false;

    /// <summary>
    /// 快链连捡（默认关）：顶行验证成功后的一小段时间内，只看键帽就继续按 F，不再逐件 OCR。
    /// 速度接近“按住 F 连捡”，代价是这一小段时间里若顶行换成不在名单里的东西，也会被按走。
    /// </summary>
    public bool AutoPickFastChain { get; set; } = false;

    /// <summary>
    /// 普通模式两次按 F 的最小间隔（ms）。默认 35（2026-11-24 用户把开发者页 14 项实测参数定为默认）。
    /// </summary>
    public int AutoPickPressCooldownMs { get; set; } = 35;

    /// <summary>
    /// 同一件物品名的额外保护（ms）。默认 70；低于 F 间隔时以 F 间隔为准。
    /// </summary>
    public int AutoPickSameNameGuardMs { get; set; } = 70;

    /// <summary>同名物品按完后，Y 减少仍视为回弹的时间窗（ms）。默认 120。</summary>
    public int AutoPickYDecreaseGuardMs { get; set; } = 120;

    /// <summary>按 F 后这段时间内先不跑 PP-OCR，避免读到刚按掉的旧提示（ms）。默认 30。</summary>
    public int AutoPickPpSuppressAfterPressMs { get; set; } = 30;

    /// <summary>没有提示时的轮询间隔（ms）。默认 10；调小更跟手，调大更省 CPU。</summary>
    public int AutoPickIdleIntervalMs { get; set; } = 10;

    /// <summary>看到提示但还没命中时的轮询间隔（ms）。默认 1。</summary>
    public int AutoPickActiveIntervalMs { get; set; } = 1;

    /// <summary>快速连捡窗口内的轮询间隔（ms）。默认 5。</summary>
    public int AutoPickFastPollIntervalMs { get; set; } = 5;

    /// <summary>每次注入 F 的按住时长（ms）。默认 18。</summary>
    public int AutoPickFHoldMs { get; set; } = 18;

    /// <summary>键帽刚消失后仍按“活跃”节奏扫描的宽限（ms）。默认 81。</summary>
    public int AutoPickKeycapLostActiveMs { get; set; } = 81;

    /// <summary>同名同位置停留多久后兜底重按（ms）。默认 200。</summary>
    public int AutoPickSamePosRetryMs { get; set; } = 200;

    /// <summary>判定同名物品“下一件”的 Y 位移阈值（px，4K）。默认 33。</summary>
    public int AutoPickKeycapMoveThresholdPx { get; set; } = 33;

    /// <summary>快速连捡：松开 F 后到下一次按下 F 的间隔（ms）。默认 17。</summary>
    public int AutoPickFastIntervalMs { get; set; } = 17;

    /// <summary>快速连捡：单次按下 F 的保持时长（ms）。默认 17（跨越 60fps 一帧 16.7ms）。</summary>
    public int AutoPickFastHoldMs { get; set; } = 17;

    /// <summary>快速连捡：识别到白名单物品后连按 F 的总次数（含首次）。默认 10。</summary>
    public int AutoPickFastCount { get; set; } = 10;

    /// <summary>右侧队伍栏 4 个角色名字的 OCR 识别区域（开发者模式「队伍识别」可调）。</summary>
    public PartyScanRegion PartyScan { get; set; } = new();

    /// <summary>自动拾取交互提示识别总区（开发者模式「自动拾取参数」可调位置与大小）。</summary>
    public AutoPickScanRegion AutoPickRegion { get; set; } = new();

    /// <summary>
    /// F 模板最低匹配分（0~1）。默认 0.65；托盘「自动拾取」→「F 识别度」可调。
    /// 越高越严格、越难识别；越低越容易识别，也越容易误匹配。
    /// </summary>
    public double AutoPickFMatchThreshold { get; set; } = 0.65;

    /// <summary>
    /// 自动拾取白名单：OCR 文本包含其中任意一项才按 F。
    /// 出厂值是 BWIKI 全量「野外采集 / 怪物掉落 / 宝箱」清单（<see cref="AutoPickDefaults"/>），
    /// 外加「拾取」「采集」两个动作词；「开启」（宝箱）、「对话」（NPC）不在名单里。
    /// 用户清空后**不会**回退成"全都认"—— 白名单为空就什么都不按（安全优先）。
    /// </summary>
    public List<string> AutoPickWhitelist { get; set; } = AutoPickDefaults.Names.ToList();

    /// <summary>
    /// 用户手动添加的白名单项。内置名单只读，手动项单独存，
    /// 以后内置扩容不会覆盖这里，用户删除内置项也不会被这里救回来。
    /// </summary>
    public List<string> AutoPickManualWhitelist { get; set; } = new();

    /// <summary>
    /// 自动拾取黑名单：OCR 文本命中任意一项就不按 F（优先于白名单）。
    /// 默认空；给「某个物品/场景不该按」留的紧急刹车。
    /// </summary>
    public List<string> AutoPickBlacklist { get; set; } = new();

    // 原来这里有个 AutoScanTeam（启动自动读一次队伍栏）。用户 2026-10-17 说「不要定时读」
    // 「只通过点击或者快捷键重新识别队伍」⇒ 整条删掉，识别只由托盘那一项和 F11 触发。
    // 老配置里残留的 "autoScanTeam" 键会被 JSON 反序列化直接忽略，不用清文件。

    /// <summary>
    /// 一次读不准时最多再读几次。真机日志里见过换人动画那几帧把「沃雅妮莎」读成「邓 牮 妮 莎」、
    /// 把「琳妮特」读成「、 妮 特」—— 四行全匹到才改的规则不能放宽，但可以多给几次机会。
    /// </summary>
    public int TeamScanAttempts { get; set; } = 3;

    /// <summary>两次重读之间等多少毫秒，给游戏把队伍栏画稳的时间。</summary>
    public int TeamScanRetryMs { get; set; } = 400;

    /// <summary>
    /// 每隔多少秒自动看一次队伍栏（**只是"看"，不一定真跑 OCR**）。
    /// 0 = 关掉自动检查，只由托盘「自动识别队伍」和 F11 触发。
    /// 可选 1 / 5 / 10 / 30 / 60，默认 5。
    ///
    /// 2026-10-18 用户要恢复"换队伍自动识别"（当初因为性能顾虑砍掉的是**启动时读一次**的
    /// AutoScanTeam，跟这个不是一回事）。为了避免砍掉时的那个性能问题，这里配了像素预检：
    /// 到点了先比对队伍栏条带的像素，没变就直接回去，只有真的变了才做 OCR。
    /// ⇒ 这一项控制的是"多久检查一次"，不是"多久 OCR 一次"。
    /// </summary>
    public int TeamScanIntervalSec { get; set; } = 5;

    /// <summary>托盘菜单里给的档位。0 表示关闭。</summary>
    public static readonly int[] TeamScanIntervalChoices = [0, 1, 5, 10, 30, 60];

    /// <summary>队伍识别不到角色时，是否在游戏画面下方定期提醒（每 30 分钟一次，默认开启）。</summary>
    public bool UnresolvedTeamRemind { get; set; } = true;

    /// <summary>
    /// 主角在队伍栏里显示的名字。**这是玩家自己起的**（实测有人叫「失序」），所以它不在 127 人数值表里，
    /// 封闭集合匹配对主角永远不可能成立 —— 填一次之后那一行才认得出来。留空 = 没设置。
    /// </summary>
    public string TravelerName { get; set; } = "";

    /// <summary>主角当前用的元素：风 / 岩 / 雷 / 草 / 水 / 火 / 冰。取数值时换算成「水主」这类别名。</summary>
    public string TravelerElement { get; set; } = "";

    /// <summary>是否开启角色与物品数据每 24 小时后台自动检查并默认导入（默认开启）。</summary>
    public bool AutoUpdateData { get; set; } = true;

    /// <summary>
    /// 用户自建角色 / BWIKI 表里还没有的新角色 → 元素。双风共鸣要数他们，
    /// 静态 CharacterElements 表只有已知角色，新角色必须从这里补。
    /// </summary>
    public Dictionary<string, string> CustomCharacterElements { get; set; } = new();

    /// <summary>
    /// 该写进 team 的名字：配了元素才是「水主」；只填名字没选元素 ⇒ 空串。
    /// 宁可让那个号位提示「无数据」（响亮失败），也不替用户猜一个元素。
    /// </summary>
    public string TravelerTeamKey => TravelerElement.Trim().Length == 0 ? "" : TravelerElement.Trim() + "主";
}

public sealed class RootConfig
{
    /// <summary>当前配置结构版本。改结构时在这里加一，并在 ConfigLoader 里补迁移。</summary>
    public const int CurrentVersion = 2;

    public int Version { get; set; } = CurrentVersion;
    public Settings Settings { get; set; } = new();
    public OverlayConfig Overlay { get; set; } = new();

    /// <summary>1-4 号位放谁，换队伍只改这里；名字必须和 characters 里的键一模一样。</summary>
    public List<string> Team { get; set; } = new();

    /// <summary>全角色数值表：角色名 → { "E": {tap,hold}, "Q": {...} }，由 tools/fetch-chars.mjs 从 BWIKI 生成。</summary>
    public Dictionary<string, Dictionary<string, SkillEntry>> Characters { get; set; } = new();

    /// <summary>
    /// 用户手改层：角色名 → "E/tap" 这类档 → 覆盖值。加载时盖到 Characters 上，
    /// 文件里的 Characters 段始终原样，所以这一层清空就等于回到 BWIKI 原值。
    /// </summary>
    public Dictionary<string, Dictionary<string, SkillOverride>> Overrides { get; set; } = new();

    /// <summary>
    /// 每个角色**跟哪个技能**：角色名 → "E" 或 "Q"。**没写的角色 = E**（出厂默认，也是以前的唯一行为）。
    /// 和 <see cref="Overrides"/> 一样属于"用户这一层"，绝不写进 characters 段（那张表每次从 BWIKI 重新生成会整段覆盖）。
    /// 在「修改角色技能时间…」里选技能 + 点保存才落盘；改完要重载配置才生效。
    /// </summary>
    public Dictionary<string, string> TrackSkill { get; set; } = new();

    /// <summary>这个角色跟的是哪个技能键（"E" / "Q"）。写法上容忍大小写和空格，认不出来一律回 E。</summary>
    public string SkillOf(string character)
    {
        var key = CharacterNames.Resolve(character);

        foreach (var (name, skill) in TrackSkill)
        {
            if (CharacterNames.Resolve(name) == key)
            {
                var s = (skill ?? "").Trim().ToUpperInvariant();
                if (s == "Q")
                {
                    return "Q";
                }

                return "E";
            }
        }

        return "E";
    }

    /// <summary>第几号位跟的是哪个技能；号位没配置角色时回 E。</summary>
    public string SkillOfSlot(int slot) => FindSlot(slot) is { } s ? SkillOf(s.Character) : "E";

    /// <summary>把覆盖层盖到内存里的数值表上，返回"哪条没生效"的说明（写错了要响亮报出来，不能静默）。</summary>
    public List<string> ApplyOverrides()
    {
        var warnings = new List<string>();

        foreach (var (name, slots) in Overrides)
        {
            var key = CharacterNames.Resolve(name);

            if (!Characters.TryGetValue(key, out var entry))
            {
                warnings.Add($"overrides 里的「{name}」在 characters 表里找不到，这条没生效");
                continue;
            }

            foreach (var (slotText, ov) in slots)
            {
                if (!TrySplitSlot(slotText, out var skillKey, out var hold) || skillKey is not ("E" or "Q"))
                {
                    warnings.Add($"overrides 里「{name}」的档名「{slotText}」看不懂，该用 E/tap、E/hold、Q/tap 这种写法");
                    continue;
                }

                if (!entry.TryGetValue(skillKey, out var skill))
                {
                    warnings.Add($"overrides 里「{name}」没有 {skillKey} 这个技能键，这条没生效");
                    continue;
                }

                var target = hold ? skill.Hold ??= new SkillVariant() : skill.Tap ??= new SkillVariant();
                warnings.AddRange(ApplyTo(target, ov, $"{name} {slotText}"));
            }
        }

        BuildSlots();
        return warnings;
    }

    private static bool TrySplitSlot(string slotText, out string skillKey, out bool hold)
    {
        skillKey = "";
        hold = false;

        var parts = slotText.Split('/');

        if (parts.Length != 2)
        {
            return false;
        }

        skillKey = parts[0].Trim().ToUpperInvariant();
        var variant = parts[1].Trim().ToLowerInvariant();

        return variant switch
        {
            "tap" => TakeHold(false, out hold),
            "hold" => TakeHold(true, out hold),
            _ => false,
        };
    }

    private static bool TakeHold(bool value, out bool hold)
    {
        hold = value;
        return true;
    }

    private static IEnumerable<string> ApplyTo(SkillVariant target, SkillOverride ov, string where)
    {
        var warnings = new List<string>();

        var cd = OverrideValues.Parse(ov.Cd);
        var dur = OverrideValues.Parse(ov.Dur);

        if (!cd.Valid)
        {
            warnings.Add($"{where} 的 cd 写成「{ov.Cd}」不是秒数（只收数字或「无」），这项没改");
        }
        else if (cd.Present)
        {
            target.Cd = cd.Seconds;
        }

        if (!dur.Valid)
        {
            warnings.Add($"{where} 的 dur 写成「{ov.Dur}」不是秒数（只收数字或「无」），这项没改");
        }
        else if (dur.Present)
        {
            target.Dur = dur.Seconds;
        }

        var from = (ov.DurFrom ?? "").Trim().ToLowerInvariant();

        if (from.Length > 0)
        {
            if (from is "press" or "release")
            {
                target.DurFrom = from;
            }
            else
            {
                warnings.Add($"{where} 的 durFrom 写成「{ov.DurFrom}」不认识（只收 press / release），这项没改");
            }
        }

        if (!string.IsNullOrWhiteSpace(ov.Note))
        {
            target.Note = ov.Note;
        }

        return warnings;
    }

    /// <summary>Team + Characters 推导出的号位视图，不是配置文件字段。</summary>
    [JsonIgnore]
    public List<SlotConfig> Slots { get; } = new();

    public void BuildSlots()
    {
        Slots.Clear();
        for (var i = 0; i < Team.Count; i++)
        {
            var key = CharacterNames.Resolve(Team[i]);
            Slots.Add(new SlotConfig
            {
                Slot = i + 1,
                Character = CharacterNames.Display(key),
                Skills = Characters.TryGetValue(key, out var skills) ? skills : new Dictionary<string, SkillEntry>(),
            });
        }
    }

    public SlotConfig? FindSlot(int slot) => Slots.FirstOrDefault(s => s.Slot == slot);
}
