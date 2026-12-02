using System.Globalization;
using System.Runtime.InteropServices.WindowsRuntime;
using SkillTimer.Core;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Storage;

// 只读探测：拿现成截图跑**上线那一套**预处理 + 匹配判定，什么都不改。
// 用法：OcrProbe 图片 [--crop x,y,w,h] [--scale 3] [--only 1,2] [--names 奥黛塔,薇斯纳] [--out 目录]
//
// 为什么要这个工具：真机日志里 27% 的行是空读，而且有一种是**持续遮挡**——
// 角色技能特效（接近纯白的大球/剑光）正好压在名字上，而名字本身是半透明白字，
// 两者亮度差几乎为零，OCR 眼里那一片就是均匀的白，连读三帧都是空（2026-10-17 用户截图，2 号位）。
//
// 这里刻意不自己算像素：预处理取自 <see cref="OcrPreprocess"/>、判"认没认出来"取自
// <see cref="NameMatcher"/>，跟 PartyScanner 走的是同一份代码。以前探针自带一套近似实现，
// 量出来的结论和上线行为没有必然关系。
// --names 传队伍里那几个人（不传就只打原文不做判定）；--only 按 VariantOrder 的序号挑要跑的变体。

Console.OutputEncoding = System.Text.Encoding.UTF8;

