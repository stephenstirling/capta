using Windows.UI;

namespace Stirling.Shared;

/// <summary>
/// Brand colours for code paths that draw outside XAML (overlays, bitmaps).
/// Mirrors tokens in Themes/Colors.xaml; prefer the XAML brushes wherever possible.
/// </summary>
public static class StirlingColors
{
    /// <summary>CaptaAccentColor.</summary>
    public static readonly Color Accent = Color.FromArgb(0xFF, 0xFF, 0xB5, 0x47);

    /// <summary>CaptaAccentTextColor in the light theme (amber is too light for text on white).</summary>
    public static readonly Color AccentTextLight = Color.FromArgb(0xFF, 0x8C, 0x64, 0x27);

    /// <summary>CaptaOnAccentColor: text and icons drawn on the accent.</summary>
    public static readonly Color OnAccent = Color.FromArgb(0xFF, 0x1A, 0x12, 0x06);

    /// <summary>
    /// Drop-shadow colour. The mockups use black, but pure black is see-through in the
    /// "sheet of glass" transparent windows, so this is a near-black that survives.
    /// </summary>
    public static readonly Color Shadow = Color.FromArgb(0xFF, 0x1A, 0x1B, 0x1F);

    /// <summary>CaptaScrimColor: capture-overlay dim, rgba(5,6,8,0.62).</summary>
    public static readonly Color Scrim = Color.FromArgb(0x9E, 0x05, 0x06, 0x08);

    /// <summary>CaptaMarkupRedColor: the editor's second mark colour (the first is <see cref="Accent"/>).</summary>
    public static readonly Color MarkupRed = Color.FromArgb(0xFF, 0xFF, 0x6B, 0x4A);

    /// <summary>CaptaMarkupBlueColor: the editor's third mark colour.</summary>
    public static readonly Color MarkupBlue = Color.FromArgb(0xFF, 0x4D, 0xA3, 0xFF);

    /// <summary>CaptaMarkupWhiteColor: the editor's fourth mark colour, the ring around numbered steps and light ink on dark marks.</summary>
    public static readonly Color MarkupWhite = Color.FromArgb(0xFF, 0xF5, 0xF5, 0xF5);

    /// <summary>CaptaMarkupSelectionColor: the dashed outline around the selected mark (mockups/Editor.html).</summary>
    public static readonly Color MarkupSelection = Color.FromArgb(0xFF, 0x4D, 0xA3, 0xFF);

    /// <summary>CaptaCanvasDotColor: the dot grid behind the image in the editor.</summary>
    public static readonly Color CanvasDotDark = Color.FromArgb(0xFF, 0x22, 0x26, 0x2C);

    /// <summary>CaptaCanvasDotColor in the light theme.</summary>
    public static readonly Color CanvasDotLight = Color.FromArgb(0xFF, 0xD3, 0xD7, 0xDD);

    /// <summary>Pack URI for merging the theme into an app's resources.</summary>
    public const string ThemeUri = "ms-appx:///Stirling.Shared/Themes/Colors.xaml";
}
