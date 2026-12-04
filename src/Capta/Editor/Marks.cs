using System.Collections.Immutable;
using System.Numerics;

namespace Capta.Editor;

/// <summary>An axis-aligned rectangle in image pixels; width and height are never negative.</summary>
public readonly record struct MarkRect(float X, float Y, float Width, float Height)
{
    public float Right => X + Width;
    public float Bottom => Y + Height;
    public Vector2 Centre => new(X + Width / 2, Y + Height / 2);

    /// <summary>The rectangle between two corners, in either order.</summary>
    public static MarkRect FromCorners(Vector2 a, Vector2 b) =>
        new(MathF.Min(a.X, b.X), MathF.Min(a.Y, b.Y), MathF.Abs(a.X - b.X), MathF.Abs(a.Y - b.Y));

    public bool Contains(Vector2 p) => p.X >= X && p.X <= Right && p.Y >= Y && p.Y <= Bottom;

    public MarkRect Inflate(float by) => new(X - by, Y - by, Width + by * 2, Height + by * 2);

    public MarkRect Offset(Vector2 by) => this with { X = X + by.X, Y = Y + by.Y };

    /// <summary>The overlap with <paramref name="other"/>; empty (zero size) when they don't overlap.</summary>
    public MarkRect Intersect(MarkRect other)
    {
        var x = MathF.Max(X, other.X);
        var y = MathF.Max(Y, other.Y);
        var r = MathF.Min(Right, other.Right);
        var b = MathF.Min(Bottom, other.Bottom);
        return r <= x || b <= y ? new(x, y, 0, 0) : new(x, y, r - x, b - y);
    }

    /// <summary>Whole pixels covering this rectangle, kept inside a <paramref name="width"/> × <paramref name="height"/> image.</summary>
    public (int X, int Y, int Width, int Height) ToPixels(int width, int height)
    {
        var x0 = Math.Clamp((int)MathF.Floor(X), 0, width);
        var y0 = Math.Clamp((int)MathF.Floor(Y), 0, height);
        var x1 = Math.Clamp((int)MathF.Ceiling(Right), x0, width);
        var y1 = Math.Clamp((int)MathF.Ceiling(Bottom), y0, height);
        return (x0, y0, x1 - x0, y1 - y0);
    }
}

/// <summary>
/// One annotation on a capture. Positions and sizes are in image pixels, so a mark lands on the same pixels in the
/// editor and in the exported image at any zoom. Colours are ARGB.
/// </summary>
public abstract record Mark
{
    /// <summary>The area a click selects the mark by, before the hit tolerance is added.</summary>
    public abstract MarkRect Bounds { get; }

    public abstract Mark Offset(Vector2 by);

    /// <summary>Distance from <paramref name="p"/> to the mark's ink; 0 inside a filled mark.</summary>
    public abstract float DistanceTo(Vector2 p);
}

/// <summary>Pen or highlighter: a freehand line through the points.</summary>
public sealed record StrokeMark(ImmutableArray<Vector2> Points, uint Colour, float Width, bool Highlighter) : Mark
{
    public override MarkRect Bounds
    {
        get
        {
            if (Points.IsEmpty) return default;
            var min = Points[0];
            var max = Points[0];
            foreach (var p in Points)
            {
                min = Vector2.Min(min, p);
                max = Vector2.Max(max, p);
            }
            return MarkRect.FromCorners(min, max).Inflate(Width / 2);
        }
    }

    public override Mark Offset(Vector2 by) => this with { Points = [.. Points.Select(p => p + by)] };

    public override float DistanceTo(Vector2 p)
    {
        if (Points.Length == 1) return MathF.Max(0, Vector2.Distance(p, Points[0]) - Width / 2);
        var best = float.MaxValue;
        for (var i = 1; i < Points.Length; i++)
            best = MathF.Min(best, MarkGeometry.DistanceToSegment(p, Points[i - 1], Points[i]));
        return MathF.Max(0, best - Width / 2);
    }
}

public sealed record ArrowMark(Vector2 From, Vector2 To, uint Colour, float Width) : Mark
{
    /// <summary>Length of the arrowhead along the shaft: grows with the line so thick arrows keep their shape.</summary>
    public float HeadLength => MathF.Max(Width * 4, 12);

    public override MarkRect Bounds => MarkRect.FromCorners(From, To).Inflate(HeadLength / 2);

    public override Mark Offset(Vector2 by) => this with { From = From + by, To = To + by };

    public override float DistanceTo(Vector2 p) => MathF.Max(0, MarkGeometry.DistanceToSegment(p, From, To) - Width / 2);
}

/// <summary>An outlined rectangle; only its outline selects it, so marks inside it stay clickable.</summary>
public sealed record BoxMark(MarkRect Rect, uint Colour, float Width) : Mark
{
    public override MarkRect Bounds => Rect.Inflate(Width / 2);

