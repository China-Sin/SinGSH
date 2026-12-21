using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using SinGSH.Core;

namespace SinGSH;

/// <summary>
/// 「按 F 点击黄圈」：购买/合成/提示这类弹窗的确认键只能鼠标点。
/// 在两个已知区域里找金环的实际中心（允许几十像素的布局偏移），各截 64×64 跑同一套门闸
/// （金环/暗心/深色底），都过才点。开放世界捡材料连按 F 不会误触；不做全屏搜索，也不恢复鼠标位置。
/// </summary>
internal sealed class QuickConfirm : IDisposable
{
    // 内置锚点在 SinGSH.Core.FClickAnchors.Defaults；开发者模式可以把整份列表写进配置。
    public static IReadOnlyList<FClickAnchor> Anchors => FClickAnchors.Defaults;

    private const int RingSize = 64;
    private const int MaxSearch = 200;
    private const int InitialWindow = RingSize + 2 * 44;
    private const int MinGold = 200;

    private Bitmap _window = new(InitialWindow, InitialWindow, PixelFormat.Format32bppArgb);
    private byte[] _pixels = new byte[InitialWindow * InitialWindow * 4];

    /// <summary>返回「点没点」和一行给日志的说明。找不到窗口/判据不过都返回 false。</summary>
    public (bool Clicked, string Detail) TryClick(IReadOnlyList<string> processes,
        IReadOnlyList<FClickAnchor>? anchors = null)
    {
        var hwnd = GameWindow.FindByProcess(processes);

        if (hwnd == IntPtr.Zero)
        {
            return (false, "找不到游戏窗口");
        }

        var rect = GameWindow.RectOf(hwnd);

        if (rect is not { } r || r.w <= 0 || r.h <= 0)
        {
            return (false, "游戏窗口矩形无效");
        }

        var misses = new List<string>();

        foreach (var anchor in FClickAnchors.Effective(anchors))
        {
            var search = Math.Clamp(anchor.Search, 1, MaxSearch);
            var side = RingSize + search * 2;
            var cx = r.x + (int)Math.Round(r.w * anchor.X);
            var cy = r.y + (int)Math.Round(r.h * anchor.Y);
            var left = cx - side / 2;
            var top = cy - side / 2;

            QuickConfirmGateResult gate;
            var stride = side * 4;
            var need = stride * side;
            if (_pixels.Length < need)
            {
                _pixels = new byte[need];
            }

            if (!ScreenCapture.TryCopyRegionBgra(left, top, side, side, _pixels, stride))
            {
                if (_window.Width < side || _window.Height < side)
                {
                    var next = new Bitmap(side, side, PixelFormat.Format32bppArgb);
                    _window.Dispose();
                    _window = next;
                }

                using (var g = Graphics.FromImage(_window))
                {
                    g.CopyFromScreen(left, top, 0, 0, new Size(side, side), CopyPixelOperation.SourceCopy);
                }

                var data = _window.LockBits(new Rectangle(0, 0, side, side), ImageLockMode.ReadOnly,
                    PixelFormat.Format32bppArgb);

                stride = Math.Abs(data.Stride);
                need = stride * side;

                try
                {
                    if (_pixels.Length < need)
                    {
                        _pixels = new byte[need];
                    }

                    Marshal.Copy(data.Scan0, _pixels, 0, need);
                }
                finally
                {
                    _window.UnlockBits(data);
                }
            }

            // 先在锚点窗口里找金环的外接框，把 64×64 的判据框对准它的实际中心。
            var gold = 0;
            var minX = int.MaxValue;
            var maxX = -1;
            var minY = int.MaxValue;
            var maxY = -1;

            for (var y = 0; y < side; y++)
            {
                var row = y * stride;

                for (var x = 0; x < side; x++)
                {
                    var p = row + x * 4;
                    var b = _pixels[p];
                    var g = _pixels[p + 1];
                    var rr = _pixels[p + 2];

                    if (rr < 150 || g < 110 || b > 110 || rr - b < 70 || g - b < 50)
                    {
                        continue;
                    }

                    gold++;

                    if (x < minX) minX = x;
                    if (x > maxX) maxX = x;
                    if (y < minY) minY = y;
                    if (y > maxY) maxY = y;
                }
            }

            if (gold < MinGold || maxX < 0)
            {
                misses.Add($"{anchor.Name}: 金环像素不足({gold}<{MinGold})");
                continue;
            }

            var ringX = (minX + maxX) / 2;
            var ringY = (minY + maxY) / 2;
            var cropX = ringX - RingSize / 2;
            var cropY = ringY - RingSize / 2;

            if (cropX < 0 || cropY < 0 || cropX + RingSize > side || cropY + RingSize > side)
            {
                misses.Add($"{anchor.Name}: 金环贴着搜索窗边缘({ringX},{ringY})");
                continue;
            }

            var start = cropY * stride + cropX * 4;
            gate = QuickConfirmGate.Check(_pixels.AsSpan(start), stride, RingSize, RingSize);

            if (!gate.Pass)
            {
                misses.Add($"{anchor.Name}: {gate.Reason} {gate.Detail}");
                continue;
            }

            if (gate.GoldPixels < anchor.MinGold || gate.GoldPixels > anchor.MaxGold
                || gate.BoxW > anchor.MaxBox || gate.BoxH > anchor.MaxBox)
            {
                misses.Add($"{anchor.Name}: 金环签名不符 gold={gate.GoldPixels}∈[{anchor.MinGold},{anchor.MaxGold}] box={gate.BoxW}x{gate.BoxH}≤{anchor.MaxBox}");
                continue;
            }

            var clickX = left + ringX;
            var clickY = top + ringY;

            // 若该按钮左下角已自带游戏原生 [F] 快捷键键帽，游戏自己会响应本次 F，跳过代点避免触发两次。
            if (HasNativeFKeycap(clickX, clickY, Math.Max(gate.BoxW, gate.BoxH), out var keycapDetail))
            {
                return (false, $"{anchor.Name} 按钮已自带原生 [F] 键帽（{keycapDetail}），跳过代点避免重复触发");
            }

            var clicked = Win32.ClickLeftAt(clickX, clickY);

            return clicked
                ? (true, $"{anchor.Name} 已点击 ({clickX},{clickY}) {gate.Detail}")
                : (false, $"{anchor.Name} 识别到了但点击注入失败 ({clickX},{clickY}) {gate.Detail}");
        }

        return (false, string.Join("；", misses));
    }

