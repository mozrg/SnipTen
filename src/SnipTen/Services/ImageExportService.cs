using System.Globalization;
using System.IO;
using System.Text;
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
            AnnotationRenderer.RenderAll(dc, annotations, baseImage);
            dc.Pop();
        }

        var rtb = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(visual);
        return ScreenCaptureService.NormalizeTo96DpiBgra32(rtb);
    }

    public static long LastInternalCopyTick { get; private set; }

    public static bool CopyToClipboard(BitmapSource image)
    {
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
                LastInternalCopyTick = Environment.TickCount64;
                var data = new WpfDataObject();
                data.SetImage(image);
                data.SetData("PNG", new MemoryStream(pngBytes), false);
                WpfClipboard.SetDataObject(data, true);
                LastInternalCopyTick = Environment.TickCount64;
                return true;
            }
            catch
            {
                Thread.Sleep(25);
            }
        }
        return false;
    }

    /// <summary>
    /// Reads an image from the Windows clipboard (PNG stream with alpha, DIB/bitmap, or copied image file path).
    /// </summary>
    public static BitmapSource? TryReadImageFromClipboard()
    {
        try
        {
            // 1. Prefer PNG stream so 32-bit alpha transparency from browsers / Figma / SnipTen is preserved
            if (WpfClipboard.ContainsData("PNG"))
            {
                var raw = WpfClipboard.GetData("PNG");
                if (raw is MemoryStream ms && ms.Length > 0)
                {
                    ms.Position = 0;
                    var dec = new PngBitmapDecoder(ms, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
                    if (dec.Frames.Count > 0)
                        return ScreenCaptureService.NormalizeTo96DpiBgra32(dec.Frames[0]);
                }
            }

            // 2. Standard clipboard bitmap
            if (WpfClipboard.ContainsImage())
            {
                var img = WpfClipboard.GetImage();
                if (img != null && img.PixelWidth > 0 && img.PixelHeight > 0)
                    return ScreenCaptureService.NormalizeTo96DpiBgra32(img);
            }

            // 3. Copied image file in Explorer (Ctrl+C on a .png / .jpg / .bmp file)
            if (WpfClipboard.ContainsFileDropList())
            {
                var files = WpfClipboard.GetFileDropList();
                if (files != null && files.Count > 0)
                {
                    string? first = files[0];
                    if (!string.IsNullOrWhiteSpace(first) && File.Exists(first))
                    {
                        string ext = Path.GetExtension(first).ToLowerInvariant();
                        if (ext is ".png" or ".jpg" or ".jpeg" or ".bmp" or ".gif" or ".tif" or ".tiff")
                        {
                            var bmp = new BitmapImage();
                            bmp.BeginInit();
                            bmp.CacheOption = BitmapCacheOption.OnLoad;
                            bmp.UriSource = new Uri(first, UriKind.Absolute);
                            bmp.EndInit();
                            bmp.Freeze();
                            return ScreenCaptureService.NormalizeTo96DpiBgra32(bmp);
                        }
                    }
                }
            }
        }
        catch { }

        return null;
    }

    /// <summary>
    /// Precision 1-pixel keyboard adjustment for selection / crop frames:
    /// - resize == false: translates entire frame by (dx, dy) clamped within [0..maxWidth, 0..maxHeight].
    /// - resize == true &amp; topLeftEdge == false: adjusts right/bottom edge (Width += dx, Height += dy).
    /// - resize == true &amp; topLeftEdge == true: adjusts left/top edge keeping right/bottom anchored.
    /// </summary>
    public static Int32Rect NudgeSelectionRect(
        Int32Rect rect,
        int maxWidth,
        int maxHeight,
        int dx,
        int dy,
        bool resize,
        bool topLeftEdge = false,
        int minSize = 8)
    {
        maxWidth = Math.Max(minSize, maxWidth);
        maxHeight = Math.Max(minSize, maxHeight);
        int w = Math.Clamp(rect.Width, minSize, maxWidth);
        int h = Math.Clamp(rect.Height, minSize, maxHeight);
        int x = Math.Clamp(rect.X, 0, maxWidth - w);
        int y = Math.Clamp(rect.Y, 0, maxHeight - h);

        if (!resize)
        {
            int nx = Math.Clamp(x + dx, 0, maxWidth - w);
            int ny = Math.Clamp(y + dy, 0, maxHeight - h);
            return new Int32Rect(nx, ny, w, h);
        }

        if (topLeftEdge)
        {
            int right = x + w;
            int bottom = y + h;
            int nl = Math.Clamp(x + dx, 0, right - minSize);
            int nt = Math.Clamp(y + dy, 0, bottom - minSize);
            return new Int32Rect(nl, nt, right - nl, bottom - nt);
        }

        int nw = Math.Clamp(w + dx, minSize, maxWidth - x);
        int nh = Math.Clamp(h + dy, minSize, maxHeight - y);
        return new Int32Rect(x, y, nw, nh);
    }

    // ==================== CANVAS TRANSFORMS (rotate / flip / resize / auto-trim) ====================

    public static BitmapSource Rotate90(BitmapSource source, bool clockwise)
    {
        var tb = new TransformedBitmap(ScreenCaptureService.NormalizeTo96DpiBgra32(source), new RotateTransform(clockwise ? 90 : 270));
        return ScreenCaptureService.NormalizeTo96DpiBgra32(tb);
    }

    public static BitmapSource Flip(BitmapSource source, bool horizontal)
    {
        var tb = new TransformedBitmap(
            ScreenCaptureService.NormalizeTo96DpiBgra32(source),
            new ScaleTransform(horizontal ? -1 : 1, horizontal ? 1 : -1));
        return ScreenCaptureService.NormalizeTo96DpiBgra32(tb);
    }

    public static BitmapSource ResizeBitmap(BitmapSource source, int targetWidth, int targetHeight)
    {
        var src = ScreenCaptureService.NormalizeTo96DpiBgra32(source);
        int w = Math.Clamp(targetWidth, 1, 16384);
        int h = Math.Clamp(targetHeight, 1, 16384);
        if (w == src.PixelWidth && h == src.PixelHeight) return src;

        var visual = new DrawingVisual();
        RenderOptions.SetBitmapScalingMode(visual, BitmapScalingMode.HighQuality);
        using (var dc = visual.RenderOpen())
        {
            dc.DrawImage(src, new WpfRect(0, 0, w, h));
        }
        var rtb = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(visual);
        return ScreenCaptureService.NormalizeTo96DpiBgra32(rtb);
    }

    /// <summary>
    /// Computes the (w,h) for a resize that keeps aspect ratio when only one side is known.
    /// </summary>
    public static (int Width, int Height) FitSizeKeepingAspect(int srcW, int srcH, int? targetW, int? targetH)
    {
        srcW = Math.Max(1, srcW);
        srcH = Math.Max(1, srcH);
        if (targetW is > 0 && targetH is > 0) return (targetW.Value, targetH.Value);
        if (targetW is > 0) return (targetW.Value, Math.Max(1, (int)Math.Round(targetW.Value * (double)srcH / srcW)));
        if (targetH is > 0) return (Math.Max(1, (int)Math.Round(targetH.Value * (double)srcW / srcH)), targetH.Value);
        return (srcW, srcH);
    }

    /// <summary>
    /// Finds the content rectangle after removing uniform solid-colored borders (window chrome, white margins, etc.).
    /// Returns null when nothing can be trimmed.
    /// </summary>
    public static Int32Rect? FindSolidBorderTrimRect(BitmapSource source, int tolerance = 14, int paddingPx = 2)
    {
        var src = ScreenCaptureService.NormalizeTo96DpiBgra32(source);
        int w = src.PixelWidth, h = src.PixelHeight;
        if (w < 4 || h < 4) return null;

        int stride = w * 4;
        var px = new byte[stride * h];
        src.CopyPixels(px, stride, 0);

        // Reference color = top-left pixel
        byte rb = px[0], rg = px[1], rr = px[2], ra = px[3];
        bool Same(int x, int y)
        {
            int i = y * stride + x * 4;
            return Math.Abs(px[i] - rb) <= tolerance
                && Math.Abs(px[i + 1] - rg) <= tolerance
                && Math.Abs(px[i + 2] - rr) <= tolerance
                && Math.Abs(px[i + 3] - ra) <= tolerance;
        }
        bool RowSolid(int y) { for (int x = 0; x < w; x++) if (!Same(x, y)) return false; return true; }
        bool ColSolid(int x, int y0, int y1) { for (int y = y0; y <= y1; y++) if (!Same(x, y)) return false; return true; }

        int top = 0; while (top < h && RowSolid(top)) top++;
        if (top >= h) return null; // whole image is a single color
        int bottom = h - 1; while (bottom > top && RowSolid(bottom)) bottom--;
        int left = 0; while (left < w && ColSolid(left, top, bottom)) left++;
        int right = w - 1; while (right > left && ColSolid(right, top, bottom)) right--;

        int pad = Math.Max(0, paddingPx);
        left = Math.Max(0, left - pad);
        top = Math.Max(0, top - pad);
        right = Math.Min(w - 1, right + pad);
        bottom = Math.Min(h - 1, bottom + pad);

        int cw = right - left + 1, ch = bottom - top + 1;
        if (cw >= w && ch >= h) return null;
        if (cw < 4 || ch < 4) return null;
        return new Int32Rect(left, top, cw, ch);
    }

    public static BitmapSource? AutoTrimSolidBorders(BitmapSource source, int tolerance = 14, int paddingPx = 2)
    {
        var rect = FindSolidBorderTrimRect(source, tolerance, paddingPx);
        if (rect == null) return null;
        return ScreenCaptureService.CropBitmap(ScreenCaptureService.NormalizeTo96DpiBgra32(source), rect.Value);
    }

    public static string GetExtension(SaveImageFormat format) => format switch
    {
        SaveImageFormat.Jpeg => ".jpg",
        SaveImageFormat.Bmp => ".bmp",
        SaveImageFormat.Gif => ".gif",
        SaveImageFormat.Tiff => ".tiff",
        SaveImageFormat.Ico => ".ico",
        SaveImageFormat.Pdf => ".pdf",
        _ => ".png"
    };

    public static string GetDisplayLabel(SaveImageFormat format) => format switch
    {
        SaveImageFormat.Jpeg => "JPEG",
        SaveImageFormat.Bmp => "BMP",
        SaveImageFormat.Gif => "GIF",
        SaveImageFormat.Tiff => "TIFF",
        SaveImageFormat.Ico => "ICO",
        SaveImageFormat.Pdf => "PDF",
        _ => "PNG"
    };

    public static SaveImageFormat FormatFromExtension(string filePath)
    {
        var ext = Path.GetExtension(filePath).ToLowerInvariant();
        return ext switch
        {
            ".jpg" or ".jpeg" => SaveImageFormat.Jpeg,
            ".bmp" => SaveImageFormat.Bmp,
            ".gif" => SaveImageFormat.Gif,
            ".tif" or ".tiff" => SaveImageFormat.Tiff,
            ".ico" => SaveImageFormat.Ico,
            ".pdf" => SaveImageFormat.Pdf,
            _ => SaveImageFormat.Png
        };
    }

    public static void SaveToFile(BitmapSource image, string filePath, SaveImageFormat format)
    {
        var dir = Path.GetDirectoryName(filePath);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);

        if (format == SaveImageFormat.Ico)
        {
            SaveAsIco(image, filePath);
            return;
        }

        if (format == SaveImageFormat.Pdf)
        {
            SaveAsPdf(image, filePath);
            return;
        }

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
            case SaveImageFormat.Gif:
                encoder = new GifBitmapEncoder();
                break;
            case SaveImageFormat.Tiff:
                encoder = new TiffBitmapEncoder { Compression = TiffCompressOption.Zip };
                break;
            default:
                encoder = new PngBitmapEncoder();
                break;
        }

        encoder.Frames.Add(BitmapFrame.Create(toEncode));
        using var fs = new FileStream(filePath, FileMode.Create, FileAccess.Write, FileShare.None);
        encoder.Save(fs);
    }

    public static List<string> SaveToMultipleFormats(
        BitmapSource image,
        string filePathWithOrWithoutExt,
        IEnumerable<SaveImageFormat> formats)
    {
        var formatList = formats.Distinct().ToList();
        if (formatList.Count == 0) formatList.Add(SaveImageFormat.Png);

        string dir = Path.GetDirectoryName(filePathWithOrWithoutExt) ?? "";
        string baseName = Path.GetFileNameWithoutExtension(filePathWithOrWithoutExt);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

        var savedPaths = new List<string>(formatList.Count);
        foreach (var fmt in formatList)
        {
            string outPath = Path.Combine(dir, baseName + GetExtension(fmt));
            SaveToFile(image, outPath, fmt);
            savedPaths.Add(outPath);
        }
        return savedPaths;
    }

    public static string? AutoSave(BitmapSource image, AppSettings settings, string? foregroundAppName = null, CaptureMode mode = CaptureMode.Rectangle)
    {
        return AutoSaveAll(image, settings, foregroundAppName, mode).FirstOrDefault();
    }

    public static List<string> AutoSaveAll(BitmapSource image, AppSettings settings, string? foregroundAppName = null, CaptureMode mode = CaptureMode.Rectangle)
    {
        if (!settings.AutoSaveScreenshots) return [];

        try
        {
            DateTime now = DateTime.Now;
            string baseFolder = string.IsNullOrWhiteSpace(settings.AutoSaveFolder)
                ? AppSettings.GetDefaultScreenshotsFolder()
                : settings.AutoSaveFolder;
            string folder = FileOrganizationService.ResolveTargetDirectory(baseFolder, settings.OrganizeByYearMonth, now);

            Directory.CreateDirectory(folder);

            var formats = settings.GetEffectiveSaveFormats();
            string prefix = settings.Language.Equals("en", StringComparison.OrdinalIgnoreCase)
                ? "Screenshot"
                : "Снимок экрана";

            string baseName = FileOrganizationService.FormatFileName(
                settings.FileNameTemplate,
                prefix,
                now,
                foregroundAppName,
                FileOrganizationService.GetModeToken(mode),
                image.PixelWidth,
                image.PixelHeight);

            int counter = 0;
            string chosenBase;
            while (true)
            {
                string candidate = counter == 0 ? baseName : $"{baseName} ({counter})";
                bool conflict = formats.Any(f => File.Exists(Path.Combine(folder, candidate + GetExtension(f))));
                if (!conflict)
                {
                    chosenBase = candidate;
                    break;
                }
                counter++;
            }

            return SaveToMultipleFormats(image, Path.Combine(folder, chosenBase), formats);
        }
        catch
        {
            return [];
        }
    }

    /// <summary>
    /// Atomically overwrites existing auto-saved files (all selected formats) with the latest edited/redacted image
    /// so no unredacted original remains on disk after Auto-Redact PII or manual blur/annotations.
    /// </summary>
    public static int OverwriteSavedFiles(BitmapSource image, IEnumerable<string> filePaths)
    {
        int updated = 0;
        foreach (string path in filePaths.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
                continue;

            try
            {
                var fmt = FormatFromExtension(path);
                string dir = Path.GetDirectoryName(path) ?? "";
                string ext = Path.GetExtension(path);
                string tempPath = Path.Combine(dir, $".snipten_tmp_{Guid.NewGuid():N}{ext}");
                try
                {
                    SaveToFile(image, tempPath, fmt);
                    File.Move(tempPath, path, overwrite: true);
                }
                catch
                {
                    try { if (File.Exists(tempPath)) File.Delete(tempPath); } catch { }
                    SaveToFile(image, path, fmt);
                }
                updated++;
            }
            catch
            {
                // Ignore if user locked/removed the file externally
            }
        }
        return updated;
    }

    private static void SaveAsIco(BitmapSource image, string filePath)
    {
        // Fit proportionally into max 256x256 square for valid Windows ICO header
        int maxSide = Math.Max(image.PixelWidth, image.PixelHeight);
        BitmapSource target = image;
        if (maxSide > 256)
        {
            double scale = 256.0 / maxSide;
            int nw = Math.Max(1, (int)Math.Round(image.PixelWidth * scale));
            int nh = Math.Max(1, (int)Math.Round(image.PixelHeight * scale));
            var tb = new TransformedBitmap(image, new ScaleTransform((double)nw / image.PixelWidth, (double)nh / image.PixelHeight));
            target = ScreenCaptureService.NormalizeTo96DpiBgra32(tb);
        }

        byte[] pngData;
        using (var ms = new MemoryStream())
        {
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(target));
            enc.Save(ms);
            pngData = ms.ToArray();
        }

        using var fs = new FileStream(filePath, FileMode.Create, FileAccess.Write, FileShare.None);
        using var bw = new BinaryWriter(fs);
        // ICONDIR (6 bytes)
        bw.Write((ushort)0);
        bw.Write((ushort)1);
        bw.Write((ushort)1);
        // ICONDIRENTRY (16 bytes)
        bw.Write(target.PixelWidth >= 256 ? (byte)0 : (byte)target.PixelWidth);
        bw.Write(target.PixelHeight >= 256 ? (byte)0 : (byte)target.PixelHeight);
        bw.Write((byte)0);
        bw.Write((byte)0);
        bw.Write((ushort)1);
        bw.Write((ushort)32);
        bw.Write((uint)pngData.Length);
        bw.Write((uint)22);
        bw.Write(pngData);
    }

    private static void SaveAsPdf(BitmapSource image, string filePath)
    {
        var flat = FlattenOnWhite(image);
        int w = flat.PixelWidth;
        int h = flat.PixelHeight;

        byte[] jpegData;
        using (var ms = new MemoryStream())
        {
            var enc = new JpegBitmapEncoder { QualityLevel = 95 };
            enc.Frames.Add(BitmapFrame.Create(flat));
            enc.Save(ms);
            jpegData = ms.ToArray();
        }

        // Page size in PDF points (72 pt/in at 96 dpi -> 0.75 pt/px)
        double ptW = w * 0.75;
        double ptH = h * 0.75;
        string wStr = ptW.ToString("0.##", CultureInfo.InvariantCulture);
        string hStr = ptH.ToString("0.##", CultureInfo.InvariantCulture);

        string contentStream = $"q\n{wStr} 0 0 {hStr} 0 0 cm\n/Im0 Do\nQ\n";
        byte[] contentBytes = Encoding.ASCII.GetBytes(contentStream);

        using var fs = new FileStream(filePath, FileMode.Create, FileAccess.Write, FileShare.None);
        var offsets = new List<long> { 0 };

        void WriteAscii(string s)
        {
            var bytes = Encoding.ASCII.GetBytes(s);
            fs.Write(bytes, 0, bytes.Length);
        }

        WriteAscii("%PDF-1.4\n%\xE2\xE3\xCF\xD3\n");

        // 1: Catalog
        offsets.Add(fs.Position);
        WriteAscii("1 0 obj\n<< /Type /Catalog /Pages 2 0 R >>\nendobj\n");

        // 2: Pages
        offsets.Add(fs.Position);
        WriteAscii("2 0 obj\n<< /Type /Pages /Kids [3 0 R] /Count 1 >>\nendobj\n");

        // 3: Page
        offsets.Add(fs.Position);
        WriteAscii($"3 0 obj\n<< /Type /Page /Parent 2 0 R /MediaBox [0 0 {wStr} {hStr}] /Resources << /XObject << /Im0 4 0 R >> >> /Contents 5 0 R >>\nendobj\n");

        // 4: Image XObject (DCTDecode JPEG)
        offsets.Add(fs.Position);
        WriteAscii($"4 0 obj\n<< /Type /XObject /Subtype /Image /Width {w} /Height {h} /ColorSpace /DeviceRGB /BitsPerComponent 8 /Filter /DCTDecode /Length {jpegData.Length} >>\nstream\n");
        fs.Write(jpegData, 0, jpegData.Length);
        WriteAscii("\nendstream\nendobj\n");

        // 5: Page Content Stream
        offsets.Add(fs.Position);
        WriteAscii($"5 0 obj\n<< /Length {contentBytes.Length} >>\nstream\n");
        fs.Write(contentBytes, 0, contentBytes.Length);
        WriteAscii("endstream\nendobj\n");

        // xref
        long xrefPos = fs.Position;
        WriteAscii($"xref\n0 {offsets.Count}\n");
        WriteAscii("0000000000 65535 f \n");
        for (int i = 1; i < offsets.Count; i++)
        {
            WriteAscii($"{offsets[i]:D10} 00000 n \n");
        }
        WriteAscii($"trailer\n<< /Size {offsets.Count} /Root 1 0 R >>\nstartxref\n{xrefPos}\n%%EOF\n");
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
}
