using System.Runtime.InteropServices.WindowsRuntime;
using System.Text;
using Capta.Capture;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;

namespace Capta.Tests;

/// <summary>
/// Encoded files, decoded again: what an HDR screen showed has to come back as the same colors. The frames are made here as
/// Windows delivers them (linear scRGB half floats, with SDR white at the level of the Windows brightness slider).
/// </summary>
public class ImageEncoderTests
{
    private static ushort Half(double value) => BitConverter.HalfToUInt16Bits((Half)value);

    private static double ToLinear(int value)
    {
        var s = value / 255.0;
        return s <= 0.04045 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
    }

    /// <summary>An HDR screen showing these sRGB colors, captured as the app does it.</summary>
    private static CapturedImage HdrCapture(IReadOnlyList<(int R, int G, int B)> colors, float sdrWhiteNits, HighlightRollOff rollOff = HighlightRollOff.Clip)
    {
        var boost = sdrWhiteNits / 80.0;
        var frame = colors.SelectMany(c => new[] { Half(ToLinear(c.R) * boost), Half(ToLinear(c.G) * boost), Half(ToLinear(c.B) * boost), Half(1) }).ToArray();
        ToneMapper.FramePeaks? peaks = rollOff == HighlightRollOff.Clip ? null : ToneMapper.MeasurePeaks(frame);
        var sdr = ToneMapper.ToSdr(frame, colors.Count, 1, sdrWhiteNits, rollOff, peaks: peaks);
        return new CapturedImage(colors.Count, 1, sdr.Pixels) { HdrPixels = frame, ToneMap = new HdrToneMap(sdrWhiteNits, rollOff, peaks) };
    }

    /// <summary>Every grey, and every level of each primary and secondary color.</summary>
    private static List<(int R, int G, int B)> TestColors() =>
    [
        .. from v in Enumerable.Range(0, 256)
           from mask in Enumerable.Range(1, 7)
           select ((mask & 1) * v, (mask >> 1 & 1) * v, (mask >> 2 & 1) * v),
    ];

    private static async Task<byte[]> Bytes(InMemoryRandomAccessStream stream)
    {
        using var memory = new MemoryStream();
        await stream.GetInputStreamAt(0).AsStreamForRead().CopyToAsync(memory);
        return memory.ToArray();
    }

