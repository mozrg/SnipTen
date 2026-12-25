using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using SnipTen.Models;
using MediaColor = System.Windows.Media.Color;
using WpfPoint = System.Windows.Point;
using WpfRect = System.Windows.Rect;

namespace SnipTen.Services;

/// <summary>
/// Stamps a crisp translucent text and/or PNG logo watermark onto a screenshot with readable contrast shadow.
/// </summary>
public static class WatermarkService
{
    public static bool HasContent(AppSettings settings)
    {
        return !string.IsNullOrWhiteSpace(settings.WatermarkText) ||
               (!string.IsNullOrWhiteSpace(settings.WatermarkImagePath) && File.Exists(settings.WatermarkImagePath));
    }

    public static BitmapSource ApplyWatermark(BitmapSource source, AppSettings settings)
    {
        if (!HasContent(settings))
            return source;

        var norm = ScreenCaptureService.NormalizeTo96DpiBgra32(source);
        int w = norm.PixelWidth;
        int h = norm.PixelHeight;
        double opacity = Math.Clamp(settings.WatermarkOpacity, 10, 100) / 100.0;
        double margin = Math.Clamp(Math.Min(w, h) * 0.025, 12.0, 36.0);

        BitmapSource? logo = TryLoadLogo(settings.WatermarkImagePath, w, h);
        string text = settings.WatermarkText?.Trim() ?? "";
        FormattedText? ft = null;
        if (!string.IsNullOrEmpty(text))
        {
            double fontSize = Math.Clamp(settings.WatermarkFontSize, 10, 72);
            var typeface = new Typeface(
                new System.Windows.Media.FontFamily("Segoe UI"),
                FontStyles.Normal,
                FontWeights.SemiBold,
                FontStretches.Normal);
            ft = new FormattedText(
                text,
                CultureInfo.CurrentUICulture,
                System.Windows.FlowDirection.LeftToRight,
                typeface,
                fontSize,
                System.Windows.Media.Brushes.White,
                1.0);
        }

        if (logo == null && ft == null)
            return norm;

        double logoW = logo != null ? logo.PixelWidth : 0;
        double logoH = logo != null ? logo.PixelHeight : 0;
        double gap = (logo != null && ft != null) ? 8.0 : 0.0;
        double textW = ft != null ? ft.WidthIncludingTrailingWhitespace : 0;
        double textH = ft != null ? ft.Height : 0;

        double contentW = logoW + gap + textW;
        double contentH = Math.Max(logoH, textH);
        const double padX = 10.0;
        const double padY = 6.0;
        double pillW = contentW + padX * 2;
        double pillH = contentH + padY * 2;

        double x, y;
        switch (settings.WatermarkPosition)
        {
            case WatermarkPosition.TopLeft:
                x = margin;
                y = margin;
                break;
            case WatermarkPosition.TopRight:
                x = Math.Max(margin, w - margin - pillW);
                y = margin;
                break;
            case WatermarkPosition.BottomLeft:
                x = margin;
                y = Math.Max(margin, h - margin - pillH);
                break;
            case WatermarkPosition.Center:
                x = Math.Max(0, (w - pillW) * 0.5);
                y = Math.Max(0, (h - pillH) * 0.5);
                break;
            case WatermarkPosition.Custom:
                double cx = Math.Clamp(settings.WatermarkCustomX, 0.04, 0.96) * w;
                double cy = Math.Clamp(settings.WatermarkCustomY, 0.04, 0.96) * h;
                x = Math.Clamp(cx - pillW * 0.5, 4, Math.Max(4, w - pillW - 4));
                y = Math.Clamp(cy - pillH * 0.5, 4, Math.Max(4, h - pillH - 4));
                break;
            default: // BottomRight
                x = Math.Max(margin, w - margin - pillW);
                y = Math.Max(margin, h - margin - pillH);
                break;
        }

        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawImage(norm, new WpfRect(0, 0, w, h));

            dc.PushOpacity(opacity);
            try
            {
                var pillBrush = new SolidColorBrush(MediaColor.FromArgb(0x9A, 0x0E, 0x10, 0x16));
                var borderPen = new System.Windows.Media.Pen(new SolidColorBrush(MediaColor.FromArgb(0x45, 0xFF, 0xFF, 0xFF)), 1.0);
                pillBrush.Freeze();
                borderPen.Freeze();
                dc.DrawRoundedRectangle(pillBrush, borderPen, new WpfRect(x, y, pillW, pillH), 7, 7);

                double curX = x + padX;
                if (logo != null)
                {
                    double ly = y + padY + (contentH - logoH) * 0.5;
                    dc.DrawImage(logo, new WpfRect(curX, ly, logoW, logoH));
                    curX += logoW + gap;
                }

                if (ft != null)
                {
                    double ty = y + padY + (contentH - textH) * 0.5;
                    var shadowBrush = new SolidColorBrush(MediaColor.FromArgb(0xB0, 0x00, 0x00, 0x00));
                    shadowBrush.Freeze();
                    var shadowFt = new FormattedText(
                        text,
                        CultureInfo.CurrentUICulture,
                        System.Windows.FlowDirection.LeftToRight,
                        new Typeface(new System.Windows.Media.FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal),
                        Math.Clamp(settings.WatermarkFontSize, 10, 72),
                        shadowBrush,
                        1.0);
                    dc.DrawText(shadowFt, new WpfPoint(curX + 1.0, ty + 1.0));
                    dc.DrawText(ft, new WpfPoint(curX, ty));
                }
            }
            finally
            {
                dc.Pop();
            }
        }

        var rtb = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(visual);
        return ScreenCaptureService.NormalizeTo96DpiBgra32(rtb);
    }

    private static BitmapSource? TryLoadLogo(string? path, int canvasW, int canvasH)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return null;
        try
        {
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.UriSource = new Uri(path, UriKind.Absolute);
            bmp.EndInit();
            bmp.Freeze();

            int maxDim = Math.Clamp((int)Math.Round(Math.Min(canvasW, canvasH) * 0.10), 22, 128);
            int curMax = Math.Max(bmp.PixelWidth, bmp.PixelHeight);
            if (curMax <= maxDim)
                return ScreenCaptureService.NormalizeTo96DpiBgra32(bmp);

            double scale = (double)maxDim / curMax;
            var scaled = new TransformedBitmap(bmp, new ScaleTransform(scale, scale));
            scaled.Freeze();
            return ScreenCaptureService.NormalizeTo96DpiBgra32(scaled);
        }
        catch
        {
            return null;
        }
    }
}
