using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows;
using System.Windows.Forms;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using SnipTen.Models;
using SnipTen.Native;
using SnipTen.Views;
using DrawingColor = System.Drawing.Color;
using DrawingPen = System.Drawing.Pen;
using DrawingSolidBrush = System.Drawing.SolidBrush;

namespace SnipTen.Services;

public sealed record ActiveRecordingSessionView(
    Func<TimeSpan> GetElapsed,
    Func<bool> IsPaused,
    string FormatBadge,
    Action TogglePauseResume,
    Action StopAndSave,
    Action Cancel);

public sealed class TrayIconService : IDisposable
{
    private readonly Dispatcher _dispatcher;
    private readonly Func<AppSettings>? _getSettings;
    private readonly NotifyIcon _notifyIcon;
    private readonly DispatcherTimer _recTooltipTimer;
    private Icon? _appIcon;
    private Icon? _recordingIcon;
    private Icon? _pausedIcon;
    private TrayMenuWindow? _activeMenu;
    private ActiveRecordingSessionView? _activeRecording;
    private LocalizationService? _loc;
    private int _lastAppliedBadgeMode = -1;
    private string _lastAppliedTooltip = "";
    private bool _disposed;

    public event Action<int>? CaptureRequested;
    public event Action? ScrollingCaptureRequested;
    public event Action? VideoRecordRequested;
    public event Action? RepeatLastRegionRequested;
    public event Action? RulerRequested;
    public event Action? QrScanRequested;
    public event Action? HistoryRequested;
    public event Action? OpenMainWindowRequested;
    public event Action? OpenScreenshotsFolderRequested;
    public event Action? OpenSettingsRequested;
    public event Action? RestartAsAdminRequested;
    public event Action? ExitRequested;

    private static ImageSource? _cachedIcon32;
    private static ImageSource? _cachedIcon64;

    public TrayIconService(Dispatcher dispatcher, Func<AppSettings>? getSettings = null)
    {
        _dispatcher = dispatcher;
        _getSettings = getSettings;
        _appIcon = CreateSnipTenIcon(32, badgeMode: 0);

        _notifyIcon = new NotifyIcon
        {
            Icon = _appIcon,
            Visible = true
        };

        // Only ticks during active video recording (0% CPU when idle!); 3s interval avoids spamming Explorer IPC during games
        _recTooltipTimer = new DispatcherTimer(DispatcherPriority.Background, dispatcher)
        {
            Interval = TimeSpan.FromSeconds(3)
        };
        _recTooltipTimer.Tick += (_, _) => RefreshRecordingTrayVisuals();

        _notifyIcon.MouseUp += (_, e) =>
        {
            if (_disposed) return;
            if (e.Button == MouseButtons.Right)
            {
                _dispatcher.BeginInvoke(ShowFluentTrayMenu);
            }
            else if (e.Button == MouseButtons.Left)
            {
                // During active video recording, left-click opens the tray recording menu so user can Pause/Stop in 1 click!
                if (_activeRecording != null)
                {
                    _dispatcher.BeginInvoke(ShowFluentTrayMenu);
                    return;
                }

                var action = _getSettings?.Invoke().TrayLeftClickAction ?? TrayLeftClickAction.NewSnip;
                switch (action)
                {
                    case TrayLeftClickAction.OpenMenu:
                        _dispatcher.BeginInvoke(ShowFluentTrayMenu);
                        break;
                    case TrayLeftClickAction.OpenApp:
                        _dispatcher.BeginInvoke(() => OpenMainWindowRequested?.Invoke());
                        break;
                    case TrayLeftClickAction.RecordVideo:
                        _dispatcher.BeginInvoke(() => VideoRecordRequested?.Invoke());
                        break;
                    case TrayLeftClickAction.OpenHistory:
                        _dispatcher.BeginInvoke(() => HistoryRequested?.Invoke());
                        break;
                    default:
                        _dispatcher.BeginInvoke(() => CaptureRequested?.Invoke(0));
                        break;
                }
            }
        };

        _notifyIcon.DoubleClick += (_, _) =>
        {
            if (!_disposed && _activeRecording == null)
                _dispatcher.BeginInvoke(() => OpenMainWindowRequested?.Invoke());
        };
    }

