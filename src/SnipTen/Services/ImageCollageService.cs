using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using SnipTen.Models;
using MediaColor = System.Windows.Media.Color;
using WpfPoint = System.Windows.Point;
using WpfRect = System.Windows.Rect;

namespace SnipTen.Services;

public enum StitchBackground
{
    Dark = 0,
    Light = 1,
    Transparent = 2
}

/// <summary>
/// Combines two screenshots side-by-side (Right — ideal for Before/After) or stacked vertically (Bottom)
/// into a single crisp 96-DPI composite image, with optional gap, background and "Before / After" badges.
/// </summary>
public static class ImageCollageService
{
    public static MediaColor GetBackgroundColor(StitchBackground bg) => bg switch
    {
        StitchBackground.Light => MediaColor.FromRgb(0xF3, 0xF4, 0xF6),
        StitchBackground.Transparent => Colors.Transparent,
        _ => MediaColor.FromRgb(0x18, 0x1A, 0x20)
    };

    public static BitmapSource Stitch(
        BitmapSource first,
        BitmapSource second,
        StitchDirection direction,
        int gapPx = 8,
        MediaColor? backgroundColor = null,
        string? firstBadge = null,
        string? secondBadge = null)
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
            if (bg.A > 0)
                dc.DrawRectangle(bgBrush, null, new WpfRect(0, 0, outW, outH));
            var aRect = new WpfRect(ax, ay, a.PixelWidth, a.PixelHeight);
            var bRect = new WpfRect(bx, by, b.PixelWidth, b.PixelHeight);
            dc.DrawImage(a, aRect);
            dc.DrawImage(b, bRect);

            if (!string.IsNullOrWhiteSpace(firstBadge))
                DrawBadge(dc, aRect, firstBadge!.Trim(), MediaColor.FromRgb(0x3A, 0x3F, 0x4B));
            if (!string.IsNullOrWhiteSpace(secondBadge))
                DrawBadge(dc, bRect, secondBadge!.Trim(), MediaColor.FromRgb(0x1F, 0x8F, 0x5F));
        }

        var rtb = new RenderTargetBitmap(outW, outH, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(visual);
        return ScreenCaptureService.NormalizeTo96DpiBgra32(rtb);
    }

    private static void DrawBadge(DrawingContext dc, WpfRect imageRect, string text, MediaColor fill)
    {
        double minSide = Math.Min(imageRect.Width, imageRect.Height);
        double fontSize = Math.Clamp(minSide * 0.045, 12.0, 30.0);
        var ft = new FormattedText(
            text,
            CultureInfo.CurrentUICulture,
            System.Windows.FlowDirection.LeftToRight,
            new Typeface(new System.Windows.Media.FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal),
            fontSize,
            System.Windows.Media.Brushes.White,
            1.0);

        double padX = fontSize * 0.7, padY = fontSize * 0.32;
        double margin = Math.Clamp(minSide * 0.03, 8.0, 24.0);
        var pill = new WpfRect(imageRect.X + margin, imageRect.Y + margin, ft.Width + padX * 2, ft.Height + padY * 2);
        if (pill.Right > imageRect.Right || pill.Bottom > imageRect.Bottom) return;

        var fillBrush = new SolidColorBrush(MediaColor.FromArgb(0xE6, fill.R, fill.G, fill.B));
        fillBrush.Freeze();
        var pen = new System.Windows.Media.Pen(new SolidColorBrush(MediaColor.FromArgb(0x55, 0xFF, 0xFF, 0xFF)), 1.0);
        pen.Freeze();
        double r = pill.Height * 0.5;
        dc.DrawRoundedRectangle(fillBrush, pen, pill, r, r);
        dc.DrawText(ft, new WpfPoint(pill.X + padX, pill.Y + padY));
    }
}
