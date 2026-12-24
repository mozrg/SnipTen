using System.Runtime.InteropServices.WindowsRuntime;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Windows.Globalization;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;

namespace SnipTen.Services;

public sealed record OcrLanguageOption(string Tag, string DisplayName)
{
    public override string ToString() => DisplayName;
}

public sealed record OcrRecognitionOutcome(
    bool Success,
    string Text,
    string UsedLanguageTag,
    string UsedLanguageDisplayName = "",
    string? ErrorMessage = null);

public static partial class OcrService
{
    public const string AutoLanguageTag = "auto";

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

        if (string.IsNullOrWhiteSpace(preferredTag) ||
            preferredTag.Equals(AutoLanguageTag, StringComparison.OrdinalIgnoreCase))
        {
            return available.Count > 1 ? AutoLanguageTag : available[0].Tag;
        }

        var exact = available.FirstOrDefault(l => l.Tag.Equals(preferredTag, StringComparison.OrdinalIgnoreCase));
        if (exact != null) return exact.Tag;

        var uiMatch = available.FirstOrDefault(l => l.Tag.StartsWith(uiLanguageCode, StringComparison.OrdinalIgnoreCase));
        if (uiMatch != null) return uiMatch.Tag;

        return available[0].Tag;
    }

    public static async Task<OcrRecognitionOutcome> RecognizeAsync(
        BitmapSource source,
        string? languageTag,
        bool enhanceContrast = true)
    {
        try
        {
            var available = OcrEngine.AvailableRecognizerLanguages;
            if (available.Count == 0)
            {
                return new OcrRecognitionOutcome(false, string.Empty, string.Empty, "", "NO_LANGUAGES");
            }

            // Extract resized BGRA32 pixels on the caller (UI) thread so unfrozen WPF BitmapSources are always safe,
            // then run histogram/contrast/sharpening/padding off the UI thread.
            var (rawPixels, width, height) = ExtractScaledBgraPixels(source, enhanceContrast);
            if (width <= 0 || height <= 0 || rawPixels.Length == 0)
            {
                return new OcrRecognitionOutcome(false, string.Empty, languageTag ?? string.Empty, "", "EMPTY_IMAGE");
            }

            var candidates = await Task.Run(() => BuildPreprocessedCandidates(rawPixels, width, height, enhanceContrast));

            bool autoDetect = string.IsNullOrWhiteSpace(languageTag) ||
                              languageTag.Equals(AutoLanguageTag, StringComparison.OrdinalIgnoreCase);

            var engines = new List<(OcrEngine Engine, string Tag, string Name)>();
            if (autoDetect)
            {
                foreach (var lang in available)
                {
                    var eng = OcrEngine.TryCreateFromLanguage(lang);
                    if (eng != null)
                        engines.Add((eng, lang.LanguageTag, lang.DisplayName));
                }
            }
            else
            {
                var lang = new Language(languageTag!);
                if (OcrEngine.IsLanguageSupported(lang))
                {
                    var eng = OcrEngine.TryCreateFromLanguage(lang);
                    if (eng != null)
                        engines.Add((eng, lang.LanguageTag, lang.DisplayName));
                }
            }

            if (engines.Count == 0)
            {
                var fallback = OcrEngine.TryCreateFromUserProfileLanguages()
                               ?? OcrEngine.TryCreateFromLanguage(available[0]);
                if (fallback == null)
                    return new OcrRecognitionOutcome(false, string.Empty, string.Empty, "", "ENGINE_INIT_FAILED");

                engines.Add((fallback, fallback.RecognizerLanguage.LanguageTag, fallback.RecognizerLanguage.DisplayName));
            }

            string bestText = string.Empty;
            string bestTag = engines[0].Tag;
            string bestName = engines[0].Name;
            double bestScore = double.NegativeInfinity;

            // Convert candidate pixel buffers to SoftwareBitmaps once
            var bitmaps = new List<(SoftwareBitmap Bitmap, string Kind)>(candidates.Count);
            try
            {
                foreach (var c in candidates)
                {
                    var sb = new SoftwareBitmap(BitmapPixelFormat.Bgra8, c.Width, c.Height, BitmapAlphaMode.Premultiplied);
                    sb.CopyFromBuffer(c.Pixels.AsBuffer());
                    bitmaps.Add((sb, c.Kind));
                }

                foreach (var (engine, tag, name) in engines)
                {
                    foreach (var (sb, kind) in bitmaps)
                    {
                        var result = await engine.RecognizeAsync(sb);
                        string text = FormatOcrResult(result, tag);
                        double score = ScoreRecognitionResult(text, tag, kind);

                        if (score > bestScore)
                        {
                            bestScore = score;
                            bestText = text;
                            bestTag = tag;
                            bestName = name;
                        }
                    }
                }
            }
            finally
            {
                foreach (var (sb, _) in bitmaps)
                    sb.Dispose();
            }

            return new OcrRecognitionOutcome(true, bestText, bestTag, bestName);
        }
        catch (Exception ex)
        {
            return new OcrRecognitionOutcome(false, string.Empty, languageTag ?? string.Empty, "", ex.Message);
        }
    }

    private sealed record CandidateBuffer(int Width, int Height, byte[] Pixels, string Kind);

    private static (byte[] Pixels, int Width, int Height) ExtractScaledBgraPixels(BitmapSource source, bool enhanceContrast)
    {
        BitmapSource bgra = source.Format == PixelFormats.Bgra32
            ? source
            : new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0);

        int srcW = bgra.PixelWidth;
        int srcH = bgra.PixelHeight;
        if (srcW <= 0 || srcH <= 0)
            return ([], 0, 0);

        uint maxAllowed = OcrEngine.MaxImageDimension;
        int safeMax = maxAllowed > 64 ? (int)Math.Min(maxAllowed - 32, 2400) : 2200;

        const int pad = 28;
        int maxSrcDim = Math.Max(srcW, srcH);
        int minSrcDim = Math.Min(srcW, srcH);

        double scale = 1.0;
        if (enhanceContrast)
        {
            if (maxSrcDim < 420) scale = 3.0;
            else if (maxSrcDim < 950) scale = 2.25;
            else if (maxSrcDim < 1450) scale = 1.6;
            else if (minSrcDim < 280) scale = 1.5;
        }
        else if (maxSrcDim < 600)
        {
            scale = 2.0;
        }

        double maxScaleForLimit = (double)(safeMax - pad * 2) / maxSrcDim;
        scale = Math.Min(scale, maxScaleForLimit);
        if (scale < 0.1) scale = 0.1;

        BitmapSource resized = bgra;
        if (Math.Abs(scale - 1.0) > 0.03)
        {
            var tb = new TransformedBitmap(bgra, new ScaleTransform(scale, scale));
            resized = ScreenCaptureService.NormalizeTo96DpiBgra32(tb);
        }
        else if (Math.Abs(bgra.DpiX - 96) > 0.5 || Math.Abs(bgra.DpiY - 96) > 0.5)
        {
            resized = ScreenCaptureService.NormalizeTo96DpiBgra32(bgra);
        }

        int w = resized.PixelWidth;
        int h = resized.PixelHeight;
        int stride = w * 4;
        byte[] raw = new byte[stride * h];
        resized.CopyPixels(raw, stride, 0);
        return (raw, w, h);
    }

    private static List<CandidateBuffer> BuildPreprocessedCandidates(byte[] raw, int w, int h, bool enhanceContrast)
    {
        const int pad = 28;
        int stride = w * 4;

        // Estimate background luminance & average border color
        long lumaSum = 0;
        long borderR = 0, borderG = 0, borderB = 0, borderCount = 0;
        int[] hist = new int[256];

        for (int y = 0; y < h; y++)
        {
            int row = y * stride;
            bool isBorderRow = y < 3 || y >= h - 3;
            for (int x = 0; x < w; x++)
            {
                int idx = row + x * 4;
                byte b = raw[idx];
                byte g = raw[idx + 1];
                byte r = raw[idx + 2];
                byte a = raw[idx + 3];

                // Composite transparent pixels over dark/white gracefully (use white over alpha=0)
                if (a < 255)
                {
                    int inv = 255 - a;
                    b = (byte)((b * a + 255 * inv) / 255);
                    g = (byte)((g * a + 255 * inv) / 255);
                    r = (byte)((r * a + 255 * inv) / 255);
                    raw[idx] = b;
                    raw[idx + 1] = g;
                    raw[idx + 2] = r;
                    raw[idx + 3] = 255;
                }

                int luma = (77 * r + 150 * g + 29 * b) >> 8;
                lumaSum += luma;
                hist[luma]++;

                if (isBorderRow || x < 3 || x >= w - 3)
                {
                    borderB += b;
                    borderG += g;
                    borderR += r;
                    borderCount++;
                }
            }
        }

        int totalPixels = Math.Max(1, w * h);
        double meanLuma = (double)lumaSum / totalPixels;
        byte padB = borderCount > 0 ? (byte)(borderB / borderCount) : (byte)255;
        byte padG = borderCount > 0 ? (byte)(borderG / borderCount) : (byte)255;
        byte padR = borderCount > 0 ? (byte)(borderR / borderCount) : (byte)255;

        var list = new List<CandidateBuffer>();

        // Pass 1: Upscaled original with quiet matching border
        list.Add(CreatePaddedBuffer(raw, w, h, pad, padR, padG, padB, "native"));

        if (!enhanceContrast)
            return list;

        // Compute 2nd and 98th luminance percentiles for auto-levels contrast stretching
        int lowTarget = (int)(totalPixels * 0.015);
        int highTarget = (int)(totalPixels * 0.985);
        int acc = 0, pLow = 0, pHigh = 255;
        for (int i = 0; i < 256; i++)
        {
            acc += hist[i];
            if (acc >= lowTarget) { pLow = i; break; }
        }
        acc = 0;
        for (int i = 0; i < 256; i++)
        {
            acc += hist[i];
            if (acc >= highTarget) { pHigh = i; break; }
        }
        if (pHigh - pLow < 24)
        {
            pLow = 0;
            pHigh = 255;
        }

        bool isDarkTheme = meanLuma < 138;

        // Pass 2: Contrast-stretched & gently sharpened grayscale (inverted to black-on-white if dark UI!)
        byte[] enhanced = BuildEnhancedGrayscale(raw, w, h, pLow, pHigh, invert: isDarkTheme);
        list.Add(CreatePaddedBuffer(enhanced, w, h, pad, 255, 255, 255, isDarkTheme ? "inverted_enhanced" : "light_enhanced"));

        // Pass 3: If borderline luminance (e.g., mixed screenshots with dark header + light body, or dark dialog on light wallpaper),
        // also test the opposite polarity so neither half is lost.
        if (meanLuma is >= 95 and <= 175)
        {
            byte[] altEnhanced = BuildEnhancedGrayscale(raw, w, h, pLow, pHigh, invert: !isDarkTheme);
            list.Add(CreatePaddedBuffer(altEnhanced, w, h, pad, 255, 255, 255, !isDarkTheme ? "inverted_alt" : "light_alt"));
        }

        return list;
    }

    private static byte[] BuildEnhancedGrayscale(byte[] raw, int w, int h, int pLow, int pHigh, bool invert)
    {
        int stride = w * 4;
        byte[] gray = new byte[w * h];
        double range = Math.Max(1.0, pHigh - pLow);

        for (int y = 0; y < h; y++)
        {
            int row = y * stride;
            int gRow = y * w;
            for (int x = 0; x < w; x++)
            {
                int idx = row + x * 4;
                int luma = (77 * raw[idx + 2] + 150 * raw[idx + 1] + 29 * raw[idx]) >> 8;
                double norm = (luma - pLow) / range;
                if (norm < 0) norm = 0;
                else if (norm > 1) norm = 1;

                // Subtle S-curve contrast boost to crisp up ClearType anti-aliased UI glyphs
                norm = norm * norm * (3.0 - 2.0 * norm) * 0.35 + norm * 0.65;
                if (invert) norm = 1.0 - norm;

                gray[gRow + x] = (byte)Math.Clamp((int)Math.Round(norm * 255.0), 0, 255);
            }
        }

        // Mild 3x3 unsharp mask (strength 0.45) to clarify thin fonts without adding ringing noise
        byte[] output = new byte[stride * h];
        for (int y = 0; y < h; y++)
        {
            int gRow = y * w;
            int outRow = y * stride;
            int yUp = y > 0 ? (y - 1) * w : gRow;
            int yDn = y < h - 1 ? (y + 1) * w : gRow;

            for (int x = 0; x < w; x++)
            {
                int xL = x > 0 ? x - 1 : x;
                int xR = x < w - 1 ? x + 1 : x;

                int center = gray[gRow + x];
                int blur = (gray[yUp + x] + gray[yDn + x] + gray[gRow + xL] + gray[gRow + xR] + center * 4) >> 3;
                int sharp = Math.Clamp(center + ((center - blur) * 3) / 4, 0, 255);

                byte v = (byte)sharp;
                int oIdx = outRow + x * 4;
                output[oIdx] = v;
                output[oIdx + 1] = v;
                output[oIdx + 2] = v;
                output[oIdx + 3] = 255;
            }
        }

        return output;
    }

    private static CandidateBuffer CreatePaddedBuffer(
        byte[] src, int w, int h, int pad, byte padR, byte padG, byte padB, string kind)
    {
        int outW = w + pad * 2;
        int outH = h + pad * 2;
        int outStride = outW * 4;
        int srcStride = w * 4;
        byte[] dst = new byte[outStride * outH];

        // Fill padding color
        for (int i = 0; i < dst.Length; i += 4)
        {
            dst[i] = padB;
            dst[i + 1] = padG;
            dst[i + 2] = padR;
            dst[i + 3] = 255;
        }

        for (int y = 0; y < h; y++)
        {
            Buffer.BlockCopy(src, y * srcStride, dst, (y + pad) * outStride + pad * 4, srcStride);
        }

        return new CandidateBuffer(outW, outH, dst, kind);
    }

    private static string FormatOcrResult(OcrResult result, string langTag)
    {
        if (result.Lines == null || result.Lines.Count == 0)
            return string.Empty;

        bool isSpaceLessScript = langTag.StartsWith("zh", StringComparison.OrdinalIgnoreCase) ||
                                 langTag.StartsWith("ja", StringComparison.OrdinalIgnoreCase);

        var lineInfos = new List<(string Text, double Top, double Bottom, double Height)>(result.Lines.Count);
        foreach (var line in result.Lines)
        {
            string lineText = BuildCleanLineText(line, isSpaceLessScript);
            if (string.IsNullOrWhiteSpace(lineText)) continue;

            double top = double.MaxValue, bottom = double.MinValue;
            foreach (var word in line.Words)
            {
                var r = word.BoundingRect;
                if (r.Top < top) top = r.Top;
                if (r.Bottom > bottom) bottom = r.Bottom;
            }
            if (top == double.MaxValue) { top = 0; bottom = 0; }

            lineInfos.Add((lineText, top, bottom, Math.Max(1.0, bottom - top)));
        }

        if (lineInfos.Count == 0) return string.Empty;

        var sortedHeights = lineInfos.Select(l => l.Height).OrderBy(v => v).ToList();
        double medianHeight = sortedHeights[sortedHeights.Count / 2];

        var sb = new StringBuilder();
        for (int i = 0; i < lineInfos.Count; i++)
        {
            if (i > 0)
            {
                double gap = lineInfos[i].Top - lineInfos[i - 1].Bottom;
                sb.AppendLine();
                if (gap > medianHeight * 1.45 && medianHeight >= 10)
                    sb.AppendLine();
            }
            sb.Append(lineInfos[i].Text);
        }

        return sb.ToString().Trim();
    }

    private static string BuildCleanLineText(OcrLine line, bool isSpaceLessScript)
    {
        string raw = line.Text?.Trim() ?? string.Empty;
        if (string.IsNullOrEmpty(raw)) return string.Empty;

        if (isSpaceLessScript)
            return MultiSpaceRegex().Replace(raw, " ").Trim();

        // Fix common WinRT OCR spacing artifacts around Russian/Latin punctuation
        string cleaned = MultiSpaceRegex().Replace(raw, " ");
        cleaned = SpaceBeforePunctRegex().Replace(cleaned, "$1");
        cleaned = SpaceAfterOpenBracketRegex().Replace(cleaned, "$1");
        return cleaned.Trim();
    }

    private static double ScoreRecognitionResult(string text, string langTag, string candidateKind)
    {
        if (string.IsNullOrWhiteSpace(text))
            return -1000.0;

        int totalChars = 0;
        int alphaNum = 0;
        int cyrillic = 0;
        int latin = 0;
        int cjk = 0;
        int garbage = 0;

        foreach (char c in text)
        {
            if (char.IsWhiteSpace(c)) continue;
            totalChars++;
            if (char.IsLetterOrDigit(c))
            {
                alphaNum++;
                if (c is >= '\u0400' and <= '\u04FF') cyrillic++;
                else if ((c is >= 'A' and <= 'Z') || (c is >= 'a' and <= 'z')) latin++;
                else if (c is >= '\u3040' and <= '\u9FFF') cjk++;
            }
            else if (c is '|' or '~' or '^' or '`' or '¦' or '¬')
            {
                garbage++;
            }
        }

        if (alphaNum == 0) return -500.0;

        var words = text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        int realWords = words.Count(w => w.Count(char.IsLetter) >= 2);

        double score = alphaNum * 1.4 + realWords * 2.5 - garbage * 3.5;

        // Reward script match with the OCR engine's target language so Auto-mode chooses RU engine for Cyrillic and EN engine for Latin
        bool expectsCyrillic = langTag.StartsWith("ru", StringComparison.OrdinalIgnoreCase) ||
                               langTag.StartsWith("uk", StringComparison.OrdinalIgnoreCase) ||
                               langTag.StartsWith("bg", StringComparison.OrdinalIgnoreCase) ||
                               langTag.StartsWith("sr", StringComparison.OrdinalIgnoreCase);

        bool expectsLatin = langTag.StartsWith("en", StringComparison.OrdinalIgnoreCase) ||
                            langTag.StartsWith("de", StringComparison.OrdinalIgnoreCase) ||
                            langTag.StartsWith("fr", StringComparison.OrdinalIgnoreCase) ||
                            langTag.StartsWith("es", StringComparison.OrdinalIgnoreCase) ||
                            langTag.StartsWith("pl", StringComparison.OrdinalIgnoreCase) ||
                            langTag.StartsWith("it", StringComparison.OrdinalIgnoreCase);

        if (expectsCyrillic)
        {
            score += cyrillic * 1.1;
            if (cyrillic == 0 && latin > 6) score -= latin * 0.45;
        }
        else if (expectsLatin)
        {
            score += latin * 0.8;
            if (latin == 0 && cyrillic > 4) score -= cyrillic * 0.6;
        }

        // Slight tie-breaker preference for enhanced contrast pass when text quality is equal
        if (candidateKind.Contains("enhanced", StringComparison.Ordinal))
            score += 0.5;

        return score;
    }

    [GeneratedRegex(@"[ \t]{2,}")]
    private static partial Regex MultiSpaceRegex();

    [GeneratedRegex(@"\s+([,.;:!?)\]}»])")]
    private static partial Regex SpaceBeforePunctRegex();

    [GeneratedRegex(@"([(\[{«])\s+")]
    private static partial Regex SpaceAfterOpenBracketRegex();
}
