using System.Windows;
using SnipTen.Models;
using WpfPoint = System.Windows.Point;
using WpfRect = System.Windows.Rect;

namespace SnipTen.Services;

/// <summary>
/// Pure coordinate conversion between physical multi-monitor virtual screen pixels
/// (which may start at negative coordinates when a secondary monitor is left of or above the primary monitor,
/// and span monitors with mixed DPI scales such as 100% + 150%) and WPF overlay canvas DIPs.
/// </summary>
public static class VirtualScreenMapper
{
    public static WpfPoint PhysicalToCanvas(
        double physX,
        double physY,
        int virtualLeft,
        int virtualTop,
        int virtualWidth,
        int virtualHeight,
        double canvasWidth,
        double canvasHeight)
    {
        double rx = (physX - virtualLeft) / Math.Max(1, virtualWidth);
        double ry = (physY - virtualTop) / Math.Max(1, virtualHeight);
        return new WpfPoint(rx * canvasWidth, ry * canvasHeight);
    }

    public static WpfPoint CanvasToPhysical(
        double canvasX,
        double canvasY,
        int virtualLeft,
        int virtualTop,
        int virtualWidth,
        int virtualHeight,
        double canvasWidth,
        double canvasHeight)
    {
        double rx = canvasWidth > 0 ? canvasX / canvasWidth : 0;
        double ry = canvasHeight > 0 ? canvasY / canvasHeight : 0;
        return new WpfPoint(virtualLeft + rx * virtualWidth, virtualTop + ry * virtualHeight);
    }

    public static WpfRect PhysicalRectToCanvas(
        int left,
        int top,
        int right,
        int bottom,
        int virtualLeft,
        int virtualTop,
        int virtualWidth,
        int virtualHeight,
        double canvasWidth,
        double canvasHeight)
    {
        var tl = PhysicalToCanvas(left, top, virtualLeft, virtualTop, virtualWidth, virtualHeight, canvasWidth, canvasHeight);
        var br = PhysicalToCanvas(right, bottom, virtualLeft, virtualTop, virtualWidth, virtualHeight, canvasWidth, canvasHeight);
        return new WpfRect(
            Math.Min(tl.X, br.X),
            Math.Min(tl.Y, br.Y),
            Math.Max(0, Math.Abs(br.X - tl.X)),
            Math.Max(0, Math.Abs(br.Y - tl.Y)));
    }

    public static Int32Rect PhysicalPointsToBitmapCropRect(
        WpfPoint p1,
        WpfPoint p2,
        int virtualLeft,
        int virtualTop,
        int bitmapWidth,
        int bitmapHeight)
    {
        int x1 = (int)Math.Round(Math.Min(p1.X, p2.X)) - virtualLeft;
        int y1 = (int)Math.Round(Math.Min(p1.Y, p2.Y)) - virtualTop;
        int x2 = (int)Math.Round(Math.Max(p1.X, p2.X)) - virtualLeft;
        int y2 = (int)Math.Round(Math.Max(p1.Y, p2.Y)) - virtualTop;

        int maxW = Math.Max(1, bitmapWidth);
        int maxH = Math.Max(1, bitmapHeight);
        x1 = Math.Clamp(x1, 0, maxW - 1);
        y1 = Math.Clamp(y1, 0, maxH - 1);
        x2 = Math.Clamp(x2, x1 + 1, maxW);
        y2 = Math.Clamp(y2, y1 + 1, maxH);

        return new Int32Rect(x1, y1, x2 - x1, y2 - y1);
    }

    public static Int32Rect ClampRegionToVirtualScreen(SavedRegion region, int virtualWidth, int virtualHeight)
    {
        int x = Math.Clamp(region.X, 0, Math.Max(0, virtualWidth - 8));
        int y = Math.Clamp(region.Y, 0, Math.Max(0, virtualHeight - 8));
        int w = Math.Clamp(region.Width, 8, Math.Max(8, virtualWidth - x));
        int h = Math.Clamp(region.Height, 8, Math.Max(8, virtualHeight - y));
        return new Int32Rect(x, y, Math.Min(w, virtualWidth - x), Math.Min(h, virtualHeight - y));
    }
}
