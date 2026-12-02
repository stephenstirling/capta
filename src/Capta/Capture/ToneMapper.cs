using System.Runtime.CompilerServices;

namespace Capta.Capture;

/// <summary>
/// Converts FP16 scRGB captures (linear, Rec.709 primaries, 1.0 = 80 nits) to 8-bit sRGB, or to
/// Display P3 for saved files (keeping wide-gamut colours that sRGB would clip).
/// </summary>
/// <remarks>
/// SDR white on an HDR display sits at the SDR white level, not 80 nits, so pixels are first
/// scaled by 80 / SDR white. A capture with nothing brighter than SDR white then maps exactly
/// (UI white stays #FFFFFF) whatever the roll-off. When there are highlights:
/// <list type="bullet">
/// <item>Clip divides the pixel by its largest channel, keeping hue.</item>
/// <item>Balanced and Soft compress everything above a knee into the space below SDR white with
/// an extended Reinhard curve whose white point is the frame's peak, applied to the largest
/// channel so hue is kept. The peak is the brightest pixel, ignoring the brightest 0.1% of pixels:
/// a speck of specular highlight would otherwise dim everything else (UI white included), and
/// those few pixels clip instead.</item>
/// </list>
/// Display P3 converts the linear values to P3 primaries first (scRGB holds colours outside
/// Rec.709 as negative components); both spaces use the sRGB tone curve. A crop mapped again later
/// passes the whole frame's <see cref="FramePeaks"/>, so its highlights match the first mapping.
/// </remarks>
public static class ToneMapper
{
    private const float ScRgbReferenceNits = 80f;
    private const int SrgbLutSize = 65536;

    /// <summary>The share of a frame's pixels that may be brighter than its measured peak (they clip).</summary>
    private const double OutlierShare = 0.001;

    // Peaks are found from a histogram with 32 buckets per octave (the float's exponent and top five mantissa bits),
    // from 2^-8 to 2^17 scRGB; half floats top out at 65504. Each bucket also keeps its brightest value, so the
    // answer is an actual pixel value (UI white stays exactly 1.0) and not a bucket edge.
    private const int MantissaBits = 5;
    private const int BucketShift = 23 - MantissaBits;
    private const int LowestBucketKey = (127 - 8) << MantissaBits;
    private const int BucketCount = (8 + 17) * (1 << MantissaBits) + 1;

    private static readonly float[] s_halfToFloat = BuildHalfLut();
    private static readonly byte[] s_linearToSrgb = BuildSrgbLut();

    /// <summary>
    /// A frame's peak channel value in scRGB units (1.0 = 80 nits), in each output space: its brightest value,
    /// leaving out the brightest <see cref="OutlierShare"/> of pixels. Small frames have none to leave out.
    /// </summary>
    public readonly record struct FramePeaks(float Rec709, float DisplayP3);

    /// <param name="peaks">The frame's peaks when it's a crop of a larger frame; measured here if null.</param>
    /// <param name="keepAlpha">
    /// Carry the frame's alpha (a window capture's rounded corners are transparent) instead of making
    /// every pixel opaque. The frame is premultiplied, so colours are un-premultiplied before the tone
    /// curve and premultiplied again in the 8-bit result.
    /// </param>
    public static CapturedImage ToSdr(ushort[] rgbaHalf, int width, int height, float sdrWhiteLevelNits,
        HighlightRollOff rollOff = HighlightRollOff.Clip, ColourSpace target = ColourSpace.Srgb, FramePeaks? peaks = null,
        bool keepAlpha = false)
    {
        var toP3 = target == ColourSpace.DisplayP3;
        var scale = ScRgbReferenceNits / MathF.Max(sdrWhiteLevelNits, 1f);
        var knee = rollOff switch
        {
            HighlightRollOff.Soft => 0.6f,
            HighlightRollOff.Balanced => 0.8f,
            _ => 1f,
        };

        // Only compress when the frame actually has highlights; otherwise SDR stays exact.
        var peak = 1f;
        if (knee < 1f)
        {
            var measured = peaks ?? MeasurePeaks(rgbaHalf);
            peak = (toP3 ? measured.DisplayP3 : measured.Rec709) * scale;
        }
        var compress = peak > 1.001f;
        var whiteT = compress ? (peak - knee) / (1 - knee) : 1f;

        var output = new byte[width * height * 4];
        Parallel.For(0, height, y =>
        {
            var src = rgbaHalf.AsSpan(y * width * 4, width * 4);
            var dst = output.AsSpan(y * width * 4, width * 4);
            for (var x = 0; x < width; x++)
            {
                var i = x * 4;
                var alpha = keepAlpha ? Math.Clamp(s_halfToFloat[src[i + 3]], 0f, 1f) : 1f;
                if (alpha <= 0f)
                {
                    dst.Slice(i, 4).Clear(); // fully transparent: premultiplied zero
                    continue;
                }
                var r = s_halfToFloat[src[i]] * scale / alpha;
                var g = s_halfToFloat[src[i + 1]] * scale / alpha;
                var b = s_halfToFloat[src[i + 2]] * scale / alpha;
                if (toP3) ToDisplayP3(ref r, ref g, ref b);
                r = MathF.Max(r, 0f);
                g = MathF.Max(g, 0f);
                b = MathF.Max(b, 0f);

                var m = MathF.Max(r, MathF.Max(g, b));
                if (compress && m > knee)
                {
                    var t = (m - knee) / (1 - knee);
                    var curved = t * (1 + t / (whiteT * whiteT)) / (1 + t);
                    var k = (knee + (1 - knee) * MathF.Min(curved, 1f)) / m;
                    r *= k; g *= k; b *= k;
                }
                else if (m > 1f)
                {
                    var k = 1f / m;
                    r *= k; g *= k; b *= k;
                }

                if (alpha < 1f)
                {
                    dst[i] = (byte)MathF.Round(Encode(b) * alpha);
                    dst[i + 1] = (byte)MathF.Round(Encode(g) * alpha);
                    dst[i + 2] = (byte)MathF.Round(Encode(r) * alpha);
                    dst[i + 3] = (byte)MathF.Round(alpha * 255f);
                }
                else
                {
                    dst[i] = Encode(b);
                    dst[i + 1] = Encode(g);
                    dst[i + 2] = Encode(r);
                    dst[i + 3] = 0xFF;
                }
            }
        });

        return new CapturedImage(width, height, output) { HasTransparency = keepAlpha && HasTransparentPixel(output) };
    }

