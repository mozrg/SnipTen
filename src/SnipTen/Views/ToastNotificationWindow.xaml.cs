using System.Windows;
using System.Windows.Input;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using SnipTen.Controls;
using SnipTen.Models;
using SnipTen.Services;

namespace SnipTen.Views;

public partial class ToastNotificationWindow : Window
{
    private readonly CaptureResult _result;
    private readonly LocalizationService _loc;
    private readonly Action<CaptureResult> _onOpenEditor;
    private readonly DispatcherTimer _countdownTimer;
    private int _remainingSeconds;
    private bool _closing;

    public ToastNotificationWindow(
        CaptureResult result,
        LocalizationService loc,
        int durationSeconds,
        Action<CaptureResult> onOpenEditor)
    {
        InitializeComponent();
        _result = result;
        _loc = loc;
        _onOpenEditor = onOpenEditor;
        _remainingSeconds = Math.Clamp(durationSeconds, 2, 30);

        AppIconImage.Source = TrayIconService.CreateWpfAppIcon(32);
        ThumbnailImage.Source = result.Image;
        ToastTitleText.Text = string.IsNullOrEmpty(result.AutoSavedPath)
            ? loc["ToastTitle"]
            : loc["ToastTitleSaved"];
        ToastSubtitleText.Text = loc["ToastSubtitle"];
        ToastMetaText.Text = $"{result.Image.PixelWidth} × {result.Image.PixelHeight} {loc["StatusPixels"]}";
        UpdateTimerText();

        _countdownTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _countdownTimer.Tick += CountdownTimer_Tick;

        Opacity = 0;
        Loaded += OnLoaded;
        Closed += (_, _) => _countdownTimer.Stop();
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        var workArea = SystemParameters.WorkArea;
        Left = workArea.Right - ActualWidth - 8;
        Top = workArea.Bottom - ActualHeight - 8;

        if (UiMotionSettings.AnimationsEnabled)
        {
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(220)) { EasingFunction = ease });
            SlideTransform.BeginAnimation(System.Windows.Media.TranslateTransform.XProperty,
                new DoubleAnimation(36, 0, TimeSpan.FromMilliseconds(240)) { EasingFunction = ease });
        }
        else
        {
            SlideTransform.X = 0;
            Opacity = 1;
        }

        _countdownTimer.Start();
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

    private void Window_MouseEnter(object sender, System.Windows.Input.MouseEventArgs e)
    {
        _countdownTimer.Stop();
        TimerBadge.Opacity = 0.65;
    }

    private void Window_MouseLeave(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (!_closing)
        {
            TimerBadge.Opacity = 1.0;
            _countdownTimer.Start();
        }
    }

    private void CardRoot_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        _countdownTimer.Stop();
        Close();
        _onOpenEditor(_result);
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
