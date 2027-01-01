using Windows.Graphics.Capture;
using Windows.Security.Authorization.AppCapabilityAccess;

namespace Capta.Capture;

/// <summary>
/// Asks Windows, once per run, to leave out the yellow border it draws around what is being captured. Windows' own
/// setting decides (Settings > Privacy &amp; security > Screenshot borders). When it says no, captures still work.
/// </summary>
public static class BorderAccess
{
    /// <summary>The page of that setting.</summary>
    public static readonly Uri SettingsUri = new("ms-settings:privacy-graphicscapturewithoutborder");

    private static Task? s_request;

    /// <summary>Windows said no, so the border is drawn.</summary>
    public static bool Refused { get; private set; }

    public static Task RequestAsync() => s_request ??= AskAsync();

    private static async Task AskAsync()
    {
        try
        {
            var status = await GraphicsCaptureAccess.RequestAccessAsync(GraphicsCaptureAccessKind.Borderless);
            Refused = IsRefusal(status);
            Services.Log.Info($"Capturing without a border: {status}");
        }
        catch (Exception ex)
        {
            Services.Log.Info($"Borderless access request failed: {ex.Message}");
        }
    }

    public static bool IsRefusal(AppCapabilityAccessStatus status) =>
        status is AppCapabilityAccessStatus.DeniedByUser or AppCapabilityAccessStatus.DeniedBySystem;
}
