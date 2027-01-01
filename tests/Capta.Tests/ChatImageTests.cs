using Capta.Capture;

namespace Capta.Tests;

public class ChatImageTests
{
    [Theory]
    [InlineData(4000, 2500, 1568, 980)]   // landscape: the width is the long edge
    [InlineData(1000, 3000, 523, 1568)]   // portrait: the height is the long edge (1000 × 1568 / 3000 = 522.7)
    [InlineData(3840, 2160, 1568, 882)]
    [InlineData(1569, 1569, 1568, 1568)]  // just over: square
    [InlineData(5000, 10, 1568, 3)]       // extreme ratios keep at least one pixel
    [InlineData(10_000, 1, 1568, 1)]
    public void ScalesTheLongEdgeDownToTheLimit(int width, int height, int expectedWidth, int expectedHeight) =>
        Assert.Equal((expectedWidth, expectedHeight), ChatImage.ScaledSize(width, height));

    [Theory]
    [InlineData(1568, 1000)]  // exactly the limit
    [InlineData(800, 600)]
    [InlineData(1, 1)]
    [InlineData(1568, 1568)]
    public void NeverScalesUp(int width, int height) =>
        Assert.Equal((width, height), ChatImage.ScaledSize(width, height));

    [Fact]
    public void TheLimitCanBeChanged() =>
        Assert.Equal((1000, 500), ChatImage.ScaledSize(2000, 1000, maxEdge: 1000));

    /// <summary>Runs the fit with made-up sizes: PNG and JPEG bytes per pixel. Also returns what was tried, in order.</summary>
    private static async Task<(ChatCopy Copy, List<(int Width, int Height, bool Jpeg)> Tried)> Fit(int width, int height, double png, double jpeg)
    {
        var tried = new List<(int, int, bool)>();
        var (copy, encoded) = await ChatImage.FitAsync(width, height, (w, h, asJpeg) =>
        {
            tried.Add((w, h, asJpeg));
            return Task.FromResult(new byte[(int)(w * h * (asJpeg ? jpeg : png))]);
        });
        Assert.Equal(encoded.Length, copy.Bytes);
        return (copy, tried);
    }

    [Fact]
    public async Task APngThatFitsIsCopiedAtFullChatSize()
    {
        var (copy, tried) = await Fit(3840, 2160, png: 0.3, jpeg: 0.1);
        Assert.Equal((1568, 882, false), (copy.Width, copy.Height, copy.IsJpeg));
        Assert.Single(tried);
    }

    [Fact]
    public async Task APngOfExactlyOneMegabyteFits()
    {
        var (copy, _) = await Fit(1024, 1024, png: 1, jpeg: 0.1);
        Assert.Equal((1024, 1024, false), (copy.Width, copy.Height, copy.IsJpeg));
    }

    [Fact]
    public async Task APngThatIsTooBigIsMadeSmallerAndStaysAPng()
    {
        // 1.5 bytes a pixel: 2 MB at 1568 × 882 and 1.4 MB at 85%, but under 1 MB at 70%.
        var (copy, tried) = await Fit(3840, 2160, png: 1.5, jpeg: 0.1);
        Assert.Equal((1098, 617, false), (copy.Width, copy.Height, copy.IsJpeg));
        Assert.DoesNotContain(tried, t => t.Jpeg);
        Assert.InRange(copy.Bytes, 1, ChatImage.MaxBytes);
    }

    [Fact]
    public async Task AJpegIsUsedOnlyAfterEveryPngSizeIsTooBig()
    {
        var (copy, tried) = await Fit(3000, 3000, png: 3, jpeg: 0.3);
        Assert.Equal((1568, 1568, true), (copy.Width, copy.Height, copy.IsJpeg));
        Assert.Equal(ChatImage.SizesToTry(3000, 3000).Select(s => (s.Width, s.Height, false)).Append((1568, 1568, true)), tried);
    }

    [Fact]
    public async Task AJpegIsMadeSmallerTooIfItNeedsToBe()
    {
        var (copy, _) = await Fit(3000, 3000, png: 3, jpeg: 0.5);
        Assert.True(copy.IsJpeg);
        Assert.Equal(1333, copy.Width);
        Assert.InRange(copy.Bytes, 1, ChatImage.MaxBytes);
    }

    [Fact]
    public async Task SomethingIsCopiedEvenWhenNothingFits()
    {
        var (copy, _) = await Fit(3000, 3000, png: 4, jpeg: 4);
        Assert.Equal((784, 784, true), (copy.Width, copy.Height, copy.IsJpeg));
    }

