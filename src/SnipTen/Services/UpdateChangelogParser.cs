using System.Text.RegularExpressions;

namespace SnipTen.Services;

public enum ChangelogCategory
{
    New,
    Improved,
    Fixed,
    Other
}

public sealed record ChangelogItem(string? Lead, string Detail);

public sealed record ChangelogSection(
    ChangelogCategory Category,
    string Title,
    IReadOnlyList<ChangelogItem> Items);

/// <summary>
/// Parses raw GitHub release notes or localized changelog bullet lists into clean,
/// categorized sections with scannable Lead + Detail rows for UpdateWindow.
/// </summary>
public static partial class UpdateChangelogParser
{
    [GeneratedRegex(@"^\s*(?:[-*•–—]+|\d+[.)])\s+")]
    private static partial Regex BulletPrefixRegex();

    [GeneratedRegex(@"^#{1,4}\s+(.+)$")]
    private static partial Regex MarkdownHeadingRegex();

    [GeneratedRegex(@"\*\*([^*]+)\*\*")]
    private static partial Regex BoldMarkdownRegex();

    [GeneratedRegex(@"`([^`]+)`")]
    private static partial Regex InlineCodeRegex();

    [GeneratedRegex(@"\[([^\]]+)\]\(([^)]+)\)")]
    private static partial Regex MarkdownLinkRegex();

    private static readonly string[] FixedKeywords =
    [
        "исправлен", "устран", "починен", "убран", "фикс",
        "fixed", "fix ", "fixes ", "resolved", "removed ", "prevented",
        "виправлен", "прибран",
        "behoben", "korrigiert", "entfernt",
        "corregid", "solucionad", "eliminad",
        "corrig", "résolu", "supprim", "retir"
    ];

    private static readonly string[] NewKeywords =
    [
        "добавлен", "новый", "новая", "новое", "новые", "появил", "встроен", "поддержка",
        "added", "new ", "introduced", "built-in", "support for",
        "додан", "новий", "нова", "нове", "нові",
        "hinzugefügt", "neue ", "neuer ", "neues ", "neu:",
        "añadid", "nuev", "agregad",
        "ajout", "nouveau", "nouvelle", "nouveaux"
    ];

    private static readonly string[] ImprovedKeywords =
    [
        "улучшен", "обновл", "переработан", "переделан", "оптимиз", "ускорен",
        "перевед", "разделен", "заменён", "заменен", "снижен", "уменьшен",
        "improved", "updated", "upgraded", "redesigned", "optimized", "faster",
        "ported", "split", "separated", "replaced", "enhanced", "refined", "reduced",
        "оновлен", "покращен", "перероблен", "розділен", "замінен", "переведен",
        "verbessert", "erweitert", "aktualisiert", "optimiert", "überarbeitet", "ersetzt",
        "mejorad", "actualizad", "rediseñad", "optimizad", "separad", "reemplazad",
        "amélior", "mis à jour", "refonte", "optimis", "séparé", "remplac"
    ];

