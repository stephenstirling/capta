namespace Capta.Services;

/// <summary>Command-line switches Capta understands.</summary>
public static class LaunchSwitches
{
    public const string Quit = "--quit";

    /// <summary>
    /// True when the launch asks the running Capta to exit (<c>Capta.exe --quit</c>). Integra uses this to close Capta
    /// before an update; it is a separate launch, so the running copy sees it as a redirected activation.
    /// </summary>
    public static bool AsksToQuit(string? arguments) =>
        arguments is not null
        && arguments.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
            .Any(a => a.Equals(Quit, StringComparison.OrdinalIgnoreCase));
}
