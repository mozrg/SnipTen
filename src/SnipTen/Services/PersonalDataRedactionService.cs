using System.Runtime.InteropServices.WindowsRuntime;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using WpfRect = System.Windows.Rect;

namespace SnipTen.Services;

public enum PersonalDataKind
{
    Email,
    Phone,
    BankCard
}

public sealed record SensitiveRegion(WpfRect Bounds, PersonalDataKind Kind, string MatchedText);

public sealed record OcrWordToken(string Text, WpfRect BoundingRect);

public sealed record PersonalDataScanOutcome(
    bool Success,
    IReadOnlyList<SensitiveRegion> Regions,
    int EmailCount,
    int PhoneCount,
    int CardCount,
    string? ErrorMessage = null);

public static partial class PersonalDataRedactionService
{
    public static async Task<PersonalDataScanOutcome> ScanAsync(BitmapSource source)
    {
        try
        {
            var available = OcrEngine.AvailableRecognizerLanguages;
            if (available.Count == 0)
                return new PersonalDataScanOutcome(false, [], 0, 0, 0, "NO_LANGUAGES");

            int origW = source.PixelWidth;
            int origH = source.PixelHeight;
            if (origW < 8 || origH < 8)
                return new PersonalDataScanOutcome(true, [], 0, 0, 0);

            // Extract & scale on UI thread safely, keeping exact scale + padding for reverse coordinate mapping
            var prep = PrepareScaledInput(source);
            var candidates = await Task.Run(() => BuildCandidates(prep.RawPixels, prep.Width, prep.Height, prep.Pad));

            var engines = new List<OcrEngine>();
            foreach (var lang in available)
            {
                // Prefer en/ru first; limit to 2 engines max for snappy speed
                if (lang.LanguageTag.StartsWith("en", StringComparison.OrdinalIgnoreCase) ||
                    lang.LanguageTag.StartsWith("ru", StringComparison.OrdinalIgnoreCase))
                {
                    var e = OcrEngine.TryCreateFromLanguage(lang);
                    if (e != null) engines.Add(e);
                }
            }
            if (engines.Count == 0)
            {
                var fb = OcrEngine.TryCreateFromUserProfileLanguages() ?? OcrEngine.TryCreateFromLanguage(available[0]);
                if (fb != null) engines.Add(fb);
            }

            var rawHits = new List<SensitiveRegion>();
            var bitmaps = new List<SoftwareBitmap>(candidates.Count);
            try
            {
                foreach (var c in candidates)
                {
                    var sb = new SoftwareBitmap(BitmapPixelFormat.Bgra8, c.Width, c.Height, BitmapAlphaMode.Premultiplied);
                    sb.CopyFromBuffer(c.Pixels.AsBuffer());
                    bitmaps.Add(sb);
                }

                foreach (var engine in engines)
                {
                    foreach (var sb in bitmaps)
                    {
                        var result = await engine.RecognizeAsync(sb);
                        ExtractHitsFromResult(result, prep.Scale, prep.Pad, origW, origH, rawHits);
                    }
                }
            }
            finally
            {
                foreach (var sb in bitmaps) sb.Dispose();
            }

            var merged = MergeOverlappingHits(rawHits);
            int emails = merged.Count(r => r.Kind == PersonalDataKind.Email);
            int phones = merged.Count(r => r.Kind == PersonalDataKind.Phone);
            int cards = merged.Count(r => r.Kind == PersonalDataKind.BankCard);

            return new PersonalDataScanOutcome(true, merged, emails, phones, cards);
        }
        catch (Exception ex)
        {
            return new PersonalDataScanOutcome(false, [], 0, 0, 0, ex.Message);
        }
    }

    private sealed record ScaledInput(byte[] RawPixels, int Width, int Height, double Scale, int Pad);
    private sealed record PaddedImg(byte[] Pixels, int Width, int Height);

    private static ScaledInput PrepareScaledInput(BitmapSource source)
    {
        BitmapSource bgra = source.Format == PixelFormats.Bgra32
            ? source
            : new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0);

        int srcW = bgra.PixelWidth;
        int srcH = bgra.PixelHeight;
        uint maxAllowed = OcrEngine.MaxImageDimension;
        int safeMax = maxAllowed > 64 ? (int)Math.Min(maxAllowed - 32, 2400) : 2200;
        const int pad = 24;

        int maxDim = Math.Max(srcW, srcH);
        double scale = maxDim < 500 ? 2.5 : (maxDim < 1100 ? 2.0 : 1.35);
        double maxScale = (double)(safeMax - pad * 2) / maxDim;
        scale = Math.Clamp(Math.Min(scale, maxScale), 0.1, 3.0);

        BitmapSource resized = Math.Abs(scale - 1.0) > 0.03
            ? ScreenCaptureService.NormalizeTo96DpiBgra32(new TransformedBitmap(bgra, new ScaleTransform(scale, scale)))
            : ScreenCaptureService.NormalizeTo96DpiBgra32(bgra);

