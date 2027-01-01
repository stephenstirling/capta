using Capta.Capture;
using Capta.Interop;
using Capta.Services;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Input;
using Windows.Graphics;

namespace Capta.Views;

/// <summary>
/// "Windows adds a yellow border", once, after the first capture on a PC where Windows' screenshot border setting is off.
/// It opens that setting; only the user changes it. Sits above the capture card and stays until dismissed.
/// </summary>
public sealed partial class BorderNoticeWindow : Window
{
    /// <summary>Gap between the panel and the work-area edges.</summary>
    private const double MarginDip = 24;

    public BorderNoticeWindow()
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

        Panel.SizeChanged += (_, _) =>
        {
            ShadowHost.Width = Panel.ActualWidth;
            ShadowHost.Height = Panel.ActualHeight;
        };
        ShadowHost.HorizontalAlignment = Panel.HorizontalAlignment = HorizontalAlignment.Left;
        ShadowHost.VerticalAlignment = Panel.VerticalAlignment = VerticalAlignment.Top;
        Interop.Shadow.Attach(ShadowHost, cornerRadius: 16, offsetY: 2, blur: 8, opacity: 0.22);
        Interop.ClickThroughMargins.Attach(this, Panel);

        DetailText.Text = "It surrounds what you capture, because of a Windows setting. To remove it, turn on "
            + (AppFolders.IsPackaged ? "the switch for Capta." : "\u201CLet desktop apps turn off the screenshot border\u201D.");
    }

    /// <param name="above">The capture card, which has the same corner.</param>
    public void Show(AppWindow? above)
    {
        var area = WindowHelper.CursorWorkArea();
        // Move first so the window adopts the target monitor's DPI before sizing.
        AppWindow.Move(new PointInt32(area.X + area.Width / 2, area.Y + area.Height / 2));
        var scale = this.GetScale();

        Root.Measure(new Windows.Foundation.Size(double.PositiveInfinity, double.PositiveInfinity));
        var pad = Root.Padding;
        this.ResizeDip(Root.DesiredSize.Width, Root.DesiredSize.Height);
        var size = AppWindow.Size;
        var bottom = area.Y + area.Height - (int)((MarginDip - pad.Bottom) * scale);
        if (above is { IsVisible: true } && above.Position.Y > area.Y + size.Height && above.Position.Y < bottom)
            bottom = above.Position.Y;
        AppWindow.Move(new PointInt32(area.X + area.Width - size.Width - (int)((MarginDip - pad.Right) * scale), bottom - size.Height));
        this.BringToFront();
    }

    private async void OnOpenSetting(object sender, RoutedEventArgs e)
    {
        await Links.OpenAsync(BorderAccess.SettingsUri);
        Close();
    }

    private void OnClose(object sender, RoutedEventArgs e) => Close();

    private void OnEscape(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        args.Handled = true;
        Close();
    }
}