    private static bool HasTransparentPixel(byte[] bgra)
    {
        for (var i = 3; i < bgra.Length; i += 4)
            if (bgra[i] != 0xFF) return true;
        return false;
    }

    /// <summary>
    /// The frame's peak channel value, in Rec.709 and in Display P3: the brightest value once the brightest 0.1% of
    /// pixels are set aside. A frame small enough to have no pixels to set aside gets its exact brightest value.
    /// </summary>
    public static FramePeaks MeasurePeaks(ushort[] rgbaHalf)
    {
        var parts = Environment.ProcessorCount;
        var rec709 = new PeakHistogram[parts];
        var p3 = new PeakHistogram[parts];
        var pixels = rgbaHalf.Length / 4;
        Parallel.For(0, parts, part =>
        {
            var start = (int)((long)pixels * part / parts);
            var end = (int)((long)pixels * (part + 1) / parts);
            var local709 = new PeakHistogram();
            var localP3 = new PeakHistogram();
            for (var p = start; p < end; p++)
            {
                var i = p * 4;
                float r = s_halfToFloat[rgbaHalf[i]], g = s_halfToFloat[rgbaHalf[i + 1]], b = s_halfToFloat[rgbaHalf[i + 2]];
                local709.Add(MathF.Max(r, MathF.Max(g, b)));
                ToDisplayP3(ref r, ref g, ref b);
                localP3.Add(MathF.Max(r, MathF.Max(g, b)));
            }
            rec709[part] = local709;
            p3[part] = localP3;
        });
        var allowed = (long)(pixels * OutlierShare);
        return new FramePeaks(PeakOf(rec709, allowed), PeakOf(p3, allowed));
    }

    /// <summary>The brightest value in the bucket holding the (allowed + 1)th brightest pixel.</summary>
    private static float PeakOf(PeakHistogram[] parts, long allowed)
    {
        var counts = new long[BucketCount];
        var highest = new float[BucketCount];
        foreach (var part in parts)
            for (var i = 0; i < BucketCount; i++)
            {
                counts[i] += part.Counts[i];
                highest[i] = MathF.Max(highest[i], part.Highest[i]);
            }

        long brighter = 0;
        for (var i = BucketCount - 1; i >= 0; i--)
        {
            if (brighter + counts[i] > allowed) return highest[i];
            brighter += counts[i];
        }
        return 0f;
    }

    /// <summary>How many pixels have their brightest channel in each bucket, and the brightest value seen in each.</summary>
    private sealed class PeakHistogram
    {
        public readonly int[] Counts = new int[BucketCount];
        public readonly float[] Highest = new float[BucketCount];

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void Add(float value)
        {
            if (value <= 0f)
            {
                Counts[0]++; // black, or outside the gamut in every channel: never the peak
                return;
            }
            var bucket = Math.Clamp((int)(BitConverter.SingleToUInt32Bits(value) >> BucketShift) - LowestBucketKey, 0, BucketCount - 1);
            Counts[bucket]++;
            if (value > Highest[bucket]) Highest[bucket] = value;
        }
    }

    /// <summary>Linear Rec.709 to Display P3 (D65); from tools/generate_display_p3_icc.py.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void ToDisplayP3(ref float r, ref float g, ref float b) =>
        (r, g, b) = (0.8224620f * r + 0.1775380f * g,
            0.0331942f * r + 0.9668058f * g,
            0.0170826f * r + 0.0723974f * g + 0.9105199f * b);

    private static byte Encode(float linear) =>
        s_linearToSrgb[(int)(MathF.Min(linear, 1f) * (SrgbLutSize - 1) + 0.5f)];

    private static float[] BuildHalfLut()
    {
        var lut = new float[65536];
        for (var i = 0; i < lut.Length; i++)
        {
            var f = (float)BitConverter.UInt16BitsToHalf((ushort)i);
            // +Inf is a pixel that overflowed: as bright as it gets, not black. NaN and -Inf are nothing.
            lut[i] = float.IsFinite(f) ? f : float.IsPositiveInfinity(f) ? (float)Half.MaxValue : 0f;
        }
        return lut;
    }

    private static byte[] BuildSrgbLut()
    {
        var lut = new byte[SrgbLutSize];
        for (var i = 0; i < lut.Length; i++)
        {
            var l = i / (double)(SrgbLutSize - 1);
            var s = l <= 0.0031308 ? 12.92 * l : 1.055 * Math.Pow(l, 1 / 2.4) - 0.055;
            lut[i] = (byte)Math.Clamp((int)Math.Round(s * 255), 0, 255);
        }
        return lut;
    }
}
