using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using SnipTen.Models;
using SnipTen.Native;

namespace SnipTen.Services;

public sealed record CleanupResult(int DeletedCount, long FreedBytes);

/// <summary>
/// Handles custom filename templates ({date}, {time}, {year}, {month}, {day}, {app}, {mode}, {w}, {h}),
/// optional YYYY-MM subfolder organization, and safe old-file auto-cleanup (with Recycle Bin support).
/// </summary>
public static partial class FileOrganizationService
{
    private static readonly HashSet<string> RecognizedMediaExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".png", ".jpg", ".jpeg", ".bmp", ".gif", ".tif", ".tiff", ".ico", ".pdf",
        ".mp4", ".webm", ".mkv", ".mov"
    };

    public static string SanitizeFileSegment(string? raw, string fallback = "Desktop")
    {
        if (string.IsNullOrWhiteSpace(raw)) return fallback;
        char[] invalid = Path.GetInvalidFileNameChars();
        var chars = new char[raw.Length];
        int len = 0;
        foreach (char c in raw)
        {
            if (c < 32 || Array.IndexOf(invalid, c) >= 0)
                chars[len++] = '_';
            else
                chars[len++] = c;
        }
        string cleaned = new string(chars, 0, len).Trim().Trim('.');
        if (string.IsNullOrWhiteSpace(cleaned)) return fallback;
        return cleaned.Length > 48 ? cleaned[..48].Trim() : cleaned;
    }

    public static string GetModeToken(CaptureMode mode) => mode switch
    {
        CaptureMode.Window => "Window",
        CaptureMode.Fullscreen => "Fullscreen",
        CaptureMode.Freeform => "Freeform",
        CaptureMode.Ruler => "Ruler",
        CaptureMode.Scrolling => "Scroll",
        _ => "Region"
    };

    public static string FormatFileName(
        string? template,
        string defaultPrefix,
        DateTime timestamp,
        string? appName = null,
        string? modeToken = null,
        int width = 0,
        int height = 0)
    {
        string raw;
        if (string.IsNullOrWhiteSpace(template))
        {
            raw = $"{defaultPrefix} {timestamp:yyyy-MM-dd HHmmss}";
        }
        else
        {
            string cleanApp = SanitizeFileSegment(appName, "Desktop");
            string cleanMode = SanitizeFileSegment(modeToken, "Capture");
            raw = TokenRegex().Replace(template, m => m.Groups[1].Value.ToLowerInvariant() switch
            {
                "date" => timestamp.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                "time" => timestamp.ToString("HH-mm-ss", CultureInfo.InvariantCulture),
                "year" => timestamp.ToString("yyyy", CultureInfo.InvariantCulture),
                "month" => timestamp.ToString("MM", CultureInfo.InvariantCulture),
                "day" => timestamp.ToString("dd", CultureInfo.InvariantCulture),
                "app" => cleanApp,
                "mode" => cleanMode,
                "w" or "width" => width > 0 ? width.ToString(CultureInfo.InvariantCulture) : "0",
                "h" or "height" => height > 0 ? height.ToString(CultureInfo.InvariantCulture) : "0",
                _ => m.Value
            });
        }

        string safe = SanitizeFileSegment(raw, $"{defaultPrefix} {timestamp:yyyy-MM-dd HHmmss}");
        if (safe.Length > 120) safe = safe[..120].Trim();
        return safe;
    }

    public static string ResolveTargetDirectory(string baseFolder, bool organizeByYearMonth, DateTime timestamp)
    {
        if (string.IsNullOrWhiteSpace(baseFolder))
            baseFolder = AppSettings.GetDefaultScreenshotsFolder();

        return organizeByYearMonth
            ? Path.Combine(baseFolder, timestamp.ToString("yyyy-MM", CultureInfo.InvariantCulture))
            : baseFolder;
    }

    /// <summary>
    /// Safely removes recognized SnipTen media files older than <paramref name="olderThanDays"/> inside the given folders
    /// and their immediate YYYY-MM subfolders. Never touches unrelated file types or arbitrary nested trees.
    /// </summary>
    public static CleanupResult CleanupOldMediaFiles(
        IEnumerable<string> rootFolders,
        int olderThanDays,
        bool sendToRecycleBin,
        DateTime? nowOverride = null)
    {
        int days = Math.Clamp(olderThanDays, 1, 365);
        DateTime cutoff = (nowOverride ?? DateTime.Now).AddDays(-days);
        int deleted = 0;
        long freed = 0;
        var visitedDirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (string rawFolder in rootFolders)
        {
            if (string.IsNullOrWhiteSpace(rawFolder) || !Directory.Exists(rawFolder))
                continue;

            var candidateDirs = new List<string> { rawFolder };
            try
            {
                foreach (string sub in Directory.EnumerateDirectories(rawFolder))
                {
                    string name = Path.GetFileName(sub);
                    if (YearMonthFolderRegex().IsMatch(name))
                        candidateDirs.Add(sub);
                }
            }
            catch { }

            foreach (string dir in candidateDirs)
            {
                if (!visitedDirs.Add(dir)) continue;

                try
                {
                    foreach (string file in Directory.EnumerateFiles(dir))
                    {
                        string ext = Path.GetExtension(file);
                        if (!RecognizedMediaExtensions.Contains(ext))
                            continue;

                        var fi = new FileInfo(file);
                        if (!fi.Exists || fi.LastWriteTime >= cutoff)
                            continue;

                        long sz = fi.Length;
                        bool ok = sendToRecycleBin
                            ? NativeMethods.SendFileToRecycleBin(file)
                            : TryPermanentDelete(file);

                        if (ok)
                        {
                            deleted++;
                            freed += sz;
                        }
                    }

                    // Remove now-empty YYYY-MM subfolders cleanly (never delete the root folder)
                    if (!string.Equals(dir, rawFolder, StringComparison.OrdinalIgnoreCase))
                    {
                        try
                        {
                            if (!Directory.EnumerateFileSystemEntries(dir).Any())
                                Directory.Delete(dir);
                        }
                        catch { }
                    }
                }
                catch { }
            }
        }

        return new CleanupResult(deleted, freed);
    }

    private static bool TryPermanentDelete(string path)
    {
        try
        {
            File.Delete(path);
            return true;
        }
        catch
        {
            return false;
        }
    }

    [GeneratedRegex(@"\{([a-zA-Z]+)\}")]
    private static partial Regex TokenRegex();

    [GeneratedRegex(@"^\d{4}-\d{2}$")]
    private static partial Regex YearMonthFolderRegex();
}
