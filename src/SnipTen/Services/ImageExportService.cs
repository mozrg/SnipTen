using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using SnipTen.Models;
using WpfClipboard = System.Windows.Clipboard;
using WpfDataObject = System.Windows.DataObject;
using WpfRect = System.Windows.Rect;

namespace SnipTen.Services;

public static class ImageExportService
{
    public static BitmapSource RenderComposite(BitmapSource baseImage, IReadOnlyList<AnnotationItem> annotations)
    {
        if (annotations.Count == 0)
            return baseImage;

        int w = baseImage.PixelWidth;
        int h = baseImage.PixelHeight;

        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.PushClip(new RectangleGeometry(new WpfRect(0, 0, w, h)));
            dc.DrawImage(baseImage, new WpfRect(0, 0, w, h));
            AnnotationRenderer.RenderAll(dc, annotations);
            dc.Pop();
        }

        var rtb = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(visual);
        return ScreenCaptureService.NormalizeTo96DpiBgra32(rtb);
    }

    public static bool CopyToClipboard(BitmapSource image)
    {
        // Encode PNG stream too so apps that support PNG clipboard format keep transparency (e.g. Freeform captures)
        byte[] pngBytes;
        using (var ms = new MemoryStream())
        {
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(image));
            encoder.Save(ms);
            pngBytes = ms.ToArray();
        }

        for (int attempt = 0; attempt < 6; attempt++)
        {
            try
            {
                var data = new WpfDataObject();
                data.SetImage(image);
                data.SetData("PNG", new MemoryStream(pngBytes), false);
                WpfClipboard.SetDataObject(data, true);
                return true;
            }
            catch
            {
                Thread.Sleep(25);
            }
        }
        return false;
    }

    public static void SaveToFile(BitmapSource image, string filePath, SaveImageFormat format)
    {
        var dir = Path.GetDirectoryName(filePath);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);

        BitmapEncoder encoder;
        BitmapSource toEncode = image;

        switch (format)
        {
            case SaveImageFormat.Jpeg:
                toEncode = FlattenOnWhite(image);
                encoder = new JpegBitmapEncoder { QualityLevel = 95 };
                break;
            case SaveImageFormat.Bmp:
                toEncode = FlattenOnWhite(image);
                encoder = new BmpBitmapEncoder();
                break;
            default:
                encoder = new PngBitmapEncoder();
                break;
        }

        encoder.Frames.Add(BitmapFrame.Create(toEncode));
        using var fs = new FileStream(filePath, FileMode.Create, FileAccess.Write, FileShare.None);
        encoder.Save(fs);
    }

    public static string? AutoSave(BitmapSource image, AppSettings settings)
    {
        try
        {
            string folder = string.IsNullOrWhiteSpace(settings.AutoSaveFolder)
                ? AppSettings.GetDefaultScreenshotsFolder()
                : settings.AutoSaveFolder;

            Directory.CreateDirectory(folder);

            string ext = settings.DefaultSaveFormat switch
            {
                SaveImageFormat.Jpeg => ".jpg",
                SaveImageFormat.Bmp => ".bmp",
                _ => ".png"
            };

            string prefix = settings.Language.Equals("en", StringComparison.OrdinalIgnoreCase)
                ? "Screenshot"
                : "Снимок экрана";

            string baseName = $"{prefix} {DateTime.Now:yyyy-MM-dd HHmmss}";
            string fullPath = Path.Combine(folder, baseName + ext);

            int counter = 1;
            while (File.Exists(fullPath))
            {
                fullPath = Path.Combine(folder, $"{baseName} ({counter}){ext}");
                counter++;
            }

            SaveToFile(image, fullPath, settings.DefaultSaveFormat);
            return fullPath;
        }
        catch
        {
            return null;
        }
    }

    private static BitmapSource FlattenOnWhite(BitmapSource image)
    {
        int w = image.PixelWidth;
        int h = image.PixelHeight;
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(System.Windows.Media.Brushes.White, null, new WpfRect(0, 0, w, h));
            dc.DrawImage(image, new WpfRect(0, 0, w, h));
        }

        var rtb = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(visual);
        rtb.Freeze();
        return rtb;
    }

    public static SaveImageFormat FormatFromExtension(string filePath)
    {
        var ext = Path.GetExtension(filePath).ToLowerInvariant();
        return ext switch
        {
            ".jpg" or ".jpeg" => SaveImageFormat.Jpeg,
            ".bmp" => SaveImageFormat.Bmp,
            _ => SaveImageFormat.Png
        };
    }
}
