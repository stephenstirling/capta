using System.Runtime.InteropServices;
using Windows.ApplicationModel.DataTransfer;

namespace Capta.Services;

/// <summary>Puts data on the Windows clipboard, waiting out apps that hold it for a moment.</summary>
public static class ClipboardWriter
{
    // CLIPBRD_E_CANT_OPEN: another app has the clipboard open. Clipboard managers, remote desktop, password managers
    // and Office all open it briefly whenever it changes, so a capture that lands right after a copy often hits this.
    private const int ClipboardBusy = unchecked((int)0x800401D0);
    private const int Attempts = 10;
    private static readonly TimeSpan Pause = TimeSpan.FromMilliseconds(50);

    /// <summary>
    /// Sets <paramref name="package"/> as the clipboard content and keeps it there after Capta exits. Tries for about
    /// half a second while another app holds the clipboard, then throws. Must be called on the UI thread.
    /// </summary>
    public static void Put(DataPackage package)
    {
        Retry(() => Clipboard.SetContent(package));
        // The data is already on the clipboard; Flush only keeps it after Capta exits, so a busy clipboard here
        // isn't worth an error.
        try { Retry(Clipboard.Flush); }
        catch (COMException ex) when (ex.HResult == ClipboardBusy) { Log.Info("Clipboard flush skipped: clipboard busy"); }
    }

    /// <summary>A sentence for the person when a copy failed.</summary>
    public static string Explain(Exception ex) => ex is COMException { HResult: ClipboardBusy }
        ? "Another app was holding the clipboard. Press Copy on the capture card to try again."
        : ex.Message;

    private static void Retry(Action action)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                action();
                return;
            }
            catch (COMException ex) when (ex.HResult == ClipboardBusy && attempt < Attempts)
            {
                Thread.Sleep(Pause);
            }
        }
    }
}
