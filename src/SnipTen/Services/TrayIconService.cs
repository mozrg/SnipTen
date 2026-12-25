using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows;
using System.Windows.Forms;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using SnipTen.Native;
using SnipTen.Views;
using DrawingColor = System.Drawing.Color;
using DrawingPen = System.Drawing.Pen;
using DrawingSolidBrush = System.Drawing.SolidBrush;

namespace SnipTen.Services;

public sealed class TrayIconService : IDisposable
{
    private readonly Dispatcher _dispatcher;
    private readonly NotifyIcon _notifyIcon;
    private Icon? _appIcon;
    private TrayMenuWindow? _activeMenu;
    private bool _disposed;

    public event Action<int>? CaptureRequested;
    public event Action? VideoRecordRequested;
    public event Action? RepeatLastRegionRequested;
    public event Action? RulerRequested;
    public event Action? QrScanRequested;
    public event Action? OpenMainWindowRequested;
    public event Action? OpenScreenshotsFolderRequested;
    public event Action? OpenSettingsRequested;
    public event Action? RestartAsAdminRequested;
    public event Action? ExitRequested;

    private static ImageSource? _cachedIcon32;
    private static ImageSource? _cachedIcon64;

    public TrayIconService(Dispatcher dispatcher)
    {
        _dispatcher = dispatcher;
        _appIcon = CreateSnipTenIcon(32);

        _notifyIcon = new NotifyIcon
        {
            Icon = _appIcon,
            Visible = true
        };

        _notifyIcon.MouseUp += (_, e) =>
        {
            if (_disposed) return;
            if (e.Button == MouseButtons.Right)
            {
                _dispatcher.BeginInvoke(ShowFluentTrayMenu);
            }
            else if (e.Button == MouseButtons.Left)
            {
                _dispatcher.BeginInvoke(() => CaptureRequested?.Invoke(0));
            }
        };

        _notifyIcon.DoubleClick += (_, _) =>
        {
            if (!_disposed)
                _dispatcher.BeginInvoke(() => OpenMainWindowRequested?.Invoke());
        };
    }

    private void ShowFluentTrayMenu()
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
            () => VideoRecordRequested?.Invoke(),
            () => RepeatLastRegionRequested?.Invoke(),
            () => RulerRequested?.Invoke(),
            () => QrScanRequested?.Invoke(),
            () => OpenMainWindowRequested?.Invoke(),
            () => OpenScreenshotsFolderRequested?.Invoke(),
            () => OpenSettingsRequested?.Invoke(),
            () => RestartAsAdminRequested?.Invoke(),
            () => ExitRequested?.Invoke());

        _activeMenu.Closed += (_, _) => _activeMenu = null;
        _activeMenu.Show();
    }

    public void UpdateLocalization(LocalizationService loc)
    {
        if (_disposed) return;
        _notifyIcon.Text = $"{loc["AppTitle"]} (PrintScreen)";
    }

    public static ImageSource GetCachedWpfAppIcon(int size = 64)
    {
        if (size <= 32)
            return _cachedIcon32 ??= CreateWpfAppIcon(32);
        return _cachedIcon64 ??= CreateWpfAppIcon(64);
    }

    public static ImageSource CreateWpfAppIcon(int size = 64)
    {
        using var bmp = DrawSnippingIconBitmap(size);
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

    private static Icon CreateSnipTenIcon(int size)
    {
        using var bmp = DrawSnippingIconBitmap(size);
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

    private static Bitmap DrawSnippingIconBitmap(int size)
    {
        var bmp = new Bitmap(size, size, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.Clear(DrawingColor.Transparent);

        // Exact SnipTen brand logo scaled from 200x200 SVG coordinate space
        float scale = size / 200f;
        g.ScaleTransform(scale, scale);

        // Rounded square rx=44, fill=#2F4BE0
        using var bgPath = CreateRoundedRectPath(new RectangleF(0, 0, 200, 200), 44f);
        using var bgBrush = new DrawingSolidBrush(DrawingColor.FromArgb(255, 0x2F, 0x4B, 0xE0));
        g.FillPath(bgBrush, bgPath);

        // Top-left & bottom-right white corner brackets (stroke=#FFFFFF, width=16, round caps)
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

        // Golden-yellow diagonal snip slash (M68 132 L132 68, stroke=#FFC83D, width=16)
        using var goldPen = new DrawingPen(DrawingColor.FromArgb(255, 0xFF, 0xC8, 0x3D), 16f)
        {
            StartCap = LineCap.Round,
            EndCap = LineCap.Round
        };
        g.DrawLine(goldPen, 68f, 132f, 132f, 68f);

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
        try { _activeMenu?.Close(); } catch { }
        _activeMenu = null;
        try
        {
            _notifyIcon.Visible = false;
            _notifyIcon.Dispose();
        }
        catch { }
        _appIcon?.Dispose();
        _appIcon = null;
    }
}
