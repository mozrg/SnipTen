using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using SnipTen.Controls;
using SnipTen.Models;
using SnipTen.Native;
using SnipTen.Services;
using MediaColor = System.Windows.Media.Color;
using WpfKeyEventArgs = System.Windows.Input.KeyEventArgs;

namespace SnipTen.Views;

public partial class TrayMenuWindow : Window
{
    private readonly Action<int> _onCapture;
    private readonly Action _onScrollingCapture;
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
    private readonly DispatcherTimer _outsideDismissTimer;
    private readonly long _openedTick;

    private IntPtr _mouseHook = IntPtr.Zero;
    private NativeMethods.LowLevelMouseProc? _mouseProc;
    private IntPtr _hwnd = IntPtr.Zero;
    private bool _prevMouseDown;
    private bool _wasForeground;
    private bool _blinkPhase;
    private bool _closed;

    public TrayMenuWindow(
        Action<int> onCapture,
        Action onScrollingCapture,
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
        ActiveRecordingSessionView? activeRecording = null,
        AppSettings? settings = null)
    {
        InitializeComponent();
        _onCapture = onCapture;
        _onScrollingCapture = onScrollingCapture;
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
        _openedTick = Environment.TickCount64;

        LogoImage.Source = TrayIconService.GetCachedWpfAppIcon(32);
        VersionText.Text = $"v{UpdateService.CurrentVersionString}";
        bool isAdmin = ElevationService.IsRunningAsAdmin;
        AdminBadge.Visibility = isAdmin ? Visibility.Visible : Visibility.Collapsed;

        ApplyTrayCustomization(settings, isAdmin);

        if (_activeRecording != null)
        {
            ActiveRecordingCard.Visibility = Visibility.Visible;
            BtnRecordVideo.Visibility = Visibility.Collapsed;
            DividerAfterHeader.Visibility = Visibility.Visible;
            RecFormatBadge.Text = _activeRecording.FormatBadge;
            RefreshRecordingCard();
            _recTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
            _recTimer.Tick += (_, _) => RefreshRecordingCard();
            _recTimer.Start();
        }

        // Cross-UIPI outside-click & Escape watcher (ONLY active during the brief time the tray menu is open!)
        // Guarantees clicking empty space, taskbar, desktop, or even an elevated fullscreen game ALWAYS closes the menu.
        _outsideDismissTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(55) };
        _outsideDismissTimer.Tick += OnOutsideDismissTick;

