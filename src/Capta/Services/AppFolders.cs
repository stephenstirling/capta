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

    /// <summary>Settings (plain program), Recent captures and the log.</summary>
    public static string Data { get; } = IsPackaged ? ApplicationData.Current.LocalFolder.Path : PlainDataFolder();

    /// <summary>A folder for files that only have to last a while, such as what "Copy as file" puts on the clipboard.</summary>
    public static async Task<StorageFolder> TemporaryAsync(string name)
    {
        if (IsPackaged)
            return await ApplicationData.Current.TemporaryFolder.CreateFolderAsync(name, CreationCollisionOption.OpenIfExists);
        return await StorageFolder.GetFolderFromPathAsync(Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "Capta", name)).FullName);
    }

    /// <summary>Only Capta itself uses the real folder: the unit tests compile this file too, and must not touch it.</summary>
    private static string PlainDataFolder()
    {
        var isCapta = string.Equals(Path.GetFileName(Environment.ProcessPath), "Capta.exe", StringComparison.OrdinalIgnoreCase);
        var folder = isCapta
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Capta")
            : Path.Combine(Path.GetTempPath(), "Capta.Other");
        try { Directory.CreateDirectory(folder); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* whoever needs it reports it */ }
        return folder;
    }

    private static unsafe bool HasPackage()
    {
        uint length = 0;
        return GetCurrentPackageFullName(&length, null) != AppModelErrorNoPackage;
    }

    [LibraryImport("kernel32.dll")]
    private static unsafe partial int GetCurrentPackageFullName(uint* length, char* name);
}
