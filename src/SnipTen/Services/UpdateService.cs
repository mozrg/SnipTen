using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Reflection;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text.Json;

namespace SnipTen.Services;

public enum UpdateCheckStatus
{
    UpToDate,
    UpdateAvailable,
    NoReleases,
    Error
}

public sealed class UpdateVerificationException : Exception
{
    public string Code { get; }

    public UpdateVerificationException(string code, string message) : base(message)
    {
        Code = code;
    }
}

public sealed class UpdateInfo
{
    public required Version Version { get; init; }
    public required string TagName { get; init; }
    public required string ReleaseNotes { get; init; }
    public Dictionary<string, string> LocalizedNotes { get; init; } = new(StringComparer.OrdinalIgnoreCase);
    public required string ReleasePageUrl { get; init; }
    public string? DownloadUrl { get; init; }
    public string? AssetFileName { get; init; }
    public long AssetSizeBytes { get; init; }
    public string? ExpectedSha256 { get; init; }
    public bool IsInstallerAsset => !string.IsNullOrEmpty(AssetFileName) &&
        AssetFileName.Contains("Setup", StringComparison.OrdinalIgnoreCase);

    public string GetLocalizedNotes(string? uiLanguage)
    {
        if (LocalizedNotes.Count > 0)
        {
            string code = NormalizeLang(uiLanguage);
            if (!string.IsNullOrEmpty(code) &&
                LocalizedNotes.TryGetValue(code, out var exact) &&
                !string.IsNullOrWhiteSpace(exact))
            {
                return exact.Trim();
            }

            if (LocalizedNotes.TryGetValue("en", out var en) && !string.IsNullOrWhiteSpace(en))
                return en.Trim();

            if (LocalizedNotes.TryGetValue("ru", out var ru) && !string.IsNullOrWhiteSpace(ru))
                return ru.Trim();
        }

        return ReleaseNotes?.Trim() ?? string.Empty;
    }

    private static string NormalizeLang(string? code)
    {
        if (string.IsNullOrWhiteSpace(code)) return "ru";
        string trimmed = code.Trim().ToLowerInvariant();
        int dash = trimmed.IndexOf('-');
        return dash > 0 ? trimmed[..dash] : trimmed;
    }
}

public sealed class UpdateCheckResult
{
    public required UpdateCheckStatus Status { get; init; }
    public UpdateInfo? Update { get; init; }
    public string? ErrorMessage { get; init; }
}

public sealed record UpdateDownloadProgress(long BytesDownloaded, long TotalBytes)
{
    public double Percentage => TotalBytes > 0 ? Math.Clamp(BytesDownloaded * 100.0 / TotalBytes, 0, 100) : 0;
}

public sealed class UpdateService
{
    public const string GitHubOwner = "mozrg";
    public const string GitHubRepo = "SnipTen";
    public static string RepoUrl => $"https://github.com/{GitHubOwner}/{GitHubRepo}";
    private static string LatestReleaseApiUrl => $"https://api.github.com/repos/{GitHubOwner}/{GitHubRepo}/releases/latest";
    private static string RawChangelogsFallbackUrl => $"https://raw.githubusercontent.com/{GitHubOwner}/{GitHubRepo}/main/docs/changelogs.json";

    private static readonly HttpClient Http = CreateHttpClient();
    private string? _lastLatestReleaseETag;
    private UpdateCheckResult? _lastLatestReleaseResult;

    public static Version CurrentVersion
    {
        get
        {
            var v = Assembly.GetExecutingAssembly().GetName().Version;
            return v != null ? new Version(v.Major, v.Minor, Math.Max(0, v.Build)) : new Version(1, 0, 0);
        }
    }

    public static string CurrentVersionString => $"{CurrentVersion.Major}.{CurrentVersion.Minor}.{CurrentVersion.Build}";

    public static bool IsStandaloneBuild
    {
        get
        {
            var meta = Assembly.GetExecutingAssembly()
                .GetCustomAttributes<AssemblyMetadataAttribute>()
                .FirstOrDefault(a => a.Key == "SnipTenBuildFlavor");
            return string.Equals(meta?.Value, "standalone", StringComparison.OrdinalIgnoreCase);
        }
    }

