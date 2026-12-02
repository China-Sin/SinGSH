namespace SkillTimer.Core;

/// <summary>一个能绑快捷键的动作。<paramref name="DefaultVk"/> 是出厂键（0 = 出厂不设）。</summary>
public sealed record HotkeyDef(string Id, string Label, int DefaultVk, string Where);

/// <summary>
/// 全局热键定义、组合键编码与冲突校验：
/// 低 8 位存基础虚拟键码（0x01~0xFE），高位存修饰键标志（Ctrl=0x0100 / Alt=0x0200 / Shift=0x0400）。
/// 单键编码与纯 vkCode 完全一致，100% 兼容旧版配置文件。
/// </summary>
public static class Hotkeys
{
    /// <summary>显式「不设快捷键」写进文件的值。</summary>
    public const int None = 0;

    public const int ModCtrl = 0x0100;
    public const int ModAlt = 0x0200;
    public const int ModShift = 0x0400;
    public const int ModMask = ModCtrl | ModAlt | ModShift;

    public const int FirstF = 0x70; // VK_F1
    public const int LastF = 0x87;  // VK_F24

    public static readonly IReadOnlyList<HotkeyDef> All =
    [
        new("openHub", "打开时序原神助手", None, "打开 / 关闭时序原神助手主界面"),
        new("teamScan", "识别队伍栏角色", None, "自动识别当前右侧队伍栏角色"),
        new("skillTime", "修改角色技能时间", None, "打开 / 关闭角色技能时间设置窗"),
        new("display", "CD 状态显示设置", None, "打开 / 关闭 CD 状态显示设置窗"),
        new("resetBars", "重置 CD 计数", None, "清空当前所有号位正在显示的倒计时"),
        new("autoPick", "自动拾取（开关）", None, "开启 / 关闭自动拾取总开关"),
        new("fastPick", "快速连捡（开关）", None, "开启 / 关闭快速连捡模式"),
        new("fClick", "F 键自动确认（开关）", None, "开启 / 关闭弹窗 F 键自动点击确认"),
        new("exit", "退出程序", None, "立即退出 SinGSH · 时序原神助手"),
    ];

    /// <summary>已退役的历史动作键名，加载旧配置时静默忽略、不报打错字警告。</summary>
    public static readonly IReadOnlyList<string> Retired =
        ["preview", "spaceTap", "traveler", "teamEdit", "pureMode", "pickLists"];

    public static HotkeyDef? Find(string id) => All.FirstOrDefault(d => d.Id == id);

    public static int Pack(int baseVk, bool ctrl = false, bool alt = false, bool shift = false)
    {
        var vk = baseVk & 0xFF;
        if (vk == None)
        {
            return None;
        }

        return vk
               | (ctrl ? ModCtrl : 0)
               | (alt ? ModAlt : 0)
               | (shift ? ModShift : 0);
    }

    public static (int Vk, bool Ctrl, bool Alt, bool Shift) Unpack(int code)
    {
        if (code <= 0)
        {
            return (None, false, false, false);
        }

        var vk = code & 0xFF;
        if (vk == None)
        {
            return (None, false, false, false);
        }

        return (
            vk,
            (code & ModCtrl) != 0,
            (code & ModAlt) != 0,
            (code & ModShift) != 0);
    }

    public static int VkOf(IReadOnlyDictionary<string, int>? map, string id)
    {
        var def = Find(id);
        if (def is null)
        {
            return None;
        }

        return map is not null && map.TryGetValue(id, out var code) && code >= 0 ? code : def.DefaultVk;
    }

    public static Dictionary<string, int> Full(IReadOnlyDictionary<string, int>? map)
        => All.ToDictionary(d => d.Id, d => VkOf(map, d.Id));

    public static bool IsFKey(int vk) => vk >= FirstF && vk <= LastF;

    public static bool IsModifierKey(int vk) => vk is
        0x10 or 0xA0 or 0xA1 or // Shift
        0x11 or 0xA2 or 0xA3 or // Ctrl
        0x12 or 0xA4 or 0xA5 or // Alt
        0x5B or 0x5C;           // Win

    /// <summary>判断基础按键是否可绑定（修饰键不能单独做主键，但可与主键组合）。</summary>
    public static bool IsBindable(int code)
    {
        if (code <= 0 || (code & ~0x7FF) != 0)
        {
            return false;
        }

        var vk = code & 0xFF;
        return vk switch
        {
            None => false,
            0x1B => false,                                      // Esc 留作取消改键
            0x10 or 0xA0 or 0xA1 => false,                      // Shift
            0x11 or 0xA2 or 0xA3 => false,                      // Ctrl
            0x12 or 0xA4 or 0xA5 => false,                      // Alt
            0x5B or 0x5C => false,                              // Win
            0x14 or 0x90 or 0x91 => false,                      // CapsLock / NumLock / ScrollLock
            _ => vk is >= 0x08 and <= 0xFE,
        };
    }

