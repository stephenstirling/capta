using Capta.Services;

namespace Capta.Tests;

public class LaunchSwitchesTests
{
    [Theory]
    [InlineData("--quit")]
    [InlineData("--QUIT")]
    [InlineData("  --quit  ")]
    [InlineData("--other --quit")]
    public void Quit_switch_is_recognised(string arguments)
        => Assert.True(LaunchSwitches.AsksToQuit(arguments));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("--quiet")]
    [InlineData("quit")]
    [InlineData("--quit-now")]
    public void Anything_else_is_not_a_quit(string? arguments)
        => Assert.False(LaunchSwitches.AsksToQuit(arguments));

    [Fact]
    public void Setup_knows_why_a_quit_was_refused()
    {
        var script = RepoFiles.Read("installer/Install-Capta.ps1");
        Assert.Contains($"Contains('{LaunchSwitches.RefusedRecording}')) {{ return 4 }}", script);
        Assert.Contains($"Contains('{LaunchSwitches.RefusedMarkup}')) {{ return 5 }}", script);
    }

    [Theory]
    [InlineData("installer/Install-Capta.ps1")]
    [InlineData("installer/Capta.iss")]
    [InlineData("tools/selfsign/Build-SelfSigned.ps1")]
    public void Installing_never_force_closes_Capta(string file)
    {
        var script = RepoFiles.Read(file);
        foreach (var force in new[] { "Stop-Process", "taskkill", ".Kill(", "-ForceApplicationShutdown", "-ForceTargetApplicationShutdown", "CloseApplications=force" })
            Assert.DoesNotContain(force, script, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Setup_asks_Capta_to_quit_before_it_changes_anything()
    {
        var setup = RepoFiles.Read("installer/Capta.iss");
        var prepare = setup.IndexOf("function PrepareToInstall", StringComparison.Ordinal);
        Assert.InRange(setup.IndexOf("RunStep('Close', False)", StringComparison.Ordinal), prepare, setup.IndexOf("procedure CurStepChanged", StringComparison.Ordinal));
    }
}
