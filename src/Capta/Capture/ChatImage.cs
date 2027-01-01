namespace Capta.Capture;

/// <summary>What "Copy for chat" put on the clipboard.</summary>
public readonly record struct ChatCopy(int Width, int Height, long Bytes, bool IsJpeg)
{
    /// <summary>"Copied for chat · 1568 × 980 · 412 KB", or "Copied for chat as JPEG · …" when a PNG wouldn't fit.</summary>
    public string Describe() => ChatImage.Describe(Width, Height, Bytes, IsJpeg);
}

/// <summary>
/// The size rules and pixel work for "Copy for chat": a smaller copy of a capture for pasting into
/// AI chats and messaging apps, which downscale (or reject) big images anyway.
/// </summary>
public static class ChatImage
{
    /// <summary>The longest side, in pixels. Larger captures are scaled down to it; smaller ones are left alone.</summary>
    public const int MaxEdge = 1568;

    /// <summary>The biggest copy to make (1 MB, counted as File Explorer does: 1024 × 1024).</summary>
    public const long MaxBytes = 1024 * 1024;

    /// <summary>JPEG quality, in percent, used when no PNG fits.</summary>
    public const int JpegQuality = 85;

    /// <summary>
    /// The sizes to try, in percent of <see cref="ScaledSize"/>. It stops at half: any smaller and the text in a
    /// screenshot can't be read, so a JPEG is the better copy.
    /// </summary>
    private static readonly int[] s_steps = [100, 85, 70, 60, 50];

    /// <summary>The size to copy at: the long edge at most <paramref name="maxEdge"/>, never scaled up, aspect ratio kept.</summary>
    public static (int Width, int Height) ScaledSize(int width, int height, int maxEdge = MaxEdge)
    {
        var longEdge = Math.Max(width, height);
        if (longEdge <= maxEdge) return (width, height);
        var scale = (double)maxEdge / longEdge;
        return (Math.Max(1, (int)Math.Round(width * scale)), Math.Max(1, (int)Math.Round(height * scale)));
    }

    /// <summary>The sizes to try for a capture, largest first.</summary>
    public static IReadOnlyList<(int Width, int Height)> SizesToTry(int width, int height)
    {
        var (w, h) = ScaledSize(width, height);
        return s_steps.Select(percent => (Math.Max(1, (w * percent + 50) / 100), Math.Max(1, (h * percent + 50) / 100))).Distinct().ToArray();
    }

    /// <summary>
    /// Finds the copy to make: the largest PNG that fits in <see cref="MaxBytes"/>. Only when even the smallest PNG is
    /// too big is it a JPEG, again the largest that fits (a JPEG that never fits is copied at the smallest size).
    /// </summary>
    /// <param name="encode">Encodes the capture at a size, as a JPEG if the last argument is true.</param>
    public static async Task<(ChatCopy Copy, byte[] Encoded)> FitAsync(int width, int height, Func<int, int, bool, Task<byte[]>> encode)
    {
        var sizes = SizesToTry(width, height);
        foreach (var jpeg in new[] { false, true })
            for (var i = 0; i < sizes.Count; i++)
            {
                var (w, h) = sizes[i];
                var encoded = await encode(w, h, jpeg);
                if (encoded.Length <= MaxBytes || (jpeg && i == sizes.Count - 1))
                    return (new ChatCopy(w, h, encoded.Length, jpeg), encoded);
            }
        throw new InvalidOperationException("There is always a size to try.");
    }

    /// <summary>Kilobytes as File Explorer shows them (1 KB = 1024 bytes), at least 1.</summary>
    public static string FormatSize(long bytes) => $"{Math.Max(1, (bytes + 512) / 1024)} KB";

    public static string Describe(int width, int height, long bytes, bool isJpeg) =>
        $"Copied for chat{(isJpeg ? " as JPEG" : "")} · {width} × {height} · {FormatSize(bytes)}";

    /// <summary>
    /// Scales premultiplied BGRA pixels down by averaging the source pixels under each new pixel. A source pixel
    /// that straddles two new ones counts towards each by how much of it they cover, so text stays even at any
    /// size. Returns <paramref name="bgra"/> itself when the size doesn't change.
    /// </summary>
    public static byte[] Downscale(byte[] bgra, int width, int height, int newWidth, int newHeight)
    {
        if (newWidth > width || newHeight > height)
            throw new ArgumentException("Copy for chat never scales up.");
        if (bgra.Length != width * height * 4)
            throw new ArgumentException("Pixel buffer does not match dimensions.", nameof(bgra));
        if (newWidth == width && newHeight == height) return bgra;

        var output = new byte[newWidth * newHeight * 4];
        var total = (long)width * height; // the weights under one new pixel add up to this
        Parallel.For(0, newHeight, y =>
        {
            // In units where a source row is newHeight tall, and so a new row is height tall (columns likewise).
            long top = (long)y * height, bottom = top + height;
            for (var x = 0; x < newWidth; x++)
            {
                long left = (long)x * width, right = left + width;
                long b = 0, g = 0, r = 0, a = 0;
                for (var sy = top / newHeight; sy * newHeight < bottom; sy++)
                {
                    var rowWeight = Math.Min(bottom, (sy + 1) * newHeight) - Math.Max(top, sy * newHeight);
                    for (var sx = left / newWidth; sx * newWidth < right; sx++)
                    {
                        var weight = rowWeight * (Math.Min(right, (sx + 1) * newWidth) - Math.Max(left, sx * newWidth));
                        var i = (int)(sy * width + sx) * 4;
                        b += bgra[i] * weight;
                        g += bgra[i + 1] * weight;
                        r += bgra[i + 2] * weight;
                        a += bgra[i + 3] * weight;
                    }
                }
                var o = (y * newWidth + x) * 4;
                output[o] = (byte)((b + total / 2) / total);
                output[o + 1] = (byte)((g + total / 2) / total);
                output[o + 2] = (byte)((r + total / 2) / total);
                output[o + 3] = (byte)((a + total / 2) / total);
            }
        });
        return output;
    }

    /// <summary>
    /// Premultiplied BGRA composited onto white, fully opaque: JPEG has no alpha, so transparent
    /// areas (freeform shapes, window corners) become white rather than black.
    /// </summary>
    public static byte[] FlattenOnWhite(byte[] bgra)
    {
        var output = new byte[bgra.Length];
        for (var i = 0; i < bgra.Length; i += 4)
        {
            var behind = 255 - bgra[i + 3]; // how much white shows through
            output[i] = (byte)Math.Min(255, bgra[i] + behind);
            output[i + 1] = (byte)Math.Min(255, bgra[i + 1] + behind);
            output[i + 2] = (byte)Math.Min(255, bgra[i + 2] + behind);
            output[i + 3] = 255;
        }
        return output;
    }
}