var path = args.Length > 0 ? Path.GetFullPath(args[0]) : null;
var crop = ParseInts(args, "--crop", 4);
var scale = ParseInts(args, "--scale", 1) is { } s ? Math.Clamp(s[0], 1, 6) : 3;
var onlyIdx = (Find(args, "--only") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
    .Select(t => int.TryParse(t, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n - 1 : -1)
    .Where(n => n >= 0)
    .ToHashSet();
var names = (Find(args, "--names") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
var outDir = Find(args, "--out") is { Length: > 0 } dir ? Path.GetFullPath(dir) : null;

if (path is null)
{
    Console.WriteLine("用法：OcrProbe 图片 [--crop x,y,w,h] [--scale 3] [--only 1,2,3] [--names 奥黛塔,薇斯纳] [--out 目录]");
    Console.WriteLine("变体序号：" + string.Join(" ", OcrPreprocess.VariantOrder.Select((v, i) => $"{i + 1}={v}")));
    return 1;
}

var engine = OcrEngine.TryCreateFromUserProfileLanguages();

if (engine is null)
{
    Console.WriteLine("[失败] 没有可用的 OCR 引擎（可用语言：" + string.Join(",", OcrEngine.AvailableRecognizerLanguages.Select(l => l.LanguageTag)) + "）");
    return 1;
}

var file = await StorageFile.GetFileFromPathAsync(path);
using var stream = await file.OpenAsync(FileAccessMode.Read);
var decoder = await BitmapDecoder.CreateAsync(stream);

var fullW = (int)decoder.PixelWidth;
var fullH = (int)decoder.PixelHeight;

var transform = new BitmapTransform
{
    ScaledWidth = (uint)(fullW * scale),
    ScaledHeight = (uint)(fullH * scale),
    InterpolationMode = BitmapInterpolationMode.Cubic,
};

var provider = await decoder.GetPixelDataAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Ignore, transform,
    ExifOrientationMode.RespectExifOrientation, ColorManagementMode.DoNotColorManage);
var full = provider.DetachPixelData();

var sw = fullW * scale;
var sh = fullH * scale;

int cx = 0;
int cy = 0;
int cw = sw;
int ch = sh;

if (crop is not null)
{
    cx = crop[0] * scale;
    cy = crop[1] * scale;
    cw = crop[2] * scale;
    ch = crop[3] * scale;
}

cx = Math.Clamp(cx, 0, Math.Max(0, sw - 1));
cy = Math.Clamp(cy, 0, Math.Max(0, sh - 1));
cw = Math.Clamp(cw, 1, sw - cx);
ch = Math.Clamp(ch, 1, sh - cy);

var buf = new byte[cw * ch * 4];

for (var y = 0; y < ch; y++)
{
    Buffer.BlockCopy(full, ((cy + y) * sw + cx) * 4, buf, y * cw * 4, cw * 4);
}

Console.WriteLine($"图 {fullW}x{fullH} 裁剪({(crop is null ? 0 : crop[0])},{(crop is null ? 0 : crop[1])}) {cw / scale}x{ch / scale} 放大{scale}x，候选名字 {names.Length} 个");

var stoppedAt = -1;

for (var i = 0; i < OcrPreprocess.VariantOrder.Length; i++)
{
    var variant = OcrPreprocess.VariantOrder[i];

    if (onlyIdx.Count > 0 && !onlyIdx.Contains(i))
    {
        continue;
    }

    var drawn = OcrPreprocess.Apply(variant, buf);

    using var target = SoftwareBitmap.CreateCopyFromBuffer(
        drawn.AsBuffer(), BitmapPixelFormat.Bgra8, cw, ch, BitmapAlphaMode.Premultiplied);

    string text;

    try
    {
        var result = await engine.RecognizeAsync(target);
        text = string.Join(" ", result.Lines.Select(l => l.Text.Trim()));
    }
    catch (Exception e)
    {
        Console.WriteLine($"  {variant,-10} [OCR 抛错] {e.Message}");
        continue;
    }

    var ink = OcrPreprocess.InkRatio(drawn);

    if (names.Length == 0)
    {
        Console.WriteLine($"  {variant,-10} 墨量 {ink,5:P1} → [{text}]");
    }
    else
    {
        var match = NameMatcher.Match(text, names);

        Console.WriteLine($"  {variant,-10} 墨量 {ink,5:P1} → [{text}] {(match.Ok ? "认出 " + match.Name : "拒：" + match.Reason)} (距离 {match.Distance})");

        // 程序读到这一行就收工，后面的画法不会再试 —— 打出来是为了看清"实际生效的是哪一种"
        if (match.Ok && stoppedAt < 0)
        {
            stoppedAt = i;
        }
    }

    if (outDir is not null)
    {
        await SavePng(Path.Combine(outDir, Path.GetFileNameWithoutExtension(path) + $"-{i + 1}{variant}.png"), drawn, cw, ch);
    }
}

if (stoppedAt >= 0)
{
    Console.WriteLine($"⇒ 程序会停在「{OcrPreprocess.VariantOrder[stoppedAt]}」，这一行按认出的人写配置");
}
else if (names.Length > 0)
{
    Console.WriteLine("⇒ 三种画法都没认出来，这一行会走弹框问人");
}

return 0;

static async Task SavePng(string to, byte[] px, int w, int h)
{
    var dir = Path.GetDirectoryName(to)!;
    Directory.CreateDirectory(dir);

    var folder = await StorageFolder.GetFolderFromPathAsync(dir);
    var sfile = await folder.CreateFileAsync(Path.GetFileName(to), CreationCollisionOption.ReplaceExisting);

    using var write = await sfile.OpenAsync(FileAccessMode.ReadWrite);
    var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, write);
    encoder.SetPixelData(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Ignore, (uint)w, (uint)h, 96, 96, px);
    await encoder.FlushAsync();
}

static string? Find(string[] argv, string name)
{
    for (var i = 0; i < argv.Length - 1; i++)
    {
        if (argv[i] == name)
        {
            return argv[i + 1];
        }
    }

    return null;
}

static int[]? ParseInts(string[] argv, string name, int count)
{
    var raw = Find(argv, name);

    if (raw is null)
    {
        return null;
    }

    var parts = raw.Split(',');

    return parts.Length == count && parts.All(p => int.TryParse(p, NumberStyles.Integer, CultureInfo.InvariantCulture, out _))
        ? parts.Select(p => int.Parse(p, CultureInfo.InvariantCulture)).ToArray()
        : null;
}
