using System.Text.Json;

namespace Capta.Services;

/// <summary>
/// Integra (github.com/stephenstirling/integra) installs and updates the Stirling apps from their GitHub releases and
/// keeps a list of what it installed in %LOCALAPPDATA%\Integra\installed.json. When Capta is on that list Integra does
/// the updating, so Capta doesn't also check GitHub and show its own update card.
/// </summary>
public static class IntegraManagement
{
    private const string AppId = "capta";

    /// <summary>The list Integra keeps. Packaged Capta can read it: the file is outside the package, and read-only.</summary>
    public static string ListPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Integra", "installed.json");

    // Integra's installer is per user, so its Inno Setup uninstall entry (AppId in Integra's installer/Integra.iss) is under HKCU.
    private const string IntegraUninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\{6F2B8C1E-4D7A-4C3B-9E15-7A1D3B0C9F42}_is1";

    /// <summary>Integra.exe, from its uninstall entry or its default folder (per user, no admin); null when it isn't installed.</summary>
    public static string? IntegraExePath()
    {
        try
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(IntegraUninstallKey);
            if (key?.GetValue("InstallLocation") is string folder && File.Exists(Path.Combine(folder, "Integra.exe")))
                return Path.Combine(folder, "Integra.exe");
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or IOException or UnauthorizedAccessException)
        {
            Log.Info($"Integra's uninstall entry couldn't be read: {ex.Message}");
        }
        var path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "Integra", "Integra.exe");
        return File.Exists(path) ? path : null;
    }

    /// <summary>Opens Integra, which shows and installs Capta's updates. False when Integra.exe can't be found or started.</summary>
    public static bool OpenIntegra()
    {
        if (IntegraExePath() is not { } exe) return false;
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(exe) { UseShellExecute = true });
            return true;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            Log.Info($"Opening Integra failed: {ex.Message}");
            return false;
        }
    }

    /// <summary>True when Integra's own list says it installed Capta. Any problem reading it counts as "not managed".</summary>
    public static bool IsManagedByIntegra()
    {
        try
        {
            return File.Exists(ListPath) && Lists(File.ReadAllText(ListPath));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return false;
        }
    }

    /// <summary>The Capta.exe that Integra installed as a plain program, or null: not by Integra, or it is still the package.</summary>
    public static string? InstalledProgram()
    {
        try
        {
            var apps = Path.Combine(Path.GetDirectoryName(ListPath)!, "Apps", AppId);
            return File.Exists(ListPath) && ProgramIn(File.ReadAllText(ListPath), apps) is { } path && File.Exists(path) ? path : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>The "Path" of Capta's record when it is inside Integra's folder for Capta.</summary>
    public static string? ProgramIn(string json, string appsFolder)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind != JsonValueKind.Array) return null;
            foreach (var record in document.RootElement.EnumerateArray())
            {
                if (record.ValueKind != JsonValueKind.Object
                    || !record.TryGetProperty("Id", out var id) || id.ValueKind != JsonValueKind.String || id.GetString() != AppId
                    || !record.TryGetProperty("Path", out var value) || value.ValueKind != JsonValueKind.String
                    || value.GetString() is not { Length: > 0 } text) continue;
                var path = Path.GetFullPath(text);
                return path.StartsWith(appsFolder + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) ? path : null;
            }
        }
        catch (Exception ex) when (ex is JsonException or ArgumentException or NotSupportedException)
        {
            // An unreadable list says nothing.
        }
        return null;
    }

    /// <summary>Whether Integra's installed.json (a list of records with an "Id") has a record for Capta that Integra made.</summary>
    public static bool Lists(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind != JsonValueKind.Array) return false;
            foreach (var record in document.RootElement.EnumerateArray())
            {
                if (record.ValueKind != JsonValueKind.Object) continue;
                string? id = null, origin = null;
                foreach (var property in record.EnumerateObject())
                {
                    if (property.Value.ValueKind != JsonValueKind.String) continue;
                    if (property.Name.Equals("id", StringComparison.OrdinalIgnoreCase))
                        id = property.Value.GetString();
                    else if (property.Name.Equals("origin", StringComparison.OrdinalIgnoreCase))
                        origin = property.Value.GetString();
                }
                // Integra also notes an app it merely found installed ("detected"); only its own installs count.
                if (string.Equals(id, AppId, StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(origin, "detected", StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }
        catch (JsonException)
        {
            return false;
        }
    }
}