    public void SetActiveRecording(ActiveRecordingSessionView? recording)
    {
        if (_disposed) return;
        _activeRecording = recording;

        if (recording != null)
        {
            RefreshRecordingTrayVisuals();
            _recTooltipTimer.Start();
        }
        else
        {
            _recTooltipTimer.Stop();
            if (_lastAppliedBadgeMode != 0)
            {
                _notifyIcon.Icon = _appIcon;
                _lastAppliedBadgeMode = 0;
            }
            if (_loc != null)
            {
                string normalTip = $"{_loc["AppTitle"]} (PrintScreen)";
                if (_lastAppliedTooltip != normalTip)
                {
                    _notifyIcon.Text = normalTip;
                    _lastAppliedTooltip = normalTip;
                }
            }
        }
    }

    public void RefreshRecordingTrayVisuals()
    {
        if (_disposed) return;
        var rec = _activeRecording;
        if (rec == null)
        {
            _recTooltipTimer.Stop();
            if (_lastAppliedBadgeMode != 0)
            {
                _notifyIcon.Icon = _appIcon;
                _lastAppliedBadgeMode = 0;
            }
            return;
        }

        bool paused = rec.IsPaused();
        int desiredBadge = paused ? 2 : 1;
        // Only issue Shell_NotifyIcon(NIF_ICON) when recording/paused state actually transitions!
        if (_lastAppliedBadgeMode != desiredBadge)
        {
            if (paused)
            {
                _pausedIcon ??= CreateSnipTenIcon(32, badgeMode: 2);
                _notifyIcon.Icon = _pausedIcon;
            }
            else
            {
                _recordingIcon ??= CreateSnipTenIcon(32, badgeMode: 1);
                _notifyIcon.Icon = _recordingIcon;
            }
            _lastAppliedBadgeMode = desiredBadge;
        }

        // Skip periodic taskbar tooltip IPC while a fullscreen game owns the display
        if (NativeMethods.IsForegroundFullscreenApp())
            return;

        var el = rec.GetElapsed();
        string dur = el.TotalHours >= 1
            ? $"{(int)el.TotalHours:D2}:{el.Minutes:D2}:{el.Seconds:D2}"
            : $"{el.Minutes:D2}:{el.Seconds:D2}";
        string stateLabel = paused
            ? (_loc?["VideoPause"] ?? "Paused")
            : (_loc?["TrayRecIndicator"] ?? "REC");
        string tip = $"SnipTen • {stateLabel} {dur}";
        if (tip.Length > 63) tip = tip[..63];
        if (_lastAppliedTooltip != tip)
        {
            _notifyIcon.Text = tip;
            _lastAppliedTooltip = tip;
        }
    }

    public void ShowFluentTrayMenu()
    {
        if (_disposed) return;
        try
        {
            if (_activeMenu != null)
            {
                _activeMenu.Close();
                _activeMenu = null;
            }
        }
        catch { }

        _activeMenu = new TrayMenuWindow(
            delay => CaptureRequested?.Invoke(delay),
            () => ScrollingCaptureRequested?.Invoke(),
            () => VideoRecordRequested?.Invoke(),
            () => RepeatLastRegionRequested?.Invoke(),
            () => RulerRequested?.Invoke(),
            () => QrScanRequested?.Invoke(),
            () => HistoryRequested?.Invoke(),
            () => OpenMainWindowRequested?.Invoke(),
            () => OpenScreenshotsFolderRequested?.Invoke(),
            () => OpenSettingsRequested?.Invoke(),
            () => RestartAsAdminRequested?.Invoke(),
            () => ExitRequested?.Invoke(),
            _activeRecording,
            _getSettings?.Invoke());

        _activeMenu.Closed += (_, _) =>
        {
            _activeMenu = null;
            MemoryOptimizer.TrimMemoryDelayed(500, aggressive: false);
        };
        _activeMenu.Show();
    }

    public void UpdateLocalization(LocalizationService loc)
    {
        if (_disposed) return;
        _loc = loc;
        if (_activeRecording == null)
            _notifyIcon.Text = $"{loc["AppTitle"]} (PrintScreen)";
        else
            RefreshRecordingTrayVisuals();
    }

    public static ImageSource GetCachedWpfAppIcon(int size = 64)
    {
        if (size <= 32)
            return _cachedIcon32 ??= CreateWpfAppIcon(32);
        return _cachedIcon64 ??= CreateWpfAppIcon(64);
    }

    public static ImageSource CreateWpfAppIcon(int size = 64)
    {
        using var bmp = DrawSnippingIconBitmap(size, badgeMode: 0);
        IntPtr hBitmap = bmp.GetHbitmap();
        try
        {
            var source = Imaging.CreateBitmapSourceFromHBitmap(
                hBitmap,
                IntPtr.Zero,
                Int32Rect.Empty,
                BitmapSizeOptions.FromEmptyOptions());
            source.Freeze();
            return source;
        }
        finally
        {
            NativeMethods.DeleteObject(hBitmap);
        }
    }

