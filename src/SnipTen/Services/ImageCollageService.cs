using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using SnipTen.Models;
using MediaColor = System.Windows.Media.Color;
using WpfRect = System.Windows.Rect;

namespace SnipTen.Services;

/// <summary>
/// Combines two screenshots side-by-side (Right — ideal for Before/After) or stacked vertically (Bottom)
/// into a single crisp 96-DPI composite image.
/// </summary>
public static class ImageCollageService
{
    public static BitmapSource Stitch(
        BitmapSource first,
        BitmapSource second,
        StitchDirection direction,
        int gapPx = 8,
        MediaColor? backgroundColor = null)
    {
        var a = ScreenCaptureService.NormalizeTo96DpiBgra32(first);
        var b = ScreenCaptureService.NormalizeTo96DpiBgra32(second);
        int gap = Math.Clamp(gapPx, 0, 64);

        int outW, outH;
        double ax, ay, bx, by;
        if (direction == StitchDirection.Right)
        {
            outW = a.PixelWidth + gap + b.PixelWidth;
            outH = Math.Max(a.PixelHeight, b.PixelHeight);
            ax = 0;
            ay = Math.Floor((outH - a.PixelHeight) * 0.5);
            bx = a.PixelWidth + gap;
            by = Math.Floor((outH - b.PixelHeight) * 0.5);
        }
        else
        {
            outW = Math.Max(a.PixelWidth, b.PixelWidth);
            outH = a.PixelHeight + gap + b.PixelHeight;
            ax = Math.Floor((outW - a.PixelWidth) * 0.5);
            ay = 0;
            bx = Math.Floor((outW - b.PixelWidth) * 0.5);
            by = a.PixelHeight + gap;
        }

        var bg = backgroundColor ?? MediaColor.FromRgb(0x18, 0x1A, 0x20);
        var bgBrush = new SolidColorBrush(bg);
        bgBrush.Freeze();

        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(bgBrush, null, new WpfRect(0, 0, outW, outH));
            dc.DrawImage(a, new WpfRect(ax, ay, a.PixelWidth, a.PixelHeight));
            dc.DrawImage(b, new WpfRect(bx, by, b.PixelWidth, b.PixelHeight));
        }

        var rtb = new RenderTargetBitmap(outW, outH, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(visual);
        return ScreenCaptureService.NormalizeTo96DpiBgra32(rtb);
    }
}
