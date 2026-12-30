using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using SnipTen.Models;
using SnipTen.Native;
using SnipTen.Services;
using CaptureMode = SnipTen.Models.CaptureMode;
using MediaColor = System.Windows.Media.Color;
using MediaColorConverter = System.Windows.Media.ColorConverter;
using MediaPen = System.Windows.Media.Pen;
using WpfBrushes = System.Windows.Media.Brushes;
using WpfButton = System.Windows.Controls.Button;
using WpfCursors = System.Windows.Input.Cursors;
using WpfKeyEventArgs = System.Windows.Input.KeyEventArgs;
using WpfMouseButtonEventArgs = System.Windows.Input.MouseButtonEventArgs;
using WpfMouseEventArgs = System.Windows.Input.MouseEventArgs;
using WpfPoint = System.Windows.Point;
using WpfRect = System.Windows.Rect;

namespace SnipTen.Views;

internal enum CaptureOverlayOutcome
{
    Cancelled,
    StandardCapture,
    QuickCopy,
    QuickSaveAs,
    QuickOpenEditor,
    QuickPin,
    QuickOcr,
    QuickQr,
    StartVideoRecording,
    InstallVideoAddon,
    StartScrollingCapture
}

public partial class CaptureOverlayWindow : Window
{
    private enum QuickDrawTool
    {
        AdjustFrame,
        Pen,
        Line,
        Arrow,
        Rectangle,
        Ellipse,
        Highlighter,
        Text,
        Blur,
        Spotlight,
        StepMarker
    }

    private enum SelectionHandle
    {
        None,
        Body,
        TopLeft,
        Top,
        TopRight,
        Right,
        BottomRight,
        Bottom,
        BottomLeft,
        Left
    }

    private sealed record RulerMeasurement(WpfPoint StartPhysical, WpfPoint EndPhysical);

    public static readonly int[] LoupeGridSteps = [5, 7, 9, 11, 15, 19, 25, 33, 45, 65, 89, 111];

    private static readonly string[] QuickPaletteHex =
    [
        "#FFEF4444", "#FFF97316", "#FFFACC15", "#FF22C55E", "#FF06B6D4",
        "#FF3B82F6", "#FFA855F7", "#FFEC4899", "#FFFFFFFF", "#FF111111"
    ];

    private readonly VirtualScreenSnapshot _snapshot;
    private readonly AppSettings _settings;
    private readonly LocalizationService _loc;
    private readonly InlineMarkupCanvas _inlineCanvas;
    private readonly bool _directQrMode;
    private bool _videoSelectMode;
    private HwndSource? _hwndSource;
    private bool _overlayRevealed;

    private CaptureMode _activeMode;
    private bool _quickMarkupEnabled;
    private bool _loupeZoomActive;
    private bool _hexPickerActive;
    private LoupeDisplayTrigger _loupeTrigger;
    private bool _loupeManualOverride;
    private bool _loupeEnabled; // True when Loupe/HEX helper is armed or active for this capture session
    private int _loupeGridSize = 11;
    private WriteableBitmap _loupeBitmap;
    private byte[] _loupeBuffer;
    private byte[] _loupeTempBuffer;
    private string _currentHexColor = "#000000";
    private long _hexCopiedToastUntilTick;
    private string? _loupeCustomToastText;

    private bool _isDraggingSelection;
    private WpfPoint _dragStartPhysical;
    private WpfPoint _dragCurrentPhysical;
    private readonly List<WpfPoint> _freeformPhysicalPoints = [];
    private WindowCandidate? _hoveredWindow;

    // Pixel Ruler mode state
    private bool _isDraggingRuler;
    private WpfPoint _rulerStartPhys;
    private WpfPoint _rulerCurrentPhys;
    private WpfPoint _rulerHoverPhys;
    private bool _hasRulerHover;
    private readonly List<RulerMeasurement> _rulerMeasurements = [];

    // Inline Quick Markup state
    private bool _isMarkupStage;
    private Int32Rect _selectionPhysical;
    private BitmapSource? _selectionCropCache;
    private Int32Rect _selectionCropCacheRect;
    private QuickDrawTool _quickTool = QuickDrawTool.AdjustFrame;
    private MediaColor _quickColor = MediaColor.FromRgb(0xEF, 0x44, 0x44);
    private double _quickThickness = 5.0;
    private readonly List<AnnotationItem> _inlineAnnotations = [];
    private StrokeAnnotation? _activeInlineStroke;
    private ShapeAnnotation? _activeInlineShape;
    private RedactionAnnotation? _activeInlineRedaction;
    private SpotlightAnnotation? _activeInlineSpotlight;
    private SelectionHandle _resizeHandle = SelectionHandle.None;
    private WpfPoint _resizeStartPhysical;
    private Int32Rect _resizeOrigSelection;
    private WpfPoint _pendingQuickTextLocal;
    private bool _committingQuickText;
    private bool _isRunningAutoRedact;

    public BitmapSource? CapturedImage { get; private set; }
    public SavedRegion? CapturedRegion { get; private set; }
    public Int32Rect VideoPhysicalRect { get; private set; }
    public Int32Rect ScrollingPhysicalRect { get; private set; }
    public List<AnnotationItem> InlineAnnotations => _inlineAnnotations.Select(a => a.Clone()).ToList();
    public CaptureMode UsedCaptureMode => _activeMode;
    public bool QuickMarkupUsed => _quickMarkupEnabled;
    internal CaptureOverlayOutcome Outcome { get; private set; } = CaptureOverlayOutcome.Cancelled;

    public event Action<CaptureMode, bool>? ModeOrQuickMarkupChanged;

    internal CaptureOverlayWindow(
        VirtualScreenSnapshot snapshot,
        AppSettings settings,
        CaptureMode initialMode,
        bool quickMarkupEnabled,
        LocalizationService loc,
        bool directQrMode = false,
        bool videoSelectMode = false)
    {
        InitializeComponent();
        _snapshot = snapshot;
        _settings = settings;
        _loc = loc;
        _directQrMode = directQrMode;
        _videoSelectMode = !directQrMode && videoSelectMode;
        _activeMode = directQrMode
            ? CaptureMode.Rectangle
            : (_videoSelectMode
                ? (initialMode == CaptureMode.Window ? CaptureMode.Window : CaptureMode.Rectangle)
                : initialMode);
        _quickMarkupEnabled = !directQrMode && !_videoSelectMode && quickMarkupEnabled;

        _loupeGridSize = SnapToValidLoupeGrid(settings.LoupeGridSize);
        _loupeBitmap = new WriteableBitmap(_loupeGridSize, _loupeGridSize, 96, 96, PixelFormats.Bgra32, null);
        _loupeBuffer = new byte[_loupeGridSize * _loupeGridSize * 4];
        _loupeTempBuffer = new byte[_loupeGridSize * _loupeGridSize * 4];

        try
        {
            if (MediaColorConverter.ConvertFromString(settings.QuickMarkupColor) is MediaColor c)
                _quickColor = c;
        }
        catch { }
        _quickThickness = Math.Clamp(settings.QuickMarkupThickness, 3, 12);

        QColorSwatch.Background = new SolidColorBrush(_quickColor);
        QSizeS.IsChecked = _quickThickness <= 3.5;
        QSizeM.IsChecked = _quickThickness > 3.5 && _quickThickness < 7;
        QSizeL.IsChecked = _quickThickness >= 7;

        _inlineCanvas = new InlineMarkupCanvas(this);
        InlineVisualHost.Children.Add(_inlineCanvas);

        FrozenScreenImage.Source = snapshot.FullScreenBitmap;
        LoupeImage.Source = _loupeBitmap;
        UpdateLoupeCrosshairLayout();

        LoupeHintText.Text = loc["OverlayLoupeHint"];
        _loupeZoomActive = settings.ShowMagnifierLoupe;
        _hexPickerActive = settings.ShowHexColorPicker;
        _loupeTrigger = settings.LoupeShowTrigger;
        _loupeManualOverride = false;
        _loupeEnabled = (_loupeZoomActive || _hexPickerActive) && _loupeTrigger != LoupeDisplayTrigger.ManualOnly;
        ApplyLoupeCardVisibilityLayout();
        BtnToggleLoupe.IsChecked = _loupeEnabled;
        BtnToggleQuickMarkup.IsChecked = _quickMarkupEnabled;
        QBtnAutoRedact.Visibility = settings.AutoRedactPersonalDataEnabled ? Visibility.Visible : Visibility.Collapsed;
        QCopyLabel.Text = loc.CurrentLanguage == "en" ? "Copy" : "Копировать";

        BuildQuickColorSwatches();

        // Pre-position window at exact logical virtual-screen bounds BEFORE CreateWindowEx so Windows never
        // paints an intermediate CW_USEDEFAULT dark rectangle and stretches it to full resolution!
        NativeMethods.GetPrimaryDpiScale(out double initScaleX, out double initScaleY);
        WindowStartupLocation = WindowStartupLocation.Manual;
        Left = snapshot.VirtualLeft / initScaleX;
        Top = snapshot.VirtualTop / initScaleY;
        Width = snapshot.VirtualWidth / initScaleX;
        Height = snapshot.VirtualHeight / initScaleY;

        SourceInitialized += OnSourceInitialized;
        Loaded += OnLoaded;
        ContentRendered += (_, _) => RevealOverlayOnce();
        Closed += (_, _) =>
        {
            var closedHwnd = new WindowInteropHelper(this).Handle;
            if (closedHwnd != IntPtr.Zero)
                NativeMethods.SetWindowCloaked(closedHwnd, false);
            if (_hwndSource != null)
            {
                try { _hwndSource.RemoveHook(OverlayWndProc); } catch { }
                _hwndSource = null;
            }
            FrozenScreenImage.Source = null;
            LoupeImage.Source = null;
            _selectionCropCache = null;
        };
        SizeChanged += (_, _) =>
        {
            PositionFloatingToolbar();
            RefreshVisuals();
            if (_isMarkupStage) PositionQuickMarkupBars();
        };
    }

    public static int SnapToValidLoupeGrid(int requested)
    {
        int best = 11;
        int bestDist = int.MaxValue;
        foreach (int step in LoupeGridSteps)
        {
            int d = Math.Abs(step - requested);
            if (d < bestDist)
            {
                bestDist = d;
                best = step;
            }
        }
        return best;
    }

    public static string FormatLoupeZoomLabel(int gridSize)
    {
        const double viewSize = 132.0;
        double ratio = viewSize / Math.Clamp(gridSize, 5, 111);
        if (ratio < 1.95)
        {
            double roundedTenths = Math.Round(ratio, 1, MidpointRounding.AwayFromZero);
            return $"{roundedTenths.ToString("0.#", CultureInfo.InvariantCulture)}×";
        }
        int whole = Math.Max(2, (int)Math.Round(ratio, MidpointRounding.AwayFromZero));
        return $"{whole}×";
    }

    public static string ResolveLoupeToolbarIconKey(bool loupeActive, bool hexActive)
    {
        if (loupeActive && !hexActive) return "IconLoupe";
        if (!loupeActive && hexActive) return "IconEyedropper";
        return "IconLoupeHex";
    }

    public static bool ShouldDisplayLoupeCard(
        bool loupeEnabled,
        bool loupeZoomActive,
        bool hexPickerActive,
        LoupeDisplayTrigger trigger,
        bool isDragging,
        bool manualOverride)
    {
        if (!loupeEnabled || (!loupeZoomActive && !hexPickerActive))
            return false;
        if (manualOverride)
            return true;
        return trigger switch
        {
            LoupeDisplayTrigger.AlwaysOnCapture => true,
            LoupeDisplayTrigger.OnlyWhileSelecting => isDragging,
            LoupeDisplayTrigger.ManualOnly => false,
            _ => true
        };
    }

