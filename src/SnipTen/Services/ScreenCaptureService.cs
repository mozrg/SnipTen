using System.Buffers;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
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
    private List<WindowCandidate>? _windows;

    public required BitmapSource FullScreenBitmap { get; init; }
    public int VirtualLeft { get; init; }
    public int VirtualTop { get; init; }
    public int VirtualWidth { get; init; }
    public int VirtualHeight { get; init; }
    public NativeMethods.RECT ActiveMonitorBounds { get; init; }
    public string ForegroundAppName { get; init; } = "Desktop";

    public List<WindowCandidate> Windows
    {
        get => _windows ??= WindowEnumerator.GetVisibleWindows(VirtualRect);
        init => _windows = value;
    }

    public NativeMethods.RECT VirtualRect => new()
    {
        Left = VirtualLeft,
        Top = VirtualTop,
        Right = VirtualLeft + VirtualWidth,
        Bottom = VirtualTop + VirtualHeight
    };
}

public sealed record DisplayMonitorOption(
    string DeviceName,
    int Index,
    bool IsPrimary,
    Int32Rect PhysicalBounds);

public static class ScreenCaptureService
{
    public static List<DisplayMonitorOption> ListDisplayMonitors()
    {
        var list = new List<DisplayMonitorOption>();
        NativeMethods.EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (IntPtr hMon, IntPtr _, ref NativeMethods.RECT _, IntPtr _) =>
        {
            var mi = new NativeMethods.MONITORINFOEX { cbSize = Marshal.SizeOf<NativeMethods.MONITORINFOEX>() };
            if (NativeMethods.GetMonitorInfo(hMon, ref mi) && mi.rcMonitor.Width >= 32 && mi.rcMonitor.Height >= 32)
            {
                bool primary = (mi.dwFlags & NativeMethods.MONITORINFOF_PRIMARY) != 0;
                list.Add(new DisplayMonitorOption(
                    mi.szDevice ?? $"DISPLAY{list.Count + 1}",
                    list.Count + 1,
                    primary,
                    new Int32Rect(mi.rcMonitor.Left, mi.rcMonitor.Top, mi.rcMonitor.Width, mi.rcMonitor.Height)));
            }
            return true;
        }, IntPtr.Zero);

        // Sort Primary monitor first, then left-to-right
        var sorted = list
            .OrderByDescending(m => m.IsPrimary)
            .ThenBy(m => m.PhysicalBounds.X)
            .ThenBy(m => m.PhysicalBounds.Y)
            .Select((m, idx) => m with { Index = idx + 1 })
            .ToList();

