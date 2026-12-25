using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using SnipTen.Controls;
using SnipTen.Models;
using SnipTen.Services;
using CaptureMode = SnipTen.Models.CaptureMode;
using MediaColor = System.Windows.Media.Color;
using MediaColorConverter = System.Windows.Media.ColorConverter;
using WpfBrushes = System.Windows.Media.Brushes;
using WpfButton = System.Windows.Controls.Button;
using WpfDataFormats = System.Windows.DataFormats;
using WpfDragDropEffects = System.Windows.DragDropEffects;
using WpfDragEventArgs = System.Windows.DragEventArgs;
using WpfKeyEventArgs = System.Windows.Input.KeyEventArgs;
using WpfMouseButtonEventArgs = System.Windows.Input.MouseButtonEventArgs;
using WpfMouseEventArgs = System.Windows.Input.MouseEventArgs;
using WpfPoint = System.Windows.Point;
using WpfToggleButton = System.Windows.Controls.Primitives.ToggleButton;

namespace SnipTen.Views;

public partial class MainWindow : Window
{
    private static readonly string[] PenPaletteHex =
    [
        "#FF111111", "#FFFFFFFF", "#FFEF4444", "#FFF97316",
        "#FFFACC15", "#FF22C55E", "#FF06B6D4", "#FF3B82F6",
        "#FF6366F1", "#FFA855F7", "#FFEC4899", "#FF9CA3AF"
    ];

    private static readonly string[] HighlighterPaletteHex =
    [
        "#FFFFEB3B", "#FF76FF03", "#FF18FFFF",
        "#FFFF4081", "#FFFF9100", "#FFB388FF"
    ];

    private static readonly string[] ShapeOutlineHex =
    [
        "#FFEF4444", "#FFF97316", "#FFFACC15", "#FF22C55E", "#FF06B6D4",
        "#FF3B82F6", "#FFA855F7", "#FFEC4899", "#FFFFFFFF", "#FF111111"
    ];

    private static readonly string[] ShapeFillHex =
    [
        "#00000000", "#55EF4444", "#55F97316", "#55FACC15", "#5522C55E",
        "#553B82F6", "#55A855F7", "#AAFFFFFF", "#AA111111", "#FFFFEB3B"
    ];

    private readonly SettingsService _settingsService;
    private readonly LocalizationService _loc;
    private readonly ThemeService _theme;
    private readonly DispatcherTimer _feedbackTimer;
    private readonly DispatcherTimer _autoSaveSyncTimer;

    private double _zoom = 1.0;
    private double _targetZoom = 1.0;
    private bool _isZoomAnimating;
    private readonly Stopwatch _zoomClock = new();
    private double _lastZoomFrameTime;

    private string? _lastSavedFilePath;
    private readonly List<string> _autoSavedFilePaths = [];
    private bool _autoSaveDirty;
    private bool _hasExpandedForEditor;
    private bool _isSpaceHeld;
    private bool _isPanning;
    private MouseButton _panButton;
    private WpfPoint _panStartPoint;
    private double _panStartHOffset;
    private double _panStartVOffset;
    private long _lastPopupClosedTick;
    private Popup? _lastClosedPopup;
    private WpfPoint _pendingTextPos;
    private TextAnnotation? _editingTextAnnotation;
    private bool _committingInlineText;
    private WpfPoint _dragOutStartPt;
    private bool _dragOutArmed;
    private bool _isAutoRedactingPii;
    private bool _updatingResizeInputs;

    public bool AllowTrueClose { get; set; }

    public event Action<CaptureMode, int, bool>? NewCaptureRequested;
    public event Action? VideoRecordRequested;
    public event Action? RepeatLastRegionRequested;
    public event Action<BitmapSource>? PinFloatingImageRequested;
    public event Action<BitmapSource>? OcrImageRequested;
    public event Action<BitmapSource>? QrScanImageRequested;
    public event Action<BitmapSource, Action<BitmapSource>>? BeautifyExportRequested;
    public event Action<BitmapSource, string?>? CompressImageRequested;
    public event Action? HistoryRequested;
    public event Action? OpenSettingsRequested;
    public event Action? OpenScreenshotsFolderRequested;

