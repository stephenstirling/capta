using System.Numerics;
using Capta.Editor;

namespace Capta.Tests;

public class MarkupTests
{
    private static readonly uint Amber = 0xFFFFB547;

    [Fact]
    public void UndoAndRedoWalkThroughEveryChange()
    {
        var doc = new MarkupDocument(200, 100);
        var arrow = new ArrowMark(new(10, 10), new(50, 50), Amber, 4);
        doc.Add(arrow);
        doc.CropTo(new MarkRect(5, 5, 100, 60));

        doc.Undo();
        Assert.Null(doc.State.Crop);
        Assert.Single(doc.State.Marks);
        doc.Undo();
        Assert.True(doc.State.IsEmpty);
        Assert.False(doc.CanUndo);

        doc.Redo();
        doc.Redo();
        Assert.Equal(new MarkRect(5, 5, 100, 60), doc.State.Crop);
        Assert.False(doc.CanRedo);
    }

    [Fact]
    public void ANewChangeClearsRedo()
    {
        var doc = new MarkupDocument(100, 100);
        doc.Add(new StepMark(new(20, 20), Amber, 15));
        doc.Undo();
        doc.Add(new StepMark(new(40, 40), Amber, 15));
        Assert.False(doc.CanRedo);
    }

    [Fact]
    public void StepsAreNumberedByTheirPlaceSoDeletingOneRenumbersTheRest()
    {
        var doc = new MarkupDocument(100, 100);
        var one = new StepMark(new(10, 10), Amber, 15);
        var two = new StepMark(new(40, 10), Amber, 15);
        var three = new StepMark(new(70, 10), Amber, 15);
        doc.Add(one);
        doc.Add(new ArrowMark(new(0, 0), new(5, 5), Amber, 2));
        doc.Add(two);
        doc.Add(three);
        Assert.Equal(3, doc.StepNumber(three));
        Assert.Equal(4, doc.NextStepNumber);

        doc.Remove([two]);
        Assert.Equal(2, doc.StepNumber(three));
    }

    [Fact]
    public void HitTestFindsTheTopMostMarkAndOnlyABoxsOutline()
    {
        var doc = new MarkupDocument(300, 300);
        var box = new BoxMark(new MarkRect(50, 50, 100, 100), Amber, 4);
        var step = new StepMark(new(100, 100), Amber, 15);
        doc.Add(box);
        doc.Add(step);

        Assert.Same(step, doc.HitTest(new(100, 100), 4));
        Assert.Same(box, doc.HitTest(new(51, 90), 4));
        Assert.Null(doc.HitTest(new(80, 80), 4)); // inside the box, away from its outline and the step
        Assert.Null(doc.HitTest(new(250, 250), 4));
    }

    [Fact]
    public void HitTestFollowsAFreehandStroke()
    {
        var doc = new MarkupDocument(300, 300);
        var stroke = new StrokeMark([new(0, 0), new(100, 0), new(100, 100)], Amber, 4, Highlighter: false);
        doc.Add(stroke);
        Assert.Same(stroke, doc.HitTest(new(100, 50), 3));
        Assert.Null(doc.HitTest(new(50, 50), 3));
    }

    [Fact]
    public void BlurAndPixelateAreasAreSelectedAnywhereInside()
    {
        var doc = new MarkupDocument(300, 300);
        var blur = new BlurMark(new MarkRect(10, 10, 100, 40), 12);
        doc.Add(blur);
        Assert.Same(blur, doc.HitTest(new(60, 30), 2));
        Assert.Equal(new MarkRect(15, 20, 100, 40), ((BlurMark)blur.Offset(new(5, 10))).Rect);
    }

    [Fact]
    public void MovingAMarkIsOneUndoStep()
    {
        var doc = new MarkupDocument(100, 100);
        var text = new TextMark(new(10, 10), "Turn this on first", Amber, 14, new(120, 30));
        doc.Add(text);
        var moved = text.Offset(new(5, 7));
        doc.Replace(text, moved);
        Assert.Equal(new Vector2(15, 17), ((TextMark)doc.State.Marks[0]).At);
        doc.Undo();
        Assert.Same(text, doc.State.Marks[0]);
    }

    [Fact]
    public void CropSnapsToWholePixelsInsideTheImageAndIgnoresAClick()
    {
        var doc = new MarkupDocument(200, 100);
        Assert.False(doc.CropTo(new MarkRect(10, 10, 0.5f, 0.5f)));
        Assert.True(doc.State.IsEmpty);

        Assert.True(doc.CropTo(MarkRect.FromCorners(new(150.4f, 80.6f), new(-20, 10.2f))));
        Assert.Equal((0, 10, 151, 71), doc.OutputArea);
        Assert.Equal((0, 0, 200, 100), new MarkupDocument(200, 100).OutputArea);
    }

    [Fact]
    public void SnappingKeepsLengthAndTurnsToTheNearest45Degrees()
    {
        var end = MarkGeometry.Snap45(Vector2.Zero, new(100, 10));
        Assert.Equal(100.5f, end.Length(), 0.1f);
        Assert.Equal(0, end.Y, 0.01f);

        var diagonal = MarkGeometry.Snap45(Vector2.Zero, new(50, 45));
        Assert.Equal(diagonal.X, diagonal.Y, 0.01f);

        Assert.Equal(new Vector2(-30, 30), MarkGeometry.Square(Vector2.Zero, new(-30, 10)));
    }

    [Fact]
    public void PixelateAveragesEachBlockOnAGridFixedToTheImage()
    {
        // 4 × 2 image, block 2: left block is black and white (averages to grey), right block is solid red.
        byte[] pixels =
        [
            0, 0, 0, 255, 255, 255, 255, 255, 0, 0, 255, 255, 0, 0, 255, 255,
            255, 255, 255, 255, 0, 0, 0, 255, 0, 0, 255, 255, 0, 0, 255, 255,
        ];
        var result = Pixelator.Pixelate(pixels, 4, 2, 2);
        for (var i = 0; i < 2; i++)
        {
            Assert.Equal(127, result[i * 16]);
            Assert.Equal(127, result[i * 16 + 4]);
            Assert.Equal(255, result[i * 16 + 10]);
            Assert.Equal(0, result[i * 16 + 8]);
        }
    }

    [Fact]
    public void PixelateHandlesBlocksCutOffAtTheEdge()
    {
        var pixels = new byte[5 * 3 * 4];
        Array.Fill(pixels, (byte)200);
        var result = Pixelator.Pixelate(pixels, 5, 3, 4);
        Assert.All(result, b => Assert.Equal(200, b));
    }

    [Fact]
    public void PixelBlocksGrowWithTheImageButNeverGetFine()
    {
        Assert.Equal(12, Pixelator.BlockSizeFor(800, 600));
        Assert.Equal(32, Pixelator.BlockSizeFor(3840, 2160));
    }
}
