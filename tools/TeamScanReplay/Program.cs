using System.IO;
using System.Reflection;
using SkillTimer.Core;
using Windows.Media.Ocr;
using SD = System.Drawing;

// 离线复现队伍栏识别：拿一张真机截图，走**上线那一份** PartyScanner（同一套条带比例、同一套裁切放大、
// 同三种画法、同两个引擎、同 NameMatcher），把每一行读成什么、靠哪种画法 + 哪个引擎认出来的打出来。
//
// 为什么要它：以前改一次条带就要"发版 → 请用户进游戏换人 → 等日志"，一轮几十分钟，
// 而沙箱里起 GUI 不算验证。现在改完常量直接对真机截图把四行读一遍，量的是上线代码本身。
//
// 用法：
//   TeamScanReplay rows <png> [config.json]                 按上线那套条带读四行
//   TeamScanReplay box  <png> <x,y,w,h> [槽位] [config.json]  按人给的框读一行（A/B 新旧条带用这条）

try { Console.OutputEncoding = System.Text.Encoding.UTF8; } catch { /* stdout 被重定向时这行会抛，忽略 */ }

if (args.Length < 2)
{
    Console.WriteLine("用法：TeamScanReplay rows <png> [config.json]");
    Console.WriteLine("     TeamScanReplay box  <png> <x,y,w,h> [槽位] [config.json]");
    return 1;
}

var asm = Assembly.Load("SkillTimer");
var scanner = asm.GetType("SkillTimer.PartyScanner")!;
var boxType = scanner.GetNestedType("Box", BindingFlags.NonPublic)!;
var flags = BindingFlags.NonPublic | BindingFlags.Static;
var grab = scanner.GetMethod("Grab", flags)!;
var readRow = scanner.GetMethod("ReadRow", flags)!;
var boxOf = scanner.GetMethod("BoxOf", flags)!;

Console.WriteLine("引擎：" + asm.GetType("SkillTimer.PpOcr")!.GetMethod("Describe")!.Invoke(null, null));

var frame = new SD.Bitmap(Path.GetFullPath(args[1]));

// 截图自带的 DPI 不是 96 时 DrawImage 会按 DPI 再缩放一次，裁出来的就不是那几个像素了
frame.SetResolution(96, 96);

Console.WriteLine($"截图 {frame.Width}x{frame.Height}");

var configPath = args.Last().EndsWith(".json", StringComparison.OrdinalIgnoreCase)
    ? Path.GetFullPath(args.Last())
    : Path.Combine(AppContext.BaseDirectory, "characters.json");

var cfg = ConfigLoader.Load(configPath).Config;
var known = cfg.Characters.Keys.ToList();

// 和生产一致：主角名字是玩家自起的，不在 127 人表里，设置过就要加进候选集合。
if (cfg.Settings.TravelerName.Trim() is { Length: > 0 } traveler && !known.Contains(traveler))
{
    known.Add(traveler);
}

Console.WriteLine($"候选名字 {known.Count} 个（表：{Path.GetFileName(configPath)}）");

var engine = OcrEngine.TryCreateFromUserProfileLanguages();

if (engine is null)
{
    Console.WriteLine("[失败] 这台机器没有可用的 Windows OCR 语言包，退回通道复现不了");
    return 1;
}

if (args[0] == "rows")
{
    for (var slot = 1; slot <= 4; slot++)
    {
        var box = Unbox(boxOf.Invoke(null, new object[] { 0, 0, frame.Width, frame.Height, slot }));

        if (box is null)
        {
            Console.WriteLine($"   第 {slot} 行：条带算出来越界");
            continue;
        }

        await ReadOne(box.Value, slot);
    }

    return 0;
}

if (args[0] == "box")
{
    var n = args[2].Split(',').Select(int.Parse).ToArray();
    var slot = args.Length > 3 && int.TryParse(args[3], out var s) ? s : 1;
    await ReadOne((n[0], n[1], n[2], n[3]), slot);
    return 0;
}

if (args[0] == "trim")
{
    // 只问一件事：这个框裁完放大之后，OcrTrim 会把内容收到多大。
    // 框里混进战技图标或血条时，内容框会被撑开，字就被留白稀释 —— 那是空读的真正来源。
    var n = args[2].Split(',').Select(int.Parse).ToArray();
    var boxed = Activator.CreateInstance(boxType, n[0], n[1], n[2], n[3])!;
    var pixels = (byte[]?)grab.Invoke(null, new object?[] { boxed, 3, frame });
    var w = n[2] * 3;
    var h = n[3] * 3;
    var (px, tw, th) = OcrTrim.ToContent(pixels!, w, h);

    Console.WriteLine($"   框({n[0]},{n[1]}) {n[2]}x{n[3]} 放大后 {w}x{h} → 内容 {tw}x{th}（宽占 {tw / (double)w:P0}，高占 {th / (double)h:P0}）");
    return 0;
}

Console.WriteLine("认不出的模式：" + args[0]);
return 1;

async Task ReadOne((int X, int Y, int W, int H) box, int slot)
{
    var boxed = Activator.CreateInstance(boxType, box.X, box.Y, box.W, box.H)!;
    var pixels = (byte[]?)grab.Invoke(null, new object?[] { boxed, 3, frame });

    if (pixels is null)
    {
        Console.WriteLine($"   第 {slot} 行 @({box.X},{box.Y}) {box.W}x{box.H}：抓不到像素");
        return;
    }

    var task = (Task)readRow.Invoke(null, new object?[] { engine, boxed, pixels, known, slot, 3 })!;
    await task;
    var row = task.GetType().GetProperty("Result")!.GetValue(task)!;
    var m = (NameMatch)Prop(row, "Match")!;

    Console.WriteLine(
        $"   第 {slot} 行 @({box.X},{box.Y}) {box.W}x{box.H} → 「{Str(row, "Raw")}」 靠「{Str(row, "Variant")}」" +
        $" ⇒ {(m.Ok ? "认出 " + m.Name + "（距离 " + m.Distance + "）" : "认不出：" + m.Reason)}");
}

static (int, int, int, int)? Unbox(object? box)
{
    if (box is null)
    {
        return null;
    }

    return ((int)Prop(box, "X")!, (int)Prop(box, "Y")!, (int)Prop(box, "Width")!, (int)Prop(box, "Height")!);
}

static object? Prop(object o, string name) => o.GetType().GetProperty(name)!.GetValue(o);

static string Str(object o, string name) => (string)Prop(o, name)!;
