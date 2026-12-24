using System.Net.Http;
using System.Text;
using System.Text.Json;

namespace SnipTen.Services;

public sealed record TranslationLanguageOption(string Code, string NameRu, string NameEn, string NameNative)
{
    public string GetDisplayName(string uiLang) => uiLang.ToLowerInvariant() switch
    {
        "ru" => NameRu,
        "en" => NameEn,
        _ => $"{NameNative} ({Code.ToUpperInvariant()})"
    };
}

public sealed record TranslationOutcome(
    bool Success,
    string TranslatedText,
    string DetectedSourceCode,
    string? ErrorMessage = null,
    string? Provider = null);

public static class TranslationService
{
    private static readonly HttpClient Http = new()
    {
        Timeout = TimeSpan.FromSeconds(15)
    };

    static TranslationService()
    {
        Http.DefaultRequestHeaders.UserAgent.ParseAdd("SnipTen/1.0");
    }

    public static IReadOnlyList<TranslationLanguageOption> SupportedTargetLanguages { get; } =
    [
        new("ru", "Русский", "Russian", "Русский"),
        new("en", "Английский", "English", "English"),
        new("uk", "Украинский", "Ukrainian", "Українська"),
        new("de", "Немецкий", "German", "Deutsch"),
        new("fr", "Французский", "French", "Français"),
        new("es", "Испанский", "Spanish", "Español"),
        new("it", "Итальянский", "Italian", "Italiano"),
        new("pl", "Польский", "Polish", "Polski"),
        new("tr", "Турецкий", "Turkish", "Türkçe"),
        new("zh-CN", "Китайский", "Chinese", "中文"),
        new("ja", "Японский", "Japanese", "日本語"),
        new("ko", "Корейский", "Korean", "한국어")
    ];

    public static string NormalizeLanguageCode(string? tag)
    {
        if (string.IsNullOrWhiteSpace(tag) || tag.Equals("auto", StringComparison.OrdinalIgnoreCase))
            return "auto";

        string t = tag.Trim();
        if (t.StartsWith("zh", StringComparison.OrdinalIgnoreCase))
            return t.Contains("Hant", StringComparison.OrdinalIgnoreCase) || t.Contains("TW", StringComparison.OrdinalIgnoreCase)
                ? "zh-TW"
                : "zh-CN";

        int dash = t.IndexOf('-');
        return (dash > 0 ? t[..dash] : t).ToLowerInvariant();
    }

    public static string ChooseSmartTargetLanguage(string? savedTarget, string? detectedSourceTag, string uiLanguage)
    {
        string source = NormalizeLanguageCode(detectedSourceTag);

        if (!string.IsNullOrWhiteSpace(savedTarget) &&
            SupportedTargetLanguages.Any(l => l.Code.Equals(savedTarget, StringComparison.OrdinalIgnoreCase)) &&
            !savedTarget.Equals(source, StringComparison.OrdinalIgnoreCase))
        {
            return savedTarget;
        }

        string ui = NormalizeLanguageCode(uiLanguage);
        if (source == ui) return ui == "en" ? "es" : "en";
        if (SupportedTargetLanguages.Any(l => l.Code.Equals(ui, StringComparison.OrdinalIgnoreCase)))
            return ui;
        return source == "en" ? "ru" : "en";
    }

    public static string GetLanguageShortLabel(string code)
    {
        if (string.IsNullOrWhiteSpace(code) || code.Equals("auto", StringComparison.OrdinalIgnoreCase))
            return "AUTO";
        return code.ToUpperInvariant();
    }

    public static async Task<TranslationOutcome> TranslateAsync(
        string text,
        string? sourceLanguageTag,
        string targetLanguageCode,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(text))
            return new TranslationOutcome(false, string.Empty, "auto", "EMPTY_TEXT");

        string sl = NormalizeLanguageCode(sourceLanguageTag);
        string tl = string.IsNullOrWhiteSpace(targetLanguageCode) ? "ru" : targetLanguageCode.Trim();

        // If source equals target explicitly, use auto-detection so mixed-language snippets still translate
        if (sl.Equals(tl, StringComparison.OrdinalIgnoreCase))
            sl = "auto";

        var chunks = SplitIntoChunks(text.Trim(), 1600);
        var resultBuilder = new StringBuilder();
        string detectedSource = sl;
        string? usedProvider = null;

