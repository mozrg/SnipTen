using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using SnipTen.Controls;
using SnipTen.Models;
using SnipTen.Native;
using SnipTen.Services;
using WpfMouseButtonEventArgs = System.Windows.Input.MouseButtonEventArgs;
using WpfMouseEventArgs = System.Windows.Input.MouseEventArgs;
using WpfPoint = System.Windows.Point;

namespace SnipTen.Views;

public partial class ToastNotificationWindow : Window
{
    private CaptureResult? _result;
    private readonly string? _videoFilePath;
    private readonly LocalizationService _loc;
    private readonly Action<CaptureResult> _onOpenEditor;
    private readonly Action<BitmapSource>? _onPinImage;
    private readonly Action<string>? _onTrimVideo;
    private readonly Action<string>? _onCompressVideo;
    private readonly bool _excludeFromCapture;
    private readonly DispatcherTimer _countdownTimer;
    private int _remainingSeconds;
    private bool _closing;
    private bool _mouseDownOnCard;
    private bool _dragTriggered;
    private WpfPoint _dragStartPt;

    public ToastNotificationWindow(
        CaptureResult result,
        LocalizationService loc,
        int durationSeconds,
        Action<CaptureResult> onOpenEditor,
        Action<BitmapSource>? onPinImage = null)
    {
        InitializeComponent();
        _result = result;
        _loc = loc;
        _onOpenEditor = onOpenEditor;
        _onPinImage = onPinImage;
        _remainingSeconds = Math.Clamp(durationSeconds, 1, 120);

        AppIconImage.Source = TrayIconService.GetCachedWpfAppIcon(32);
        ThumbnailImage.Source = CreateCompactThumbnail(result.Image);
        ToastTitleText.Text = string.IsNullOrEmpty(result.AutoSavedPath)
            ? loc["ToastTitle"]
            : loc["ToastTitleSaved"];
        ToastSubtitleText.Text = loc["ToastSubtitle"];
        ToastMetaText.Text = $"{result.Image.PixelWidth} × {result.Image.PixelHeight} {loc["StatusPixels"]} • {loc["ToastDragHint"]}";
        UpdateTimerText();

        _countdownTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _countdownTimer.Tick += CountdownTimer_Tick;

        Opacity = 0;
        Loaded += OnLoaded;
        Closed += OnClosed;
    }

    public ToastNotificationWindow(
        string savedVideoPath,
        TimeSpan duration,
        LocalizationService loc,
        int durationSeconds,
        Action<string>? onTrimVideo = null,
        Action<string>? onCompressVideo = null)
    {
        InitializeComponent();
        _videoFilePath = savedVideoPath;
        _loc = loc;
        _onOpenEditor = _ => { };
        _onTrimVideo = onTrimVideo;
        _onCompressVideo = onCompressVideo;
        _remainingSeconds = Math.Clamp(durationSeconds, 1, 120);

        AppIconImage.Source = TrayIconService.GetCachedWpfAppIcon(32);
        ThumbnailImage.Source = TrayIconService.GetCachedWpfAppIcon(64);
        BtnPin.Visibility = Visibility.Collapsed;
        ToastTitleText.Text = loc["VideoToastTitle"];
        ToastSubtitleText.Text = loc["VideoToastSubtitle"];
        string durStr = duration.TotalHours >= 1
            ? $"{(int)duration.TotalHours:D2}:{duration.Minutes:D2}:{duration.Seconds:D2}"
            : $"{duration.Minutes:D2}:{duration.Seconds:D2}";
        ToastMetaText.Text = $"{System.IO.Path.GetFileName(savedVideoPath)} • {durStr}";

        bool addonInstalled = VideoAddonService.IsInstalled();
        VideoActionButtonsPanel.Visibility = Visibility.Visible;
        BtnToastTrim.IsEnabled = addonInstalled && onTrimVideo != null;
        BtnToastCompress.IsEnabled = addonInstalled && onCompressVideo != null;
        if (!addonInstalled)
        {
            BtnToastTrim.Opacity = 0.45;
            BtnToastCompress.Opacity = 0.45;
        }
        UpdateTimerText();

        _countdownTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _countdownTimer.Tick += CountdownTimer_Tick;

        Opacity = 0;
        Loaded += OnLoaded;
        Closed += OnClosed;
    }

