using System.Runtime.InteropServices.WindowsRuntime;
using System.Text.Json;
using Capta.Capture;
using Windows.Graphics;
using Windows.Graphics.Imaging;
using Windows.Storage;

namespace Capta.Services;

/// <summary>
/// The most recent captures, newest first (the tray flyout's "Recent"). Kept across restarts
/// as PNGs plus a small index in the Recent folder of <see cref="AppFolders.Data"/>; nothing leaves the device.
/// </summary>
public sealed class CaptureHistory
{
    public const int Capacity = 6;

    internal sealed record Entry(
        string File, CaptureMode Mode, bool WasHdr, int X, int Y, int Width, int Height,
        DateTimeOffset CapturedAt, string? SourceApp, string? WindowTitle, string? SavedPath,
        string? VideoPath = null, long VideoLengthMs = 0);

    private readonly List<CaptureResult> _items = [];
    private readonly Dictionary<CaptureResult, string> _files = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<CaptureResult> _imageChanged = new(ReferenceEqualityComparer.Instance); // guarded by itself
    private readonly SemaphoreSlim _io = new(1, 1);
    private readonly CoalescingWorker _saver;
    private readonly string _folder = Path.Combine(AppFolders.Data, "Recent");

    private string IndexPath => Path.Combine(_folder, "index.json");

    public CaptureHistory() => _saver = new CoalescingWorker(PersistAsync, ex => Log.Error("Couldn't save recent captures", ex));

    public IReadOnlyList<CaptureResult> Items => _items;

    /// <summary>Adds a capture to the front of the list. Call from the UI thread; the files are written in the background.</summary>
    public void Add(CaptureResult result)
    {
        _items.Insert(0, result);
        if (_items.Count > Capacity)
            _items.RemoveRange(Capacity, _items.Count - Capacity);
        _saver.Request();
    }

    /// <summary>Loads the list saved by a previous run. Missing or damaged files are skipped.</summary>
    public async Task LoadAsync()
    {
        await _io.WaitAsync();
        try
        {
            if (!File.Exists(IndexPath)) return;
            var entries = JsonSerializer.Deserialize(await File.ReadAllTextAsync(IndexPath), CaptaJson.Default.ListEntry) ?? [];
            foreach (var e in entries)
            {
                if (_items.Count >= Capacity) break; // captures taken while loading come first
                try
                {
                    if (e.VideoPath is not null && !File.Exists(e.VideoPath)) continue; // recording deleted
                    var image = await DecodeAsync(Path.Combine(_folder, e.File), transparent: e.Mode is CaptureMode.Freeform or CaptureMode.Window or CaptureMode.ActiveWindow);
                    var bounds = new RectInt32(e.X, e.Y, e.Width, e.Height);
                    var monitor = Monitors.AtPoint(new PointInt32(e.X + e.Width / 2, e.Y + e.Height / 2));
                    var result = new CaptureResult(image, monitor, bounds, e.Mode, e.WasHdr)
                    {
                        CapturedAt = e.CapturedAt,
                        SourceApp = e.SourceApp,
                        WindowTitle = e.WindowTitle,
                        SavedPath = e.SavedPath,
                        VideoPath = e.VideoPath,
                        VideoLength = TimeSpan.FromMilliseconds(e.VideoLengthMs),
                    };
                    _items.Add(result);
                    _files[result] = e.File;
                }
                catch (Exception ex)
                {
                    Log.Info($"Skipped a recent capture: {ex.Message}");
                }
            }
            Log.Info($"Loaded {_items.Count} recent captures");
        }
        catch (Exception ex)
        {
            Log.Error("Couldn't load recent captures", ex);
        }
        finally
        {
            _io.Release();
        }
    }

    /// <summary>A listed capture's image was replaced (the editor's Done), so its saved copy is written again.</summary>
    public void ImageChanged(CaptureResult result)
    {
        lock (_imageChanged) _imageChanged.Add(result);
        _saver.Request();
    }

    /// <summary>Re-writes the index (e.g. after a capture is saved and gains a path).</summary>
    public void Update() => _saver.Request();

