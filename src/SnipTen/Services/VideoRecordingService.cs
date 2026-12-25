using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using SnipTen.Models;

namespace SnipTen.Services;

public enum VideoOutputFormat
{
    Mp4,
    Gif,
    Webm
}

public enum VideoCaptureMode
{
    SelectRegion = 0,
    ActiveMonitor = 1,
    PrimaryMonitor = 2,
    AllMonitors = 3
}

public enum VideoQuality
{
    Low = 0,
    Medium = 1,
    High = 2,
    Ultra = 3
}

public enum VideoEncoderPreset
{
    Ultrafast = 0,
    Veryfast = 1,
    Fast = 2
}

public enum VideoCaptureBackend
{
    Auto = 0,
    DdaGrab = 1,
    GdiGrab = 2
}

public sealed record VideoRecordingOptions(
    int PhysicalLeft,
    int PhysicalTop,
    int PhysicalWidth,
    int PhysicalHeight,
    VideoOutputFormat Format,
    int Fps,
    bool RecordSystemAudio,
    bool RecordMicrophone,
    bool DrawMouseCursor,
    string OutputFolder,
    string FilePrefix,
    VideoQuality Quality = VideoQuality.High,
    VideoEncoderPreset Preset = VideoEncoderPreset.Veryfast,
    int AudioBitrateKbps = 192,
    bool ShowRecordingFrame = true,
    VideoCaptureBackend Backend = VideoCaptureBackend.Auto);

public sealed record VideoRecordingResult(
    bool Success,
    string? OutputPath,
    TimeSpan Duration,
    string? ErrorMessage = null);

/// <summary>
/// Screen video recorder powered by the pinned FFmpeg 9.1 Video Addon + native WASAPI audio capture.
/// Supports DXGI Desktop Duplication (ddagrab) with seamless automatic fallback to gdigrab,
/// MP4 (H.264 + AAC), palette-optimized GIF, WebM (VP8 + Opus), Pause/Resume via lossless concat,
/// and ArgumentList-based execution for zero shell/argument injection risk.
/// </summary>
public sealed class VideoRecordingService : IDisposable
{
    private readonly VideoRecordingOptions _options;
    private readonly string _ffmpegPath;
    private readonly string _sessionDir;
    private readonly List<string> _segments = [];
    private readonly Stopwatch _activeTimer = new();

    private Process? _activeFfmpeg;
    private WasapiAudioRecorder? _systemAudio;
    private WasapiAudioRecorder? _micAudio;
    private bool _isPaused;
    private bool _isStopped;
    private bool _disposed;
    private bool _forceGdiFallback;

    public bool IsRecording => !_isStopped && !_isPaused && _activeFfmpeg != null;
    public bool IsPaused => _isPaused;
    public TimeSpan Elapsed => _activeTimer.Elapsed;
    public VideoRecordingOptions Options => _options;