    private void UpdateLoupeCrosshairLayout()
    {
        const double viewSize = 132.0;
        double cell = viewSize / _loupeGridSize;
        double half = viewSize * 0.5;
        double boxSize = Math.Max(5.0, cell);
        double inner = boxSize * 0.5;

        LoupeCenterBox.Width = boxSize;
        LoupeCenterBox.Height = boxSize;
        LoupeCenterBox.BorderThickness = new Thickness(cell >= 6.0 ? 1.5 : 1.0);

        LoupeLineTop.X1 = half; LoupeLineTop.X2 = half; LoupeLineTop.Y1 = 0; LoupeLineTop.Y2 = Math.Max(0, half - inner);
        LoupeLineBot.X1 = half; LoupeLineBot.X2 = half; LoupeLineBot.Y1 = Math.Min(viewSize, half + inner); LoupeLineBot.Y2 = viewSize;
        LoupeLineLeft.Y1 = half; LoupeLineLeft.Y2 = half; LoupeLineLeft.X1 = 0; LoupeLineLeft.X2 = Math.Max(0, half - inner);
        LoupeLineRight.Y1 = half; LoupeLineRight.Y2 = half; LoupeLineRight.X1 = Math.Min(viewSize, half + inner); LoupeLineRight.X2 = viewSize;

        // Smooth sampling at ultra-wide zoom-out (1.2x / 1.5x) avoids jagged text; NearestNeighbor keeps 2x..26x pixel-crisp
        RenderOptions.SetBitmapScalingMode(
            LoupeImage,
            _loupeGridSize >= 89 ? BitmapScalingMode.HighQuality : BitmapScalingMode.NearestNeighbor);

        LoupeZoomBadge.Text = FormatLoupeZoomLabel(_loupeGridSize);
    }

    private void Window_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        bool visible = ShouldDisplayLoupeCard(
            _loupeEnabled,
            _loupeZoomActive,
            _hexPickerActive,
            _loupeTrigger,
            _isDraggingSelection || _isDraggingRuler,
            _loupeManualOverride);
        if (!visible || !_loupeZoomActive || _isMarkupStage) return;

        int idx = Array.IndexOf(LoupeGridSteps, _loupeGridSize);
        if (idx < 0) idx = 3;

        // Wheel UP = zoom IN (smaller grid); Wheel DOWN = zoom OUT (larger grid)
        int nextIdx = e.Delta > 0
            ? Math.Max(0, idx - 1)
            : Math.Min(LoupeGridSteps.Length - 1, idx + 1);

