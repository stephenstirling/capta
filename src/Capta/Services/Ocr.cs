using Capta.Capture;
using Windows.Graphics;
using Windows.Media.Ocr;

namespace Capta.Services;

/// <summary>On-device text recognition (Windows.Media.Ocr, the user's profile languages).</summary>
public static class Ocr
{
    /// <summary>The recognised text, one line per line, or null if there is none.</summary>
    public static async Task<string?> RecognizeAsync(CapturedImage image)
    {
        var lines = await ReadAsync(image);
        var text = string.Join(Environment.NewLine, lines.Select(l => l.Text));
        return string.IsNullOrWhiteSpace(text) ? null : text;
    }

    /// <summary>Every recognised word with where it is in the image (pixels), line by line.</summary>
    public static async Task<IReadOnlyList<RecognizedLine>> RecognizeWordsAsync(CapturedImage original) =>
        (await ReadAsync(original)).Select(l => l.Words).ToList();

    /// <summary>A line as the engine wrote it, with the words in it. The text keeps the engine's own spacing (it has none between words in Chinese or Japanese).</summary>
    private sealed record ReadLine(string Text, RecognizedLine Words);

    /// <summary>
    /// Reads the image the same way for everything that needs its text, so copying text and saving it with
    /// a capture are as good as checking for personal info. Images bigger than the engine's limit are read
    /// in equal tiles; a word on a tile's edge may be split.
    /// </summary>
    /// <remarks>
    /// Text is read at 2x: at 100% display scaling, Windows OCR splits or drops words in 12-14 px screen
    /// text (an email address read as "jane.doe@example." and "com"). Positions are mapped back.
    /// </remarks>
    private static async Task<List<ReadLine>> ReadAsync(CapturedImage original)
    {
        var engine = OcrEngine.TryCreateFromUserProfileLanguages()
            ?? throw new InvalidOperationException("No OCR language is installed. Add one in Settings > Time & language.");
        var plan = OcrPlan.For(original.Width, original.Height, (int)OcrEngine.MaxImageDimension);
        var scale = plan.Scale;
        var image = scale == 2 ? await Task.Run(original.Upscale2x) : original;

        var lines = new List<ReadLine>();
        for (var row = 0; row < plan.Rows; row++)
        for (var column = 0; column < plan.Columns; column++)
        {
            var (x, y) = (column * plan.TileWidth, row * plan.TileHeight);
            var tile = plan.Tiles == 1 ? image : image.Crop(new RectInt32(x, y, plan.TileWidth, plan.TileHeight));
            using var bitmap = tile.ToSoftwareBitmap();
            var result = await engine.RecognizeAsync(bitmap);
            foreach (var line in result.Lines)
                lines.Add(new ReadLine(line.Text, new RecognizedLine(line.Words
                    .Select(w => new RecognizedWord(w.Text,
                        (x + w.BoundingRect.X) / scale, (y + w.BoundingRect.Y) / scale,
                        w.BoundingRect.Width / scale, w.BoundingRect.Height / scale))
                    .ToList())));
        }
        return lines;
    }
}
