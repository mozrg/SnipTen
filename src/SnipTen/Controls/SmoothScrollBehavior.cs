using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace SnipTen.Controls;

public static class UiMotionSettings
{
    public static bool SmoothScrollingEnabled { get; set; } = true;
    public static bool AnimationsEnabled { get; set; } = true;
}

public static class SmoothScrollBehavior
{
    public static readonly DependencyProperty IsEnabledProperty =
        DependencyProperty.RegisterAttached(
            "IsEnabled",
            typeof(bool),
            typeof(SmoothScrollBehavior),
            new PropertyMetadata(false, OnIsEnabledChanged));

    public static bool GetIsEnabled(DependencyObject obj) => (bool)obj.GetValue(IsEnabledProperty);
    public static void SetIsEnabled(DependencyObject obj, bool value) => obj.SetValue(IsEnabledProperty, value);

    private static readonly DependencyProperty StateProperty =
        DependencyProperty.RegisterAttached(
            "State",
            typeof(SmoothScrollState),
            typeof(SmoothScrollBehavior),
            new PropertyMetadata(null));

    private static void OnIsEnabledChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not ScrollViewer sv) return;

        if ((bool)e.NewValue)
        {
            var state = new SmoothScrollState(sv);
            sv.SetValue(StateProperty, state);
            sv.PreviewMouseWheel += OnPreviewMouseWheel;
            sv.Unloaded += OnUnloaded;
        }
        else
        {
            sv.PreviewMouseWheel -= OnPreviewMouseWheel;
            sv.Unloaded -= OnUnloaded;
            (sv.GetValue(StateProperty) as SmoothScrollState)?.Dispose();
            sv.ClearValue(StateProperty);
        }
    }

    private static void OnUnloaded(object sender, RoutedEventArgs e)
    {
        if (sender is ScrollViewer sv)
        {
            (sv.GetValue(StateProperty) as SmoothScrollState)?.Stop();
        }
    }

    private static void OnPreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (!UiMotionSettings.SmoothScrollingEnabled) return;
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control)) return; // Let Ctrl+Wheel zoom cleanly
        if (sender is not ScrollViewer sv) return;

        bool horizontal = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)
            || (sv.ScrollableHeight <= 0.5 && sv.ScrollableWidth > 0.5);

        if (horizontal && sv.ScrollableWidth <= 0.5) return;
        if (!horizontal && sv.ScrollableHeight <= 0.5) return;

        var state = sv.GetValue(StateProperty) as SmoothScrollState;
        if (state == null) return;

        double step = -(e.Delta / 120.0) * 108.0;
        state.AddScrollDelta(horizontal ? step : 0, horizontal ? 0 : step);
        e.Handled = true;
    }

    private sealed class SmoothScrollState : IDisposable
    {
        private readonly ScrollViewer _sv;
        private readonly Stopwatch _clock = new();
        private double _targetX;
        private double _targetY;
        private double _lastFrameTime;
        private bool _isRunning;

        public SmoothScrollState(ScrollViewer sv)
        {
            _sv = sv;
        }

        public void AddScrollDelta(double dx, double dy)
        {
            if (!_isRunning)
            {
                _targetX = _sv.HorizontalOffset;
                _targetY = _sv.VerticalOffset;
            }

            _targetX = Math.Clamp(_targetX + dx, 0, Math.Max(0, _sv.ScrollableWidth));
            _targetY = Math.Clamp(_targetY + dy, 0, Math.Max(0, _sv.ScrollableHeight));

            if (!_isRunning)
            {
                _isRunning = true;
                _clock.Restart();
                _lastFrameTime = 0;
                CompositionTarget.Rendering += OnRenderFrame;
            }
        }

        private void OnRenderFrame(object? sender, EventArgs e)
        {
            if (!UiMotionSettings.SmoothScrollingEnabled)
            {
                _sv.ScrollToHorizontalOffset(_targetX);
                _sv.ScrollToVerticalOffset(_targetY);
                Stop();
                return;
            }

            double now = _clock.Elapsed.TotalSeconds;
            double dt = Math.Clamp(now - _lastFrameTime, 0.001, 0.05);
            _lastFrameTime = now;

            // Smooth critically-damped exponential interpolation (butter-smooth at 60/120/144Hz)
            double factor = 1.0 - Math.Exp(-14.5 * dt);

            double curX = _sv.HorizontalOffset;
            double curY = _sv.VerticalOffset;
            double diffX = _targetX - curX;
            double diffY = _targetY - curY;

            if (Math.Abs(diffX) < 0.4 && Math.Abs(diffY) < 0.4)
            {
                _sv.ScrollToHorizontalOffset(_targetX);
                _sv.ScrollToVerticalOffset(_targetY);
                Stop();
                return;
            }

            if (Math.Abs(diffX) >= 0.4)
                _sv.ScrollToHorizontalOffset(curX + diffX * factor);
            if (Math.Abs(diffY) >= 0.4)
                _sv.ScrollToVerticalOffset(curY + diffY * factor);
        }

        public void Stop()
        {
            if (!_isRunning) return;
            _isRunning = false;
            CompositionTarget.Rendering -= OnRenderFrame;
            _clock.Stop();
        }

        public void Dispose() => Stop();
    }
}

