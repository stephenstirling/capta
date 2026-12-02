using Capta.Services;

namespace Capta.Tests;

public class OcrPlanTests
{
    private const int Max = 10_000; // Windows.Media.Ocr.OcrEngine.MaxImageDimension

    [Fact]
    public void ASmallImageIsReadAtTwiceItsSizeInOneTile()
    {
        var plan = OcrPlan.For(1280, 720, Max);

        Assert.Equal(2, plan.Scale);
        Assert.Equal(1, plan.Tiles);
        Assert.Equal((2560, 1440), (plan.TileWidth, plan.TileHeight));
    }

    [Fact]
    public void AFourKScreenIsReadAsIsBecauseItIsAlreadyBig()
    {
        // 3840 x 2160 is just over the 8 million pixel limit for enlarging.
        var plan = OcrPlan.For(3840, 2160, Max);

        Assert.Equal(1, plan.Scale);
        Assert.Equal(1, plan.Tiles);
    }

    [Fact]
    public void TheLimitForEnlargingIsInclusive()
    {
        Assert.Equal(2, OcrPlan.For(4000, 2000, Max).Scale); // exactly 8,000,000 pixels
        Assert.Equal(1, OcrPlan.For(4001, 2000, Max).Scale);
    }

    [Fact]
    public void AnEnlargedImageWithASideAtTheLimitStaysInOnePiece()
    {
        var plan = OcrPlan.For(5000, 1000, Max); // 10,000 x 2,000 once doubled

        Assert.Equal(2, plan.Scale);
        Assert.Equal(1, plan.Tiles);
        Assert.Equal(10_000, plan.TileWidth);
    }

    [Fact]
    public void AnEnlargedImageTooWideForTheEngineIsCutIntoEqualTiles()
    {
        var plan = OcrPlan.For(6000, 1000, Max); // 12,000 x 2,000 once doubled

        Assert.Equal(2, plan.Scale);
        Assert.Equal((2, 1), (plan.Columns, plan.Rows));
        Assert.Equal((6000, 2000), (plan.TileWidth, plan.TileHeight));
    }

    [Fact]
    public void AVeryWideImageIsReadAtItsOwnSizeInSeveralTiles()
    {
        var plan = OcrPlan.For(25_000, 1000, Max); // 25 million pixels: not enlarged

        Assert.Equal(1, plan.Scale);
        Assert.Equal((3, 1), (plan.Columns, plan.Rows));
        Assert.Equal(8334, plan.TileWidth);
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(800, 600)]
    [InlineData(1920, 1080)]
    [InlineData(3840, 2160)]
    [InlineData(5000, 3000)]
    [InlineData(11_520, 2160)]
    [InlineData(7680, 4320)]
    [InlineData(30_000, 400)]
    [InlineData(400, 30_000)]
    [InlineData(20_001, 20_001)]
    public void NoTileIsBiggerThanTheEngineAllowsAndTheTilesCoverTheImage(int width, int height)
    {
        var plan = OcrPlan.For(width, height, Max);

        Assert.InRange(plan.TileWidth, 1, Max);
        Assert.InRange(plan.TileHeight, 1, Max);
        Assert.True(plan.Columns * plan.TileWidth >= width * plan.Scale);
        Assert.True(plan.Rows * plan.TileHeight >= height * plan.Scale);
    }
}
