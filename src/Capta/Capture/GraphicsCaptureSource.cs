using Windows.Graphics.Capture;
using Windows.Graphics.DirectX;
using static Capta.Interop.NativeMethods;

namespace Capta.Capture;

/// <summary>
/// Captures monitors and windows with Windows.Graphics.Capture in FP16 (scRGB) and
/// tone-maps to SDR using each display's AdvancedColorInfo.SdrWhiteLevelInNits.
/// </summary>
public sealed class GraphicsCaptureSource : IScreenSource, IDisposable
{
    private static readonly TimeSpan FrameTimeout = TimeSpan.FromSeconds(2);

    private Direct3D? _d3d;
    private bool _borderlessRequested;

    public Task<CapturedImage> CaptureMonitorAsync(MonitorInfo monitor) => CaptureMonitorAsync(monitor, includeCursor: false);

    public async Task<CapturedImage> CaptureMonitorAsync(MonitorInfo monitor, bool includeCursor)
    {
        var item = WinRTInterop.CreateItemForMonitor(monitor.Handle);
        var (pixels, w, h) = await GrabAsync(item, includeCursor);
        return await ToImageAsync(pixels, w, h, monitor.Handle);
    }

    public async Task<CapturedImage> CaptureWindowAsync(nint hwnd)
    {
        var item = WinRTInterop.CreateItemForWindow(hwnd);
        var (pixels, w, h) = await GrabAsync(item, CaptureOptions.Current.IncludeCursor);
        var monitor = MonitorFromWindow(hwnd, MONITOR_DEFAULTTONEAREST);
        // Windows 11 windows have rounded corners; the frame is transparent outside them.
        return await ToImageAsync(pixels, w, h, monitor, keepAlpha: HasUsableAlpha(pixels));
    }

    /// <summary>
    /// Whether a window frame's alpha channel can be trusted: most of the window is opaque. If a driver
    /// or window left alpha at zero everywhere, keeping it would turn the whole capture transparent.
    /// </summary>
    private static bool HasUsableAlpha(ushort[] fp16)
    {
        var opaque = (Half)0.999f;
        int pixels = fp16.Length / 4, step = Math.Max(1, pixels / 10_000), sampled = 0, solid = 0;
        for (var p = 0; p < pixels; p += step, sampled++)
            if (BitConverter.UInt16BitsToHalf(fp16[p * 4 + 3]) >= opaque) solid++;
        return sampled > 0 && solid * 2 >= sampled;
    }

    /// <summary>
    /// The SDR image. From an HDR display it keeps the FP16 original (and how it was tone-mapped);
    /// from an SDR display it notes the display's profile when captures are corrected for it.
    /// </summary>
    private static async Task<CapturedImage> ToImageAsync(ushort[] fp16, int width, int height, nint hmonitor, bool keepAlpha = false)
    {
        var options = CaptureOptions.Current;
        var white = SdrWhiteLevel(hmonitor);
        // Measured once on the whole frame: crops mapped again later must use the same peaks.
        ToneMapper.FramePeaks? peaks = options.RollOff == HighlightRollOff.Clip ? null : ToneMapper.MeasurePeaks(fp16);
        var sdr = ToneMapper.ToSdr(fp16, width, height, white, options.RollOff, peaks: peaks, keepAlpha: keepAlpha);
        if (IsHdr(hmonitor))
            return new CapturedImage(width, height, sdr.Pixels) { HdrPixels = fp16, ToneMap = new HdrToneMap(white, options.RollOff, peaks), HasTransparency = sdr.HasTransparency };
        if (options.CorrectMonitorProfiles && await MonitorProfileAsync(hmonitor) is { } profile)
            return new CapturedImage(width, height, sdr.Pixels) { SourceProfile = profile, HasTransparency = sdr.HasTransparency };
        return sdr;
    }

    /// <summary>
    /// The ICC profile of an SDR display that Windows doesn't colour-manage itself. Null for HDR and
    /// Auto Color Management displays, when no profile is set, or if it can't be read.
    /// </summary>
    public static async Task<byte[]?> MonitorProfileAsync(nint hmonitor)
    {
        try
        {
            var display = WinRTInterop.GetDisplayInformation(hmonitor);
            if (display.GetAdvancedColorInfo().CurrentAdvancedColorKind != Windows.Graphics.Display.AdvancedColorKind.StandardDynamicRange)
                return null;
            using var stream = await display.GetColorProfileAsync();
            if (stream is null || stream.Size == 0) return null;
            using var bytes = new MemoryStream();
            await stream.AsStreamForRead().CopyToAsync(bytes);
            return bytes.ToArray();
        }
        catch (Exception ex)
        {
            Capta.Services.Log.Info($"Display colour profile unavailable: {ex.Message}");
            return null;
        }
    }