    /// <summary>
    /// Compact notification shown when video recording starts (excluded from screen capture via WDA_EXCLUDEFROMCAPTURE
    /// so the toast never leaks into the recorded video!).
    /// </summary>
    public static ToastNotificationWindow CreateRecordingStartedToast(
        string title,
        string subtitle,
        string meta,
        LocalizationService loc,
        int durationSeconds = 3)
    {
        return new ToastNotificationWindow(title, subtitle, meta, loc, durationSeconds, excludeFromCapture: true);
    }

    private ToastNotificationWindow(
        string title,
        string subtitle,
        string meta,
        LocalizationService loc,
        int durationSeconds,
        bool excludeFromCapture)
    {
        InitializeComponent();
        _loc = loc;
        _onOpenEditor = _ => { };
        _excludeFromCapture = excludeFromCapture;
        _remainingSeconds = Math.Clamp(durationSeconds, 1, 30);

        AppIconImage.Source = TrayIconService.GetCachedWpfAppIcon(32);
        ThumbnailImage.Source = TrayIconService.GetCachedWpfAppIcon(64);
        BtnPin.Visibility = Visibility.Collapsed;
        ToastTitleText.Text = title;
        ToastSubtitleText.Text = subtitle;
        ToastMetaText.Text = meta;
        UpdateTimerText();

        _countdownTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _countdownTimer.Tick += CountdownTimer_Tick;

        Opacity = 0;
        if (_excludeFromCapture)
        {
            SourceInitialized += (_, _) =>
            {
                var hwnd = new WindowInteropHelper(this).Handle;
                if (hwnd != IntPtr.Zero)
                    NativeMethods.SetWindowDisplayAffinity(hwnd, NativeMethods.WDA_EXCLUDEFROMCAPTURE);
            };
        }
        Loaded += OnLoaded;
        Closed += OnClosed;
    }

    private static BitmapSource CreateCompactThumbnail(BitmapSource source)
    {
        int maxDim = Math.Max(source.PixelWidth, source.PixelHeight);
        if (maxDim <= 220) return source;
        double scale = 220.0 / maxDim;
        var scaled = new TransformedBitmap(source, new ScaleTransform(scale, scale));
        return ScreenCaptureService.NormalizeTo96DpiBgra32(scaled);
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        var workArea = SystemParameters.WorkArea;
        Left = workArea.Right - ActualWidth - 8;
        Top = workArea.Bottom - ActualHeight - 8;

        // Re-assert topmost without stealing focus so toast shows reliably over borderless fullscreen windows
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd != IntPtr.Zero)
        {
            if (_excludeFromCapture)
                NativeMethods.SetWindowDisplayAffinity(hwnd, NativeMethods.WDA_EXCLUDEFROMCAPTURE);
            NativeMethods.SetWindowPos(
                hwnd,
                NativeMethods.HWND_TOPMOST,
                0, 0, 0, 0,
                NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOACTIVATE | NativeMethods.SWP_SHOWWINDOW);
        }

