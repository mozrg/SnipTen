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
    Display = 1,
    Window = 4
}

public enum KeystrokeOverlayPosition
{
    BottomCenter = 0,
    BottomLeft = 1,
    BottomRight = 2,
    TopCenter = 3,
    TopLeft = 4,
    TopRight = 5,
    Custom = 6
}

public sealed record RecordedKeystrokeEvent(
    double StartSeconds,
    double EndSeconds,
    string Label);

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
    VideoCaptureBackend Backend = VideoCaptureBackend.Auto,
    string? MicrophoneDeviceId = null,
    KeystrokeOverlayPosition KeystrokePosition = KeystrokeOverlayPosition.BottomCenter,
    double KeystrokeCustomX = 0.50,
    double KeystrokeCustomY = 0.88,
    string? FileNameTemplate = null,
    bool OrganizeByYearMonth = false,
    string? ForegroundAppName = null);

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
    private readonly List<RecordedKeystrokeEvent> _keystrokes = [];
    private readonly object _keystrokeLock = new();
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
                    _micAudio = new WasapiAudioRecorder(
                        Path.Combine(_sessionDir, "mic.wav"),
                        loopback: false,
                        deviceId: _options.MicrophoneDeviceId);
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

    /// <summary>
    /// Silently records a pressed key/hotkey timestamped to the active recording timeline.
    /// Nothing is displayed on screen during capture; keystrokes are burned into the final video on export.
    /// </summary>
    public void RecordKeystroke(string label)
    {
        if (_isStopped || _isPaused || string.IsNullOrWhiteSpace(label)) return;

        string clean = label.Trim();
        if (clean.Length > 40) clean = clean[..40];

        double now = Math.Max(0.0, _activeTimer.Elapsed.TotalSeconds);
        const double displayDuration = 1.35;

        lock (_keystrokeLock)
        {
            if (_keystrokes.Count > 0)
            {
                var prev = _keystrokes[^1];
                if (prev.EndSeconds > now)
                {
                    double clampedEnd = Math.Max(prev.StartSeconds + 0.08, now);
                    _keystrokes[^1] = prev with { EndSeconds = clampedEnd };
                }
            }
            _keystrokes.Add(new RecordedKeystrokeEvent(now, now + displayDuration, clean));
        }
    }

    public static string EscapeFfmpegFilterPath(string filePath)
    {
        // FFmpeg filtergraph option value escaping for Windows paths (e.g. C\:/Users/.../keystrokes.ass)
        return filePath
            .Replace("\\", "/", StringComparison.Ordinal)
            .Replace(":", "\\:", StringComparison.Ordinal)
            .Replace("'", "\\'", StringComparison.Ordinal)
            .Replace("[", "\\[", StringComparison.Ordinal)
            .Replace("]", "\\]", StringComparison.Ordinal)
            .Replace(",", "\\,", StringComparison.Ordinal)
            .Replace(";", "\\;", StringComparison.Ordinal);
    }

    public static string BuildKeystrokesAssContent(
        IReadOnlyList<RecordedKeystrokeEvent> events,
        int videoWidth,
        int videoHeight,
        KeystrokeOverlayPosition position,
        double customX = 0.50,
        double customY = 0.88)
    {
        int w = Math.Max(64, videoWidth & ~1);
        int h = Math.Max(64, videoHeight & ~1);
        int minDim = Math.Min(w, h);

        int fontSize = Math.Clamp((int)Math.Round(minDim * 0.036), 16, 42);
        int boxPad = Math.Clamp((int)Math.Round(fontSize * 0.36), 6, 14);
        int marginH = Math.Clamp((int)Math.Round(w * 0.025), 16, 44);
        int marginV = Math.Clamp((int)Math.Round(h * 0.036), 16, 42);

        bool isCustom = position == KeystrokeOverlayPosition.Custom;
        int alignment = position switch
        {
            KeystrokeOverlayPosition.BottomLeft => 1,
            KeystrokeOverlayPosition.BottomRight => 3,
            KeystrokeOverlayPosition.TopLeft => 7,
            KeystrokeOverlayPosition.TopCenter => 8,
            KeystrokeOverlayPosition.TopRight => 9,
            KeystrokeOverlayPosition.Custom => 5,
            _ => 2 // BottomCenter
        };

        int customPxX = Math.Clamp((int)Math.Round(w * Math.Clamp(customX, 0.04, 0.96)), 32, Math.Max(32, w - 32));
        int customPxY = Math.Clamp((int)Math.Round(h * Math.Clamp(customY, 0.04, 0.96)), 24, Math.Max(24, h - 24));
        string overrideTag = isCustom
            ? string.Create(CultureInfo.InvariantCulture, $"{{\\an5\\pos({customPxX},{customPxY})\\fad(75,190)}}")
            : "{\\fad(75,190)}";

        var sb = new StringBuilder(512 + events.Count * 80);
        sb.AppendLine("[Script Info]");
        sb.AppendLine("ScriptType: v4.00+");
        sb.AppendLine("WrapStyle: 2");
        sb.AppendLine("ScaledBorderAndShadow: yes");
        sb.AppendLine(string.Create(CultureInfo.InvariantCulture, $"PlayResX: {w}"));
        sb.AppendLine(string.Create(CultureInfo.InvariantCulture, $"PlayResY: {h}"));
        sb.AppendLine();
        sb.AppendLine("[V4+ Styles]");
        sb.AppendLine("Format: Name, Fontname, Fontsize, PrimaryColour, SecondaryColour, OutlineColour, BackColour, Bold, Italic, Underline, StrikeOut, ScaleX, ScaleY, Spacing, Angle, BorderStyle, Outline, Shadow, Alignment, MarginL, MarginR, MarginV, Encoding");
        // BorderStyle=3 renders an opaque/translucent dark pill box around the keystroke text (&HAABBGGRR)
        sb.AppendLine(string.Create(CultureInfo.InvariantCulture,
            $"Style: KeyBadge,Segoe UI,{fontSize},&H00FFFFFF,&H00FFFFFF,&H24201816,&H60000000,-1,0,0,0,100,100,0.4,0,3,{boxPad},0,{alignment},{marginH},{marginH},{marginV},1"));
        sb.AppendLine();
        sb.AppendLine("[Events]");
        sb.AppendLine("Format: Layer, Start, End, Style, Name, MarginL, MarginR, MarginV, Effect, Text");

        foreach (var ev in events)
        {
            if (string.IsNullOrWhiteSpace(ev.Label) || ev.EndSeconds <= ev.StartSeconds) continue;
            string startTs = FormatAssTimestamp(ev.StartSeconds);
            string endTs = FormatAssTimestamp(ev.EndSeconds);
            string escaped = EscapeAssText(ev.Label);
            sb.AppendLine($"Dialogue: 0,{startTs},{endTs},KeyBadge,,0,0,0,,{overrideTag}\\h{escaped}\\h");
        }

        return sb.ToString();
    }

    private static string FormatAssTimestamp(double seconds)
    {
        double clamped = Math.Max(0.0, seconds);
        int totalCentis = (int)Math.Round(clamped * 100.0);
        int cs = totalCentis % 100;
        int totalSec = totalCentis / 100;
        int s = totalSec % 60;
        int m = (totalSec / 60) % 60;
        int h = totalSec / 3600;
        return string.Create(CultureInfo.InvariantCulture, $"{h}:{m:D2}:{s:D2}.{cs:D2}");
    }

    private static string EscapeAssText(string text)
    {
        return text
            .Replace("\r", "", StringComparison.Ordinal)
            .Replace("\n", " ", StringComparison.Ordinal)
            .Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("{", "\\{", StringComparison.Ordinal)
            .Replace("}", "\\}", StringComparison.Ordinal);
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
        var (w, h, _, _, crf, preset) = ComputeEncodingParams(_options);

        string? assFilter = null;
        List<RecordedKeystrokeEvent> keySnapshot;
        lock (_keystrokeLock)
        {
            keySnapshot = [.. _keystrokes];
        }

        if (keySnapshot.Count > 0)
        {
            string assPath = Path.Combine(_sessionDir, "keystrokes.ass");
            string assText = BuildKeystrokesAssContent(
                keySnapshot, w, h, _options.KeystrokePosition,
                _options.KeystrokeCustomX, _options.KeystrokeCustomY);
            await File.WriteAllTextAsync(assPath, assText, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
            assFilter = $"ass='{EscapeFfmpegFilterPath(assPath)}'";
        }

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
            string prefixFilter = assFilter != null ? $"{assFilter}," : "";
            string filter = $"{prefixFilter}fps={gifFps},scale='min({maxWidth},iw)':-1:flags=lanczos,split[s0][s1];[s0]palettegen=max_colors=256:stats_mode=diff[p];[s1][p]paletteuse=dither=bayer:bayer_scale=3";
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
            await RunFfmpegArgsAsync(BuildMuxArgList(videoInput, outputPath, sysWav, micWav, vp8Args, audioArgs, assFilter));
            return;
        }

        // MP4: burn keystrokes via libass re-encode if recorded, otherwise ultra-fast lossless stream copy!
        string[] mp4VideoArgs = assFilter != null
            ? ["-c:v", "libx264", "-preset", preset, "-crf", crf.ToString(CultureInfo.InvariantCulture), "-pix_fmt", "yuv420p"]
            : ["-c:v", "copy"];

        if (sysWav == null && micWav == null)
        {
            var args = new List<string> { "-y", "-hide_banner", "-loglevel", "error", "-i", videoInput };
            if (assFilter != null)
                args.AddRange(["-vf", assFilter]);
            args.AddRange(mp4VideoArgs);
            args.AddRange(["-movflags", "+faststart", outputPath]);
            await RunFfmpegArgsAsync(args);
        }
        else
        {
            await RunFfmpegArgsAsync(BuildMuxArgList(
                videoInput, outputPath, sysWav, micWav,
                mp4VideoArgs,
                ["-c:a", "aac", "-b:a", $"{audioBitrate}k", "-movflags", "+faststart"],
                assFilter));
        }
    }

    private static List<string> BuildMuxArgList(
        string video,
        string output,
        string? sysWav,
        string? micWav,
        string[] videoCodecArgs,
        string[] audioCodecArgs,
        string? videoFilter = null)
    {
        var args = new List<string> { "-y", "-hide_banner", "-loglevel", "error", "-i", video };
        if (sysWav != null && micWav != null)
        {
            args.AddRange(["-i", sysWav, "-i", micWav]);
            if (!string.IsNullOrEmpty(videoFilter))
            {
                args.AddRange([
                    "-filter_complex", $"[0:v]{videoFilter}[vout];[1:a][2:a]amix=inputs=2:duration=longest:dropout_transition=2[aout]",
                    "-map", "[vout]", "-map", "[aout]"]);
            }
            else
            {
                args.AddRange([
                    "-filter_complex", "[1:a][2:a]amix=inputs=2:duration=longest:dropout_transition=2[aout]",
                    "-map", "0:v", "-map", "[aout]"]);
            }
            args.AddRange(videoCodecArgs);
            args.AddRange(audioCodecArgs);
            args.AddRange(["-shortest", output]);
            return args;
        }

        string? singleAudio = sysWav ?? micWav;
        if (singleAudio != null)
        {
            args.AddRange(["-i", singleAudio, "-map", "0:v", "-map", "1:a"]);
            if (!string.IsNullOrEmpty(videoFilter))
                args.AddRange(["-vf", videoFilter]);
            args.AddRange(videoCodecArgs);
            args.AddRange(audioCodecArgs);
            args.AddRange(["-shortest", output]);
            return args;
        }

        if (!string.IsNullOrEmpty(videoFilter))
            args.AddRange(["-vf", videoFilter]);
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
        DateTime now = DateTime.Now;
        string baseFolder = string.IsNullOrWhiteSpace(_options.OutputFolder)
            ? AppSettings.GetDefaultVideosFolder()
            : _options.OutputFolder;
        string folder = FileOrganizationService.ResolveTargetDirectory(baseFolder, _options.OrganizeByYearMonth, now);
        string ext = GetExtension(_options.Format);
        string baseName = FileOrganizationService.FormatFileName(
            _options.FileNameTemplate,
            _options.FilePrefix,
            now,
            _options.ForegroundAppName,
            "Video",
            _options.PhysicalWidth,
            _options.PhysicalHeight);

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
