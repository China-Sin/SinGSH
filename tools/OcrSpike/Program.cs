using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.Text;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;
using SkillTimer.Core;

// 准确率对拍探针：拿 PP-OCR 的识别模型读真机截图上的队伍栏名字，和 Windows OCR 现在的表现对照。
// 目的只有一个 —— 先证明"换了引擎到底认不认得出雷泽/丽莎"，再谈接进主流程。
// 用法：
//   dotnet run --project tools/OcrSpike -- io                       打模型输入输出
//   dotnet run --project tools/OcrSpike -- read <png> [模型]         整张图按四行裁出来逐个读

static class Program
{
    const int MaxW = 320;

    static int Main(string[] args)
    {
        var root = FindRoot();
        var dir = Path.Combine(root, "models");
        var keys = File.ReadAllLines(Path.Combine(dir, "ppocr_keys_v1.txt"));
        var mi = Array.FindIndex(args, a => a.StartsWith("--model=", StringComparison.Ordinal));
        var model = mi >= 0 ? args[mi].Substring(8) : "ppocrv5_rec.onnx";

        if (args.Length == 0 || args[0] == "io")
        {
            foreach (var f in Directory.GetFiles(dir, "*.onnx"))
            {
                using var s = new InferenceSession(f);
                var ins = s.InputMetadata.Select(kv => $"{kv.Key} [{string.Join(",", kv.Value.Dimensions)}]");
                var outs = s.OutputMetadata.Select(kv => $"{kv.Key}");
                Console.WriteLine($"{Path.GetFileName(f)}\n   输入 {string.Join(" ; ", ins)}\n   输出 {string.Join(" ; ", outs)}");
            }
            Console.WriteLine($"字典 {keys.Length} 字（+1 blank）");
            return 0;
        }

        // match 模式：把 PP-OCR 读出来的串交给**上线那份**封闭集合匹配器，看程序最终认成谁
        if (args[0] == "match")
        {
            var table = ConfigLoader.Load(Path.Combine(root, "dist", "SkillTimer", "characters.json")).Config;
            foreach (var raw in args[1..])
            {
                var m = NameMatcher.Match(raw, table.Characters.Keys.ToList());
                Console.WriteLine($"   「{raw}」 ⇒ {(m.Name ?? "认不出")}（距离 {m.Distance}）　{m.Reason}");
            }
            return 0;
        }

        var png = args[1];
        using var session = new InferenceSession(Path.Combine(dir, model));
        var inputName = session.InputMetadata.Keys.First();
        var dims = session.InputMetadata[inputName].Dimensions;
        var imgH = dims.Length > 2 && dims[2] > 0 ? dims[2] : 48;
        Console.WriteLine($"模型 {model}，输入高按 {imgH}，宽上限 {MaxW}");

        using var bmp = new Bitmap(png);

        // box 模式：直接吃人眼确认过的框，避开"按 16:9 比例切超宽图"这种探针自己的错
        if (args[0] == "box")
        {
            var bx = int.Parse(args[2]); var by = int.Parse(args[3]); var bw = int.Parse(args[4]); var bh = int.Parse(args[5]);
            var note = args.Length > 6 ? args[6] : "";
            var c = Crop(bmp, bx, by, bw, bh);
            var (bt, bs) = Run(session, inputName, imgH, c, keys);
            Console.WriteLine(string.Format(CultureInfo.InvariantCulture,
                "   框({0},{1}) {2}x{3} {4} ⇒ 「{5}」 平均置信 {6:0.000}", bx, by, bw, bh, note, bt, bs));
            return 0;
        }

        var rows = Rows(bmp.Width, bmp.Height);
        Console.WriteLine($"图 {bmp.Width}x{bmp.Height}，按交付布局切四行：");

        foreach (var (slot, y0, h) in rows)
        {
            var x0 = (int)(bmp.Width * 0.8503);
            var w = (int)(bmp.Width * 0.0755);
            var crop = Crop(bmp, x0, y0, w, h);
            var (text, score) = Run(session, inputName, imgH, crop, keys);
            Console.WriteLine(string.Format(CultureInfo.InvariantCulture,
                "   {0} 号位 y={1} 高={2} ⇒ PP-OCR 「{3}」 平均置信 {4:0.000}", slot, y0, h, text, score));
        }

        return 0;
    }

