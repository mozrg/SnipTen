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
    bool ShowRecordingFrame = true);

public sealed record VideoRecordingResult(
    bool Success,
    string? OutputPath,
    TimeSpan Duration,
    string? ErrorMessage = null);

/// <summary>
/// Screen video recorder powered by the optional FFmpeg Video Addon + native WASAPI audio capture.
/// Supports MP4 (H.264 + AAC), high-quality palette-optimized GIF, WebM (VP8 + Opus),
/// Pause/Resume (via lossless segment concat), and multi-monitor negative physical offsets.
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

    public bool IsRecording => !_isStopped && !_isPaused && _activeFfmpeg != null;
    public bool IsPaused => _isPaused;
    public TimeSpan Elapsed => _activeTimer.Elapsed;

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

    public static string BuildGdigrabSegmentArgs(VideoRecordingOptions opt, string outputSegmentPath)
    {
        int w = Math.Max(16, opt.PhysicalWidth & ~1); // Even width required for yuv420p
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

        return string.Create(CultureInfo.InvariantCulture,
            $"-y -hide_banner -loglevel error -f gdigrab -framerate {fps} -draw_mouse {drawMouse} -offset_x {opt.PhysicalLeft} -offset_y {opt.PhysicalTop} -video_size {w}x{h} -i desktop -c:v libx264 -preset {preset} -crf {crf} -pix_fmt yuv420p \"{outputSegmentPath}\"");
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

        string args = BuildGdigrabSegmentArgs(_options, segPath);
        _activeFfmpeg = new Process
        {
            StartInfo = new ProcessStartInfo
            {
                FileName = _ffmpegPath,
                Arguments = args,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardInput = true,
                RedirectStandardError = true,
                RedirectStandardOutput = true
            }
        };
        _activeFfmpeg.Start();
        // Drain stderr asynchronously so ffmpeg never blocks on a full pipe buffer
        _activeFfmpeg.BeginErrorReadLine();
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
        string args = $"-y -hide_banner -loglevel error -f concat -safe 0 -i \"{listPath}\" -c copy \"{merged}\"";
        await RunFfmpegAsync(args);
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
            string args = $"-y -hide_banner -loglevel error -i \"{videoInput}\" -vf \"{filter}\" -loop 0 \"{outputPath}\"";
            await RunFfmpegAsync(args);
            return;
        }

        if (_options.Format == VideoOutputFormat.Webm)
        {
            string vp8Quality = _options.Quality switch
            {
                VideoQuality.Low => "-b:v 1.5M -crf 30",
                VideoQuality.Medium => "-b:v 3M -crf 24",
                VideoQuality.Ultra => "-b:v 10M -crf 14",
                _ => "-b:v 6M -crf 18"
            };
            string args = BuildMuxArgs(videoInput, outputPath, sysWav, micWav,
                videoCodec: $"-c:v libvpx {vp8Quality} -deadline realtime -cpu-used 5",
                audioCodec: $"-c:a libopus -b:a {audioBitrate}k");
            await RunFfmpegAsync(args);
            return;
        }

        // MP4: fast stream copy when no re-encode needed, plus AAC audio muxing
        if (sysWav == null && micWav == null)
        {
            string args = $"-y -hide_banner -loglevel error -i \"{videoInput}\" -c copy -movflags +faststart \"{outputPath}\"";
            await RunFfmpegAsync(args);
        }
        else
        {
            string args = BuildMuxArgs(videoInput, outputPath, sysWav, micWav,
                videoCodec: "-c:v copy",
                audioCodec: $"-c:a aac -b:a {audioBitrate}k -movflags +faststart");
            await RunFfmpegAsync(args);
        }
    }

    private static string BuildMuxArgs(string video, string output, string? sysWav, string? micWav, string videoCodec, string audioCodec)
    {
        if (sysWav != null && micWav != null)
        {
            return $"-y -hide_banner -loglevel error -i \"{video}\" -i \"{sysWav}\" -i \"{micWav}\" -filter_complex \"[1:a][2:a]amix=inputs=2:duration=longest:dropout_transition=2[aout]\" -map 0:v -map \"[aout]\" {videoCodec} {audioCodec} -shortest \"{output}\"";
        }

        string? singleAudio = sysWav ?? micWav;
        if (singleAudio != null)
        {
            return $"-y -hide_banner -loglevel error -i \"{video}\" -i \"{singleAudio}\" -map 0:v -map 1:a {videoCodec} {audioCodec} -shortest \"{output}\"";
        }

        return $"-y -hide_banner -loglevel error -i \"{video}\" {videoCodec} \"{output}\"";
    }

    private async Task RunFfmpegAsync(string args)
    {
        using var proc = new Process
        {
            StartInfo = new ProcessStartInfo
            {
                FileName = _ffmpegPath,
                Arguments = args,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardError = true,
                RedirectStandardOutput = true
            }
        };
        proc.Start();
        string err = await proc.StandardError.ReadToEndAsync();
        await proc.WaitForExitAsync();
        if (proc.ExitCode != 0)
            throw new InvalidOperationException(string.IsNullOrWhiteSpace(err) ? $"FFmpeg exited with code {proc.ExitCode}" : err.Trim());
    }

    private string GenerateUniqueOutputPath()
    {
        string folder = string.IsNullOrWhiteSpace(_options.OutputFolder)
            ? AppSettings.GetDefaultScreenshotsFolder()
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
