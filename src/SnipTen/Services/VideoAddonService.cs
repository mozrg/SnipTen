using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;

namespace SnipTen.Services;

public sealed record VideoAddonDownloadProgress(long BytesDownloaded, long TotalBytes, string Stage)
{
    public double Percentage => TotalBytes > 0 ? Math.Clamp(BytesDownloaded * 100.0 / TotalBytes, 0, 100) : 0;
}

public sealed class VideoAddonManifest
{
    public string Version { get; set; } = "";
    public string FfmpegVersion { get; set; } = "";
    public string FfmpegSha256 { get; set; } = "";
    public string ZipSha256 { get; set; } = "";
    public DateTime InstalledUtc { get; set; } = DateTime.UtcNow;
}

/// <summary>
/// Manages the optional downloadable Video Recording Addon (pinned FFmpeg 9.1 essentials binary)
/// so the base SnipTen installer (~7 MB) and tray RAM (~6 MB) stay lightweight.
///
/// Security model:
/// 1. The exact expected SHA-256 of ffmpeg.exe is compiled directly into SnipTen.exe (PinnedFfmpegExeSha256)
///    so an attacker cannot tamper with both ffmpeg.exe and addon.json in user-writable %LocalAppData%.
/// 2. When running elevated (Administrator Game Mode), SnipTen NEVER executes ffmpeg.exe from %LocalAppData%:
///    it copies ffmpeg.exe into an Administrators+SYSTEM-only ACL folder (%ProgramData%\SnipTen\Addons\video),
///    re-verifies the protected copy against PinnedFfmpegExeSha256, and executes ONLY that protected copy.
/// 3. Downloads are restricted to official GitHub HTTPS hosts and verified against SHA256SUMS.txt + API digest.
/// </summary>
public static class VideoAddonService
{
    public const string AddonAssetName = "SnipTen-VideoAddon-win-x64.zip";
    public const string PinnedFfmpegVersion = "9.1-essentials";
    public const string PinnedFfmpegExeSha256 = "ed8f66cb877087a96f5bbb40a2944f0e764f2ad8870d5cb647360d912e62bc07";

    private const string LatestReleaseApiUrl = $"https://api.github.com/repos/{UpdateService.GitHubOwner}/{UpdateService.GitHubRepo}/releases/latest";
    private const string AllReleasesApiUrl = $"https://api.github.com/repos/{UpdateService.GitHubOwner}/{UpdateService.GitHubRepo}/releases?per_page=8";

    private static readonly HttpClient Http = CreateHttpClient();