        if (UiMotionSettings.AnimationsEnabled)
        {
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(220)) { EasingFunction = ease });
            SlideTransform.BeginAnimation(TranslateTransform.XProperty,
                new DoubleAnimation(36, 0, TimeSpan.FromMilliseconds(240)) { EasingFunction = ease });
        }
        else
        {
            SlideTransform.X = 0;
            Opacity = 1;
        }

        _countdownTimer.Start();
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        _countdownTimer.Stop();
        ThumbnailImage.Source = null;
        _result = null;
        MemoryOptimizer.TrimMemoryDelayed(350, aggressive: true);
    }

    private void CountdownTimer_Tick(object? sender, EventArgs e)
    {
        if (_closing) return;
        _remainingSeconds--;
        if (_remainingSeconds <= 0)
        {
            _remainingSeconds = 0;
            UpdateTimerText();
            DismissAnimated();
            return;
        }
        UpdateTimerText();
    }

    private void UpdateTimerText()
    {
        TimerText.Text = $"{_remainingSeconds} {_loc["CountdownSec"]}";
    }

    private void Window_MouseEnter(object sender, WpfMouseEventArgs e)
    {
        _countdownTimer.Stop();
        TimerBadge.Opacity = 0.65;
    }

    private void Window_MouseLeave(object sender, WpfMouseEventArgs e)
    {
        _mouseDownOnCard = false;
        if (!_closing)
        {
            TimerBadge.Opacity = 1.0;
            _countdownTimer.Start();
        }
    }

    private void CardRoot_MouseLeftButtonDown(object sender, WpfMouseButtonEventArgs e)
    {
        _mouseDownOnCard = true;
        _dragTriggered = false;
        _dragStartPt = e.GetPosition(this);
    }

    private void CardRoot_MouseMove(object sender, WpfMouseEventArgs e)
    {
        if (!_mouseDownOnCard || e.LeftButton != MouseButtonState.Pressed || _result == null) return;
        var pos = e.GetPosition(this);
        if (Math.Abs(pos.X - _dragStartPt.X) > 7 || Math.Abs(pos.Y - _dragStartPt.Y) > 7)
        {
            _mouseDownOnCard = false;
            _dragTriggered = true;
            _countdownTimer.Stop();
            DragOutService.StartImageDrag(CardRoot, _result.Image, _result.AutoSavedPath);
            if (!_closing)
                _countdownTimer.Start();
        }
    }

    private void CardRoot_MouseLeftButtonUp(object sender, WpfMouseButtonEventArgs e)
    {
        bool wasClick = _mouseDownOnCard && !_dragTriggered;
        _mouseDownOnCard = false;
        if (!wasClick) return;

        if (!string.IsNullOrWhiteSpace(_videoFilePath))
        {
            string path = _videoFilePath;
            _countdownTimer.Stop();
            Close();
            if (UpdateService.IsSafeMediaFileToOpen(path))
            {
                try
                {
                    System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(path) { UseShellExecute = true });
                }
                catch { }
            }
            return;
        }

        if (_result == null)
        {
            DismissAnimated();
            return;
        }

        var res = _result;
        _countdownTimer.Stop();
        Close();
        _onOpenEditor(res);
    }

    private void BtnPin_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (_result == null || _onPinImage == null) return;
        var img = _result.Image;
        _countdownTimer.Stop();
        Close();
        _onPinImage(img);
    }

    private void BtnToastTrim_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (string.IsNullOrWhiteSpace(_videoFilePath) || _onTrimVideo == null) return;
        string path = _videoFilePath;
        _countdownTimer.Stop();
        Close();
        _onTrimVideo(path);
    }

    private void BtnToastCompress_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (string.IsNullOrWhiteSpace(_videoFilePath) || _onCompressVideo == null) return;
        string path = _videoFilePath;
        _countdownTimer.Stop();
        Close();
        _onCompressVideo(path);
    }

    private void BtnDismiss_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        DismissAnimated();
    }

    private void DismissAnimated()
    {
        if (_closing) return;
        _closing = true;
        _countdownTimer.Stop();

        if (UiMotionSettings.AnimationsEnabled)
        {
            var fade = new DoubleAnimation(Opacity, 0, TimeSpan.FromMilliseconds(200));
            fade.Completed += (_, _) => Close();
            BeginAnimation(OpacityProperty, fade);
        }
        else
        {
            Close();
        }
    }
}
