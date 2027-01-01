using System.Runtime.InteropServices.WindowsRuntime;
using Capta.Services;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;

namespace Capta.Capture;

/// <summary>Encodes captures as PNG (and JPEG, for a chat copy that fits no other way).</summary>
public static class ImageEncoder
{
    /// <summary>The keyword of the PNG tEXt chunk that holds a capture's details.</summary>
    public const string MetadataKeyword = "Capta";

    /// <param name="captaJson">Capture metadata for the "Capta" tEXt chunk (saved files only).</param>
    /// <param name="target">sRGB for the clipboard (Copy as file too) and Recent; saved files and Edit use the Colour &amp; HDR choice.</param>
    public static async Task<InMemoryRandomAccessStream> EncodePngAsync(CapturedImage image, string? captaJson = null,
        ColourSpace target = ColourSpace.Srgb)
    {
        var (pixels, space) = await ColourOutput.ConvertAsync(image, target);
        var stream = new InMemoryRandomAccessStream();
        var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, stream);
        encoder.SetPixelData(BitmapPixelFormat.Bgra8, image.HasTransparency ? BitmapAlphaMode.Premultiplied : BitmapAlphaMode.Ignore,
            (uint)image.Width, (uint)image.Height, 96, 96, pixels);
        if (space == ColourSpace.Srgb && CaptureOptions.Current.EmbedColourProfile)
        {
            try
            {
                // PNG sRGB chunk (rendering intent 0, perceptual): the pixels are sRGB.
                await encoder.BitmapProperties.SetPropertiesAsync(new Dictionary<string, BitmapTypedValue>
                {
                    ["/sRGB/RenderingIntent"] = new BitmapTypedValue((byte)0, Windows.Foundation.PropertyType.UInt8),
                });
            }
            catch (Exception)
            {
                // The encoder doesn't support the tag here; the PNG is still sRGB.
            }
        }
        if (captaJson is not null)
        {
            try
            {
                await encoder.BitmapProperties.SetPropertiesAsync(new Dictionary<string, BitmapTypedValue>
                {
                    ["/tEXt/{str=" + MetadataKeyword + "}"] = new BitmapTypedValue(captaJson, Windows.Foundation.PropertyType.String),
                });
            }
            catch (Exception ex)
            {
                Log.Error("Couldn't write capture metadata", ex);
            }
        }
        await encoder.FlushAsync();
        if (space == ColourSpace.DisplayP3)
            return await WithIccProfileAsync(stream, "Display P3", ColourOutput.DisplayP3Profile);
        stream.Seek(0);
        return stream;
    }

    /// <summary>Adds an iCCP chunk, which the WinRT encoder can't write. Disposes <paramref name="png"/>.</summary>
    private static async Task<InMemoryRandomAccessStream> WithIccProfileAsync(InMemoryRandomAccessStream png, string name, byte[] profile)
    {
        byte[] bytes;
        using (png)
            bytes = await ReadAllAsync(png);
        var tagged = new InMemoryRandomAccessStream();
        await tagged.WriteAsync(PngChunks.WithIccProfile(bytes, name, profile).AsBuffer());
        tagged.Seek(0);
        return tagged;
    }

    /// <summary>
    /// The "Copy for chat" image: sRGB (an HDR capture is already tone-mapped), no metadata, long edge at most
    /// <see cref="ChatImage.MaxEdge"/> and never scaled up. A PNG, made smaller until it fits in
    /// <see cref="ChatImage.MaxBytes"/>; a JPEG only when no PNG fits.
    /// </summary>
    public static async Task<(ChatCopy Copy, byte[] Encoded)> EncodeForChatAsync(CapturedImage image)
    {
        var (pixels, _) = await ColourOutput.ConvertAsync(image, ColourSpace.Srgb);
        return await ChatImage.FitAsync(image.Width, image.Height, async (width, height, jpeg) =>
        {
            // Always from the full-size capture: scaling a scaled copy again would blur it.
            var scaled = await Task.Run(() => ChatImage.Downscale(pixels, image.Width, image.Height, width, height));
            if (!jpeg) return await EncodeBareAsync(BitmapEncoder.PngEncoderId, scaled, width, height, image.HasTransparency, null);
            var flat = image.HasTransparency ? ChatImage.FlattenOnWhite(scaled) : scaled;
            var quality = new BitmapPropertySet
            {
                ["ImageQuality"] = new BitmapTypedValue(ChatImage.JpegQuality / 100f, Windows.Foundation.PropertyType.Single),
            };
            return await EncodeBareAsync(BitmapEncoder.JpegEncoderId, flat, width, height, false, quality);
        });
    }

    /// <summary>An encoded image with nothing but pixels in it: no color profile, no text chunks.</summary>
    private static async Task<byte[]> EncodeBareAsync(Guid encoderId, byte[] bgra, int width, int height,
        bool transparent, BitmapPropertySet? options)
    {
        using var stream = new InMemoryRandomAccessStream();
        var encoder = options is null
            ? await BitmapEncoder.CreateAsync(encoderId, stream)
            : await BitmapEncoder.CreateAsync(encoderId, stream, options);
        encoder.SetPixelData(BitmapPixelFormat.Bgra8, transparent ? BitmapAlphaMode.Premultiplied : BitmapAlphaMode.Ignore,
            (uint)width, (uint)height, 96, 96, bgra);
        await encoder.FlushAsync();
        return await ReadAllAsync(stream);
    }

    private static async Task<byte[]> ReadAllAsync(InMemoryRandomAccessStream stream)
    {
        var bytes = new byte[stream.Size];
        using var reader = new DataReader(stream.GetInputStreamAt(0));
        await reader.LoadAsync((uint)stream.Size);
        reader.ReadBytes(bytes);
        return bytes;
    }
}