    private static HttpClient CreateHttpClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd($"SnipTen/{UpdateService.CurrentVersionString}");
        client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        client.DefaultRequestHeaders.CacheControl = new CacheControlHeaderValue { NoCache = true };
        return client;
    }

    public static string GetAddonDirectory()
    {
        return Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "SnipTen",
            "addons",
            "video");
    }

    public static string GetElevatedAddonDirectory()
    {
        string root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "SnipTen");
        string addons = Path.Combine(root, "Addons");
        string video = Path.Combine(addons, "video");
        UpdateService.EnsureAdminOnlyDirectory(root);
        UpdateService.EnsureAdminOnlyDirectory(addons);
        UpdateService.EnsureAdminOnlyDirectory(video);
        return video;
    }

    public static string GetFfmpegPath()
    {
        string localPath = Path.Combine(GetAddonDirectory(), "ffmpeg.exe");
        if (File.Exists(localPath)) return localPath;

        string? exeDir = Path.GetDirectoryName(Environment.ProcessPath);
        if (!string.IsNullOrEmpty(exeDir))
        {
            string besideExe = Path.Combine(exeDir, "addons", "video", "ffmpeg.exe");
            if (File.Exists(besideExe)) return besideExe;
        }

        string programDataPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
            "SnipTen", "Addons", "video", "ffmpeg.exe");
        if (File.Exists(programDataPath)) return programDataPath;

        return localPath;
    }

    public static string GetManifestPath(string ffmpegPath)
    {
        string dir = Path.GetDirectoryName(ffmpegPath) ?? GetAddonDirectory();
        return Path.Combine(dir, "addon.json");
    }

    public static bool IsInstalled()
    {
        string path = GetFfmpegPath();
        return File.Exists(path) && new FileInfo(path).Length > 1_000_000;
    }

    public static long GetInstalledSizeBytes()
    {
        string path = GetFfmpegPath();
        if (!File.Exists(path)) return 0;
        try
        {
            string dir = Path.GetDirectoryName(path) ?? GetAddonDirectory();
            return Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories)
                .Sum(f => new FileInfo(f).Length);
        }
        catch
        {
            return 0;
        }
    }

    /// <summary>
    /// Verifies ffmpeg.exe strictly against the compiled-in PinnedFfmpegExeSha256 hash.
    /// When running elevated, ensures a verified copy exists inside Admin/SYSTEM-only %ProgramData%\SnipTen\Addons\video
    /// and returns THAT protected path (never executing directly from user-writable %LocalAppData%).
    /// </summary>
    public static bool VerifyInstalledBinaryIntegrity(out string safeExecutablePath)
    {
        safeExecutablePath = string.Empty;

        try
        {
            if (ElevationService.IsRunningAsAdmin)
            {
                return EnsureVerifiedElevatedCopy(out safeExecutablePath);
            }

            string localPath = GetFfmpegPath();
            if (!File.Exists(localPath)) return false;
            if ((File.GetAttributes(localPath) & FileAttributes.ReparsePoint) != 0) return false;

            if (!UpdateService.VerifyFileSha256(localPath, PinnedFfmpegExeSha256))
                return false;

            safeExecutablePath = localPath;
            return true;
        }
        catch
        {
            safeExecutablePath = string.Empty;
            return false;
        }
    }

    private static bool EnsureVerifiedElevatedCopy(out string protectedExePath)
    {
        protectedExePath = string.Empty;
        string protectedDir = GetElevatedAddonDirectory();
        string destExe = Path.Combine(protectedDir, "ffmpeg.exe");

        // 1. If protected Admin-only copy already exists and matches compiled-in hash, use it directly
        if (File.Exists(destExe) &&
            (File.GetAttributes(destExe) & FileAttributes.ReparsePoint) == 0 &&
            UpdateService.VerifyFileSha256(destExe, PinnedFfmpegExeSha256))
        {
            protectedExePath = destExe;
            return true;
        }

        // 2. Otherwise copy from user's addon folder into a temp file INSIDE the Admin-only directory,
        //    verify the copy against compiled-in PinnedFfmpegExeSha256 (eliminates TOCTOU race!), then move atomically.
        string sourceCandidate = GetFfmpegPath();
        if (!File.Exists(sourceCandidate) ||
            string.Equals(Path.GetFullPath(sourceCandidate), Path.GetFullPath(destExe), StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if ((File.GetAttributes(sourceCandidate) & FileAttributes.ReparsePoint) != 0)
            return false;

        string stagedTemp = Path.Combine(protectedDir, $"ffmpeg.{Guid.NewGuid():N}.staging");
        try
        {
            File.Copy(sourceCandidate, stagedTemp, overwrite: true);
            if (!UpdateService.VerifyFileSha256(stagedTemp, PinnedFfmpegExeSha256))
            {
                TryDeleteFile(stagedTemp);
                return false;
            }

            File.Move(stagedTemp, destExe, overwrite: true);
            protectedExePath = destExe;
            return true;
        }
        catch
        {
            TryDeleteFile(stagedTemp);
            return false;
        }
    }

    public static async Task DownloadAndInstallAsync(
        IProgress<VideoAddonDownloadProgress>? progress = null,
        CancellationToken ct = default)
    {
        progress?.Report(new VideoAddonDownloadProgress(0, 0, "resolving"));

        var (zipUrl, expectedZipSha256, tagName, zipSize) = await ResolveAddonAssetAsync(ct);
        if (string.IsNullOrWhiteSpace(zipUrl))
            throw new InvalidOperationException("ADDON_NOT_FOUND");
        if (!UpdateService.IsTrustedGitHubDownloadUrl(zipUrl))
            throw new UpdateVerificationException("UNTRUSTED_HOST", "Video addon URL is not an official GitHub HTTPS host.");
        if (!UpdateService.IsValidSha256Hex(expectedZipSha256))
            throw new UpdateVerificationException("CHECKSUM_MISSING", "Video addon SHA-256 checksum is missing.");

        string secureDir = UpdateService.GetSecureUpdateDirectory();
        string tempZip = Path.Combine(secureDir, $"{AddonAssetName}.{Guid.NewGuid():N}.downloading");
        string targetDir = ElevationService.IsRunningAsAdmin ? GetElevatedAddonDirectory() : GetAddonDirectory();

        try
        {
            using var resp = await Http.GetAsync(zipUrl, HttpCompletionOption.ResponseHeadersRead, ct);
            resp.EnsureSuccessStatusCode();

            long total = resp.Content.Headers.ContentLength ?? zipSize;
            await using (var input = await resp.Content.ReadAsStreamAsync(ct))
            await using (var output = new FileStream(tempZip, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true))
            {
                byte[] buffer = new byte[81920];
                long downloaded = 0;
                int read;
                while ((read = await input.ReadAsync(buffer, ct)) > 0)
                {
                    await output.WriteAsync(buffer.AsMemory(0, read), ct);
                    downloaded += read;
                    progress?.Report(new VideoAddonDownloadProgress(downloaded, total, "downloading"));
                }
            }

            progress?.Report(new VideoAddonDownloadProgress(total, total, "verifying"));
            if (!await UpdateService.VerifyFileSha256Async(tempZip, expectedZipSha256!, ct))
            {
                TryDeleteFile(tempZip);
                throw new UpdateVerificationException("CHECKSUM_MISMATCH", "Video addon failed SHA-256 verification.");
            }

            progress?.Report(new VideoAddonDownloadProgress(total, total, "extracting"));
            await Task.Run(() => ExtractVerifiedAddonZip(tempZip, targetDir, tagName, expectedZipSha256!, PinnedFfmpegExeSha256), ct);

            // Also place a copy in standard user addon directory when installed while elevated so non-admin runs detect it too
            if (ElevationService.IsRunningAsAdmin)
            {
                try
                {
                    string userDir = GetAddonDirectory();
                    Directory.CreateDirectory(userDir);
                    File.Copy(Path.Combine(targetDir, "ffmpeg.exe"), Path.Combine(userDir, "ffmpeg.exe"), overwrite: true);
                    if (File.Exists(Path.Combine(targetDir, "addon.json")))
                        File.Copy(Path.Combine(targetDir, "addon.json"), Path.Combine(userDir, "addon.json"), overwrite: true);
                }
                catch { }
            }

            progress?.Report(new VideoAddonDownloadProgress(total, total, "done"));
        }
        finally
        {
            TryDeleteFile(tempZip);
        }
    }

    public static void ExtractVerifiedAddonZip(
        string zipPath,
        string targetDir,
        string versionTag,
        string zipSha256,
        string? requiredFfmpegSha256 = null)
    {
        Directory.CreateDirectory(targetDir);
        string ffmpegDest = Path.Combine(targetDir, "ffmpeg.exe");
        string ffmpegTmp = Path.Combine(targetDir, $"ffmpeg.{Guid.NewGuid():N}.tmp");

        try
        {
            using var archive = ZipFile.OpenRead(zipPath);
            var ffmpegEntry = archive.Entries.FirstOrDefault(e =>
                e.Name.Equals("ffmpeg.exe", StringComparison.OrdinalIgnoreCase));
            if (ffmpegEntry == null)
                throw new InvalidDataException("ffmpeg.exe was not found inside the addon archive.");

            ffmpegEntry.ExtractToFile(ffmpegTmp, overwrite: true);

            string ffmpegSha256;
            using (var fs = File.OpenRead(ffmpegTmp))
                ffmpegSha256 = Convert.ToHexString(SHA256.HashData(fs)).ToLowerInvariant();

            if (!string.IsNullOrWhiteSpace(requiredFfmpegSha256) &&
                !string.Equals(ffmpegSha256, requiredFfmpegSha256, StringComparison.OrdinalIgnoreCase))
            {
                throw new UpdateVerificationException("CHECKSUM_MISMATCH",
                    "Extracted ffmpeg.exe does not match the pinned SHA-256 hash compiled into SnipTen.");
            }

            var licenseEntry = archive.Entries.FirstOrDefault(e =>
                e.Name.StartsWith("LICENSE", StringComparison.OrdinalIgnoreCase));
            if (licenseEntry != null)
            {
                try { licenseEntry.ExtractToFile(Path.Combine(targetDir, "LICENSE.ffmpeg.txt"), overwrite: true); } catch { }
            }

            File.Move(ffmpegTmp, ffmpegDest, overwrite: true);

            var manifest = new VideoAddonManifest
            {
                Version = versionTag,
                FfmpegVersion = PinnedFfmpegVersion,
                ZipSha256 = zipSha256.ToLowerInvariant(),
                FfmpegSha256 = ffmpegSha256,
                InstalledUtc = DateTime.UtcNow
            };
            File.WriteAllText(
                Path.Combine(targetDir, "addon.json"),
                JsonSerializer.Serialize(manifest, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch
        {
            TryDeleteFile(ffmpegTmp);
            throw;
        }
    }

    public static bool Uninstall()
    {
        try
        {
            string targetDir = GetAddonDirectory();
            string? exeDir = Path.GetDirectoryName(Environment.ProcessPath);
            var dirs = new List<string> { targetDir };
            if (!string.IsNullOrEmpty(exeDir))
                dirs.Add(Path.Combine(exeDir, "addons", "video"));
            if (ElevationService.IsRunningAsAdmin)
            {
                dirs.Add(Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
                    "SnipTen", "Addons", "video"));
            }

            foreach (string dir in dirs.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                if (!Directory.Exists(dir)) continue;
                try
                {
                    foreach (var p in Process.GetProcessesByName("ffmpeg"))
                    {
                        using (p)
                        {
                            try
                            {
                                string? mp = p.MainModule?.FileName;
                                if (!string.IsNullOrEmpty(mp) && mp.StartsWith(dir, StringComparison.OrdinalIgnoreCase))
                                {
                                    p.Kill();
                                    p.WaitForExit(2000);
                                }
                            }
                            catch { }
                        }
                    }
                }
                catch { }

                try { Directory.Delete(dir, recursive: true); } catch { }
            }

            return !IsInstalled();
        }
        catch
        {
            return false;
        }
    }

    private static async Task<(string? Url, string? Sha256, string TagName, long Size)> ResolveAddonAssetAsync(CancellationToken ct)
    {
        var urlsToCheck = new[] { LatestReleaseApiUrl, AllReleasesApiUrl };
        foreach (string apiUrl in urlsToCheck)
        {
            try
            {
                using var resp = await Http.GetAsync(apiUrl, ct);
                if (!resp.IsSuccessStatusCode) continue;

                await using var stream = await resp.Content.ReadAsStreamAsync(ct);
                using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
                var root = doc.RootElement;

                var releases = root.ValueKind == JsonValueKind.Array
                    ? root.EnumerateArray().ToList()
                    : [root];

                foreach (var rel in releases)
                {
                    string tag = rel.TryGetProperty("tag_name", out var tEl) ? tEl.GetString() ?? "" : "";
                    if (!rel.TryGetProperty("assets", out var assets) || assets.ValueKind != JsonValueKind.Array)
                        continue;

                    string? zipUrl = null;
                    string? apiDigest = null;
                    long zipSize = 0;
                    string? sumsUrl = null;

                    foreach (var asset in assets.EnumerateArray())
                    {
                        string name = asset.TryGetProperty("name", out var nEl) ? nEl.GetString() ?? "" : "";
                        string dl = asset.TryGetProperty("browser_download_url", out var dEl) ? dEl.GetString() ?? "" : "";
                        long sz = asset.TryGetProperty("size", out var sEl) ? sEl.GetInt64() : 0;

                        if (name.Equals(AddonAssetName, StringComparison.OrdinalIgnoreCase))
                        {
                            zipUrl = dl;
                            zipSize = sz;
                            if (asset.TryGetProperty("digest", out var digEl) && digEl.ValueKind == JsonValueKind.String)
                                apiDigest = UpdateService.ParseSha256Digest(digEl.GetString());
                        }
                        else if (name.Equals("SHA256SUMS.txt", StringComparison.OrdinalIgnoreCase))
                        {
                            sumsUrl = dl;
                        }
                    }

                    if (!string.IsNullOrWhiteSpace(zipUrl) && UpdateService.IsTrustedGitHubDownloadUrl(zipUrl))
                    {
                        string? sha = apiDigest;
                        if (!string.IsNullOrWhiteSpace(sumsUrl) && UpdateService.IsTrustedGitHubDownloadUrl(sumsUrl))
                        {
                            try
                            {
                                using var sumResp = await Http.GetAsync(sumsUrl, ct);
                                if (sumResp.IsSuccessStatusCode)
                                {
                                    var sums = UpdateService.ParseSha256Sums(await sumResp.Content.ReadAsStringAsync(ct));
                                    if (sums.TryGetValue(AddonAssetName, out var sumsHash))
                                    {
                                        if (!string.IsNullOrWhiteSpace(sha) &&
                                            !string.Equals(sha, sumsHash, StringComparison.OrdinalIgnoreCase))
                                        {
                                            sha = null; // Conflict -> refuse!
                                        }
                                        else
                                        {
                                            sha = sumsHash;
                                        }
                                    }
                                }
                            }
                            catch { }
                        }

                        return (zipUrl, sha, tag, zipSize);
                    }
                }
            }
            catch { }
        }

        return (null, null, "", 0);
    }

    private static void TryDeleteFile(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); } catch { }
    }
}