    /// <summary>
    /// HDR state, whether an SDR display uses Auto Color Management, and the Windows SDR white level
    /// for a monitor (null if unavailable).
    /// </summary>
    public static (bool Hdr, bool AutoColour, float SdrWhiteNits)? DisplayColour(nint hmonitor)
    {
        try
        {
            var info = WinRTInterop.GetDisplayInformation(hmonitor).GetAdvancedColorInfo();
            return (info.CurrentAdvancedColorKind == Windows.Graphics.Display.AdvancedColorKind.HighDynamicRange,
                info.CurrentAdvancedColorKind == Windows.Graphics.Display.AdvancedColorKind.WideColorGamut,
                (float)info.SdrWhiteLevelInNits);
        }
        catch
        {
            return null;
        }
    }

    /// <summary>Whether the monitor is currently showing HDR (captures will be tone-mapped).</summary>
    public static bool IsHdr(nint hmonitor)
    {
        try
        {
            return WinRTInterop.GetDisplayInformation(hmonitor).GetAdvancedColorInfo().CurrentAdvancedColorKind
                == Windows.Graphics.Display.AdvancedColorKind.HighDynamicRange;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// SDR white in nits for the monitor: the Windows value (or the user's override) on an HDR
    /// display; 80 (the scRGB reference) when SDR or unknown.
    /// </summary>
    private static float SdrWhiteLevel(nint hmonitor)
    {
        try
        {
            var info = WinRTInterop.GetDisplayInformation(hmonitor).GetAdvancedColorInfo();
            if (info.CurrentAdvancedColorKind != Windows.Graphics.Display.AdvancedColorKind.HighDynamicRange)
                return 80f;
            var options = CaptureOptions.Current;
            return options.MatchWindowsSdrWhite ? (float)info.SdrWhiteLevelInNits : options.SdrWhiteNits;
        }
        catch (Exception ex)
        {
            Capta.Services.Log.Info($"AdvancedColorInfo unavailable: {ex.Message}");
            return 80f;
        }
    }

    /// <summary>
    /// Grabs one frame. When the GPU device was lost since the last capture (after sleep, or a driver reset) the first attempt
    /// fails, so it is retried once on a fresh device instead of showing an error for a capture that would now succeed.
    /// </summary>
    private async Task<(ushort[] Pixels, int Width, int Height)> GrabAsync(GraphicsCaptureItem item, bool includeCursor = false)
    {
        try
        {
            return await GrabOnceAsync(item, includeCursor);
        }
        catch (Exception ex) when (DeviceLoss.IsDeviceLost(ex))
        {
            Capta.Services.Log.Info($"Graphics device lost ({ex.Message}); retrying on a new device");
        }
        try
        {
            return await GrabOnceAsync(item, includeCursor);
        }
        catch (Exception ex) when (DeviceLoss.IsDeviceLost(ex))
        {
            throw new InvalidOperationException("The graphics driver reset while capturing. Try again.", ex);
        }
    }

    private async Task<(ushort[] Pixels, int Width, int Height)> GrabOnceAsync(GraphicsCaptureItem item, bool includeCursor)
    {
        await EnsureBorderlessAccessAsync();
        var d3d = _d3d ??= Direct3D.Create();
        try
        {
            using var pool = Direct3D11CaptureFramePool.CreateFreeThreaded(
                d3d.WinRTDevice, DirectXPixelFormat.R16G16B16A16Float, 1, item.Size);
            using var session = pool.CreateCaptureSession(item);
            session.IsCursorCaptureEnabled = includeCursor;
            try { session.IsBorderRequired = false; }
            catch (Exception ex) { Capta.Services.Log.Info($"Borderless capture unavailable: {ex.Message}"); }

            var arrived = new TaskCompletionSource<(ushort[], int, int)>(TaskCreationOptions.RunContinuationsAsynchronously);
            pool.FrameArrived += (p, _) =>
            {
                using var frame = p.TryGetNextFrame();
                if (frame is null || arrived.Task.IsCompleted) return;
                try
                {
                    var pixels = d3d.ReadFp16(frame.Surface, out var w, out var h);
                    arrived.TrySetResult((pixels, w, h));
                }
                catch (Exception ex)
                {
                    arrived.TrySetException(ex);
                }
            };

            session.StartCapture();
            return await arrived.Task.WaitAsync(FrameTimeout);
        }
        catch
        {
            // Drop the device in case it was lost: the next attempt creates a new one.
            _d3d?.Dispose();
            _d3d = null;
            throw;
        }
    }

    private async Task EnsureBorderlessAccessAsync()
    {
        if (_borderlessRequested) return;
        _borderlessRequested = true;
        try
        {
            await GraphicsCaptureAccess.RequestAccessAsync(GraphicsCaptureAccessKind.Borderless);
        }
        catch (Exception ex)
        {
            Capta.Services.Log.Info($"Borderless access request failed: {ex.Message}");
        }
    }

    public void Dispose()
    {
        _d3d?.Dispose();
        _d3d = null;
    }
}