    private static HttpClient CreateHttpClient()
    {
        var handler = new SocketsHttpHandler
        {
            AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate | DecompressionMethods.Brotli,
            ConnectTimeout = TimeSpan.FromSeconds(5),
            PooledConnectionLifetime = TimeSpan.FromMinutes(10),
            MaxConnectionsPerServer = 6
        };
        var client = new HttpClient(handler)
        {
            Timeout = TimeSpan.FromSeconds(12),
            DefaultRequestVersion = HttpVersion.Version20,
            DefaultVersionPolicy = HttpVersionPolicy.RequestVersionOrLower
        };
        client.DefaultRequestHeaders.UserAgent.ParseAdd($"SnipTen/{CurrentVersionString}");
        client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        client.DefaultRequestHeaders.CacheControl = new CacheControlHeaderValue { NoCache = true };
        return client;
    }

    private sealed record AssetCandidate(string Name, string Url, long Size, string? ApiSha256);

    public async Task<UpdateCheckResult> CheckForUpdatesAsync(CancellationToken ct = default)
    {
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, LatestReleaseApiUrl);
            if (!string.IsNullOrWhiteSpace(_lastLatestReleaseETag) && _lastLatestReleaseResult != null)
            {
                req.Headers.IfNoneMatch.TryParseAdd(_lastLatestReleaseETag);
            }

            using var response = await Http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
            if (response.StatusCode == HttpStatusCode.NotModified && _lastLatestReleaseResult != null)
            {
                return _lastLatestReleaseResult;
            }

            if (response.StatusCode == HttpStatusCode.NotFound)
            {
                return new UpdateCheckResult { Status = UpdateCheckStatus.NoReleases };
            }

            if (!response.IsSuccessStatusCode)
            {
                return new UpdateCheckResult
                {
                    Status = UpdateCheckStatus.Error,
                    ErrorMessage = $"HTTP {(int)response.StatusCode}"
                };
            }

            string? responseETag = response.Headers.ETag?.ToString();

            await using var stream = await response.Content.ReadAsStreamAsync(ct);
            using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
            var root = doc.RootElement;

            string tagName = root.TryGetProperty("tag_name", out var tagEl) ? tagEl.GetString() ?? "" : "";
            string body = root.TryGetProperty("body", out var bodyEl) ? bodyEl.GetString() ?? "" : "";
            string htmlUrl = root.TryGetProperty("html_url", out var urlEl) ? urlEl.GetString() ?? RepoUrl : RepoUrl;

            if (!TryParseTagVersion(tagName, out var remoteVersion))
            {
                return new UpdateCheckResult { Status = UpdateCheckStatus.UpToDate };
            }

            AssetCandidate? setup = null;
            AssetCandidate? standaloneSetup = null;
            AssetCandidate? exe = null;
            AssetCandidate? standaloneExe = null;
            string? sha256SumsUrl = null;
            string? releaseNotesJsonUrl = null;

            if (root.TryGetProperty("assets", out var assetsEl) && assetsEl.ValueKind == JsonValueKind.Array)
            {
                foreach (var asset in assetsEl.EnumerateArray())
                {
                    string name = asset.TryGetProperty("name", out var nEl) ? nEl.GetString() ?? "" : "";
                    string dl = asset.TryGetProperty("browser_download_url", out var dlEl) ? dlEl.GetString() ?? "" : "";
                    long sz = asset.TryGetProperty("size", out var szEl) ? szEl.GetInt64() : 0;
                    string? apiDigest = asset.TryGetProperty("digest", out var digEl) && digEl.ValueKind == JsonValueKind.String
                        ? ParseSha256Digest(digEl.GetString())
                        : null;

                    if (name.Equals("SHA256SUMS.txt", StringComparison.OrdinalIgnoreCase))
                    {
                        sha256SumsUrl = dl;
                        continue;
                    }

                    if (name.Equals("release-notes.json", StringComparison.OrdinalIgnoreCase))
                    {
                        releaseNotesJsonUrl = dl;
                        continue;
                    }

                    if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                    {
                        var cand = new AssetCandidate(name, dl, sz, apiDigest);
                        bool isSetup = name.Contains("Setup", StringComparison.OrdinalIgnoreCase);
                        bool isStandalone = name.Contains("Standalone", StringComparison.OrdinalIgnoreCase);

                        if (isSetup && isStandalone) standaloneSetup = cand;
                        else if (isSetup) setup = cand;
                        else if (isStandalone) standaloneExe = cand;
                        else if (name.Equals("SnipTen.exe", StringComparison.OrdinalIgnoreCase) || exe == null) exe = cand;
                    }
                }
            }

