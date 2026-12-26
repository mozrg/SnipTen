using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using ComboBox = System.Windows.Controls.ComboBox;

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

        if (IsInsideScrollableDescendantScrollViewer(sv, e.OriginalSource as DependencyObject))
            return;

        ComboBoxPopupBehavior.CloseOpenComboBoxesInside(sv);

        if (sv.ScrollableHeight <= 0.5) return;

        var state = sv.GetValue(StateProperty) as SmoothScrollState;
        if (state == null) return;

        double step = -(e.Delta / 120.0) * 102.0;
        state.AddScrollDelta(step);
        e.Handled = true;
    }

    private static bool IsInsideScrollableDescendantScrollViewer(ScrollViewer outer, DependencyObject? source)
    {
        var cur = source;
        while (cur != null && !ReferenceEquals(cur, outer))
        {
            if (cur is ScrollViewer inner && !ReferenceEquals(inner, outer))
            {
                if (inner.ScrollableHeight > 0.5 || inner.ScrollableWidth > 0.5)
                    return true;
            }
            cur = GetParentObject(cur);
        }
        return false;
    }

    internal static DependencyObject? GetParentObject(DependencyObject obj)
    {
        if (obj is Visual)
        {
            var vp = VisualTreeHelper.GetParent(obj);
            if (vp != null) return vp;
        }
        if (obj is FrameworkElement fe)
            return fe.Parent ?? LogicalTreeHelper.GetParent(fe);
        if (obj is FrameworkContentElement fce)
            return fce.Parent ?? LogicalTreeHelper.GetParent(fce);
        return LogicalTreeHelper.GetParent(obj);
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

public static class ComboBoxPopupBehavior
{
    public static readonly DependencyProperty AutoCloseOnScrollProperty =
        DependencyProperty.RegisterAttached(
            "AutoCloseOnScroll",
            typeof(bool),
            typeof(ComboBoxPopupBehavior),
            new PropertyMetadata(false, OnAutoCloseOnScrollChanged));

    public static bool GetAutoCloseOnScroll(DependencyObject obj) => (bool)obj.GetValue(AutoCloseOnScrollProperty);
    public static void SetAutoCloseOnScroll(DependencyObject obj, bool value) => obj.SetValue(AutoCloseOnScrollProperty, value);

    private static readonly DependencyProperty CleanupActionProperty =
        DependencyProperty.RegisterAttached(
            "CleanupAction",
            typeof(Action),
            typeof(ComboBoxPopupBehavior),
            new PropertyMetadata(null));

    private static readonly System.Collections.Generic.HashSet<ComboBox> OpenComboBoxes = new System.Collections.Generic.HashSet<ComboBox>();

    private static void OnAutoCloseOnScrollChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not ComboBox cb) return;

        if ((bool)e.NewValue)
        {
            cb.DropDownOpened += OnDropDownOpened;
            cb.DropDownClosed += OnDropDownClosed;
            cb.Unloaded += OnComboUnloaded;
        }
        else
        {
            cb.DropDownOpened -= OnDropDownOpened;
            cb.DropDownClosed -= OnDropDownClosed;
            cb.Unloaded -= OnComboUnloaded;
            Detach(cb);
        }
    }

    public static void CloseOpenComboBoxesInside(ScrollViewer ancestor)
    {
        if (OpenComboBoxes.Count == 0) return;

        System.Collections.Generic.List<ComboBox>? toClose = null;
        foreach (var cb in OpenComboBoxes)
        {
            if (IsDescendantOf(cb, ancestor))
            {
                if (toClose == null) toClose = new System.Collections.Generic.List<ComboBox>();
                toClose.Add(cb);
            }
        }

        if (toClose == null) return;
        foreach (var cb in toClose)
        {
            cb.IsDropDownOpen = false;
        }
    }

    private static void OnDropDownOpened(object? sender, EventArgs e)
    {
        if (sender is not ComboBox cb) return;
        Detach(cb);
        OpenComboBoxes.Add(cb);

        var scrollViewers = new System.Collections.Generic.List<ScrollViewer>();
        var cur = SmoothScrollBehavior.GetParentObject(cb);
        while (cur != null)
        {
            if (cur is ScrollViewer sv)
                scrollViewers.Add(sv);
            cur = SmoothScrollBehavior.GetParentObject(cur);
        }

        Window? ownerWindow = Window.GetWindow(cb);

        void CloseDropDown()
        {
            if (cb.IsDropDownOpen)
                cb.IsDropDownOpen = false;
        }

        ScrollChangedEventHandler onScrollChanged = (_, args) =>
        {
            if (Math.Abs(args.VerticalChange) > 0.01 || Math.Abs(args.HorizontalChange) > 0.01)
                CloseDropDown();
        };

        EventHandler onWindowMovedOrDeactivated = (_, _) => CloseDropDown();
        SizeChangedEventHandler onWindowResized = (_, _) => CloseDropDown();

        foreach (var sv in scrollViewers)
            sv.ScrollChanged += onScrollChanged;

        if (ownerWindow != null)
        {
            ownerWindow.LocationChanged += onWindowMovedOrDeactivated;
            ownerWindow.Deactivated += onWindowMovedOrDeactivated;
            ownerWindow.SizeChanged += onWindowResized;
        }

        Action cleanup = () =>
        {
            OpenComboBoxes.Remove(cb);
            foreach (var sv in scrollViewers)
                sv.ScrollChanged -= onScrollChanged;
            if (ownerWindow != null)
            {
                ownerWindow.LocationChanged -= onWindowMovedOrDeactivated;
                ownerWindow.Deactivated -= onWindowMovedOrDeactivated;
                ownerWindow.SizeChanged -= onWindowResized;
            }
        };

        cb.SetValue(CleanupActionProperty, cleanup);
    }

    private static void OnDropDownClosed(object? sender, EventArgs e)
    {
        if (sender is ComboBox cb) Detach(cb);
    }

    private static void OnComboUnloaded(object sender, RoutedEventArgs e)
    {
        if (sender is ComboBox cb) Detach(cb);
    }

    private static void Detach(ComboBox cb)
    {
        if (cb.GetValue(CleanupActionProperty) is Action cleanup)
        {
            cb.ClearValue(CleanupActionProperty);
            cleanup();
        }
        else
        {
            OpenComboBoxes.Remove(cb);
        }
    }

    private static bool IsDescendantOf(DependencyObject child, DependencyObject ancestor)
    {
        var cur = SmoothScrollBehavior.GetParentObject(child);
        while (cur != null)
        {
            if (ReferenceEquals(cur, ancestor)) return true;
            cur = SmoothScrollBehavior.GetParentObject(cur);
        }
        return false;
    }
}