    /// <summary>Completes once the saves requested so far have finished; used at exit so the last capture isn't lost.</summary>
    public Task FlushAsync() => _saver.FlushAsync();

    /// <summary>
    /// Writes whatever is out of date: the PNG of each listed capture that has none yet, then the index, then removes
    /// files that fell off the list. Requests made while this runs are folded into one more pass, so a burst of captures
    /// encodes each image once, skips ones already pushed off the list, and rewrites the index a few times, not once each.
    /// </summary>
    private async Task PersistAsync()
    {
        await _io.WaitAsync();
        try
        {
            Directory.CreateDirectory(_folder);
            lock (_imageChanged)
            {
                foreach (var changed in _imageChanged) _files.Remove(changed);
                _imageChanged.Clear();
            }

            // The list can change while an image is encoding, so work from a copy and re-check each item.
            foreach (var item in _items.ToList())
            {
                if (!IsListed(item) || _files.ContainsKey(item)) continue;
                try
                {
                    var name = $"{item.CapturedAt.UtcTicks}.png";
                    await WriteAtomicAsync(Path.Combine(_folder, name), async file =>
                    {
                        using var png = await ImageEncoder.EncodePngAsync(item.Image);
                        await png.AsStreamForRead().CopyToAsync(file);
                    });
                    _files[item] = name;
                }
                catch (Exception ex)
                {
                    Log.Error("Couldn't save a recent capture's image", ex); // the rest of the list is still saved
                }
            }

            // With Redact personal info on, the saved index shouldn't keep an email address or number that a window title shows.
            var redact = Settings.AutoRedact;
            var entries = _items.Where(_files.ContainsKey).Select(r => new Entry(
                _files[r], r.Mode, r.WasHdr, r.ScreenBounds.X, r.ScreenBounds.Y, r.ScreenBounds.Width, r.ScreenBounds.Height,
                r.CapturedAt, r.SourceApp, redact ? PersonalInfo.Scrub(r.WindowTitle) : r.WindowTitle, r.SavedPath, r.VideoPath,
                (long)r.VideoLength.TotalMilliseconds)).ToList();
            var json = JsonSerializer.Serialize(entries, CaptaJson.Default.ListEntry);
            await WriteAtomicAsync(IndexPath, async file => await file.WriteAsync(System.Text.Encoding.UTF8.GetBytes(json)));

            // Drop images that fell off the list, and any half-written file left by an earlier exit.
            var keep = entries.Select(e => e.File).ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var stale in _files.Where(kv => !IsListed(kv.Key)).Select(kv => kv.Key).ToList())
                _files.Remove(stale);
            foreach (var path in Directory.EnumerateFiles(_folder).ToList())
            {
                var ext = Path.GetExtension(path);
                var orphanImage = ext.Equals(".png", StringComparison.OrdinalIgnoreCase) && !keep.Contains(Path.GetFileName(path));
                if (orphanImage || ext.Equals(".tmp", StringComparison.OrdinalIgnoreCase))
                    File.Delete(path);
            }
        }
        finally
        {
            _io.Release();
        }
    }

    /// <summary>
    /// Writes to a temporary file and moves it into place, so quitting or crashing mid-write can't leave a truncated
    /// file (a cut-off index.json would lose the whole list on the next start).
    /// </summary>
    private static async Task WriteAtomicAsync(string path, Func<FileStream, Task> write)
    {
        var temp = path + ".tmp";
        await using (var file = File.Create(temp))
            await write(file);
        File.Move(temp, path, overwrite: true);
    }

    private bool IsListed(CaptureResult r) => _items.Any(i => ReferenceEquals(i, r));

    private static async Task<CapturedImage> DecodeAsync(string path, bool transparent)
    {
        var file = await StorageFile.GetFileFromPathAsync(path);
        using var stream = await file.OpenReadAsync();
        var decoder = await BitmapDecoder.CreateAsync(stream);
        using var bitmap = await decoder.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied);
        var pixels = new byte[bitmap.PixelWidth * bitmap.PixelHeight * 4];
        bitmap.CopyToBuffer(pixels.AsBuffer());
        return new CapturedImage(bitmap.PixelWidth, bitmap.PixelHeight, pixels) { HasTransparency = transparent };
    }
}
