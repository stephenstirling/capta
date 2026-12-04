using System.Numerics;
using Capta.Capture;
using Capta.Controls;
using Capta.Editor;
using Capta.Interop;
using Capta.Services;
using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.UI;
using Microsoft.Graphics.Canvas.UI.Xaml;
using Microsoft.UI;
using Microsoft.UI.Input;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Stirling.Shared;
using Windows.Graphics;
using Windows.System;
using Windows.UI;

namespace Capta.Views;

public enum EditorTool { Select, Crop, Pen, Highlighter, Arrow, Shape, Text, Step, Blur, Pixelate, Eraser }

/// <summary>
/// The markup editor (design/mockups/Editor.html): tools along the top, the capture on a canvas, and a side panel with
/// the capture's details, personal info found in it and its text. Marks are kept as a <see cref="MarkupDocument"/> in
/// image pixels and drawn with Win2D; nothing touches the capture until Done, which writes the marked-up image back to
/// it, copies it and closes. Copy, Save as and Pin work on the marked-up image without closing.
/// </summary>
public sealed partial class EditorWindow : Window
{
    private static readonly (string Name, Color Colour)[] Palette =
    [
        ("Amber", StirlingColors.Accent),
        ("Orange-red", StirlingColors.MarkupRed),
        ("Blue", StirlingColors.MarkupBlue),
        ("White", StirlingColors.MarkupWhite),
    ];

    private static readonly int[] LineWidths = [2, 4, 6, 8];
    private const float ViewMargin = 40; // DIPs kept clear around the image when it is fitted
    private const float HitTolerance = 6; // DIPs on screen
    private static EditorTool s_lastTool = EditorTool.Arrow;
    private static int s_lastColour;
    private static int s_lastWidth = 4;

    private readonly CaptureResult _capture;
    private readonly MarkupDocument _document;
    private readonly float _unit; // capture pixels per DIP on the screen it came from: marks keep their on-screen size
    private CapturedImage _source;
    private CanvasBitmap? _image;
    private CanvasBitmap? _pixelated;

    private EditorTool _tool = s_lastTool;
    private int _colourIndex = s_lastColour;
    private int _lineWidth = s_lastWidth;

    private float _scale = 1; // DIPs per image pixel
    private Vector2 _offset; // where image pixel (0, 0) is on the canvas, in DIPs
    private bool _fitted = true;

    private Mark? _draft; // the mark being drawn
    private Mark? _selected;
    private Mark? _moving; // the selected mark as it was when the drag started
    private Vector2 _dragStart;
    private bool _dragging;
    private readonly List<Vector2> _strokePoints = [];
    private readonly HashSet<Mark> _erased = [];
    private MarkRect? _cropDraft;
    private TextMark? _editingText; // null while typing a new callout
    private Vector2 _textAt;
    private bool _textOpen;

    private string? _ocrText;
    private bool _closing;

    /// <summary>Done was pressed: the capture now holds the marked-up image, already copied to the clipboard.</summary>
    public event Action<CaptureResult>? Applied;

    public event Action<CaptureResult>? PinRequested;

    public EditorWindow(CaptureResult capture)
    {
        _capture = capture;
        _source = capture.Image;
        _document = new MarkupDocument(_source.Width, _source.Height);
        _unit = PixelsPerDip(capture.Monitor);

        InitializeComponent();
        ThemeService.Register(this);
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(TitleRow);
        AppWindow.TitleBar.PreferredHeightOption = TitleBarHeightOption.Standard;
        AppWindow.TitleBar.ButtonBackgroundColor = Colors.Transparent;
        AppWindow.TitleBar.ButtonInactiveBackgroundColor = Colors.Transparent;
        AppWindow.SetIcon("Assets/Capta.ico");
        Title = $"{DisplayName} · Capta";
        TitleText.Text = DisplayName;

        BuildSwatches();
        BuildSizeMenu();
        SelectTool(_tool);
        SelectColour(_colourIndex);
        SelectLineWidth(_lineWidth);
        BuildAccelerators();
        ShowDetails();
        ShowRedaction();
        UpdateStatusBar();

        _document.Changed += () =>
        {
            if (_selected is not null && !_document.State.Marks.Contains(_selected)) _selected = null;
            UndoButton.IsEnabled = _document.CanUndo;
            RedoButton.IsEnabled = _document.CanRedo;
            UpdateStatusBar();
            ShowDetails();
            Fit(force: false);
            Canvas.Invalidate();
        };

        AppWindow.Closing += OnClosing;
        Closed += (_, _) =>
        {
            Canvas.RemoveFromVisualTree(); // releases the GPU resources now rather than at garbage collection
            _image?.Dispose();
            _pixelated?.Dispose();
        };
        _ = ReadTextAsync();
    }

    private string DisplayName => _capture.SavedPath is { } path ? Path.GetFileName(path)
        : $"Capture {_capture.CapturedAt:yyyy-MM-dd HH.mm}";

