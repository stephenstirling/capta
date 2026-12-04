namespace Capta.Editor;

/// <summary>
/// Coarse blocks for the pixelate tool. Each block becomes the average of its pixels; blocks sit on a grid fixed to the
/// image, so overlapping or repeated pixelate marks agree and moving one doesn't leak finer detail.
/// </summary>
public static class Pixelator
{
    /// <summary>
    /// Block size for an image: large enough that text under it can't be read back even on a high-resolution
    /// capture, where letters are many pixels tall.
    /// </summary>
    public static int BlockSizeFor(int width, int height) => Math.Max(12, (int)MathF.Round(MathF.Max(width, height) / 120f));

    /// <summary>The whole image as blocks (BGRA, premultiplied, top-down rows), the same size as the input.</summary>
    public static byte[] Pixelate(byte[] pixels, int width, int height, int block)
    {
        if (pixels.Length != width * height * 4) throw new ArgumentException("Pixel buffer does not match dimensions.", nameof(pixels));
        if (block < 1) throw new ArgumentOutOfRangeException(nameof(block));
        var result = new byte[pixels.Length];
        Parallel.For(0, (height + block - 1) / block, by =>
        {
            var y0 = by * block;
            var y1 = Math.Min(y0 + block, height);
            for (var x0 = 0; x0 < width; x0 += block)
            {
                var x1 = Math.Min(x0 + block, width);
                long b = 0, g = 0, r = 0, a = 0;
                for (var y = y0; y < y1; y++)
                    for (var x = x0; x < x1; x++)
                    {
                        var i = (y * width + x) * 4;
                        b += pixels[i];
                        g += pixels[i + 1];
                        r += pixels[i + 2];
                        a += pixels[i + 3];
                    }
                var count = (y1 - y0) * (x1 - x0);
                var avg = new[] { (byte)(b / count), (byte)(g / count), (byte)(r / count), (byte)(a / count) };
                for (var y = y0; y < y1; y++)
                    for (var x = x0; x < x1; x++)
                        Buffer.BlockCopy(avg, 0, result, (y * width + x) * 4, 4);
            }
        });
        return result;
    }
}