    public static IReadOnlyList<ChangelogSection> Parse(
        string? rawNotes,
        Func<string, string>? localize = null)
    {
        string Loc(string key, string fallback)
        {
            if (localize == null) return fallback;
            string val = localize(key);
            return string.IsNullOrWhiteSpace(val) || val == key ? fallback : val;
        }

        if (string.IsNullOrWhiteSpace(rawNotes))
            return [];

        string[] rawLines = rawNotes.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');

        // Pass 1: Detect if release notes already have explicit Markdown headings (## / ###)
        var explicitSections = new List<(ChangelogCategory Cat, string Title, List<ChangelogItem> Items)>();
        (ChangelogCategory Cat, string Title, List<ChangelogItem> Items)? currentExplicit = null;
        var flatBullets = new List<string>();
        bool hasExplicitHeadings = false;

        foreach (string raw in rawLines)
        {
            string line = raw.Trim();
            if (string.IsNullOrEmpty(line)) continue;
            if (IsSkippableMetaLine(line)) continue;

            var headingMatch = MarkdownHeadingRegex().Match(line);
            if (headingMatch.Success)
            {
                string headingText = CleanInlineMarkdown(headingMatch.Groups[1].Value).Trim().TrimEnd(':');
                if (IsGenericWrapperHeading(headingText))
                    continue;

                hasExplicitHeadings = true;
                var cat = ClassifyHeading(headingText);
                currentExplicit = (cat, headingText, []);
                explicitSections.Add(currentExplicit.Value);
                continue;
            }

            string cleaned = CleanInlineMarkdown(BulletPrefixRegex().Replace(line, "")).Trim();
            if (string.IsNullOrWhiteSpace(cleaned) || IsSkippableMetaLine(cleaned)) continue;

            if (hasExplicitHeadings && currentExplicit.HasValue)
            {
                currentExplicit.Value.Items.Add(SplitLeadAndDetail(cleaned));
            }
            else
            {
                flatBullets.Add(cleaned);
            }
        }

        if (hasExplicitHeadings)
        {
            var result = new List<ChangelogSection>();
            if (flatBullets.Count > 0)
            {
                result.Add(new ChangelogSection(
                    ChangelogCategory.Other,
                    Loc("UpdateSectionHighlights", "Основное"),
                    flatBullets.Select(SplitLeadAndDetail).ToList()));
            }
            foreach (var sec in explicitSections)
            {
                if (sec.Items.Count > 0)
                    result.Add(new ChangelogSection(sec.Cat, sec.Title, sec.Items));
            }
            return result;
        }

        if (flatBullets.Count == 0)
            return [];

        // Keep very short changelogs (1-2 bullets) in a single clean group without over-fragmenting
        if (flatBullets.Count <= 2)
        {
            var singleCat = ClassifyItem(flatBullets[0]);
            return
            [
                new ChangelogSection(
                    singleCat,
                    GetCategoryTitle(singleCat, Loc),
                    flatBullets.Select(SplitLeadAndDetail).ToList())
            ];
        }

        // Auto-group flat bullets into clean semantic sections (New -> Improved -> Fixed -> Other)
        var buckets = new Dictionary<ChangelogCategory, List<ChangelogItem>>
        {
            [ChangelogCategory.New] = [],
            [ChangelogCategory.Improved] = [],
            [ChangelogCategory.Fixed] = [],
            [ChangelogCategory.Other] = []
        };

        foreach (string bullet in flatBullets)
        {
            var cat = ClassifyItem(bullet);
            buckets[cat].Add(SplitLeadAndDetail(bullet));
        }

        // Merge tiny "Other" bucket into "Improved" if Improved already exists, to avoid noisy 1-item tail sections
        if (buckets[ChangelogCategory.Other].Count > 0 && buckets[ChangelogCategory.Improved].Count > 0)
        {
            buckets[ChangelogCategory.Improved].AddRange(buckets[ChangelogCategory.Other]);
            buckets[ChangelogCategory.Other].Clear();
        }

        var ordered = new List<ChangelogSection>();
        foreach (var cat in new[] { ChangelogCategory.New, ChangelogCategory.Improved, ChangelogCategory.Fixed, ChangelogCategory.Other })
        {
            if (buckets[cat].Count > 0)
                ordered.Add(new ChangelogSection(cat, GetCategoryTitle(cat, Loc), buckets[cat]));
        }

        return ordered;
    }

    public static ChangelogItem SplitLeadAndDetail(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return new ChangelogItem(null, string.Empty);

        string clean = text.Trim();

        // 1. Prefer an explicit ": " or " — " separator outside parentheses near the beginning
        int sepIdx = FindTopLevelSeparator(clean, out int sepLen);
        if (sepIdx >= 6 && sepIdx <= 96 && sepIdx + sepLen < clean.Length - 4)
        {
            string lead = clean[..sepIdx].Trim();
            string detail = CapitalizeFirst(clean[(sepIdx + sepLen)..].Trim());
            return new ChangelogItem(lead, detail);
        }

        // 2. For long multi-sentence paragraphs without a colon/dash, promote the first sentence as Lead
        if (clean.Length > 130)
        {
            int dotIdx = FindFirstSentenceBreak(clean);
            if (dotIdx >= 18 && dotIdx <= 110 && dotIdx + 2 < clean.Length - 10)
            {
                string lead = clean[..dotIdx].Trim();
                string detail = clean[(dotIdx + 1)..].Trim();
                return new ChangelogItem(lead, detail);
            }
        }

        return new ChangelogItem(null, clean);
    }

    private static int FindTopLevelSeparator(string text, out int separatorLength)
    {
        separatorLength = 0;
        int parenDepth = 0;
        int limit = Math.Min(text.Length - 2, 100);

        for (int i = 0; i < limit; i++)
        {
            char c = text[i];
            if (c == '(' || c == '[') { parenDepth++; continue; }
            if (c == ')' || c == ']') { if (parenDepth > 0) parenDepth--; continue; }
            if (parenDepth > 0) continue;

            // ": " (but not "https://" or "16:9")
            if (c == ':' && i + 1 < text.Length && text[i + 1] == ' ')
            {
                separatorLength = 2;
                return i;
            }

            // " — " or " – "
            if (c == ' ' && i + 2 < text.Length && (text[i + 1] == '—' || text[i + 1] == '–') && text[i + 2] == ' ')
            {
                separatorLength = 3;
                return i;
            }
        }

        return -1;
    }