    /// <summary>Opens the editor at most 1440 × 900 DIPs, inside the work area of the screen the capture came from.</summary>
    public void ShowOnMonitor()
    {
        var area = _capture.Monitor.WorkArea;
        AppWindow.Move(new PointInt32(area.X + area.Width / 2, area.Y + area.Height / 2)); // adopt that screen's DPI
        var scale = this.GetScale();
        var width = Math.Min(1440 * scale, area.Width * 0.92);
        var height = Math.Min(900 * scale, area.Height * 0.92);
        AppWindow.MoveAndResize(new RectInt32(
            area.X + (int)((area.Width - width) / 2), area.Y + (int)((area.Height - height) / 2), (int)width, (int)height));
        this.BringToFront();
        Canvas.Focus(FocusState.Programmatic);
    }

    private static float PixelsPerDip(MonitorInfo monitor)
    {
        try
        {
            return (float)Math.Max(1, WinRTInterop.GetDisplayInformation(monitor.Handle).RawPixelsPerViewPixel);
        }
        catch (Exception ex)
        {
            Log.Info($"Display scale unavailable, marks use 1 pixel per DIP: {ex.Message}");
            return 1;
        }
    }

    // ---- Tools, colours, line width ----

    private void BuildSwatches()
    {
        for (var i = 0; i < Palette.Length; i++)
        {
            var index = i;
            var ring = new Microsoft.UI.Xaml.Shapes.Ellipse
            {
                Width = 28,
                Height = 28,
                StrokeThickness = 2,
                Stroke = (Brush)Application.Current.Resources["CaptaTextBrush"],
                Visibility = Visibility.Collapsed,
            };
            var dot = new Microsoft.UI.Xaml.Shapes.Ellipse { Width = 20, Height = 20, Fill = new SolidColorBrush(Palette[i].Colour) };
            var content = new Grid();
            content.Children.Add(ring);
            content.Children.Add(dot);
            var button = new Button
            {
                Style = (Style)Root.Resources["Swatch"],
                Content = content,
                Tag = ring,
            };
            ToolTipService.SetToolTip(button, Palette[i].Name);
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(button, Palette[i].Name);
            button.Click += (_, _) => SelectColour(index);
            Swatches.Children.Add(button);
        }
    }

    private void BuildSizeMenu()
    {
        foreach (var width in LineWidths)
        {
            var item = new RadioMenuFlyoutItem { Text = $"{width} px", GroupName = "width", Tag = width };
            item.Click += (_, _) => SelectLineWidth(width);
            SizeMenu.Items.Add(item);
        }
    }