    public VideoRecordingService(VideoRecordingOptions options, string verifiedFfmpegPath)
    {
        _options = options;
        _ffmpegPath = verifiedFfmpegPath;
        _sessionDir = Path.Combine(Path.GetTempPath(), $"SnipTen_Rec_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_sessionDir);
    }

    public static string GetExtension(VideoOutputFormat format) => format switch
    {
        VideoOutputFormat.Gif => ".gif",
        VideoOutputFormat.Webm => ".webm",
        _ => ".mp4"
    };

    private static (int W, int H, int Fps, int DrawMouse, int Crf, string Preset) ComputeEncodingParams(VideoRecordingOptions opt)
    {
        int w = Math.Max(16, opt.PhysicalWidth & ~1);
        int h = Math.Max(16, opt.PhysicalHeight & ~1);
        int fps = opt.Format == VideoOutputFormat.Gif ? Math.Clamp(opt.Fps, 10, 20) : Math.Clamp(opt.Fps, 10, 60);
        int drawMouse = opt.DrawMouseCursor ? 1 : 0;
        int crf = opt.Quality switch
        {
            VideoQuality.Low => 28,
            VideoQuality.Medium => 23,
            VideoQuality.Ultra => 14,
            _ => 18
        };
        string preset = opt.Preset switch
        {
            VideoEncoderPreset.Ultrafast => "ultrafast",
            VideoEncoderPreset.Fast => "fast",
            _ => "veryfast"
        };
        return (w, h, fps, drawMouse, crf, preset);
    }

    public static List<string> BuildGdigrabSegmentArgList(VideoRecordingOptions opt, string outputSegmentPath)
    {
        var (w, h, fps, drawMouse, crf, preset) = ComputeEncodingParams(opt);
        return
        [
            "-y", "-hide_banner", "-loglevel", "error",
            "-f", "gdigrab",
            "-framerate", fps.ToString(CultureInfo.InvariantCulture),
            "-draw_mouse", drawMouse.ToString(CultureInfo.InvariantCulture),
            "-offset_x", opt.PhysicalLeft.ToString(CultureInfo.InvariantCulture),
            "-offset_y", opt.PhysicalTop.ToString(CultureInfo.InvariantCulture),
            "-video_size", $"{w}x{h}",
            "-i", "desktop",
            "-c:v", "libx264",
            "-preset", preset,
            "-crf", crf.ToString(CultureInfo.InvariantCulture),
            "-pix_fmt", "yuv420p",
            outputSegmentPath
        ];
    }

    public static List<string> BuildDdagrabSegmentArgList(
        VideoRecordingOptions opt,
        int outputIdx,
        int localOffsetX,
        int localOffsetY,
        string outputSegmentPath)
    {
        var (w, h, fps, drawMouse, crf, preset) = ComputeEncodingParams(opt);
        string filter = string.Create(CultureInfo.InvariantCulture,
            $"ddagrab=output_idx={outputIdx}:framerate={fps}:draw_mouse={drawMouse}:offset_x={localOffsetX}:offset_y={localOffsetY}:video_size={w}x{h}:output_fmt=bgra:allow_fallback=1,hwdownload,format=bgra,format=yuv420p");

        return
        [
            "-y", "-hide_banner", "-loglevel", "error",
            "-filter_complex", filter,
            "-c:v", "libx264",
            "-preset", preset,
            "-crf", crf.ToString(CultureInfo.InvariantCulture),
            "-pix_fmt", "yuv420p",
            outputSegmentPath
        ];
    }

    // Legacy string wrapper preserved for existing unit tests & readable diagnostics
    public static string BuildGdigrabSegmentArgs(VideoRecordingOptions opt, string outputSegmentPath) =>
        string.Join(" ", BuildGdigrabSegmentArgList(opt, outputSegmentPath)
            .Select(a => a.Contains(' ') ? $"\"{a}\"" : a));

    private static bool TryResolveDdaOutput(VideoRecordingOptions opt, out int outputIdx, out int localX, out int localY)
    {
        outputIdx = 0;
        localX = 0;
        localY = 0;

        if (opt.Backend == VideoCaptureBackend.GdiGrab)
            return false;

        try
        {
            var primary = ScreenCaptureService.GetPrimaryMonitorPhysicalRect();
            int w = Math.Max(16, opt.PhysicalWidth & ~1);
            int h = Math.Max(16, opt.PhysicalHeight & ~1);

            // Primary monitor is reliably DXGI output_idx=0 with zero ambiguity across GPU vendors
            if (opt.PhysicalLeft >= primary.X &&
                opt.PhysicalTop >= primary.Y &&
                opt.PhysicalLeft + w <= primary.X + primary.Width &&
                opt.PhysicalTop + h <= primary.Y + primary.Height)
            {
                outputIdx = 0;
                localX = opt.PhysicalLeft - primary.X;
                localY = opt.PhysicalTop - primary.Y;
                return true;
            }
        }
        catch { }

        return false;
    }

    public bool Start(out string? errorMessage)
    {
        errorMessage = null;
        if (!File.Exists(_ffmpegPath))
        {
            errorMessage = "FFmpeg addon binary not found.";
            return false;
        }

        try
        {
            if (_options.Format != VideoOutputFormat.Gif)
            {
                if (_options.RecordSystemAudio)
                {
                    _systemAudio = new WasapiAudioRecorder(Path.Combine(_sessionDir, "sys.wav"), loopback: true);
                    _systemAudio.Start();
                }

                if (_options.RecordMicrophone)
                {
                    _micAudio = new WasapiAudioRecorder(Path.Combine(_sessionDir, "mic.wav"), loopback: false);
                    _micAudio.Start();
                }
            }

            StartNewVideoSegment();
            _activeTimer.Start();
            return true;
        }
        catch (Exception ex)
        {
            errorMessage = ex.Message;
            CleanupSession();
            return false;
        }
    }

    public void Pause()
    {
        if (_isPaused || _isStopped) return;
        _isPaused = true;
        _activeTimer.Stop();
        _systemAudio?.SetPaused(true);
        _micAudio?.SetPaused(true);
        StopCurrentVideoSegment();
    }

    public void Resume()
    {
        if (!_isPaused || _isStopped) return;
        _isPaused = false;
        StartNewVideoSegment();
        _systemAudio?.SetPaused(false);
        _micAudio?.SetPaused(false);
        _activeTimer.Start();
    }

    public async Task<VideoRecordingResult> StopAndFinalizeAsync()
    {
        if (_isStopped)
            return new VideoRecordingResult(false, null, _activeTimer.Elapsed, "ALREADY_STOPPED");

        _isStopped = true;
        _activeTimer.Stop();
        var duration = _activeTimer.Elapsed;

        try
        {
            await Task.Run(() =>
            {
                StopCurrentVideoSegment();
                _systemAudio?.Stop();
                _micAudio?.Stop();
            });

            var validSegments = _segments.Where(s => File.Exists(s) && new FileInfo(s).Length > 128).ToList();
            if (validSegments.Count == 0)
                return new VideoRecordingResult(false, null, duration, "NO_VIDEO_CAPTURED");

            string mergedVideo = validSegments.Count == 1
                ? validSegments[0]
                : await ConcatSegmentsAsync(validSegments);

            string outputPath = GenerateUniqueOutputPath();
            Directory.CreateDirectory(Path.GetDirectoryName(outputPath)!);

            bool hasSys = _systemAudio?.HasCapturedAudio == true && File.Exists(_systemAudio.WavPath);
            bool hasMic = _micAudio?.HasCapturedAudio == true && File.Exists(_micAudio.WavPath);

            await FinalizeOutputAsync(mergedVideo, outputPath, hasSys ? _systemAudio!.WavPath : null, hasMic ? _micAudio!.WavPath : null);

            if (!File.Exists(outputPath) || new FileInfo(outputPath).Length < 128)
                return new VideoRecordingResult(false, null, duration, "FINALIZE_FAILED");

            return new VideoRecordingResult(true, outputPath, duration);
        }
        catch (Exception ex)
        {
            return new VideoRecordingResult(false, null, duration, ex.Message);
        }
        finally
        {
            CleanupSession();
        }
    }

    public void Cancel()
    {
        _isStopped = true;
        _activeTimer.Stop();
        try { StopCurrentVideoSegment(); } catch { }
        try { _systemAudio?.Stop(); } catch { }
        try { _micAudio?.Stop(); } catch { }
        CleanupSession();
    }

    private void StartNewVideoSegment()
    {
        string segPath = Path.Combine(_sessionDir, $"seg_{_segments.Count:D3}.mp4");
        _segments.Add(segPath);

        if (!_forceGdiFallback && TryResolveDdaOutput(_options, out int outputIdx, out int localX, out int localY))
        {
            var ddaArgs = BuildDdagrabSegmentArgList(_options, outputIdx, localX, localY, segPath);
            var proc = StartFfmpegProcess(ddaArgs);
            // Verify ddagrab didn't immediately fail (e.g., RDP session or unsupported D3D11 driver)
            if (!proc.WaitForExit(320))
            {
                _activeFfmpeg = proc;
                return;
            }

            // Seamless fallback to gdigrab!
            try { proc.Dispose(); } catch { }
            _forceGdiFallback = true;
            try { if (File.Exists(segPath)) File.Delete(segPath); } catch { }
        }

        var gdiArgs = BuildGdigrabSegmentArgList(_options, segPath);
        _activeFfmpeg = StartFfmpegProcess(gdiArgs);
    }

    private Process StartFfmpegProcess(IReadOnlyList<string> argList)
    {
        var psi = new ProcessStartInfo
        {
            FileName = _ffmpegPath,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardError = true,
            RedirectStandardOutput = true
        };
        foreach (string a in argList)
            psi.ArgumentList.Add(a);

        var proc = new Process { StartInfo = psi };
        proc.Start();
        proc.BeginErrorReadLine();
        return proc;
    }

    private void StopCurrentVideoSegment()
    {
        var proc = _activeFfmpeg;
        _activeFfmpeg = null;
        if (proc == null) return;

        try
        {
            if (!proc.HasExited)
            {
                try
                {
                    proc.StandardInput.WriteLine("q");
                    proc.StandardInput.Flush();
                }
                catch { }

                if (!proc.WaitForExit(4500))
                {
                    try { proc.Kill(); } catch { }
                    proc.WaitForExit(1500);
                }
            }
        }
        catch { }
        finally
        {
            proc.Dispose();
        }
    }

    private async Task<string> ConcatSegmentsAsync(List<string> segments)
    {
        string listPath = Path.Combine(_sessionDir, "concat.txt");
        var sb = new StringBuilder();
        foreach (string s in segments)
        {
            sb.Append("file '").Append(s.Replace("'", "'\\''")).AppendLine("'");
        }
        await File.WriteAllTextAsync(listPath, sb.ToString(), new UTF8Encoding(false));

        string merged = Path.Combine(_sessionDir, "merged.mp4");
        await RunFfmpegArgsAsync(["-y", "-hide_banner", "-loglevel", "error", "-f", "concat", "-safe", "0", "-i", listPath, "-c", "copy", merged]);
        return merged;
    }

    private async Task FinalizeOutputAsync(string videoInput, string outputPath, string? sysWav, string? micWav)
    {
        int audioBitrate = _options.AudioBitrateKbps is 128 or 192 or 256 or 320 ? _options.AudioBitrateKbps : 192;

        if (_options.Format == VideoOutputFormat.Gif)
        {
            int gifFps = Math.Clamp(_options.Fps, 10, 20);
            int maxWidth = _options.Quality switch
            {
                VideoQuality.Low => 720,
                VideoQuality.Medium => 960,
                VideoQuality.Ultra => 1920,
                _ => 1280
            };
            string filter = $"fps={gifFps},scale='min({maxWidth},iw)':-1:flags=lanczos,split[s0][s1];[s0]palettegen=max_colors=256:stats_mode=diff[p];[s1][p]paletteuse=dither=bayer:bayer_scale=3";
            await RunFfmpegArgsAsync(["-y", "-hide_banner", "-loglevel", "error", "-i", videoInput, "-vf", filter, "-loop", "0", outputPath]);
            return;
        }

        if (_options.Format == VideoOutputFormat.Webm)
        {
            string[] vp8Args = _options.Quality switch
            {
                VideoQuality.Low => ["-c:v", "libvpx", "-b:v", "1.5M", "-crf", "30", "-deadline", "realtime", "-cpu-used", "5"],
                VideoQuality.Medium => ["-c:v", "libvpx", "-b:v", "3M", "-crf", "24", "-deadline", "realtime", "-cpu-used", "5"],
                VideoQuality.Ultra => ["-c:v", "libvpx", "-b:v", "10M", "-crf", "14", "-deadline", "realtime", "-cpu-used", "5"],
                _ => ["-c:v", "libvpx", "-b:v", "6M", "-crf", "18", "-deadline", "realtime", "-cpu-used", "5"]
            };
            string[] audioArgs = ["-c:a", "libopus", "-b:a", $"{audioBitrate}k"];
            await RunFfmpegArgsAsync(BuildMuxArgList(videoInput, outputPath, sysWav, micWav, vp8Args, audioArgs));
            return;
        }

        // MP4: fast stream copy when no re-encode needed, plus AAC audio muxing
        if (sysWav == null && micWav == null)
        {
            await RunFfmpegArgsAsync(["-y", "-hide_banner", "-loglevel", "error", "-i", videoInput, "-c", "copy", "-movflags", "+faststart", outputPath]);
        }
        else
        {
            await RunFfmpegArgsAsync(BuildMuxArgList(
                videoInput, outputPath, sysWav, micWav,
                ["-c:v", "copy"],
                ["-c:a", "aac", "-b:a", $"{audioBitrate}k", "-movflags", "+faststart"]));
        }
    }

    private static List<string> BuildMuxArgList(
        string video,
        string output,
        string? sysWav,
        string? micWav,
        string[] videoCodecArgs,
        string[] audioCodecArgs)
    {
        var args = new List<string> { "-y", "-hide_banner", "-loglevel", "error", "-i", video };
        if (sysWav != null && micWav != null)
        {
            args.AddRange(["-i", sysWav, "-i", micWav,
                "-filter_complex", "[1:a][2:a]amix=inputs=2:duration=longest:dropout_transition=2[aout]",
                "-map", "0:v", "-map", "[aout]"]);
            args.AddRange(videoCodecArgs);
            args.AddRange(audioCodecArgs);
            args.AddRange(["-shortest", output]);
            return args;
        }

        string? singleAudio = sysWav ?? micWav;
        if (singleAudio != null)
        {
            args.AddRange(["-i", singleAudio, "-map", "0:v", "-map", "1:a"]);
            args.AddRange(videoCodecArgs);
            args.AddRange(audioCodecArgs);
            args.AddRange(["-shortest", output]);
            return args;
        }

        args.AddRange(videoCodecArgs);
        args.Add(output);
        return args;
    }

    private async Task RunFfmpegArgsAsync(IReadOnlyList<string> argList)
    {
        var psi = new ProcessStartInfo
        {
            FileName = _ffmpegPath,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardError = true,
            RedirectStandardOutput = true
        };
        foreach (string a in argList)
            psi.ArgumentList.Add(a);

        using var proc = new Process { StartInfo = psi };
        proc.Start();
        string err = await proc.StandardError.ReadToEndAsync();
        await proc.WaitForExitAsync();
        if (proc.ExitCode != 0)
            throw new InvalidOperationException(string.IsNullOrWhiteSpace(err) ? $"FFmpeg exited with code {proc.ExitCode}" : err.Trim());
    }

    private string GenerateUniqueOutputPath()
    {
        string folder = string.IsNullOrWhiteSpace(_options.OutputFolder)
            ? AppSettings.GetDefaultVideosFolder()
            : _options.OutputFolder;
        string ext = GetExtension(_options.Format);
        string baseName = $"{_options.FilePrefix} {DateTime.Now:yyyy-MM-dd HHmmss}";
        int counter = 0;
        while (true)
        {
            string candidate = counter == 0 ? baseName : $"{baseName} ({counter})";
            string path = Path.Combine(folder, candidate + ext);
            if (!File.Exists(path)) return path;
            counter++;
        }
    }

    private void CleanupSession()
    {
        try { _systemAudio?.Dispose(); } catch { }
        try { _micAudio?.Dispose(); } catch { }
        _systemAudio = null;
        _micAudio = null;

        try
        {
            if (Directory.Exists(_sessionDir))
                Directory.Delete(_sessionDir, recursive: true);
        }
        catch { }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Cancel();
    }
}
