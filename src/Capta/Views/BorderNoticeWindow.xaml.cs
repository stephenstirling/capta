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

        // Windows greys the second switch out until the first is on, so name both.
        DetailText.Text = "It surrounds what you capture, because of a Windows setting. To remove it, turn on "
            + "\u201CLet apps turn off the screenshot border\u201D, then "
            + (AppFolders.IsPackaged ? "Capta" : "\u201CLet desktop apps turn off the screenshot border\u201D") + " under it.";
        Panel.SizeChanged += (_, _) => Place();
        Closed += (_, _) => { if (_card is not null) _card.Changed -= OnCardChanged; };
    }

    private AppWindow? _card;
    private RectInt32 _area;

    /// <param name="card">The capture card, which has the same corner: the notice stays above it.</param>
    public void Show(AppWindow? card)
    {
        _card = card;
        if (_card is not null) _card.Changed += OnCardChanged; // it settles on its size and place after it is shown
        _area = WindowHelper.CursorWorkArea();
        // Move first so the window adopts the target monitor's DPI before sizing.
        AppWindow.Move(new PointInt32(_area.X + _area.Width / 2, _area.Y + _area.Height / 2));
        Place();
        this.BringToFront();
    }

    private void OnCardChanged(AppWindow sender, AppWindowChangedEventArgs args)
    {
        if (args.DidPositionChange || args.DidSizeChange || args.DidVisibilityChange) Place();
    }

    private void Place()
    {
        var scale = this.GetScale();
        Root.Measure(new Windows.Foundation.Size(double.PositiveInfinity, double.PositiveInfinity));
        var pad = Root.Padding;
        this.ResizeDip(Root.DesiredSize.Width, Root.DesiredSize.Height);
        var size = AppWindow.Size;
        var x = _area.X + _area.Width - size.Width - (int)((MarginDip - pad.Right) * scale);
        var bottom = _area.Y + _area.Height - (int)((MarginDip - pad.Bottom) * scale);
        if (_card is { IsVisible: true } card && card.Position.X < x + size.Width && card.Position.X + card.Size.Width > x
            && card.Position.Y < bottom && card.Position.Y + card.Size.Height > bottom - size.Height)
            bottom = Math.Max(_area.Y + size.Height, card.Position.Y);
        AppWindow.Move(new PointInt32(x, bottom - size.Height));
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
