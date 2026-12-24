using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using SnipTen.Native;
using WpfPoint = System.Windows.Point;
using WpfRect = System.Windows.Rect;

namespace SnipTen.Services;

internal sealed class VirtualScreenSnapshot
{
    public required BitmapSource FullScreenBitmap { get; init; }
    public int VirtualLeft { get; init; }
    public int VirtualTop { get; init; }
    public int VirtualWidth { get; init; }
    public int VirtualHeight { get; init; }
    public NativeMethods.RECT ActiveMonitorBounds { get; init; }
    public List<WindowCandidate> Windows { get; init; } = [];

    public NativeMethods.RECT VirtualRect => new()
    {
        Left = VirtualLeft,
        Top = VirtualTop,
        Right = VirtualLeft + VirtualWidth,
        Bottom = VirtualTop + VirtualHeight
    };
}

public static class ScreenCaptureService
{
    internal static VirtualScreenSnapshot CaptureVirtualScreen()
    {
        int vLeft = NativeMethods.GetSystemMetrics(NativeMethods.SM_XVIRTUALSCREEN);
        int vTop = NativeMethods.GetSystemMetrics(NativeMethods.SM_YVIRTUALSCREEN);
        int vWidth = NativeMethods.GetSystemMetrics(NativeMethods.SM_CXVIRTUALSCREEN);
        int vHeight = NativeMethods.GetSystemMetrics(NativeMethods.SM_CYVIRTUALSCREEN);

        var virtualRect = new NativeMethods.RECT
        {
            Left = vLeft,
            Top = vTop,
            Right = vLeft + vWidth,
            Bottom = vTop + vHeight
        };

        var windows = WindowEnumerator.GetVisibleWindows(virtualRect);

        // Determine monitor under cursor for smart floating pill placement
        NativeMethods.GetCursorPos(out var cursorPt);
        var monitorHandle = NativeMethods.MonitorFromPoint(cursorPt, NativeMethods.MONITOR_DEFAULTTONEAREST);
        var monitorInfo = new NativeMethods.MONITORINFO { cbSize = Marshal.SizeOf<NativeMethods.MONITORINFO>() };
        var activeMonitorBounds = NativeMethods.GetMonitorInfo(monitorHandle, ref monitorInfo)
            ? monitorInfo.rcMonitor
            : virtualRect;

        var screenDc = NativeMethods.GetDC(IntPtr.Zero);
        if (screenDc == IntPtr.Zero)
            throw new InvalidOperationException("Failed to acquire screen device context.");

        IntPtr memDc = IntPtr.Zero;
        IntPtr hBitmap = IntPtr.Zero;
        IntPtr oldObj = IntPtr.Zero;
        try
        {
            memDc = NativeMethods.CreateCompatibleDC(screenDc);
            hBitmap = NativeMethods.CreateCompatibleBitmap(screenDc, vWidth, vHeight);
            oldObj = NativeMethods.SelectObject(memDc, hBitmap);

            if (!NativeMethods.BitBlt(memDc, 0, 0, vWidth, vHeight, screenDc, vLeft, vTop, NativeMethods.SRCCOPY | NativeMethods.CAPTUREBLT))
            {
                // Fallback without CAPTUREBLT if driver rejects it
                NativeMethods.BitBlt(memDc, 0, 0, vWidth, vHeight, screenDc, vLeft, vTop, NativeMethods.SRCCOPY);
            }

            var source = Imaging.CreateBitmapSourceFromHBitmap(
                hBitmap,
                IntPtr.Zero,
                Int32Rect.Empty,
                BitmapSizeOptions.FromEmptyOptions());

            // Force 96 DPI and pixel copy into Bgra32 so subsequent operations have uniform format & alpha channel
            var converted = NormalizeTo96DpiBgra32(source);

            return new VirtualScreenSnapshot
            {
                FullScreenBitmap = converted,
                VirtualLeft = vLeft,
                VirtualTop = vTop,
                VirtualWidth = vWidth,
                VirtualHeight = vHeight,
                ActiveMonitorBounds = activeMonitorBounds,
                Windows = windows
            };
        }
        finally
        {
            if (oldObj != IntPtr.Zero && memDc != IntPtr.Zero)
                NativeMethods.SelectObject(memDc, oldObj);
            if (hBitmap != IntPtr.Zero)
                NativeMethods.DeleteObject(hBitmap);
            if (memDc != IntPtr.Zero)
                NativeMethods.DeleteDC(memDc);
            NativeMethods.ReleaseDC(IntPtr.Zero, screenDc);
        }
    }