            AssetCandidate? chosen = IsStandaloneBuild
                ? standaloneSetup ?? standaloneExe ?? setup ?? exe
                : setup ?? exe ?? standaloneSetup ?? standaloneExe;

            if (remoteVersion > CurrentVersion)
            {
                // Fetch SHA256SUMS.txt and localized release-notes.json IN PARALLEL (saves ~500-900 ms on startup!)
                Task<Dictionary<string, string>> shaTask = chosen != null && !string.IsNullOrWhiteSpace(sha256SumsUrl)
                    ? TryFetchSha256SumsAsync(sha256SumsUrl, ct)
                    : Task.FromResult(new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase));

                Task<Dictionary<string, string>> notesTask = TryFetchLocalizedNotesAsync(releaseNotesJsonUrl, tagName, ct);

                await Task.WhenAll(shaTask, notesTask);

                string? expectedSha256 = chosen?.ApiSha256;
                if (chosen != null)
                {
                    var sums = shaTask.Result;
                    if (sums.TryGetValue(chosen.Name, out var sumsHash))
                    {
                        if (!string.IsNullOrWhiteSpace(expectedSha256) &&
                            !string.Equals(expectedSha256, sumsHash, StringComparison.OrdinalIgnoreCase))
                        {
                            // API digest and SHA256SUMS.txt disagree -> refuse to trust either
                            expectedSha256 = null;
                        }
                        else
                        {
                            expectedSha256 = sumsHash;
                        }
                    }
                }

                var localizedNotes = notesTask.Result;