    private static int FindFirstSentenceBreak(string text)
    {
        int parenDepth = 0;
        int limit = Math.Min(text.Length - 2, 115);

        for (int i = 15; i < limit; i++)
        {
            char c = text[i];
            if (c == '(') { parenDepth++; continue; }
            if (c == ')') { if (parenDepth > 0) parenDepth--; continue; }
            if (parenDepth > 0) continue;

            if (c == '.' && text[i + 1] == ' ')
            {
                // Skip decimals/versions like "v1.0.16" or "3.5" or abbreviations like "с."
                if (i > 0 && char.IsDigit(text[i - 1])) continue;
                if (i + 2 < text.Length && char.IsUpper(text[i + 2]))
                    return i;
            }
        }

        return -1;
    }

    private static ChangelogCategory ClassifyHeading(string heading)
    {
        string lower = heading.ToLowerInvariant();
        if (lower.Contains("исправ") || lower.Contains("fix") || lower.Contains("bug") ||
            lower.Contains("виправ") || lower.Contains("fehler") || lower.Contains("correc"))
            return ChangelogCategory.Fixed;
        if (lower.Contains("нов") || lower.Contains("new") || lower.Contains("feat") ||
            lower.Contains("добав") || lower.Contains("neu") || lower.Contains("noved") || lower.Contains("nouve"))
            return ChangelogCategory.New;
        if (lower.Contains("улучш") || lower.Contains("оптим") || lower.Contains("improv") ||
            lower.Contains("chang") || lower.Contains("perf") || lower.Contains("покращ") ||
            lower.Contains("verbess") || lower.Contains("mejor") || lower.Contains("amélior"))
            return ChangelogCategory.Improved;
        return ChangelogCategory.Other;
    }

    private static ChangelogCategory ClassifyItem(string item)
    {
        string lower = item.ToLowerInvariant();
        int bestPos = int.MaxValue;
        ChangelogCategory bestCat = ChangelogCategory.Other;

        void Scan(string[] keywords, ChangelogCategory cat)
        {
            foreach (string kw in keywords)
            {
                int idx = lower.IndexOf(kw, StringComparison.Ordinal);
                if (idx >= 0 && idx < bestPos)
                {
                    bestPos = idx;
                    bestCat = cat;
                }
            }
        }

        // Earliest leading verb/keyword wins (e.g. "Улучшена ... — добавлено ..." => Improved, not New!)
        Scan(FixedKeywords, ChangelogCategory.Fixed);
        Scan(NewKeywords, ChangelogCategory.New);
        Scan(ImprovedKeywords, ChangelogCategory.Improved);

        return bestCat;
    }

    private static string GetCategoryTitle(ChangelogCategory cat, Func<string, string, string> loc) => cat switch
    {
        ChangelogCategory.New => loc("UpdateSectionNew", "Новое"),
        ChangelogCategory.Improved => loc("UpdateSectionImproved", "Улучшения"),
        ChangelogCategory.Fixed => loc("UpdateSectionFixed", "Исправления"),
        _ => loc("UpdateSectionOther", "Изменения")
    };

    private static string CleanInlineMarkdown(string text)
    {
        string s = MarkdownLinkRegex().Replace(text, "$1");
        s = BoldMarkdownRegex().Replace(s, "$1");
        s = InlineCodeRegex().Replace(s, "$1");
        return s.Trim();
    }

    private static bool IsSkippableMetaLine(string line)
    {
        if (line is "---" or "***" or "___") return true;
        if (line.StartsWith("**Full Changelog**", StringComparison.OrdinalIgnoreCase)) return true;
        if (line.StartsWith("Full Changelog:", StringComparison.OrdinalIgnoreCase)) return true;
        if (line.StartsWith("SHA-256", StringComparison.OrdinalIgnoreCase) && line.Length > 40) return true;
        return false;
    }

    private static bool IsGenericWrapperHeading(string heading)
    {
        string lower = heading.ToLowerInvariant();
        return lower is "what's changed" or "what's new" or "changelog" or "что нового" or "изменения"
            || lower.StartsWith("snipten v", StringComparison.Ordinal);
    }

    private static string CapitalizeFirst(string s)
    {
        if (string.IsNullOrEmpty(s)) return s;
        if (char.IsLower(s[0]))
            return char.ToUpper(s[0]) + s[1..];
        return s;
    }
}