    private static async Task<List<(int R, int G, int B)>> Decode(byte[] file, ColorManagementMode colors)
    {
        using var stream = new InMemoryRandomAccessStream();
        await stream.WriteAsync(file.AsBuffer());
        stream.Seek(0);
        var decoder = await BitmapDecoder.CreateAsync(stream);
        var data = await decoder.GetPixelDataAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Ignore, new BitmapTransform(), ExifOrientationMode.IgnoreExifOrientation, colors);
        var p = data.DetachPixelData();
        return [.. Enumerable.Range(0, p.Length / 4).Select(i => ((int)p[i * 4 + 2], (int)p[i * 4 + 1], (int)p[i * 4]))];
    }

    private static List<string> Chunks(byte[] png)
    {
        var chunks = new List<string>();
        for (var at = 8; at + 12 <= png.Length;)
        {
            chunks.Add(Encoding.ASCII.GetString(png, at + 4, 4));
            at += 12 + (png[at] << 24 | png[at + 1] << 16 | png[at + 2] << 8 | png[at + 3]);
        }
        return chunks;
    }

    [Theory]
    [InlineData(80)]
    [InlineData(200)]
    [InlineData(240)]
    [InlineData(317.5)]
    [InlineData(480)]
    public async Task APngOfAnHdrScreenHasTheColorsOnScreen(double sdrWhiteNits)
    {
        foreach (var rollOff in Enum.GetValues<HighlightRollOff>())
        {
            var colors = TestColors();
            using var png = await ImageEncoder.EncodePngAsync(HdrCapture(colors, (float)sdrWhiteNits, rollOff));
            var file = await Bytes(png);
            Assert.Equal(colors, await Decode(file, ColorManagementMode.DoNotColorManage));
            // And for an app that reads the file's color tags.
            Assert.Equal(colors, await Decode(file, ColorManagementMode.ColorManageToSRgb));
        }
    }

    [Fact]
    public async Task HdrHighlightsDoNotChangeTheOtherColorsByDefault()
    {
        // The same colors with a large highlight at four times SDR white beside them.
        Assert.Equal(HighlightRollOff.Clip, new CaptureOptions().RollOff);
        var colors = TestColors();
        var highlight = Enumerable.Repeat(Half(12), 400 * 4);
        var frame = HdrCapture(colors, 240).HdrPixels!.Concat(highlight).ToArray();
        using var png = await ImageEncoder.EncodePngAsync(ToneMapper.ToSdr(frame, colors.Count + 400, 1, 240));
        var decoded = await Decode(await Bytes(png), ColorManagementMode.DoNotColorManage);
        Assert.Equal(colors, decoded[..colors.Count]);
        Assert.All(decoded[colors.Count..], c => Assert.Equal((255, 255, 255), c));
    }

    [Fact]
    public async Task ADisplayP3PngOfAnHdrScreenLooksTheSame()
    {
        var colors = TestColors();
        using var png = await ImageEncoder.EncodePngAsync(HdrCapture(colors, 240), target: ColourSpace.DisplayP3);
        var file = await Bytes(png);
        Assert.Contains("iCCP", Chunks(file));
        // Through the profile and back, within the rounding of an 8-bit file. Compared as light: in sRGB levels, a trace
        // of light in a channel that was zero beside a bright one looks like a big step.
        var decoded = await Decode(file, ColorManagementMode.ColorManageToSRgb);
        for (var i = 0; i < colors.Count; i++)
        {
            Assert.Equal(ToLinear(colors[i].R), ToLinear(decoded[i].R), 0.011);
            Assert.Equal(ToLinear(colors[i].G), ToLinear(decoded[i].G), 0.011);
            Assert.Equal(ToLinear(colors[i].B), ToLinear(decoded[i].B), 0.011);
        }
    }

    [Fact]
    public async Task APngSaysItIsSrgbAndCarriesTheDetails()
    {
        using var png = await ImageEncoder.EncodePngAsync(HdrCapture([(1, 2, 3)], 240), "{}");
        var chunks = Chunks(await Bytes(png));
        Assert.Contains("sRGB", chunks);
        Assert.Contains("tEXt", chunks);
        Assert.DoesNotContain("iCCP", chunks);
    }

    [Fact]
    public async Task AChatCopyOfAnHdrScreenHasTheColorsOnScreen()
    {
        var colors = TestColors()[..1500]; // narrower than the chat limit, so nothing is scaled
        var (copy, file) = await ImageEncoder.EncodeForChatAsync(HdrCapture(colors, 240));
        Assert.Equal((1500, 1, false), (copy.Width, copy.Height, copy.IsJpeg));
        Assert.Equal(colors, await Decode(file, ColorManagementMode.DoNotColorManage));
        Assert.Equal(colors, await Decode(file, ColorManagementMode.ColorManageToSRgb));
        Assert.DoesNotContain("tEXt", Chunks(file));
        // A gamma without the sRGB tag makes browsers show dark colors slightly off.
        Assert.True(!Chunks(file).Contains("gAMA") || Chunks(file).Contains("sRGB"), string.Join(" ", Chunks(file)));
    }

    /// <summary>A picture that barely compresses, like a photo with a lot of grain.</summary>
    private static CapturedImage Noise(int width, int height)
    {
        var pixels = new byte[width * height * 4];
        new Random(1).NextBytes(pixels);
        for (var i = 3; i < pixels.Length; i += 4) pixels[i] = 255;
        return new CapturedImage(width, height, pixels);
    }

    [Fact]
    public async Task ABusyCaptureIsAMegabytePngBeforeItIsAJpeg()
    {
        var (png, file) = await ImageEncoder.EncodeForChatAsync(Noise(1000, 700));
        Assert.False(png.IsJpeg);
        Assert.InRange(png.Width, 500, 999);
        Assert.InRange(file.Length, 1, ChatImage.MaxBytes);
        Assert.Equal(0x89, file[0]);

        var (jpeg, jpegFile) = await ImageEncoder.EncodeForChatAsync(Noise(1568, 1568));
        Assert.True(jpeg.IsJpeg);
        Assert.InRange(jpegFile.Length, 1, ChatImage.MaxBytes);
        Assert.Equal([0xFF, 0xD8], jpegFile[..2]);
    }
}