                var availableResult = new UpdateCheckResult
                {
                    Status = UpdateCheckStatus.UpdateAvailable,
                    Update = new UpdateInfo
                    {
                        Version = remoteVersion,
                        TagName = tagName,
                        ReleaseNotes = body.Trim(),
                        LocalizedNotes = localizedNotes,
                        ReleasePageUrl = htmlUrl,
                        DownloadUrl = chosen?.Url,
                        AssetFileName = chosen?.Name,
                        AssetSizeBytes = chosen?.Size ?? 0,
                        ExpectedSha256 = expectedSha256
                    }
                };
                if (!string.IsNullOrWhiteSpace(responseETag))
                {
                    _lastLatestReleaseETag = responseETag;
                    _lastLatestReleaseResult = availableResult;
                }
                return availableResult;
            }

            var upToDateResult = new UpdateCheckResult { Status = UpdateCheckStatus.UpToDate };
            if (!string.IsNullOrWhiteSpace(responseETag))
            {
                _lastLatestReleaseETag = responseETag;
                _lastLatestReleaseResult = upToDateResult;
            }
            return upToDateResult;
        }
        catch (Exception ex)
        {
            return new UpdateCheckResult
            {
                Status = UpdateCheckStatus.Error,
                ErrorMessage = ex.Message
            };
        }
    }

    public static bool IsTrustedGitHubDownloadUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return false;
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)) return false;
        if (!string.Equals(uri.Scheme, "https", StringComparison.OrdinalIgnoreCase)) return false;

        string host = uri.Host.ToLowerInvariant();
        return host == "github.com"
            || host == "objects.githubusercontent.com"
            || host == "release-assets.githubusercontent.com"
            || host == "raw.githubusercontent.com"
            || host.EndsWith(".githubusercontent.com", StringComparison.Ordinal);
    }

    public static bool IsSafeExternalActionUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return false;
        if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri)) return false;
        return uri.Scheme.ToLowerInvariant() is "http" or "https" or "mailto" or "tel";
    }

    private static readonly HashSet<string> SafeMediaExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".png", ".jpg", ".jpeg", ".bmp", ".gif", ".tif", ".tiff", ".ico", ".pdf", ".mp4", ".webm"
    };

    public static bool IsSafeMediaFileToOpen(string? filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath)) return false;
        try
        {
            if (!File.Exists(filePath)) return false;
            var attrs = File.GetAttributes(filePath);
            if ((attrs & FileAttributes.ReparsePoint) != 0) return false;
            string ext = Path.GetExtension(filePath);
            return SafeMediaExtensions.Contains(ext);
        }
        catch
        {
            return false;
        }
    }

    public async Task<string> DownloadUpdateAsync(
        UpdateInfo info,
        IProgress<UpdateDownloadProgress>? progress = null,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(info.DownloadUrl))
            throw new InvalidOperationException("No downloadable asset found in this release.");

        if (!IsTrustedGitHubDownloadUrl(info.DownloadUrl))
            throw new UpdateVerificationException("UNTRUSTED_HOST", "Update URL does not point to an official GitHub HTTPS host.");

        if (!IsValidSha256Hex(info.ExpectedSha256))
            throw new UpdateVerificationException("CHECKSUM_MISSING", "Release SHA-256 checksum is missing.");

        string safeName = Path.GetFileName(string.IsNullOrWhiteSpace(info.AssetFileName)
            ? $"SnipTenSetup_{info.Version}.exe"
            : info.AssetFileName);

        string targetDir = GetSecureUpdateDirectory();
        string tempPath = Path.Combine(targetDir, $"{safeName}.{Guid.NewGuid():N}.downloading");
        string destPath = Path.Combine(targetDir, safeName);

        try
        {
            using var response = await Http.GetAsync(info.DownloadUrl, HttpCompletionOption.ResponseHeadersRead, ct);
            response.EnsureSuccessStatusCode();

            long total = response.Content.Headers.ContentLength ?? info.AssetSizeBytes;
            await using (var input = await response.Content.ReadAsStreamAsync(ct))
            await using (var output = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true))
            {
                byte[] buffer = new byte[81920];
                long downloaded = 0;
                int read;
                while ((read = await input.ReadAsync(buffer, ct)) > 0)
                {
                    await output.WriteAsync(buffer.AsMemory(0, read), ct);
                    downloaded += read;
                    progress?.Report(new UpdateDownloadProgress(downloaded, total));
                }
            }

            if (!await VerifyFileSha256Async(tempPath, info.ExpectedSha256!, ct))
            {
                TryDeleteFile(tempPath);
                throw new UpdateVerificationException("CHECKSUM_MISMATCH", "Downloaded update failed SHA-256 integrity check.");
            }

            File.Move(tempPath, destPath, overwrite: true);
            return destPath;
        }
        catch
        {
            TryDeleteFile(tempPath);
            throw;
        }
    }

    public static void LaunchUpdateAndExit(string downloadedFilePath, UpdateInfo info, Action exitCurrentApp)
    {
        // Re-verify SHA-256 immediately before executing the downloaded updater
        if (!IsValidSha256Hex(info.ExpectedSha256) || !VerifyFileSha256(downloadedFilePath, info.ExpectedSha256!))
        {
            TryDeleteFile(downloadedFilePath);
            throw new UpdateVerificationException("CHECKSUM_MISMATCH", "Update file integrity check failed before launch.");
        }

        string? currentExe = Environment.ProcessPath;
        string installDir = !string.IsNullOrEmpty(currentExe)
            ? Path.GetDirectoryName(currentExe) ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "SnipTen")
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "SnipTen");

        int pid = Environment.ProcessId;

        if (info.IsInstallerAsset)
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = downloadedFilePath,
                Arguments = $"--update --dir \"{installDir}\" --pid {pid}",
                UseShellExecute = true
            });
        }
        else if (!string.IsNullOrEmpty(currentExe))
        {
            // Keep portable update script in the same secure update directory (Admin-only ACL when elevated)
            string secureDir = GetSecureUpdateDirectory();
            string scriptPath = Path.Combine(secureDir, "apply_update.cmd");
            string script = $"""
                @echo off
                :waitloop
                tasklist /FI "PID eq {pid}" 2>nul | find "{pid}" >nul
                if %errorlevel%==0 (
                    timeout /t 1 /nobreak >nul
                    goto waitloop
                )
                copy /Y "{downloadedFilePath}" "{currentExe}" >nul
                start "" "{currentExe}"
                del "%~f0"
                """;
            File.WriteAllText(scriptPath, script);
            Process.Start(new ProcessStartInfo
            {
                FileName = "cmd.exe",
                Arguments = $"/c \"{scriptPath}\"",
                CreateNoWindow = true,
                WindowStyle = ProcessWindowStyle.Hidden,
                UseShellExecute = false
            });
        }

        exitCurrentApp();
    }

    /// <summary>
    /// Returns a secure directory for storing downloaded updates.
    /// When running as Administrator, BOTH %ProgramData%\SnipTen and %ProgramData%\SnipTen\Updates are hardened
    /// with SYSTEM + Administrators-only NTFS ACLs, Administrators ownership, and ReparsePoint (symlink/junction) rejection
    /// so a non-admin process that pre-created %ProgramData%\SnipTen cannot hijack or swap updates.
    /// </summary>
    public static string GetSecureUpdateDirectory()
    {
        if (ElevationService.IsRunningAsAdmin)
        {
            string root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "SnipTen");
            string dir = Path.Combine(root, "Updates");
            EnsureAdminOnlyDirectory(root);
            EnsureAdminOnlyDirectory(dir);
            return dir;
        }
        else
        {
            string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SnipTen", "Updates");
            Directory.CreateDirectory(dir);
            return dir;
        }
    }

    public static void EnsureAdminOnlyDirectory(string dirPath)
    {
        if (File.Exists(dirPath))
            throw new IOException($"Security check failed: path '{dirPath}' is a file, not a directory.");

        if (Directory.Exists(dirPath))
        {
            var attrs = File.GetAttributes(dirPath);
            if ((attrs & FileAttributes.ReparsePoint) != 0)
                throw new UnauthorizedAccessException($"Security check failed: '{dirPath}' is a symlink or junction.");
        }
        else
        {
            Directory.CreateDirectory(dirPath);
        }

        // Re-check after creation in case of race
        if ((File.GetAttributes(dirPath) & FileAttributes.ReparsePoint) != 0)
            throw new UnauthorizedAccessException($"Security check failed: '{dirPath}' is a symlink or junction.");

        var dirInfo = new DirectoryInfo(dirPath);
        var sec = new DirectorySecurity();
        sec.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);

        var systemSid = new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null);
        var adminsSid = new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null);

        sec.AddAccessRule(new FileSystemAccessRule(
            systemSid,
            FileSystemRights.FullControl,
            InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
            PropagationFlags.None,
            AccessControlType.Allow));

        sec.AddAccessRule(new FileSystemAccessRule(
            adminsSid,
            FileSystemRights.FullControl,
            InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
            PropagationFlags.None,
            AccessControlType.Allow));

        sec.SetOwner(adminsSid);
        dirInfo.SetAccessControl(sec);

        // Verify ownership is actually Administrators or SYSTEM (prevents user-owned pre-created directory hijack)
        var verifiedOwner = dirInfo.GetAccessControl(AccessControlSections.Owner).GetOwner(typeof(SecurityIdentifier)) as SecurityIdentifier;
        if (verifiedOwner == null || (!verifiedOwner.Equals(adminsSid) && !verifiedOwner.Equals(systemSid)))
            throw new UnauthorizedAccessException($"Security check failed: unexpected owner on '{dirPath}'.");
    }

    public static string? ParseSha256Digest(string? digest)
    {
        if (string.IsNullOrWhiteSpace(digest)) return null;
        string s = digest.Trim();
        if (s.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase))
            s = s[7..].Trim();
        return IsValidSha256Hex(s) ? s.ToLowerInvariant() : null;
    }

    public static Dictionary<string, string> ParseSha256Sums(string content)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(content)) return result;

        foreach (string rawLine in content.Split('\n'))
        {
            string line = rawLine.Trim();
            if (string.IsNullOrEmpty(line) || line.StartsWith('#')) continue;

            // Format: "<64-hex>  <filename>" or "<64-hex> *<filename>"
            int splitIdx = line.IndexOfAny([' ', '\t']);
            if (splitIdx != 64) continue;

            string hash = line[..64];
            if (!IsValidSha256Hex(hash)) continue;

            string name = line[(splitIdx + 1)..].Trim().TrimStart('*');
            name = Path.GetFileName(name);
            if (!string.IsNullOrWhiteSpace(name))
                result[name] = hash.ToLowerInvariant();
        }

        return result;
    }

    public static bool IsValidSha256Hex(string? hex)
    {
        if (string.IsNullOrWhiteSpace(hex) || hex.Length != 64) return false;
        foreach (char c in hex)
        {
            bool isHex = (c is >= '0' and <= '9') || (c is >= 'a' and <= 'f') || (c is >= 'A' and <= 'F');
            if (!isHex) return false;
        }
        return true;
    }

    public static async Task<bool> VerifyFileSha256Async(string filePath, string expectedSha256Hex, CancellationToken ct = default)
    {
        if (!File.Exists(filePath) || !IsValidSha256Hex(expectedSha256Hex)) return false;
        await using var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, useAsync: true);
        byte[] actual = await SHA256.HashDataAsync(fs, ct);
        byte[] expected = Convert.FromHexString(expectedSha256Hex);
        return CryptographicOperations.FixedTimeEquals(actual, expected);
    }

    public static bool VerifyFileSha256(string filePath, string expectedSha256Hex)
    {
        if (!File.Exists(filePath) || !IsValidSha256Hex(expectedSha256Hex)) return false;
        using var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read);
        byte[] actual = SHA256.HashData(fs);
        byte[] expected = Convert.FromHexString(expectedSha256Hex);
        return CryptographicOperations.FixedTimeEquals(actual, expected);
    }

    private static async Task<Dictionary<string, string>> TryFetchSha256SumsAsync(string url, CancellationToken ct)
    {
        try
        {
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct);
            linked.CancelAfter(TimeSpan.FromSeconds(5));
            using var resp = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, linked.Token);
            if (!resp.IsSuccessStatusCode) return new(StringComparer.OrdinalIgnoreCase);
            string text = await resp.Content.ReadAsStringAsync(linked.Token);
            return ParseSha256Sums(text);
        }
        catch
        {
            return new(StringComparer.OrdinalIgnoreCase);
        }
    }

    private static async Task<Dictionary<string, string>> TryFetchLocalizedNotesAsync(
        string? releaseNotesAssetUrl, string tagName, CancellationToken ct)
    {
        // 1. Prefer the release-notes.json asset attached directly to this GitHub Release
        if (!string.IsNullOrWhiteSpace(releaseNotesAssetUrl))
        {
            try
            {
                using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct);
                linked.CancelAfter(TimeSpan.FromSeconds(4));
                using var resp = await Http.GetAsync(releaseNotesAssetUrl, HttpCompletionOption.ResponseHeadersRead, linked.Token);
                if (resp.IsSuccessStatusCode)
                {
                    string json = await resp.Content.ReadAsStringAsync(linked.Token);
                    var parsed = ParseLocalizedNotesJson(json, tagName);
                    if (parsed.Count > 0) return parsed;
                }
            }
            catch { }
        }

        // 2. Fallback: fetch multi-language changelog catalog from the repository
        try
        {
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct);
            linked.CancelAfter(TimeSpan.FromSeconds(4));
            using var resp = await Http.GetAsync(RawChangelogsFallbackUrl, HttpCompletionOption.ResponseHeadersRead, linked.Token);
            if (resp.IsSuccessStatusCode)
            {
                string json = await resp.Content.ReadAsStringAsync(linked.Token);
                return ParseLocalizedNotesJson(json, tagName);
            }
        }
        catch { }

        return new(StringComparer.OrdinalIgnoreCase);
    }

    public static Dictionary<string, string> ParseLocalizedNotesJson(string json, string? tagName = null)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(json)) return result;

        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return result;

            // Supports either flat { "ru": "...", "en": "..." } or nested { "v1.0.6": { "ru": "...", "en": "..." } }
            JsonElement target = root;
            if (!string.IsNullOrWhiteSpace(tagName) &&
                root.TryGetProperty(tagName, out var tagObj) &&
                tagObj.ValueKind == JsonValueKind.Object)
            {
                target = tagObj;
            }

            foreach (var prop in target.EnumerateObject())
            {
                if (prop.Value.ValueKind == JsonValueKind.String)
                {
                    string val = prop.Value.GetString()?.Trim() ?? "";
                    if (!string.IsNullOrEmpty(val))
                        result[prop.Name] = val;
                }
                else if (prop.Value.ValueKind == JsonValueKind.Array)
                {
                    var lines = new List<string>();
                    foreach (var item in prop.Value.EnumerateArray())
                    {
                        if (item.ValueKind == JsonValueKind.String)
                        {
                            string line = item.GetString()?.Trim() ?? "";
                            if (!string.IsNullOrEmpty(line))
                                lines.Add(line.StartsWith("- ", StringComparison.Ordinal) ? line : $"- {line}");
                        }
                    }
                    if (lines.Count > 0)
                        result[prop.Name] = string.Join("\n", lines);
                }
            }
        }
        catch { }

        return result;
    }

    private static void TryDeleteFile(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); } catch { }
    }

    private static bool TryParseTagVersion(string tag, out Version version)
    {
        version = new Version(0, 0, 0);
        if (string.IsNullOrWhiteSpace(tag)) return false;

        string cleaned = tag.Trim().TrimStart('v', 'V');
        int dashIdx = cleaned.IndexOf('-');
        if (dashIdx > 0) cleaned = cleaned[..dashIdx];

        if (!Version.TryParse(cleaned, out var parsed)) return false;
        version = new Version(parsed.Major, Math.Max(0, parsed.Minor), Math.Max(0, parsed.Build));
        return true;
    }
}