public static class ToggleSwitchAnimationBehavior
{
    public static readonly DependencyProperty IsEnabledProperty =
        DependencyProperty.RegisterAttached(
            "IsEnabled",
            typeof(bool),
            typeof(ToggleSwitchAnimationBehavior),
            new PropertyMetadata(false, OnIsEnabledChanged));

    public static bool GetIsEnabled(DependencyObject obj) => (bool)obj.GetValue(IsEnabledProperty);
    public static void SetIsEnabled(DependencyObject obj, bool value) => obj.SetValue(IsEnabledProperty, value);

    private static void OnIsEnabledChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not ToggleButton tb) return;

        if ((bool)e.NewValue)
        {
            tb.Loaded += OnLoaded;
            tb.IsVisibleChanged += OnIsVisibleChanged;
            tb.Checked += OnStateChanged;
            tb.Unchecked += OnStateChanged;
        }
        else
        {
            tb.Loaded -= OnLoaded;
            tb.IsVisibleChanged -= OnIsVisibleChanged;
            tb.Checked -= OnStateChanged;
            tb.Unchecked -= OnStateChanged;
        }
    }

    private static void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (sender is ToggleButton tb)
            SyncKnobWhenReady(tb);
    }

    private static void OnIsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (sender is ToggleButton tb && tb.IsVisible)
            SyncKnobWhenReady(tb);
    }

    private static void SyncKnobWhenReady(ToggleButton tb)
    {
        tb.ApplyTemplate();
        if (tb.Template?.FindName("KnobTransform", tb) is TranslateTransform)
        {
            UpdateKnobPosition(tb, animate: false);
        }
        else
        {
            tb.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, () =>
            {
                tb.ApplyTemplate();
                UpdateKnobPosition(tb, animate: false);
            });
        }
    }

    private static void OnStateChanged(object sender, RoutedEventArgs e)
    {
        if (sender is ToggleButton tb)
            UpdateKnobPosition(tb, animate: UiMotionSettings.AnimationsEnabled && tb.IsLoaded && tb.IsVisible);
    }

    private static void UpdateKnobPosition(ToggleButton tb, bool animate)
    {
        tb.ApplyTemplate();
        if (tb.Template?.FindName("KnobTransform", tb) is not TranslateTransform transform)
            return;

        double targetX = tb.IsChecked == true ? 21.0 : 0.0;

        if (!animate)
        {
            transform.BeginAnimation(TranslateTransform.XProperty, null);
            transform.X = targetX;
            return;
        }

        var anim = new DoubleAnimation
        {
            To = targetX,
            Duration = TimeSpan.FromMilliseconds(165),
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        transform.BeginAnimation(TranslateTransform.XProperty, anim);
    }
}
