using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace SnipTen.Installer;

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
            (sv.GetValue(StateProperty) as SmoothScrollState)?.Stop();
    }

    private static void OnPreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (sender is not ScrollViewer sv) return;
        if (sv.ScrollableHeight <= 0.5) return;

        var state = sv.GetValue(StateProperty) as SmoothScrollState;
        if (state == null) return;

        double step = -(e.Delta / 120.0) * 102.0;
        state.AddScrollDelta(step);
        e.Handled = true;
    }

    private sealed class SmoothScrollState : IDisposable
    {
        private readonly ScrollViewer _sv;
        private readonly Stopwatch _clock = new();
        private double _targetY;
        private double _lastFrameTime;
        private bool _isRunning;

        public SmoothScrollState(ScrollViewer sv) => _sv = sv;

        public void AddScrollDelta(double dy)
        {
            if (!_isRunning)
                _targetY = _sv.VerticalOffset;

            _targetY = Net48Compat.Clamp(_targetY + dy, 0, Math.Max(0, _sv.ScrollableHeight));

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
            double now = _clock.Elapsed.TotalSeconds;
            double dt = Net48Compat.Clamp(now - _lastFrameTime, 0.001, 0.05);
            _lastFrameTime = now;

            double factor = 1.0 - Math.Exp(-14.5 * dt);
            double curY = _sv.VerticalOffset;
            double diffY = _targetY - curY;

            if (Math.Abs(diffY) < 0.4)
            {
                _sv.ScrollToVerticalOffset(_targetY);
                Stop();
                return;
            }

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
