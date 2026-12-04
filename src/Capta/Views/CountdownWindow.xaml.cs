using Capta.Interop;
using Capta.Services;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Windows.Graphics;

namespace Capta.Views;

/// <summary>
/// The capture delay made visible: "Capturing in 3 · Cancel" near the bottom of the screen the cursor is on,
/// counting down each second. It never takes focus, so a menu or tooltip the person opened for the capture stays
/// open, and it is excluded from captures and closed before the capture runs, so it never appears in one.
/// </summary>
public sealed partial class CountdownWindow : Window
{
    private readonly TaskCompletionSource _cancelled = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>Counts <paramref name="seconds"/> down on screen. False when the person pressed Cancel.</summary>
    public static async Task<bool> RunAsync(int seconds)
    {
        if (seconds <= 0) return true;
        var window = new CountdownWindow();
        try
        {
            for (var left = seconds; left > 0; left--)
            {
                window.SecondsText.Text = left.ToString();
                if (left == seconds) window.ShowOnCursorMonitor();
                var tick = Task.Delay(TimeSpan.FromSeconds(1));
                if (await Task.WhenAny(tick, window._cancelled.Task) != tick)
                {
                    Log.Info("Capture delay cancelled");
                    return false;
                }
            }
            return true;
        }
        finally
        {
            window.Close();
        }
    }

    private CountdownWindow()
    {
        InitializeComponent();
        ThemeService.Register(this);
        ExtendsContentIntoTitleBar = true;

        var presenter = OverlappedPresenter.Create();
        presenter.SetBorderAndTitleBar(hasBorder: false, hasTitleBar: false);
        presenter.IsResizable = false;
        presenter.IsMaximizable = false;
        presenter.IsMinimizable = false;
        presenter.IsAlwaysOnTop = true;
        AppWindow.SetPresenter(presenter);
        AppWindow.IsShownInSwitchers = false;
        AppWindow.SetIcon("Assets/Capta.ico");
        TransparentBackdrop.PrepareWindow(this);
        CaptureExclusion.Apply(this);

        Interop.Shadow.Attach(ShadowHost, cornerRadius: 16, offsetY: 2, blur: 8, opacity: 0.22);
        Interop.ClickThroughMargins.Attach(this, Panel);
    }

    /// <summary>Centred near the bottom of the work area, above the taskbar, where it rarely covers what's being set up.</summary>
    private void ShowOnCursorMonitor()
    {
        var area = WindowHelper.CursorWorkArea();
        AppWindow.Move(new PointInt32(area.X + area.Width / 2, area.Y + area.Height / 2)); // adopt the monitor's DPI
        Root.Measure(new Windows.Foundation.Size(double.PositiveInfinity, double.PositiveInfinity));
        this.ResizeDip(Root.DesiredSize.Width, Root.DesiredSize.Height);

        var scale = this.GetScale();
        var size = AppWindow.Size;
        var bottomGap = (int)(32 * scale);
        AppWindow.Move(new PointInt32(
            area.X + (area.Width - size.Width) / 2,
            area.Y + area.Height - size.Height - bottomGap));
        AppWindow.Show(activateWindow: false);
    }

    private void OnCancel(object sender, RoutedEventArgs e) => _cancelled.TrySetResult();
}
