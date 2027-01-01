namespace Capta.Capture;

/// <summary>A file type in Save As.</summary>
public sealed record SaveFormat(string Name, string Extension);

/// <summary>What Save As offers for a capture, and where a "Save both" HDR original goes.</summary>
public static class SaveFormats
{
    public static readonly SaveFormat Png = new("PNG image", ".png");
    public static readonly SaveFormat JpegXr = new("JPEG XR image (HDR)", ".jxr");

    /// <summary>
    /// The type Save As starts on: always the first, PNG. It has to be given to the dialog, because Windows
    /// otherwise chooses the type itself.
    /// </summary>
    public const int InitialIndex = 0;

    /// <summary>PNG first, always; JPEG XR second, only for a capture that has an HDR original.</summary>
    public static IReadOnlyList<SaveFormat> For(bool hasHdrOriginal) => hasHdrOriginal ? new[] { Png, JpegXr } : new[] { Png };

    public static bool IsJpegXr(string path) =>
        Path.GetExtension(path).Equals(JpegXr.Extension, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The path for the HDR original beside a saved PNG: the same name, or "name (2).jxr" and so on when that is taken.
    /// The Save As dialog only asks about replacing the PNG, so a .jxr already there is never overwritten.
    /// </summary>
    public static string HdrOriginalPath(string pngPath, Func<string, bool> exists)
    {
        var path = Path.ChangeExtension(pngPath, JpegXr.Extension);
        var stem = Path.Combine(Path.GetDirectoryName(pngPath) ?? "", Path.GetFileNameWithoutExtension(pngPath));
        for (var n = 2; exists(path); n++)
            path = $"{stem} ({n}){JpegXr.Extension}";
        return path;
    }
}
