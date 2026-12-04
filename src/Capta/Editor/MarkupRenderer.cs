using System.Numerics;
using Capta.Capture;
using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.Effects;
using Microsoft.Graphics.Canvas.Geometry;
using Microsoft.Graphics.Canvas.Text;
using Stirling.Shared;
using Windows.Foundation;
using Windows.Graphics.DirectX;
using Windows.UI;

namespace Capta.Editor;

/// <summary>
/// Draws a capture and its marks with Win2D, in image pixels. The editor's canvas and <see cref="Export"/> both draw
/// through <see cref="DrawMarks"/>, so what is exported is exactly what was shown, at the capture's full resolution.
/// </summary>
public static class MarkupRenderer
{
    /// <summary>Callout label: text size and padding in DIPs, scaled by the capture's pixels per DIP.</summary>
    public const float TextFontSize = 14;
    private const float TextPadX = 12, TextPadY = 7, TextRadius = 8;

    public const float StepRadius = 15;

    /// <summary>Blur strength in DIPs: strong enough that 14 px interface text can't be read through it.</summary>
    public const float BlurRadius = 12;
    private const float StepRing = 3, StepFontSize = 14;

    private const byte HighlighterAlpha = 0x73; // 45%, as in mockups/Editor.html

    /// <summary>Highlighter strokes are this many times the chosen line width, so one pass covers a line of text.</summary>
    public const float HighlighterWidthFactor = 5;

    private static readonly CanvasStrokeStyle Round = new()
    {
        StartCap = CanvasCapStyle.Round,
        EndCap = CanvasCapStyle.Round,
        LineJoin = CanvasLineJoin.Round,
    };

    private static readonly CanvasStrokeStyle Dashed = new() { DashStyle = CanvasDashStyle.Dash };

    public static Color ToColor(uint argb) =>
        Color.FromArgb((byte)(argb >> 24), (byte)(argb >> 16), (byte)(argb >> 8), (byte)argb);

    public static uint ToArgb(Color c) => (uint)(c.A << 24 | c.R << 16 | c.G << 8 | c.B);

    /// <summary>Dark ink on light colours (amber, white), white ink on dark ones, for text drawn on a mark's colour.</summary>
    public static Color InkOn(uint argb)
    {
        var c = ToColor(argb);
        var luminance = 0.2126 * Linear(c.R) + 0.7152 * Linear(c.G) + 0.0722 * Linear(c.B);
        return luminance > 0.28 ? StirlingColors.OnAccent : StirlingColors.MarkupWhite;

        static double Linear(byte v)
        {
            var s = v / 255.0;
            return s <= 0.04045 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
        }
    }

    /// <summary>Size of a callout label for <paramref name="text"/> (padding included), in image pixels.</summary>
    public static Vector2 MeasureText(ICanvasResourceCreator creator, string text, float fontSize)
    {
        using var layout = TextLayout(creator, text, fontSize);
        var scale = fontSize / TextFontSize;
        var bounds = layout.LayoutBounds;
        return new((float)bounds.Width + TextPadX * 2 * scale, (float)bounds.Height + TextPadY * 2 * scale);
    }

    /// <summary>
    /// Draws every mark. <paramref name="image"/> is the capture, which blur marks blur; <paramref name="pixelated"/>
    /// is the whole capture run through <see cref="Pixelator"/>, which pixelate marks show their part of.
    /// </summary>
    public static void DrawMarks(CanvasDrawingSession ds, MarkupDocument document, CanvasBitmap image, CanvasBitmap pixelated)
    {
        foreach (var mark in document.State.Marks)
            Draw(ds, mark, document, image, pixelated);
    }

