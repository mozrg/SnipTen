using System.Text.RegularExpressions;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ZXing;
using ZXing.Common;

namespace SnipTen.Services;

public enum QrContentKind
{
    Text,
    Url,
    Wifi,
    Email,
    Phone
}

public sealed record QrDecodeOutcome(
    bool Success,
    string RawText,
    string FormatName,
    QrContentKind Kind,
    string? ActionUrl = null,
    string? WifiSsid = null,
    string? WifiPassword = null,
    string? WifiSecurity = null,
    string? ErrorMessage = null);

public static partial class QrCodeService
{
    public static async Task<QrDecodeOutcome> DecodeAsync(BitmapSource source)
    {
        try
        {
            BitmapSource bgra = source.Format == PixelFormats.Bgra32
                ? source
                : new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0);

            int w = bgra.PixelWidth;
            int h = bgra.PixelHeight;
            if (w < 12 || h < 12)
                return new QrDecodeOutcome(false, "", "", QrContentKind.Text, ErrorMessage: "TOO_SMALL");

            int stride = w * 4;
            byte[] pixels = new byte[stride * h];
            bgra.CopyPixels(pixels, stride, 0);

            return await Task.Run(() => DecodeFromBgra(pixels, w, h));
        }
        catch (Exception ex)
        {
            return new QrDecodeOutcome(false, "", "", QrContentKind.Text, ErrorMessage: ex.Message);
        }
    }

    private static QrDecodeOutcome DecodeFromBgra(byte[] bgra, int w, int h)
    {
        var reader = new BarcodeReaderGeneric
        {
            AutoRotate = true,
            Options = new DecodingOptions
            {
                TryHarder = true,
                TryInverted = true,
                PossibleFormats =
                [
                    BarcodeFormat.QR_CODE,
                    BarcodeFormat.DATA_MATRIX,
                    BarcodeFormat.AZTEC,
                    BarcodeFormat.PDF_417,
                    BarcodeFormat.CODE_128,
                    BarcodeFormat.EAN_13
                ]
            }
        };

        // Pass 1: Padded quiet-zone white margin (crucial if user selected tightly around the QR square!)
        var padded = AddWhiteMargin(bgra, w, h, 24, out int pw, out int ph);
        var res = DecodeBuffer(reader, padded, pw, ph);

        // Pass 2: High-contrast grayscale + 2x nearest/bilinear upscale for tiny or low-contrast QR codes
        if (res == null && Math.Max(w, h) < 700)
        {
            var upscaled = Upscale2xAndStretch(padded, pw, ph, out int uw, out int uh);
            res = DecodeBuffer(reader, upscaled, uw, uh);
        }

        // Pass 3: Direct original buffer without padding (in case dark quiet zone works better with TryInverted)
        if (res == null)
        {
            res = DecodeBuffer(reader, bgra, w, h);
        }

        if (res == null || string.IsNullOrWhiteSpace(res.Text))
            return new QrDecodeOutcome(false, "", "", QrContentKind.Text, ErrorMessage: "NOT_FOUND");

        return ClassifyResult(res.Text.Trim(), res.BarcodeFormat.ToString());
    }

    private static Result? DecodeBuffer(BarcodeReaderGeneric reader, byte[] bgra, int w, int h)
    {
        var lum = new RGBLuminanceSource(bgra, w, h, RGBLuminanceSource.BitmapFormat.BGRA32);
        var result = reader.Decode(lum);
        if (result != null) return result;

        // Also try GlobalHistogramBinarizer for tricky screen-rendered gradients/dithered backgrounds
        try
        {
            var bin = new BinaryBitmap(new GlobalHistogramBinarizer(lum));
            var multi = new MultiFormatReader();
            var hints = new Dictionary<DecodeHintType, object>
            {
                [DecodeHintType.TRY_HARDER] = true,
                [DecodeHintType.POSSIBLE_FORMATS] = reader.Options.PossibleFormats
            };
            return multi.decode(bin, hints);
        }
        catch
        {
            return null;
        }
    }

    private static byte[] AddWhiteMargin(byte[] src, int w, int h, int pad, out int outW, out int outH)
    {
        outW = w + pad * 2;
        outH = h + pad * 2;
        int outStride = outW * 4;
        int srcStride = w * 4;
        byte[] dst = new byte[outStride * outH];
        Array.Fill(dst, (byte)255);

        for (int y = 0; y < h; y++)
            Buffer.BlockCopy(src, y * srcStride, dst, (y + pad) * outStride + pad * 4, srcStride);
        return dst;
    }

    private static byte[] Upscale2xAndStretch(byte[] src, int w, int h, out int outW, out int outH)
    {
        outW = w * 2;
        outH = h * 2;
        byte[] dst = new byte[outW * outH * 4];
        int srcStride = w * 4;
        int dstStride = outW * 4;

        int minL = 255, maxL = 0;
        for (int i = 0; i < src.Length; i += 4)
        {
            int l = (77 * src[i + 2] + 150 * src[i + 1] + 29 * src[i]) >> 8;
            if (l < minL) minL = l;
            if (l > maxL) maxL = l;
        }
        double range = Math.Max(1.0, maxL - minL);

        for (int y = 0; y < h; y++)
        {
            int sRow = y * srcStride;
            int dRow0 = (y * 2) * dstStride;
            int dRow1 = (y * 2 + 1) * dstStride;
            for (int x = 0; x < w; x++)
            {
                int si = sRow + x * 4;
                int l = (77 * src[si + 2] + 150 * src[si + 1] + 29 * src[si]) >> 8;
                byte v = (byte)Math.Clamp((int)Math.Round(((l - minL) / range) * 255.0), 0, 255);

                int dx = x * 8;
                dst[dRow0 + dx] = v; dst[dRow0 + dx + 1] = v; dst[dRow0 + dx + 2] = v; dst[dRow0 + dx + 3] = 255;
                dst[dRow0 + dx + 4] = v; dst[dRow0 + dx + 5] = v; dst[dRow0 + dx + 6] = v; dst[dRow0 + dx + 7] = 255;
                dst[dRow1 + dx] = v; dst[dRow1 + dx + 1] = v; dst[dRow1 + dx + 2] = v; dst[dRow1 + dx + 3] = 255;
                dst[dRow1 + dx + 4] = v; dst[dRow1 + dx + 5] = v; dst[dRow1 + dx + 6] = v; dst[dRow1 + dx + 7] = 255;
            }
        }
        return dst;
    }

    private static QrDecodeOutcome ClassifyResult(string text, string formatName)
    {
        if (text.StartsWith("WIFI:", StringComparison.OrdinalIgnoreCase))
        {
            string? ssid = ExtractWifiField(text, "S");
            string? pass = ExtractWifiField(text, "P");
            string? sec = ExtractWifiField(text, "T");
            return new QrDecodeOutcome(true, text, formatName, QrContentKind.Wifi, WifiSsid: ssid, WifiPassword: pass, WifiSecurity: sec);
        }

        if (Uri.TryCreate(text, UriKind.Absolute, out var uri) &&
            uri.Scheme is "http" or "https" or "tg" or "mailto" or "tel")
        {
            var kind = uri.Scheme switch
            {
                "mailto" => QrContentKind.Email,
                "tel" => QrContentKind.Phone,
                _ => QrContentKind.Url
            };
            return new QrDecodeOutcome(true, text, formatName, kind, ActionUrl: text);
        }

        if (BareDomainRegex().IsMatch(text))
        {
            return new QrDecodeOutcome(true, text, formatName, QrContentKind.Url, ActionUrl: "https://" + text);
        }

        if (EmailExactRegex().IsMatch(text))
        {
            return new QrDecodeOutcome(true, text, formatName, QrContentKind.Email, ActionUrl: "mailto:" + text);
        }

        return new QrDecodeOutcome(true, text, formatName, QrContentKind.Text);
    }

    private static string? ExtractWifiField(string wifi, string key)
    {
        var m = Regex.Match(wifi, $@"(?:^|;){key}:((?:\\.|[^;])*)", RegexOptions.IgnoreCase);
        if (!m.Success) return null;
        return m.Groups[1].Value.Replace(@"\;", ";").Replace(@"\:", ":").Replace(@"\\", @"\");
    }

    [GeneratedRegex(@"^(?:www\.)?[a-zA-Z0-9\-]+(?:\.[a-zA-Z0-9\-]+)+(?:/[^\s]*)?$")]
    private static partial Regex BareDomainRegex();

    [GeneratedRegex(@"^[a-zA-Z0-9._%+\-]+@[a-zA-Z0-9.\-]+\.[a-zA-Z]{2,12}$")]
    private static partial Regex EmailExactRegex();
}