    /// <summary>检测金环左下角是否存在游戏原生深蓝底白字 [F] 键帽（像素初筛 + PP-OCRv4 验字）。</summary>
    private static bool HasNativeFKeycap(int ringCenterX, int ringCenterY, int ringDiameter, out string detail)
    {
        detail = "";
        var (kx, ky, kw, kh) = QuickConfirmGate.ResolveNativeKeycapRect(ringCenterX, ringCenterY, ringDiameter);
        var stride = kw * 4;
        var raw = new byte[stride * kh];

        if (!ScreenCapture.TryCopyRegionBgra(kx, ky, kw, kh, raw, stride))
        {
            try
            {
                using var bmp = new Bitmap(kw, kh, PixelFormat.Format32bppArgb);
                using (var g = Graphics.FromImage(bmp))
                {
                    g.CopyFromScreen(kx, ky, 0, 0, new Size(kw, kh), CopyPixelOperation.SourceCopy);
                }

                var data = bmp.LockBits(new Rectangle(0, 0, kw, kh), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
                try
                {
                    stride = Math.Abs(data.Stride);
                    raw = new byte[stride * kh];
                    Marshal.Copy(data.Scan0, raw, 0, raw.Length);
                }
                finally
                {
                    bmp.UnlockBits(data);
                }
            }
            catch
            {
                return false;
            }
        }

        if (!QuickConfirmGate.LooksLikeNativeKeycap(raw, stride, kw, kh))
        {
            return false;
        }

        if (!PpOcr.Available)
        {
            return false;
        }

        // 将键帽内亮白 F 字形反色为纯白底黑字并加留白（裁掉外缘 2px 防止浅色弹窗圆角贴边干扰），
        // 再交由 PP-OCRv4 读出单字母 F；若反色读不到则再试一次原图。
        var margin = Math.Min(3, Math.Max(1, kw / 14));
        var innerW = Math.Max(8, kw - margin * 2);
        var innerH = Math.Max(8, kh - margin * 2);
        var pad = 10;
        var outW = innerW + pad * 2;
        var outH = innerH + pad * 2;
        var outStride = outW * 4;
        var bin = new byte[outStride * outH];
        Array.Fill(bin, (byte)255);

        for (var y = 0; y < innerH; y++)
        {
            var srcRow = (y + margin) * stride;
            var dstRow = (y + pad) * outStride;
            for (var x = 0; x < innerW; x++)
            {
                var sp = srcRow + (x + margin) * 4;
                var b = raw[sp];
                var g = raw[sp + 1];
                var r = raw[sp + 2];
                var luma = (b * 29 + g * 150 + r * 77) >> 8;

                if (luma >= 185 && Math.Abs(r - b) <= 45)
                {
                    var dp = dstRow + (x + pad) * 4;
                    bin[dp] = 0;
                    bin[dp + 1] = 0;
                    bin[dp + 2] = 0;
                    bin[dp + 3] = 255;
                }
            }
        }

        var text = (PpOcr.Read(bin, outStride, outW, outH) ?? "").Trim();
        if (QuickConfirmGate.IsNativeFKeycapText(text))
        {
            detail = $"OCR={text} @({kx},{ky}) {kw}x{kh}";
            return true;
        }

        var rawText = (PpOcr.Read(raw, stride, kw, kh) ?? "").Trim();
        if (QuickConfirmGate.IsNativeFKeycapText(rawText))
        {
            detail = $"RawOCR={rawText} @({kx},{ky}) {kw}x{kh}";
            return true;
        }

        Log.Info($"F 黄圈原生键帽初筛命中但 OCR 未读出 F：bin=[{text}] raw=[{rawText}] @({kx},{ky}) {kw}x{kh}");
        return false;
    }

    public void Dispose()
    {
        _window.Dispose();
    }
}
