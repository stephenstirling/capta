using Capta.Capture;

namespace Capta.Tests;

public class SaveFormatsTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void SaveAsStartsOnPng(bool hasHdrOriginal) =>
        Assert.Equal(".png", SaveFormats.For(hasHdrOriginal)[SaveFormats.InitialIndex].Extension);

    [Fact]
    public void JpegXrIsTheSecondChoiceForHdrCapturesOnly()
    {
        Assert.Equal([".png", ".jxr"], SaveFormats.For(hasHdrOriginal: true).Select(f => f.Extension));
        Assert.Equal([".png"], SaveFormats.For(hasHdrOriginal: false).Select(f => f.Extension));
    }

    [Fact]
    public void TheDialogIsGivenItsStartingTypeAndNeverAsksTheHdrSetting()
    {
        // The dialog itself can't be opened in a test. Without a starting type Windows chooses one.
        var source = RepoFiles.Read("src/Capta/Services/CaptureActions.cs");
        var saveAs = source[source.IndexOf("Task<string?> SaveAsAsync(", StringComparison.Ordinal)..];
        var beforeTheDialog = saveAs[..saveAs.IndexOf("PickSaveFileAsync", StringComparison.Ordinal)];
        Assert.Contains("InitialFileTypeIndex = SaveFormats.InitialIndex", beforeTheDialog);
        Assert.Contains("DefaultFileExtension = SaveFormats.Png.Extension", beforeTheDialog);
        Assert.DoesNotContain("Settings.", beforeTheDialog);
    }

    [Theory]
    [InlineData(@"C:\a\b.jxr", true)]
    [InlineData(@"C:\a\b.JXR", true)]
    [InlineData(@"C:\a\b.png", false)]
    [InlineData(@"C:\a.jxr\b", false)]
    public void KnowsAJpegXrPath(string path, bool expected) => Assert.Equal(expected, SaveFormats.IsJpegXr(path));

    [Fact]
    public void TheHdrOriginalGoesBesideThePngWithoutReplacingAnything()
    {
        Assert.Equal(@"C:\a\b.jxr", SaveFormats.HdrOriginalPath(@"C:\a\b.png", _ => false));
        string[] taken = [@"C:\a\b.jxr", @"C:\a\b (2).jxr"];
        Assert.Equal(@"C:\a\b (3).jxr", SaveFormats.HdrOriginalPath(@"C:\a\b.png", taken.Contains));
    }
}

public class HdrHandlingTests
{
    [Theory]
    [InlineData(0, HdrHandling.ToneMap)]
    [InlineData(1, HdrHandling.SaveBoth)]   // Keep HDR, in versions up to 1.1.4
    [InlineData(2, HdrHandling.SaveBoth)]
    [InlineData(3, HdrHandling.ToneMap)]
    [InlineData(-1, HdrHandling.ToneMap)]
    public void KeepHdrBecomesSaveBoth(int stored, HdrHandling expected) =>
        Assert.Equal(expected, HdrHandlings.FromStored(stored));

    [Fact]
    public void EveryChoiceSurvivesBeingStored()
    {
        foreach (var handling in Enum.GetValues<HdrHandling>())
            Assert.Equal(handling, HdrHandlings.FromStored((int)handling));
    }

    [Fact]
    public void TheSettingIsReadThroughTheMove() =>
        Assert.Contains("HdrHandlings.FromStored(Get(nameof(HdrHandling)", RepoFiles.Read("src/Capta/Services/Settings.cs"));

    [Fact]
    public void TheWindowOffersSaveBothAndNotKeepHdr()
    {
        var window = RepoFiles.Read("src/Capta/Views/ColourHdrWindow.xaml");
        Assert.DoesNotContain("Keep HDR", window);
        Assert.Contains("Save As writes a PNG, plus an HDR original (JPEG XR) beside it", window);
    }
}