    public MainWindow(SettingsService settingsService, LocalizationService loc, ThemeService theme)
    {
        InitializeComponent();
        _settingsService = settingsService;
        _loc = loc;
        _theme = theme;

        var appIcon = TrayIconService.GetCachedWpfAppIcon(64);
        Icon = appIcon;
        TitleIconImage.Source = appIcon;
        EmptyHeroIcon.Source = appIcon;

        _feedbackTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1800) };
        _feedbackTimer.Tick += (_, _) =>
        {
            _feedbackTimer.Stop();
            HideFeedbackAnimated();
        };

        _autoSaveSyncTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(260) };
        _autoSaveSyncTimer.Tick += (_, _) =>
        {
            _autoSaveSyncTimer.Stop();
            FlushAutoSaveSyncNow();
        };

        SourceInitialized += (_, _) => ThemeService.ApplyWindowDarkFrame(this, _theme.IsDarkActive);
        _loc.LanguageChanged += OnLanguageChanged;

        EditorCanvas.HistoryChanged += UpdateHistoryButtons;
        EditorCanvas.DocumentModified += OnDocumentModified;
        EditorCanvas.CropModeChanged += OnCropModeChanged;
        EditorCanvas.ImageDimensionsChanged += UpdateDimensionsStatus;
        EditorCanvas.TextPlacementRequested += OnTextPlacementRequested;
        EditorCanvas.StepCounterChanged += UpdateStepCounterText;

        BuildColorSwatches();
        ApplySettingsToToolbars();
        UpdateCaptureModeDisplay();
        UpdateDelayDisplay();
        RestoreWindowLocationIfRemembered();
    }

    private void RestoreWindowLocationIfRemembered()
    {
        var s = _settingsService.Current;
        if (!s.RememberWindowBounds) return;
        if (s.WindowLeft.HasValue && s.WindowTop.HasValue)
        {
            double l = s.WindowLeft.Value;
            double t = s.WindowTop.Value;
            double vLeft = SystemParameters.VirtualScreenLeft;
            double vTop = SystemParameters.VirtualScreenTop;
            double vRight = vLeft + SystemParameters.VirtualScreenWidth;
            double vBottom = vTop + SystemParameters.VirtualScreenHeight;
            if (l >= vLeft - 100 && l < vRight - 120 && t >= vTop - 40 && t < vBottom - 80)
            {
                WindowStartupLocation = WindowStartupLocation.Manual;
                Left = l;
                Top = t;
            }
        }
    }

    private void SaveCurrentWindowBounds()
    {
        var s = _settingsService.Current;
        if (!s.RememberWindowBounds) return;

        if (WindowState == WindowState.Normal)
        {
            s.WindowLeft = Left;
            s.WindowTop = Top;
            if (_hasExpandedForEditor)
            {
                s.EditorWidth = ActualWidth;
                s.EditorHeight = ActualHeight;
            }
            s.EditorMaximized = false;
        }
        else if (WindowState == WindowState.Maximized && _hasExpandedForEditor)
        {
            s.EditorMaximized = true;
        }
        _settingsService.Save();
    }

    public void ResetLayoutAndZoom()
    {
        _settingsService.Current.ResetWindowBoundsToDefault();
        _settingsService.Save();

        WindowState = WindowState.Normal;
        var work = SystemParameters.WorkArea;
        if (EditorCanvas.HasImage)
        {
            Width = Math.Min(1080, work.Width - 60);
            Height = Math.Min(720, work.Height - 60);
            Left = work.Left + (work.Width - Width) * 0.5;
            Top = work.Top + (work.Height - Height) * 0.5;
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, FitImageToViewport);
        }
        else
        {
            Width = 680;
            Height = 380;
            Left = work.Left + (work.Width - Width) * 0.5;
            Top = work.Top + (work.Height - Height) * 0.5;
        }
        UpdateResponsiveToolbarLayout();
    }

    public void ReloadAllFromSettings()
    {
        ApplySettingsToToolbars();
        RefreshAfterSettingsChange();
    }

    public void LoadCaptureResult(CaptureResult result)
    {
        FlushAutoSaveSyncNow();
        CancelInlineTextEdit();
        _autoSavedFilePaths.Clear();
        if (result.AutoSavedPaths.Count > 0)
            _autoSavedFilePaths.AddRange(result.AutoSavedPaths);
        _autoSaveDirty = false;
        _lastSavedFilePath = result.AutoSavedPath;
        EditorCanvas.LoadImage(result.Image, result.InitialAnnotations);
        SwitchToEditorLayout();

        UpdateDimensionsStatus();
        UpdateSavedFileChip();

        var rememberedTool = _settingsService.Current.RememberEditorTools
            ? _settingsService.Current.LastEditorTool
            : EditorTool.Pen;
        if (rememberedTool == EditorTool.Crop) rememberedTool = EditorTool.Pen;
        SelectTool(rememberedTool, openFlyoutIfActive: false);

        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, FitImageToViewport);

        if (result.CopiedToClipboard)
            ShowFeedback(_loc["StatusCopied"]);
    }

    public void LoadImageFromFile(string filePath)
    {
        try
        {
            FlushAutoSaveSyncNow();
            CancelInlineTextEdit();
            _autoSavedFilePaths.Clear();
            _autoSaveDirty = false;
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.UriSource = new Uri(filePath, UriKind.Absolute);
            bmp.EndInit();
            bmp.Freeze();

            _lastSavedFilePath = filePath;
            EditorCanvas.LoadImage(bmp);
            SwitchToEditorLayout();
            UpdateDimensionsStatus();
            UpdateSavedFileChip();

            var rememberedTool = _settingsService.Current.RememberEditorTools
                ? _settingsService.Current.LastEditorTool
                : EditorTool.Pen;
            if (rememberedTool == EditorTool.Crop) rememberedTool = EditorTool.Pen;
            SelectTool(rememberedTool, openFlyoutIfActive: false);

            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, FitImageToViewport);
        }
        catch (Exception ex)
        {
            System.Windows.MessageBox.Show(this, ex.Message, _loc["AppTitle"], MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    public void RefreshAfterSettingsChange()
    {
        UpdateCaptureModeDisplay();
        UpdateDelayDisplay();
        UpdateDimensionsStatus();
        UpdateSavedFileChip();
        if (EditorCanvas.HasImage)
        {
            BtnAutoRedactPii.Visibility = _settingsService.Current.AutoRedactPersonalDataEnabled ? Visibility.Visible : Visibility.Collapsed;
            BtnPopupAutoRedact.Visibility = _settingsService.Current.AutoRedactPersonalDataEnabled ? Visibility.Visible : Visibility.Collapsed;
        }
        ThemeService.ApplyWindowDarkFrame(this, _theme.IsDarkActive);
    }

    private void OnLanguageChanged()
    {
        UpdateCaptureModeDisplay();
        UpdateDelayDisplay();
        UpdateDimensionsStatus();
        UpdateSavedFileChip();
    }

    private void SwitchToEditorLayout()
    {
        EmptyStatePanel.Visibility = Visibility.Collapsed;
        EditorWorkspacePanel.Visibility = Visibility.Visible;
        EditorToolsHost.Visibility = Visibility.Visible;
        StatusBar.Visibility = Visibility.Visible;
        BtnAutoRedactPii.Visibility = _settingsService.Current.AutoRedactPersonalDataEnabled ? Visibility.Visible : Visibility.Collapsed;
        BtnPopupAutoRedact.Visibility = _settingsService.Current.AutoRedactPersonalDataEnabled ? Visibility.Visible : Visibility.Collapsed;
        BtnBeautify.Visibility = Visibility.Visible;
        BtnStitch.Visibility = Visibility.Visible;
        BtnCanvasTransform.Visibility = Visibility.Visible;
        BtnWatermark.Visibility = Visibility.Visible;
        BtnOcr.Visibility = Visibility.Visible;
        BtnQrScan.Visibility = Visibility.Visible;
        BtnPinFloat.Visibility = Visibility.Visible;
        BtnDragOut.Visibility = Visibility.Visible;
        BtnCopy.Visibility = Visibility.Visible;
        BtnCompress.Visibility = Visibility.Visible;
        BtnSave.Visibility = Visibility.Visible;
        BtnQuickSettings.Visibility = Visibility.Collapsed;
        MenuSaveAsItem.IsEnabled = true;
        MenuCompressItem.IsEnabled = true;
        MenuBeautifyItem.IsEnabled = true;
        MenuStitchRightItem.IsEnabled = true;
        MenuWatermarkItem.IsEnabled = true;
        MenuQrScanItem.IsEnabled = true;
        MenuAutoRedactItem.IsEnabled = true;
        MenuPinFloatItem.IsEnabled = true;
        MenuClearCanvasItem.IsEnabled = true;

        if (!_hasExpandedForEditor)
        {
            _hasExpandedForEditor = true;
            var s = _settingsService.Current;
            var work = SystemParameters.WorkArea;
            double targetW = s.RememberWindowBounds ? Math.Min(s.EditorWidth, work.Width - 40) : Math.Min(1080, work.Width - 60);
            double targetH = s.RememberWindowBounds ? Math.Min(s.EditorHeight, work.Height - 40) : Math.Min(720, work.Height - 60);

            Width = Math.Max(780, targetW);
            Height = Math.Max(520, targetH);

            if (s.RememberWindowBounds && s.WindowLeft.HasValue && s.WindowTop.HasValue)
            {
                double vLeft = SystemParameters.VirtualScreenLeft;
                double vTop = SystemParameters.VirtualScreenTop;
                double vRight = vLeft + SystemParameters.VirtualScreenWidth;
                double vBottom = vTop + SystemParameters.VirtualScreenHeight;
                Left = Math.Clamp(s.WindowLeft.Value, vLeft, Math.Max(vLeft, vRight - Width));
                Top = Math.Clamp(s.WindowTop.Value, vTop, Math.Max(vTop, vBottom - Height));
            }
            else
            {
                Left = work.Left + (work.Width - Width) * 0.5;
                Top = work.Top + (work.Height - Height) * 0.5;
            }

            if (s.RememberWindowBounds && s.EditorMaximized)
            {
                WindowState = WindowState.Maximized;
            }
        }

        UpdateResponsiveToolbarLayout();
    }

    private void SwitchToEmptyLayout()
    {
        FlushAutoSaveSyncNow();
        _autoSavedFilePaths.Clear();
        _autoSaveDirty = false;
        EditorCanvas.ClearDocument();
        _lastSavedFilePath = null;
        EmptyStatePanel.Visibility = Visibility.Visible;
        EditorWorkspacePanel.Visibility = Visibility.Collapsed;
        EditorToolsHost.Visibility = Visibility.Collapsed;
        StatusBar.Visibility = Visibility.Collapsed;
        BtnAutoRedactPii.Visibility = Visibility.Collapsed;
        BtnBeautify.Visibility = Visibility.Collapsed;
        BtnStitch.Visibility = Visibility.Collapsed;
        BtnCanvasTransform.Visibility = Visibility.Collapsed;
        BtnWatermark.Visibility = Visibility.Collapsed;
        BtnOcr.Visibility = Visibility.Collapsed;
        BtnQrScan.Visibility = Visibility.Collapsed;
        BtnPinFloat.Visibility = Visibility.Collapsed;
        BtnDragOut.Visibility = Visibility.Collapsed;
        BtnCopy.Visibility = Visibility.Collapsed;
        BtnCompress.Visibility = Visibility.Collapsed;
        BtnSave.Visibility = Visibility.Collapsed;
        BtnQuickSettings.Visibility = Visibility.Visible;
        MenuSaveAsItem.IsEnabled = false;
        MenuCompressItem.IsEnabled = false;
        MenuBeautifyItem.IsEnabled = false;
        MenuStitchRightItem.IsEnabled = false;
        MenuWatermarkItem.IsEnabled = false;
        MenuQrScanItem.IsEnabled = false;
        MenuAutoRedactItem.IsEnabled = false;
        MenuPinFloatItem.IsEnabled = false;
        MenuClearCanvasItem.IsEnabled = false;
        CropActionBar.Visibility = Visibility.Collapsed;

        if (WindowState == WindowState.Normal)
        {
            _hasExpandedForEditor = false;
            Width = 680;
            Height = 380;
        }

        UpdateResponsiveToolbarLayout();
        MemoryOptimizer.TrimMemoryDelayed(300, aggressive: true);
    }

    private void UpdateResponsiveToolbarLayout()
    {
        bool hasImage = EditorCanvas.HasImage;
        double w = ActualWidth > 0 ? ActualWidth : Width;

        if (!hasImage)
        {
            ActiveModeLabel.Visibility = Visibility.Visible;
            ActiveDelayLabel.Visibility = Visibility.Visible;
            Grid.SetRow(EditorToolsHost, 0);
            Grid.SetColumn(EditorToolsHost, 1);
            Grid.SetColumnSpan(EditorToolsHost, 1);
            EditorToolsHost.Margin = new Thickness(8, 0, 8, 0);
            EditorToolsHost.BorderThickness = new Thickness(0);
            EditorToolsHost.Padding = new Thickness(0);
            return;
        }

        if (w < 1180)
        {
            // Wrap editor tools onto a dedicated centered second row so nothing EVER clips
            ActiveModeLabel.Visibility = w < 720 ? Visibility.Collapsed : Visibility.Visible;
            ActiveDelayLabel.Visibility = w < 720 ? Visibility.Collapsed : Visibility.Visible;
            Grid.SetRow(EditorToolsHost, 1);
            Grid.SetColumn(EditorToolsHost, 0);
            Grid.SetColumnSpan(EditorToolsHost, 3);
            EditorToolsHost.HorizontalAlignment = System.Windows.HorizontalAlignment.Stretch;
            EditorToolsHost.Margin = new Thickness(0, 7, 0, 0);
            EditorToolsHost.BorderBrush = TryFindResource("DividerBrush") as System.Windows.Media.Brush;
            EditorToolsHost.BorderThickness = new Thickness(0, 1, 0, 0);
            EditorToolsHost.Padding = new Thickness(0, 6, 0, 0);
        }
        else if (w < 1400)
        {
            // Compact single-row mode: collapse Mode & Delay text labels to sleek icon+chevron buttons
            ActiveModeLabel.Visibility = Visibility.Collapsed;
            ActiveDelayLabel.Visibility = Visibility.Collapsed;
            Grid.SetRow(EditorToolsHost, 0);
            Grid.SetColumn(EditorToolsHost, 1);
            Grid.SetColumnSpan(EditorToolsHost, 1);
            EditorToolsHost.HorizontalAlignment = System.Windows.HorizontalAlignment.Center;
            EditorToolsHost.Margin = new Thickness(6, 0, 6, 0);
            EditorToolsHost.BorderThickness = new Thickness(0);
            EditorToolsHost.Padding = new Thickness(0);
        }
        else
        {
            // Full spacious single-row layout
            ActiveModeLabel.Visibility = Visibility.Visible;
            ActiveDelayLabel.Visibility = Visibility.Visible;
            Grid.SetRow(EditorToolsHost, 0);
            Grid.SetColumn(EditorToolsHost, 1);
            Grid.SetColumnSpan(EditorToolsHost, 1);
            EditorToolsHost.HorizontalAlignment = System.Windows.HorizontalAlignment.Center;
            EditorToolsHost.Margin = new Thickness(10, 0, 10, 0);
            EditorToolsHost.BorderThickness = new Thickness(0);
            EditorToolsHost.Padding = new Thickness(0);
        }
    }

    private void Window_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        UpdateResponsiveToolbarLayout();
    }

    private void ApplySettingsToToolbars()
    {
        var s = _settingsService.Current;

        var penColor = ParseColor(s.PenColor, MediaColor.FromRgb(0xEF, 0x44, 0x44));
        var hiColor = ParseColor(s.HighlighterColor, MediaColor.FromRgb(0xFF, 0xEB, 0x3B));
        var shapeStroke = ParseColor(s.ShapeStrokeColor, MediaColor.FromRgb(0xEF, 0x44, 0x44));
        var shapeFill = ParseColor(s.ShapeFillColor, Colors.Transparent);
        var textColor = ParseColor(s.TextColor, MediaColor.FromRgb(0xEF, 0x44, 0x44));
        var stepColor = ParseColor(s.StepMarkerColor, MediaColor.FromRgb(0xEF, 0x44, 0x44));
        var magColor = ParseColor(s.MagnifierColor, MediaColor.FromRgb(0x60, 0xCD, 0xFF));
        var spotColor = ParseColor(s.SpotlightBorderColor, MediaColor.FromRgb(0x60, 0xCD, 0xFF));

        EditorCanvas.PenColor = penColor;
        EditorCanvas.PenThickness = Math.Clamp(s.PenThickness, 1, 28);
        EditorCanvas.HighlighterColor = hiColor;
        EditorCanvas.HighlighterThickness = Math.Clamp(s.HighlighterThickness, 8, 48);
        EditorCanvas.ActiveShapeKind = s.LastShapeKind;
        EditorCanvas.ShapeStrokeColor = shapeStroke;
        EditorCanvas.ShapeFillColor = shapeFill;
        EditorCanvas.ShapeThickness = Math.Clamp(s.ShapeThickness, 1, 20);

        EditorCanvas.TextColor = textColor;
        EditorCanvas.TextFontSize = Math.Clamp(s.TextFontSize, 12, 72);
        EditorCanvas.TextBold = s.TextBold;
        EditorCanvas.TextBackgroundPill = s.TextBackgroundPill;

        EditorCanvas.ActiveRedactionKind = s.LastRedactionKind;
        EditorCanvas.RedactionStrength = Math.Clamp(s.RedactionStrength, 4, 30);

        EditorCanvas.StepMarkerColor = stepColor;
        EditorCanvas.StepMarkerRadius = Math.Clamp(s.StepMarkerRadius, 11, 28);
        EditorCanvas.MagnifierBorderColor = magColor;
        EditorCanvas.MagnifierZoom = Math.Clamp(s.MagnifierZoom, 1.5, 5.0);
        EditorCanvas.MagnifierRadius = Math.Clamp(s.MagnifierRadius, 44, 150);
        EditorCanvas.SpotlightDimOpacity = Math.Clamp(s.SpotlightDimPercent, 25, 90) / 100.0;
        EditorCanvas.SpotlightBorderColor = spotColor;

        SliderPenSize.Value = EditorCanvas.PenThickness;
        SliderHighlighterSize.Value = EditorCanvas.HighlighterThickness;
        SliderShapeSize.Value = EditorCanvas.ShapeThickness;
        SliderTextSize.Value = EditorCanvas.TextFontSize;
        ToggleTextBold.IsChecked = EditorCanvas.TextBold;
        ToggleTextBg.IsChecked = EditorCanvas.TextBackgroundPill;
        SliderBlurStrength.Value = EditorCanvas.RedactionStrength;
        SliderSpotlightDim.Value = Math.Clamp(s.SpotlightDimPercent, 25, 90);
        SliderStepSize.Value = EditorCanvas.StepMarkerRadius;
        SliderMagnifierSize.Value = EditorCanvas.MagnifierRadius;

        UpdateToolColorPreviews();
        UpdateShapeKindUI();
        UpdateRedactionKindUI();
        UpdateMagnifierZoomUI();
        UpdateStitchOptionsUI();
        UpdateStepCounterText(EditorCanvas.NextStepNumber);
    }

    private void BuildColorSwatches()
    {
        PopulateSwatchPanel(PenSwatchesPanel, PenPaletteHex, hex =>
        {
            var c = ParseColor(hex, Colors.Red);
            EditorCanvas.PenColor = c;
            _settingsService.Current.PenColor = hex;
            _settingsService.Save();
            UpdateToolColorPreviews();
            HighlightSelectedSwatch(PenSwatchesPanel, hex);
        });

        PopulateSwatchPanel(HighlighterSwatchesPanel, HighlighterPaletteHex, hex =>
        {
            var c = ParseColor(hex, Colors.Yellow);
            EditorCanvas.HighlighterColor = c;
            _settingsService.Current.HighlighterColor = hex;
            _settingsService.Save();
            UpdateToolColorPreviews();
            HighlightSelectedSwatch(HighlighterSwatchesPanel, hex);
        });

        PopulateSwatchPanel(ShapeStrokeSwatchesPanel, ShapeOutlineHex, hex =>
        {
            var c = ParseColor(hex, Colors.Red);
            EditorCanvas.ShapeStrokeColor = c;
            _settingsService.Current.ShapeStrokeColor = hex;
            _settingsService.Save();
            UpdateToolColorPreviews();
            HighlightSelectedSwatch(ShapeStrokeSwatchesPanel, hex);
        });

        PopulateSwatchPanel(ShapeFillSwatchesPanel, ShapeFillHex, hex =>
        {
            var c = ParseColor(hex, Colors.Transparent);
            EditorCanvas.ShapeFillColor = c;
            _settingsService.Current.ShapeFillColor = hex;
            _settingsService.Save();
            HighlightSelectedSwatch(ShapeFillSwatchesPanel, hex);
        });

        PopulateSwatchPanel(TextSwatchesPanel, PenPaletteHex, hex =>
        {
            var c = ParseColor(hex, Colors.Red);
            EditorCanvas.TextColor = c;
            _settingsService.Current.TextColor = hex;
            _settingsService.Save();
            UpdateToolColorPreviews();
            HighlightSelectedSwatch(TextSwatchesPanel, hex);
        });

        PopulateSwatchPanel(StepSwatchesPanel, PenPaletteHex, hex =>
        {
            var c = ParseColor(hex, Colors.Red);
            EditorCanvas.StepMarkerColor = c;
            _settingsService.Current.StepMarkerColor = hex;
            _settingsService.Save();
            UpdateToolColorPreviews();
            HighlightSelectedSwatch(StepSwatchesPanel, hex);
        });

        PopulateSwatchPanel(MagnifierSwatchesPanel, ShapeOutlineHex, hex =>
        {
            var c = ParseColor(hex, MediaColor.FromRgb(0x60, 0xCD, 0xFF));
            EditorCanvas.MagnifierBorderColor = c;
            _settingsService.Current.MagnifierColor = hex;
            _settingsService.Save();
            UpdateToolColorPreviews();
            HighlightSelectedSwatch(MagnifierSwatchesPanel, hex);
        });

        PopulateSwatchPanel(SpotlightSwatchesPanel, ShapeOutlineHex, hex =>
        {
            var c = ParseColor(hex, MediaColor.FromRgb(0x60, 0xCD, 0xFF));
            EditorCanvas.SpotlightBorderColor = c;
            _settingsService.Current.SpotlightBorderColor = hex;
            _settingsService.Save();
            UpdateToolColorPreviews();
            HighlightSelectedSwatch(SpotlightSwatchesPanel, hex);
        });
    }

    private void PopulateSwatchPanel(WrapPanel panel, string[] hexColors, Action<string> onSelected)
    {
        panel.Children.Clear();
        foreach (var hex in hexColors)
        {
            var color = ParseColor(hex, Colors.Transparent);
            var btn = new WpfButton
            {
                Width = 28,
                Height = 28,
                Margin = new Thickness(3),
                Tag = hex,
                Cursor = System.Windows.Input.Cursors.Hand,
                Background = WpfBrushes.Transparent,
                BorderThickness = new Thickness(0),
                FocusVisualStyle = null
            };

            var content = new Grid { Width = 24, Height = 24 };
            var ring = new Ellipse
            {
                Width = 24,
                Height = 24,
                StrokeThickness = 2,
                Stroke = WpfBrushes.Transparent,
                Tag = "Ring"
            };

            if (color.A == 0)
            {
                // Transparent "No fill" indicator swatch
                var circle = new Ellipse
                {
                    Width = 18,
                    Height = 18,
                    Fill = WpfBrushes.Transparent,
                    Stroke = new SolidColorBrush(MediaColor.FromRgb(0x90, 0x90, 0x90)),
                    StrokeThickness = 1.3
                };
                var slash = new Line
                {
                    X1 = 6, Y1 = 18, X2 = 18, Y2 = 6,
                    Stroke = new SolidColorBrush(MediaColor.FromRgb(0xEF, 0x44, 0x44)),
                    StrokeThickness = 1.6
                };
                content.Children.Add(circle);
                content.Children.Add(slash);
                btn.ToolTip = _loc["FlyoutNoFill"];
            }
            else
            {
                var dot = new Ellipse
                {
                    Width = 18,
                    Height = 18,
                    Fill = new SolidColorBrush(color),
                    Stroke = new SolidColorBrush(MediaColor.FromArgb(0x55, 0x80, 0x80, 0x80)),
                    StrokeThickness = 1
                };
                content.Children.Add(dot);
            }

            content.Children.Add(ring);
            btn.Content = content;

            var tpl = new ControlTemplate(typeof(WpfButton));
            var presenter = new FrameworkElementFactory(typeof(ContentPresenter));
            presenter.SetValue(HorizontalAlignmentProperty, System.Windows.HorizontalAlignment.Center);
            presenter.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
            tpl.VisualTree = presenter;
            btn.Template = tpl;

            string capturedHex = hex;
            btn.Click += (_, _) => onSelected(capturedHex);
            panel.Children.Add(btn);
        }
    }

    private void HighlightSelectedSwatch(WrapPanel panel, string selectedHex)
    {
        var accent = TryFindResource("AccentBrush") as System.Windows.Media.Brush ?? WpfBrushes.DeepSkyBlue;
        foreach (var child in panel.Children.OfType<WpfButton>())
        {
            if (child.Content is Grid grid)
            {
                var ring = grid.Children.OfType<Ellipse>().FirstOrDefault(e => (string?)e.Tag == "Ring");
                if (ring != null)
                {
                    bool match = string.Equals(child.Tag?.ToString(), selectedHex, StringComparison.OrdinalIgnoreCase);
                    ring.Stroke = match ? accent : WpfBrushes.Transparent;
                }
            }
        }
    }

    private void UpdateToolColorPreviews()
    {
        var penBrush = new SolidColorBrush(EditorCanvas.PenColor);
        PenColorDot.Fill = penBrush;
        PenPreviewLine.Stroke = penBrush;
        PenPreviewLine.StrokeThickness = Math.Min(22, EditorCanvas.PenThickness);
        PenSizeValueText.Text = $"{(int)Math.Round(EditorCanvas.PenThickness)} px";

        var hiBrush = new SolidColorBrush(EditorCanvas.HighlighterColor);
        HighlighterColorDot.Fill = hiBrush;
        HighlighterPreviewLine.Stroke = hiBrush;
        HighlighterPreviewLine.StrokeThickness = Math.Min(30, EditorCanvas.HighlighterThickness);
        HighlighterSizeValueText.Text = $"{(int)Math.Round(EditorCanvas.HighlighterThickness)} px";

        ShapeColorDot.Fill = new SolidColorBrush(EditorCanvas.ShapeStrokeColor);
        ShapeSizeValueText.Text = $"{(int)Math.Round(EditorCanvas.ShapeThickness)} px";

        TextColorDot.Fill = new SolidColorBrush(EditorCanvas.TextColor);
        TextSizeValueText.Text = $"{(int)Math.Round(EditorCanvas.TextFontSize)} px";
        BlurStrengthValueText.Text = $"{EditorCanvas.RedactionStrength}";
        StepColorDot.Fill = new SolidColorBrush(EditorCanvas.StepMarkerColor);
        StepSizeValueText.Text = $"{(int)Math.Round(EditorCanvas.StepMarkerRadius * 2)} px";
        MagnifierColorDot.Fill = new SolidColorBrush(EditorCanvas.MagnifierBorderColor);
        MagnifierSizeValueText.Text = $"{(int)Math.Round(EditorCanvas.MagnifierRadius * 2)} px";
        SpotlightColorDot.Fill = new SolidColorBrush(EditorCanvas.SpotlightBorderColor);
        SpotlightDimValueText.Text = $"{(int)Math.Round(EditorCanvas.SpotlightDimOpacity * 100)}%";

        HighlightSelectedSwatch(PenSwatchesPanel, _settingsService.Current.PenColor);
        HighlightSelectedSwatch(HighlighterSwatchesPanel, _settingsService.Current.HighlighterColor);
        HighlightSelectedSwatch(ShapeStrokeSwatchesPanel, _settingsService.Current.ShapeStrokeColor);
        HighlightSelectedSwatch(ShapeFillSwatchesPanel, _settingsService.Current.ShapeFillColor);
        HighlightSelectedSwatch(TextSwatchesPanel, _settingsService.Current.TextColor);
        HighlightSelectedSwatch(StepSwatchesPanel, _settingsService.Current.StepMarkerColor);
        HighlightSelectedSwatch(MagnifierSwatchesPanel, _settingsService.Current.MagnifierColor);
        HighlightSelectedSwatch(SpotlightSwatchesPanel, _settingsService.Current.SpotlightBorderColor);
    }

    private void UpdateStepCounterText(int nextNum)
    {
        StepNextNumberText.Text = $"#{nextNum}";
    }

    private void UpdateRedactionKindUI()
    {
        BtnRedactPixelate.IsChecked = EditorCanvas.ActiveRedactionKind == RedactionKind.Pixelate;
        BtnRedactBlur.IsChecked = EditorCanvas.ActiveRedactionKind == RedactionKind.Blur;
    }

    private void UpdateMagnifierZoomUI()
    {
        double z = EditorCanvas.MagnifierZoom;
        BtnMagZoom20.IsChecked = Math.Abs(z - 2.0) < 0.2;
        BtnMagZoom25.IsChecked = Math.Abs(z - 2.5) < 0.2;
        BtnMagZoom30.IsChecked = Math.Abs(z - 3.0) < 0.2;
        BtnMagZoom40.IsChecked = z >= 3.5;
    }

    private void UpdateShapeKindUI()
    {
        var kind = EditorCanvas.ActiveShapeKind;
        BtnShapeRect.IsChecked = kind == ShapeKind.Rectangle;
        BtnShapeRounded.IsChecked = kind == ShapeKind.RoundedRectangle;
        BtnShapeEllipse.IsChecked = kind == ShapeKind.Ellipse;
        BtnShapeLine.IsChecked = kind == ShapeKind.Line;
        BtnShapeArrow.IsChecked = kind == ShapeKind.Arrow;

        ShapeFillSection.Visibility = (kind is ShapeKind.Line or ShapeKind.Arrow)
            ? Visibility.Collapsed
            : Visibility.Visible;

        string iconKey = kind switch
        {
            ShapeKind.Rectangle => "IconShapeRect",
            ShapeKind.RoundedRectangle => "IconShapeRoundedRect",
            ShapeKind.Ellipse => "IconShapeEllipse",
            ShapeKind.Line => "IconShapeLine",
            _ => "IconShapeArrow"
        };
        if (TryFindResource(iconKey) is Geometry geo)
            ActiveShapeToolbarIcon.Data = geo;
    }

    private void SelectTool(EditorTool tool, bool openFlyoutIfActive)
    {
        if (InlineTextOverlayCanvas.Visibility == Visibility.Visible)
            CommitInlineTextEdit();

        bool wasAlreadyActive = EditorCanvas.ActiveTool == tool;
        EditorCanvas.ActiveTool = tool;

        if (_settingsService.Current.RememberEditorTools && tool != EditorTool.Crop && _settingsService.Current.LastEditorTool != tool)
        {
            _settingsService.Current.LastEditorTool = tool;
            _settingsService.Save();
        }

        BtnToolSelect.IsChecked = tool == EditorTool.Select;
        BtnToolPen.IsChecked = tool == EditorTool.Pen;
        BtnToolHighlighter.IsChecked = tool == EditorTool.Highlighter;
        BtnToolShapes.IsChecked = tool == EditorTool.Shape;
        BtnToolText.IsChecked = tool == EditorTool.Text;
        BtnToolBlur.IsChecked = tool == EditorTool.Redact;
        BtnToolSpotlight.IsChecked = tool == EditorTool.Spotlight;
        BtnToolStepMarker.IsChecked = tool == EditorTool.StepMarker;
        BtnToolMagnifier.IsChecked = tool == EditorTool.Magnifier;
        BtnToolEraser.IsChecked = tool == EditorTool.Eraser;
        BtnToolCrop.IsChecked = tool == EditorTool.Crop;
        BtnToolRuler.IsChecked = tool == EditorTool.Ruler;

        if (openFlyoutIfActive && wasAlreadyActive)
        {
            Popup? popup = tool switch
            {
                EditorTool.Pen => PopupPen,
                EditorTool.Highlighter => PopupHighlighter,
                EditorTool.Shape => PopupShapes,
                EditorTool.Text => PopupText,
                EditorTool.Redact => PopupBlur,
                EditorTool.Spotlight => PopupSpotlight,
                EditorTool.StepMarker => PopupStepMarker,
                EditorTool.Magnifier => PopupMagnifier,
                EditorTool.Eraser => PopupEraser,
                _ => null
            };
            if (popup != null)
                TogglePopupCleanly(popup);
        }
    }

    private void OnTextPlacementRequested(WpfPoint imagePos, TextAnnotation? existing)
    {
        _editingTextAnnotation = existing;
        _pendingTextPos = imagePos;

        if (existing != null)
        {
            EditorCanvas.TextColor = existing.Color;
            EditorCanvas.TextFontSize = existing.FontSize;
            EditorCanvas.TextBold = existing.IsBold;
            EditorCanvas.TextBackgroundPill = existing.HasBackgroundPill;
        }

        InlineTextBox.Text = existing?.Text ?? string.Empty;
        InlineTextBox.Foreground = new SolidColorBrush(EditorCanvas.TextColor);
        InlineTextBox.FontSize = EditorCanvas.TextFontSize;
        InlineTextBox.FontWeight = EditorCanvas.TextBold ? FontWeights.Bold : FontWeights.Normal;

        Canvas.SetLeft(InlineTextBox, Math.Max(0, imagePos.X - 6));
        Canvas.SetTop(InlineTextBox, Math.Max(0, imagePos.Y - 4));

        InlineTextOverlayCanvas.Width = EditorCanvas.Width;
        InlineTextOverlayCanvas.Height = EditorCanvas.Height;
        InlineTextOverlayCanvas.Visibility = Visibility.Visible;

        Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
        {
            InlineTextBox.Focus();
            InlineTextBox.CaretIndex = InlineTextBox.Text.Length;
        });
    }

    private void CommitInlineTextEdit()
    {
        if (_committingInlineText || InlineTextOverlayCanvas.Visibility != Visibility.Visible) return;
        _committingInlineText = true;
        try
        {
            string text = InlineTextBox.Text;
            var editing = _editingTextAnnotation;
            var pos = _pendingTextPos;
            InlineTextOverlayCanvas.Visibility = Visibility.Collapsed;
            _editingTextAnnotation = null;
            EditorCanvas.CommitTextAnnotation(editing, pos, text);
        }
        finally
        {
            _committingInlineText = false;
        }
    }

    private void CancelInlineTextEdit()
    {
        InlineTextOverlayCanvas.Visibility = Visibility.Collapsed;
        _editingTextAnnotation = null;
    }

    private void InlineTextBox_PreviewKeyDown(object sender, WpfKeyEventArgs e)
    {
        if (e.Key == Key.Enter && !Keyboard.Modifiers.HasFlag(ModifierKeys.Shift))
        {
            CommitInlineTextEdit();
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            CancelInlineTextEdit();
            e.Handled = true;
        }
    }

    private void InlineTextBox_LostFocus(object sender, RoutedEventArgs e)
    {
        CommitInlineTextEdit();
    }

    private void TogglePopupCleanly(Popup popup)
    {
        // Avoid instant reopen when clicking target button closed a StaysOpen=False popup on mousedown
        if (_lastClosedPopup == popup && Environment.TickCount64 - _lastPopupClosedTick < 220)
            return;

        popup.IsOpen = !popup.IsOpen;
    }

    private void ToolPopup_Closed(object? sender, EventArgs e)
    {
        _lastClosedPopup = sender as Popup;
        _lastPopupClosedTick = Environment.TickCount64;
    }

    private void UpdateCaptureModeDisplay()
    {
        var mode = _settingsService.Current.LastCaptureMode;
        string iconKey = mode switch
        {
            CaptureMode.Window => "IconWindowSnip",
            CaptureMode.Fullscreen => "IconFullscreenSnip",
            CaptureMode.Freeform => "IconFreeformSnip",
            CaptureMode.Ruler => "IconRuler",
            CaptureMode.Scrolling => "IconScrolling",
            _ => "IconRectSnip"
        };
        string labelKey = mode switch
        {
            CaptureMode.Window => "ModeWindowShort",
            CaptureMode.Fullscreen => "ModeFullscreenShort",
            CaptureMode.Freeform => "ModeFreeformShort",
            CaptureMode.Ruler => "ModeRulerShort",
            CaptureMode.Scrolling => "ModeScrollingShort",
            _ => "ModeRectangleShort"
        };

        if (TryFindResource(iconKey) is Geometry geo)
            ActiveModeIcon.Data = geo;
        ActiveModeLabel.Text = _loc[labelKey];
    }

    private void UpdateDelayDisplay()
    {
        int delay = _settingsService.Current.DelaySeconds;
        ActiveDelayLabel.Text = delay switch
        {
            3 => _loc["Delay3Short"],
            5 => _loc["Delay5Short"],
            10 => _loc["Delay10Short"],
            _ => _loc["DelayNoneShort"]
        };
    }

    private void UpdateDimensionsStatus()
    {
        if (EditorCanvas.BaseImage == null) return;
        StatusDimensionsText.Text = $"{EditorCanvas.BaseImage.PixelWidth} × {EditorCanvas.BaseImage.PixelHeight} {_loc["StatusPixels"]}";
    }

    private void UpdateSavedFileChip()
    {
        if (!string.IsNullOrWhiteSpace(_lastSavedFilePath) && File.Exists(_lastSavedFilePath))
        {
            StatusSavedFileText.Text = System.IO.Path.GetFileName(_lastSavedFilePath);
            BtnOpenSavedFile.Visibility = Visibility.Visible;
        }
        else
        {
            BtnOpenSavedFile.Visibility = Visibility.Collapsed;
        }
    }

    private void UpdateHistoryButtons()
    {
        BtnUndo.IsEnabled = EditorCanvas.CanUndo;
        BtnRedo.IsEnabled = EditorCanvas.CanRedo;
    }

    private void OnDocumentModified()
    {
        if (!EditorCanvas.HasImage) return;

        if (_settingsService.Current.AutoCopyAfterEdits)
        {
            var composite = EditorCanvas.RenderFinalImage();
            if (composite != null)
            {
                ImageExportService.CopyToClipboard(composite);
            }
        }

        if (_autoSavedFilePaths.Count > 0)
        {
            _autoSaveDirty = true;
            _autoSaveSyncTimer.Stop();
            _autoSaveSyncTimer.Start();
        }
    }

    private int FlushAutoSaveSyncNow(BitmapSource? preRendered = null)
    {
        _autoSaveSyncTimer.Stop();
        if (!_autoSaveDirty || _autoSavedFilePaths.Count == 0 || !EditorCanvas.HasImage)
            return 0;

        _autoSaveDirty = false;
        var composite = preRendered ?? EditorCanvas.RenderFinalImage();
        if (composite == null) return 0;

        int updated = ImageExportService.OverwriteSavedFiles(composite, _autoSavedFilePaths);
        if (updated > 0)
            UpdateSavedFileChip();
        return updated;
    }

    private void OnCropModeChanged(bool isCropping)
    {
        CropActionBar.Visibility = isCropping ? Visibility.Visible : Visibility.Collapsed;
        BtnToolCrop.IsChecked = isCropping;
        if (!isCropping && EditorCanvas.ActiveTool == EditorTool.Select)
        {
            BtnToolSelect.IsChecked = true;
        }
    }

    private void SetZoom(double newZoom, bool animate = true)
    {
        _targetZoom = Math.Clamp(newZoom, 0.15, 6.0);

        if (!animate || !UiMotionSettings.SmoothScrollingEnabled)
        {
            StopZoomAnimation();
            ApplyZoomImmediate(_targetZoom);
            return;
        }

        if (!_isZoomAnimating)
        {
            _isZoomAnimating = true;
            _zoomClock.Restart();
            _lastZoomFrameTime = 0;
            CompositionTarget.Rendering += OnZoomRenderFrame;
        }
    }

    private void OnZoomRenderFrame(object? sender, EventArgs e)
    {
        if (!UiMotionSettings.SmoothScrollingEnabled)
        {
            ApplyZoomImmediate(_targetZoom);
            StopZoomAnimation();
            return;
        }

        double now = _zoomClock.Elapsed.TotalSeconds;
        double dt = Math.Clamp(now - _lastZoomFrameTime, 0.001, 0.05);
        _lastZoomFrameTime = now;

        double factor = 1.0 - Math.Exp(-16.0 * dt);
        double diff = _targetZoom - _zoom;
        if (Math.Abs(diff) < 0.002)
        {
            ApplyZoomImmediate(_targetZoom);
            StopZoomAnimation();
            return;
        }

        ApplyZoomImmediate(_zoom + diff * factor);
    }

    private void StopZoomAnimation()
    {
        if (!_isZoomAnimating) return;
        _isZoomAnimating = false;
        CompositionTarget.Rendering -= OnZoomRenderFrame;
        _zoomClock.Stop();
    }

    private void ApplyZoomImmediate(double z)
    {
        _zoom = Math.Clamp(z, 0.15, 6.0);
        CanvasScaleTransform.ScaleX = _zoom;
        CanvasScaleTransform.ScaleY = _zoom;
        EditorCanvas.ZoomFactor = _zoom;
        ZoomPercentText.Text = $"{(int)Math.Round(_zoom * 100)}%";
    }

    private void FitImageToViewport()
    {
        if (EditorCanvas.BaseImage == null) return;
        double availW = Math.Max(100, CanvasScrollViewer.ActualWidth - 72);
        double availH = Math.Max(100, CanvasScrollViewer.ActualHeight - 72);
        double imgW = EditorCanvas.BaseImage.PixelWidth;
        double imgH = EditorCanvas.BaseImage.PixelHeight;

        double fit = Math.Min(1.0, Math.Min(availW / imgW, availH / imgH));
        SetZoom(Math.Max(0.15, fit), animate: false);
    }

    private void ShowFeedback(string message)
    {
        FeedbackPillText.Text = message;
        FeedbackPill.BeginAnimation(OpacityProperty, null);
        FeedbackPill.Visibility = Visibility.Visible;
        if (UiMotionSettings.AnimationsEnabled)
        {
            FeedbackPill.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(150)));
        }
        else
        {
            FeedbackPill.Opacity = 1;
        }
        _feedbackTimer.Stop();
        _feedbackTimer.Start();
    }

    private void HideFeedbackAnimated()
    {
        if (UiMotionSettings.AnimationsEnabled)
        {
            var anim = new DoubleAnimation(FeedbackPill.Opacity, 0, TimeSpan.FromMilliseconds(180));
            anim.Completed += (_, _) => FeedbackPill.Visibility = Visibility.Collapsed;
            FeedbackPill.BeginAnimation(OpacityProperty, anim);
        }
        else
        {
            FeedbackPill.Visibility = Visibility.Collapsed;
        }
    }

    private void CopyCurrentImage()
    {
        CommitInlineTextEdit();
        var composite = EditorCanvas.RenderFinalImage();
        if (composite == null) return;
        FlushAutoSaveSyncNow(composite);
        if (ImageExportService.CopyToClipboard(composite))
        {
            ShowFeedback(_loc["StatusCopied"]);
        }
    }

    private void SaveCurrentImageAs()
    {
        CommitInlineTextEdit();
        var composite = EditorCanvas.RenderFinalImage();
        if (composite == null) return;

        var selectedFormats = _settingsService.Current.GetEffectiveSaveFormats();
        bool multiMode = selectedFormats.Count > 1;

        string prefix = _loc.CurrentLanguage == "en" ? "Screenshot" : "Снимок экрана";
        string defaultName = $"{prefix} {DateTime.Now:yyyy-MM-dd HHmmss}";

        string filter = _loc["ImageFilter"];
        int filterIndex = selectedFormats[0] switch
        {
            SaveImageFormat.Jpeg => 2,
            SaveImageFormat.Bmp => 3,
            SaveImageFormat.Gif => 4,
            SaveImageFormat.Tiff => 5,
            SaveImageFormat.Ico => 6,
            SaveImageFormat.Pdf => 7,
            _ => 1
        };

        if (multiMode)
        {
            string labelList = string.Join(", ", selectedFormats.Select(ImageExportService.GetDisplayLabel));
            string firstExt = ImageExportService.GetExtension(selectedFormats[0]);
            filter = $"{_loc["SaveMultiFilterPrefix"]} ({labelList})|*{firstExt}|{filter}";
            filterIndex = 1;
        }

        var dlg = new Microsoft.Win32.SaveFileDialog
        {
            Title = _loc["DialogSaveTitle"],
            Filter = filter,
            FilterIndex = filterIndex,
            FileName = defaultName,
            InitialDirectory = Directory.Exists(_settingsService.Current.AutoSaveFolder)
                ? _settingsService.Current.AutoSaveFolder
                : AppSettings.GetDefaultScreenshotsFolder(),
            AddExtension = true
        };

        if (dlg.ShowDialog(this) == true)
        {
            try
            {
                if (multiMode && dlg.FilterIndex == 1)
                {
                    var paths = ImageExportService.SaveToMultipleFormats(composite, dlg.FileName, selectedFormats);
                    _lastSavedFilePath = paths.FirstOrDefault();
                    UpdateSavedFileChip();
                    string labels = string.Join(", ", selectedFormats.Select(ImageExportService.GetDisplayLabel));
                    ShowFeedback($"{_loc["StatusSaved"]} ({labels})");
                }
                else
                {
                    var fmt = ImageExportService.FormatFromExtension(dlg.FileName);
                    ImageExportService.SaveToFile(composite, dlg.FileName, fmt);
                    _lastSavedFilePath = dlg.FileName;
                    UpdateSavedFileChip();
                    ShowFeedback($"{_loc["StatusSaved"]} ({ImageExportService.GetDisplayLabel(fmt)})");
                }
            }
            catch (Exception ex)
            {
                System.Windows.MessageBox.Show(this, ex.Message, _loc["AppTitle"], MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }
    }

    private void OpenImageDialog()
    {
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = _loc["DialogOpenTitle"],
            Filter = _loc["OpenImageFilter"],
            InitialDirectory = Directory.Exists(_settingsService.Current.AutoSaveFolder)
                ? _settingsService.Current.AutoSaveFolder
                : AppSettings.GetDefaultScreenshotsFolder()
        };

        if (dlg.ShowDialog(this) == true)
        {
            LoadImageFromFile(dlg.FileName);
        }
    }

    private static MediaColor ParseColor(string hex, MediaColor fallback)
    {
        try
        {
            if (MediaColorConverter.ConvertFromString(hex) is MediaColor c)
                return c;
        }
        catch { }
        return fallback;
    }

    // === UI EVENT HANDLERS ===

    private void BtnNew_Click(object sender, RoutedEventArgs e)
    {
        var s = _settingsService.Current;
        var mode = s.RememberCaptureMode ? s.LastCaptureMode : CaptureMode.Rectangle;
        int delay = s.RememberCaptureMode ? s.DelaySeconds : 0;
        bool instantFullscreen = mode == CaptureMode.Fullscreen;
        NewCaptureRequested?.Invoke(mode, delay, instantFullscreen);
    }

    private void BtnRecordVideo_Click(object sender, RoutedEventArgs e)
    {
        VideoRecordRequested?.Invoke();
    }

    private void BtnCaptureMode_Click(object sender, RoutedEventArgs e) => TogglePopupCleanly(PopupCaptureMode);
    private void BtnDelay_Click(object sender, RoutedEventArgs e) => TogglePopupCleanly(PopupDelay);

    private void ModeOption_Click(object sender, RoutedEventArgs e)
    {
        PopupCaptureMode.IsOpen = false;
        if (sender is FrameworkElement fe && Enum.TryParse<CaptureMode>(fe.Tag?.ToString(), out var mode))
        {
            _settingsService.Current.LastCaptureMode = mode;
            _settingsService.Save();
            UpdateCaptureModeDisplay();
        }
    }

    private void DelayOption_Click(object sender, RoutedEventArgs e)
    {
        PopupDelay.IsOpen = false;
        if (sender is FrameworkElement fe && int.TryParse(fe.Tag?.ToString(), out int seconds))
        {
            _settingsService.Current.DelaySeconds = seconds;
            _settingsService.Save();
            UpdateDelayDisplay();
        }
    }

    private void BtnToolSelect_Click(object sender, RoutedEventArgs e) => SelectTool(EditorTool.Select, false);
    private void BtnToolPen_Click(object sender, RoutedEventArgs e) => SelectTool(EditorTool.Pen, true);
    private void BtnToolPen_RightClick(object sender, MouseButtonEventArgs e) { SelectTool(EditorTool.Pen, false); PopupPen.IsOpen = true; }
    private void BtnToolHighlighter_Click(object sender, RoutedEventArgs e) => SelectTool(EditorTool.Highlighter, true);
    private void BtnToolHighlighter_RightClick(object sender, MouseButtonEventArgs e) { SelectTool(EditorTool.Highlighter, false); PopupHighlighter.IsOpen = true; }
    private void BtnToolShapes_Click(object sender, RoutedEventArgs e) => SelectTool(EditorTool.Shape, true);
    private void BtnToolShapes_RightClick(object sender, MouseButtonEventArgs e) { SelectTool(EditorTool.Shape, false); PopupShapes.IsOpen = true; }
    private void BtnToolText_Click(object sender, RoutedEventArgs e) => SelectTool(EditorTool.Text, true);
    private void BtnToolText_RightClick(object sender, MouseButtonEventArgs e) { SelectTool(EditorTool.Text, false); PopupText.IsOpen = true; }
    private void BtnToolBlur_Click(object sender, RoutedEventArgs e) => SelectTool(EditorTool.Redact, true);
    private void BtnToolBlur_RightClick(object sender, MouseButtonEventArgs e) { SelectTool(EditorTool.Redact, false); PopupBlur.IsOpen = true; }
    private void BtnToolSpotlight_Click(object sender, RoutedEventArgs e) => SelectTool(EditorTool.Spotlight, true);
    private void BtnToolSpotlight_RightClick(object sender, MouseButtonEventArgs e) { SelectTool(EditorTool.Spotlight, false); PopupSpotlight.IsOpen = true; }
    private void BtnToolStepMarker_Click(object sender, RoutedEventArgs e) => SelectTool(EditorTool.StepMarker, true);

    private void SliderSpotlightDim_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!IsLoaded) return;
        int pct = (int)Math.Round(e.NewValue);
        EditorCanvas.SpotlightDimOpacity = Math.Clamp(pct, 25, 90) / 100.0;
        _settingsService.Current.SpotlightDimPercent = pct;
        _settingsService.Save();
        UpdateToolColorPreviews();
    }

    private void BtnStitch_Click(object sender, RoutedEventArgs e)
    {
        UpdateStitchOptionsUI();
        TogglePopupCleanly(PopupStitch);
    }

    private void UpdateStitchOptionsUI()
    {
        var s = _settingsService.Current;
        foreach (var tb in StitchGapPanel.Children.OfType<WpfToggleButton>())
        {
            if (int.TryParse(tb.Tag?.ToString(), out int g))
                tb.IsChecked = g == s.StitchGapPx;
        }
        foreach (var tb in StitchBgPanel.Children.OfType<WpfToggleButton>())
        {
            if (Enum.TryParse<StitchBackground>(tb.Tag?.ToString(), out var bg))
                tb.IsChecked = bg == s.StitchBackground;
        }
        ChkStitchBadges.IsChecked = s.StitchBeforeAfterBadges;
    }

    private void StitchGap_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement fe && int.TryParse(fe.Tag?.ToString(), out int gap))
        {
            _settingsService.Current.StitchGapPx = gap;
            _settingsService.Save();
            UpdateStitchOptionsUI();
        }
    }

    private void StitchBg_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement fe && Enum.TryParse<StitchBackground>(fe.Tag?.ToString(), out var bg))
        {
            _settingsService.Current.StitchBackground = bg;
            _settingsService.Save();
            UpdateStitchOptionsUI();
        }
    }

    private void ChkStitchBadges_Click(object sender, RoutedEventArgs e)
    {
        _settingsService.Current.StitchBeforeAfterBadges = ChkStitchBadges.IsChecked == true;
        _settingsService.Save();
    }

    private void StitchClipboardRight_Click(object sender, RoutedEventArgs e) => StitchFromClipboard(StitchDirection.Right);
    private void StitchClipboardBottom_Click(object sender, RoutedEventArgs e) => StitchFromClipboard(StitchDirection.Bottom);
    private void StitchFileRight_Click(object sender, RoutedEventArgs e) => StitchFromFile(StitchDirection.Right);
    private void StitchFileBottom_Click(object sender, RoutedEventArgs e) => StitchFromFile(StitchDirection.Bottom);

    private void StitchFromClipboard(StitchDirection dir)
    {
        PopupStitch.IsOpen = false;
        if (!EditorCanvas.HasImage) return;
        var second = ImageExportService.TryReadImageFromClipboard();
        if (second == null)
        {
            ShowFeedback(_loc["StatusClipboardNoImage"]);
            return;
        }
        ApplyStitch(second, dir);
    }

    private void StitchFromFile(StitchDirection dir)
    {
        PopupStitch.IsOpen = false;
        if (!EditorCanvas.HasImage) return;
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = _loc["DialogOpenTitle"],
            Filter = _loc["OpenImageFilter"],
            InitialDirectory = Directory.Exists(_settingsService.Current.AutoSaveFolder)
                ? _settingsService.Current.AutoSaveFolder
                : AppSettings.GetDefaultScreenshotsFolder()
        };
        if (dlg.ShowDialog(this) != true) return;

        try
        {
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.UriSource = new Uri(dlg.FileName, UriKind.Absolute);
            bmp.EndInit();
            bmp.Freeze();
            ApplyStitch(bmp, dir);
        }
        catch (Exception ex)
        {
            System.Windows.MessageBox.Show(this, ex.Message, _loc["AppTitle"], MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void ApplyStitch(BitmapSource second, StitchDirection dir)
    {
        CommitInlineTextEdit();
        var current = EditorCanvas.RenderFinalImage();
        if (current == null) return;

        var s = _settingsService.Current;
        var stitched = ImageCollageService.Stitch(
            current,
            second,
            dir,
            gapPx: s.StitchGapPx,
            backgroundColor: ImageCollageService.GetBackgroundColor(s.StitchBackground),
            firstBadge: s.StitchBeforeAfterBadges ? _loc["StitchBadgeBefore"] : null,
            secondBadge: s.StitchBeforeAfterBadges ? _loc["StitchBadgeAfter"] : null);

        EditorCanvas.ReplaceWithRenderedImage(stitched);
        if (_autoSavedFilePaths.Count > 0)
        {
            _autoSaveDirty = true;
            FlushAutoSaveSyncNow(stitched);
        }
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, FitImageToViewport);
        ShowFeedback(_loc["StatusStitched"]);
    }

    // ==================== CANVAS TRANSFORMS (Rotate / Flip / Auto-Trim / Resize) ====================

    private void BtnCanvasTransform_Click(object sender, RoutedEventArgs e)
    {
        if (!EditorCanvas.HasImage) return;
        TogglePopupCleanly(PopupCanvasTransform);
    }

    private void PopupCanvasTransform_Opened(object? sender, EventArgs e)
    {
        var baseImg = EditorCanvas.BaseImage;
        if (baseImg == null) return;
        _updatingResizeInputs = true;
        try
        {
            TxtTransformCurrentSize.Text = $"{baseImg.PixelWidth} × {baseImg.PixelHeight}";
            TxtResizeW.Text = baseImg.PixelWidth.ToString(System.Globalization.CultureInfo.InvariantCulture);
            TxtResizeH.Text = baseImg.PixelHeight.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }
        finally
        {
            _updatingResizeInputs = false;
        }
    }

    private void ApplyCanvasTransform(Func<BitmapSource, BitmapSource?> transform, string feedbackKey, string? unchangedKey = null)
    {
        PopupCanvasTransform.IsOpen = false;
        if (!EditorCanvas.HasImage) return;
        CommitInlineTextEdit();
        var current = EditorCanvas.RenderFinalImage();
        if (current == null) return;

        var next = transform(current);
        if (next == null)
        {
            if (!string.IsNullOrEmpty(unchangedKey))
                ShowFeedback(_loc[unchangedKey]);
            return;
        }

        EditorCanvas.ReplaceWithRenderedImage(next);
        if (_autoSavedFilePaths.Count > 0)
        {
            _autoSaveDirty = true;
            FlushAutoSaveSyncNow(next);
        }
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, FitImageToViewport);
        ShowFeedback(_loc[feedbackKey]);
    }

    private void TransformRotateLeft_Click(object sender, RoutedEventArgs e) =>
        ApplyCanvasTransform(bmp => ImageExportService.Rotate90(bmp, clockwise: false), "StatusTransformed");

    private void TransformRotateRight_Click(object sender, RoutedEventArgs e) =>
        ApplyCanvasTransform(bmp => ImageExportService.Rotate90(bmp, clockwise: true), "StatusTransformed");

    private void TransformFlipH_Click(object sender, RoutedEventArgs e) =>
        ApplyCanvasTransform(bmp => ImageExportService.Flip(bmp, horizontal: true), "StatusTransformed");

    private void TransformFlipV_Click(object sender, RoutedEventArgs e) =>
        ApplyCanvasTransform(bmp => ImageExportService.Flip(bmp, horizontal: false), "StatusTransformed");

    private void TransformAutoTrim_Click(object sender, RoutedEventArgs e) =>
        ApplyCanvasTransform(bmp => ImageExportService.AutoTrimSolidBorders(bmp), "StatusAutoTrimmed", "StatusAutoTrimNone");

    private void TransformResizePreset_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement fe || fe.Tag is not string tag || EditorCanvas.BaseImage == null) return;
        int curW = EditorCanvas.BaseImage.PixelWidth;
        int curH = EditorCanvas.BaseImage.PixelHeight;
        (int targetW, int targetH) = tag switch
        {
            "p50" => (Math.Max(1, (int)Math.Round(curW * 0.5)), Math.Max(1, (int)Math.Round(curH * 0.5))),
            "p75" => (Math.Max(1, (int)Math.Round(curW * 0.75)), Math.Max(1, (int)Math.Round(curH * 0.75))),
            "w1280" => ImageExportService.FitSizeKeepingAspect(curW, curH, 1280, null),
            "w1920" => ImageExportService.FitSizeKeepingAspect(curW, curH, 1920, null),
            _ => (curW, curH)
        };
        ApplyCanvasTransform(bmp => ImageExportService.ResizeBitmap(bmp, targetW, targetH), "StatusResized");
    }

    private void ResizeBox_PreviewTextInput(object sender, TextCompositionEventArgs e)
    {
        e.Handled = e.Text.Any(c => !char.IsDigit(c));
    }

    private void TxtResizeW_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_updatingResizeInputs || ChkResizeLockAspect?.IsChecked != true || EditorCanvas.BaseImage == null) return;
        if (int.TryParse(TxtResizeW.Text, out int w) && w > 0)
        {
            var (_, h) = ImageExportService.FitSizeKeepingAspect(EditorCanvas.BaseImage.PixelWidth, EditorCanvas.BaseImage.PixelHeight, w, null);
            _updatingResizeInputs = true;
            try { TxtResizeH.Text = h.ToString(System.Globalization.CultureInfo.InvariantCulture); }
            finally { _updatingResizeInputs = false; }
        }
    }

    private void TxtResizeH_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_updatingResizeInputs || ChkResizeLockAspect?.IsChecked != true || EditorCanvas.BaseImage == null) return;
        if (int.TryParse(TxtResizeH.Text, out int h) && h > 0)
        {
            var (w, _) = ImageExportService.FitSizeKeepingAspect(EditorCanvas.BaseImage.PixelWidth, EditorCanvas.BaseImage.PixelHeight, null, h);
            _updatingResizeInputs = true;
            try { TxtResizeW.Text = w.ToString(System.Globalization.CultureInfo.InvariantCulture); }
            finally { _updatingResizeInputs = false; }
        }
    }

    private void TransformResizeApply_Click(object sender, RoutedEventArgs e)
    {
        if (EditorCanvas.BaseImage == null) return;
        if (!int.TryParse(TxtResizeW.Text, out int w) || !int.TryParse(TxtResizeH.Text, out int h) || w < 1 || h < 1)
            return;
        int cw = Math.Clamp(w, 8, 12000);
        int ch = Math.Clamp(h, 8, 12000);
        ApplyCanvasTransform(bmp => ImageExportService.ResizeBitmap(bmp, cw, ch), "StatusResized");
    }

    private void BtnWatermark_Click(object sender, RoutedEventArgs e)
    {
        if (!EditorCanvas.HasImage) return;
        CommitInlineTextEdit();
        if (!WatermarkService.HasContent(_settingsService.Current))
        {
            ShowFeedback(_loc["WatermarkEmptyHint"]);
            return;
        }

        var current = EditorCanvas.RenderFinalImage();
        if (current == null) return;

        var stamped = WatermarkService.ApplyWatermark(current, _settingsService.Current);
        EditorCanvas.ReplaceWithRenderedImage(stamped);
        if (_autoSavedFilePaths.Count > 0)
        {
            _autoSaveDirty = true;
            FlushAutoSaveSyncNow(stamped);
        }
        ShowFeedback(_loc["StatusWatermarked"]);
    }
    private void BtnToolStepMarker_RightClick(object sender, MouseButtonEventArgs e) { SelectTool(EditorTool.StepMarker, false); PopupStepMarker.IsOpen = true; }
    private void BtnToolMagnifier_Click(object sender, RoutedEventArgs e) => SelectTool(EditorTool.Magnifier, true);
    private void BtnToolMagnifier_RightClick(object sender, MouseButtonEventArgs e) { SelectTool(EditorTool.Magnifier, false); PopupMagnifier.IsOpen = true; }
    private void BtnToolEraser_Click(object sender, RoutedEventArgs e) => SelectTool(EditorTool.Eraser, true);

    private void MagnifierZoom_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement fe &&
            double.TryParse(fe.Tag?.ToString(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double zoom))
        {
            EditorCanvas.MagnifierZoom = zoom;
            _settingsService.Current.MagnifierZoom = zoom;
            _settingsService.Save();
            UpdateMagnifierZoomUI();
            SelectTool(EditorTool.Magnifier, false);
        }
    }

    private void SliderMagnifierSize_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!IsLoaded) return;
        EditorCanvas.MagnifierRadius = e.NewValue;
        _settingsService.Current.MagnifierRadius = e.NewValue;
        _settingsService.Save();
        UpdateToolColorPreviews();
    }

    private void SliderStepSize_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!IsLoaded) return;
        EditorCanvas.StepMarkerRadius = e.NewValue;
        _settingsService.Current.StepMarkerRadius = e.NewValue;
        _settingsService.Save();
        UpdateToolColorPreviews();
    }

    private void BtnResetStepCounter_Click(object sender, RoutedEventArgs e)
    {
        EditorCanvas.ResetStepCounter();
        PopupStepMarker.IsOpen = false;
    }

    private void BtnOcr_Click(object sender, RoutedEventArgs e)
    {
        CommitInlineTextEdit();
        var img = EditorCanvas.RenderFinalImage();
        if (img != null) OcrImageRequested?.Invoke(img);
    }

    private void BtnQrScan_Click(object sender, RoutedEventArgs e)
    {
        CommitInlineTextEdit();
        var img = EditorCanvas.RenderFinalImage();
        if (img != null) QrScanImageRequested?.Invoke(img);
    }

    private void BtnBeautify_Click(object sender, RoutedEventArgs e)
    {
        CommitInlineTextEdit();
        var img = EditorCanvas.RenderFinalImage();
        if (img != null)
        {
            BeautifyExportRequested?.Invoke(img, rendered =>
            {
                EditorCanvas.ReplaceWithRenderedImage(rendered);
                if (_autoSavedFilePaths.Count > 0)
                {
                    _autoSaveDirty = true;
                    FlushAutoSaveSyncNow(rendered);
                }
                Dispatcher.BeginInvoke(DispatcherPriority.Loaded, FitImageToViewport);
                ShowFeedback(_loc["StatusReady"]);
            });
        }
    }

    private async void BtnAutoRedactPii_Click(object sender, RoutedEventArgs e)
    {
        if (_isAutoRedactingPii || !EditorCanvas.HasImage) return;
        PopupBlur.IsOpen = false;
        CommitInlineTextEdit();

        var source = EditorCanvas.RenderFinalImage();
        if (source == null) return;

        _isAutoRedactingPii = true;
        BtnAutoRedactPii.IsEnabled = false;
        ShowFeedback(_loc["AutoRedactScanning"]);
        try
        {
            var scan = await PersonalDataRedactionService.ScanAsync(source);
            if (!scan.Success || scan.Regions.Count == 0)
            {
                ShowFeedback(_loc["AutoRedactNoneFound"]);
                _feedbackTimer.Interval = TimeSpan.FromMilliseconds(3600);
                _feedbackTimer.Stop();
                _feedbackTimer.Start();
            }
            else
            {
                EditorCanvas.AddRedactionRegions(scan.Regions.Select(r => r.Bounds));
                // Immediately overwrite auto-saved original(s) on disk so no unredacted screenshot remains in Screenshots
                int syncedCount = 0;
                if (_autoSavedFilePaths.Count > 0)
                {
                    _autoSaveDirty = true;
                    syncedCount = FlushAutoSaveSyncNow();
                }

                string msg = syncedCount > 0
                    ? string.Format(_loc["AutoRedactFoundUpdatedReminder"], scan.Regions.Count)
                    : string.Format(_loc["AutoRedactFoundReminder"], scan.Regions.Count);
                ShowFeedback(msg);
                _feedbackTimer.Interval = TimeSpan.FromMilliseconds(4500);
                _feedbackTimer.Stop();
                _feedbackTimer.Start();
            }
        }
        finally
        {
            _isAutoRedactingPii = false;
            BtnAutoRedactPii.IsEnabled = true;
            _feedbackTimer.Interval = TimeSpan.FromMilliseconds(1800);
        }
    }

    private void BtnToolRuler_Click(object sender, RoutedEventArgs e) => SelectTool(EditorTool.Ruler, false);

    private void BtnPinFloat_Click(object sender, RoutedEventArgs e)
    {
        CommitInlineTextEdit();
        var img = EditorCanvas.RenderFinalImage();
        if (img != null)
        {
            FlushAutoSaveSyncNow(img);
            PinFloatingImageRequested?.Invoke(img);
        }
    }

    private void BtnDragOut_MouseDown(object sender, WpfMouseButtonEventArgs e)
    {
        _dragOutStartPt = e.GetPosition(this);
        _dragOutArmed = true;
    }

    private void BtnDragOut_MouseMove(object sender, WpfMouseEventArgs e)
    {
        if (!_dragOutArmed || e.LeftButton != MouseButtonState.Pressed || !EditorCanvas.HasImage) return;
        var pos = e.GetPosition(this);
        if (Math.Abs(pos.X - _dragOutStartPt.X) > 6 || Math.Abs(pos.Y - _dragOutStartPt.Y) > 6)
        {
            _dragOutArmed = false;
            CommitInlineTextEdit();
            var img = EditorCanvas.RenderFinalImage();
            if (img != null)
            {
                FlushAutoSaveSyncNow(img);
                string? reusePath = !EditorCanvas.HasAnnotations ? _lastSavedFilePath : null;
                DragOutService.StartImageDrag(BtnDragOut, img, reusePath);
            }
        }
    }

    private void MenuRepeatLast_Click(object sender, RoutedEventArgs e) => RepeatLastRegionRequested?.Invoke();
    private void BtnToolEraser_RightClick(object sender, MouseButtonEventArgs e) { SelectTool(EditorTool.Eraser, false); PopupEraser.IsOpen = true; }

    private void SliderTextSize_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!IsLoaded) return;
        EditorCanvas.TextFontSize = e.NewValue;
        _settingsService.Current.TextFontSize = e.NewValue;
        _settingsService.Save();
        UpdateToolColorPreviews();
    }

    private void TextOptions_Click(object sender, RoutedEventArgs e)
    {
        EditorCanvas.TextBold = ToggleTextBold.IsChecked == true;
        EditorCanvas.TextBackgroundPill = ToggleTextBg.IsChecked == true;
        _settingsService.Current.TextBold = EditorCanvas.TextBold;
        _settingsService.Current.TextBackgroundPill = EditorCanvas.TextBackgroundPill;
        _settingsService.Save();
    }

    private void RedactKind_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement fe && Enum.TryParse<RedactionKind>(fe.Tag?.ToString(), out var kind))
        {
            EditorCanvas.ActiveRedactionKind = kind;
            _settingsService.Current.LastRedactionKind = kind;
            _settingsService.Save();
            UpdateRedactionKindUI();
            SelectTool(EditorTool.Redact, false);
        }
    }

    private void SliderBlurStrength_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!IsLoaded) return;
        EditorCanvas.RedactionStrength = (int)Math.Round(e.NewValue);
        _settingsService.Current.RedactionStrength = EditorCanvas.RedactionStrength;
        _settingsService.Save();
        UpdateToolColorPreviews();
    }

    private void BtnToolCrop_Click(object sender, RoutedEventArgs e)
    {
        if (EditorCanvas.IsCropping)
            EditorCanvas.CancelCrop();
        else
            SelectTool(EditorTool.Crop, false);
    }

    private void ShapeKind_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement fe && Enum.TryParse<ShapeKind>(fe.Tag?.ToString(), out var kind))
        {
            EditorCanvas.ActiveShapeKind = kind;
            _settingsService.Current.LastShapeKind = kind;
            _settingsService.Save();
            UpdateShapeKindUI();
            SelectTool(EditorTool.Shape, false);
        }
    }

    private void SliderPenSize_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!IsLoaded) return;
        EditorCanvas.PenThickness = e.NewValue;
        _settingsService.Current.PenThickness = e.NewValue;
        _settingsService.Save();
        UpdateToolColorPreviews();
    }

    private void SliderHighlighterSize_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!IsLoaded) return;
        EditorCanvas.HighlighterThickness = e.NewValue;
        _settingsService.Current.HighlighterThickness = e.NewValue;
        _settingsService.Save();
        UpdateToolColorPreviews();
    }

    private void SliderShapeSize_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!IsLoaded) return;
        EditorCanvas.ShapeThickness = e.NewValue;
        _settingsService.Current.ShapeThickness = e.NewValue;
        _settingsService.Save();
        UpdateToolColorPreviews();
    }

    private void BtnEraseAll_Click(object sender, RoutedEventArgs e)
    {
        PopupEraser.IsOpen = false;
        EditorCanvas.EraseAllAnnotations();
    }

    private void BtnCropApply_Click(object sender, RoutedEventArgs e)
    {
        EditorCanvas.ApplyCrop();
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, FitImageToViewport);
    }

    private void BtnCropCancel_Click(object sender, RoutedEventArgs e) => EditorCanvas.CancelCrop();
    private void BtnUndo_Click(object sender, RoutedEventArgs e) => EditorCanvas.Undo();
    private void BtnRedo_Click(object sender, RoutedEventArgs e) => EditorCanvas.Redo();
    private void BtnCopy_Click(object sender, RoutedEventArgs e) => CopyCurrentImage();
    private void BtnCompress_Click(object sender, RoutedEventArgs e)
    {
        var img = EditorCanvas.RenderFinalImage();
        if (img != null)
            CompressImageRequested?.Invoke(img, _lastSavedFilePath);
    }
    private void BtnHistory_Click(object sender, RoutedEventArgs e) => HistoryRequested?.Invoke();
    private void BtnSave_Click(object sender, RoutedEventArgs e) => SaveCurrentImageAs();
    private void BtnSettings_Click(object sender, RoutedEventArgs e) => OpenSettingsRequested?.Invoke();

    private void BtnMore_Click(object sender, RoutedEventArgs e)
    {
        if (BtnMore.ContextMenu != null)
        {
            BtnMore.ContextMenu.PlacementTarget = BtnMore;
            BtnMore.ContextMenu.Placement = PlacementMode.Bottom;
            BtnMore.ContextMenu.IsOpen = true;
        }
    }

    private void MenuOpenFile_Click(object sender, RoutedEventArgs e) => OpenImageDialog();
    private void MenuPasteImage_Click(object sender, RoutedEventArgs e) => PasteImageFromClipboard();
    private void EmptyOpenFile_Click(object sender, MouseButtonEventArgs e) => OpenImageDialog();
    private void EmptyPasteImage_Click(object sender, MouseButtonEventArgs e) => PasteImageFromClipboard();

    public void PasteImageFromClipboard()
    {
        var bmp = ImageExportService.TryReadImageFromClipboard();
        if (bmp == null)
        {
            ShowFeedback(_loc["StatusClipboardNoImage"]);
            return;
        }

        FlushAutoSaveSyncNow();
        CancelInlineTextEdit();
        _autoSavedFilePaths.Clear();
        _autoSaveDirty = false;
        _lastSavedFilePath = null;

        EditorCanvas.LoadImage(bmp);
        SwitchToEditorLayout();
        UpdateDimensionsStatus();
        UpdateSavedFileChip();

        var rememberedTool = _settingsService.Current.RememberEditorTools
            ? _settingsService.Current.LastEditorTool
            : EditorTool.Pen;
        if (rememberedTool == EditorTool.Crop) rememberedTool = EditorTool.Pen;
        SelectTool(rememberedTool, openFlyoutIfActive: false);

        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, FitImageToViewport);
        ShowFeedback(_loc["StatusPasted"]);
    }
    private void MenuOpenFolder_Click(object sender, RoutedEventArgs e) => OpenScreenshotsFolderRequested?.Invoke();

    private void MenuAlwaysOnTop_Click(object sender, RoutedEventArgs e)
    {
        Topmost = !Topmost;
        PinnedBadge.Visibility = Topmost ? Visibility.Visible : Visibility.Collapsed;
    }

    private void MenuClearCanvas_Click(object sender, RoutedEventArgs e) => SwitchToEmptyLayout();

    private void BtnOpenSavedFile_Click(object sender, RoutedEventArgs e)
    {
        if (!string.IsNullOrWhiteSpace(_lastSavedFilePath) && File.Exists(_lastSavedFilePath))
        {
            Process.Start("explorer.exe", $"/select,\"{_lastSavedFilePath}\"");
        }
    }

    // Zoom & Spacebar / Middle-button pan
    private void BtnZoomOut_Click(object sender, RoutedEventArgs e) => SetZoom(_targetZoom * 0.8);
    private void BtnZoomIn_Click(object sender, RoutedEventArgs e) => SetZoom(_targetZoom * 1.25);
    private void BtnZoomFit_Click(object sender, RoutedEventArgs e) => FitImageToViewport();

    private void BtnZoomReset_Click(object sender, RoutedEventArgs e)
    {
        if (Math.Abs(_targetZoom - 1.0) < 0.02)
            FitImageToViewport();
        else
            SetZoom(1.0);
    }

    private void CanvasScrollViewer_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
        {
            double factor = e.Delta > 0 ? 1.15 : 1.0 / 1.15;
            SetZoom(_targetZoom * factor);
            e.Handled = true;
        }
    }

    private void CanvasScrollViewer_PreviewMouseDown(object sender, WpfMouseButtonEventArgs e)
    {
        bool startMiddlePan = e.ChangedButton == MouseButton.Middle;
        bool startSpacePan = _isSpaceHeld && e.ChangedButton == MouseButton.Left;

        if (startMiddlePan || startSpacePan)
        {
            _isPanning = true;
            _panButton = e.ChangedButton;
            _panStartPoint = e.GetPosition(CanvasScrollViewer);
            _panStartHOffset = CanvasScrollViewer.HorizontalOffset;
            _panStartVOffset = CanvasScrollViewer.VerticalOffset;
            CanvasScrollViewer.CaptureMouse();
            CanvasScrollViewer.Cursor = System.Windows.Input.Cursors.SizeAll;
            e.Handled = true;
        }
    }

    private void CanvasScrollViewer_PreviewMouseMove(object sender, WpfMouseEventArgs e)
    {
        if (!_isPanning) return;
        var pos = e.GetPosition(CanvasScrollViewer);
        CanvasScrollViewer.ScrollToHorizontalOffset(_panStartHOffset - (pos.X - _panStartPoint.X));
        CanvasScrollViewer.ScrollToVerticalOffset(_panStartVOffset - (pos.Y - _panStartPoint.Y));
        e.Handled = true;
    }

    private void CanvasScrollViewer_PreviewMouseUp(object sender, WpfMouseButtonEventArgs e)
    {
        if (_isPanning && e.ChangedButton == _panButton)
        {
            _isPanning = false;
            CanvasScrollViewer.ReleaseMouseCapture();
            CanvasScrollViewer.Cursor = _isSpaceHeld ? System.Windows.Input.Cursors.Hand : System.Windows.Input.Cursors.Arrow;
            e.Handled = true;
        }
    }

    private void ReleaseSpacePanMode()
    {
        _isSpaceHeld = false;
        if (_isPanning && _panButton == MouseButton.Left)
        {
            _isPanning = false;
            CanvasScrollViewer.ReleaseMouseCapture();
        }
        CanvasScrollViewer.Cursor = System.Windows.Input.Cursors.Arrow;
    }

    private void Window_PreviewKeyUp(object sender, WpfKeyEventArgs e)
    {
        if (e.Key == Key.Space && _isSpaceHeld)
        {
            ReleaseSpacePanMode();
            e.Handled = true;
        }
    }

    private void Window_Deactivated(object? sender, EventArgs e)
    {
        if (_isSpaceHeld)
            ReleaseSpacePanMode();
    }

    // Keyboard shortcuts
    private void Window_PreviewKeyDown(object sender, WpfKeyEventArgs e)
    {
        // Do not steal typing keys while user is editing inline text or custom resize inputs
        if (InlineTextOverlayCanvas.Visibility == Visibility.Visible && InlineTextBox.IsKeyboardFocusWithin)
            return;
        if (PopupCanvasTransform.IsOpen && (TxtResizeW.IsKeyboardFocusWithin || TxtResizeH.IsKeyboardFocusWithin))
        {
            if (e.Key == Key.Enter)
            {
                TransformResizeApply_Click(this, new RoutedEventArgs());
                e.Handled = true;
            }
            return;
        }

        bool ctrl = Keyboard.Modifiers.HasFlag(ModifierKeys.Control);
        bool shift = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift);
        bool noMod = Keyboard.Modifiers == ModifierKeys.None;

        if (ctrl)
        {
            switch (e.Key)
            {
                case Key.N:
                    BtnNew_Click(this, new RoutedEventArgs());
                    e.Handled = true;
                    return;
                case Key.O:
                    OpenImageDialog();
                    e.Handled = true;
                    return;
                case Key.V when !shift:
                    PasteImageFromClipboard();
                    e.Handled = true;
                    return;
                case Key.C when EditorCanvas.HasImage:
                    CopyCurrentImage();
                    e.Handled = true;
                    return;
                case Key.S when EditorCanvas.HasImage:
                    SaveCurrentImageAs();
                    e.Handled = true;
                    return;
                case Key.P when EditorCanvas.HasImage:
                    BtnPinFloat_Click(this, new RoutedEventArgs());
                    e.Handled = true;
                    return;
                case Key.T when shift && EditorCanvas.HasImage:
                    BtnOcr_Click(this, new RoutedEventArgs());
                    e.Handled = true;
                    return;
                case Key.Q when shift && EditorCanvas.HasImage:
                    BtnQrScan_Click(this, new RoutedEventArgs());
                    e.Handled = true;
                    return;
                case Key.B when shift && EditorCanvas.HasImage:
                    BtnBeautify_Click(this, new RoutedEventArgs());
                    e.Handled = true;
                    return;
                case Key.D when !shift && EditorCanvas.HasImage:
                    if (EditorCanvas.DuplicateSelectedShape())
                        e.Handled = true;
                    return;
                case Key.Z when !shift && EditorCanvas.CanUndo:
                    EditorCanvas.Undo();
                    e.Handled = true;
                    return;
                case Key.Z when shift && EditorCanvas.CanRedo:
                case Key.Y when EditorCanvas.CanRedo:
                    EditorCanvas.Redo();
                    e.Handled = true;
                    return;
                case Key.D0 or Key.NumPad0 when EditorCanvas.HasImage:
                    FitImageToViewport();
                    e.Handled = true;
                    return;
                case Key.D1 or Key.NumPad1 when EditorCanvas.HasImage:
                    SetZoom(1.0);
                    e.Handled = true;
                    return;
                case Key.OemPlus or Key.Add when EditorCanvas.HasImage:
                    SetZoom(_zoom * 1.2);
                    e.Handled = true;
                    return;
                case Key.OemMinus or Key.Subtract when EditorCanvas.HasImage:
                    SetZoom(_zoom * 0.8);
                    e.Handled = true;
                    return;
            }
        }

        // 1-pixel arrow-key adjustment in Crop mode (Arrows = move 1px, Shift+Arrows = resize 1px, Ctrl+Shift = top/left edge)
        // and 1px / 10px nudging for selected annotations
        if (EditorCanvas.HasImage && TryGetArrowDelta(e.Key, out int adx, out int ady))
        {
            if (EditorCanvas.IsCropping)
            {
                EditorCanvas.NudgeCropRect(adx, ady, resize: shift, topLeftEdge: ctrl && shift);
                e.Handled = true;
                return;
            }
            if (!ctrl && EditorCanvas.NudgeSelectedItem(adx * (shift ? 10 : 1), ady * (shift ? 10 : 1)))
            {
                e.Handled = true;
                return;
            }
        }

        if (noMod && EditorCanvas.HasImage)
        {
            if (e.Key == Key.Space)
            {
                if (!_isSpaceHeld)
                {
                    _isSpaceHeld = true;
                    CanvasScrollViewer.Cursor = System.Windows.Input.Cursors.Hand;
                }
                e.Handled = true;
                return;
            }

            switch (e.Key)
            {
                case Key.Enter when EditorCanvas.IsCropping:
                    BtnCropApply_Click(this, new RoutedEventArgs());
                    e.Handled = true;
                    return;
                case Key.Escape:
                    if (EditorCanvas.IsCropping)
                        EditorCanvas.CancelCrop();
                    else
                        EditorCanvas.DeselectShape();
                    e.Handled = true;
                    return;
                case Key.Delete or Key.Back:
                    if (EditorCanvas.DeleteSelectedShape())
                        e.Handled = true;
                    return;
                case Key.V: SelectTool(EditorTool.Select, false); e.Handled = true; return;
                case Key.P: SelectTool(EditorTool.Pen, false); e.Handled = true; return;
                case Key.H: SelectTool(EditorTool.Highlighter, false); e.Handled = true; return;
                case Key.S: SelectTool(EditorTool.Shape, false); e.Handled = true; return;
                case Key.T: SelectTool(EditorTool.Text, false); e.Handled = true; return;
                case Key.B: SelectTool(EditorTool.Redact, false); e.Handled = true; return;
                case Key.F: SelectTool(EditorTool.Spotlight, false); e.Handled = true; return;
                case Key.N: SelectTool(EditorTool.StepMarker, false); e.Handled = true; return;
                case Key.L: SelectTool(EditorTool.Magnifier, false); e.Handled = true; return;
                case Key.E: SelectTool(EditorTool.Eraser, false); e.Handled = true; return;
                case Key.C: BtnToolCrop_Click(this, new RoutedEventArgs()); e.Handled = true; return;
                case Key.R: SelectTool(EditorTool.Ruler, false); e.Handled = true; return;
            }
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

    // Drag & drop image files
    private void Window_DragOver(object sender, WpfDragEventArgs e)
    {
        if (e.Data.GetDataPresent(WpfDataFormats.FileDrop))
            e.Effects = WpfDragDropEffects.Copy;
        else
            e.Effects = WpfDragDropEffects.None;
        e.Handled = true;
    }

    private void Window_Drop(object sender, WpfDragEventArgs e)
    {
        if (e.Data.GetData(WpfDataFormats.FileDrop) is string[] files && files.Length > 0)
        {
            var ext = System.IO.Path.GetExtension(files[0]).ToLowerInvariant();
            if (ext is ".png" or ".jpg" or ".jpeg" or ".bmp")
            {
                LoadImageFromFile(files[0]);
            }
        }
    }

    // Window chrome controls
    private void BtnMinimize_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void BtnMaximize_Click(object sender, RoutedEventArgs e)
    {
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    }

    private void BtnClose_Click(object sender, RoutedEventArgs e) => Close();

    private void Window_StateChanged(object? sender, EventArgs e)
    {
        bool maximized = WindowState == WindowState.Maximized;
        RootBorder.Margin = maximized ? new Thickness(7) : new Thickness(0);
        if (TryFindResource(maximized ? "IconRestore" : "IconMaximize") is Geometry geo)
            MaximizeGlyph.Data = geo;
    }

    private void Window_Closing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        CommitInlineTextEdit();
        FlushAutoSaveSyncNow();
        SaveCurrentWindowBounds();

        if (!AllowTrueClose && _settingsService.Current.MinimizeToTrayOnClose)
        {
            e.Cancel = true;
            Hide();
            MemoryOptimizer.TrimMemoryDelayed(400, aggressive: true);
        }
    }
}