    public static void Draw(CanvasDrawingSession ds, Mark mark, MarkupDocument document, CanvasBitmap image, CanvasBitmap pixelated)
    {
        switch (mark)
        {
            case BlurMark b:
            {
                var (x, y, w, h) = b.Rect.ToPixels(document.Width, document.Height);
                if (w == 0 || h == 0) break;
                // Blurs the capture itself, not what earlier marks drew, and samples beyond the area's edges, so its
                // border blends in. Hard borders stop the image's own edges fading to transparent.
                using var blur = new GaussianBlurEffect
                {
                    Source = image,
                    BlurAmount = b.Radius,
                    BorderMode = EffectBorderMode.Hard,
                    Optimization = EffectOptimization.Quality,
                };
                using (ds.CreateLayer(1, new Rect(x, y, w, h))) ds.DrawImage(blur);
                break;
            }
            case PixelateMark p:
            {
                var (x, y, w, h) = p.Rect.ToPixels(document.Width, document.Height);
                if (w == 0 || h == 0) break;
                var area = new Rect(x, y, w, h);
                ds.DrawImage(pixelated, area, area, 1, CanvasImageInterpolation.NearestNeighbor);
                break;
            }
            case StrokeMark s when s.Points.Length > 0:
            {
                var colour = ToColor(s.Colour);
                if (s.Highlighter) colour.A = HighlighterAlpha;
                if (s.Points.Length == 1)
                {
                    ds.FillCircle(s.Points[0], s.Width / 2, colour);
                    break;
                }
                using var builder = new CanvasPathBuilder(ds);
                builder.BeginFigure(s.Points[0]);
                for (var i = 1; i < s.Points.Length; i++) builder.AddLine(s.Points[i]);
                builder.EndFigure(CanvasFigureLoop.Open);
                // One geometry, so a highlighter crossing itself doesn't darken where it overlaps.
                using var geometry = CanvasGeometry.CreatePath(builder);
                ds.DrawGeometry(geometry, colour, s.Width, Round);
                break;
            }
            case ArrowMark a:
                DrawArrow(ds, a);
                break;
            case BoxMark b:
                ds.DrawRoundedRectangle(ToRect(b.Rect), b.Width, b.Width, ToColor(b.Colour), b.Width, Round);
                break;
            case TextMark t:
                DrawText(ds, t);
                break;
            case StepMark step:
                DrawStep(ds, step, document.StepNumber(step));
                break;
        }
    }

    /// <summary>A dashed outline around a selected mark; <paramref name="pixelsPerDip"/> keeps it the same on screen at any zoom.</summary>
    public static void DrawSelection(CanvasDrawingSession ds, Mark mark, float pixelsPerDip)
    {
        var bounds = mark.Bounds.Inflate(5 * pixelsPerDip);
        ds.DrawRectangle(ToRect(bounds), StirlingColors.MarkupSelection, 1.5f * pixelsPerDip, Dashed);
    }

    /// <summary>
    /// The capture with its marks and crop applied, at full resolution. Without changes the capture itself is returned,
    /// HDR original and all; a crop alone keeps the HDR original too. Once there are marks the HDR original is dropped,
    /// because they are drawn in SDR colours.
    /// </summary>
    public static CapturedImage Export(CapturedImage source, MarkupDocument document)
    {
        var state = document.State;
        if (state.IsEmpty) return source;
        var (x, y, w, h) = document.OutputArea;
        if (state.Marks.IsEmpty) return source.Crop(new Windows.Graphics.RectInt32(x, y, w, h));

        var device = CanvasDevice.GetSharedDevice();
        using var image = Bitmap(device, source.Pixels, source.Width, source.Height);
        using var pixelated = Bitmap(device, Pixelator.Pixelate(source.Pixels, source.Width, source.Height,
            Pixelator.BlockSizeFor(source.Width, source.Height)), source.Width, source.Height);
        using var target = new CanvasRenderTarget(device, w, h, 96);
        using (var ds = target.CreateDrawingSession())
        {
            ds.Clear(Color.FromArgb(0, 0, 0, 0));
            ds.Transform = Matrix3x2.CreateTranslation(-x, -y);
            ds.DrawImage(image, 0, 0);
            DrawMarks(ds, document, image, pixelated);
        }
        var pixels = target.GetPixelBytes();
        return source.WithNewSdrPixels(w, h, pixels);
    }

