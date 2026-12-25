using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using SnipTen.Native;
using SnipTen.Services;
using MediaColor = System.Windows.Media.Color;
using WpfBrushes = System.Windows.Media.Brushes;

namespace SnipTen.Views;

public partial class RecordingControlBarWindow : Window
{
    private readonly VideoRecordingService _recorder;
    private readonly VideoRecordingOptions _options;
    private readonly LocalizationService _loc;
    private readonly Action<VideoRecordingResult> _onCompleted;
    private readonly Action _onCancelled;
    private readonly DispatcherTimer _uiTimer;
    private readonly RecordingRegionFrameWindow? _frameWindow;
    private bool _finishing;
    private bool _blinkPhase;

    public RecordingControlBarWindow(
        VideoRecordingService recorder,
        VideoRecordingOptions options,
        LocalizationService loc,
        Action<VideoRecordingResult> onCompleted,
        Action onCancelled)
    {
        InitializeComponent();
        _recorder = recorder;
        _options = options;
        _loc = loc;
        _onCompleted = onCompleted;
        _onCancelled = onCancelled;

        FormatBadgeText.Text = options.Format == VideoOutputFormat.Gif
            ? $"GIF • {Math.Clamp(options.Fps, 10, 20)}"
            : $"{options.Format.ToString().ToUpperInvariant()} • {options.Fps}";

        if (options.ShowRecordingFrame)
        {
            _frameWindow = new RecordingRegionFrameWindow(
                options.PhysicalLeft, options.PhysicalTop, options.PhysicalWidth, options.PhysicalHeight);
        }

        _uiTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(450) };
        _uiTimer.Tick += UiTimer_Tick;

        SourceInitialized += OnSourceInitialized;
        Loaded += OnLoaded;
        Closed += OnClosed;
    }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd != IntPtr.Zero)
        {
            // Exclude the control bar from video capture (Windows 10 2004+) so it never appears inside the recording!
            NativeMethods.SetWindowDisplayAffinity(hwnd, NativeMethods.WDA_EXCLUDEFROMCAPTURE);
        }
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        PositionNearRecordingArea();
        _frameWindow?.Show();
        _uiTimer.Start();
    }

    private void PositionNearRecordingArea()
    {
        var source = PresentationSource.FromVisual(this);
        double scaleX = source?.CompositionTarget?.TransformFromDevice.M11 ?? 1.0;
        double scaleY = source?.CompositionTarget?.TransformFromDevice.M22 ?? 1.0;

        double recLeft = _options.PhysicalLeft * scaleX;
        double recTop = _options.PhysicalTop * scaleY;
        double recW = _options.PhysicalWidth * scaleX;
        double recH = _options.PhysicalHeight * scaleY;

        var work = SystemParameters.WorkArea;
        double x = recLeft + (recW - ActualWidth) * 0.5;
        double y = recTop + recH + 8;
        if (y + ActualHeight > work.Bottom - 4)
            y = recTop - ActualHeight - 8;
        if (y < work.Top + 4)
            y = work.Bottom - ActualHeight - 12;

        Left = Math.Clamp(x, work.Left + 6, Math.Max(work.Left + 6, work.Right - ActualWidth - 6));
        Top = Math.Clamp(y, work.Top + 6, Math.Max(work.Top + 6, work.Bottom - ActualHeight - 6));
    }

    private void UiTimer_Tick(object? sender, EventArgs e)
    {
        if (_finishing) return;
        var el = _recorder.Elapsed;
        TimerText.Text = el.TotalHours >= 1
            ? $"{(int)el.TotalHours:D2}:{el.Minutes:D2}:{el.Seconds:D2}"
            : $"{el.Minutes:D2}:{el.Seconds:D2}";

        _blinkPhase = !_blinkPhase;
        if (_recorder.IsPaused)
        {
            RecDot.Fill = new SolidColorBrush(MediaColor.FromRgb(0xFF, 0xC8, 0x3D));
            RecDot.Opacity = 1.0;
        }
        else
        {
            RecDot.Fill = new SolidColorBrush(MediaColor.FromRgb(0xEF, 0x44, 0x44));
            RecDot.Opacity = _blinkPhase ? 1.0 : 0.35;
        }
    }

    private void BtnPauseResume_Click(object sender, RoutedEventArgs e)
    {
        if (_finishing) return;
        if (_recorder.IsPaused)
        {
            _recorder.Resume();
            if (TryFindResource("IconPause") is Geometry pauseGeo)
                PausePlayGlyph.Data = pauseGeo;
            BtnPauseResume.ToolTip = _loc["VideoPause"];
            _frameWindow?.SetPausedVisual(false);
        }
        else
        {
            _recorder.Pause();
            if (TryFindResource("IconPlay") is Geometry playGeo)
                PausePlayGlyph.Data = playGeo;
            BtnPauseResume.ToolTip = _loc["VideoResume"];
            _frameWindow?.SetPausedVisual(true);
        }
    }

    public async void TriggerStopAndSave()
    {
        if (_finishing) return;
        _finishing = true;
        _uiTimer.Stop();
        BtnStop.IsEnabled = false;
        BtnPauseResume.IsEnabled = false;
        BtnCancel.IsEnabled = false;
        StopLabel.Text = _loc["VideoFinalizing"];
        RecDot.Fill = new SolidColorBrush(MediaColor.FromRgb(0x60, 0xCD, 0xFF));
        RecDot.Opacity = 1.0;

        try { _frameWindow?.Close(); } catch { }

        var result = await _recorder.StopAndFinalizeAsync();
        Close();
        _onCompleted(result);
    }

    private void BtnStop_Click(object sender, RoutedEventArgs e) => TriggerStopAndSave();

    private void BtnCancel_Click(object sender, RoutedEventArgs e)
    {
        if (_finishing) return;
        _finishing = true;
        _uiTimer.Stop();
        try { _frameWindow?.Close(); } catch { }
        _recorder.Cancel();
        Close();
        _onCancelled();
    }

    private void Window_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed)
        {
            try { DragMove(); } catch { }
        }
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        _uiTimer.Stop();
        try { _frameWindow?.Close(); } catch { }
        if (!_finishing)
        {
            _finishing = true;
            _recorder.Cancel();
            _onCancelled();
        }
    }
}

