using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using Windows.ApplicationModel;
using Windows.Foundation;
using Windows.Management.Core;
using Windows.Management.Deployment;

namespace Capta.Services;

/// <summary>The installed Capta 1.1.x package, seen from the plain program. Nothing here needs an administrator.</summary>
public sealed partial class OldCaptaPackage : IOldCapta
{
    /// <summary>StephenStirling.Capta signed as CN=StephenStirling. The preview and the Store edition have other names.</summary>
    public const string FamilyName = "StephenStirling.Capta_pj0sf924kbv0r";

    private static readonly TimeSpan QuitTimeout = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan RemoveTimeout = TimeSpan.FromSeconds(60);

    private const string StartupTaskKey =
        @"Software\Classes\Local Settings\Software\Microsoft\Windows\CurrentVersion\AppModel\SystemAppData\" + FamilyName + @"\" + StartupTaskService.TaskId;

    private readonly Package _package;
    private readonly string _localState = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Packages", FamilyName, "LocalState");

    private OldCaptaPackage(Package package) => _package = package;

    /// <summary>Null when this user has none. A copy registered from Visual Studio is a developer's, and is left alone.</summary>
    public static OldCaptaPackage? Find()
    {
        var package = new PackageManager().FindPackagesForUser(string.Empty, FamilyName).FirstOrDefault();
        return package is null || package.IsDevelopmentMode ? null : new OldCaptaPackage(package);
    }

    public string Version => $"{_package.Id.Version.Major}.{_package.Id.Version.Minor}.{_package.Id.Version.Build}";

    public string RecentFolder => Path.Combine(_localState, "Recent");

    /// <summary>Closed at once: while this process holds the old settings file, Windows can't install 1.1 again (0x80073CF6).</summary>
    public IReadOnlyDictionary<string, object> ReadSettings()
    {
        using var data = ApplicationDataManager.CreateForPackageFamily(FamilyName);
        return data.LocalSettings.Values.ToDictionary(v => v.Key, v => v.Value);
    }

    /// <summary>
    /// Windows lets only the package itself ask about its startup task, so this reads where Windows keeps it: 2 is on and
    /// 4 is on by policy; 0, 1 (by the user, in Windows' settings) and 3 (by policy) are off. Without a value the task is
    /// as the package declares it: on.
    /// </summary>
    public bool StartsWithWindows()
    {
        using var key = Registry.CurrentUser.OpenSubKey(StartupTaskKey);
        return key?.GetValue("State") is not int state || state is 2 or 4;
    }

    public CloseResult Close()
    {
        if (!IsRunning()) return CloseResult.Closed;
        var log = Path.Combine(_localState, "capta.log");
        var from = File.Exists(log) ? new FileInfo(log).Length : 0;
        Activate(FamilyName + "!App", LaunchSwitches.Quit);
        var waited = Stopwatch.StartNew();
        while (IsRunning())
        {
            // It says in its log why it stays open (LaunchSwitches); setup reads the same lines.
            var said = ReadFrom(log, from);
            if (said.Contains(LaunchSwitches.RefusedRecording)) return CloseResult.Recording;
            if (said.Contains(LaunchSwitches.RefusedMarkup)) return CloseResult.UnkeptMarkup;
            if (waited.Elapsed > QuitTimeout) return CloseResult.StillRunning;
            Thread.Sleep(200);
        }
        return CloseResult.Closed;
    }

    /// <summary>
    /// Waits for the package to be gone, not for the operation to complete: for a plain program Windows can remove the
    /// package in two seconds and still never report that it has finished (seen on Windows Server 2025).
    /// </summary>
    public void Remove()
    {
        var removal = new PackageManager().RemovePackageAsync(_package.Id.FullName);
        var waited = Stopwatch.StartNew();
        while (Find() is not null)
        {
            if (removal.Status == AsyncStatus.Error) throw new IOException("Windows didn't remove the old Capta.", removal.ErrorCode);
            if (waited.Elapsed > RemoveTimeout) throw new IOException($"Windows hasn't removed the old Capta after {RemoveTimeout.TotalSeconds} seconds.");
            Thread.Sleep(200);
        }
    }

    public void Restore(IReadOnlyDictionary<string, object> settings, string recentFolder, bool startWithWindows)
    {
        using (var data = ApplicationDataManager.CreateForPackageFamily(FamilyName))
        {
            var values = data.LocalSettings.Values;
            values.Clear();
            foreach (var (key, value) in settings) values[key] = value;
        }

        Directory.CreateDirectory(RecentFolder);
        foreach (var file in Directory.EnumerateFiles(RecentFolder).ToList()) File.Delete(file);
        foreach (var file in Directory.EnumerateFiles(recentFolder)) File.Copy(file, Path.Combine(RecentFolder, Path.GetFileName(file)));

        // Only a choice that differs, so an untouched startup task (on) stays as Windows made it. 0 is off, and Capta may turn it on.
        if (StartsWithWindows() == startWithWindows) return;
        using var task = Registry.CurrentUser.CreateSubKey(StartupTaskKey);
        task.SetValue("State", startWithWindows ? 2 : 0, RegistryValueKind.DWord);
    }

    public static void Start() => Activate(FamilyName + "!App", "");

    private bool IsRunning()
    {
        var folder = _package.InstalledLocation.Path + Path.DirectorySeparatorChar;
        foreach (var process in Process.GetProcessesByName("Capta"))
        {
            using (process)
            {
                try
                {
                    if (process.MainModule?.FileName.StartsWith(folder, StringComparison.OrdinalIgnoreCase) == true) return true;
                }
                catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
                {
                    // Another user's, or it has just exited.
                }
            }
        }
        return false;
    }

    private static string ReadFrom(string path, long from)
    {
        try
        {
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (file.Length >= from) file.Seek(from, SeekOrigin.Begin); // else the log was started over
            using var reader = new StreamReader(file);
            return reader.ReadToEnd();
        }
        catch (IOException)
        {
            return "";
        }
    }

    // IApplicationActivationManager : IUnknown; the only way to pass switches to a packaged app.
    private static readonly Guid CLSID_ApplicationActivationManager = new("45BA127D-10A8-46EA-8AB7-56EA9078943C");
    private static readonly Guid IID_IApplicationActivationManager = new("2e941141-7f97-4756-ba1d-9decde894a3d");
    private const int ActivationManager_ActivateApplication = 3;
    private const int AO_NOERRORUI = 2;
    private const int CLSCTX_LOCAL_SERVER = 4;

    private static unsafe void Activate(string appId, string arguments)
    {
        nint manager;
        Guid clsid = CLSID_ApplicationActivationManager, iid = IID_IApplicationActivationManager;
        Marshal.ThrowExceptionForHR(CoCreateInstance(&clsid, 0, CLSCTX_LOCAL_SERVER, &iid, &manager));
        try
        {
            uint processId;
            fixed (char* id = appId, args = arguments)
                Marshal.ThrowExceptionForHR(((delegate* unmanaged[Stdcall]<nint, char*, char*, int, uint*, int>)
                    (*(nint**)manager)[ActivationManager_ActivateApplication])(manager, id, args, AO_NOERRORUI, &processId));
        }
        finally
        {
            Marshal.Release(manager);
        }
    }

    [LibraryImport("ole32.dll")]
    private static unsafe partial int CoCreateInstance(Guid* clsid, nint outer, int context, Guid* iid, nint* instance);
}
