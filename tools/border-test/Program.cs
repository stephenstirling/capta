// A program without a package captures the screen and a window with and without IsBorderRequired, and takes an ordinary
// (GDI) picture of the screen meanwhile, which shows whatever Windows drew around the captured thing. Every pixel at the edges that
// differs from a picture taken with nothing captured is the border. Writes result.txt and the pictures to a folder.
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Text;
using Capta.Capture;
using Windows.Graphics.Capture;
using Windows.Graphics.DirectX;

namespace BorderTest;

internal static class Program
{
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern int GetCurrentPackageFullName(ref int length, StringBuilder? name);
    [DllImport("user32.dll")] private static extern nint MonitorFromWindow(nint hwnd, uint flags);

    private static readonly Color Back = Color.FromArgb(0x60, 0x60, 0x60);
    private static readonly Color Front = Color.FromArgb(0xA0, 0xA0, 0xA0);
    private static readonly StringBuilder Report = new();
    private static string s_folder = "";
    private static Bitmap? s_before; // nothing captured

    private static void Say(string line) => Report.AppendLine(line);

    [STAThread]
    private static int Main(string[] args)
    {
        s_folder = Directory.CreateDirectory(args.Length > 0 ? args[0] : Path.Combine(AppContext.BaseDirectory, "border-test")).FullName;
        ApplicationConfiguration.Initialize();
        var length = 0;
        const int noPackage = 15700; // APPMODEL_ERROR_NO_PACKAGE
        Say($"Windows {Environment.OSVersion.Version}, {RuntimeInformation.ProcessArchitecture} program on {RuntimeInformation.OSArchitecture}");
        Say($"Has a package: {GetCurrentPackageFullName(ref length, null) != noPackage}");

        var screen = Screen.PrimaryScreen!.Bounds;
        var back = Plain(Back, screen);
        var front = Plain(Front, new Rectangle(screen.X + screen.Width / 4, screen.Y + screen.Height / 4, screen.Width / 2, screen.Height / 2));
        var code = 1;
        back.Shown += async (_, _) =>
        {
            try
            {
                front.Show();
                await Task.Delay(1500);
                await RunAsync(screen, back, front);
                code = 0;
            }
            catch (Exception ex) { Say("FAILED: " + ex); }
            File.WriteAllText(Path.Combine(s_folder, "result.txt"), Report.ToString());
            Application.Exit();
        };
        Application.Run(back);
        return code;
    }

    private static Form Plain(Color color, Rectangle bounds) => new()
    {
        FormBorderStyle = FormBorderStyle.None, StartPosition = FormStartPosition.Manual, Bounds = bounds,
        BackColor = color, TopMost = true, // an ordinary top-level window: Windows refuses to capture others
    };

    private static async Task RunAsync(Rectangle screen, Form back, Form front)
    {
        using var d3d = Direct3D.Create();
        var monitor = WinRTInterop.CreateItemForMonitor(MonitorFromWindow(back.Handle, 2));
        var window = WinRTInterop.CreateItemForWindow(front.Handle);

        Look("0 nothing captured", screen, front.Bounds);
        Look("00 nothing captured, again", screen, front.Bounds);
        // The ordinary border before and after each borderless try, so a missing border can't be a border that's late.
        foreach (var (name, item) in new[] { ("screen", monitor), ("window", window) })
        {
            await CaptureAsync(d3d, item, $"{name} 1 border left on", null, screen, front.Bounds);
            await CaptureAsync(d3d, item, $"{name} 2 border off, without asking", false, screen, front.Bounds);
            await CaptureAsync(d3d, item, $"{name} 3 border left on", null, screen, front.Bounds);
        }
        try { Say($"Asking Windows for borderless capture: {await GraphicsCaptureAccess.RequestAccessAsync(GraphicsCaptureAccessKind.Borderless)}"); }
        catch (Exception ex) { Say($"Asking Windows for borderless capture failed: {ex.GetType().Name} 0x{ex.HResult:X8} {ex.Message}"); }
        foreach (var (name, item) in new[] { ("screen", monitor), ("window", window) })
        {
            await CaptureAsync(d3d, item, $"{name} 4 border off, after asking", false, screen, front.Bounds);
            await CaptureAsync(d3d, item, $"{name} 5 border left on", null, screen, front.Bounds);
        }
    }

    private static async Task CaptureAsync(Direct3D d3d, GraphicsCaptureItem item, string name, bool? border, Rectangle screen, Rectangle window)
    {
        using (var pool = Direct3D11CaptureFramePool.CreateFreeThreaded(d3d.WinRTDevice, DirectXPixelFormat.R16G16B16A16Float, 2, item.Size))
        using (var session = pool.CreateCaptureSession(item))
        {
            var frames = 0;
            pool.FrameArrived += (p, _) => { using var frame = p.TryGetNextFrame(); if (frame is not null) Interlocked.Increment(ref frames); };
            if (border is { } wanted)
            {
                try { session.IsBorderRequired = wanted; }
                catch (Exception ex) { Say($"{name}: refused, {ex.GetType().Name} 0x{ex.HResult:X8} {ex.Message}"); }
            }
            session.StartCapture();
            await Task.Delay(1200);
            Look($"{name} [IsBorderRequired={session.IsBorderRequired}, frames={frames}]", screen, window);
        }
        await Task.Delay(700);
    }

    private static void Look(string name, Rectangle screen, Rectangle window)
    {
        var picture = new Bitmap(screen.Width, screen.Height, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(picture)) g.CopyFromScreen(screen.Location, Point.Empty, screen.Size);
        window.Offset(-screen.X, -screen.Y);
        var other = new Dictionary<int, int>();
        var around = Rectangle.Inflate(window, 12, 12);
        var inside = Rectangle.Inflate(window, -12, -12);
        int atScreenEdge = 0, atWindowEdge = 0;
        for (var y = 0; y < screen.Height; y++)
        for (var x = 0; x < screen.Width; x++)
        {
            var screenEdge = x < 12 || y < 12 || x >= screen.Width - 12 || y >= screen.Height - 12;
            var windowEdge = around.Contains(x, y) && !inside.Contains(x, y);
            if (!screenEdge && !windowEdge) continue;
            var c = picture.GetPixel(x, y);
            if (s_before is null || c.ToArgb() == s_before.GetPixel(x, y).ToArgb()) continue;
            if (screenEdge) atScreenEdge++; else atWindowEdge++;
            other[c.ToArgb()] = other.GetValueOrDefault(c.ToArgb()) + 1;
        }
        var top = string.Join(" ", other.OrderByDescending(p => p.Value).Take(3).Select(p => $"#{p.Key & 0xFFFFFF:X6}x{p.Value}"));
        Say($"{name}: {(atScreenEdge + atWindowEdge > 0 ? "BORDER" : "no border")}, pixels at the screen's edge {atScreenEdge}, at the window's edge {atWindowEdge} {top}");
        picture.Save(Path.Combine(s_folder, string.Concat(name.Split('[')[0].Trim().Split(Path.GetInvalidFileNameChars())) + ".png"));
        if (s_before is null) s_before = picture; else picture.Dispose();
    }
}
