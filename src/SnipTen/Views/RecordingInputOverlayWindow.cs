using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;
using SnipTen.Native;
using MediaColor = System.Windows.Media.Color;
using WpfBrushes = System.Windows.Media.Brushes;

namespace SnipTen.Views;

/// <summary>
/// Lightweight click-through overlay shown ONLY during active video recording when
/// "Highlight mouse clicks" or "Show keystrokes" is enabled (both OFF by default).
/// Intentionally NOT excluded from capture (no WDA_EXCLUDEFROMCAPTURE) so visual feedback
/// is cleanly recorded into tutorial / demo videos. Installs WH_MOUSE_LL only while open.
/// </summary>
internal sealed class RecordingInputOverlayWindow : Window
{
    private readonly int _physLeft;
    private readonly int _physTop;
    private readonly int _physWidth;
    private readonly int _physHeight;
    private readonly bool _highlightClicks;
    private readonly bool _showKeystrokes;
    private readonly GlobalKeyboardHook? _keyboardHook;

    private readonly Canvas _clickCanvas;
    private readonly Border _keyBadge;
    private readonly TextBlock _keyText;
    private readonly DispatcherTimer _keyHideTimer;

    private NativeMethods.LowLevelMouseProc? _mouseProc;
    private IntPtr _mouseHookId = IntPtr.Zero;
    private double _invScaleX = 1.0;
    private double _invScaleY = 1.0;

