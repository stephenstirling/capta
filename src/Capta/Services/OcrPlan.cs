namespace Capta.Services;

/// <summary>
/// How an image is read by OCR: at what scale, and in how many tiles. Kept apart from the OCR engine so
/// the arithmetic can be tested without Windows.
/// </summary>
public readonly record struct OcrPlan(int Scale, int Columns, int Rows, int TileWidth, int TileHeight)
{
    /// <summary>Images up to this many pixels are read at twice their size (screen text at 100% is small).</summary>
    public const int UpscaleBelowPixels = 8_000_000;

    public int Tiles => Columns * Rows;

    /// <summary>
    /// The scale and tile grid for an image of this size. The engine refuses images with a side longer than
    /// <paramref name="maxDimension"/>, so a bigger one is cut into equal tiles (a word on a tile's edge may
    /// be split).
    /// </summary>
    public static OcrPlan For(int width, int height, int maxDimension)
    {
        var scale = (long)width * height <= UpscaleBelowPixels ? 2 : 1;
        int scaledWidth = width * scale, scaledHeight = height * scale;
        int columns = Math.Max(1, (scaledWidth + maxDimension - 1) / maxDimension);
        int rows = Math.Max(1, (scaledHeight + maxDimension - 1) / maxDimension);
        return new OcrPlan(
            scale, columns, rows,
            (scaledWidth + columns - 1) / columns,
            (scaledHeight + rows - 1) / rows);
    }
}
