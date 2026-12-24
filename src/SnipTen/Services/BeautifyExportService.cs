using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using MediaBrush = System.Windows.Media.Brush;
using MediaColor = System.Windows.Media.Color;
using MediaColorConverter = System.Windows.Media.ColorConverter;
using WpfPoint = System.Windows.Point;
using WpfRect = System.Windows.Rect;

namespace SnipTen.Services;

public sealed record BeautifyPreset(string NameRu, string NameEn, MediaColor StartColor, MediaColor EndColor, bool IsTransparent = false)
{
    public MediaBrush CreateBrush()
    {
        if (IsTransparent) return System.Windows.Media.Brushes.Transparent;
        if (StartColor == EndColor)
        {
            var b = new SolidColorBrush(StartColor);
            b.Freeze();
            return b;
        }
        var lg = new LinearGradientBrush(StartColor, EndColor, new WpfPoint(0, 0), new WpfPoint(1, 1));
        lg.Freeze();
        return lg;
    }
}

public sealed class BeautifyOptions
{
    public int PresetIndex { get; set; } = 0;
    public MediaColor CustomSolidColor { get; set; } = MediaColor.FromRgb(0x7B, 0x6C, 0xF6);
    public bool UseCustomSolid { get; set; }
    public int Padding { get; set; } = 52;
    public int CornerRadius { get; set; } = 14;
    public double ShadowOpacity { get; set; } = 0.6;
    public int AspectModeIndex { get; set; } = 0; // 0=Auto, 1=16:9, 2=4:3, 3=1:1
}

public static class BeautifyExportService
{
    public static IReadOnlyList<BeautifyPreset> Presets { get; } =
    [
        new("Фиалка", "Violet", MediaColor.FromRgb(0x7F, 0x73, 0xF5), MediaColor.FromRgb(0x63, 0x56, 0xE5)),
        new("SnipTen", "SnipTen", MediaColor.FromRgb(0x2F, 0x4B, 0xE0), MediaColor.FromRgb(0x26, 0x8F, 0xF5)),
        new("Закат", "Sunset", MediaColor.FromRgb(0xFF, 0x6B, 0x6B), MediaColor.FromRgb(0xFF, 0xA8, 0x4C)),
        new("Изумруд", "Mint", MediaColor.FromRgb(0x0E, 0xA5, 0xE9), MediaColor.FromRgb(0x10, 0xB9, 0x81)),
        new("Графит", "Slate", MediaColor.FromRgb(0x25, 0x2C, 0x3F), MediaColor.FromRgb(0x12, 0x16, 0x22)),
        new("Жемчуг", "Pearl", MediaColor.FromRgb(0xEE, 0xF2, 0xF8), MediaColor.FromRgb(0xD8, 0xE2, 0xF2)),
        new("Аврора", "Aurora", MediaColor.FromRgb(0xEC, 0x48, 0x99), MediaColor.FromRgb(0x63, 0x66, 0xF1)),
        new("Прозрачный", "Transparent", Colors.Transparent, Colors.Transparent, IsTransparent: true)
    ];

    public static MediaColor ParseHex(string? hex, MediaColor fallback)
    {
        try
        {
            if (!string.IsNullOrWhiteSpace(hex) && MediaColorConverter.ConvertFromString(hex) is MediaColor c)
                return c;
        }
        catch { }
        return fallback;
    }

    public static BitmapSource RenderBeautified(BitmapSource source, BeautifyOptions opt)
    {
        int imgW = Math.Max(1, source.PixelWidth);
        int imgH = Math.Max(1, source.PixelHeight);
        int pad = Math.Clamp(opt.Padding, 0, 180);
        double radius = Math.Clamp(opt.CornerRadius, 0, Math.Min(48, Math.Min(imgW, imgH) / 2.0));
        double shadowOp = Math.Clamp(opt.ShadowOpacity, 0.0, 1.0);

        int outW = imgW + pad * 2;
        int outH = imgH + pad * 2;

        // Optional fixed presentation aspect ratios (16:9, 4:3, 1:1) expand canvas cleanly without cropping screenshot
        double? targetAspect = opt.AspectModeIndex switch
        {
            1 => 16.0 / 9.0,
            2 => 4.0 / 3.0,
            3 => 1.0,
            _ => null
        };

        if (targetAspect.HasValue)
        {
            double cur = (double)outW / outH;
            if (cur < targetAspect.Value)
                outW = (int)Math.Ceiling(outH * targetAspect.Value);
            else if (cur > targetAspect.Value)
                outH = (int)Math.Ceiling(outW / targetAspect.Value);
        }

        double imgX = Math.Round((outW - imgW) * 0.5);
        double imgY = Math.Round((outH - imgH) * 0.5);
        var imgRect = new WpfRect(imgX, imgY, imgW, imgH);

        MediaBrush bgBrush;
        if (opt.UseCustomSolid)
        {
            bgBrush = new SolidColorBrush(opt.CustomSolidColor);
            bgBrush.Freeze();
        }
        else
        {
            int idx = Math.Clamp(opt.PresetIndex, 0, Presets.Count - 1);
            bgBrush = Presets[idx].CreateBrush();
        }

        // Compose cleanly with shadow ONLY on the silhouette behind the image so the screenshot stays 100% razor-sharp!
        var rootVisual = new DrawingVisual();
        using (var dc = rootVisual.RenderOpen())
        {
            if (bgBrush != System.Windows.Media.Brushes.Transparent)
            {
                dc.DrawRectangle(bgBrush, null, new WpfRect(0, 0, outW, outH));
            }
        }

        if (shadowOp > 0.01)
        {
            var shadowVisual = new DrawingVisual
            {
                Effect = new DropShadowEffect
                {
                    Color = Colors.Black,
                    Direction = 270,
                    ShadowDepth = Math.Clamp(pad * 0.22, 4, 24),
                    BlurRadius = Math.Clamp(pad * 0.58, 12, 60),
                    Opacity = shadowOp * 0.65,
                    RenderingBias = RenderingBias.Performance
                }
            };
            using (var sdc = shadowVisual.RenderOpen())
            {
                var shadowClip = new RectangleGeometry(imgRect, radius, radius);
                sdc.DrawGeometry(new SolidColorBrush(MediaColor.FromRgb(0x18, 0x18, 0x18)), null, shadowClip);
            }
            rootVisual.Children.Add(shadowVisual);
        }

        var imageVisual = new DrawingVisual();
        using (var idc = imageVisual.RenderOpen())
        {
            var clipGeo = new RectangleGeometry(imgRect, radius, radius);
            clipGeo.Freeze();
            idc.PushClip(clipGeo);
            RenderOptions.SetBitmapScalingMode(imageVisual, BitmapScalingMode.HighQuality);
            idc.DrawImage(source, imgRect);
            idc.Pop();

            // Subtle 1px inner border ring for polished definition on light/dark backgrounds
            var ringPen = new System.Windows.Media.Pen(new SolidColorBrush(MediaColor.FromArgb(0x28, 0xFF, 0xFF, 0xFF)), 1.0);
            idc.DrawRoundedRectangle(null, ringPen, new WpfRect(imgRect.X + 0.5, imgRect.Y + 0.5, Math.Max(0, imgRect.Width - 1), Math.Max(0, imgRect.Height - 1)), radius, radius);
        }
        rootVisual.Children.Add(imageVisual);

        var rtb = new RenderTargetBitmap(outW, outH, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(rootVisual);
        return ScreenCaptureService.NormalizeTo96DpiBgra32(rtb);
    }
}
