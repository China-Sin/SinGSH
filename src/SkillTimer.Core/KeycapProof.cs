namespace SkillTimer.Core;

public readonly record struct KeycapProof(int X, int Y, int Width, int Height, byte[] Bits, int InkCount)
{
    // 原神物品提示字有白(1★)/绿(2★)/青蓝(3★)/紫(4★)/金(5★)多种品质色，但底条始终是深色半透明胶囊。
    // 用 RGB 最大通道而非灰度亮度，避免蓝/紫等彩色字体因灰度偏低(<200)被当成无字。
    private const int ChannelThreshold = 180;
    private const int MinimumInk = 8;

    public static KeycapProof Capture(ReadOnlySpan<byte> bgra, int stride, int x, int y, int w, int h)
    {
        var bits = new byte[(w * h + 7) / 8];
        var ink = 0;

        for (var row = 0; row < h; row++)
        {
            for (var col = 0; col < w; col++)
            {
                var offset = (y + row) * stride + (x + col) * 4;
                var b = bgra[offset];
                var g = bgra[offset + 1];
                var r = bgra[offset + 2];
                var maxChannel = r >= g ? (r >= b ? r : b) : (g >= b ? g : b);

                if (maxChannel < ChannelThreshold)
                {
                    continue;
                }

                var bit = row * w + col;
                bits[bit / 8] |= (byte)(1 << (bit % 8));
                ink++;
            }
        }

        return new KeycapProof(x, y, w, h, bits, ink);
    }

    public static bool Same(in KeycapProof before, in KeycapProof after)
    {
        if (before.Width != after.Width || before.Height != after.Height
            || before.Bits is null || after.Bits is null
            || before.Bits.Length != after.Bits.Length
            || before.InkCount < MinimumInk || after.InkCount < MinimumInk)
        {
            return false;
        }

        var different = 0;

        for (var i = 0; i < before.Bits.Length; i++)
        {
            different += System.Numerics.BitOperations.PopCount((uint)(before.Bits[i] ^ after.Bits[i]));
        }

        var ink = Math.Max(before.InkCount, after.InkCount);
        return different * 100 <= ink * 12;
    }
}