    public RecordingInputOverlayWindow(
        int physLeft,
        int physTop,
        int physWidth,
        int physHeight,
        bool highlightClicks,
        bool showKeystrokes,
        GlobalKeyboardHook? keyboardHook)
    {
        _physLeft = physLeft;
        _physTop = physTop;
        _physWidth = physWidth;
        _physHeight = physHeight;
        _highlightClicks = highlightClicks;
        _showKeystrokes = showKeystrokes;
        _keyboardHook = keyboardHook;

        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = WpfBrushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        IsHitTestVisible = false;

        var root = new Grid { IsHitTestVisible = false };
        _clickCanvas = new Canvas { IsHitTestVisible = false, ClipToBounds = true };
        root.Children.Add(_clickCanvas);

        _keyText = new TextBlock
        {
            Foreground = WpfBrushes.White,
            FontFamily = new System.Windows.Media.FontFamily("Segoe UI Semibold"),
            FontSize = 16,
            VerticalAlignment = VerticalAlignment.Center
        };
        _keyBadge = new Border
        {
            Background = new SolidColorBrush(MediaColor.FromArgb(0xDC, 0x16, 0x18, 0x1F)),
            BorderBrush = new SolidColorBrush(MediaColor.FromArgb(0x66, 0x60, 0xCD, 0xFF)),
            BorderThickness = new Thickness(1.2),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(16, 8, 16, 8),
            HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(0, 0, 0, 28),
            Opacity = 0,
            IsHitTestVisible = false,
            Child = _keyText
        };
        root.Children.Add(_keyBadge);
        Content = root;

        _keyHideTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1350) };
        _keyHideTimer.Tick += (_, _) =>
        {
            _keyHideTimer.Stop();
            var fade = new DoubleAnimation(0, TimeSpan.FromMilliseconds(220));
            _keyBadge.BeginAnimation(OpacityProperty, fade);
        };

        SourceInitialized += OnSourceInitialized;
        Loaded += OnLoaded;
        Closed += OnClosed;
    }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero) return;

        int ex = NativeMethods.GetWindowLong(hwnd, NativeMethods.GWL_EXSTYLE);
        NativeMethods.SetWindowLong(
            hwnd,
            NativeMethods.GWL_EXSTYLE,
            ex | NativeMethods.WS_EX_TRANSPARENT | NativeMethods.WS_EX_TOOLWINDOW | NativeMethods.WS_EX_NOACTIVATE);

        NativeMethods.SetWindowPos(
            hwnd,
            NativeMethods.HWND_TOPMOST,
            _physLeft,
            _physTop,
            _physWidth,
            _physHeight,
            NativeMethods.SWP_NOACTIVATE | NativeMethods.SWP_SHOWWINDOW);
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        var src = PresentationSource.FromVisual(this);
        if (src?.CompositionTarget != null)
        {
            _invScaleX = src.CompositionTarget.TransformFromDevice.M11;
            _invScaleY = src.CompositionTarget.TransformFromDevice.M22;
        }

        if (_highlightClicks)
            InstallMouseHook();

        if (_showKeystrokes && _keyboardHook != null)
            _keyboardHook.KeystrokeMonitor = ShowKeystroke;
    }

    private void InstallMouseHook()
    {
        if (_mouseHookId != IntPtr.Zero) return;
        _mouseProc = MouseHookCallback;
        using var curProc = Process.GetCurrentProcess();
        using var curMod = curProc.MainModule;
        var hMod = NativeMethods.GetModuleHandle(curMod?.ModuleName);
        _mouseHookId = NativeMethods.SetWindowsHookEx(NativeMethods.WH_MOUSE_LL, _mouseProc, hMod, 0);
    }

    private IntPtr MouseHookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0)
        {
            int msg = wParam.ToInt32();
            if (msg is NativeMethods.WM_LBUTTONDOWN or NativeMethods.WM_RBUTTONDOWN or NativeMethods.WM_MBUTTONDOWN)
            {
                var info = Marshal.PtrToStructure<NativeMethods.MSLLHOOKSTRUCT>(lParam);
                int px = info.pt.X;
                int py = info.pt.Y;
                if (px >= _physLeft && px <= _physLeft + _physWidth &&
                    py >= _physTop && py <= _physTop + _physHeight)
                {
                    MediaColor ringColor = msg switch
                    {
                        NativeMethods.WM_RBUTTONDOWN => MediaColor.FromRgb(0xFF, 0xC8, 0x3D),
                        NativeMethods.WM_MBUTTONDOWN => MediaColor.FromRgb(0xA8, 0x55, 0xF7),
                        _ => MediaColor.FromRgb(0x60, 0xCD, 0xFF)
                    };
                    double lx = (px - _physLeft) * _invScaleX;
                    double ly = (py - _physTop) * _invScaleY;
                    Dispatcher.BeginInvoke(() => SpawnClickRipple(lx, ly, ringColor));
                }
            }
        }
        return NativeMethods.CallNextHookEx(_mouseHookId, nCode, wParam, lParam);
    }

    private void SpawnClickRipple(double x, double y, MediaColor color)
    {
        const double size = 44;
        var scale = new ScaleTransform(0.35, 0.35);
        var ellipse = new Ellipse
        {
            Width = size,
            Height = size,
            Stroke = new SolidColorBrush(color),
            StrokeThickness = 3.0,
            Fill = new SolidColorBrush(MediaColor.FromArgb(0x38, color.R, color.G, color.B)),
            RenderTransformOrigin = new System.Windows.Point(0.5, 0.5),
            RenderTransform = scale,
            IsHitTestVisible = false
        };

        Canvas.SetLeft(ellipse, x - size * 0.5);
        Canvas.SetTop(ellipse, y - size * 0.5);
        _clickCanvas.Children.Add(ellipse);

        var dur = TimeSpan.FromMilliseconds(380);
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.35, 1.35, dur) { EasingFunction = ease });
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.35, 1.35, dur) { EasingFunction = ease });

        var fade = new DoubleAnimation(0.95, 0, dur);
        fade.Completed += (_, _) => _clickCanvas.Children.Remove(ellipse);
        ellipse.BeginAnimation(OpacityProperty, fade);
    }

    private void ShowKeystroke(string label)
    {
        if (!_showKeystrokes) return;
        _keyText.Text = label;
        _keyBadge.BeginAnimation(OpacityProperty, null);
        _keyBadge.Opacity = 1.0;
        _keyHideTimer.Stop();
        _keyHideTimer.Start();
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        _keyHideTimer.Stop();
        if (_keyboardHook != null && _keyboardHook.KeystrokeMonitor == ShowKeystroke)
            _keyboardHook.KeystrokeMonitor = null;

        if (_mouseHookId != IntPtr.Zero)
        {
            NativeMethods.UnhookWindowsHookEx(_mouseHookId);
            _mouseHookId = IntPtr.Zero;
        }
        _mouseProc = null;
    }
}
