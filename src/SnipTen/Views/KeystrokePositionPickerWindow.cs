using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using SnipTen.Native;
using SnipTen.Services;
using MediaColor = System.Windows.Media.Color;
using WpfBrushes = System.Windows.Media.Brushes;
using WpfButton = System.Windows.Controls.Button;
using WpfCursors = System.Windows.Input.Cursors;
using WpfHorizontalAlignment = System.Windows.HorizontalAlignment;
using WpfKeyEventArgs = System.Windows.Input.KeyEventArgs;
using WpfMouseButtonEventArgs = System.Windows.Input.MouseButtonEventArgs;
using WpfMouseEventArgs = System.Windows.Input.MouseEventArgs;
using WpfOrientation = System.Windows.Controls.Orientation;

namespace SnipTen.Views;

/// <summary>
/// Full-monitor interactive overlay allowing the user to click or drag the keystroke badge
/// to any exact spot on screen (normalized 0.04..0.96) for FFmpeg libass burn-in.
/// </summary>
internal sealed class KeystrokePositionPickerWindow : Window
{
    private readonly Int32Rect _monitorPhys;
    private readonly Canvas _canvas;
    private readonly Border _previewPill;
    private readonly Line _guideH;
    private readonly Line _guideV;
    private readonly TextBlock _coordsBadgeText;

    private bool _isDragging;

    public double SelectedX { get; private set; }
    public double SelectedY { get; private set; }

