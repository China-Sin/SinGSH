using System.IO;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;
using SkillTimer.Core;

namespace SkillTimer;

/// <summary>
/// PP-OCRv4 的**识别**模型（不含检测）—— 队伍栏四行的位置我们本来就算得出来，
/// 所以只需要"把这一条裁好的图读成字"，不需要它去找字在哪。少一个 det 模型，省一半体积和时间。
///
/// 为什么要换掉 Windows OCR（用户 2026-10-17 拿真机截图实测）：同一张 4K 图上，
/// Windows OCR 把「丽莎」读成「— 艹 删 沙」、把「雷泽」读成「田 牛」—— 整字认错，
/// 后面匹配器再怎么放宽都救不回来（放宽只会让它去认成别的两字名）。
/// 同一批框换 PP-OCRv4：「丽莎」「华雷泽」，滑窗吃掉噪声字之后两条都以距离 0 命中。
/// 对照数据在 <c>tools/OcrSpike</c>，选 v4 不选 v5 也是因为 v5 mobile 在这张图上四行全读成乱码。
///
/// 三条硬要求：
/// ① **加载失败必须能退回 Windows OCR**，不能因为多带一个模型就把功能弄没 ——
///    模型文件被误删、onnxruntime 原生库在这台机器上起不来，都只是"退回旧行为 + 日志响亮说明"。
/// ② 依赖全在程序目录里（模型随包拷、原生 DLL 由发布带出来），不装系统、不联网。
/// ③ 一次只读一行，且**只在识别队伍栏时**用；计时链路一个字都不碰它。
/// </summary>
internal static class PpOcr
{
    private const int ImgH = 48;
    private const int MaxW = 320;

    private static readonly Lazy<State?> Loaded = new(TryLoad);

    [ThreadStatic] private static DenseTensor<float>? _tensorScratch;

    private sealed record State(InferenceSession Session, string Input, string[] Keys);

    public static bool Available => Loaded.Value is not null;

    /// <summary>启动时后台把模型读进来：第一次自动拾取不会因为加载模型多等 ~400ms。</summary>
    public static void WarmUp() => _ = Loaded.Value;

    /// <summary>启动日志用：用上了哪个引擎、没用上是因为什么。</summary>
    public static string Describe() => Loaded.Value is null
        ? "队伍栏识别用 Windows OCR（PP-OCR 没装上：" + (LoadError ?? "模型文件不在") + "）"
        : "队伍栏识别用 PP-OCRv4（模型随包，识别失败时退回 Windows OCR）";

    public static string? LoadError { get; private set; }

    private static State? TryLoad()
    {
        try
        {
            var dir = Path.Combine(AppContext.BaseDirectory, "models");
            var model = Path.Combine(dir, "ppocrv4_rec.onnx");
            var keys = Path.Combine(dir, "ppocr_keys_v1.txt");

            if (!File.Exists(model) || !File.Exists(keys))
            {
                LoadError = $"缺 {Path.GetFileName(model)} 或 {Path.GetFileName(keys)}";
                return null;
            }

            using var opts = new SessionOptions
            {
                IntraOpNumThreads = Math.Clamp(Environment.ProcessorCount / 4, 1, 2),
                InterOpNumThreads = 1,
                ExecutionMode = ExecutionMode.ORT_SEQUENTIAL,
                GraphOptimizationLevel = GraphOptimizationLevel.ORT_ENABLE_ALL,
            };
            var session = new InferenceSession(model, opts);
            var input = session.InputMetadata.Keys.First();
            var dims = session.InputMetadata[input].Dimensions;

            if (dims.Length != 4 || dims[1] != 3)
            {
                LoadError = $"输入形状不是 [?,3,48,?] 而是 [{string.Join(",", dims)}]";
                return null;
            }

            return new State(session, input, File.ReadAllLines(keys));
        }
        catch (Exception e)
        {
            LoadError = e.Message;
            return null;
        }
    }

    /// <summary>
    /// 读一条已经裁好、放大过的 BGRA 像素带。读不出来返回空串（调用方按"没读到"处理，绝不猜）。
    /// </summary>
    public static string? Read(byte[] bgra, int stride, int w, int h)
    {
        var st = Loaded.Value;

        if (st is null || h <= 0 || w <= 0)
        {
            return null;
        }

        // 先裁到"真的有字的那一段"再缩放：两字名（七七）在固定 290 宽的带子里左半边全是背景，
        // 不裁的话模型按整条带判断"这里没字"，直接返回空（真机日志里那几行 [] 就是这么来的）
        var (px, cw, chh) = OcrTrim.ToContent(bgra, w, h);
        bgra = px;
        w = cw;
        h = chh;

        // 再**纵向**裁到文字带：rec 输入固定 48 高，而队伍栏条带 119 高，整条缩下去字高只剩
        // ~16px（4K 字高 37~39），3 倍放大等于白做。裁到字带后同样的 48 高能装下 ~40px 的字。
        var (band, bw, bh) = OcrTrim.ToTextBand(bgra, w, h);

        if (!ReferenceEquals(band, bgra))
        {
            bgra = band;
            w = bw;
            h = bh;
        }

        stride = w * 4;

        var ratio = (double)w / h;
        var tw = Math.Min(MaxW, Math.Max(16, (int)Math.Round(ImgH * ratio)));
        var t = _tensorScratch ??= new DenseTensor<float>([1, 3, ImgH, MaxW]);
        t.Buffer.Span.Clear();

        for (var dy = 0; dy < ImgH; dy++)
        {
            var sy = Math.Min(h - 1, dy * h / ImgH);

            for (var dx = 0; dx < tw; dx++)
            {
                var i = sy * stride + Math.Min(w - 1, dx * w / tw) * 4;
                // PP-OCR 的 rec 预处理：RGB 顺序、(v/255 - 0.5)/0.5；右侧补零（归一化空间里的 0）
                t[0, 0, dy, dx] = ((float)bgra[i + 2] / 255f - 0.5f) / 0.5f;
                t[0, 1, dy, dx] = ((float)bgra[i + 1] / 255f - 0.5f) / 0.5f;
                t[0, 2, dy, dx] = ((float)bgra[i] / 255f - 0.5f) / 0.5f;
            }
        }

        try
        {
            using var results = st.Session.Run(new[] { NamedOnnxValue.CreateFromTensor(st.Input, t) });
            var outp = results.First().AsTensor<float>();
            var d = outp.Dimensions;
            var cls = d[^1];
            var steps = d[^2];
            var sb = new System.Text.StringBuilder();
            var prev = -1;

            for (var s = 0; s < steps; s++)
            {
                var best = 0;
                var bestV = float.MinValue;

                for (var c = 0; c < cls; c++)
                {
                    var v = outp[0, s, c];
                    if (v > bestV)
                    {
                        bestV = v;
                        best = c;
                    }
                }

                // CTC 贪心解码：0 号是 blank，连续同一个字只算一次
                if (best != 0 && best != prev && best - 1 < st.Keys.Length)
                {
                    sb.Append(st.Keys[best - 1]);
                }

                prev = best;
            }

            return sb.ToString();
        }
        catch (Exception e)
        {
            LoadError = "推理失败：" + e.Message;
            Log.Warn($"PP-OCR 推理异常，这一行退回 Windows OCR：{e.Message}");
            return null;
        }
    }
}