    /// <summary>A premultiplied BGRA bitmap at 96 DPI, so one DIP is one image pixel.</summary>
    public static CanvasBitmap Bitmap(ICanvasResourceCreator creator, byte[] pixels, int width, int height) =>
        CanvasBitmap.CreateFromBytes(creator, pixels, width, height, DirectXPixelFormat.B8G8R8A8UIntNormalized, 96, CanvasAlphaMode.Premultiplied);

    private static void DrawArrow(CanvasDrawingSession ds, ArrowMark a)
    {
        var colour = ToColor(a.Colour);
        var direction = a.To - a.From;
        var length = direction.Length();
        if (length < 0.5f)
        {
            ds.FillCircle(a.From, a.Width / 2, colour);
            return;
        }
        direction /= length;
        var head = MathF.Min(a.HeadLength, length);
        var normal = new Vector2(-direction.Y, direction.X);
        var baseCentre = a.To - direction * head;
        var halfWidth = head * 0.55f;
        // The shaft stops inside the head, so its round cap never pokes through the point.
        ds.DrawLine(a.From, a.To - direction * (head * 0.6f), colour, a.Width, Round);
        using var tip = CanvasGeometry.CreatePolygon(ds, [a.To, baseCentre + normal * halfWidth, baseCentre - normal * halfWidth]);
        ds.FillGeometry(tip, colour);
        ds.DrawGeometry(tip, colour, MathF.Max(1, a.Width / 3), Round); // softens the head's corners
    }

    private static void DrawText(CanvasDrawingSession ds, TextMark t)
    {
        var scale = t.FontSize / TextFontSize;
        var box = new Rect(t.At.X, t.At.Y, t.Size.X, t.Size.Y);
        ds.FillRoundedRectangle(box, TextRadius * scale, TextRadius * scale, ToColor(t.Colour));
        using var layout = TextLayout(ds, t.Text, t.FontSize);
        ds.DrawTextLayout(layout, new Vector2(t.At.X + TextPadX * scale, t.At.Y + TextPadY * scale), InkOn(t.Colour));
    }

    private static void DrawStep(CanvasDrawingSession ds, StepMark s, int number)
    {
        var scale = s.Radius / StepRadius;
        ds.FillCircle(s.Centre, s.Radius + StepRing * scale, StirlingColors.MarkupWhite);
        ds.FillCircle(s.Centre, s.Radius, ToColor(s.Colour));
        using var format = new CanvasTextFormat
        {
            FontFamily = "Segoe UI Variable Text",
            FontSize = StepFontSize * scale,
            FontWeight = Microsoft.UI.Text.FontWeights.ExtraBold,
            HorizontalAlignment = CanvasHorizontalAlignment.Center,
            VerticalAlignment = CanvasVerticalAlignment.Center,
            WordWrapping = CanvasWordWrapping.NoWrap,
        };
        var box = new Rect(s.Centre.X - s.Radius, s.Centre.Y - s.Radius, s.Radius * 2, s.Radius * 2);
        ds.DrawText(number.ToString(), box, InkOn(s.Colour), format);
    }

    private static CanvasTextLayout TextLayout(ICanvasResourceCreator creator, string text, float fontSize)
    {
        using var format = new CanvasTextFormat
        {
            FontFamily = "Segoe UI Variable Text",
            FontSize = fontSize,
            FontWeight = Microsoft.UI.Text.FontWeights.Bold,
            WordWrapping = CanvasWordWrapping.NoWrap,
        };
        // No wrapping, so the requested size only has to be large enough never to clip.
        return new CanvasTextLayout(creator, text.Length == 0 ? " " : text, format, 100_000, 100_000);
    }

    public static Rect ToRect(MarkRect r) => new(r.X, r.Y, r.Width, r.Height);
}
