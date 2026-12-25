using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using SnipTen.Controls;
using SnipTen.Native;
using SnipTen.Services;
using WpfKeyEventArgs = System.Windows.Input.KeyEventArgs;

namespace SnipTen.Views;

public partial class TrayMenuWindow : Window
{
    private readonly Action<int> _onCapture;
    private readonly Action _onRecordVideo;
    private readonly Action _onRepeatLast;
    private readonly Action _onRuler;
    private readonly Action _onQrScan;
    private readonly Action _onOpenApp;
    private readonly Action _onOpenFolder;
    private readonly Action _onOpenSettings;
    private readonly Action _onRestartAsAdmin;
    private readonly Action _onExit;
    private bool _closed;

    public TrayMenuWindow(
        Action<int> onCapture,
        Action onRecordVideo,
        Action onRepeatLast,
        Action onRuler,
        Action onQrScan,
        Action onOpenApp,
        Action onOpenFolder,
        Action onOpenSettings,
        Action onRestartAsAdmin,
        Action onExit)
    {
        InitializeComponent();
        _onCapture = onCapture;
        _onRecordVideo = onRecordVideo;
        _onRepeatLast = onRepeatLast;
        _onRuler = onRuler;
        _onQrScan = onQrScan;
        _onOpenApp = onOpenApp;
        _onOpenFolder = onOpenFolder;
        _onOpenSettings = onOpenSettings;
        _onRestartAsAdmin = onRestartAsAdmin;
        _onExit = onExit;

        LogoImage.Source = TrayIconService.GetCachedWpfAppIcon(32);
        VersionText.Text = $"v{UpdateService.CurrentVersionString}";
        bool isAdmin = ElevationService.IsRunningAsAdmin;
        AdminBadge.Visibility = isAdmin ? Visibility.Visible : Visibility.Collapsed;
        BtnRestartAdmin.Visibility = isAdmin ? Visibility.Collapsed : Visibility.Visible;

        Loaded += OnLoaded;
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
        Close();
        Dispatcher.BeginInvoke(action);
    }

    private void Window_Deactivated(object? sender, EventArgs e)
    {
        if (_closed) return;
        _closed = true;
        Close();
    }

    private void Window_PreviewKeyDown(object sender, WpfKeyEventArgs e)
    {
        if (e.Key == Key.Escape && !_closed)
        {
            _closed = true;
            Close();
            e.Handled = true;
        }
    }

    private void BtnNewSnip_Click(object sender, RoutedEventArgs e) => CloseAndRun(() => _onCapture(0));
    private void BtnRecordVideo_Click(object sender, RoutedEventArgs e) => CloseAndRun(_onRecordVideo);
    private void BtnRepeatLast_Click(object sender, RoutedEventArgs e) => CloseAndRun(_onRepeatLast);
    private void BtnRuler_Click(object sender, RoutedEventArgs e) => CloseAndRun(_onRuler);
    private void BtnQrScan_Click(object sender, RoutedEventArgs e) => CloseAndRun(_onQrScan);
    private void BtnDelay3_Click(object sender, RoutedEventArgs e) => CloseAndRun(() => _onCapture(3));
    private void BtnDelay5_Click(object sender, RoutedEventArgs e) => CloseAndRun(() => _onCapture(5));
    private void BtnOpenApp_Click(object sender, RoutedEventArgs e) => CloseAndRun(_onOpenApp);
    private void BtnOpenFolder_Click(object sender, RoutedEventArgs e) => CloseAndRun(_onOpenFolder);
    private void BtnRestartAdmin_Click(object sender, RoutedEventArgs e) => CloseAndRun(_onRestartAsAdmin);
    private void BtnSettings_Click(object sender, RoutedEventArgs e) => CloseAndRun(_onOpenSettings);
    private void BtnExit_Click(object sender, RoutedEventArgs e) => CloseAndRun(_onExit);
}
