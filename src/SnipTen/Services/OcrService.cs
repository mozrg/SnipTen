using System.Runtime.InteropServices.WindowsRuntime;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Windows.Globalization;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;

namespace SnipTen.Services;

public sealed record OcrLanguageOption(string Tag, string DisplayName);

public sealed record OcrRecognitionOutcome(bool Success, string Text, string UsedLanguageTag, string? ErrorMessage = null);

public static class OcrService
{
    public static List<OcrLanguageOption> GetAvailableLanguages()
    {
        try
        {
            return OcrEngine.AvailableRecognizerLanguages
                .Select(l => new OcrLanguageOption(l.LanguageTag, l.DisplayName))
                .ToList();
        }
        catch
        {
            return [];
        }
    }

    public static string ChooseDefaultLanguageTag(string? preferredTag, string uiLanguageCode)
    {
        var available = GetAvailableLanguages();
        if (available.Count == 0) return string.Empty;

        if (!string.IsNullOrWhiteSpace(preferredTag))
        {
            var exact = available.FirstOrDefault(l => l.Tag.Equals(preferredTag, StringComparison.OrdinalIgnoreCase));
            if (exact != null) return exact.Tag;
        }

        var uiMatch = available.FirstOrDefault(l => l.Tag.StartsWith(uiLanguageCode, StringComparison.OrdinalIgnoreCase));
        if (uiMatch != null) return uiMatch.Tag;

        return available[0].Tag;
    }

    public static async Task<OcrRecognitionOutcome> RecognizeAsync(BitmapSource source, string? languageTag)
    {
        try
        {
            var available = OcrEngine.AvailableRecognizerLanguages;
            if (available.Count == 0)
            {
                return new OcrRecognitionOutcome(false, string.Empty, string.Empty, "NO_LANGUAGES");
            }

            OcrEngine? engine = null;
            string usedTag = string.Empty;

            if (!string.IsNullOrWhiteSpace(languageTag))
            {
                var lang = new Language(languageTag);
                if (OcrEngine.IsLanguageSupported(lang))
                {
                    engine = OcrEngine.TryCreateFromLanguage(lang);
                    usedTag = lang.LanguageTag;
                }
            }

            if (engine == null)
            {
                engine = OcrEngine.TryCreateFromUserProfileLanguages();
                usedTag = engine?.RecognizerLanguage.LanguageTag ?? "";
            }

            if (engine == null)
            {
                var fallback = available[0];
                engine = OcrEngine.TryCreateFromLanguage(fallback);
                usedTag = fallback.LanguageTag;
            }

            if (engine == null)
            {
                return new OcrRecognitionOutcome(false, string.Empty, string.Empty, "ENGINE_INIT_FAILED");
            }

            // Convert BitmapSource to WinRT SoftwareBitmap in memory (upscale tiny images slightly for better OCR accuracy)
            BitmapSource prepared = PrepareForOcr(source);
            int width = prepared.PixelWidth;
            int height = prepared.PixelHeight;
            int stride = width * 4;
            byte[] pixels = new byte[stride * height];
            prepared.CopyPixels(pixels, stride, 0);

            using var softwareBitmap = new SoftwareBitmap(BitmapPixelFormat.Bgra8, width, height, BitmapAlphaMode.Premultiplied);
            softwareBitmap.CopyFromBuffer(pixels.AsBuffer());

            var result = await engine.RecognizeAsync(softwareBitmap);
            var lines = result.Lines.Select(line => line.Text.Trim()).Where(t => !string.IsNullOrEmpty(t));
            string fullText = string.Join(Environment.NewLine, lines);

            return new OcrRecognitionOutcome(true, fullText, usedTag);
        }
        catch (Exception ex)
        {
            return new OcrRecognitionOutcome(false, string.Empty, languageTag ?? string.Empty, ex.Message);
        }
    }

    private static BitmapSource PrepareForOcr(BitmapSource source)
    {
        BitmapSource bgra = source.Format == PixelFormats.Bgra32
            ? source
            : new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0);

        // Windows OCR works significantly better when tiny text crops are upscaled 2x (within safe bounds)
        int maxDim = Math.Max(bgra.PixelWidth, bgra.PixelHeight);
        if (maxDim < 600)
        {
            var scaled = new TransformedBitmap(bgra, new ScaleTransform(2.0, 2.0));
            return ScreenCaptureService.NormalizeTo96DpiBgra32(scaled);
        }

        // Windows OCR has a max dimension limit of OcrEngine.MaxImageDimension (~2600px on some builds)
        uint maxAllowed = OcrEngine.MaxImageDimension;
        if (maxDim > maxAllowed && maxAllowed > 0)
        {
            double ratio = (maxAllowed - 16.0) / maxDim;
            var scaled = new TransformedBitmap(bgra, new ScaleTransform(ratio, ratio));
            return ScreenCaptureService.NormalizeTo96DpiBgra32(scaled);
        }

        return bgra;
    }
}