        int w = resized.PixelWidth;
        int h = resized.PixelHeight;
        double actualScale = (double)w / srcW;
        byte[] pixels = new byte[w * h * 4];
        resized.CopyPixels(pixels, w * 4, 0);
        return new ScaledInput(pixels, w, h, actualScale, pad);
    }

    private static List<PaddedImg> BuildCandidates(byte[] raw, int w, int h, int pad)
    {
        long lumaSum = 0;
        int[] hist = new int[256];
        int total = Math.Max(1, w * h);
        for (int i = 0; i < raw.Length; i += 4)
        {
            int l = (77 * raw[i + 2] + 150 * raw[i + 1] + 29 * raw[i]) >> 8;
            lumaSum += l;
            hist[l]++;
        }
        double meanLuma = (double)lumaSum / total;
        bool isDark = meanLuma < 138;

        int lowTarget = (int)(total * 0.02);
        int highTarget = (int)(total * 0.98);
        int acc = 0, pLow = 0, pHigh = 255;
        for (int i = 0; i < 256; i++) { acc += hist[i]; if (acc >= lowTarget) { pLow = i; break; } }
        acc = 0;
        for (int i = 0; i < 256; i++) { acc += hist[i]; if (acc >= highTarget) { pHigh = i; break; } }
        if (pHigh - pLow < 24) { pLow = 0; pHigh = 255; }

        byte[] stretched = new byte[raw.Length];
        double range = Math.Max(1.0, pHigh - pLow);
        for (int i = 0; i < raw.Length; i += 4)
        {
            int l = (77 * raw[i + 2] + 150 * raw[i + 1] + 29 * raw[i]) >> 8;
            double n = Math.Clamp((l - pLow) / range, 0.0, 1.0);
            if (isDark) n = 1.0 - n;
            byte v = (byte)Math.Clamp((int)Math.Round(n * 255.0), 0, 255);
            stretched[i] = v; stretched[i + 1] = v; stretched[i + 2] = v; stretched[i + 3] = 255;
        }

        return
        [
            Pad(raw, w, h, pad, isDark ? (byte)30 : (byte)255),
            Pad(stretched, w, h, pad, 255)
        ];
    }

    private static PaddedImg Pad(byte[] src, int w, int h, int pad, byte fill)
    {
        int outW = w + pad * 2;
        int outH = h + pad * 2;
        int outStride = outW * 4;
        int srcStride = w * 4;
        byte[] dst = new byte[outStride * outH];
        for (int i = 0; i < dst.Length; i += 4)
        {
            dst[i] = fill; dst[i + 1] = fill; dst[i + 2] = fill; dst[i + 3] = 255;
        }
        for (int y = 0; y < h; y++)
            Buffer.BlockCopy(src, y * srcStride, dst, (y + pad) * outStride + pad * 4, srcStride);
        return new PaddedImg(dst, outW, outH);
    }

    private static void ExtractHitsFromResult(
        OcrResult result, double scale, int pad, int origW, int origH, List<SensitiveRegion> output)
    {
        var tokenLines = new List<IReadOnlyList<OcrWordToken>>(result.Lines.Count);
        foreach (var line in result.Lines)
        {
            if (line.Words == null || line.Words.Count == 0) continue;
            var tokens = new List<OcrWordToken>(line.Words.Count);
            foreach (var w in line.Words)
            {
                var r = w.BoundingRect;
                tokens.Add(new OcrWordToken(w.Text, new WpfRect(r.X, r.Y, r.Width, r.Height)));
            }
            tokenLines.Add(tokens);
        }

        output.AddRange(ExtractHitsFromLines(tokenLines, scale, pad, origW, origH));
    }

    public static List<SensitiveRegion> ExtractHitsFromLines(
        IEnumerable<IReadOnlyList<OcrWordToken>> lines, double scale, int pad, int origW, int origH)
    {
        var output = new List<SensitiveRegion>();
        foreach (var words in lines)
        {
            if (words == null || words.Count == 0) continue;

            var sb = new StringBuilder();
            var spans = new List<(int Start, int End, WpfRect Rect)>(words.Count);
            foreach (var w in words)
            {
                if (sb.Length > 0) sb.Append(' ');
                int start = sb.Length;
                sb.Append(w.Text);
                spans.Add((start, sb.Length, w.BoundingRect));
            }

            string lineText = sb.ToString();

            // 1. Emails (also tolerates occasional OCR space around @)
            foreach (Match m in EmailRegex().Matches(lineText))
            {
                AddHitForSpan(spans, m.Index, m.Index + m.Length, PersonalDataKind.Email, m.Value, scale, pad, origW, origH, output);
            }

            // 2. Bank card numbers (13-19 digits with Luhn OR classic 4-4-4-4 formatting)
            foreach (Match m in CardCandidateRegex().Matches(lineText))
            {
                string digits = ExtractDigits(m.Value);
                if (digits.Length is >= 13 and <= 19)
                {
                    bool grouped4x4 = GroupedCardRegex().IsMatch(m.Value.Trim());
                    if (grouped4x4 || PassesLuhn(digits))
                    {
                        AddHitForSpan(spans, m.Index, m.Index + m.Length, PersonalDataKind.BankCard, m.Value, scale, pad, origW, origH, output);
                    }
                }
            }

            // 3. Phone numbers (international +7/+1/+380/+49..., 8 (999)..., (999) 123-45-67)
            foreach (Match m in PhoneRegex().Matches(lineText))
            {
                string val = m.Value.Trim();
                if (DateLikeRegex().IsMatch(val)) continue;
                string digits = ExtractDigits(val);
                if (digits.Length is >= 10 and <= 15)
                {
                    // Avoid mistaking 16-digit card numbers already matched
                    if (digits.Length == 16 && PassesLuhn(digits)) continue;
                    AddHitForSpan(spans, m.Index, m.Index + m.Length, PersonalDataKind.Phone, val, scale, pad, origW, origH, output);
                }
            }
        }
        return output;
    }

    private static void AddHitForSpan(
        List<(int Start, int End, WpfRect Rect)> spans,
        int matchStart,
        int matchEnd,
        PersonalDataKind kind,
        string matchedText,
        double scale,
        int pad,
        int origW,
        int origH,
        List<SensitiveRegion> output)
    {
        double minX = double.MaxValue, minY = double.MaxValue;
        double maxX = double.MinValue, maxY = double.MinValue;
        bool any = false;

        foreach (var (s, e, r) in spans)
        {
            if (e > matchStart && s < matchEnd)
            {
                any = true;
                if (r.X < minX) minX = r.X;
                if (r.Y < minY) minY = r.Y;
                if (r.X + r.Width > maxX) maxX = r.X + r.Width;
                if (r.Y + r.Height > maxY) maxY = r.Y + r.Height;
            }
        }
        if (!any) return;

        // Map back from padded+scaled OCR space to original image pixel space + comfortable safety margin
        double ox1 = Math.Clamp((minX - pad) / scale - 5.0, 0, origW);
        double oy1 = Math.Clamp((minY - pad) / scale - 3.0, 0, origH);
        double ox2 = Math.Clamp((maxX - pad) / scale + 5.0, 0, origW);
        double oy2 = Math.Clamp((maxY - pad) / scale + 3.0, 0, origH);

        if (ox2 - ox1 >= 6 && oy2 - oy1 >= 6)
        {
            output.Add(new SensitiveRegion(new WpfRect(ox1, oy1, ox2 - ox1, oy2 - oy1), kind, matchedText));
        }
    }

    public static List<SensitiveRegion> MergeOverlappingHits(List<SensitiveRegion> hits)
    {
        var result = new List<SensitiveRegion>();
        foreach (var h in hits)
        {
            int overlapIdx = -1;
            for (int i = 0; i < result.Count; i++)
            {
                var inter = WpfRect.Intersect(result[i].Bounds, h.Bounds);
                if (!inter.IsEmpty)
                {
                    double interArea = inter.Width * inter.Height;
                    double minArea = Math.Min(result[i].Bounds.Width * result[i].Bounds.Height, h.Bounds.Width * h.Bounds.Height);
                    if (interArea >= minArea * 0.35)
                    {
                        overlapIdx = i;
                        break;
                    }
                }
            }

            if (overlapIdx >= 0)
            {
                var union = WpfRect.Union(result[overlapIdx].Bounds, h.Bounds);
                result[overlapIdx] = result[overlapIdx] with { Bounds = union };
            }
            else
            {
                result.Add(h);
            }
        }
        return result;
    }

    private static string ExtractDigits(string s)
    {
        var sb = new StringBuilder(s.Length);
        foreach (char c in s)
            if (c is >= '0' and <= '9') sb.Append(c);
        return sb.ToString();
    }

    public static bool PassesLuhn(string digits)
    {
        int sum = 0;
        bool dbl = false;
        for (int i = digits.Length - 1; i >= 0; i--)
        {
            int d = digits[i] - '0';
            if (dbl)
            {
                d *= 2;
                if (d > 9) d -= 9;
            }
            sum += d;
            dbl = !dbl;
        }
        return sum % 10 == 0;
    }

    [GeneratedRegex(@"[A-Za-z0-9._%+\-]{2,}\s?@\s?[A-Za-z0-9.\-]+\.[A-Za-z]{2,12}")]
    private static partial Regex EmailRegex();

    [GeneratedRegex(@"(?<!\d)(?:\d[ \-–—]?){13,19}(?!\d)")]
    private static partial Regex CardCandidateRegex();

    [GeneratedRegex(@"^\d{4}[ \-–—]\d{4}[ \-–—]\d{4}[ \-–—]\d{4}$")]
    private static partial Regex GroupedCardRegex();

    [GeneratedRegex(@"(?<!\d)(?:\+\d{1,3}[\s\-\(]*|\b8[\s\-\(]+|\(\d{3,4}\)[\s\-]*)(?:\d[\s\-\(\)]*){6,13}\d(?!\d)")]
    private static partial Regex PhoneRegex();

    [GeneratedRegex(@"^\d{4}[\-\.]\d{2}[\-\.]\d{2}$|^\d{2}[\-\.]\d{2}[\-\.]\d{4}$")]
    private static partial Regex DateLikeRegex();
}