    [Fact]
    public void SizesGoDownToHalfAndKeepAtLeastOnePixel()
    {
        Assert.Equal([(1000, 500), (850, 425), (700, 350), (600, 300), (500, 250)], ChatImage.SizesToTry(1000, 500));
        Assert.Equal([(1, 1)], ChatImage.SizesToTry(1, 1));
    }

    [Fact]
    public void QualityIs85() => Assert.Equal(85, ChatImage.JpegQuality);

    [Theory]
    [InlineData(412 * 1024, "412 KB")]
    [InlineData(412 * 1024 + 511, "412 KB")]
    [InlineData(412 * 1024 + 512, "413 KB")]
    [InlineData(100, "1 KB")]
    [InlineData(0, "1 KB")]
    public void FormatsSizesInKilobytes(long bytes, string expected) =>
        Assert.Equal(expected, ChatImage.FormatSize(bytes));

    [Fact]
    public void TheToastReadsLikeTheDesign() =>
        Assert.Equal("Copied for chat · 1568 × 980 · 412 KB", new ChatCopy(1568, 980, 412 * 1024, IsJpeg: false).Describe());

    [Fact]
    public void TheMessageSaysWhenItIsAJpeg() =>
        Assert.Equal("Copied for chat as JPEG · 1568 × 1568 · 812 KB", new ChatCopy(1568, 1568, 812 * 1024, IsJpeg: true).Describe());

    [Fact]
    public void DownscaleSharesAPixelThatStraddlesTwo()
    {
        // 3 pixels to 2: the middle one counts half towards each side.
        var scaled = ChatImage.Downscale([0, 0, 0, 255, 120, 120, 120, 255, 240, 240, 240, 255], 3, 1, 2, 1);
        Assert.Equal(new byte[] { 40, 40, 40, 255, 200, 200, 200, 255 }, scaled);
    }

    [Fact]
    public void DownscaleAveragesEachBlock()
    {
        // 4 × 2, scaled to 2 × 1: each new pixel is the mean of a 2 × 2 block.
        byte[] pixels =
        [
            0, 0, 0, 255, 100, 100, 100, 255, 200, 40, 0, 255, 200, 40, 0, 255,
            100, 100, 100, 255, 200, 200, 200, 255, 200, 40, 0, 255, 200, 40, 0, 255,
        ];
        var scaled = ChatImage.Downscale(pixels, 4, 2, 2, 1);
        Assert.Equal(new byte[] { 100, 100, 100, 255, 200, 40, 0, 255 }, scaled);
    }

    [Fact]
    public void DownscaleKeepsAFlatImageFlat()
    {
        var pixels = new byte[30 * 20 * 4];
        for (var i = 0; i < pixels.Length; i += 4) (pixels[i], pixels[i + 1], pixels[i + 2], pixels[i + 3]) = (10, 120, 250, 255);
        var scaled = ChatImage.Downscale(pixels, 30, 20, 7, 5);
        Assert.Equal(7 * 5 * 4, scaled.Length);
        for (var i = 0; i < scaled.Length; i += 4)
            Assert.Equal(new byte[] { 10, 120, 250, 255 }, scaled[i..(i + 4)]);
    }

    [Fact]
    public void DownscaleAveragesAlphaToo()
    {
        // One opaque white pixel and one transparent one (premultiplied zero) average to half alpha.
        var scaled = ChatImage.Downscale([255, 255, 255, 255, 0, 0, 0, 0], 2, 1, 1, 1);
        Assert.Equal(new byte[] { 128, 128, 128, 128 }, scaled);
    }

    [Fact]
    public void DownscaleLeavesAnUnchangedSizeAlone()
    {
        var pixels = new byte[16];
        Assert.Same(pixels, ChatImage.Downscale(pixels, 2, 2, 2, 2));
    }

    [Fact]
    public void DownscaleRefusesToScaleUp() =>
        Assert.Throws<ArgumentException>(() => ChatImage.Downscale(new byte[16], 2, 2, 4, 4));

    [Fact]
    public void FlatteningPutsTransparentAreasOnWhite()
    {
        // Opaque red stays; transparent becomes white; half-transparent black (premultiplied 0, alpha 128) becomes mid grey.
        var flat = ChatImage.FlattenOnWhite([0, 0, 255, 255, 0, 0, 0, 0, 0, 0, 0, 128]);
        Assert.Equal(new byte[] { 0, 0, 255, 255, 255, 255, 255, 255, 127, 127, 127, 255 }, flat);
    }
}
