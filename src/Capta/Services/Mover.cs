using System.Runtime.InteropServices;

namespace Capta.Services;

/// <summary>Runs <see cref="DataMove"/> for the plain program, and tells the user when it can't go on.</summary>
public static partial class Mover
{
    private static DataMove Move => new(AppFolders.Data, on => StartupEntry.Current.Set(on));

    /// <summary>A build or a copy in the temporary folder never takes over the user's Capta.</summary>
    private static bool Applies => !AppFolders.IsPackaged && StartupEntry.ThisIsInstalledCopy;

    /// <summary>Before anything reads settings. False: say why (done here) and exit; the old Capta is as it was.</summary>
    public static bool BeforeStart()
    {
        if (!Applies) return true;
        string problem;
        try
        {
            var close = CloseResult.Closed;
            var outcome = Task.Run(() => Move.Run(OldCaptaPackage.Find(), DateTimeOffset.Now, out close)).GetAwaiter().GetResult();
            Log.Info($"Move from 1.1: {outcome} ({close})");
            if (outcome != MoveOutcome.Refused) return true;
            problem = close switch
            {
                CloseResult.Recording => "The old Capta is recording. Stop the recording, then start the new Capta again.",
                CloseResult.UnkeptMarkup => "The old Capta's editor has markup you haven't kept. Press Done or close the editor, then start the new Capta again.",
                _ => "The old Capta is still running. Choose Exit in its tray menu, then start the new Capta again.",
            };
        }
        catch (Exception ex)
        {
            Log.Error("Moving from 1.1 failed", ex);
            problem = $"Your settings and recent captures couldn't be moved, so the old Capta is still installed and nothing was lost.\n\n{ex.Message}";
        }
        _ = MessageBox(0, problem, "Capta", MB_ICONINFORMATION | MB_SETFOREGROUND);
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

    public static void CaptureTaken()
    {
        if (!Applies) return;
        try { Move.CaptureTaken(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Error("Couldn't note the capture", ex); }
    }

    private const uint MB_ICONINFORMATION = 0x40, MB_SETFOREGROUND = 0x10000;

    [LibraryImport("user32.dll", EntryPoint = "MessageBoxW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int MessageBox(nint owner, string text, string caption, uint type);
}