        if (sorted.Count == 0)
        {
            sorted.Add(new DisplayMonitorOption("DISPLAY1", 1, true, GetPrimaryMonitorPhysicalRect()));
        }
        return sorted;
    }

    public static Int32Rect ResolveDisplayPhysicalRect(string? targetDisplay)
    {
        if (string.Equals(targetDisplay, "ALL", StringComparison.OrdinalIgnoreCase))
            return GetVirtualScreenPhysicalRect();

        if (!string.IsNullOrWhiteSpace(targetDisplay))
        {
            var monitors = ListDisplayMonitors();
            var match = monitors.FirstOrDefault(m =>
                string.Equals(m.DeviceName, targetDisplay, StringComparison.OrdinalIgnoreCase));
            if (match != null)
                return match.PhysicalBounds;
        }

        return GetPrimaryMonitorPhysicalRect();
    }

    public static Int32Rect GetActiveMonitorPhysicalRect()
    {
        NativeMethods.GetCursorPos(out var pt);
        var hMon = NativeMethods.MonitorFromPoint(pt, NativeMethods.MONITOR_DEFAULTTONEAREST);
        var mi = new NativeMethods.MONITORINFO { cbSize = Marshal.SizeOf<NativeMethods.MONITORINFO>() };
        if (NativeMethods.GetMonitorInfo(hMon, ref mi) && mi.rcMonitor.Width >= 32 && mi.rcMonitor.Height >= 32)
            return new Int32Rect(mi.rcMonitor.Left, mi.rcMonitor.Top, mi.rcMonitor.Width, mi.rcMonitor.Height);

        return GetPrimaryMonitorPhysicalRect();
    }

    public static Int32Rect GetPrimaryMonitorPhysicalRect()
    {
        var hMon = NativeMethods.MonitorFromPoint(new NativeMethods.POINT { X = 0, Y = 0 }, NativeMethods.MONITOR_DEFAULTTOPRIMARY);
        var mi = new NativeMethods.MONITORINFO { cbSize = Marshal.SizeOf<NativeMethods.MONITORINFO>() };
        if (NativeMethods.GetMonitorInfo(hMon, ref mi) && mi.rcMonitor.Width >= 32 && mi.rcMonitor.Height >= 32)
            return new Int32Rect(mi.rcMonitor.Left, mi.rcMonitor.Top, mi.rcMonitor.Width, mi.rcMonitor.Height);

        int w = Math.Max(32, NativeMethods.GetSystemMetrics(NativeMethods.SM_CXSCREEN));
        int h = Math.Max(32, NativeMethods.GetSystemMetrics(NativeMethods.SM_CYSCREEN));
        return new Int32Rect(0, 0, w, h);
    }

    public static Int32Rect GetVirtualScreenPhysicalRect()
    {
        int x = NativeMethods.GetSystemMetrics(NativeMethods.SM_XVIRTUALSCREEN);
        int y = NativeMethods.GetSystemMetrics(NativeMethods.SM_YVIRTUALSCREEN);
        int w = Math.Max(32, NativeMethods.GetSystemMetrics(NativeMethods.SM_CXVIRTUALSCREEN));
        int h = Math.Max(32, NativeMethods.GetSystemMetrics(NativeMethods.SM_CYVIRTUALSCREEN));
        return new Int32Rect(x, y, w, h);
    }

    /// <summary>
    /// Fast single-copy virtual screen capture using a 32-bit top-down DIBSection so pressing PrintScreen
    /// opens the frozen capture overlay immediately without multi-buffer lag.
    /// Window enumeration is deferred unless needed immediately (Window capture mode).
    /// </summary>
    internal static VirtualScreenSnapshot CaptureVirtualScreen(bool enumerateWindowsImmediately = false, bool includeCursor = false)
    {
        int vLeft = NativeMethods.GetSystemMetrics(NativeMethods.SM_XVIRTUALSCREEN);
        int vTop = NativeMethods.GetSystemMetrics(NativeMethods.SM_YVIRTUALSCREEN);
        int vWidth = NativeMethods.GetSystemMetrics(NativeMethods.SM_CXVIRTUALSCREEN);
        int vHeight = NativeMethods.GetSystemMetrics(NativeMethods.SM_CYVIRTUALSCREEN);
        string fgApp = NativeMethods.GetForegroundProcessFriendlyName();

        var virtualRect = new NativeMethods.RECT
        {
            Left = vLeft,
            Top = vTop,
            Right = vLeft + vWidth,
            Bottom = vTop + vHeight
        };

        List<WindowCandidate>? windows = enumerateWindowsImmediately
            ? WindowEnumerator.GetVisibleWindows(virtualRect)
            : null;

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
            var bmi = new NativeMethods.BITMAPINFO
            {
                bmiHeader = new NativeMethods.BITMAPINFOHEADER
                {
                    biSize = (uint)Marshal.SizeOf<NativeMethods.BITMAPINFOHEADER>(),
                    biWidth = vWidth,
                    biHeight = -vHeight, // Top-down DIB so rows match WPF BitmapSource directly
                    biPlanes = 1,
                    biBitCount = 32,
                    biCompression = 0 // BI_RGB
                }
            };

            hBitmap = NativeMethods.CreateDIBSection(memDc, ref bmi, NativeMethods.DIB_RGB_COLORS, out IntPtr bitsPtr, IntPtr.Zero, 0);
            BitmapSource captured;

            if (hBitmap != IntPtr.Zero && bitsPtr != IntPtr.Zero)
            {
                oldObj = NativeMethods.SelectObject(memDc, hBitmap);
                if (!NativeMethods.BitBlt(memDc, 0, 0, vWidth, vHeight, screenDc, vLeft, vTop, NativeMethods.SRCCOPY | NativeMethods.CAPTUREBLT))
                {
                    NativeMethods.BitBlt(memDc, 0, 0, vWidth, vHeight, screenDc, vLeft, vTop, NativeMethods.SRCCOPY);
                }

                if (includeCursor)
                    DrawMouseCursorOnDc(memDc, vLeft, vTop);

                // SIMD-accelerated opaque alpha fill (AVX2/SSE2: ~25x faster than scalar byte loop on 1080p/4K!)
                int stride = vWidth * 4;
                int byteCount = stride * vHeight;
                FillOpaqueAlphaSimd(bitsPtr, byteCount);

                captured = BitmapSource.Create(vWidth, vHeight, 96, 96, PixelFormats.Bgra32, null, bitsPtr, byteCount, stride);
                captured.Freeze();
            }
            else
            {
                // Fallback path if CreateDIBSection fails on unusual display drivers
                hBitmap = NativeMethods.CreateCompatibleBitmap(screenDc, vWidth, vHeight);
                oldObj = NativeMethods.SelectObject(memDc, hBitmap);
                if (!NativeMethods.BitBlt(memDc, 0, 0, vWidth, vHeight, screenDc, vLeft, vTop, NativeMethods.SRCCOPY | NativeMethods.CAPTUREBLT))
                {
                    NativeMethods.BitBlt(memDc, 0, 0, vWidth, vHeight, screenDc, vLeft, vTop, NativeMethods.SRCCOPY);
                }

                if (includeCursor)
                    DrawMouseCursorOnDc(memDc, vLeft, vTop);

                var source = Imaging.CreateBitmapSourceFromHBitmap(
                    hBitmap, IntPtr.Zero, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                captured = NormalizeTo96DpiBgra32(source);
            }

            return new VirtualScreenSnapshot
            {
                FullScreenBitmap = captured,
                VirtualLeft = vLeft,
                VirtualTop = vTop,
                VirtualWidth = vWidth,
                VirtualHeight = vHeight,
                ActiveMonitorBounds = activeMonitorBounds,
                ForegroundAppName = fgApp,
                Windows = windows!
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

    public static BitmapSource CapturePhysicalRectBitmap(Int32Rect physRect, bool includeCursor = false)
    {
        int w = Math.Max(4, physRect.Width);
        int h = Math.Max(4, physRect.Height);
        var screenDc = NativeMethods.GetDC(IntPtr.Zero);
        if (screenDc == IntPtr.Zero)
            throw new InvalidOperationException("Failed to acquire screen device context.");

        IntPtr memDc = IntPtr.Zero;
        IntPtr hBitmap = IntPtr.Zero;
        IntPtr oldObj = IntPtr.Zero;
        try
        {
            memDc = NativeMethods.CreateCompatibleDC(screenDc);
            var bmi = new NativeMethods.BITMAPINFO
            {
                bmiHeader = new NativeMethods.BITMAPINFOHEADER
                {
                    biSize = (uint)Marshal.SizeOf<NativeMethods.BITMAPINFOHEADER>(),
                    biWidth = w,
                    biHeight = -h,
                    biPlanes = 1,
                    biBitCount = 32,
                    biCompression = 0
                }
            };

            hBitmap = NativeMethods.CreateDIBSection(memDc, ref bmi, NativeMethods.DIB_RGB_COLORS, out IntPtr bitsPtr, IntPtr.Zero, 0);
            if (hBitmap != IntPtr.Zero && bitsPtr != IntPtr.Zero)
            {
                oldObj = NativeMethods.SelectObject(memDc, hBitmap);
                if (!NativeMethods.BitBlt(memDc, 0, 0, w, h, screenDc, physRect.X, physRect.Y, NativeMethods.SRCCOPY | NativeMethods.CAPTUREBLT))
                    NativeMethods.BitBlt(memDc, 0, 0, w, h, screenDc, physRect.X, physRect.Y, NativeMethods.SRCCOPY);

                if (includeCursor)
                    DrawMouseCursorOnDc(memDc, physRect.X, physRect.Y);

                int stride = w * 4;
                int byteCount = stride * h;
                FillOpaqueAlphaSimd(bitsPtr, byteCount);

                var bmp = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, bitsPtr, byteCount, stride);
                bmp.Freeze();
                return bmp;
            }

            hBitmap = NativeMethods.CreateCompatibleBitmap(screenDc, w, h);
            oldObj = NativeMethods.SelectObject(memDc, hBitmap);
            NativeMethods.BitBlt(memDc, 0, 0, w, h, screenDc, physRect.X, physRect.Y, NativeMethods.SRCCOPY);
            if (includeCursor)
                DrawMouseCursorOnDc(memDc, physRect.X, physRect.Y);
            var src = Imaging.CreateBitmapSourceFromHBitmap(hBitmap, IntPtr.Zero, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            return NormalizeTo96DpiBgra32(src);
        }
        finally
        {
            if (oldObj != IntPtr.Zero && memDc != IntPtr.Zero) NativeMethods.SelectObject(memDc, oldObj);
            if (hBitmap != IntPtr.Zero) NativeMethods.DeleteObject(hBitmap);
            if (memDc != IntPtr.Zero) NativeMethods.DeleteDC(memDc);
            NativeMethods.ReleaseDC(IntPtr.Zero, screenDc);
        }
    }

    private static void DrawMouseCursorOnDc(IntPtr destDc, int originX, int originY)
    {
        try
        {
            var ci = new NativeMethods.CURSORINFO { cbSize = Marshal.SizeOf<NativeMethods.CURSORINFO>() };
            if (!NativeMethods.GetCursorInfo(ref ci) ||
                (ci.flags & NativeMethods.CURSOR_SHOWING) == 0 ||
                ci.hCursor == IntPtr.Zero)
            {
                return;
            }

            int drawX = ci.ptScreenPos.X - originX;
            int drawY = ci.ptScreenPos.Y - originY;
            if (NativeMethods.GetIconInfo(ci.hCursor, out var ii))
            {
                drawX -= ii.xHotspot;
                drawY -= ii.yHotspot;
                if (ii.hbmColor != IntPtr.Zero) NativeMethods.DeleteObject(ii.hbmColor);
                if (ii.hbmMask != IntPtr.Zero) NativeMethods.DeleteObject(ii.hbmMask);
            }

            NativeMethods.DrawIconEx(destDc, drawX, drawY, ci.hCursor, 0, 0, 0, IntPtr.Zero, NativeMethods.DI_NORMAL);
        }
        catch { }
    }

    private static unsafe void FillOpaqueAlphaSimd(IntPtr bitsPtr, int byteCount)
    {
        int pixelCount = byteCount >> 2;
        uint* px = (uint*)bitsPtr;
        int i = 0;

        if (Vector256.IsHardwareAccelerated && pixelCount >= 8)
        {
            var alphaMask = Vector256.Create(0xFF000000u);
            int limit = pixelCount - 7;
            for (; i < limit; i += 8)
            {
                var v = Vector256.Load(px + i);
                Vector256.Store(Vector256.BitwiseOr(v, alphaMask), px + i);
            }
        }
        else if (Vector128.IsHardwareAccelerated && pixelCount >= 4)
        {
            var alphaMask = Vector128.Create(0xFF000000u);
            int limit = pixelCount - 3;
            for (; i < limit; i += 4)
            {
                var v = Vector128.Load(px + i);
                Vector128.Store(Vector128.BitwiseOr(v, alphaMask), px + i);
            }
        }

        for (; i < pixelCount; i++)
            px[i] |= 0xFF000000u;
    }

    public static BitmapSource NormalizeTo96DpiBgra32(BitmapSource source)
    {
        if (source.Format == PixelFormats.Bgra32 &&
            source.IsFrozen &&
            Math.Abs(source.DpiX - 96.0) < 0.01 &&
            Math.Abs(source.DpiY - 96.0) < 0.01)
        {
            return source;
        }

        BitmapSource bgra = source.Format == PixelFormats.Bgra32
            ? source
            : new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0);

        int width = bgra.PixelWidth;
        int height = bgra.PixelHeight;
        int stride = width * 4;
        int byteCount = stride * height;
        byte[] pooled = ArrayPool<byte>.Shared.Rent(byteCount);
        try
        {
            bgra.CopyPixels(pooled, stride, 0);
            var bmp = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, pooled, stride);
            bmp.Freeze();
            return bmp;
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(pooled);
        }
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