    public KeystrokePositionPickerWindow(
        Int32Rect monitorPhysicalBounds,
        double initialX,
        double initialY,
        LocalizationService loc,
        string? previewText = null,
        string? hintText = null,
        double previewOpacity = 1.0,
        string? previewLogoPath = null)
    {
        _monitorPhys = monitorPhysicalBounds;
        SelectedX = Math.Clamp(initialX, 0.04, 0.96);
        SelectedY = Math.Clamp(initialY, 0.04, 0.96);

        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = new SolidColorBrush(MediaColor.FromArgb(0x88, 0x0A, 0x0D, 0x14));
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Topmost = true;
        Cursor = WpfCursors.Cross;

        NativeMethods.GetPrimaryDpiScale(out double sx, out double sy);
        WindowStartupLocation = WindowStartupLocation.Manual;
        Left = monitorPhysicalBounds.X / sx;
        Top = monitorPhysicalBounds.Y / sy;
        Width = monitorPhysicalBounds.Width / sx;
        Height = monitorPhysicalBounds.Height / sy;

        var root = new Grid();
        _canvas = new Canvas { Background = WpfBrushes.Transparent, ClipToBounds = true };
        root.Children.Add(_canvas);

        // Live alignment crosshair lines centered on the preview badge
        var guideBrush = new SolidColorBrush(MediaColor.FromArgb(0x58, 0x60, 0xCD, 0xFF));
        _guideH = new Line { Stroke = guideBrush, StrokeThickness = 1.0, StrokeDashArray = [5, 4], IsHitTestVisible = false };
        _guideV = new Line { Stroke = guideBrush, StrokeThickness = 1.0, StrokeDashArray = [5, 4], IsHitTestVisible = false };
        _canvas.Children.Add(_guideH);
        _canvas.Children.Add(_guideV);

        // Realistic draggable preview of the badge (keystroke or actual watermark with optional logo & opacity)
        var badgeRow = new StackPanel { Orientation = WpfOrientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        if (!string.IsNullOrWhiteSpace(previewLogoPath) && File.Exists(previewLogoPath))
        {
            try
            {
                var logoBmp = new BitmapImage();
                logoBmp.BeginInit();
                logoBmp.CacheOption = BitmapCacheOption.OnLoad;
                logoBmp.UriSource = new Uri(previewLogoPath, UriKind.Absolute);
                logoBmp.EndInit();
                logoBmp.Freeze();
                badgeRow.Children.Add(new System.Windows.Controls.Image
                {
                    Source = logoBmp,
                    MaxWidth = 28,
                    MaxHeight = 28,
                    Stretch = Stretch.Uniform,
                    Margin = new Thickness(0, 0, string.IsNullOrWhiteSpace(previewText) ? 0 : 8, 0)
                });
            }
            catch { }
        }

        string labelText = previewText ?? "Ctrl + Shift + V";
        if (!string.IsNullOrEmpty(labelText) || badgeRow.Children.Count == 0)
        {
            badgeRow.Children.Add(new TextBlock
            {
                Text = string.IsNullOrEmpty(labelText) ? "SnipTen" : labelText,
                Foreground = WpfBrushes.White,
                FontFamily = new System.Windows.Media.FontFamily("Segoe UI"),
                FontSize = 18,
                FontWeight = FontWeights.Bold,
                VerticalAlignment = VerticalAlignment.Center
            });
        }

        _previewPill = new Border
        {
            Background = new SolidColorBrush(MediaColor.FromArgb(0xE2, 0x16, 0x18, 0x20)),
            BorderBrush = new SolidColorBrush(MediaColor.FromRgb(0x60, 0xCD, 0xFF)),
            BorderThickness = new Thickness(1.6),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(16, 8, 16, 8),
            Opacity = Math.Clamp(previewOpacity, 0.20, 1.0),
            Cursor = WpfCursors.SizeAll,
            Child = badgeRow
        };
        _canvas.Children.Add(_previewPill);

        // Floating top confirmation toolbar
        var bar = new Border
        {
            Background = new SolidColorBrush(MediaColor.FromArgb(0xF0, 0x18, 0x1B, 0x24)),
            BorderBrush = new SolidColorBrush(MediaColor.FromArgb(0x55, 0xFF, 0xFF, 0xFF)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(16, 9, 12, 9),
            HorizontalAlignment = WpfHorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, 22, 0, 0),
            Cursor = WpfCursors.Arrow
        };

        var barRow = new StackPanel { Orientation = WpfOrientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        barRow.Children.Add(new TextBlock
        {
            Text = string.IsNullOrWhiteSpace(hintText) ? loc["KeyPosPickerHint"] : hintText,
            Foreground = WpfBrushes.White,
            FontSize = 13,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 14, 0)
        });

        _coordsBadgeText = new TextBlock
        {
            Foreground = new SolidColorBrush(MediaColor.FromRgb(0x60, 0xCD, 0xFF)),
            FontFamily = new System.Windows.Media.FontFamily("Consolas"),
            FontSize = 12.5,
            FontWeight = FontWeights.Bold,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 14, 0)
        };
        barRow.Children.Add(_coordsBadgeText);

        var btnSave = new WpfButton
        {
            Style = (Style)FindResource("AccentButtonStyle"),
            Content = loc["KeyPosPickerConfirm"],
            Padding = new Thickness(14, 6, 14, 6),
            Margin = new Thickness(0, 0, 8, 0)
        };
        btnSave.Click += (_, _) => { DialogResult = true; Close(); };
        barRow.Children.Add(btnSave);

        var btnCancel = new WpfButton
        {
            Style = (Style)FindResource("FluentButtonStyle"),
            Content = loc["SettingsCancel"],
            Padding = new Thickness(12, 6, 12, 6)
        };
        btnCancel.Click += (_, _) => { DialogResult = false; Close(); };
        barRow.Children.Add(btnCancel);

        bar.Child = barRow;
        bar.MouseLeftButtonDown += (_, e) => e.Handled = true;
        bar.MouseMove += (_, e) => e.Handled = true;
        root.Children.Add(bar);

        Content = root;

        _canvas.MouseLeftButtonDown += OnCanvasMouseDown;
        _canvas.MouseMove += OnCanvasMouseMove;
        _canvas.MouseLeftButtonUp += OnCanvasMouseUp;
        PreviewKeyDown += OnPreviewKeyDown;
        SourceInitialized += OnSourceInitialized;
        Loaded += (_, _) => UpdatePreviewLayout();
        SizeChanged += (_, _) => UpdatePreviewLayout();
    }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero) return;
        NativeMethods.DisableDwmTransitions(hwnd);
        NativeMethods.ActivateTopmostNoResize(
            hwnd,
            _monitorPhys.X,
            _monitorPhys.Y,
            _monitorPhys.Width,
            _monitorPhys.Height);
    }

    private void OnCanvasMouseDown(object sender, WpfMouseButtonEventArgs e)
    {
        if (e.ClickCount == 2)
        {
            SetFromCanvasPoint(e.GetPosition(_canvas));
            DialogResult = true;
            Close();
            return;
        }

        _isDragging = true;
        _canvas.CaptureMouse();
        SetFromCanvasPoint(e.GetPosition(_canvas));
        e.Handled = true;
    }

    private void OnCanvasMouseMove(object sender, WpfMouseEventArgs e)
    {
        if (!_isDragging || !_canvas.IsMouseCaptured) return;
        SetFromCanvasPoint(e.GetPosition(_canvas));
        e.Handled = true;
    }

    private void OnCanvasMouseUp(object sender, WpfMouseButtonEventArgs e)
    {
        if (!_isDragging) return;
        _isDragging = false;
        if (_canvas.IsMouseCaptured) _canvas.ReleaseMouseCapture();
        e.Handled = true;
    }

    private void SetFromCanvasPoint(System.Windows.Point pt)
    {
        if (ActualWidth <= 10 || ActualHeight <= 10) return;
        SelectedX = Math.Clamp(pt.X / ActualWidth, 0.04, 0.96);
        SelectedY = Math.Clamp(pt.Y / ActualHeight, 0.04, 0.96);
        UpdatePreviewLayout();
    }

    private void UpdatePreviewLayout()
    {
        if (ActualWidth <= 10 || ActualHeight <= 10) return;

        _previewPill.Measure(new System.Windows.Size(double.PositiveInfinity, double.PositiveInfinity));
        double pw = _previewPill.DesiredSize.Width;
        double ph = _previewPill.DesiredSize.Height;

        double cx = SelectedX * ActualWidth;
        double cy = SelectedY * ActualHeight;

        Canvas.SetLeft(_previewPill, Math.Round(cx - pw * 0.5));
        Canvas.SetTop(_previewPill, Math.Round(cy - ph * 0.5));

        _guideH.X1 = 0; _guideH.X2 = ActualWidth; _guideH.Y1 = cy; _guideH.Y2 = cy;
        _guideV.X1 = cx; _guideV.X2 = cx; _guideV.Y1 = 0; _guideV.Y2 = ActualHeight;

        _coordsBadgeText.Text = $"X: {(int)Math.Round(SelectedX * 100)}% • Y: {(int)Math.Round(SelectedY * 100)}%";
    }

    private void OnPreviewKeyDown(object sender, WpfKeyEventArgs e)
    {
        double step = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? 0.05 : 0.01;
        switch (e.Key)
        {
            case Key.Enter:
                DialogResult = true;
                Close();
                e.Handled = true;
                break;
            case Key.Escape:
                DialogResult = false;
                Close();
                e.Handled = true;
                break;
            case Key.Left:
                SelectedX = Math.Clamp(SelectedX - step, 0.04, 0.96);
                UpdatePreviewLayout();
                e.Handled = true;
                break;
            case Key.Right:
                SelectedX = Math.Clamp(SelectedX + step, 0.04, 0.96);
                UpdatePreviewLayout();
                e.Handled = true;
                break;
            case Key.Up:
                SelectedY = Math.Clamp(SelectedY - step, 0.04, 0.96);
                UpdatePreviewLayout();
                e.Handled = true;
                break;
            case Key.Down:
                SelectedY = Math.Clamp(SelectedY + step, 0.04, 0.96);
                UpdatePreviewLayout();
                e.Handled = true;
                break;
        }
    }
}
