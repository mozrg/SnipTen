using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Reflection;
using System.Text.Json;

namespace SnipTen.Services;

public enum UpdateCheckStatus
{
    UpToDate,
    UpdateAvailable,
    NoReleases,
    Error
}

public sealed class UpdateInfo
{
    public required Version Version { get; init; }
    public required string TagName { get; init; }
    public required string ReleaseNotes { get; init; }
    public required string ReleasePageUrl { get; init; }
    public string? DownloadUrl { get; init; }
    public string? AssetFileName { get; init; }
    public long AssetSizeBytes { get; init; }
    public bool IsInstallerAsset => !string.IsNullOrEmpty(AssetFileName) &&
        AssetFileName.Contains("Setup", StringComparison.OrdinalIgnoreCase);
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

    private static readonly HttpClient Http = CreateHttpClient();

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
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd($"SnipTen/{CurrentVersionString}");
        client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        client.DefaultRequestHeaders.CacheControl = new CacheControlHeaderValue { NoCache = true };
        return client;
    }

    public async Task<UpdateCheckResult> CheckForUpdatesAsync(CancellationToken ct = default)
    {
        try
        {
            using var response = await Http.GetAsync(LatestReleaseApiUrl, ct);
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

            string? setupUrl = null;
            string? setupName = null;
            long setupSize = 0;

            string? standaloneSetupUrl = null;
            string? standaloneSetupName = null;
            long standaloneSetupSize = 0;

            string? exeUrl = null;
            string? exeName = null;
            long exeSize = 0;

            string? standaloneExeUrl = null;
            string? standaloneExeName = null;
            long standaloneExeSize = 0;

            if (root.TryGetProperty("assets", out var assetsEl) && assetsEl.ValueKind == JsonValueKind.Array)
            {
                foreach (var asset in assetsEl.EnumerateArray())
                {
                    string name = asset.TryGetProperty("name", out var nEl) ? nEl.GetString() ?? "" : "";
                    string dl = asset.TryGetProperty("browser_download_url", out var dlEl) ? dlEl.GetString() ?? "" : "";
                    long sz = asset.TryGetProperty("size", out var szEl) ? szEl.GetInt64() : 0;

                    if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                    {
                        bool isSetup = name.Contains("Setup", StringComparison.OrdinalIgnoreCase);
                        bool isStandalone = name.Contains("Standalone", StringComparison.OrdinalIgnoreCase);

                        if (isSetup && isStandalone)
                        {
                            standaloneSetupUrl = dl;
                            standaloneSetupName = name;
                            standaloneSetupSize = sz;
                        }
                        else if (isSetup)
                        {
                            setupUrl = dl;
                            setupName = name;
                            setupSize = sz;
                        }
                        else if (isStandalone)
                        {
                            standaloneExeUrl = dl;
                            standaloneExeName = name;
                            standaloneExeSize = sz;
                        }
                        else if (name.Equals("SnipTen.exe", StringComparison.OrdinalIgnoreCase) || exeUrl == null)
                        {
                            exeUrl = dl;
                            exeName = name;
                            exeSize = sz;
                        }
                    }
                }
            }

            string? chosenUrl;
            string? chosenName;
            long chosenSize;
            if (IsStandaloneBuild)
            {
                chosenUrl = standaloneSetupUrl ?? standaloneExeUrl ?? setupUrl ?? exeUrl;
                chosenName = standaloneSetupUrl != null ? standaloneSetupName
                    : standaloneExeUrl != null ? standaloneExeName
                    : setupUrl != null ? setupName : exeName;
                chosenSize = standaloneSetupUrl != null ? standaloneSetupSize
                    : standaloneExeUrl != null ? standaloneExeSize
                    : setupUrl != null ? setupSize : exeSize;
            }
            else
            {
                chosenUrl = setupUrl ?? exeUrl ?? standaloneSetupUrl ?? standaloneExeUrl;
                chosenName = setupUrl != null ? setupName
                    : exeUrl != null ? exeName
                    : standaloneSetupUrl != null ? standaloneSetupName : standaloneExeName;
                chosenSize = setupUrl != null ? setupSize
                    : exeUrl != null ? exeSize
                    : standaloneSetupUrl != null ? standaloneSetupSize : standaloneExeSize;
            }

            if (remoteVersion > CurrentVersion)
            {
                return new UpdateCheckResult
                {
                    Status = UpdateCheckStatus.UpdateAvailable,
                    Update = new UpdateInfo
                    {
                        Version = remoteVersion,
                        TagName = tagName,
                        ReleaseNotes = body.Trim(),
                        ReleasePageUrl = htmlUrl,
                        DownloadUrl = chosenUrl,
                        AssetFileName = chosenName,
                        AssetSizeBytes = chosenSize
                    }
                };
            }

            return new UpdateCheckResult { Status = UpdateCheckStatus.UpToDate };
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

    public async Task<string> DownloadUpdateAsync(
        UpdateInfo info,
        IProgress<UpdateDownloadProgress>? progress = null,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(info.DownloadUrl))
            throw new InvalidOperationException("No downloadable asset found in this release.");

        string safeName = string.IsNullOrWhiteSpace(info.AssetFileName)
            ? $"SnipTenSetup_{info.Version}.exe"
            : info.AssetFileName;

        string tempDir = Path.Combine(Path.GetTempPath(), "SnipTenUpdate");
        Directory.CreateDirectory(tempDir);
        string destPath = Path.Combine(tempDir, safeName);

        using var response = await Http.GetAsync(info.DownloadUrl, HttpCompletionOption.ResponseHeadersRead, ct);
        response.EnsureSuccessStatusCode();

        long total = response.Content.Headers.ContentLength ?? info.AssetSizeBytes;
        await using var input = await response.Content.ReadAsStreamAsync(ct);
        await using var output = new FileStream(destPath, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true);

        byte[] buffer = new byte[81920];
        long downloaded = 0;
        int read;
        while ((read = await input.ReadAsync(buffer, ct)) > 0)
        {
            await output.WriteAsync(buffer.AsMemory(0, read), ct);
            downloaded += read;
            progress?.Report(new UpdateDownloadProgress(downloaded, total));
        }

        return destPath;
    }

    public static void LaunchUpdateAndExit(string downloadedFilePath, UpdateInfo info, Action exitCurrentApp)
    {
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
            // Portable direct-exe swap script
            string scriptPath = Path.Combine(Path.GetTempPath(), "SnipTenUpdate", "apply_update.cmd");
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