    public static BitmapSource NormalizeTo96DpiBgra32(BitmapSource source)
    {
        BitmapSource bgra = source.Format == PixelFormats.Bgra32
            ? source
            : new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0);

        int width = bgra.PixelWidth;
        int height = bgra.PixelHeight;
        int stride = width * 4;
        byte[] pixels = new byte[stride * height];
        bgra.CopyPixels(pixels, stride, 0);

        var wb = new WriteableBitmap(width, height, 96, 96, PixelFormats.Bgra32, null);
        wb.WritePixels(new Int32Rect(0, 0, width, height), pixels, stride, 0);
        wb.Freeze();
        return wb;
    }

    public static BitmapSource CropBitmap(BitmapSource source, Int32Rect rect)
    {
        int x = Math.Clamp(rect.X, 0, Math.Max(0, source.PixelWidth - 1));
        int y = Math.Clamp(rect.Y, 0, Math.Max(0, source.PixelHeight - 1));
        int w = Math.Clamp(rect.Width, 1, source.PixelWidth - x);
        int h = Math.Clamp(rect.Height, 1, source.PixelHeight - y);

        var cropped = new CroppedBitmap(source, new Int32Rect(x, y, w, h));
        return NormalizeTo96DpiBgra32(cropped);
    }

    public static BitmapSource? CropFreeform(BitmapSource fullBitmap, IReadOnlyList<WpfPoint> bitmapPoints)
    {
        if (bitmapPoints.Count < 3) return null;

        double minX = double.MaxValue, minY = double.MaxValue;
        double maxX = double.MinValue, maxY = double.MinValue;
        foreach (var pt in bitmapPoints)
        {
            if (pt.X < minX) minX = pt.X;
            if (pt.Y < minY) minY = pt.Y;
            if (pt.X > maxX) maxX = pt.X;
            if (pt.Y > maxY) maxY = pt.Y;
        }

        int x = Math.Clamp((int)Math.Floor(minX), 0, fullBitmap.PixelWidth - 1);
        int y = Math.Clamp((int)Math.Floor(minY), 0, fullBitmap.PixelHeight - 1);
        int r = Math.Clamp((int)Math.Ceiling(maxX), x + 1, fullBitmap.PixelWidth);
        int b = Math.Clamp((int)Math.Ceiling(maxY), y + 1, fullBitmap.PixelHeight);
        int w = r - x;
        int h = b - y;
        if (w < 4 || h < 4) return null;

        var cropped = CropBitmap(fullBitmap, new Int32Rect(x, y, w, h));

        var geometry = new StreamGeometry { FillRule = FillRule.Nonzero };
        using (var ctx = geometry.Open())
        {
            ctx.BeginFigure(new WpfPoint(bitmapPoints[0].X - x, bitmapPoints[0].Y - y), isFilled: true, isClosed: true);
            for (int i = 1; i < bitmapPoints.Count; i++)
            {
                ctx.LineTo(new WpfPoint(bitmapPoints[i].X - x, bitmapPoints[i].Y - y), isStroked: false, isSmoothJoin: true);
            }
        }
        geometry.Freeze();

        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.PushClip(geometry);
            dc.DrawImage(cropped, new WpfRect(0, 0, w, h));
            dc.Pop();
        }

        var rtb = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(visual);
        return NormalizeTo96DpiBgra32(rtb);
    }
}
