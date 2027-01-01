namespace Capta.Services;

/// <summary>Command-line switches Capta understands.</summary>
public static class LaunchSwitches
{
    public const string Quit = "--quit";

    // Written to the log when --quit is refused. The setup program reads them there to say why Capta is still open
    // (installer/Install-Capta.ps1), so keep the wording; 1.1.4 already wrote the first one.
    public const string RefusedRecording = "Ignoring --quit: a recording is in progress";
    public const string RefusedMarkup = "Ignoring --quit: the editor has markup that is not kept";

    /// <summary>
    /// True when the launch asks the running Capta to exit (<c>Capta.exe --quit</c>). Integra uses this to close Capta
    /// before an update; it is a separate launch, so the running copy sees it as a redirected activation.
    /// </summary>
    public static bool AsksToQuit(string? arguments) =>
        arguments is not null
        && arguments.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
            .Any(a => a.Equals(Quit, StringComparison.OrdinalIgnoreCase));
}