        Loaded += OnLoaded;
        Closed += (_, _) => CleanupHooksAndTimers();
    }

    private void ApplyTrayCustomization(AppSettings? s, bool isAdmin)
    {
        bool showHeader = s?.TrayShowHeader ?? true;
        bool compact = s?.TrayCompactMode ?? false;

        HeaderRow.Visibility = showHeader ? Visibility.Visible : Visibility.Collapsed;

        bool showNew = s?.TrayShowNewSnip ?? true;
        bool showScroll = s?.TrayShowScrolling ?? true;
        bool showRec = _activeRecording == null && (s?.TrayShowRecordVideo ?? true);
        bool showRepeat = s?.TrayShowRepeatLast ?? true;
        bool showRuler = s?.TrayShowRuler ?? true;
        bool showQr = s?.TrayShowQrScan ?? true;
        bool showD3 = s?.TrayShowDelay3 ?? true;
        bool showD5 = s?.TrayShowDelay5 ?? true;

        bool showHist = s?.TrayShowHistory ?? true;
        bool showApp = s?.TrayShowOpenApp ?? true;
        bool showFolder = s?.TrayShowOpenFolder ?? true;
        bool showAdmin = !isAdmin && (s?.TrayShowRestartAdmin ?? true);

        BtnNewSnip.Visibility = showNew ? Visibility.Visible : Visibility.Collapsed;
        BtnScrolling.Visibility = showScroll ? Visibility.Visible : Visibility.Collapsed;
        BtnRecordVideo.Visibility = showRec ? Visibility.Visible : Visibility.Collapsed;
        BtnRepeatLast.Visibility = showRepeat ? Visibility.Visible : Visibility.Collapsed;
        BtnRuler.Visibility = showRuler ? Visibility.Visible : Visibility.Collapsed;
        BtnQrScan.Visibility = showQr ? Visibility.Visible : Visibility.Collapsed;
        BtnDelay3.Visibility = showD3 ? Visibility.Visible : Visibility.Collapsed;
        BtnDelay5.Visibility = showD5 ? Visibility.Visible : Visibility.Collapsed;

        BtnHistory.Visibility = showHist ? Visibility.Visible : Visibility.Collapsed;
        BtnOpenApp.Visibility = showApp ? Visibility.Visible : Visibility.Collapsed;
        BtnOpenFolder.Visibility = showFolder ? Visibility.Visible : Visibility.Collapsed;
        BtnRestartAdmin.Visibility = showAdmin ? Visibility.Visible : Visibility.Collapsed;

        // Automatically collapse section dividers when a group is empty so there are never double rules
        bool anyCaptureItem = showNew || showScroll || showRec || showRepeat || showRuler || showQr || showD3 || showD5;
        bool hasTopBlock = showHeader || _activeRecording != null;
        DividerAfterHeader.Visibility = hasTopBlock ? Visibility.Visible : Visibility.Collapsed;
        DividerAfterCapture.Visibility = anyCaptureItem ? Visibility.Visible : Visibility.Collapsed;

        if (compact)
        {
            MenuCard.MinWidth = 236;
            MenuCard.Padding = new Thickness(5);
            var pad = new Thickness(9, 5, 9, 5);
            foreach (var btn in new[]
            {
                BtnNewSnip, BtnScrolling, BtnRecordVideo, BtnRepeatLast, BtnRuler, BtnQrScan,
                BtnDelay3, BtnDelay5, BtnHistory, BtnOpenApp, BtnOpenFolder,
                BtnRestartAdmin, BtnSettings, BtnExit
            })
            {
                btn.Padding = pad;
            }
        }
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
        _hwnd = new WindowInteropHelper(this).Handle;

        // Claim foreground cleanly even when opened from the taskbar while a fullscreen/borderless game was active
        if (_hwnd != IntPtr.Zero)
        {
            NativeMethods.AllowSetForegroundWindow(NativeMethods.ASFW_ANY);
            IntPtr fg = NativeMethods.GetForegroundWindow();
            uint curThread = NativeMethods.GetCurrentThreadId();
            uint fgThread = fg != IntPtr.Zero ? NativeMethods.GetWindowThreadProcessId(fg, out _) : 0;
            bool attached = fgThread != 0 && fgThread != curThread && NativeMethods.AttachThreadInput(curThread, fgThread, true);
            try
            {
                NativeMethods.SetForegroundWindow(_hwnd);
                NativeMethods.BringWindowToTop(_hwnd);
            }
            finally
            {
                if (attached)
                    NativeMethods.AttachThreadInput(curThread, fgThread, false);
            }
        }

        Activate();
        Focus();
        _wasForeground = _hwnd != IntPtr.Zero && NativeMethods.GetForegroundWindow() == _hwnd;
        _prevMouseDown = IsAnyMouseButtonDown();

        InstallOutsideClickHook();
        _outsideDismissTimer.Start();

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

    private void InstallOutsideClickHook()
    {
        if (_mouseHook != IntPtr.Zero) return;
        _mouseProc = LowLevelMouseCallback;
        IntPtr hMod = NativeMethods.GetModuleHandle(null);
        _mouseHook = NativeMethods.SetWindowsHookEx(NativeMethods.WH_MOUSE_LL, _mouseProc, hMod, 0);
    }

    private IntPtr LowLevelMouseCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0 && !_closed)
        {
            int msg = wParam.ToInt32();
            if (msg is NativeMethods.WM_LBUTTONDOWN or NativeMethods.WM_RBUTTONDOWN or NativeMethods.WM_MBUTTONDOWN)
            {
                // Ignore any residual click within 110ms of opening
                if (Environment.TickCount64 - _openedTick >= 110)
                {
                    var hs = Marshal.PtrToStructure<NativeMethods.MSLLHOOKSTRUCT>(lParam);
                    if (!IsPhysicalPointInsideMenuCard(hs.pt.X, hs.pt.Y))
                    {
                        Dispatcher.BeginInvoke(CloseSafely);
                    }
                }
            }
        }
        return NativeMethods.CallNextHookEx(_mouseHook, nCode, wParam, lParam);
    }

    private void OnOutsideDismissTick(object? sender, EventArgs e)
    {
        if (_closed) return;

        // Escape always dismisses even if a game or taskbar held keyboard focus
        if (NativeMethods.IsKeyDown(NativeMethods.VK_ESCAPE))
        {
            CloseSafely();
            return;
        }

        // If we had foreground and lost it to another window (e.g. clicking back into a fullscreen game)
        if (_hwnd != IntPtr.Zero)
        {
            IntPtr fg = NativeMethods.GetForegroundWindow();
            if (fg == _hwnd)
            {
                _wasForeground = true;
            }
            else if (_wasForeground && fg != IntPtr.Zero)
            {
                CloseSafely();
                return;
            }
        }

        // Cross-UIPI mouse button edge check (catches clicks on elevated games/Start menu even if WH_MOUSE_LL is blocked)
        bool mouseDownNow = IsAnyMouseButtonDown();
        bool justPressed = mouseDownNow && !_prevMouseDown;
        _prevMouseDown = mouseDownNow;

        if (justPressed && Environment.TickCount64 - _openedTick >= 110)
        {
            if (NativeMethods.GetCursorPos(out var pt) && !IsPhysicalPointInsideMenuCard(pt.X, pt.Y))
            {
                CloseSafely();
            }
        }
    }

    private static bool IsAnyMouseButtonDown() =>
        NativeMethods.IsKeyDown(NativeMethods.VK_LBUTTON)
        || NativeMethods.IsKeyDown(NativeMethods.VK_RBUTTON)
        || NativeMethods.IsKeyDown(NativeMethods.VK_MBUTTON);

    private bool IsPhysicalPointInsideMenuCard(int screenX, int screenY)
    {
        if (_hwnd == IntPtr.Zero || !NativeMethods.GetWindowRect(_hwnd, out var rect))
            return false;

        // Inset by the transparent 10px drop-shadow margin around MenuCard so clicking right beside the card closes it
        const int shadowInset = 10;
        int left = rect.Left + shadowInset;
        int top = rect.Top + shadowInset;
        int right = rect.Right - shadowInset;
        int bottom = rect.Bottom - shadowInset;

        if (right <= left || bottom <= top)
            return rect.Contains(screenX, screenY);

        return screenX >= left && screenX <= right && screenY >= top && screenY <= bottom;
    }

    private void CleanupHooksAndTimers()
    {
        _recTimer?.Stop();
        _outsideDismissTimer.Stop();
        if (_mouseHook != IntPtr.Zero)
        {
            NativeMethods.UnhookWindowsHookEx(_mouseHook);
            _mouseHook = IntPtr.Zero;
        }
        _mouseProc = null;
    }

    private void CloseSafely()
    {
        if (_closed) return;
        _closed = true;
        CleanupHooksAndTimers();
        try { Close(); } catch { }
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
        CleanupHooksAndTimers();
        Close();
        Dispatcher.BeginInvoke(action);
    }

    private void Window_Deactivated(object? sender, EventArgs e)
    {
        // Guard against a transient Deactivated event firing during the first 80ms of foreground handoff from taskbar
        if (Environment.TickCount64 - _openedTick < 80)
            return;
        CloseSafely();
    }

    private void Window_PreviewKeyDown(object sender, WpfKeyEventArgs e)
    {
        if (e.Key == Key.Escape && !_closed)
        {
            CloseSafely();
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
    private void BtnScrolling_Click(object sender, RoutedEventArgs e) => CloseAndRun(_onScrollingCapture);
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