    /// <summary>
    /// 保留键检查：单按 F / 空格（及冲刺 Shift+F / Shift+空格）易与游戏核心交互冲突；
    /// 加上 Ctrl 或 Alt 组合（如 Ctrl+F、Alt+F、Ctrl+空格）则完全允许。
    /// </summary>
    public static string? FeatureReservedReason(int code)
    {
        var (vk, ctrl, alt, _) = Unpack(code);
        if (ctrl || alt)
        {
            return null;
        }

        return vk switch
        {
            0x46 => "单按 F（或 Shift+F）已留给游戏拾取与「F 键点击确认」，可搭配 Ctrl 或 Alt 组合",
            0x20 => "空格不适合做全局热键（跳跃/打字会误触，可搭配 Ctrl 或 Alt 组合）",
            _ => null,
        };
    }

    public static string? GameplayConflictReason(int code, int skillKey, IReadOnlyCollection<int> switchKeys)
    {
        var (vk, ctrl, alt, shift) = Unpack(code);
        if (vk == skillKey && !ctrl && !alt)
        {
            return $"「{Name(code)}」与战技键冲突（游戏中跑动/站立按 {BaseKeyName(vk)} 会触发），请搭配 Ctrl 或 Alt";
        }

        if (switchKeys.Contains(vk))
        {
            if (!ctrl && !alt && !shift)
            {
                return $"「{Name(code)}」与切号位键冲突，请搭配 Ctrl（如 Ctrl+{BaseKeyName(vk)}）";
            }

            if (shift && !ctrl && !alt)
            {
                return $"「{Name(code)}」在冲刺切人时会误触，请搭配 Ctrl";
            }

            if (alt && !ctrl && !shift)
            {
                return $"「{Name(code)}」是游戏内快捷释放大招键，请改用 Ctrl 组合键";
            }
        }

        return null;
    }

    public static string ModifierPrefix(bool ctrl, bool alt, bool shift)
    {
        var parts = new List<string>(3);
        if (ctrl) parts.Add("Ctrl");
        if (alt) parts.Add("Alt");
        if (shift) parts.Add("Shift");
        return parts.Count == 0 ? "" : string.Join("+", parts) + "+";
    }

    public static string Name(int code)
    {
        if (code <= 0)
        {
            return "不设";
        }

        var (vk, ctrl, alt, shift) = Unpack(code);
        if (vk == None)
        {
            return "不设";
        }

        return ModifierPrefix(ctrl, alt, shift) + BaseKeyName(vk);
    }

    public static string BaseKeyName(int vk) => vk switch
    {
        None => "不设",
        0x08 => "Backspace",
        0x09 => "Tab",
        0x0D => "Enter",
        0x20 => "空格",
        0x21 => "PgUp",
        0x22 => "PgDn",
        0x23 => "End",
        0x24 => "Home",
        0x25 => "←",
        0x26 => "↑",
        0x27 => "→",
        0x28 => "↓",
        0x2D => "Insert",
        0x2E => "Delete",
        >= 0x30 and <= 0x39 => ((char)('0' + vk - 0x30)).ToString(),
        >= 0x41 and <= 0x5A => ((char)('A' + vk - 0x41)).ToString(),
        >= 0x60 and <= 0x69 => "Num " + (vk - 0x60),
        0x6A => "Num *",
        0x6B => "Num +",
        0x6D => "Num -",
        0x6E => "Num .",
        0x6F => "Num /",
        _ when IsFKey(vk) => "F" + (vk - FirstF + 1),
        0xBA => ";",
        0xBB => "=",
        0xBC => ",",
        0xBD => "-",
        0xBE => ".",
        0xBF => "/",
        0xC0 => "`",
        0xDB => "[",
        0xDC => "\\",
        0xDD => "]",
        0xDE => "'",
        _ => $"键码 {vk}",
    };

    public static IReadOnlyList<string> UnknownIds(IReadOnlyDictionary<string, int>? map) => map is null
        ? []
        : map.Keys.Where(id => Find(id) is null && !Retired.Contains(id)).OrderBy(k => k, StringComparer.Ordinal).ToList();

    public static IReadOnlyList<string> Validate(IReadOnlyDictionary<string, int> map, int skillKey, IReadOnlyCollection<int> switchKeys)
    {
        var problems = new List<string>();
        var taken = new Dictionary<int, string>();

        foreach (var def in All)
        {
            var code = VkOf(map, def.Id);
            if (code == None)
            {
                continue;
            }

            if (!IsBindable(code))
            {
                problems.Add($"「{def.Label}」绑的 {Name(code)} 不能当快捷键：纯修饰键和 Esc 不收，可按单键或 Ctrl/Alt/Shift + 按键");
                continue;
            }

            if (FeatureReservedReason(code) is { } reserved)
            {
                problems.Add($"「{def.Label}」不能绑 {Name(code)}：{reserved}");
                continue;
            }

            if (GameplayConflictReason(code, skillKey, switchKeys) is { } conflict)
            {
                problems.Add($"「{def.Label}」冲突：{conflict}");
                continue;
            }

            if (taken.TryGetValue(code, out var other))
            {
                problems.Add($"「{def.Label}」和「{other}」绑了同一个键 {Name(code)}，留一个");
                continue;
            }

            taken[code] = def.Label;
        }

        return problems;
    }

    public static string Summary(IReadOnlyDictionary<string, int>? map)
    {
        var set = All.Select(d => (d.Label, Code: VkOf(map, d.Id))).Where(x => x.Code != None).ToList();

        return set.Count == 0
            ? "热键全部没设（可从托盘或时序助手操作）"
            : "热键 " + string.Join("　", set.Select(x => $"{x.Label}={Name(x.Code)}"));
    }
}