    public override Mark Offset(Vector2 by) => this with { Rect = Rect.Offset(by) };

    public override float DistanceTo(Vector2 p)
    {
        var r = Rect;
        Vector2 a = new(r.X, r.Y), b = new(r.Right, r.Y), c = new(r.Right, r.Bottom), d = new(r.X, r.Bottom);
        var edge = MathF.Min(MathF.Min(MarkGeometry.DistanceToSegment(p, a, b), MarkGeometry.DistanceToSegment(p, b, c)),
            MathF.Min(MarkGeometry.DistanceToSegment(p, c, d), MarkGeometry.DistanceToSegment(p, d, a)));
        return MathF.Max(0, edge - Width / 2);
    }
}

/// <summary>
/// A text callout: the text on a filled label in <paramref name="Colour"/>. <paramref name="Size"/> is the label's
/// measured size, set by whoever lays the text out, so the model can hit-test without a text engine.
/// </summary>
public sealed record TextMark(Vector2 At, string Text, uint Colour, float FontSize, Vector2 Size) : Mark
{
    public override MarkRect Bounds => new(At.X, At.Y, Size.X, Size.Y);

    public override Mark Offset(Vector2 by) => this with { At = At + by };

    public override float DistanceTo(Vector2 p) => MarkGeometry.DistanceToRect(p, Bounds);
}

/// <summary>A numbered circle. Its number isn't stored: it is its place among the steps, so deleting one renumbers the rest.</summary>
public sealed record StepMark(Vector2 Centre, uint Colour, float Radius) : Mark
{
    public override MarkRect Bounds => new(Centre.X - Radius, Centre.Y - Radius, Radius * 2, Radius * 2);

    public override Mark Offset(Vector2 by) => this with { Centre = Centre + by };

    public override float DistanceTo(Vector2 p) => MathF.Max(0, Vector2.Distance(p, Centre) - Radius);
}

/// <summary>An area shown as coarse blocks, so text under it can't be read.</summary>
public sealed record PixelateMark(MarkRect Rect) : Mark
{
    public override MarkRect Bounds => Rect;

    public override Mark Offset(Vector2 by) => this with { Rect = Rect.Offset(by) };

    public override float DistanceTo(Vector2 p) => MarkGeometry.DistanceToRect(p, Rect);
}

/// <summary>
/// An area shown blurred. Softer-looking than <see cref="PixelateMark"/>, but a light blur can leave large text
/// legible, so <paramref name="Radius"/> (the blur's standard deviation, in image pixels) is kept strong.
/// </summary>
public sealed record BlurMark(MarkRect Rect, float Radius) : Mark
{
    public override MarkRect Bounds => Rect;

    public override Mark Offset(Vector2 by) => this with { Rect = Rect.Offset(by) };

    public override float DistanceTo(Vector2 p) => MarkGeometry.DistanceToRect(p, Rect);
}

public static class MarkGeometry
{
    public static float DistanceToSegment(Vector2 p, Vector2 a, Vector2 b)
    {
        var ab = b - a;
        var lengthSquared = ab.LengthSquared();
        if (lengthSquared == 0) return Vector2.Distance(p, a);
        var t = Math.Clamp(Vector2.Dot(p - a, ab) / lengthSquared, 0, 1);
        return Vector2.Distance(p, a + ab * t);
    }

    /// <summary>0 inside the rectangle, otherwise the distance to its nearest edge.</summary>
    public static float DistanceToRect(Vector2 p, MarkRect r)
    {
        var dx = MathF.Max(MathF.Max(r.X - p.X, 0), p.X - r.Right);
        var dy = MathF.Max(MathF.Max(r.Y - p.Y, 0), p.Y - r.Bottom);
        return MathF.Sqrt(dx * dx + dy * dy);
    }

    /// <summary>
    /// Snaps the line from <paramref name="from"/> to <paramref name="to"/> to the nearest multiple of 45°, keeping its
    /// length (Shift while drawing an arrow).
    /// </summary>
    public static Vector2 Snap45(Vector2 from, Vector2 to)
    {
        var d = to - from;
        var length = d.Length();
        if (length == 0) return to;
        var step = MathF.PI / 4;
        var angle = MathF.Round(MathF.Atan2(d.Y, d.X) / step) * step;
        return from + new Vector2(MathF.Cos(angle), MathF.Sin(angle)) * length;
    }

    /// <summary>The square with a corner at <paramref name="anchor"/> reaching towards <paramref name="to"/> (Shift while drawing a box).</summary>
    public static Vector2 Square(Vector2 anchor, Vector2 to)
    {
        var d = to - anchor;
        var side = MathF.Max(MathF.Abs(d.X), MathF.Abs(d.Y));
        return anchor + new Vector2(MathF.CopySign(side, d.X == 0 ? 1 : d.X), MathF.CopySign(side, d.Y == 0 ? 1 : d.Y));
    }
}
