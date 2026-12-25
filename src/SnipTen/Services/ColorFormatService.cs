using System.Globalization;
using SnipTen.Models;

namespace SnipTen.Services;

/// <summary>
/// Formats sampled RGB screen colors into HEX (#RRGGBB / RRGGBB), RGB, or HSL strings for the eyedropper picker.
/// </summary>
public static class ColorFormatService
{
    public static string FormatColor(byte r, byte g, byte b, ColorPickerFormat format)
    {
        return format switch
        {
            ColorPickerFormat.HexNoHash => $"{r:X2}{g:X2}{b:X2}",
            ColorPickerFormat.Rgb => string.Create(CultureInfo.InvariantCulture, $"rgb({r}, {g}, {b})"),
            ColorPickerFormat.Hsl => FormatHsl(r, g, b),
            _ => $"#{r:X2}{g:X2}{b:X2}"
        };
    }

    private static string FormatHsl(byte rByte, byte gByte, byte bByte)
    {
        double r = rByte / 255.0;
        double g = gByte / 255.0;
        double b = bByte / 255.0;

        double max = Math.Max(r, Math.Max(g, b));
        double min = Math.Min(r, Math.Min(g, b));
        double l = (max + min) * 0.5;
        double h = 0.0;
        double s = 0.0;

        double d = max - min;
        if (d > 1e-6)
        {
            s = l > 0.5 ? d / (2.0 - max - min) : d / (max + min);
            if (Math.Abs(max - r) < 1e-6)
                h = (g - b) / d + (g < b ? 6.0 : 0.0);
            else if (Math.Abs(max - g) < 1e-6)
                h = (b - r) / d + 2.0;
            else
                h = (r - g) / d + 4.0;
            h *= 60.0;
        }

        int hDeg = (int)Math.Round(h) % 360;
        int sPct = (int)Math.Round(s * 100.0);
        int lPct = (int)Math.Round(l * 100.0);
        return string.Create(CultureInfo.InvariantCulture, $"hsl({hDeg}, {sPct}%, {lPct}%)");
    }
}