    /// <summary>和上线同一套行几何（PartyColumnLayout 的比例），保证探针量的不是另一套框。</summary>
    static List<(int Slot, int Y, int H)> Rows(int w, int h)
    {
        var cfg = new OverlayConfig();
        var list = new List<(int, int, int)>();
        for (var slot = 1; slot <= 4; slot++)
        {
            var center = PartyColumnLayout.RowCenter(slot, h, cfg);
            var band = Math.Max(24, h * 0.042);
            list.Add((slot, (int)(center - band / 2), (int)band));
        }
        return list;
    }

    static Bitmap Crop(Bitmap src, int x, int y, int w, int h)
    {
        x = Math.Max(0, x); y = Math.Max(0, y);
        w = Math.Min(w, src.Width - x); h = Math.Min(h, src.Height - y);
        var dst = new Bitmap(w, h, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(dst);
        g.DrawImage(src, new Rectangle(0, 0, w, h), new Rectangle(x, y, w, h), GraphicsUnit.Pixel);
        return dst;
    }

    static (string, double) Run(InferenceSession session, string inputName, int imgH, Bitmap crop, string[] keys)
    {
        var ratio = (double)crop.Width / crop.Height;
        var w = Math.Min(MaxW, Math.Max(16, (int)Math.Round(imgH * ratio)));
        var t = new DenseTensor<float>([1, 3, imgH, MaxW]);

        var md = crop.LockBits(new Rectangle(0, 0, crop.Width, crop.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        var buf = new byte[md.Stride * crop.Height];
        System.Runtime.InteropServices.Marshal.Copy(md.Scan0, buf, 0, buf.Length);
        crop.UnlockBits(md);

        for (var dy = 0; dy < imgH; dy++)
        {
            var sy = Math.Min(crop.Height - 1, (int)((long)dy * crop.Height / imgH));
            for (var dx = 0; dx < w; dx++)
            {
                var sx = Math.Min(crop.Width - 1, (int)((long)dx * crop.Width / w));
                var i = sy * md.Stride + sx * 4;
                // PP-OCR 的 rec 预处理：RGB、(v/255 - 0.5)/0.5
                t[0, 0, dy, dx] = ((float)buf[i + 2] / 255f - 0.5f) / 0.5f;
                t[0, 1, dy, dx] = ((float)buf[i + 1] / 255f - 0.5f) / 0.5f;
                t[0, 2, dy, dx] = ((float)buf[i] / 255f - 0.5f) / 0.5f;
            }
        }

        var outputs = session.Run(new[] { NamedOrFirstOv(inputName, t) });
        var ten = outputs[0].AsTensor<float>();
        var d = ten.Dimensions;
        var cls = d[^1];
        var steps = d[^2];
        // 有的导出口是 [T,C]，有的是 [1,T,C]：按实际维度算步长，别猜
        var off = new int[d.Length];
        var acc = 1;
        for (var i = d.Length - 1; i >= 0; i--) { off[i] = acc; acc *= d[i]; }
        var base0 = d.Length == 3 ? 0 : 0;
        var strideT = off[^2];
        var strideC = off[^1];

        var sb = new StringBuilder();
        double sum = 0; int n = 0; int prev = -1;

        for (var s = 0; s < steps; s++)
        {
            var best = 0; var bestV = float.MinValue;
            for (var c = 0; c < cls; c++)
            {
                var v = ten.GetValue(s * strideT + c * strideC + base0);
                if (v > bestV) { bestV = v; best = c; }
            }

            if (best != 0 && best != prev)
            {
                var idx = best - 1;
                if (idx < keys.Length) { sb.Append(keys[idx]); sum += bestV; n++; }
            }

            prev = best;
        }

        return (sb.ToString(), n == 0 ? 0 : 1.0 / (1.0 + Math.Exp(-sum / n)));
    }

    static NamedOnnxValue NamedOrFirstOv(string name, DenseTensor<float> t)
    {
        try { return NamedOnnxValue.CreateFromTensor(name, t); }
        catch { return NamedOnnxValue.CreateFromTensor("x", t); }
    }

    static string FindRoot()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d is not null && !Directory.Exists(Path.Combine(d.FullName, "models"))) d = d.Parent;
        return d?.FullName ?? throw new Exception("找不到 models 目录");
    }
}