        try
        {
            for (int i = 0; i < chunks.Count; i++)
            {
                var (ok, translated, detected, err) = await TranslateChunkGoogleAsync(chunks[i], sl, tl, ct);
                if (!ok)
                {
                    // Fallback to MyMemory free API (chunked to <=450 chars so nothing gets truncated)
                    var fb = await TranslateTextMyMemoryAsync(chunks[i], sl, tl, ct);
                    if (!fb.Success)
                        return new TranslationOutcome(false, string.Empty, detectedSource, err ?? fb.Error);

                    translated = fb.Text;
                    usedProvider ??= "MyMemory";
                    if (string.IsNullOrEmpty(detectedSource) || detectedSource == "auto")
                        detectedSource = fb.Detected;
                }
                else
                {
                    usedProvider ??= "Google Translate";
                    if (!string.IsNullOrWhiteSpace(detected))
                        detectedSource = detected;
                }

                if (i > 0) resultBuilder.AppendLine();
                resultBuilder.Append(translated);
            }

            return new TranslationOutcome(true, resultBuilder.ToString().Trim(), detectedSource, Provider: usedProvider);
        }
        catch (OperationCanceledException)
        {
            return new TranslationOutcome(false, string.Empty, sl, "CANCELLED");
        }
        catch (Exception ex)
        {
            return new TranslationOutcome(false, string.Empty, sl, ex.Message);
        }
    }

    private static async Task<(bool Success, string Text, string Detected, string? Error)> TranslateChunkGoogleAsync(
        string chunk, string sl, string tl, CancellationToken ct)
    {
        try
        {
            string url = $"https://translate.googleapis.com/translate_a/single?client=gtx&sl={Uri.EscapeDataString(sl)}&tl={Uri.EscapeDataString(tl)}&dt=t&q={Uri.EscapeDataString(chunk)}";
            using var resp = await Http.GetAsync(url, ct);
            if (!resp.IsSuccessStatusCode)
                return (false, string.Empty, sl, $"HTTP {(int)resp.StatusCode}");

            string body = await resp.Content.ReadAsStringAsync(ct);
            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Array || root.GetArrayLength() == 0)
                return (false, string.Empty, sl, "INVALID_RESPONSE");

            var sb = new StringBuilder();
            var sentences = root[0];
            if (sentences.ValueKind == JsonValueKind.Array)
            {
                foreach (var seg in sentences.EnumerateArray())
                {
                    if (seg.ValueKind == JsonValueKind.Array && seg.GetArrayLength() > 0 &&
                        seg[0].ValueKind == JsonValueKind.String)
                    {
                        sb.Append(seg[0].GetString());
                    }
                }
            }

            string detected = sl;
            if (root.GetArrayLength() > 2 && root[2].ValueKind == JsonValueKind.String)
            {
                detected = root[2].GetString() ?? sl;
            }

            string translated = sb.ToString();
            if (string.IsNullOrWhiteSpace(translated))
                return (false, string.Empty, detected, "EMPTY_TRANSLATION");

            return (true, translated, detected, null);
        }
        catch (Exception ex)
        {
            return (false, string.Empty, sl, ex.Message);
        }
    }

    private static async Task<(bool Success, string Text, string Detected, string? Error)> TranslateTextMyMemoryAsync(
        string text, string sl, string tl, CancellationToken ct)
    {
        var subChunks = SplitIntoChunks(text, 450);
        var sb = new StringBuilder();
        string detected = sl;
        for (int i = 0; i < subChunks.Count; i++)
        {
            var res = await TranslateChunkMyMemoryAsync(subChunks[i], sl, tl, ct);
            if (!res.Success) return res;
            if (i > 0) sb.AppendLine();
            sb.Append(res.Text);
            detected = res.Detected;
        }
        return (true, sb.ToString(), detected, null);
    }

    private static async Task<(bool Success, string Text, string Detected, string? Error)> TranslateChunkMyMemoryAsync(
        string chunk, string sl, string tl, CancellationToken ct)
    {
        try
        {
            // MyMemory requires a non-"auto" source language
            string effectiveSl = sl;
            if (effectiveSl == "auto")
            {
                int cyr = chunk.Count(c => c is >= '\u0400' and <= '\u04FF');
                int lat = chunk.Count(c => (c is >= 'A' and <= 'Z') || (c is >= 'a' and <= 'z'));
                effectiveSl = cyr > lat ? "ru" : "en";
                if (effectiveSl.Equals(tl, StringComparison.OrdinalIgnoreCase))
                    effectiveSl = effectiveSl == "ru" ? "en" : "ru";
            }

            // MyMemory has a ~500 char query limit per request
            string trimmed = chunk.Length > 480 ? chunk[..480] : chunk;
            string url = $"https://api.mymemory.translated.net/get?q={Uri.EscapeDataString(trimmed)}&langpair={Uri.EscapeDataString(effectiveSl)}|{Uri.EscapeDataString(tl)}";
            using var resp = await Http.GetAsync(url, ct);
            if (!resp.IsSuccessStatusCode)
                return (false, string.Empty, effectiveSl, $"HTTP {(int)resp.StatusCode}");

            string body = await resp.Content.ReadAsStringAsync(ct);
            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.TryGetProperty("responseData", out var data) &&
                data.TryGetProperty("translatedText", out var tt) &&
                tt.ValueKind == JsonValueKind.String)
            {
                string translated = tt.GetString() ?? string.Empty;
                if (!string.IsNullOrWhiteSpace(translated))
                    return (true, translated, effectiveSl, null);
            }

            return (false, string.Empty, effectiveSl, "MYMEMORY_EMPTY");
        }
        catch (Exception ex)
        {
            return (false, string.Empty, sl, ex.Message);
        }
    }

    private static List<string> SplitIntoChunks(string text, int maxLen)
    {
        if (text.Length <= maxLen) return [text];

        var chunks = new List<string>();
        var lines = text.Replace("\r\n", "\n").Split('\n');
        var current = new StringBuilder();

        foreach (var line in lines)
        {
            if (current.Length + line.Length + 1 > maxLen && current.Length > 0)
            {
                chunks.Add(current.ToString());
                current.Clear();
            }

            if (line.Length > maxLen)
            {
                for (int offset = 0; offset < line.Length; offset += maxLen)
                {
                    chunks.Add(line.Substring(offset, Math.Min(maxLen, line.Length - offset)));
                }
            }
            else
            {
                if (current.Length > 0) current.Append('\n');
                current.Append(line);
            }
        }

        if (current.Length > 0)
            chunks.Add(current.ToString());

        return chunks;
    }
}