    /// <param name="badgeMode">0 = normal, 1 = red REC dot, 2 = amber PAUSE badge</param>
    private static Icon CreateSnipTenIcon(int size, int badgeMode)
    {
        using var bmp = DrawSnippingIconBitmap(size, badgeMode);
        IntPtr hIcon = bmp.GetHicon();
        try
        {
            using var temp = Icon.FromHandle(hIcon);
            return (Icon)temp.Clone();
        }
        finally
        {
            NativeMethods.DestroyIcon(hIcon);
        }
    }

    private static Bitmap DrawSnippingIconBitmap(int size, int badgeMode)
    {
        var bmp = new Bitmap(size, size, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.Clear(DrawingColor.Transparent);

        float scale = size / 200f;
        g.ScaleTransform(scale, scale);

        // Rounded square rx=44, fill=#2F4BE0
        using var bgPath = CreateRoundedRectPath(new RectangleF(0, 0, 200, 200), 44f);
        using var bgBrush = new DrawingSolidBrush(DrawingColor.FromArgb(255, 0x2F, 0x4B, 0xE0));
        g.FillPath(bgBrush, bgPath);

        using var whitePen = new DrawingPen(DrawingColor.White, 16f)
        {
            StartCap = LineCap.Round,
            EndCap = LineCap.Round,
            LineJoin = LineJoin.Round
        };

        using (var tl = new GraphicsPath())
        {
            tl.AddLine(52f, 96f, 52f, 66f);
            tl.AddBezier(52f, 66f, 52f, 56.667f, 56.667f, 52f, 66f, 52f);
            tl.AddLine(66f, 52f, 96f, 52f);
            g.DrawPath(whitePen, tl);
        }

        using (var br = new GraphicsPath())
        {
            br.AddLine(148f, 104f, 148f, 134f);
            br.AddBezier(148f, 134f, 148f, 143.333f, 143.333f, 148f, 134f, 148f);
            br.AddLine(134f, 148f, 104f, 148f);
            g.DrawPath(whitePen, br);
        }

        using var goldPen = new DrawingPen(DrawingColor.FromArgb(255, 0xFF, 0xC8, 0x3D), 16f)
        {
            StartCap = LineCap.Round,
            EndCap = LineCap.Round
        };
        g.DrawLine(goldPen, 68f, 132f, 132f, 68f);

        // Live recording indicator badge in bottom-right corner of tray logo
        if (badgeMode == 1)
        {
            using var ringBrush = new DrawingSolidBrush(DrawingColor.FromArgb(255, 0x16, 0x16, 0x1A));
            using var recBrush = new DrawingSolidBrush(DrawingColor.FromArgb(255, 0xEF, 0x3B, 0x3B));
            g.FillEllipse(ringBrush, 96f, 96f, 104f, 104f);
            g.FillEllipse(recBrush, 110f, 110f, 76f, 76f);
        }
        else if (badgeMode == 2)
        {
            using var ringBrush = new DrawingSolidBrush(DrawingColor.FromArgb(255, 0x16, 0x16, 0x1A));
            using var pauseBrush = new DrawingSolidBrush(DrawingColor.FromArgb(255, 0xFF, 0xC8, 0x3D));
            g.FillEllipse(ringBrush, 96f, 96f, 104f, 104f);
            g.FillEllipse(pauseBrush, 110f, 110f, 76f, 76f);
        }

        return bmp;
    }

    private static GraphicsPath CreateRoundedRectPath(RectangleF bounds, float radius)
    {
        float d = radius * 2;
        var path = new GraphicsPath();
        path.AddArc(bounds.X, bounds.Y, d, d, 180, 90);
        path.AddArc(bounds.Right - d, bounds.Y, d, d, 270, 90);
        path.AddArc(bounds.Right - d, bounds.Bottom - d, d, d, 0, 90);
        path.AddArc(bounds.X, bounds.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _recTooltipTimer.Stop();

        try { _activeMenu?.Close(); } catch { }
        _activeMenu = null;

        _notifyIcon.Visible = false;
        _notifyIcon.Dispose();
        _appIcon?.Dispose();
        _appIcon = null;
        _recordingIcon?.Dispose();
        _recordingIcon = null;
        _pausedIcon?.Dispose();
        _pausedIcon = null;
    }
}
