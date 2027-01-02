using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Capta.Services;

/// <summary>Runs <see cref="DataMove"/> for the plain program, and tells the user when it can't go on.</summary>
public static partial class Mover
{
    private static DataMove Move => new(AppFolders.Data, on => StartupEntry.Current.Set(on));

    /// <summary>A build or a copy in the temporary folder never takes over the user's Capta.</summary>
    private static bool Applies => !AppFolders.IsPackaged && StartupEntry.ThisIsInstalledCopy;

    /// <summary>Before anything reads settings. False: say why (done here) and exit; the old Capta is as it was.</summary>
    public static bool BeforeStart(bool atSignIn)
    {
        if (!Applies) return true;
        if (atSignIn && Move.WentBack) return false; // the user is back on 1.1
        string problem;
        try
        {
            var close = CloseResult.Closed;
            var outcome = Task.Run(() => Move.Run(OldCaptaPackage.Find(), DateTimeOffset.Now, out close)).GetAwaiter().GetResult();
            Log.Info($"Move from 1.1: {outcome} ({close})");
            if (outcome != MoveOutcome.Refused) return true;
            problem = WhyOpen(close, "start the new Capta again");
        }
        catch (Exception ex)
        {
            Log.Error("Moving from 1.1 failed", ex);
            problem = $"Your settings and recent captures couldn't be moved, so the old Capta is still installed and nothing was lost.\n\n{ex.Message}";
        }
        Tell(problem);
        return false;
    }

    /// <summary>In the background, once the tray icon and the Print Screen hook are up.</summary>
    public static void AfterStart()
    {
        if (!Applies) return;
        try
        {
            var now = DateTimeOffset.Now;
            // Before RemoveOld, so the start that removes the old Capta is never the one that deletes the backup.
            if (Move.DeleteBackupIfWorked(now)) Log.Info("The backup of the 1.1 data was deleted: this Capta has worked");
            if (Move.ReadState() is { Stage: DataMove.Stage.Moved, OldRemoved: false } && Move.RemoveOld(OldCaptaPackage.Find(), now))
                Log.Info("The old Capta was removed; a backup of its data stays in " + DataMove.BackupName);
        }
        catch (Exception ex)
        {
            Log.Error("Removing the old Capta failed; trying again at the next start", ex);
        }
    }

    /// <summary>
    /// Integra has put this version in place but doesn't start it. An old package that is still there would start at the
    /// next sign-in instead, so Capta starts itself and moves.
    /// </summary>
    public static void StartIfDue()
    {
        if (!Applies || !Move.IsDue(OldCaptaPackage.Find() is not null)) return;
        Log.Info("The old Capta is still installed: starting to move it");
        Process.Start(new ProcessStartInfo(Environment.ProcessPath!, StartupEntry.Switch) { UseShellExecute = false })?.Dispose();
    }

    public static bool CanGoBack => Applies && Move.CanGoBack;

    /// <summary>Settings' "Go back". True when 1.1 has its data again and was started, so this Capta must exit.</summary>
    public static bool GoBack()
    {
        try
        {
            if (OldCaptaPackage.Find() is not { } old)
            {
                Log.Info("Go back to 1.1: it isn't installed");
                if (Ask("First install Capta 1.1.5:\n\n1. On the page that opens, download Capta-Setup-1.1.5-x64.exe and run it. It asks for an administrator.\n2. Then choose Go back here again.\n\nOpen the page now?"))
                    Process.Start(new ProcessStartInfo(OldRelease) { UseShellExecute = true })?.Dispose();
                return false;
            }
            if (!Ask("Go back to Capta 1.1?\n\nIt gets the settings, shortcuts, recent captures and startup choice you had before the update. Screenshots and recordings you saved are not touched, and recent captures taken since then stay in this Capta's folder.\n\nAfterwards, remove Capta 1.2 (in Integra, if that installed it)."))
                return false;
            var close = Move.GoBack(old, DateTimeOffset.Now);
            Log.Info($"Go back to 1.1: {close}");
            if (close == CloseResult.Closed)
            {
                OldCaptaPackage.Start();
                return true;
            }
            Tell(WhyOpen(close, "choose Go back again"));
        }
        catch (Exception ex)
        {
            Log.Error("Going back to 1.1 failed", ex);
            Tell($"Capta 1.1 couldn't get its data back, so nothing was removed. The backup is still in {Path.Combine(AppFolders.Data, DataMove.BackupName)}.\n\n{ex.Message}");
        }
        return false;
    }

    private const string OldRelease = "https://github.com/stephenstirling/capta/releases/tag/v1.1.5";

    private static string WhyOpen(CloseResult close, string then) => close switch
    {
        CloseResult.Recording => $"The old Capta is recording. Stop the recording, then {then}.",
        CloseResult.UnkeptMarkup => $"The old Capta's editor has markup you haven't kept. Press Done or close the editor, then {then}.",
        _ => $"The old Capta is still running. Choose Exit in its tray menu, then {then}.",
    };

    private static void Tell(string text) => _ = MessageBox(0, text, "Capta", MB_ICONINFORMATION | MB_SETFOREGROUND);

    private static bool Ask(string text) => MessageBox(0, text, "Capta", MB_YESNO | MB_ICONQUESTION | MB_SETFOREGROUND) == IDYES;

    public static void CaptureTaken()
    {
        if (!Applies) return;
        try { Move.CaptureTaken(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Error("Couldn't note the capture", ex); }
    }

    private const uint MB_YESNO = 4, MB_ICONQUESTION = 0x20, MB_ICONINFORMATION = 0x40, MB_SETFOREGROUND = 0x10000;
    private const int IDYES = 6;

    [LibraryImport("user32.dll", EntryPoint = "MessageBoxW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int MessageBox(nint owner, string text, string caption, uint type);
}