/// <summary>
/// Transparent click-through topmost frame around the active video recording region.
/// Excluded from video capture via WDA_EXCLUDEFROMCAPTURE so the red outline never appears in the saved video.
/// </summary>
internal sealed class RecordingRegionFrameWindow : Window
{
    private readonly int _physLeft;
    private readonly int _physTop;
    private readonly int _physWidth;
    private readonly int _physHeight;
    private readonly Border _border;

    public RecordingRegionFrameWindow(int physLeft, int physTop, int physWidth, int physHeight)
    {
        _physLeft = physLeft;
        _physTop = physTop;
        _physWidth = physWidth;
        _physHeight = physHeight;

        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = WpfBrushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Topmost = true;
        IsHitTestVisible = false;
        Focusable = false;
        ShowActivated = false;

        _border = new Border
        {
            BorderBrush = new SolidColorBrush(MediaColor.FromRgb(0xEF, 0x44, 0x44)),
            BorderThickness = new Thickness(2),
            Background = WpfBrushes.Transparent,
            IsHitTestVisible = false
        };
        Content = _border;

        SourceInitialized += OnSourceInitialized;
    }

    public void SetPausedVisual(bool paused)
    {
        _border.BorderBrush = paused
            ? new SolidColorBrush(MediaColor.FromRgb(0xFF, 0xC8, 0x3D))
            : new SolidColorBrush(MediaColor.FromRgb(0xEF, 0x44, 0x44));
    }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero) return;

        int ex = NativeMethods.GetWindowLong(hwnd, NativeMethods.GWL_EXSTYLE);
        NativeMethods.SetWindowLong(hwnd, NativeMethods.GWL_EXSTYLE,
            ex | NativeMethods.WS_EX_TRANSPARENT | NativeMethods.WS_EX_TOOLWINDOW | NativeMethods.WS_EX_NOACTIVATE);

        NativeMethods.SetWindowDisplayAffinity(hwnd, NativeMethods.WDA_EXCLUDEFROMCAPTURE);

        // Place frame 2px outside the recorded region in exact physical coordinates
        NativeMethods.SetWindowPos(
            hwnd,
            NativeMethods.HWND_TOPMOST,
            _physLeft - 2,
            _physTop - 2,
            _physWidth + 4,
            _physHeight + 4,
            NativeMethods.SWP_NOACTIVATE | NativeMethods.SWP_SHOWWINDOW);
    }
}
