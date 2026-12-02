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
}