    private void OnTool(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string name } && Enum.TryParse<EditorTool>(name, out var tool)) SelectTool(tool);
    }

    private void SelectTool(EditorTool tool)
    {
        CommitText();
        _tool = s_lastTool = tool;
        _cropDraft = null;
        if (tool != EditorTool.Select) _selected = null;
        foreach (var child in ToolButtons.Children)
            if (child is ToggleButton { Tag: string name } button) button.IsChecked = name == tool.ToString();
        Canvas.Invalidate();
    }

    private void SelectColour(int index)
    {
        _colourIndex = s_lastColour = index;
        for (var i = 0; i < Swatches.Children.Count; i++)
            if (Swatches.Children[i] is Button { Tag: UIElement ring }) ring.Visibility = i == index ? Visibility.Visible : Visibility.Collapsed;
        // Choosing a colour with a mark selected recolours it, as in other markup tools.
        if (_selected is not null && WithColour(_selected, Colour) is { } recoloured && recoloured != _selected)
        {
            _document.Replace(_selected, recoloured);
            _selected = recoloured;
        }
    }

    private void SelectLineWidth(int width)
    {
        _lineWidth = s_lastWidth = width;
        SizeText.Text = $"{width} px";
        SizeSample.Height = Math.Clamp(width, 1, 8);
        foreach (var item in SizeMenu.Items)
            if (item is RadioMenuFlyoutItem { Tag: int w } radio) radio.IsChecked = w == width;
    }

    private uint Colour => MarkupRenderer.ToArgb(Palette[_colourIndex].Colour);

    private float StrokeWidth => _lineWidth * _unit;

    private static Mark? WithColour(Mark mark, uint colour) => mark switch
    {
        StrokeMark s => s with { Colour = colour },
        ArrowMark a => a with { Colour = colour },
        BoxMark b => b with { Colour = colour },
        TextMark t => t with { Colour = colour },
        StepMark s => s with { Colour = colour },
        _ => null,
    };

    // ---- Keyboard ----

    private void BuildAccelerators()
    {
        void Add(VirtualKey key, VirtualKeyModifiers modifiers, Action action, bool whileTyping = false)
        {
            var accelerator = new KeyboardAccelerator { Key = key, Modifiers = modifiers };
            accelerator.Invoked += (_, args) =>
            {
                if (_textOpen && !whileTyping) return; // the key is typed into the callout instead
                args.Handled = true;
                action();
            };
            Root.KeyboardAccelerators.Add(accelerator);
        }

        Add(VirtualKey.V, 0, () => SelectTool(EditorTool.Select));
        Add(VirtualKey.C, 0, () => SelectTool(EditorTool.Crop));
        Add(VirtualKey.P, 0, () => SelectTool(EditorTool.Pen));
        Add(VirtualKey.H, 0, () => SelectTool(EditorTool.Highlighter));
        Add(VirtualKey.A, 0, () => SelectTool(EditorTool.Arrow));
        Add(VirtualKey.R, 0, () => SelectTool(EditorTool.Shape));
        Add(VirtualKey.T, 0, () => SelectTool(EditorTool.Text));
        Add(VirtualKey.N, 0, () => SelectTool(EditorTool.Step));
        Add(VirtualKey.B, 0, () => SelectTool(EditorTool.Blur));
        Add(VirtualKey.X, 0, () => SelectTool(EditorTool.Pixelate));
        Add(VirtualKey.E, 0, () => SelectTool(EditorTool.Eraser));
        Add(VirtualKey.Z, VirtualKeyModifiers.Control, _document.Undo);
        Add(VirtualKey.Y, VirtualKeyModifiers.Control, _document.Redo);
        Add(VirtualKey.Z, VirtualKeyModifiers.Control | VirtualKeyModifiers.Shift, _document.Redo);
        Add(VirtualKey.C, VirtualKeyModifiers.Control, () => OnCopy(this, new RoutedEventArgs()));
        Add(VirtualKey.S, VirtualKeyModifiers.Control, () => OnSaveAs(this, new RoutedEventArgs()));
        Add(VirtualKey.Delete, 0, DeleteSelected);
        Add(VirtualKey.Back, 0, DeleteSelected);
        Add(VirtualKey.Escape, 0, () =>
        {
            if (_cropDraft is not null || _dragging) CancelDrag();
            else if (_selected is not null) _selected = null;
            Canvas.Invalidate();
        });
        Add(VirtualKey.Number0, VirtualKeyModifiers.Control, () => { _fitted = true; Fit(force: true); });
        Add(VirtualKey.Number1, VirtualKeyModifiers.Control, () => ZoomTo(ActualPixelScale, null));
        Add((VirtualKey)187, VirtualKeyModifiers.Control, () => ZoomTo(_scale * 1.25f, null)); // the = / + key
        Add((VirtualKey)189, VirtualKeyModifiers.Control, () => ZoomTo(_scale / 1.25f, null)); // the - key
    }

    private void DeleteSelected()
    {
        if (_selected is null) return;
        _document.Remove([_selected]);
        _selected = null;
    }

    // ---- View: fit, zoom, and converting between canvas and image positions ----

    /// <summary>DIPs per image pixel at which one image pixel is one screen pixel (the "100%" zoom).</summary>
    private float ActualPixelScale => (float)(1 / (Canvas.XamlRoot?.RasterizationScale ?? 1));

    private void OnCanvasSizeChanged(object sender, SizeChangedEventArgs e) => Fit(force: false);

    /// <summary>
    /// While the view is fitted, the visible area (the crop, or the whole capture) fills the canvas, but is never shown
    /// larger than 100%; once zoomed by hand it stays as it is unless <paramref name="force"/>.
    /// </summary>
    private void Fit(bool force)
    {
        if (!_fitted && !force) return;
        var (x, y, w, h) = _document.OutputArea;
        var size = new Vector2((float)Canvas.ActualWidth, (float)Canvas.ActualHeight);
        if (size.X <= 0 || size.Y <= 0 || w == 0 || h == 0) return;
        var room = Vector2.Max(size - new Vector2(ViewMargin * 2), new Vector2(1));
        _scale = MathF.Min(ActualPixelScale, MathF.Min(room.X / w, room.Y / h));
        _offset = (size - new Vector2(w, h) * _scale) / 2 - new Vector2(x, y) * _scale;
        UpdateStatusBar();
        PlaceTextEditor();
        Canvas.Invalidate();
    }

    /// <summary>Zooms keeping <paramref name="anchor"/> (a canvas position; null: the centre) where it is.</summary>
    private void ZoomTo(float scale, Vector2? anchor)
    {
        scale = Math.Clamp(scale, 0.05f, 16 * ActualPixelScale);
        var at = anchor ?? new Vector2((float)Canvas.ActualWidth, (float)Canvas.ActualHeight) / 2;
        var image = ToImage(at);
        _scale = scale;
        _offset = at - image * _scale;
        _fitted = false;
        UpdateStatusBar();
        PlaceTextEditor();
        Canvas.Invalidate();
    }

    private void OnPointerWheelChanged(object sender, PointerRoutedEventArgs e)
    {
        var point = e.GetCurrentPoint(Canvas);
        var delta = point.Properties.MouseWheelDelta;
        var modifiers = e.KeyModifiers;
        if (modifiers.HasFlag(VirtualKeyModifiers.Control))
        {
            ZoomTo(_scale * MathF.Pow(1.0015f, delta), V(point.Position));
        }
        else
        {
            // Scrolls a zoomed-in capture; Shift (or a sideways wheel) scrolls across.
            var sideways = point.Properties.IsHorizontalMouseWheel || modifiers.HasFlag(VirtualKeyModifiers.Shift);
            _offset += sideways ? new Vector2(sideways && point.Properties.IsHorizontalMouseWheel ? -delta : delta, 0) : new Vector2(0, delta);
            _fitted = false;
            PlaceTextEditor();
            Canvas.Invalidate();
        }
        e.Handled = true;
    }

    private static Vector2 V(Windows.Foundation.Point p) => new((float)p.X, (float)p.Y);

    private Vector2 ToImage(Vector2 canvas) => (canvas - _offset) / _scale;

    private Vector2 ToCanvas(Vector2 image) => _offset + image * _scale;

    /// <summary>Image pixels that cover <paramref name="dips"/> on screen at the current zoom.</summary>
    private float ScreenToImage(float dips) => dips / _scale;

    // ---- Drawing ----

    private void OnCreateResources(CanvasControl sender, CanvasCreateResourcesEventArgs args)
    {
        _image?.Dispose();
        _pixelated?.Dispose();
        _image = MarkupRenderer.Bitmap(sender, _source.Pixels, _source.Width, _source.Height);
        _pixelated = MarkupRenderer.Bitmap(sender,
            Pixelator.Pixelate(_source.Pixels, _source.Width, _source.Height, Pixelator.BlockSizeFor(_source.Width, _source.Height)),
            _source.Width, _source.Height);
    }

    private void OnDraw(CanvasControl sender, CanvasDrawEventArgs args)
    {
        var ds = args.DrawingSession;
        DrawDotGrid(ds, sender);
        if (_image is null || _pixelated is null) return;

        var (x, y, w, h) = _document.OutputArea;
        var visible = new Windows.Foundation.Rect(x, y, w, h);
        ds.Transform = Matrix3x2.CreateScale(_scale) * Matrix3x2.CreateTranslation(_offset);
        using (ds.CreateLayer(1, visible))
        {
            // Zoomed in past 100% the pixels are shown as squares, so you can see exactly what you are marking.
            var interpolation = _scale > ActualPixelScale ? CanvasImageInterpolation.NearestNeighbor : CanvasImageInterpolation.HighQualityCubic;
            ds.DrawImage(_image, new Windows.Foundation.Rect(0, 0, _source.Width, _source.Height),
                new Windows.Foundation.Rect(0, 0, _source.Width, _source.Height), 1, interpolation);
            foreach (var mark in _document.State.Marks)
            {
                // Hidden while they change: a mark being moved (its moved copy is drawn instead), the callout under
                // the text box, and marks the eraser has touched in this drag.
                if (ReferenceEquals(mark, _moving) && _selected != _moving) continue;
                if (_textOpen && ReferenceEquals(mark, _editingText)) continue;
                if (_erased.Contains(mark)) continue;
                MarkupRenderer.Draw(ds, mark, _document, _image, _pixelated);
            }
            if (_moving is not null && _selected is not null && _selected != _moving) MarkupRenderer.Draw(ds, _selected, _document, _image, _pixelated);
            if (_draft is not null) MarkupRenderer.Draw(ds, _draft, _document, _image, _pixelated);
        }

        var pixelsPerDip = ScreenToImage(1);
        if (_selected is not null && !_textOpen) MarkupRenderer.DrawSelection(ds, _selected, pixelsPerDip);
        if (_cropDraft is { } crop) DrawCropDraft(ds, crop, pixelsPerDip);
        ds.Transform = Matrix3x2.Identity;
    }

    private void DrawDotGrid(CanvasDrawingSession ds, CanvasControl canvas)
    {
        if (Root.ActualTheme == ElementTheme.Default) return;
        var colour = Root.ActualTheme == ElementTheme.Light ? StirlingColors.CanvasDotLight : StirlingColors.CanvasDotDark;
        const float spacing = 18; // mockups/Editor.html: an 18 px dot grid
        for (var y = spacing / 2; y < canvas.ActualHeight; y += spacing)
            for (var x = spacing / 2; x < canvas.ActualWidth; x += spacing)
                ds.FillCircle(x, y, 1, colour);
    }

    /// <summary>The crop being dragged: everything outside it dimmed, with an accent outline.</summary>
    private void DrawCropDraft(CanvasDrawingSession ds, MarkRect crop, float pixelsPerDip)
    {
        var (x, y, w, h) = _document.OutputArea;
        using (var dim = ds.CreateLayer(1, new Windows.Foundation.Rect(x, y, w, h)))
        {
            var outside = Microsoft.Graphics.Canvas.Geometry.CanvasGeometry.CreateRectangle(ds, new Windows.Foundation.Rect(x, y, w, h))
                .CombineWith(Microsoft.Graphics.Canvas.Geometry.CanvasGeometry.CreateRectangle(ds, MarkupRenderer.ToRect(crop)),
                    Matrix3x2.Identity, Microsoft.Graphics.Canvas.Geometry.CanvasGeometryCombine.Exclude);
            ds.FillGeometry(outside, StirlingColors.Scrim);
            outside.Dispose();
        }
        ds.DrawRectangle(MarkupRenderer.ToRect(crop), StirlingColors.Accent, 2 * pixelsPerDip);
    }

    // ---- Pointer ----

    private void OnPointerPressed(object sender, PointerRoutedEventArgs e)
    {
        var point = e.GetCurrentPoint(Canvas);
        Canvas.Focus(FocusState.Pointer);
        if (point.Properties.IsMiddleButtonPressed)
        {
            BeginPan(e, V(point.Position));
            return;
        }
        if (!point.Properties.IsLeftButtonPressed) return;
        CommitText();

        var at = ToImage(V(point.Position));
        _dragStart = at;
        _dragging = Canvas.CapturePointer(e.Pointer);
        var tolerance = ScreenToImage(HitTolerance);
        var color = Colour;

        switch (_tool)
        {
            case EditorTool.Select:
                _selected = _document.HitTest(at, tolerance);
                _moving = _selected;
                if (_selected is TextMark text && e.GetCurrentPoint(Canvas).Properties.PointerUpdateKind == PointerUpdateKind.LeftButtonPressed
                    && IsDoubleClick(e))
                {
                    _dragging = false;
                    OpenTextEditor(text, text.At);
                }
                break;
            case EditorTool.Crop:
                _cropDraft = MarkRect.FromCorners(at, at);
                break;
            case EditorTool.Pen:
            case EditorTool.Highlighter:
                _strokePoints.Clear();
                _strokePoints.Add(at);
                var highlighter = _tool == EditorTool.Highlighter;
                _draft = new StrokeMark([at], color, highlighter ? StrokeWidth * MarkupRenderer.HighlighterWidthFactor : StrokeWidth, highlighter);
                break;
            case EditorTool.Arrow:
                _draft = new ArrowMark(at, at, color, StrokeWidth);
                break;
            case EditorTool.Shape:
                _draft = new BoxMark(MarkRect.FromCorners(at, at), color, StrokeWidth);
                break;
            case EditorTool.Pixelate:
                _draft = new PixelateMark(MarkRect.FromCorners(at, at));
                break;
            case EditorTool.Blur:
                _draft = new BlurMark(MarkRect.FromCorners(at, at), MarkupRenderer.BlurRadius * _unit);
                break;
            case EditorTool.Text:
                _dragging = false;
                Canvas.ReleasePointerCapture(e.Pointer);
                if (_document.HitTest(at, tolerance) is TextMark existing) OpenTextEditor(existing, existing.At);
                else OpenTextEditor(null, at);
                break;
            case EditorTool.Step:
                _dragging = false;
                Canvas.ReleasePointerCapture(e.Pointer);
                _document.Add(new StepMark(at, color, MarkupRenderer.StepRadius * _unit));
                break;
            case EditorTool.Eraser:
                _erased.Clear();
                Erase(at, tolerance);
                break;
        }
        Canvas.Invalidate();
        e.Handled = true;
    }

    private DateTime _lastClick;
    private Vector2 _lastClickAt;

    private bool IsDoubleClick(PointerRoutedEventArgs e)
    {
        var now = DateTime.UtcNow;
        var at = V(e.GetCurrentPoint(Canvas).Position);
        var dbl = now - _lastClick < TimeSpan.FromMilliseconds(450) && Vector2.Distance(at, _lastClickAt) < 6;
        _lastClick = now;
        _lastClickAt = at;
        return dbl;
    }

    private bool _panning;
    private Vector2 _panFrom;

    private void BeginPan(PointerRoutedEventArgs e, Vector2 at)
    {
        _panning = Canvas.CapturePointer(e.Pointer);
        _panFrom = at;
        e.Handled = true;
    }

    private void OnPointerMoved(object sender, PointerRoutedEventArgs e)
    {
        var position = V(e.GetCurrentPoint(Canvas).Position);
        if (_panning)
        {
            _offset += position - _panFrom;
            _panFrom = position;
            _fitted = false;
            PlaceTextEditor();
            Canvas.Invalidate();
            return;
        }
        UpdateCursor(position);
        if (!_dragging) return;

        var at = ToImage(position);
        var shift = e.KeyModifiers.HasFlag(VirtualKeyModifiers.Shift);
        switch (_tool)
        {
            case EditorTool.Select when _moving is not null:
                _selected = _moving.Offset(at - _dragStart);
                _draft = null;
                break;
            case EditorTool.Crop:
                _cropDraft = MarkRect.FromCorners(_dragStart, shift ? MarkGeometry.Square(_dragStart, at) : at);
                break;
            case EditorTool.Pen or EditorTool.Highlighter:
                // Skip points closer than half a screen pixel apart: they add nothing but weight.
                if (Vector2.Distance(_strokePoints[^1], at) >= ScreenToImage(0.5f)) _strokePoints.Add(at);
                if (_draft is StrokeMark current) _draft = current with { Points = [.. _strokePoints] };
                break;
            case EditorTool.Arrow when _draft is ArrowMark arrow:
                _draft = arrow with { To = shift ? MarkGeometry.Snap45(arrow.From, at) : at };
                break;
            case EditorTool.Shape when _draft is BoxMark box:
                _draft = box with { Rect = MarkRect.FromCorners(_dragStart, shift ? MarkGeometry.Square(_dragStart, at) : at) };
                break;
            case EditorTool.Pixelate when _draft is PixelateMark:
                _draft = new PixelateMark(MarkRect.FromCorners(_dragStart, at));
                break;
            case EditorTool.Blur when _draft is BlurMark blur:
                _draft = blur with { Rect = MarkRect.FromCorners(_dragStart, at) };
                break;
            case EditorTool.Eraser:
                Erase(at, ScreenToImage(HitTolerance));
                break;
        }
        Canvas.Invalidate();
    }

    private void OnPointerReleased(object sender, PointerRoutedEventArgs e)
    {
        Canvas.ReleasePointerCapture(e.Pointer);
        FinishDrag();
    }

    private void OnPointerCaptureLost(object sender, PointerRoutedEventArgs e) => FinishDrag();

    private void FinishDrag()
    {
        if (_panning)
        {
            _panning = false;
            return;
        }
        if (!_dragging) return;
        _dragging = false;
        var tiny = ScreenToImage(3); // shorter than this on screen is a click, not a drag

        switch (_tool)
        {
            case EditorTool.Select when _moving is not null && _selected is not null && _selected != _moving:
                var moved = _selected;
                _selected = _moving; // so Changed keeps the selection while the replacement lands
                _document.Replace(_moving, moved);
                _selected = moved;
                break;
            case EditorTool.Crop when _cropDraft is { } crop:
                _cropDraft = null;
                if (_document.CropTo(crop.Intersect(new MarkRect(0, 0, _document.Width, _document.Height)))) Fit(force: true);
                break;
            case EditorTool.Pen or EditorTool.Highlighter when _draft is not null:
                _document.Add(_draft);
                break;
            case EditorTool.Arrow when _draft is ArrowMark arrow && Vector2.Distance(arrow.From, arrow.To) > tiny:
                _document.Add(arrow);
                break;
            case EditorTool.Shape when _draft is BoxMark box && box.Rect.Width > tiny && box.Rect.Height > tiny:
                _document.Add(box);
                break;
            case EditorTool.Pixelate when _draft is PixelateMark area && area.Rect.Width > tiny && area.Rect.Height > tiny:
                _document.Add(area);
                break;
            case EditorTool.Blur when _draft is BlurMark blurred && blurred.Rect.Width > tiny && blurred.Rect.Height > tiny:
                _document.Add(blurred);
                break;
            case EditorTool.Eraser when _erased.Count > 0:
                _document.Remove(_erased); // one undo step for the whole drag
                _erased.Clear();
                break;
        }
        _draft = null;
        _moving = null;
        Canvas.Invalidate();
    }

    private void CancelDrag()
    {
        _dragging = false;
        _draft = null;
        _cropDraft = null;
        if (_moving is not null) _selected = _moving;
        _moving = null;
        _erased.Clear();
    }

    /// <summary>Marks the top-most mark under the eraser; touched marks vanish now and are removed together when the drag ends.</summary>
    private void Erase(Vector2 at, float tolerance)
    {
        for (var i = _document.State.Marks.Count - 1; i >= 0; i--)
        {
            var mark = _document.State.Marks[i];
            if (_erased.Contains(mark)) continue;
            if (mark.Bounds.Inflate(tolerance).Contains(at) && mark.DistanceTo(at) <= tolerance)
            {
                _erased.Add(mark);
                break;
            }
        }
    }

    private void UpdateCursor(Vector2 position)
    {
        var shape = _tool switch
        {
            EditorTool.Select => _document.HitTest(ToImage(position), ScreenToImage(HitTolerance)) is null
                ? InputSystemCursorShape.Arrow : InputSystemCursorShape.SizeAll,
            EditorTool.Text => InputSystemCursorShape.IBeam,
            EditorTool.Eraser => InputSystemCursorShape.Hand,
            _ => InputSystemCursorShape.Cross,
        };
        CanvasHost.Cursor = InputSystemCursor.Create(shape);
    }

    // ---- Text callouts ----

    private float TextFontSize => MarkupRenderer.TextFontSize * _unit;

    /// <summary>Opens the text box over <paramref name="mark"/> (editing it) or at <paramref name="at"/> (a new callout).</summary>
    private void OpenTextEditor(TextMark? mark, Vector2 at)
    {
        _editingText = mark;
        _textAt = at;
        _textOpen = true;
        var colour = mark?.Colour ?? Colour;
        TextEditor.Text = mark?.Text ?? "";
        TextEditor.Background = new SolidColorBrush(MarkupRenderer.ToColor(colour));
        TextEditor.Foreground = new SolidColorBrush(MarkupRenderer.InkOn(colour));
        TextEditor.Resources["TextControlBackgroundFocused"] = TextEditor.Background;
        TextEditor.Resources["TextControlForegroundFocused"] = TextEditor.Foreground;
        TextEditor.Resources["TextControlBackgroundPointerOver"] = TextEditor.Background;
        TextEditor.Visibility = Visibility.Visible;
        PlaceTextEditor();
        Canvas.Invalidate();
        TextEditor.Focus(FocusState.Programmatic);
        TextEditor.SelectAll();
    }

    private void PlaceTextEditor()
    {
        if (!_textOpen) return;
        var fontSize = (_editingText?.FontSize ?? TextFontSize) * _scale;
        var scale = fontSize / MarkupRenderer.TextFontSize;
        TextEditor.FontSize = Math.Max(4, fontSize);
        TextEditor.Padding = new Thickness(12 * scale, 7 * scale, 12 * scale, 7 * scale);
        TextEditor.CornerRadius = new CornerRadius(8 * scale);
        var at = ToCanvas(_editingText?.At ?? _textAt);
        Microsoft.UI.Xaml.Controls.Canvas.SetLeft(TextEditor, at.X);
        Microsoft.UI.Xaml.Controls.Canvas.SetTop(TextEditor, at.Y);
    }

    private void OnTextEditorKeyDown(object sender, KeyRoutedEventArgs e)
    {
        var shift = Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Shift)
            .HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);
        if (e.Key == VirtualKey.Enter && !shift)
        {
            e.Handled = true;
            CommitText();
            Canvas.Focus(FocusState.Programmatic);
        }
        else if (e.Key == VirtualKey.Escape)
        {
            e.Handled = true;
            CloseTextEditor();
            Canvas.Focus(FocusState.Programmatic);
        }
    }

    private void OnTextEditorLostFocus(object sender, RoutedEventArgs e) => CommitText();

    /// <summary>Turns what was typed into a callout (or updates the one being edited); empty text removes it.</summary>
    private void CommitText()
    {
        if (!_textOpen) return;
        var text = TextEditor.Text.Replace("\r\n", "\n").Replace('\r', '\n').TrimEnd();
        var editing = _editingText;
        CloseTextEditor();
        if (text.Length == 0)
        {
            if (editing is not null) _document.Remove([editing]);
            return;
        }
        var fontSize = editing?.FontSize ?? TextFontSize;
        var size = MarkupRenderer.MeasureText(Canvas, text, fontSize);
        if (editing is not null)
            _document.Replace(editing, editing with { Text = text, Size = size });
        else
            _document.Add(new TextMark(_textAt, text, Colour, fontSize, size));
    }

    private void CloseTextEditor()
    {
        _textOpen = false;
        _editingText = null;
        TextEditor.Visibility = Visibility.Collapsed;
        Canvas.Invalidate();
    }

    // ---- Side panel ----

    private void ShowDetails()
    {
        DetailsGrid.Children.Clear();
        DetailsGrid.RowDefinitions.Clear();
        var (_, _, w, h) = _document.OutputArea;
        var mono = (FontFamily)Application.Current.Resources["CaptaMonoFont"];
        var rows = new List<(string Label, string Value, bool Mono)>();
        if (_capture.SourceApp is { Length: > 0 } app) rows.Add(("Source", app, false));
        if (_capture.WindowTitle is { Length: > 0 } title) rows.Add(("Window", title, false));
        rows.Add(("Mode", _capture.ModeName, false));
        rows.Add(("Size", $"{w} × {h} px", true));
        rows.Add(("Captured", Captured(_capture.CapturedAt), false));

        for (var i = 0; i < rows.Count; i++)
        {
            DetailsGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var label = new TextBlock { Text = rows[i].Label, FontSize = 13, Foreground = (Brush)Application.Current.Resources["CaptaTextMutedBrush"] };
            var value = new TextBlock
            {
                Text = rows[i].Value,
                FontSize = rows[i].Mono ? 12 : 13,
                TextWrapping = TextWrapping.Wrap,
                IsTextSelectionEnabled = true,
            };
            if (rows[i].Mono) value.FontFamily = mono;
            Grid.SetRow(label, i);
            Grid.SetRow(value, i);
            Grid.SetColumn(value, 1);
            DetailsGrid.Children.Add(label);
            DetailsGrid.Children.Add(value);
        }
    }

    private static string Captured(DateTimeOffset when)
    {
        var local = when.ToLocalTime();
        var day = local.Date == DateTime.Today ? "Today"
            : local.Date == DateTime.Today.AddDays(-1) ? "Yesterday"
            : local.ToString("d MMM yyyy");
        return $"{day}, {local:t}";
    }

    private void ShowRedaction()
    {
        if (_capture.Redaction is not { } redaction)
        {
            RedactionCard.Visibility = Visibility.Collapsed;
            return;
        }
        RedactionCard.Visibility = Visibility.Visible;
        var summary = PersonalInfo.Describe(redaction.Matches);
        var covered = redaction.RedactedCount;
        RedactionDetail.Text = covered == redaction.Matches.Count ? $"{summary} · redacted automatically"
            : covered == 0 ? $"{summary} · not redacted"
            : $"{covered} of {redaction.Matches.Count} redacted";
        RedactionButton.Content = covered == 0 ? "Redact again" : "Undo";
    }

    /// <summary>Undo or redo the automatic redaction: the capture under the marks changes, the marks stay.</summary>
    private async void OnToggleRedaction(object sender, RoutedEventArgs e)
    {
        if (_capture.Redaction is not { } redaction) return;
        try
        {
            redaction.SetAll(redaction.RedactedCount == 0);
            _source = await Task.Run(redaction.Render);
            _capture.Image = _source;
            OnCreateResources(Canvas, null!);
            ShowRedaction();
            Canvas.Invalidate();
        }
        catch (Exception ex)
        {
            Log.Error("Changing the redaction in the editor failed", ex);
            SetStatus(ex.Message, success: false);
        }
    }

    private async Task ReadTextAsync()
    {
        try
        {
            _ocrText = await Ocr.RecognizeAsync(_source);
        }
        catch (Exception ex)
        {
            Log.Info($"Editor OCR failed: {ex.Message}");
        }
        OcrText.Text = _ocrText ?? "No text found in this capture.";
        CopyAllButton.IsEnabled = _ocrText is not null;
    }

    private void OnCopyAllText(object sender, RoutedEventArgs e)
    {
        if (_ocrText is null) return;
        CaptureActions.CopyText(_ocrText);
        SetStatus("Text copied");
    }

    // ---- Status bar ----

    private void UpdateStatusBar()
    {
        var (_, _, w, h) = _document.OutputArea;
        ZoomText.Text = $"{Math.Round(_scale / ActualPixelScale * 100)}%";
        SizeStatus.Text = $"{w} × {h}";
        FormatStatus.Text = Settings.ColourSpace == ColourSpace.DisplayP3 ? "PNG · Display P3" : "PNG · sRGB";
        if (_capture.WasHdr)
        {
            HdrBadge.Visibility = Visibility.Visible;
            var white = _capture.Image.ToneMap is { } map ? $" ({Math.Round(map.SdrWhiteNits)} nits)" : "";
            HdrText.Text = $"HDR source · tone-mapped to SDR{white}";
            ToolTipService.SetToolTip(HdrBadge, _document.State.Marks.IsEmpty
                ? "The HDR original is kept until you add marks."
                : "Marks are drawn in SDR, so the marked-up image has no HDR original.");
        }
    }

    private void SetStatus(string text, bool success = true)
    {
        StatusText.Text = text;
        StatusDot.Fill = (Brush)Application.Current.Resources[success ? "CaptaSuccessBrush" : "CaptaRecordBrush"];
        StatusPanel.Visibility = Visibility.Visible;
    }

    // ---- Actions ----

    /// <summary>The marked-up capture: the capture's details with the exported image.</summary>
    private CaptureResult Edited()
    {
        CommitText();
        var image = MarkupRenderer.Export(_source, _document);
        return _capture with { Image = image, Redaction = _document.State.IsEmpty ? _capture.Redaction : null, SavedPath = null };
    }

    private async Task RunAsync(Func<Task> action, string failure)
    {
        try
        {
            await action();
        }
        catch (Exception ex)
        {
            Log.Error(failure, ex);
            SetStatus(ex.Message, success: false);
        }
    }

    private async void OnCopy(object sender, RoutedEventArgs e) => await RunAsync(async () =>
    {
        await ImageExport.CopyToClipboardAsync(Edited().Image);
        SetStatus("Copied to clipboard");
    }, "Copying from the editor failed");

    private async void OnCopyForChat(object sender, RoutedEventArgs e) => await RunAsync(async () =>
        SetStatus((await ImageExport.CopyForChatAsync(Edited().Image)).Describe()), "Copy for chat from the editor failed");

    private async void OnCopyText(object sender, RoutedEventArgs e) => await RunAsync(async () =>
    {
        var text = await CaptureActions.CopyTextInImageAsync(Edited().Image);
        SetStatus(text is null ? "No text found" : "Text copied", success: text is not null);
    }, "Copying text from the editor failed");

    private async void OnCopyAsFile(object sender, RoutedEventArgs e) => await RunAsync(async () =>
    {
        await CaptureActions.CopyAsFileAsync(Edited());
        SetStatus("Copied as a file");
    }, "Copy as file from the editor failed");

    private async void OnSaveAs(object sender, RoutedEventArgs e) => await RunAsync(async () =>
    {
        var edited = Edited();
        var path = await CaptureActions.SaveAsAsync(edited, AppWindow.Id);
        if (path is null) return;
        SetStatus($"Saved {Path.GetFileName(path)}");
    }, "Saving from the editor failed");

    private void OnPin(object sender, RoutedEventArgs e) => PinRequested?.Invoke(Edited());

    private async void OnOpenElsewhere(object sender, RoutedEventArgs e) => await RunAsync(() =>
        CaptureActions.EditAsync(Edited()), "Opening the capture in another app failed");

    private void OnUndo(object sender, RoutedEventArgs e) => _document.Undo();

    private void OnRedo(object sender, RoutedEventArgs e) => _document.Redo();

    /// <summary>Done: the capture takes the marked-up image (so the card, pins and recent captures show it), copied, then closed.</summary>
    private async void OnDone(object sender, RoutedEventArgs e) => await RunAsync(async () =>
    {
        var edited = Edited();
        if (!_document.State.IsEmpty)
        {
            _capture.Image = edited.Image;
            _capture.Redaction = edited.Redaction;
            _capture.SavedPath = null;
        }
        await ImageExport.CopyToClipboardAsync(_capture.Image);
        _closing = true;
        Applied?.Invoke(_capture);
        Close();
    }, "Finishing in the editor failed");

    /// <summary>Closing with marks that weren't kept asks first, so a slip of the mouse doesn't lose them.</summary>
    private async void OnClosing(AppWindow sender, AppWindowClosingEventArgs args)
    {
        CommitText();
        if (_closing || _document.State.IsEmpty) return;
        args.Cancel = true;
        var dialog = new ContentDialog
        {
            XamlRoot = Root.XamlRoot,
            RequestedTheme = Root.ActualTheme,
            Title = "Close without keeping your markup?",
            Content = "Done keeps it, copies it and closes the editor.",
            PrimaryButtonText = "Close without keeping",
            CloseButtonText = "Keep editing",
            DefaultButton = ContentDialogButton.Close,
        };
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
        _closing = true;
        Close();
    }
}
