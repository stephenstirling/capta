using System.Runtime.InteropServices;
using Windows.Storage;

namespace Capta.Services;

/// <summary>
/// Where Capta keeps its own files. As a Windows app package (1.1.x and the Store): the package's folders. As a plain
/// program: %LocalAppData%\Capta. Saved screenshots and recordings are not here; they are in the user's own folders.
/// </summary>
public static partial class AppFolders
{
    private const int AppModelErrorNoPackage = 15700;

    /// <summary>Whether this is Capta's package (the Store edition), not the plain program.</summary>
    public static bool IsPackaged { get; } = HasPackage();

    /// <summary>
    /// "Capta Preview" (tools/Build-Program.ps1 -Preview): runs beside the user's Capta to try a change. Its own folder,
    /// no shortcuts, no start with Windows, no move from 1.1, no update check.
    /// </summary>
    public static bool IsPreview { get; } = !IsPackaged && IsProcess("CaptaPreview.exe");

    public static string AppName => IsPreview ? "Capta Preview" : "Capta";

    /// <summary>Settings (plain program), Recent captures and the log.</summary>
    public static string Data { get; } = IsPackaged ? ApplicationData.Current.LocalFolder.Path : PlainDataFolder();

    /// <summary>A folder for files that only have to last a while, such as what "Copy as file" puts on the clipboard.</summary>
    public static async Task<StorageFolder> TemporaryAsync(string name)
    {
        if (IsPackaged)
            return await ApplicationData.Current.TemporaryFolder.CreateFolderAsync(name, CreationCollisionOption.OpenIfExists);
        return await StorageFolder.GetFolderFromPathAsync(Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), AppName, name)).FullName);
    }

    /// <summary>Only Capta itself uses the real folder: the unit tests compile this file too, and must not touch it.</summary>
    private static string PlainDataFolder()
    {
        var folder = IsPreview || IsProcess("Capta.exe")
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), AppName)
            : Path.Combine(Path.GetTempPath(), "Capta.Other");
        try { Directory.CreateDirectory(folder); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* whoever needs it reports it */ }
        return folder;
    }

    private static bool IsProcess(string exe) => string.Equals(Path.GetFileName(Environment.ProcessPath), exe, StringComparison.OrdinalIgnoreCase);

    private static unsafe bool HasPackage()
    {
        uint length = 0;
        return GetCurrentPackageFullName(&length, null) != AppModelErrorNoPackage;
    }

    [LibraryImport("kernel32.dll")]
    private static unsafe partial int GetCurrentPackageFullName(uint* length, char* name);
}
