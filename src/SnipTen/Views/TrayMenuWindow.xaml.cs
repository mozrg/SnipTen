using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using SnipTen.Controls;
using SnipTen.Native;
using SnipTen.Services;
using MediaColor = System.Windows.Media.Color;
using WpfKeyEventArgs = System.Windows.Input.KeyEventArgs;

namespace SnipTen.Views;

public partial class TrayMenuWindow : Window
{
    private readonly Action<int> _onCapture;
    private readonly Action _onRecordVideo;
    private readonly Action _onRepeatLast;
    private readonly Action _onRuler;
    private readonly Action _onQrScan;
    private readonly Action _onHistory;
    private readonly Action _onOpenApp;
    private readonly Action _onOpenFolder;
    private readonly Action _onOpenSettings;
    private readonly Action _onRestartAsAdmin;
    private readonly Action _onExit;
    private readonly ActiveRecordingSessionView? _activeRecording;
    private readonly DispatcherTimer? _recTimer;
    private bool _blinkPhase;
    private bool _closed;

    public TrayMenuWindow(
        Action<int> onCapture,
        Action onRecordVideo,
        Action onRepeatLast,
        Action onRuler,
        Action onQrScan,
        Action onHistory,
        Action onOpenApp,
        Action onOpenFolder,
        Action onOpenSettings,
        Action onRestartAsAdmin,
        Action onExit,
        ActiveRecordingSessionView? activeRecording = null)
    {
        InitializeComponent();
        _onCapture = onCapture;
        _onRecordVideo = onRecordVideo;
        _onRepeatLast = onRepeatLast;
        _onRuler = onRuler;
        _onQrScan = onQrScan;
        _onHistory = onHistory;
        _onOpenApp = onOpenApp;
        _onOpenFolder = onOpenFolder;
        _onOpenSettings = onOpenSettings;
        _onRestartAsAdmin = onRestartAsAdmin;
        _onExit = onExit;
        _activeRecording = activeRecording;

        LogoImage.Source = TrayIconService.GetCachedWpfAppIcon(32);
        VersionText.Text = $"v{UpdateService.CurrentVersionString}";
        bool isAdmin = ElevationService.IsRunningAsAdmin;
        AdminBadge.Visibility = isAdmin ? Visibility.Visible : Visibility.Collapsed;
        BtnRestartAdmin.Visibility = isAdmin ? Visibility.Collapsed : Visibility.Visible;

        if (_activeRecording != null)
        {
            ActiveRecordingCard.Visibility = Visibility.Visible;
            BtnRecordVideo.Visibility = Visibility.Collapsed;
            RecFormatBadge.Text = _activeRecording.FormatBadge;
            RefreshRecordingCard();
            _recTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
            _recTimer.Tick += (_, _) => RefreshRecordingCard();
            _recTimer.Start();
        }

        Loaded += OnLoaded;
        Closed += (_, _) => _recTimer?.Stop();
    }

