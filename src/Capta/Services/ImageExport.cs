using System.Runtime.InteropServices.WindowsRuntime;
using Capta.Capture;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;
using Windows.Storage.Streams;

namespace Capta.Services;

/// <summary>Clipboard and file output for captures.</summary>
public static class ImageExport
{
    /// <summary>
    /// Puts the capture on the clipboard as a "PNG" stream (lossless, preferred by Office,
    /// browsers and image editors) plus the standard bitmap format for everything else.
    /// Must be called on the UI thread.
    /// </summary>
    public static async Task CopyToClipboardAsync(CapturedImage image)
    {
        var png = await ImageEncoder.EncodePngAsync(image);
        var package = new DataPackage { RequestedOperation = DataPackageOperation.Copy };
        package.SetData("PNG", png.CloneStream());
        package.SetBitmap(RandomAccessStreamReference.CreateFromStream(png));
        ClipboardWriter.Put(package);
    }

    /// <summary>
    /// "Copy for chat": a smaller copy for pasting into AI chats and messaging apps (see
    /// <see cref="ImageEncoder.EncodeForChatAsync"/>). Must be called on the UI thread.
    /// </summary>
    public static async Task<ChatCopy> CopyForChatAsync(CapturedImage image)
    {
        var (copy, encoded) = await ImageEncoder.EncodeForChatAsync(image);
        var stream = new InMemoryRandomAccessStream();
        await stream.WriteAsync(encoded.AsBuffer());
        stream.Seek(0);

        var package = new DataPackage { RequestedOperation = DataPackageOperation.Copy };
        // "JFIF" is the clipboard format browsers, Office and chat apps read for JPEG.
        package.SetData(copy.IsJpeg ? "JFIF" : "PNG", stream.CloneStream());
        package.SetBitmap(RandomAccessStreamReference.CreateFromStream(stream));
        ClipboardWriter.Put(package);
        return copy;
    }

    /// <summary>Saves a PNG, by default in the colour space chosen in Colour &amp; HDR.</summary>
    public static async Task SaveAsync(CapturedImage image, StorageFile file, string? captaJson = null, ColourSpace? space = null)
    {
        using var png = await ImageEncoder.EncodePngAsync(image, captaJson, space ?? CaptureOptions.Current.ColourSpace);
        using var output = await file.OpenAsync(FileAccessMode.ReadWrite);
        output.Size = 0;
        await RandomAccessStream.CopyAndCloseAsync(png.GetInputStreamAt(0), output.GetOutputStreamAt(0));
    }

    public static string DefaultFileName() => $"Capta {DateTime.Now:yyyy-MM-dd HHmmss}";
}