        if (nextIdx != idx)
        {
            _loupeGridSize = LoupeGridSteps[nextIdx];
            if (_settings.RememberCaptureMode)
                _settings.LoupeGridSize = _loupeGridSize;
            _loupeBitmap = new WriteableBitmap(_loupeGridSize, _loupeGridSize, 96, 96, PixelFormats.Bgra32, null);
            _loupeBuffer = new byte[_loupeGridSize * _loupeGridSize * 4];
            _loupeTempBuffer = new byte[_loupeGridSize * _loupeGridSize * 4];
            LoupeImage.Source = _loupeBitmap;
            UpdateLoupeCrosshairLayout();
            UpdateLoupeAtCursor();
            e.Handled = true;
        }
    }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        _hwndSource = HwndSource.FromHwnd(hwnd);
        _hwndSource?.AddHook(OverlayWndProc);

        // 1. Kill Windows 10 DWM open/close stretch animation completely
        NativeMethods.DisableDwmTransitions(hwnd);
        // 2. Keep the window cloaked in DWM until the first full-resolution GPU frame is rendered
        NativeMethods.SetWindowCloaked(hwnd, true);
        // 3. Snap exact physical virtual-screen bounds WITHOUT showing an unrendered black frame early
        NativeMethods.PositionTopmostNoShow(
            hwnd,
            _snapshot.VirtualLeft,
            _snapshot.VirtualTop,
            _snapshot.VirtualWidth,
            _snapshot.VirtualHeight);
    }

    private IntPtr OverlayWndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        // Prevent PerMonitorV2 WM_DPICHANGED from resizing/shifting the virtual-screen overlay
        // when spanning monitors with different DPI scales (e.g. 100% + 150%).
        if (msg == NativeMethods.WM_DPICHANGED)
        {
            handled = true;
            return IntPtr.Zero;
        }
        return IntPtr.Zero;
    }

    private void EnsureOverlayCoversVirtualScreen(bool showWindow = true)
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero) return;

        if (!NativeMethods.GetWindowRect(hwnd, out var rect) ||
            rect.Left != _snapshot.VirtualLeft ||
            rect.Top != _snapshot.VirtualTop ||
            rect.Width != _snapshot.VirtualWidth ||
            rect.Height != _snapshot.VirtualHeight)
        {
            if (showWindow)
            {
                NativeMethods.ActivateTopmostNoResize(
                    hwnd,
                    _snapshot.VirtualLeft,
                    _snapshot.VirtualTop,
                    _snapshot.VirtualWidth,
                    _snapshot.VirtualHeight);
            }
            else
            {
                NativeMethods.PositionTopmostNoShow(
                    hwnd,
                    _snapshot.VirtualLeft,
                    _snapshot.VirtualTop,
                    _snapshot.VirtualWidth,
                    _snapshot.VirtualHeight);
            }
        }
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        EnsureOverlayCoversVirtualScreen(showWindow: false);
        PositionFloatingToolbar();
        SetMode(_activeMode, triggerFullscreenImmediately: false, notifyChange: false);
        if (_loupeEnabled)
            UpdateLoupeAtCursor();
        UpdateLayout();

        // Safety fallback: ensure overlay uncloaks immediately after WPF's first render pass
        Dispatcher.BeginInvoke(DispatcherPriority.Render, RevealOverlayOnce);
    }

    private void RevealOverlayOnce()
    {
        if (_overlayRevealed) return;
        _overlayRevealed = true;

        var hwnd = new WindowInteropHelper(this).Handle;
        EnsureOverlayCoversVirtualScreen(showWindow: false);
        NativeMethods.SetWindowCloaked(hwnd, false);
        NativeMethods.ActivateTopmostNoResize(
            hwnd,
            _snapshot.VirtualLeft,
            _snapshot.VirtualTop,
            _snapshot.VirtualWidth,
            _snapshot.VirtualHeight);
        Activate();
        Focus();
    }

    private void BuildQuickColorSwatches()
    {
        QColorSwatchesPanel.Children.Clear();
        foreach (var hex in QuickPaletteHex)
        {
            var c = (MediaColor)MediaColorConverter.ConvertFromString(hex);
            var btn = new WpfButton
            {
                Width = 26,
                Height = 26,
                Margin = new Thickness(2.5),
                Cursor = WpfCursors.Hand,
                Background = WpfBrushes.Transparent,
                BorderThickness = new Thickness(0),
                FocusVisualStyle = null
            };
            var dot = new Ellipse
            {
                Width = 20,
                Height = 20,
                Fill = new SolidColorBrush(c),
                Stroke = new SolidColorBrush(MediaColor.FromArgb(0x88, 0xFF, 0xFF, 0xFF)),
                StrokeThickness = 1.2
            };
            btn.Content = dot;
            var tpl = new ControlTemplate(typeof(WpfButton));
            var pres = new FrameworkElementFactory(typeof(ContentPresenter));
            pres.SetValue(HorizontalAlignmentProperty, System.Windows.HorizontalAlignment.Center);
            pres.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
            tpl.VisualTree = pres;
            btn.Template = tpl;

            MediaColor captured = c;
            string capturedHex = hex;
            btn.Click += (_, _) =>
            {
                _quickColor = captured;
                _settings.QuickMarkupColor = capturedHex;
                QColorSwatch.Background = new SolidColorBrush(captured);
                QuickColorPanel.Visibility = Visibility.Collapsed;
            };
            QColorSwatchesPanel.Children.Add(btn);
        }
    }

    private void PositionFloatingToolbar()
    {
        if (ActualWidth <= 0 || ActualHeight <= 0) return;

        var mon = _snapshot.ActiveMonitorBounds;
        var monTopLeft = PhysicalToCanvas(mon.Left, mon.Top);
        var monBottomRight = PhysicalToCanvas(mon.Right, mon.Bottom);

        double monWidth = Math.Max(300, Math.Round(monBottomRight.X - monTopLeft.X));
        ToolbarHost.Width = monWidth;
        Canvas.SetLeft(ToolbarHost, Math.Round(monTopLeft.X));
        Canvas.SetTop(ToolbarHost, Math.Round(monTopLeft.Y + 16));
    }

    private void SetMode(CaptureMode mode, bool triggerFullscreenImmediately, bool notifyChange = true)
    {
        ExitMarkupStage();
        _activeMode = mode;
        _isDraggingSelection = false;
        _isDraggingRuler = false;
        _rulerMeasurements.Clear();
        _freeformPhysicalPoints.Clear();
        _hoveredWindow = null;

        BtnModeRect.IsChecked = !_videoSelectMode && mode == CaptureMode.Rectangle;
        BtnModeWindow.IsChecked = !_videoSelectMode && mode == CaptureMode.Window;
        BtnModeFullscreen.IsChecked = !_videoSelectMode && mode == CaptureMode.Fullscreen;
        BtnModeFreeform.IsChecked = !_videoSelectMode && mode == CaptureMode.Freeform;
        BtnModeRuler.IsChecked = !_videoSelectMode && mode == CaptureMode.Ruler;
        BtnModeScrolling.IsChecked = !_videoSelectMode && mode == CaptureMode.Scrolling;
        BtnModeVideo.IsChecked = _videoSelectMode;

        HintText.Text = _directQrMode
            ? _loc["OverlayHintQr"]
            : _videoSelectMode
                ? (mode == CaptureMode.Window ? _loc["OverlayHintVideoWindow"] : _loc["OverlayHintVideo"])
                : mode switch
                {
                    CaptureMode.Rectangle => _loc["OverlayHintRect"],
                    CaptureMode.Window => _loc["OverlayHintWindow"],
                    CaptureMode.Fullscreen => _loc["OverlayHintFullscreen"],
                    CaptureMode.Freeform => _loc["OverlayHintFreeform"],
                    CaptureMode.Ruler => _loc["OverlayHintRuler"],
                    CaptureMode.Scrolling => _loc["OverlayHintScrolling"],
                    _ => _loc["OverlayHintRect"]
                };
        HintPill.Visibility = Visibility.Visible;
        Cursor = mode == CaptureMode.Window ? WpfCursors.Hand : WpfCursors.Cross;

        if (notifyChange && !_directQrMode && mode != CaptureMode.Ruler)
            ModeOrQuickMarkupChanged?.Invoke(_activeMode, _quickMarkupEnabled);

        if (mode == CaptureMode.Fullscreen && triggerFullscreenImmediately && !_directQrMode)
        {
            if (_quickMarkupEnabled)
            {
                EnterMarkupStage(new Int32Rect(0, 0, _snapshot.VirtualWidth, _snapshot.VirtualHeight));
                return;
            }
            CapturedImage = _snapshot.FullScreenBitmap;
            Outcome = CaptureOverlayOutcome.StandardCapture;
            DialogResult = true;
            Close();
            return;
        }

        if (mode == CaptureMode.Window)
            UpdateHoveredWindow();

        RefreshVisuals();
    }

    private void EnterMarkupStage(Int32Rect physicalCropRect)
    {
        _isMarkupStage = true;
        _selectionPhysical = physicalCropRect;
        _selectionCropCache = null;
        _inlineAnnotations.Clear();
        _activeInlineStroke = null;
        _activeInlineShape = null;
        _activeInlineRedaction = null;
        _activeInlineSpotlight = null;
        _resizeHandle = SelectionHandle.None;
        CancelQuickTextEdit();

        SetQuickTool(QuickDrawTool.AdjustFrame);
        HintText.Text = _loc["OverlayHintQuickMarkup"];
        HintPill.Visibility = Visibility.Visible;
        QuickDrawBar.Visibility = Visibility.Visible;
        QuickActionBar.Visibility = Visibility.Visible;
        QuickColorPanel.Visibility = Visibility.Collapsed;
        QBtnUndo.IsEnabled = false;
        LoupeCard.Visibility = Visibility.Collapsed;

        RefreshVisuals();
        PositionQuickMarkupBars();
    }

    private void ExitMarkupStage()
    {
        CancelQuickTextEdit();
        _isMarkupStage = false;
        _selectionCropCache = null;
        _inlineAnnotations.Clear();
        _activeInlineStroke = null;
        _activeInlineShape = null;
        _activeInlineRedaction = null;
        _activeInlineSpotlight = null;
        _resizeHandle = SelectionHandle.None;
        QuickDrawBar.Visibility = Visibility.Collapsed;
        QuickActionBar.Visibility = Visibility.Collapsed;
        QuickColorPanel.Visibility = Visibility.Collapsed;
        _inlineCanvas.InvalidateVisual();
    }

    private void SetQuickTool(QuickDrawTool tool)
    {
        CommitQuickTextEdit();
        _quickTool = tool;
        QBtnPen.IsChecked = tool == QuickDrawTool.Pen;
        QBtnLine.IsChecked = tool == QuickDrawTool.Line;
        QBtnArrow.IsChecked = tool == QuickDrawTool.Arrow;
        QBtnRect.IsChecked = tool == QuickDrawTool.Rectangle;
        QBtnEllipse.IsChecked = tool == QuickDrawTool.Ellipse;
        QBtnHighlighter.IsChecked = tool == QuickDrawTool.Highlighter;
        QBtnText.IsChecked = tool == QuickDrawTool.Text;
        QBtnBlur.IsChecked = tool == QuickDrawTool.Blur;
        QBtnSpotlight.IsChecked = tool == QuickDrawTool.Spotlight;
        QBtnStep.IsChecked = tool == QuickDrawTool.StepMarker;
        QuickColorPanel.Visibility = Visibility.Collapsed;

        Cursor = tool switch
        {
            QuickDrawTool.AdjustFrame => WpfCursors.Arrow,
            QuickDrawTool.Pen or QuickDrawTool.Highlighter => WpfCursors.Pen,
            QuickDrawTool.Text => WpfCursors.IBeam,
            QuickDrawTool.StepMarker => WpfCursors.Hand,
            _ => WpfCursors.Cross
        };
    }

    private void ToggleQuickTool(QuickDrawTool tool)
    {
        SetQuickTool(_quickTool == tool ? QuickDrawTool.AdjustFrame : tool);
    }

    private void PositionQuickMarkupBars()
    {
        if (!_isMarkupStage || ActualWidth <= 0 || ActualHeight <= 0) return;

        var selCanvas = GetSelectionCanvasRect();

        QuickDrawBar.Measure(new System.Windows.Size(double.PositiveInfinity, double.PositiveInfinity));
        QuickActionBar.Measure(new System.Windows.Size(double.PositiveInfinity, double.PositiveInfinity));

        double drawW = Math.Ceiling(QuickDrawBar.DesiredSize.Width);
        double drawH = Math.Ceiling(QuickDrawBar.DesiredSize.Height);
        double actW = Math.Ceiling(QuickActionBar.DesiredSize.Width);
        double actH = Math.Ceiling(QuickActionBar.DesiredSize.Height);

        const double gap = 8.0;
        const double pad = 8.0;

        double drawX = selCanvas.Right + gap;
        if (drawX + drawW > ActualWidth - pad)
        {
            drawX = selCanvas.Left - drawW - gap;
            if (drawX < pad)
                drawX = Math.Max(pad, selCanvas.Right - drawW - gap);
        }
        double drawY = Math.Clamp(selCanvas.Bottom - drawH, pad, Math.Max(pad, ActualHeight - drawH - pad));
        Canvas.SetLeft(QuickDrawBar, Math.Round(drawX));
        Canvas.SetTop(QuickDrawBar, Math.Round(drawY));

        double actX = Math.Clamp(selCanvas.Right - actW, pad, Math.Max(pad, ActualWidth - actW - pad));
        double actY = selCanvas.Bottom + gap;
        if (actY + actH > ActualHeight - pad)
        {
            actY = selCanvas.Top - actH - gap;
            if (actY < pad)
                actY = Math.Max(pad, selCanvas.Bottom - actH - gap);
        }
        Canvas.SetLeft(QuickActionBar, Math.Round(actX));
        Canvas.SetTop(QuickActionBar, Math.Round(actY));

        if (QuickColorPanel.Visibility == Visibility.Visible)
        {
            QuickColorPanel.Measure(new System.Windows.Size(double.PositiveInfinity, double.PositiveInfinity));
            double cw = Math.Ceiling(QuickColorPanel.DesiredSize.Width);
            double ch = Math.Ceiling(QuickColorPanel.DesiredSize.Height);
            double cx = drawX + drawW + 8;
            if (cx + cw > ActualWidth - pad)
                cx = Math.Max(pad, drawX - cw - 8);
            double cy = Math.Clamp(drawY + drawH - ch, pad, Math.Max(pad, ActualHeight - ch - pad));
            Canvas.SetLeft(QuickColorPanel, Math.Round(cx));
            Canvas.SetTop(QuickColorPanel, Math.Round(cy));
        }
    }

    private BitmapSource GetSelectionCropBase()
    {
        if (_selectionCropCache == null || _selectionCropCacheRect != _selectionPhysical)
        {
            _selectionCropCache = ScreenCaptureService.CropBitmap(_snapshot.FullScreenBitmap, _selectionPhysical);
            _selectionCropCacheRect = _selectionPhysical;
        }
        return _selectionCropCache;
    }

    private WpfPoint GetPhysicalCursorPosition()
    {
        NativeMethods.GetCursorPos(out var pt);
        return new WpfPoint(pt.X, pt.Y);
    }

    private WpfPoint PhysicalToCanvas(double physX, double physY)
    {
        return VirtualScreenMapper.PhysicalToCanvas(
            physX, physY,
            _snapshot.VirtualLeft, _snapshot.VirtualTop,
            _snapshot.VirtualWidth, _snapshot.VirtualHeight,
            ActualWidth, ActualHeight);
    }

    private WpfRect PhysicalRectToCanvas(int left, int top, int right, int bottom)
    {
        return VirtualScreenMapper.PhysicalRectToCanvas(
            left, top, right, bottom,
            _snapshot.VirtualLeft, _snapshot.VirtualTop,
            _snapshot.VirtualWidth, _snapshot.VirtualHeight,
            ActualWidth, ActualHeight);
    }

    private WpfRect GetSelectionCanvasRect()
    {
        return PhysicalRectToCanvas(
            _snapshot.VirtualLeft + _selectionPhysical.X,
            _snapshot.VirtualTop + _selectionPhysical.Y,
            _snapshot.VirtualLeft + _selectionPhysical.X + _selectionPhysical.Width,
            _snapshot.VirtualTop + _selectionPhysical.Y + _selectionPhysical.Height);
    }

    private WpfPoint PhysicalToCropLocal(WpfPoint phys)
    {
        double localX = (phys.X - _snapshot.VirtualLeft) - _selectionPhysical.X;
        double localY = (phys.Y - _snapshot.VirtualTop) - _selectionPhysical.Y;
        return new WpfPoint(
            Math.Clamp(localX, 0, _selectionPhysical.Width),
            Math.Clamp(localY, 0, _selectionPhysical.Height));
    }

    private NativeMethods.RECT GetEffectiveWindowBounds(WindowCandidate candidate)
    {
        return _videoSelectMode && _settings.VideoExcludeWindowTitleBar
            ? candidate.EffectiveClientBounds
            : candidate.Bounds;
    }

    private void UpdateHoveredWindow()
    {
        var pt = GetPhysicalCursorPosition();
        int px = (int)Math.Round(pt.X);
        int py = (int)Math.Round(pt.Y);
        _hoveredWindow = _snapshot.Windows.FirstOrDefault(w => w.Bounds.Contains(px, py));
    }

    private void RefreshVisuals()
    {
        if (ActualWidth <= 0 || ActualHeight <= 0) return;

        var fullGeometry = new RectangleGeometry(new WpfRect(0, 0, ActualWidth, ActualHeight));
        Geometry? cutout = null;

        SelectionBorder.Visibility = Visibility.Collapsed;
        FreeformPath.Visibility = Visibility.Collapsed;
        DimensionBadge.Visibility = Visibility.Collapsed;

        // Keep Ruler mode very light so designers see every UI border clearly
        var dimBrush = _activeMode == CaptureMode.Ruler
            ? new SolidColorBrush(MediaColor.FromArgb(0x28, 0x00, 0x00, 0x00))
            : new SolidColorBrush(MediaColor.FromArgb(0x78, 0x00, 0x00, 0x00));
        dimBrush.Freeze();
        DimMaskPath.Fill = dimBrush;
        InitialDimBackdrop.Fill = dimBrush;

        if (_isMarkupStage)
        {
            var cRect = GetSelectionCanvasRect();
            cutout = new RectangleGeometry(cRect);

            SelectionBorder.BorderBrush = WpfBrushes.White;
            SelectionBorder.BorderThickness = new Thickness(1.5);
            SelectionBorder.CornerRadius = new CornerRadius(0);
            Canvas.SetLeft(SelectionBorder, cRect.X);
            Canvas.SetTop(SelectionBorder, cRect.Y);
            SelectionBorder.Width = cRect.Width;
            SelectionBorder.Height = cRect.Height;
            SelectionBorder.Visibility = Visibility.Visible;

            ShowBadge($"{_selectionPhysical.Width} × {_selectionPhysical.Height}", cRect);
        }
        else if ((_activeMode == CaptureMode.Rectangle || _activeMode == CaptureMode.Scrolling) && _isDraggingSelection)
        {
            int x1 = (int)Math.Round(Math.Min(_dragStartPhysical.X, _dragCurrentPhysical.X));
            int y1 = (int)Math.Round(Math.Min(_dragStartPhysical.Y, _dragCurrentPhysical.Y));
            int x2 = (int)Math.Round(Math.Max(_dragStartPhysical.X, _dragCurrentPhysical.X));
            int y2 = (int)Math.Round(Math.Max(_dragStartPhysical.Y, _dragCurrentPhysical.Y));

            var cRect = PhysicalRectToCanvas(x1, y1, x2, y2);
            if (cRect.Width >= 1 && cRect.Height >= 1)
            {
                cutout = new RectangleGeometry(cRect);

                SelectionBorder.BorderBrush = _videoSelectMode
                    ? new SolidColorBrush(MediaColor.FromRgb(0xEF, 0x44, 0x44))
                    : _activeMode == CaptureMode.Scrolling
                        ? new SolidColorBrush(MediaColor.FromRgb(0x60, 0xCD, 0xFF))
                        : _directQrMode
                            ? new SolidColorBrush(MediaColor.FromRgb(0xFF, 0xC8, 0x3D))
                            : WpfBrushes.White;
                SelectionBorder.BorderThickness = new Thickness((_directQrMode || _videoSelectMode || _activeMode == CaptureMode.Scrolling) ? 2.0 : 1.5);
                SelectionBorder.CornerRadius = new CornerRadius(0);
                Canvas.SetLeft(SelectionBorder, cRect.X);
                Canvas.SetTop(SelectionBorder, cRect.Y);
                SelectionBorder.Width = cRect.Width;
                SelectionBorder.Height = cRect.Height;
                SelectionBorder.Visibility = Visibility.Visible;

                ShowBadge($"{Math.Max(1, x2 - x1)} × {Math.Max(1, y2 - y1)}", cRect);
            }
        }
        else if (_activeMode == CaptureMode.Window && _hoveredWindow != null)
        {
            var b = GetEffectiveWindowBounds(_hoveredWindow);
            var cRect = PhysicalRectToCanvas(b.Left, b.Top, b.Right, b.Bottom);
            cutout = new RectangleGeometry(cRect);

            SelectionBorder.BorderBrush = _videoSelectMode
                ? new SolidColorBrush(MediaColor.FromRgb(0xEF, 0x44, 0x44))
                : new SolidColorBrush(MediaColor.FromRgb(0x60, 0xCD, 0xFF));
            SelectionBorder.BorderThickness = new Thickness(2.5);
            SelectionBorder.CornerRadius = new CornerRadius(4);
            Canvas.SetLeft(SelectionBorder, cRect.X);
            Canvas.SetTop(SelectionBorder, cRect.Y);
            SelectionBorder.Width = cRect.Width;
            SelectionBorder.Height = cRect.Height;
            SelectionBorder.Visibility = Visibility.Visible;

            string title = _hoveredWindow.Title.Length > 34
                ? _hoveredWindow.Title[..34] + "…"
                : _hoveredWindow.Title;
            ShowBadge($"{title}  •  {b.Width} × {b.Height}", cRect);
        }
        else if (_activeMode == CaptureMode.Freeform && _isDraggingSelection && _freeformPhysicalPoints.Count >= 2)
        {
            var geo = new StreamGeometry { FillRule = FillRule.Nonzero };
            using (var ctx = geo.Open())
            {
                var first = PhysicalToCanvas(_freeformPhysicalPoints[0].X, _freeformPhysicalPoints[0].Y);
                ctx.BeginFigure(first, isFilled: true, isClosed: true);
                for (int i = 1; i < _freeformPhysicalPoints.Count; i++)
                {
                    var p = PhysicalToCanvas(_freeformPhysicalPoints[i].X, _freeformPhysicalPoints[i].Y);
                    ctx.LineTo(p, isStroked: true, isSmoothJoin: true);
                }
            }
            geo.Freeze();

            cutout = geo;
            FreeformPath.Data = geo;
            FreeformPath.Visibility = Visibility.Visible;

            double minX = _freeformPhysicalPoints.Min(p => p.X);
            double minY = _freeformPhysicalPoints.Min(p => p.Y);
            double maxX = _freeformPhysicalPoints.Max(p => p.X);
            double maxY = _freeformPhysicalPoints.Max(p => p.Y);
            var cRect = PhysicalRectToCanvas((int)minX, (int)minY, (int)maxX, (int)maxY);
            ShowBadge($"{Math.Max(1, (int)(maxX - minX))} × {Math.Max(1, (int)(maxY - minY))}", cRect);
        }
        else if (_activeMode == CaptureMode.Fullscreen)
        {
            var cRect = new WpfRect(2, 2, Math.Max(0, ActualWidth - 4), Math.Max(0, ActualHeight - 4));
            cutout = new RectangleGeometry(cRect);
            SelectionBorder.BorderBrush = new SolidColorBrush(MediaColor.FromRgb(0x60, 0xCD, 0xFF));
            SelectionBorder.BorderThickness = new Thickness(3);
            SelectionBorder.CornerRadius = new CornerRadius(0);
            Canvas.SetLeft(SelectionBorder, 0);
            Canvas.SetTop(SelectionBorder, 0);
            SelectionBorder.Width = ActualWidth;
            SelectionBorder.Height = ActualHeight;
            SelectionBorder.Visibility = Visibility.Visible;
        }

        if (cutout != null)
        {
            var combined = new CombinedGeometry(GeometryCombineMode.Exclude, fullGeometry, cutout);
            combined.Freeze();
            DimMaskPath.Data = combined;
            InitialDimBackdrop.Visibility = Visibility.Collapsed;
        }
        else
        {
            DimMaskPath.Data = null;
            InitialDimBackdrop.Visibility = Visibility.Visible;
        }

        _inlineCanvas.InvalidateVisual();
    }

    private void ShowBadge(string text, WpfRect anchorCanvasRect)
    {
        DimensionText.Text = text;
        DimensionBadge.Visibility = Visibility.Visible;
        DimensionBadge.Measure(new System.Windows.Size(double.PositiveInfinity, double.PositiveInfinity));
        double bw = DimensionBadge.DesiredSize.Width;
        double bh = DimensionBadge.DesiredSize.Height;

        double bx = anchorCanvasRect.X;
        double by = anchorCanvasRect.Y - bh - 8;
        if (by < 8)
            by = anchorCanvasRect.Bottom + 8;
        if (by + bh > ActualHeight - 8)
            by = anchorCanvasRect.Y + 8;

        bx = Math.Clamp(bx, 8, Math.Max(8, ActualWidth - bw - 8));
        Canvas.SetLeft(DimensionBadge, Math.Round(bx));
        Canvas.SetTop(DimensionBadge, Math.Round(by));
    }

    private static WpfPoint SnapRulerEnd(WpfPoint start, WpfPoint rawEnd)
    {
        if (!Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)) return rawEnd;
        double dx = rawEnd.X - start.X;
        double dy = rawEnd.Y - start.Y;
        double angle = Math.Round(Math.Atan2(dy, dx) / (Math.PI / 4.0)) * (Math.PI / 4.0);
        double len = Math.Sqrt(dx * dx + dy * dy);
        return new WpfPoint(Math.Round(start.X + Math.Cos(angle) * len), Math.Round(start.Y + Math.Sin(angle) * len));
    }

    private SelectionHandle HitTestSelectionHandles(WpfPoint canvasPt)
    {
        var r = GetSelectionCanvasRect();
        const double hitR = 9.0;
        const double hitRSq = hitR * hitR;

        foreach (var (kind, hp) in GetCanvasSelectionHandles(r))
        {
            double dx = canvasPt.X - hp.X;
            double dy = canvasPt.Y - hp.Y;
            if (dx * dx + dy * dy <= hitRSq)
                return kind;
        }

        if (r.Contains(canvasPt))
            return SelectionHandle.Body;

        return SelectionHandle.None;
    }

    private static (SelectionHandle Kind, WpfPoint Pt)[] GetCanvasSelectionHandles(WpfRect r) =>
    [
        (SelectionHandle.TopLeft, new WpfPoint(r.Left, r.Top)),
        (SelectionHandle.Top, new WpfPoint(r.Left + r.Width * 0.5, r.Top)),
        (SelectionHandle.TopRight, new WpfPoint(r.Right, r.Top)),
        (SelectionHandle.Right, new WpfPoint(r.Right, r.Top + r.Height * 0.5)),
        (SelectionHandle.BottomRight, new WpfPoint(r.Right, r.Bottom)),
        (SelectionHandle.Bottom, new WpfPoint(r.Left + r.Width * 0.5, r.Bottom)),
        (SelectionHandle.BottomLeft, new WpfPoint(r.Left, r.Bottom)),
        (SelectionHandle.Left, new WpfPoint(r.Left, r.Top + r.Height * 0.5))
    ];

    private static System.Windows.Input.Cursor CursorForSelectionHandle(SelectionHandle h) => h switch
    {
        SelectionHandle.TopLeft or SelectionHandle.BottomRight => WpfCursors.SizeNWSE,
        SelectionHandle.TopRight or SelectionHandle.BottomLeft => WpfCursors.SizeNESW,
        SelectionHandle.Top or SelectionHandle.Bottom => WpfCursors.SizeNS,
        SelectionHandle.Left or SelectionHandle.Right => WpfCursors.SizeWE,
        SelectionHandle.Body => WpfCursors.SizeAll,
        _ => WpfCursors.Arrow
    };

    private void BeginQuickTextEdit(WpfPoint canvasPt, WpfPoint cropLocalPt)
    {
        CommitQuickTextEdit();
        _pendingQuickTextLocal = cropLocalPt;

        double fontSizePx = Math.Clamp(_quickThickness * 4.4, 16, 42);
        var cRect = GetSelectionCanvasRect();
        double scaleY = cRect.Height / Math.Max(1, _selectionPhysical.Height);

        QuickTextBox.Text = string.Empty;
        QuickTextBox.Foreground = new SolidColorBrush(_quickColor);
        QuickTextBox.FontSize = Math.Max(12, fontSizePx * scaleY);
        QuickTextBox.FontWeight = _settings.TextBold ? FontWeights.Bold : FontWeights.Normal;
        Canvas.SetLeft(QuickTextBox, Math.Round(Math.Clamp(canvasPt.X - 6, cRect.Left, Math.Max(cRect.Left, cRect.Right - 90))));
        Canvas.SetTop(QuickTextBox, Math.Round(Math.Clamp(canvasPt.Y - 4, cRect.Top, Math.Max(cRect.Top, cRect.Bottom - 36))));
        QuickTextBox.Visibility = Visibility.Visible;

        Dispatcher.BeginInvoke(DispatcherPriority.Input, () => QuickTextBox.Focus());
    }

    private void CommitQuickTextEdit()
    {
        if (_committingQuickText || QuickTextBox.Visibility != Visibility.Visible) return;
        _committingQuickText = true;
        try
        {
            string text = QuickTextBox.Text.TrimEnd();
            QuickTextBox.Visibility = Visibility.Collapsed;
            if (!string.IsNullOrWhiteSpace(text))
            {
                _inlineAnnotations.Add(new TextAnnotation
                {
                    Position = _pendingQuickTextLocal,
                    Text = text,
                    Color = _quickColor,
                    FontSize = Math.Clamp(_quickThickness * 4.4, 16, 42),
                    IsBold = _settings.TextBold,
                    HasBackgroundPill = _settings.TextBackgroundPill
                });
                QBtnUndo.IsEnabled = _inlineAnnotations.Count > 0;
                _inlineCanvas.InvalidateVisual();
            }
        }
        finally
        {
            _committingQuickText = false;
        }
    }

    private void CancelQuickTextEdit()
    {
        QuickTextBox.Visibility = Visibility.Collapsed;
    }

    private void QuickTextBox_PreviewKeyDown(object sender, WpfKeyEventArgs e)
    {
        if (e.Key == Key.Enter && !Keyboard.Modifiers.HasFlag(ModifierKeys.Shift))
        {
            CommitQuickTextEdit();
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            CancelQuickTextEdit();
            e.Handled = true;
        }
    }

    private void QuickTextBox_LostFocus(object sender, RoutedEventArgs e) => CommitQuickTextEdit();

    private void RootGrid_MouseLeftButtonDown(object sender, WpfMouseButtonEventArgs e)
    {
        if (_activeMode == CaptureMode.Ruler)
        {
            var pt = GetPhysicalCursorPosition();
            _isDraggingRuler = true;
            _rulerStartPhys = pt;
            _rulerCurrentPhys = pt;
            RootGrid.CaptureMouse();
            _inlineCanvas.InvalidateVisual();
            UpdateLoupeAtCursor();
            return;
        }

        if (_isMarkupStage)
        {
            if (QuickTextBox.Visibility == Visibility.Visible)
                CommitQuickTextEdit();

            QuickColorPanel.Visibility = Visibility.Collapsed;
            var canvasPt = e.GetPosition(RootGrid);
            var physPt = GetPhysicalCursorPosition();
            var hit = HitTestSelectionHandles(canvasPt);

            if (hit != SelectionHandle.None && hit != SelectionHandle.Body)
            {
                _resizeHandle = hit;
                _resizeStartPhysical = physPt;
                _resizeOrigSelection = _selectionPhysical;
                RootGrid.CaptureMouse();
                return;
            }

            if (hit == SelectionHandle.Body)
            {
                if (_quickTool == QuickDrawTool.AdjustFrame)
                {
                    _resizeHandle = SelectionHandle.Body;
                    _resizeStartPhysical = physPt;
                    _resizeOrigSelection = _selectionPhysical;
                    RootGrid.CaptureMouse();
                    return;
                }

                var localPt = PhysicalToCropLocal(physPt);

                if (_quickTool == QuickDrawTool.Text)
                {
                    BeginQuickTextEdit(canvasPt, localPt);
                    return;
                }

                if (_quickTool == QuickDrawTool.StepMarker)
                {
                    int nextNum = _inlineAnnotations.OfType<StepMarkerAnnotation>().Select(s => s.Number).DefaultIfEmpty(0).Max() + 1;
                    _inlineAnnotations.Add(new StepMarkerAnnotation
                    {
                        Center = localPt,
                        Number = nextNum,
                        Color = _quickColor,
                        Radius = Math.Clamp(_settings.StepMarkerRadius, 12, 26)
                    });
                    QBtnUndo.IsEnabled = _inlineAnnotations.Count > 0;
                    _inlineCanvas.InvalidateVisual();
                    return;
                }

                if (_quickTool == QuickDrawTool.Blur)
                {
                    _activeInlineRedaction = new RedactionAnnotation
                    {
                        Kind = _settings.LastRedactionKind,
                        Start = localPt,
                        End = localPt,
                        Strength = _settings.RedactionStrength
                    };
                    _inlineAnnotations.Add(_activeInlineRedaction);
                }
                else if (_quickTool == QuickDrawTool.Spotlight)
                {
                    _activeInlineSpotlight = new SpotlightAnnotation
                    {
                        Start = localPt,
                        End = localPt,
                        DimOpacity = Math.Clamp(_settings.SpotlightDimPercent / 100.0, 0.25, 0.90),
                        BorderColor = _quickColor
                    };
                    _inlineAnnotations.Add(_activeInlineSpotlight);
                }
                else if (_quickTool is QuickDrawTool.Pen or QuickDrawTool.Highlighter)
                {
                    bool isHi = _quickTool == QuickDrawTool.Highlighter;
                    _activeInlineStroke = new StrokeAnnotation
                    {
                        Color = isHi ? MediaColor.FromRgb(0xFF, 0xEB, 0x3B) : _quickColor,
                        Thickness = isHi ? Math.Max(18, _quickThickness * 3.8) : _quickThickness,
                        IsHighlighter = isHi,
                        Points = [localPt]
                    };
                    if (isHi && _quickColor != MediaColor.FromRgb(0xEF, 0x44, 0x44))
                        _activeInlineStroke.Color = _quickColor;
                    _inlineAnnotations.Add(_activeInlineStroke);
                }
                else
                {
                    var shapeKind = _quickTool switch
                    {
                        QuickDrawTool.Line => ShapeKind.Line,
                        QuickDrawTool.Arrow => ShapeKind.Arrow,
                        QuickDrawTool.Ellipse => ShapeKind.Ellipse,
                        _ => ShapeKind.Rectangle
                    };
                    _activeInlineShape = new ShapeAnnotation
                    {
                        Kind = shapeKind,
                        Start = localPt,
                        End = localPt,
                        StrokeColor = _quickColor,
                        FillColor = Colors.Transparent,
                        Thickness = _quickThickness
                    };
                    _inlineAnnotations.Add(_activeInlineShape);
                }

                QBtnUndo.IsEnabled = _inlineAnnotations.Count > 0;
                RootGrid.CaptureMouse();
                _inlineCanvas.InvalidateVisual();
                return;
            }

            if (_quickTool == QuickDrawTool.AdjustFrame && _activeMode == CaptureMode.Rectangle)
                ExitMarkupStage();
            else
                return;
        }

        if (_activeMode == CaptureMode.Fullscreen)
        {
            if (_quickMarkupEnabled && !_directQrMode)
            {
                EnterMarkupStage(new Int32Rect(0, 0, _snapshot.VirtualWidth, _snapshot.VirtualHeight));
                return;
            }
            CapturedImage = _snapshot.FullScreenBitmap;
            Outcome = _directQrMode ? CaptureOverlayOutcome.QuickQr : CaptureOverlayOutcome.StandardCapture;
            DialogResult = true;
            Close();
            return;
        }

        if (_activeMode == CaptureMode.Window)
        {
            UpdateHoveredWindow();
            if (_hoveredWindow != null)
            {
                var b = GetEffectiveWindowBounds(_hoveredWindow);
                if (_videoSelectMode)
                {
                    if (b.Width >= 32 && b.Height >= 32)
                    {
                        VideoPhysicalRect = new Int32Rect(b.Left, b.Top, b.Width, b.Height);
                        Outcome = CaptureOverlayOutcome.StartVideoRecording;
                        DialogResult = true;
                        Close();
                    }
                    return;
                }

                var cropRect = new Int32Rect(
                    b.Left - _snapshot.VirtualLeft,
                    b.Top - _snapshot.VirtualTop,
                    b.Width,
                    b.Height);

                if (_quickMarkupEnabled && !_directQrMode)
                {
                    EnterMarkupStage(cropRect);
                    return;
                }

                CapturedImage = ScreenCaptureService.CropBitmap(_snapshot.FullScreenBitmap, cropRect);
                CapturedRegion = new SavedRegion { X = cropRect.X, Y = cropRect.Y, Width = cropRect.Width, Height = cropRect.Height };
                Outcome = _directQrMode ? CaptureOverlayOutcome.QuickQr : CaptureOverlayOutcome.StandardCapture;
                DialogResult = true;
                Close();
            }
            return;
        }

        _isDraggingSelection = true;
        HintPill.Visibility = Visibility.Collapsed;
        var startPt = GetPhysicalCursorPosition();
        _dragStartPhysical = startPt;
        _dragCurrentPhysical = startPt;

        if (_activeMode == CaptureMode.Freeform)
        {
            _freeformPhysicalPoints.Clear();
            _freeformPhysicalPoints.Add(startPt);
        }

        RootGrid.CaptureMouse();
        RefreshVisuals();
        UpdateLoupeAtCursor();
    }

    private void RootGrid_MouseMove(object sender, WpfMouseEventArgs e)
    {
        UpdateLoupeAtCursor();

        if (_activeMode == CaptureMode.Ruler)
        {
            var pt = GetPhysicalCursorPosition();
            _rulerHoverPhys = pt;
            _hasRulerHover = true;
            if (_isDraggingRuler && RootGrid.IsMouseCaptured)
            {
                _rulerCurrentPhys = SnapRulerEnd(_rulerStartPhys, pt);
            }
            _inlineCanvas.InvalidateVisual();
            return;
        }

        if (_isMarkupStage)
        {
            var physPt = GetPhysicalCursorPosition();

            if (_resizeHandle != SelectionHandle.None && RootGrid.IsMouseCaptured)
            {
                ApplySelectionResize(physPt);
                RefreshVisuals();
                PositionQuickMarkupBars();
                return;
            }

            if (_activeInlineStroke != null && RootGrid.IsMouseCaptured)
            {
                var localPt = PhysicalToCropLocal(physPt);
                var last = _activeInlineStroke.Points[^1];
                double dx = localPt.X - last.X;
                double dy = localPt.Y - last.Y;
                if (dx * dx + dy * dy >= 4.0)
                {
                    _activeInlineStroke.Points.Add(localPt);
                    _inlineCanvas.InvalidateVisual();
                }
                return;
            }

            if (_activeInlineRedaction != null && RootGrid.IsMouseCaptured)
            {
                _activeInlineRedaction.End = PhysicalToCropLocal(physPt);
                _inlineCanvas.InvalidateVisual();
                return;
            }

            if (_activeInlineSpotlight != null && RootGrid.IsMouseCaptured)
            {
                _activeInlineSpotlight.End = PhysicalToCropLocal(physPt);
                _inlineCanvas.InvalidateVisual();
                return;
            }

            if (_activeInlineShape != null && RootGrid.IsMouseCaptured)
            {
                var localPt = PhysicalToCropLocal(physPt);
                if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift))
                {
                    double dx = localPt.X - _activeInlineShape.Start.X;
                    double dy = localPt.Y - _activeInlineShape.Start.Y;
                    if (_activeInlineShape.Kind is ShapeKind.Line or ShapeKind.Arrow)
                    {
                        double angle = Math.Round(Math.Atan2(dy, dx) / (Math.PI / 4.0)) * (Math.PI / 4.0);
                        double len = Math.Sqrt(dx * dx + dy * dy);
                        localPt = new WpfPoint(_activeInlineShape.Start.X + Math.Cos(angle) * len, _activeInlineShape.Start.Y + Math.Sin(angle) * len);
                    }
                    else
                    {
                        double side = Math.Max(Math.Abs(dx), Math.Abs(dy));
                        localPt = new WpfPoint(
                            _activeInlineShape.Start.X + Math.Sign(dx == 0 ? 1 : dx) * side,
                            _activeInlineShape.Start.Y + Math.Sign(dy == 0 ? 1 : dy) * side);
                    }
                }
                _activeInlineShape.End = localPt;
                _inlineCanvas.InvalidateVisual();
                return;
            }

            var hit = HitTestSelectionHandles(e.GetPosition(RootGrid));
            if (hit != SelectionHandle.None && hit != SelectionHandle.Body)
            {
                Cursor = CursorForSelectionHandle(hit);
            }
            else if (hit == SelectionHandle.Body)
            {
                Cursor = _quickTool switch
                {
                    QuickDrawTool.AdjustFrame => WpfCursors.SizeAll,
                    QuickDrawTool.Pen or QuickDrawTool.Highlighter => WpfCursors.Pen,
                    QuickDrawTool.Text => WpfCursors.IBeam,
                    _ => WpfCursors.Cross
                };
            }
            else
            {
                Cursor = _quickTool == QuickDrawTool.AdjustFrame ? WpfCursors.Cross : WpfCursors.Arrow;
            }
            return;
        }

        if (_activeMode == CaptureMode.Window && !_isDraggingSelection)
        {
            var prev = _hoveredWindow;
            UpdateHoveredWindow();
            if (prev?.Handle != _hoveredWindow?.Handle)
                RefreshVisuals();
            return;
        }

        if (!_isDraggingSelection) return;

        var curPt = GetPhysicalCursorPosition();
        _dragCurrentPhysical = curPt;

        if (_activeMode == CaptureMode.Freeform)
        {
            if (_freeformPhysicalPoints.Count == 0)
            {
                _freeformPhysicalPoints.Add(curPt);
            }
            else
            {
                var last = _freeformPhysicalPoints[^1];
                double dx = curPt.X - last.X;
                double dy = curPt.Y - last.Y;
                if (dx * dx + dy * dy >= 9.0)
                    _freeformPhysicalPoints.Add(curPt);
            }
        }

        RefreshVisuals();
    }

    private void ApplySelectionResize(WpfPoint currentPhys)
    {
        int dx = (int)Math.Round(currentPhys.X - _resizeStartPhysical.X);
        int dy = (int)Math.Round(currentPhys.Y - _resizeStartPhysical.Y);
        int maxW = _snapshot.VirtualWidth;
        int maxH = _snapshot.VirtualHeight;
        const int minSz = 20;

        if (_resizeHandle == SelectionHandle.Body)
        {
            int nx = Math.Clamp(_resizeOrigSelection.X + dx, 0, Math.Max(0, maxW - _resizeOrigSelection.Width));
            int ny = Math.Clamp(_resizeOrigSelection.Y + dy, 0, Math.Max(0, maxH - _resizeOrigSelection.Height));
            _selectionPhysical = new Int32Rect(nx, ny, _resizeOrigSelection.Width, _resizeOrigSelection.Height);
            return;
        }

        int oldX = _selectionPhysical.X;
        int oldY = _selectionPhysical.Y;

        int l = _resizeOrigSelection.X;
        int t = _resizeOrigSelection.Y;
        int r = _resizeOrigSelection.X + _resizeOrigSelection.Width;
        int b = _resizeOrigSelection.Y + _resizeOrigSelection.Height;

        switch (_resizeHandle)
        {
            case SelectionHandle.TopLeft: l = Math.Clamp(l + dx, 0, r - minSz); t = Math.Clamp(t + dy, 0, b - minSz); break;
            case SelectionHandle.Top: t = Math.Clamp(t + dy, 0, b - minSz); break;
            case SelectionHandle.TopRight: r = Math.Clamp(r + dx, l + minSz, maxW); t = Math.Clamp(t + dy, 0, b - minSz); break;
            case SelectionHandle.Right: r = Math.Clamp(r + dx, l + minSz, maxW); break;
            case SelectionHandle.BottomRight: r = Math.Clamp(r + dx, l + minSz, maxW); b = Math.Clamp(b + dy, t + minSz, maxH); break;
            case SelectionHandle.Bottom: b = Math.Clamp(b + dy, t + minSz, maxH); break;
            case SelectionHandle.BottomLeft: l = Math.Clamp(l + dx, 0, r - minSz); b = Math.Clamp(b + dy, t + minSz, maxH); break;
            case SelectionHandle.Left: l = Math.Clamp(l + dx, 0, r - minSz); break;
        }

        _selectionPhysical = new Int32Rect(l, t, Math.Max(minSz, r - l), Math.Max(minSz, b - t));

        int shiftX = oldX - _selectionPhysical.X;
        int shiftY = oldY - _selectionPhysical.Y;
        if (shiftX != 0 || shiftY != 0)
        {
            foreach (var item in _inlineAnnotations)
                item.Translate(shiftX, shiftY);
        }
    }

    private void RootGrid_MouseLeftButtonUp(object sender, WpfMouseButtonEventArgs e)
    {
        if (_activeMode == CaptureMode.Ruler)
        {
            if (_isDraggingRuler)
            {
                _isDraggingRuler = false;
                if (RootGrid.IsMouseCaptured) RootGrid.ReleaseMouseCapture();
                double dx = _rulerCurrentPhys.X - _rulerStartPhys.X;
                double dy = _rulerCurrentPhys.Y - _rulerStartPhys.Y;
                if (dx * dx + dy * dy >= 9.0)
                {
                    _rulerMeasurements.Add(new RulerMeasurement(_rulerStartPhys, _rulerCurrentPhys));
                }
                _inlineCanvas.InvalidateVisual();
                UpdateLoupeAtCursor();
            }
            return;
        }

        if (_isMarkupStage)
        {
            if (RootGrid.IsMouseCaptured) RootGrid.ReleaseMouseCapture();
            _resizeHandle = SelectionHandle.None;
            _activeInlineStroke = null;
            if (_activeInlineShape != null)
            {
                double dx = _activeInlineShape.End.X - _activeInlineShape.Start.X;
                double dy = _activeInlineShape.End.Y - _activeInlineShape.Start.Y;
                if (dx * dx + dy * dy < 9.0)
                    _inlineAnnotations.Remove(_activeInlineShape);
                _activeInlineShape = null;
                QBtnUndo.IsEnabled = _inlineAnnotations.Count > 0;
                _inlineCanvas.InvalidateVisual();
            }
            if (_activeInlineRedaction != null)
            {
                var r = _activeInlineRedaction.NormalizedRect;
                if (r.Width < 4 || r.Height < 4)
                    _inlineAnnotations.Remove(_activeInlineRedaction);
                _activeInlineRedaction = null;
                QBtnUndo.IsEnabled = _inlineAnnotations.Count > 0;
                _inlineCanvas.InvalidateVisual();
            }
            if (_activeInlineSpotlight != null)
            {
                var r = _activeInlineSpotlight.NormalizedRect;
                if (r.Width < 8 || r.Height < 8)
                    _inlineAnnotations.Remove(_activeInlineSpotlight);
                _activeInlineSpotlight = null;
                QBtnUndo.IsEnabled = _inlineAnnotations.Count > 0;
                _inlineCanvas.InvalidateVisual();
                UpdateLoupeAtCursor();
            }
            return;
        }

        if (!_isDraggingSelection) return;
        _isDraggingSelection = false;
        RootGrid.ReleaseMouseCapture();
        UpdateLoupeAtCursor();

        if (_activeMode == CaptureMode.Scrolling)
        {
            int x1 = (int)Math.Round(Math.Min(_dragStartPhysical.X, _dragCurrentPhysical.X));
            int y1 = (int)Math.Round(Math.Min(_dragStartPhysical.Y, _dragCurrentPhysical.Y));
            int x2 = (int)Math.Round(Math.Max(_dragStartPhysical.X, _dragCurrentPhysical.X));
            int y2 = (int)Math.Round(Math.Max(_dragStartPhysical.Y, _dragCurrentPhysical.Y));
            int w = x2 - x1;
            int h = y2 - y1;
            if (w >= 64 && h >= 64)
            {
                ScrollingPhysicalRect = new Int32Rect(x1, y1, w, h);
                Outcome = CaptureOverlayOutcome.StartScrollingCapture;
                DialogResult = true;
                Close();
                return;
            }
        }
        else if (_activeMode == CaptureMode.Rectangle)
        {
            int x1 = (int)Math.Round(Math.Min(_dragStartPhysical.X, _dragCurrentPhysical.X));
            int y1 = (int)Math.Round(Math.Min(_dragStartPhysical.Y, _dragCurrentPhysical.Y));
            int x2 = (int)Math.Round(Math.Max(_dragStartPhysical.X, _dragCurrentPhysical.X));
            int y2 = (int)Math.Round(Math.Max(_dragStartPhysical.Y, _dragCurrentPhysical.Y));
            int w = x2 - x1;
            int h = y2 - y1;

            if (w >= 4 && h >= 4)
            {
                var cropRect = new Int32Rect(
                    x1 - _snapshot.VirtualLeft,
                    y1 - _snapshot.VirtualTop,
                    w,
                    h);

                if (_videoSelectMode)
                {
                    if (w >= 32 && h >= 32)
                    {
                        VideoPhysicalRect = new Int32Rect(x1, y1, w, h);
                        Outcome = CaptureOverlayOutcome.StartVideoRecording;
                        DialogResult = true;
                        Close();
                        return;
                    }
                }

                if (_directQrMode)
                {
                    CapturedImage = ScreenCaptureService.CropBitmap(_snapshot.FullScreenBitmap, cropRect);
                    Outcome = CaptureOverlayOutcome.QuickQr;
                    DialogResult = true;
                    Close();
                    return;
                }

                if (_quickMarkupEnabled)
                {
                    EnterMarkupStage(cropRect);
                    return;
                }

                CapturedImage = ScreenCaptureService.CropBitmap(_snapshot.FullScreenBitmap, cropRect);
                CapturedRegion = new SavedRegion { X = cropRect.X, Y = cropRect.Y, Width = cropRect.Width, Height = cropRect.Height };
                Outcome = CaptureOverlayOutcome.StandardCapture;
                DialogResult = true;
                Close();
                return;
            }
        }
        else if (_activeMode == CaptureMode.Freeform && _freeformPhysicalPoints.Count >= 4)
        {
            var bitmapPts = _freeformPhysicalPoints
                .Select(p => new WpfPoint(p.X - _snapshot.VirtualLeft, p.Y - _snapshot.VirtualTop))
                .ToList();
            var result = ScreenCaptureService.CropFreeform(_snapshot.FullScreenBitmap, bitmapPts);
            if (result != null)
            {
                CapturedImage = result;
                Outcome = CaptureOverlayOutcome.StandardCapture;
                DialogResult = true;
                Close();
                return;
            }
        }

        HintPill.Visibility = Visibility.Visible;
        _freeformPhysicalPoints.Clear();
        RefreshVisuals();
    }

    private void CompleteQuickMarkup(CaptureOverlayOutcome outcome)
    {
        if (!_isMarkupStage) return;
        CommitQuickTextEdit();
        var baseCrop = GetSelectionCropBase();
        CapturedRegion = new SavedRegion
        {
            X = _selectionPhysical.X,
            Y = _selectionPhysical.Y,
            Width = _selectionPhysical.Width,
            Height = _selectionPhysical.Height
        };

        CapturedImage = outcome == CaptureOverlayOutcome.QuickOpenEditor
            ? baseCrop
            : ImageExportService.RenderComposite(baseCrop, _inlineAnnotations);

        Outcome = outcome;
        DialogResult = true;
        Close();
    }

    private void UndoInlineAnnotation()
    {
        if (_inlineAnnotations.Count == 0) return;
        _inlineAnnotations.RemoveAt(_inlineAnnotations.Count - 1);
        QBtnUndo.IsEnabled = _inlineAnnotations.Count > 0;
        _inlineCanvas.InvalidateVisual();
    }

    private void RootGrid_MouseRightButtonDown(object sender, WpfMouseButtonEventArgs e)
    {
        if (_activeMode == CaptureMode.Ruler && _rulerMeasurements.Count > 0)
        {
            _rulerMeasurements.RemoveAt(_rulerMeasurements.Count - 1);
            _inlineCanvas.InvalidateVisual();
            return;
        }
        if (_isMarkupStage && _quickTool != QuickDrawTool.AdjustFrame)
        {
            SetQuickTool(QuickDrawTool.AdjustFrame);
            return;
        }
        CancelCapture();
    }

    private void CopyLastRulerMeasurement()
    {
        if (_rulerMeasurements.Count == 0) return;
        var m = _rulerMeasurements[^1];
        int dx = (int)Math.Round(Math.Abs(m.EndPhysical.X - m.StartPhysical.X));
        int dy = (int)Math.Round(Math.Abs(m.EndPhysical.Y - m.StartPhysical.Y));
        double diag = Math.Round(Math.Sqrt(dx * dx + dy * dy), 1);

        string text = dx == 0 ? $"{dy}px"
            : dy == 0 ? $"{dx}px"
            : $"{dx} × {dy} px (L: {diag.ToString(CultureInfo.InvariantCulture)}px)";

        try
        {
            System.Windows.Clipboard.SetText(text);
            HintText.Text = $"✓ {_loc["RulerCopied"]}: {text}";
            HintPill.Visibility = Visibility.Visible;
        }
        catch { }
    }

    private void Window_PreviewKeyDown(object sender, WpfKeyEventArgs e)
    {
        if (QuickTextBox.Visibility == Visibility.Visible && QuickTextBox.IsKeyboardFocusWithin)
            return;

        bool ctrl = Keyboard.Modifiers.HasFlag(ModifierKeys.Control);
        bool shift = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift);

        if (_activeMode == CaptureMode.Ruler)
        {
            if (ctrl && e.Key == Key.Z && _rulerMeasurements.Count > 0)
            {
                _rulerMeasurements.RemoveAt(_rulerMeasurements.Count - 1);
                _inlineCanvas.InvalidateVisual();
                e.Handled = true;
                return;
            }
            if ((e.Key == Key.C) && _rulerMeasurements.Count > 0)
            {
                CopyLastRulerMeasurement();
                e.Handled = true;
                return;
            }
        }

        if (_isMarkupStage)
        {
            if (e.Key == Key.Enter || (ctrl && e.Key == Key.C))
            {
                CompleteQuickMarkup(CaptureOverlayOutcome.QuickCopy);
                e.Handled = true;
                return;
            }
            if (ctrl && e.Key == Key.S)
            {
                CompleteQuickMarkup(CaptureOverlayOutcome.QuickSaveAs);
                e.Handled = true;
                return;
            }
            if (ctrl && e.Key == Key.E)
            {
                CompleteQuickMarkup(CaptureOverlayOutcome.QuickOpenEditor);
                e.Handled = true;
                return;
            }
            if (ctrl && e.Key == Key.Z)
            {
                UndoInlineAnnotation();
                e.Handled = true;
                return;
            }

            // 1-pixel precision selection adjustment with Arrow keys:
            // Arrows = move frame by 1px; Shift + Arrows = resize by 1px; Ctrl+Shift + Arrows = adjust top/left edge
            if (TryGetArrowDelta(e.Key, out int adx, out int ady))
            {
                int oldX = _selectionPhysical.X;
                int oldY = _selectionPhysical.Y;
                _selectionPhysical = ImageExportService.NudgeSelectionRect(
                    _selectionPhysical,
                    _snapshot.VirtualWidth,
                    _snapshot.VirtualHeight,
                    adx, ady,
                    resize: shift,
                    topLeftEdge: ctrl && shift,
                    minSize: 8);

                if (ctrl && shift)
                {
                    int shiftX = oldX - _selectionPhysical.X;
                    int shiftY = oldY - _selectionPhysical.Y;
                    if (shiftX != 0 || shiftY != 0)
                    {
                        foreach (var item in _inlineAnnotations)
                            item.Translate(shiftX, shiftY);
                    }
                }

                RefreshVisuals();
                PositionQuickMarkupBars();
                e.Handled = true;
                return;
            }
        }
        else if (_isDraggingSelection && _activeMode == CaptureMode.Rectangle && TryGetArrowDelta(e.Key, out int ddx, out int ddy))
        {
            // Also allow 1-pixel arrow-key nudging while dragging a rectangle before mouse release
            if (shift)
            {
                _dragCurrentPhysical = new WpfPoint(_dragCurrentPhysical.X + ddx, _dragCurrentPhysical.Y + ddy);
            }
            else
            {
                _dragStartPhysical = new WpfPoint(_dragStartPhysical.X + ddx, _dragStartPhysical.Y + ddy);
                _dragCurrentPhysical = new WpfPoint(_dragCurrentPhysical.X + ddx, _dragCurrentPhysical.Y + ddy);
            }
            RefreshVisuals();
            e.Handled = true;
            return;
        }

        switch (e.Key)
        {
            case Key.C when !ctrl && _loupeEnabled && _hexPickerActive && !_isMarkupStage:
                CopyCurrentHexToClipboard();
                e.Handled = true;
                break;
            case Key.M when !ctrl:
                BtnToggleLoupe.IsChecked = !_loupeEnabled;
                BtnToggleLoupe_Click(this, new RoutedEventArgs());
                e.Handled = true;
                break;
            case Key.Escape:
                CancelCapture();
                e.Handled = true;
                break;
            case Key.Enter when _videoSelectMode && !_isMarkupStage:
            {
                var mon = _snapshot.ActiveMonitorBounds;
                VideoPhysicalRect = new Int32Rect(mon.Left, mon.Top, mon.Width, mon.Height);
                Outcome = CaptureOverlayOutcome.StartVideoRecording;
                DialogResult = true;
                Close();
                e.Handled = true;
                break;
            }
            case Key.D1 when !_isMarkupStage:
                _videoSelectMode = false;
                SetMode(CaptureMode.Rectangle, false);
                e.Handled = true;
                break;
            case Key.D2 when !_isMarkupStage:
                _videoSelectMode = false;
                SetMode(CaptureMode.Window, false);
                e.Handled = true;
                break;
            case Key.D3 when !_isMarkupStage:
                _videoSelectMode = false;
                SetMode(CaptureMode.Fullscreen, true);
                e.Handled = true;
                break;
            case Key.D4 when !_isMarkupStage:
                _videoSelectMode = false;
                SetMode(CaptureMode.Freeform, false);
                e.Handled = true;
                break;
            case Key.D5 when !_isMarkupStage:
                _videoSelectMode = false;
                SetMode(CaptureMode.Ruler, false);
                e.Handled = true;
                break;
            case Key.D6 when !_isMarkupStage:
                _videoSelectMode = false;
                SetMode(CaptureMode.Scrolling, false);
                e.Handled = true;
                break;
            case Key.D7 when !_isMarkupStage:
                BtnModeVideo_Click(this, new RoutedEventArgs());
                e.Handled = true;
                break;
        }
    }

    private static bool TryGetArrowDelta(Key key, out int dx, out int dy)
    {
        dx = 0;
        dy = 0;
        switch (key)
        {
            case Key.Left: dx = -1; return true;
            case Key.Right: dx = 1; return true;
            case Key.Up: dy = -1; return true;
            case Key.Down: dy = 1; return true;
            default: return false;
        }
    }

    private void ToolbarHost_BlockMouse(object sender, RoutedEventArgs e)
    {
        LoupeCard.Visibility = Visibility.Collapsed;
        e.Handled = true;
    }

    private void ApplyLoupeCardVisibilityLayout()
    {
        LoupeZoomSection.Visibility = _loupeZoomActive ? Visibility.Visible : Visibility.Collapsed;
        LoupeCrosshairOverlay.Visibility = _settings.LoupeShowCrosshair ? Visibility.Visible : Visibility.Collapsed;
        LoupeHexSection.Visibility = _hexPickerActive ? Visibility.Visible : Visibility.Collapsed;
        LoupeHexSection.Margin = _loupeZoomActive ? new Thickness(2, 6, 2, 0) : new Thickness(4, 2, 4, 2);

        bool showCoords = _settings.LoupeShowCoordinates;
        LoupeCoordsText.Visibility = (_hexPickerActive && showCoords) ? Visibility.Visible : Visibility.Collapsed;
        LoupeStandaloneCoordsText.Visibility = (!_hexPickerActive && _loupeZoomActive && showCoords)
            ? Visibility.Visible
            : Visibility.Collapsed;
        LoupeHintText.Visibility = _settings.LoupeShowHint ? Visibility.Visible : Visibility.Collapsed;

        UpdateLoupeToolbarButtonVisual();
    }

    private void UpdateLoupeToolbarButtonVisual()
    {
        string iconKey = ResolveLoupeToolbarIconKey(_loupeZoomActive, _hexPickerActive);
        if (TryFindResource(iconKey) is Geometry geo)
            BtnToggleLoupeIcon.Data = geo;

        bool bothActive = _loupeZoomActive && _hexPickerActive;
        BtnToggleLoupeBothBadge.Visibility = bothActive ? Visibility.Visible : Visibility.Collapsed;
        BtnToggleLoupeBothBadge.Opacity = _loupeEnabled ? 1.0 : 0.45;

        BtnToggleLoupe.ToolTip = (_loupeZoomActive, _hexPickerActive) switch
        {
            (true, false) => _loc["OverlayLoupeOnlyToggle"],
            (false, true) => _loc["OverlayHexOnlyToggle"],
            _ => _loc["OverlayLoupeToggle"]
        };
    }

    private string GetActiveLoupeHintText()
    {
        if (_loupeZoomActive && _hexPickerActive) return _loc["OverlayLoupeHint"];
        if (_loupeZoomActive) return _loc["OverlayLoupeOnlyHint"];
        return _loc["OverlayHexOnlyHint"];
    }

    private void UpdateLoupeAtCursor()
    {
        bool shouldShow = ShouldDisplayLoupeCard(
            _loupeEnabled,
            _loupeZoomActive,
            _hexPickerActive,
            _loupeTrigger,
            _isDraggingSelection || _isDraggingRuler,
            _loupeManualOverride);

        if (!shouldShow || _isMarkupStage || LoupeModePopup.IsOpen || ActualWidth <= 0 || ActualHeight <= 0)
        {
            if (LoupeCard.Visibility == Visibility.Visible)
                LoupeCard.Visibility = Visibility.Collapsed;
            return;
        }

        var phys = GetPhysicalCursorPosition();
        int bx = Math.Clamp((int)Math.Round(phys.X) - _snapshot.VirtualLeft, 0, Math.Max(0, _snapshot.VirtualWidth - 1));
        int by = Math.Clamp((int)Math.Round(phys.Y) - _snapshot.VirtualTop, 0, Math.Max(0, _snapshot.VirtualHeight - 1));

        byte r, g, b;
        if (_loupeZoomActive)
        {
            int grid = _loupeGridSize;
            int half = grid / 2;

            Array.Clear(_loupeBuffer, 0, _loupeBuffer.Length);
            int srcLeft = Math.Max(0, bx - half);
            int srcTop = Math.Max(0, by - half);
            int srcRight = Math.Min(_snapshot.VirtualWidth, bx + half + 1);
            int srcBottom = Math.Min(_snapshot.VirtualHeight, by + half + 1);
            int copyW = srcRight - srcLeft;
            int copyH = srcBottom - srcTop;

            if (copyW > 0 && copyH > 0)
            {
                int srcStride = copyW * 4;
                int needed = srcStride * copyH;
                if (_loupeTempBuffer.Length < needed)
                    _loupeTempBuffer = new byte[needed];
                _snapshot.FullScreenBitmap.CopyPixels(new Int32Rect(srcLeft, srcTop, copyW, copyH), _loupeTempBuffer, srcStride, 0);

                int dstOffX = srcLeft - (bx - half);
                int dstOffY = srcTop - (by - half);
                for (int row = 0; row < copyH; row++)
                {
                    Buffer.BlockCopy(_loupeTempBuffer, row * srcStride, _loupeBuffer, ((dstOffY + row) * grid + dstOffX) * 4, srcStride);
                }
            }

            _loupeBitmap.WritePixels(new Int32Rect(0, 0, grid, grid), _loupeBuffer, grid * 4, 0);

            int centerIdx = (half * grid + half) * 4;
            b = _loupeBuffer[centerIdx];
            g = _loupeBuffer[centerIdx + 1];
            r = _loupeBuffer[centerIdx + 2];
        }
        else
        {
            // HEX-only mode: read just 1 single pixel (0 allocation overhead!)
            byte[] px = new byte[4];
            _snapshot.FullScreenBitmap.CopyPixels(new Int32Rect(bx, by, 1, 1), px, 4, 0);
            b = px[0];
            g = px[1];
            r = px[2];
        }

        if (_hexPickerActive)
        {
            var centerColor = MediaColor.FromRgb(r, g, b);
            _currentHexColor = ColorFormatService.FormatColor(r, g, b, _settings.ColorCopyFormat);
            LoupeColorSwatch.Background = new SolidColorBrush(centerColor);
            LoupeHexText.Text = _currentHexColor;
        }

        string coordsLabel = $"X: {bx}  Y: {by}";
        LoupeCoordsText.Text = coordsLabel;
        LoupeStandaloneCoordsText.Text = coordsLabel;

        if (Environment.TickCount64 < _hexCopiedToastUntilTick)
        {
            LoupeHintText.Visibility = Visibility.Visible;
            LoupeHintText.Text = _loupeCustomToastText ?? $"✓ {_loc["OverlayHexCopied"]}";
            LoupeHintText.Foreground = new SolidColorBrush(MediaColor.FromRgb(0x6C, 0xCB, 0x5F));
        }
        else
        {
            LoupeHintText.Visibility = _settings.LoupeShowHint ? Visibility.Visible : Visibility.Collapsed;
            LoupeHintText.Text = GetActiveLoupeHintText();
            LoupeHintText.Foreground = new SolidColorBrush(MediaColor.FromRgb(0x60, 0xCD, 0xFF));
        }

        LoupeCard.Measure(new System.Windows.Size(double.PositiveInfinity, double.PositiveInfinity));
        double cardW = Math.Max(148, LoupeCard.DesiredSize.Width);
        double cardH = Math.Max(56, LoupeCard.DesiredSize.Height);

        var canvasPt = PhysicalToCanvas(phys.X, phys.Y);

        // Clamp loupe inside the monitor under cursor so mixed-height/mixed-DPI multi-monitor layouts never clip it
        var curPt = new NativeMethods.POINT { X = (int)Math.Round(phys.X), Y = (int)Math.Round(phys.Y) };
        var monHandle = NativeMethods.MonitorFromPoint(curPt, NativeMethods.MONITOR_DEFAULTTONEAREST);
        var monInfo = new NativeMethods.MONITORINFO { cbSize = System.Runtime.InteropServices.Marshal.SizeOf<NativeMethods.MONITORINFO>() };
        WpfRect clampBounds = NativeMethods.GetMonitorInfo(monHandle, ref monInfo)
            ? PhysicalRectToCanvas(monInfo.rcMonitor.Left, monInfo.rcMonitor.Top, monInfo.rcMonitor.Right, monInfo.rcMonitor.Bottom)
            : new WpfRect(0, 0, ActualWidth, ActualHeight);

        double lx = canvasPt.X + 22;
        double ly = canvasPt.Y + 22;
        if (lx + cardW > clampBounds.Right - 10) lx = canvasPt.X - cardW - 22;
        if (ly + cardH > clampBounds.Bottom - 10) ly = canvasPt.Y - cardH - 22;

        double minX = clampBounds.Left + 8;
        double maxX = Math.Max(minX, clampBounds.Right - cardW - 8);
        double minY = clampBounds.Top + 8;
        double maxY = Math.Max(minY, clampBounds.Bottom - cardH - 8);

        Canvas.SetLeft(LoupeCard, Math.Round(Math.Clamp(lx, minX, maxX)));
        Canvas.SetTop(LoupeCard, Math.Round(Math.Clamp(ly, minY, maxY)));
        LoupeCard.Visibility = Visibility.Visible;
    }

    private void CopyCurrentHexToClipboard()
    {
        try
        {
            System.Windows.Clipboard.SetText(_currentHexColor);
            _loupeCustomToastText = $"✓ {_loc["OverlayHexCopied"]}";
            _hexCopiedToastUntilTick = Environment.TickCount64 + 1300;
            UpdateLoupeAtCursor();
        }
        catch { }
    }

    private void BtnToggleLoupe_Click(object sender, RoutedEventArgs e)
    {
        // Toggles overlay helper for this capture session only — never silently overwrites Settings!
        _loupeEnabled = BtnToggleLoupe.IsChecked == true;
        _loupeManualOverride = _loupeEnabled;
        if (_loupeEnabled && !_loupeZoomActive && !_hexPickerActive)
        {
            _loupeZoomActive = true;
            _hexPickerActive = true;
            ApplyLoupeCardVisibilityLayout();
        }
        if (!_loupeEnabled)
            LoupeCard.Visibility = Visibility.Collapsed;
        else
            UpdateLoupeAtCursor();
        UpdateLoupeToolbarButtonVisual();
    }

    private void BtnToggleLoupe_RightClick(object sender, MouseButtonEventArgs e)
    {
        LoupeCard.Visibility = Visibility.Collapsed;
        LoupeModePopup.IsOpen = !LoupeModePopup.IsOpen;
        e.Handled = true;
    }

    private void BtnLoupeModeOption_Click(object sender, RoutedEventArgs e)
    {
        LoupeModePopup.IsOpen = false;
        if (sender is not WpfButton btn || btn.Tag is not string tag) return;

        switch (tag)
        {
            case "LoupeOnly":
                _loupeZoomActive = true;
                _hexPickerActive = false;
                break;
            case "HexOnly":
                _loupeZoomActive = false;
                _hexPickerActive = true;
                break;
            default:
                _loupeZoomActive = true;
                _hexPickerActive = true;
                break;
        }

        _loupeEnabled = true;
        _loupeManualOverride = true;
        if (_settings.RememberCaptureMode)
        {
            _settings.ShowMagnifierLoupe = _loupeZoomActive;
            _settings.ShowHexColorPicker = _hexPickerActive;
        }
        BtnToggleLoupe.IsChecked = true;
        ApplyLoupeCardVisibilityLayout();
        UpdateLoupeAtCursor();
    }

    private void BtnModeRect_Click(object sender, RoutedEventArgs e) { _videoSelectMode = false; SetMode(CaptureMode.Rectangle, false); }
    private void BtnModeWindow_Click(object sender, RoutedEventArgs e) { _videoSelectMode = false; SetMode(CaptureMode.Window, false); }
    private void BtnModeFullscreen_Click(object sender, RoutedEventArgs e) { _videoSelectMode = false; SetMode(CaptureMode.Fullscreen, true); }
    private void BtnModeFreeform_Click(object sender, RoutedEventArgs e) { _videoSelectMode = false; SetMode(CaptureMode.Freeform, false); }
    private void BtnModeRuler_Click(object sender, RoutedEventArgs e) { _videoSelectMode = false; SetMode(CaptureMode.Ruler, false); }
    private void BtnModeScrolling_Click(object sender, RoutedEventArgs e) { _videoSelectMode = false; SetMode(CaptureMode.Scrolling, false); }

    private void BtnModeVideo_Click(object sender, RoutedEventArgs e)
    {
        if (!VideoAddonService.IsInstalled())
        {
            Outcome = CaptureOverlayOutcome.InstallVideoAddon;
            DialogResult = true;
            Close();
            return;
        }
        _videoSelectMode = true;
        _quickMarkupEnabled = false;
        BtnToggleQuickMarkup.IsChecked = false;
        SetMode(CaptureMode.Rectangle, false, notifyChange: false);
    }

    private void BtnToggleQuickMarkup_Click(object sender, RoutedEventArgs e)
    {
        _quickMarkupEnabled = BtnToggleQuickMarkup.IsChecked == true;
        ModeOrQuickMarkupChanged?.Invoke(_activeMode, _quickMarkupEnabled);
        if (!_quickMarkupEnabled && _isMarkupStage)
        {
            CompleteQuickMarkup(CaptureOverlayOutcome.QuickCopy);
        }
    }

    private void BtnCloseOverlay_Click(object sender, RoutedEventArgs e) => CancelCapture();

    // Quick Markup Toolbar Handlers
    private void QToolPen_Click(object sender, RoutedEventArgs e) => ToggleQuickTool(QuickDrawTool.Pen);
    private void QToolLine_Click(object sender, RoutedEventArgs e) => ToggleQuickTool(QuickDrawTool.Line);
    private void QToolArrow_Click(object sender, RoutedEventArgs e) => ToggleQuickTool(QuickDrawTool.Arrow);
    private void QToolRect_Click(object sender, RoutedEventArgs e) => ToggleQuickTool(QuickDrawTool.Rectangle);
    private void QToolEllipse_Click(object sender, RoutedEventArgs e) => ToggleQuickTool(QuickDrawTool.Ellipse);
    private void QToolHighlighter_Click(object sender, RoutedEventArgs e) => ToggleQuickTool(QuickDrawTool.Highlighter);
    private void QToolText_Click(object sender, RoutedEventArgs e) => ToggleQuickTool(QuickDrawTool.Text);
    private void QToolBlur_Click(object sender, RoutedEventArgs e) => ToggleQuickTool(QuickDrawTool.Blur);
    private void QToolSpotlight_Click(object sender, RoutedEventArgs e) => ToggleQuickTool(QuickDrawTool.Spotlight);
    private void QToolStep_Click(object sender, RoutedEventArgs e) => ToggleQuickTool(QuickDrawTool.StepMarker);

    private void QBtnColor_Click(object sender, RoutedEventArgs e)
    {
        QuickColorPanel.Visibility = QuickColorPanel.Visibility == Visibility.Visible
            ? Visibility.Collapsed
            : Visibility.Visible;
        PositionQuickMarkupBars();
    }

    private void QSize_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement fe && double.TryParse(fe.Tag?.ToString(), out double sz))
        {
            _quickThickness = sz;
            _settings.QuickMarkupThickness = sz;
            QSizeS.IsChecked = sz <= 3.5;
            QSizeM.IsChecked = sz > 3.5 && sz < 7;
            QSizeL.IsChecked = sz >= 7;
        }
    }

    private async void QBtnAutoRedact_Click(object sender, RoutedEventArgs e)
    {
        if (!_isMarkupStage || _isRunningAutoRedact) return;
        _isRunningAutoRedact = true;
        QBtnAutoRedact.IsEnabled = false;
        HintText.Text = _loc["AutoRedactScanning"];
        HintPill.Visibility = Visibility.Visible;
        try
        {
            var crop = GetSelectionCropBase();
            var scan = await PersonalDataRedactionService.ScanAsync(crop);
            if (!scan.Success || scan.Regions.Count == 0)
            {
                HintText.Text = _loc["AutoRedactNoneFound"];
            }
            else
            {
                foreach (var hit in scan.Regions)
                {
                    _inlineAnnotations.Add(new RedactionAnnotation
                    {
                        Kind = _settings.LastRedactionKind,
                        Start = hit.Bounds.TopLeft,
                        End = hit.Bounds.BottomRight,
                        Strength = _settings.RedactionStrength
                    });
                }
                QBtnUndo.IsEnabled = _inlineAnnotations.Count > 0;
                _inlineCanvas.InvalidateVisual();
                HintText.Text = string.Format(_loc["AutoRedactFoundReminder"], scan.Regions.Count);
            }
        }
        finally
        {
            _isRunningAutoRedact = false;
            QBtnAutoRedact.IsEnabled = true;
        }
    }

    private void QBtnUndo_Click(object sender, RoutedEventArgs e) => UndoInlineAnnotation();
    private void QBtnCopy_Click(object sender, RoutedEventArgs e) => CompleteQuickMarkup(CaptureOverlayOutcome.QuickCopy);
    private void QBtnSave_Click(object sender, RoutedEventArgs e) => CompleteQuickMarkup(CaptureOverlayOutcome.QuickSaveAs);
    private void QBtnOcr_Click(object sender, RoutedEventArgs e) => CompleteQuickMarkup(CaptureOverlayOutcome.QuickOcr);
    private void QBtnQr_Click(object sender, RoutedEventArgs e) => CompleteQuickMarkup(CaptureOverlayOutcome.QuickQr);
    private void QBtnPin_Click(object sender, RoutedEventArgs e) => CompleteQuickMarkup(CaptureOverlayOutcome.QuickPin);
    private void QBtnOpenEditor_Click(object sender, RoutedEventArgs e) => CompleteQuickMarkup(CaptureOverlayOutcome.QuickOpenEditor);

    private void CancelCapture()
    {
        CancelQuickTextEdit();
        if (_isDraggingSelection || _isDraggingRuler || RootGrid.IsMouseCaptured)
        {
            _isDraggingSelection = false;
            _isDraggingRuler = false;
            RootGrid.ReleaseMouseCapture();
        }
        CapturedImage = null;
        Outcome = CaptureOverlayOutcome.Cancelled;
        DialogResult = false;
        Close();
    }

    private sealed class InlineMarkupCanvas : FrameworkElement
    {
        private readonly CaptureOverlayWindow _owner;

        public InlineMarkupCanvas(CaptureOverlayWindow owner)
        {
            _owner = owner;
            IsHitTestVisible = false;
        }

        protected override void OnRender(DrawingContext dc)
        {
            base.OnRender(dc);
            if (_owner.ActualWidth <= 0 || _owner.ActualHeight <= 0)
                return;

            // Render Pixel Ruler mode
            if (_owner._activeMode == CaptureMode.Ruler)
            {
                RenderRulerOverlay(dc);
                return;
            }

            if (!_owner._isMarkupStage) return;

            var cRect = _owner.GetSelectionCanvasRect();
            if (cRect.Width <= 1 || cRect.Height <= 1) return;

            double scaleX = cRect.Width / Math.Max(1, _owner._selectionPhysical.Width);
            double scaleY = cRect.Height / Math.Max(1, _owner._selectionPhysical.Height);

            bool hasRedactions = _owner._inlineAnnotations.Any(a => a is RedactionAnnotation);
            BitmapSource? cropBase = hasRedactions ? _owner.GetSelectionCropBase() : null;

            dc.PushClip(new RectangleGeometry(cRect));
            dc.PushTransform(new TranslateTransform(cRect.X, cRect.Y));
            dc.PushTransform(new ScaleTransform(scaleX, scaleY));
            AnnotationRenderer.RenderAll(dc, _owner._inlineAnnotations, cropBase);
            dc.Pop();
            dc.Pop();
            dc.Pop();

            var handlePen = new MediaPen(new SolidColorBrush(MediaColor.FromRgb(0x2F, 0x4B, 0xE0)), 1.8);
            foreach (var (_, pt) in GetCanvasSelectionHandles(cRect))
            {
                dc.DrawEllipse(WpfBrushes.White, handlePen, pt, 4.8, 4.8);
            }
        }

        private void RenderRulerOverlay(DrawingContext dc)
        {
            // Full-screen subtle engineering crosshair guides at cursor
            if (_owner._hasRulerHover)
            {
                var cur = _owner.PhysicalToCanvas(_owner._rulerHoverPhys.X, _owner._rulerHoverPhys.Y);
                var guidePen = new MediaPen(new SolidColorBrush(MediaColor.FromArgb(0x66, 0xFF, 0xC8, 0x3D)), 1.0)
                {
                    DashStyle = new DashStyle([4, 4], 0)
                };
                dc.DrawLine(guidePen, new WpfPoint(cur.X, 0), new WpfPoint(cur.X, _owner.ActualHeight));
                dc.DrawLine(guidePen, new WpfPoint(0, cur.Y), new WpfPoint(_owner.ActualWidth, cur.Y));
            }

            foreach (var m in _owner._rulerMeasurements)
                DrawRulerMeasurement(dc, m.StartPhysical, m.EndPhysical, isActive: false);

            if (_owner._isDraggingRuler)
                DrawRulerMeasurement(dc, _owner._rulerStartPhys, _owner._rulerCurrentPhys, isActive: true);
        }

        private void DrawRulerMeasurement(DrawingContext dc, WpfPoint startPhys, WpfPoint endPhys, bool isActive)
        {
            var p1 = _owner.PhysicalToCanvas(startPhys.X, startPhys.Y);
            var p2 = _owner.PhysicalToCanvas(endPhys.X, endPhys.Y);

            int dx = (int)Math.Round(Math.Abs(endPhys.X - startPhys.X));
            int dy = (int)Math.Round(Math.Abs(endPhys.Y - startPhys.Y));
            double diag = Math.Sqrt(dx * dx + dy * dy);
            if (diag < 2) return;

            var accent = isActive ? MediaColor.FromRgb(0xFF, 0xC8, 0x3D) : MediaColor.FromRgb(0x60, 0xCD, 0xFF);
            var mainPen = new MediaPen(new SolidColorBrush(accent), 2.0) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
            var darkHalo = new MediaPen(new SolidColorBrush(MediaColor.FromArgb(0xB0, 0x00, 0x00, 0x00)), 4.0);

            // If diagonal (both dx and dy > 6), draw subtle W/H right-triangle legs
            if (dx > 6 && dy > 6)
            {
                var corner = new WpfPoint(p2.X, p1.Y);
                var legPen = new MediaPen(new SolidColorBrush(MediaColor.FromArgb(0x88, 0xFF, 0xFF, 0xFF)), 1.2)
                {
                    DashStyle = new DashStyle([3, 3], 0)
                };
                dc.DrawLine(legPen, p1, corner);
                dc.DrawLine(legPen, corner, p2);
            }

            dc.DrawLine(darkHalo, p1, p2);
            dc.DrawLine(mainPen, p1, p2);

            // Perpendicular end ticks
            double angle = Math.Atan2(p2.Y - p1.Y, p2.X - p1.X);
            double perpX = -Math.Sin(angle) * 6.5;
            double perpY = Math.Cos(angle) * 6.5;
            dc.DrawLine(mainPen, new WpfPoint(p1.X - perpX, p1.Y - perpY), new WpfPoint(p1.X + perpX, p1.Y + perpY));
            dc.DrawLine(mainPen, new WpfPoint(p2.X - perpX, p2.Y - perpY), new WpfPoint(p2.X + perpX, p2.Y + perpY));

            dc.DrawEllipse(new SolidColorBrush(accent), new MediaPen(WpfBrushes.Black, 1.2), p1, 3.5, 3.5);
            dc.DrawEllipse(new SolidColorBrush(accent), new MediaPen(WpfBrushes.Black, 1.2), p2, 3.5, 3.5);

            // Label pill
            string label = dx == 0 ? $"{dy} px"
                : dy == 0 ? $"{dx} px"
                : $"{dx} × {dy} px  (L: {diag:0.#})";

            var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
            var ft = new FormattedText(
                label,
                CultureInfo.CurrentUICulture,
                System.Windows.FlowDirection.LeftToRight,
                new Typeface(new System.Windows.Media.FontFamily("Consolas"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal),
                12.0,
                WpfBrushes.White,
                dpi);

            double midX = (p1.X + p2.X) * 0.5;
            double midY = (p1.Y + p2.Y) * 0.5 - ft.Height - 10;
            if (midY < 10) midY = (p1.Y + p2.Y) * 0.5 + 10;

            double boxW = ft.Width + 16;
            double boxH = ft.Height + 8;
            double boxX = Math.Clamp(midX - boxW * 0.5, 8, Math.Max(8, _owner.ActualWidth - boxW - 8));
            double boxY = Math.Clamp(midY, 8, Math.Max(8, _owner.ActualHeight - boxH - 8));

            var pillRect = new WpfRect(Math.Round(boxX), Math.Round(boxY), Math.Round(boxW), Math.Round(boxH));
            dc.DrawRoundedRectangle(
                new SolidColorBrush(MediaColor.FromArgb(0xEE, 0x16, 0x1A, 0x24)),
                new MediaPen(new SolidColorBrush(accent), 1.3),
                pillRect, 6, 6);
            dc.DrawText(ft, new WpfPoint(pillRect.X + 8, pillRect.Y + 4));
        }
    }
}