    private void RefreshRecordingCard()
    {
        if (_activeRecording == null) return;
        var el = _activeRecording.GetElapsed();
        RecTimerText.Text = el.TotalHours >= 1
            ? $"{(int)el.TotalHours:D2}:{el.Minutes:D2}:{el.Seconds:D2}"
            : $"{el.Minutes:D2}:{el.Seconds:D2}";

        bool paused = _activeRecording.IsPaused();
        _blinkPhase = !_blinkPhase;
        if (paused)
        {
            RecIndicatorDot.Fill = new SolidColorBrush(MediaColor.FromRgb(0xFF, 0xC8, 0x3D));
            RecIndicatorDot.Opacity = 1.0;
            if (TryFindResource("IconPlay") is Geometry playGeo) RecPauseGlyph.Data = playGeo;
            if (TryFindResource("VideoResume") is string resumeStr) RecPauseLabel.Text = resumeStr;
        }
        else
        {
            RecIndicatorDot.Fill = new SolidColorBrush(MediaColor.FromRgb(0xEF, 0x44, 0x44));
            RecIndicatorDot.Opacity = _blinkPhase ? 1.0 : 0.35;
            if (TryFindResource("IconPause") is Geometry pauseGeo) RecPauseGlyph.Data = pauseGeo;
            if (TryFindResource("VideoPause") is string pauseStr) RecPauseLabel.Text = pauseStr;
        }
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        PositionNearCursor();
        Activate();
        Focus();

        if (UiMotionSettings.AnimationsEnabled)
        {
            Opacity = 0;
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(130)) { EasingFunction = ease });
            SlideTransform.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(8, 0, TimeSpan.FromMilliseconds(140)) { EasingFunction = ease });
        }
        else
        {
            SlideTransform.Y = 0;
            Opacity = 1;
        }
    }

    private void PositionNearCursor()
    {
        NativeMethods.GetCursorPos(out var pt);
        var source = PresentationSource.FromVisual(this);
        double dpiX = source?.CompositionTarget?.TransformFromDevice.M11 ?? 1.0;
        double dpiY = source?.CompositionTarget?.TransformFromDevice.M22 ?? 1.0;

        double cursorX = pt.X * dpiX;
        double cursorY = pt.Y * dpiY;
        var work = SystemParameters.WorkArea;

        double left = cursorX - ActualWidth + 18;
        double top = cursorY - ActualHeight + 8;

        left = Math.Clamp(left, work.Left + 4, Math.Max(work.Left + 4, work.Right - ActualWidth - 4));
        top = Math.Clamp(top, work.Top + 4, Math.Max(work.Top + 4, work.Bottom - ActualHeight - 4));

        Left = left;
        Top = top;
    }

    private void CloseAndRun(Action action)
    {
        if (_closed) return;
        _closed = true;
        _recTimer?.Stop();
        Close();
        Dispatcher.BeginInvoke(action);
    }

    private void Window_Deactivated(object? sender, EventArgs e)
    {
        if (_closed) return;
        _closed = true;
        _recTimer?.Stop();
        Close();
    }

    private void Window_PreviewKeyDown(object sender, WpfKeyEventArgs e)
    {
        if (e.Key == Key.Escape && !_closed)
        {
            _closed = true;
            _recTimer?.Stop();
            Close();
            e.Handled = true;
        }
    }

    private void BtnRecPause_Click(object sender, RoutedEventArgs e)
    {
        _activeRecording?.TogglePauseResume();
        RefreshRecordingCard();
    }

    private void BtnRecStop_Click(object sender, RoutedEventArgs e)
    {
        if (_activeRecording != null)
            CloseAndRun(_activeRecording.StopAndSave);
    }

    private void BtnRecCancel_Click(object sender, RoutedEventArgs e)
    {
        if (_activeRecording != null)
            CloseAndRun(_activeRecording.Cancel);
    }

    private void BtnNewSnip_Click(object sender, RoutedEventArgs e) => CloseAndRun(() => _onCapture(0));
    private void BtnRecordVideo_Click(object sender, RoutedEventArgs e) => CloseAndRun(_onRecordVideo);
    private void BtnRepeatLast_Click(object sender, RoutedEventArgs e) => CloseAndRun(_onRepeatLast);
    private void BtnRuler_Click(object sender, RoutedEventArgs e) => CloseAndRun(_onRuler);
    private void BtnQrScan_Click(object sender, RoutedEventArgs e) => CloseAndRun(_onQrScan);
    private void BtnDelay3_Click(object sender, RoutedEventArgs e) => CloseAndRun(() => _onCapture(3));
    private void BtnDelay5_Click(object sender, RoutedEventArgs e) => CloseAndRun(() => _onCapture(5));
    private void BtnHistory_Click(object sender, RoutedEventArgs e) => CloseAndRun(_onHistory);
    private void BtnOpenApp_Click(object sender, RoutedEventArgs e) => CloseAndRun(_onOpenApp);
    private void BtnOpenFolder_Click(object sender, RoutedEventArgs e) => CloseAndRun(_onOpenFolder);
    private void BtnRestartAdmin_Click(object sender, RoutedEventArgs e) => CloseAndRun(_onRestartAsAdmin);
    private void BtnSettings_Click(object sender, RoutedEventArgs e) => CloseAndRun(_onOpenSettings);
    private void BtnExit_Click(object sender, RoutedEventArgs e) => CloseAndRun(_onExit);
}
