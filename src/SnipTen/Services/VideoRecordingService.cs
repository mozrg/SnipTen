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
    Ultra = 3,
    Original = 4, // Screen-accurate / visually indistinguishable from live display
    Custom = 5    // User fine-tuned rate control, QP, bitrate, chroma, color range & keyframe interval
}

public enum VideoEncoderPreset
{
    Ultrafast = 0,
    Veryfast = 1,
    Fast = 2,
    Quality = 3
}

public enum VideoRateControlMode
{
    QualityVbr = 0, // Constant quality (QP / CRF) with optional peak cap (or uncapped ConstQP when 0)
    Vbr = 1,        // Variable bitrate (target Mbps, 1.5x peak)
    Cbr = 2         // Constant bitrate (steady Mbps)
}

public enum VideoChromaFormat
{
    Yuv420 = 0, // Standard 4:2:0 (universal compatibility across Windows Media Player, browsers, messengers)
    Yuv444 = 1  // Full 4:4:4 (zero chroma subsampling — pixel-exact colored text & UI; VLC/mpv/NLE)
}

public enum VideoColorRange
{
    Limited = 0, // BT.709 Limited 16-235 (standard video)
    Full = 1     // BT.709 Full 0-255 (exact monitor luminance levels & dark gradients)
}

public sealed record ResolvedVideoQualityProfile(
    VideoRateControlMode RateControl,
    int Qp,
    int CpuCrf,
    uint TargetBitrateBps,
    uint MaxBitrateBps,
    uint MfQuality,
    VideoChromaFormat Chroma,
    VideoColorRange ColorRange,
    int KeyframeIntervalSeconds,
    bool IsLossless,
    bool IsHighFidelity,
    bool UseHierarchicalConstQp = false);

public enum VideoCaptureBackend
{
    Auto = 0,
    DdaGrab = 1,
    GdiGrab = 2
}

public enum VideoHardwareEncoder
{
    Auto = 0,
    Cpu = 1,
    Nvenc = 2,
    Amf = 3,
    Qsv = 4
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
    string? ForegroundAppName = null,
    VideoHardwareEncoder HardwareEncoder = VideoHardwareEncoder.Auto,
    int SystemAudioVolumePercent = 100,
    int MicrophoneVolumePercent = 100,
    VideoRateControlMode RateControlMode = VideoRateControlMode.QualityVbr,
    int CustomQp = 12,
    int CustomBitrateMbps = 0,
    VideoChromaFormat ChromaFormat = VideoChromaFormat.Yuv420,
    VideoColorRange ColorRange = VideoColorRange.Full,
    int KeyframeIntervalSeconds = 2);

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

    private static readonly Dictionary<string, VideoHardwareEncoder> _detectedEncoderCache = new(StringComparer.OrdinalIgnoreCase);
    private static readonly object _encoderCacheLock = new();

    private Process? _activeFfmpeg;
    private NativeDxgiVideoRecorder? _nativeRecorder;
    private IsolatedNativeRecorderClient? _isolatedRecorder;
    private WasapiAudioRecorder? _systemAudio;
    private WasapiAudioRecorder? _micAudio;
    private bool _isPaused;
    private bool _isStopped;
    private bool _disposed;
    private bool _forceGdiFallback;
    private bool _forceCpuEncoder;
    private VideoHardwareEncoder? _resolvedEncoder;

    public bool IsRecording => !_isStopped && !_isPaused && (_isolatedRecorder != null || _nativeRecorder != null || _activeFfmpeg != null);
    public bool IsPaused => _isPaused;
    public TimeSpan Elapsed => _isolatedRecorder != null ? _isolatedRecorder.Elapsed : (_nativeRecorder != null ? _nativeRecorder.Elapsed : _activeTimer.Elapsed);
    public VideoRecordingOptions Options => _options;
    public bool IsUsingNativeHardwareRecorder => _isolatedRecorder != null || _nativeRecorder != null;
    public bool IsUsingDirectNvEnc => _isolatedRecorder?.IsUsingDirectNvEnc == true || _nativeRecorder?.IsUsingDirectNvEnc == true;
    public bool RequiresReencodeOnStop
    {
        get
        {
            // Native DXGI + D3D11 VideoProcessor composites keystrokes LIVE on GPU — zero post-reencode!
            if (_isolatedRecorder != null || _nativeRecorder != null) return false;
            if (_options.Format != VideoOutputFormat.Mp4) return true;
            lock (_keystrokeLock) return _keystrokes.Count > 0;
        }
    }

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

    public static ResolvedVideoQualityProfile ResolveQualityProfile(VideoRecordingOptions opt) =>
        ResolveQualityProfile(
            Math.Max(16, opt.PhysicalWidth & ~1),
            Math.Max(16, opt.PhysicalHeight & ~1),
            Math.Clamp(opt.Fps, 10, 120),
            opt.Quality,
            opt.RateControlMode,
            opt.CustomQp,
            opt.CustomBitrateMbps,
            opt.ChromaFormat,
            opt.ColorRange,
            opt.KeyframeIntervalSeconds);

    public static ResolvedVideoQualityProfile ResolveQualityProfile(
        int width,
        int height,
        int fps,
        VideoQuality quality,
        VideoRateControlMode rateControlMode = VideoRateControlMode.QualityVbr,
        int customQp = 12,
        int customBitrateMbps = 0,
        VideoChromaFormat chromaFormat = VideoChromaFormat.Yuv420,
        VideoColorRange colorRange = VideoColorRange.Full,
        int keyframeIntervalSeconds = 2)
    {
        double pixelsPerSec = Math.Max(640.0 * 360.0 * 15.0, (double)Math.Max(16, width) * Math.Max(16, height) * Math.Clamp(fps, 10, 120));
        double refPixelsPerSec = 1920.0 * 1080.0 * 60.0;
        double scale = Math.Pow(pixelsPerSec / refPixelsPerSec, 0.80);

        switch (quality)
        {
            case VideoQuality.Low:
                return new ResolvedVideoQualityProfile(
                    VideoRateControlMode.QualityVbr,
                    Qp: 36,
                    CpuCrf: 28,
                    TargetBitrateBps: (uint)Math.Clamp((long)Math.Round(2_200_000 * scale), 800_000, 30_000_000),
                    MaxBitrateBps: (uint)Math.Clamp((long)Math.Round(2_400_000 * scale), 1_000_000, 38_000_000),
                    MfQuality: 48,
                    Chroma: VideoChromaFormat.Yuv420,
                    ColorRange: VideoColorRange.Full,
                    KeyframeIntervalSeconds: 5,
                    IsLossless: false,
                    IsHighFidelity: false);

            case VideoQuality.Medium:
                return new ResolvedVideoQualityProfile(
                    VideoRateControlMode.QualityVbr,
                    Qp: 33,
                    CpuCrf: 23,
                    TargetBitrateBps: (uint)Math.Clamp((long)Math.Round(3_600_000 * scale), 800_000, 45_000_000),
                    MaxBitrateBps: (uint)Math.Clamp((long)Math.Round(3_800_000 * scale), 1_000_000, 50_000_000),
                    MfQuality: 55,
                    Chroma: VideoChromaFormat.Yuv420,
                    ColorRange: VideoColorRange.Full,
                    KeyframeIntervalSeconds: 5,
                    IsLossless: false,
                    IsHighFidelity: false);

            case VideoQuality.Ultra:
                return new ResolvedVideoQualityProfile(
                    VideoRateControlMode.QualityVbr,
                    Qp: 24,
                    CpuCrf: 15,
                    TargetBitrateBps: (uint)Math.Clamp((long)Math.Round(10_000_000 * scale), 2_000_000, 60_000_000),
                    MaxBitrateBps: (uint)Math.Clamp((long)Math.Round(14_000_000 * scale), 3_000_000, 90_000_000),
                    MfQuality: 84,
                    Chroma: VideoChromaFormat.Yuv420,
                    ColorRange: VideoColorRange.Full,
                    KeyframeIntervalSeconds: 5,
                    IsLossless: false,
                    IsHighFidelity: false);

            case VideoQuality.Original:
                return new ResolvedVideoQualityProfile(
                    VideoRateControlMode.QualityVbr,
                    Qp: 17,
                    CpuCrf: 15,
                    TargetBitrateBps: (uint)Math.Clamp((long)Math.Round(20_000_000 * scale), 4_000_000, 100_000_000),
                    MaxBitrateBps: (uint)Math.Clamp((long)Math.Round(45_000_000 * scale), 8_000_000, 180_000_000),
                    MfQuality: 96,
                    Chroma: chromaFormat,
                    ColorRange: colorRange,
                    KeyframeIntervalSeconds: 5,
                    IsLossless: false,
                    IsHighFidelity: true,
                    UseHierarchicalConstQp: true);

            case VideoQuality.Custom:
            {
                int qp = Math.Clamp(customQp, 0, 40);
                int keySec = keyframeIntervalSeconds is 1 or 2 or 3 or 5 ? keyframeIntervalSeconds : 2;
                bool isLossless = rateControlMode == VideoRateControlMode.QualityVbr && qp == 0;
                int clampedMbps = rateControlMode == VideoRateControlMode.QualityVbr
                    ? (customBitrateMbps <= 0 ? 0 : Math.Clamp(customBitrateMbps, 2, 150))
                    : Math.Clamp(customBitrateMbps <= 0 ? 25 : customBitrateMbps, 2, 150);

                uint targetBps;
                uint maxBps;
                if (rateControlMode == VideoRateControlMode.Cbr)
                {
                    targetBps = (uint)((ulong)clampedMbps * 1_000_000UL);
                    maxBps = targetBps;
                }
                else if (rateControlMode == VideoRateControlMode.Vbr)
                {
                    targetBps = (uint)((ulong)clampedMbps * 1_000_000UL);
                    maxBps = (uint)Math.Min(220_000_000UL, (ulong)targetBps * 3UL / 2UL);
                }
                else
                {
                    if (isLossless)
                    {
                        targetBps = (uint)Math.Clamp((long)Math.Round(80_000_000 * scale), 15_000_000, 200_000_000);
                        maxBps = 0; // Uncapped mathematically lossless ConstQP=0
                    }
                    else if (clampedMbps > 0)
                    {
                        maxBps = (uint)((ulong)clampedMbps * 1_000_000UL);
                        targetBps = (uint)Math.Clamp((long)Math.Round(maxBps * 0.65), 1_000_000, 150_000_000);
                    }
                    else
                    {
                        double baseRef = qp <= 12 ? 36_000_000 : qp <= 20 ? 14_000_000 : qp <= 28 ? 6_000_000 : 3_000_000;
                        targetBps = (uint)Math.Clamp((long)Math.Round(baseRef * scale), 1_000_000, 140_000_000);
                        maxBps = 0; // Uncapped ConstQP / Quality-VBR
                    }
                }

                uint mfQuality = isLossless
                    ? 100u
                    : rateControlMode == VideoRateControlMode.QualityVbr
                        ? (uint)Math.Clamp((int)Math.Round(100.0 - qp * 1.80), 25, 100)
                        : (uint)Math.Clamp((int)Math.Round(55.0 + clampedMbps * 0.75), 55, 98);

                bool highFid = isLossless
                    || (rateControlMode == VideoRateControlMode.QualityVbr && qp <= 16)
                    || (rateControlMode != VideoRateControlMode.QualityVbr && clampedMbps >= 30);

                return new ResolvedVideoQualityProfile(
                    rateControlMode,
                    Qp: qp,
                    CpuCrf: qp,
                    TargetBitrateBps: targetBps,
                    MaxBitrateBps: maxBps,
                    MfQuality: mfQuality,
                    Chroma: chromaFormat,
                    ColorRange: colorRange,
                    KeyframeIntervalSeconds: keySec,
                    IsLossless: isLossless,
                    IsHighFidelity: highFid,
                    UseHierarchicalConstQp: rateControlMode == VideoRateControlMode.QualityVbr && !isLossless && maxBps == 0);
            }

            default: // High
                return new ResolvedVideoQualityProfile(
                    VideoRateControlMode.QualityVbr,
                    Qp: 30,
                    CpuCrf: 18,
                    TargetBitrateBps: (uint)Math.Clamp((long)Math.Round(5_400_000 * scale), 800_000, 45_000_000),
                    MaxBitrateBps: (uint)Math.Clamp((long)Math.Round(5_800_000 * scale), 1_000_000, 60_000_000),
                    MfQuality: 61,
                    Chroma: VideoChromaFormat.Yuv420,
                    ColorRange: VideoColorRange.Full,
                    KeyframeIntervalSeconds: 5,
                    IsLossless: false,
                    IsHighFidelity: false);
        }
    }

    private static (int W, int H, int Fps, int DrawMouse, int Crf, string Preset, ResolvedVideoQualityProfile Profile) ComputeEncodingParams(VideoRecordingOptions opt)
    {
        int w = Math.Max(16, opt.PhysicalWidth & ~1);
        int h = Math.Max(16, opt.PhysicalHeight & ~1);
        int fps = opt.Format == VideoOutputFormat.Gif ? Math.Clamp(opt.Fps, 10, 20) : Math.Clamp(opt.Fps, 10, 120);
        int drawMouse = opt.DrawMouseCursor ? 1 : 0;
        var profile = ResolveQualityProfile(opt);
        string preset = opt.Preset switch
        {
            VideoEncoderPreset.Ultrafast => "ultrafast",
            VideoEncoderPreset.Fast => "fast",
            VideoEncoderPreset.Quality => "medium",
            _ => "veryfast"
        };
        return (w, h, fps, drawMouse, profile.CpuCrf, preset, profile);
    }

    public static bool SupportsZeroCopyD3d11(VideoHardwareEncoder encoder) =>
        encoder is VideoHardwareEncoder.Nvenc or VideoHardwareEncoder.Amf;

    public static string[] BuildVideoCodecArgs(
        VideoHardwareEncoder encoder,
        int crf,
        string cpuPreset,
        bool directD3d11Input = false,
        bool liveRecording = false,
        int fps = 30)
    {
        var compatProfile = new ResolvedVideoQualityProfile(
            VideoRateControlMode.QualityVbr,
            Qp: crf,
            CpuCrf: crf,
            TargetBitrateBps: 5_800_000,
            MaxBitrateBps: 0,
            MfQuality: 65,
            Chroma: VideoChromaFormat.Yuv420,
            ColorRange: VideoColorRange.Limited,
            KeyframeIntervalSeconds: 4,
            IsLossless: crf == 0,
            IsHighFidelity: crf <= 12);
        return BuildVideoCodecArgs(encoder, compatProfile, cpuPreset, directD3d11Input, liveRecording, fps);
    }

    public static string[] BuildVideoCodecArgs(
        VideoHardwareEncoder encoder,
        ResolvedVideoQualityProfile profile,
        string cpuPreset,
        bool directD3d11Input = false,
        bool liveRecording = false,
        int fps = 30)
    {
        int clampedFps = Math.Clamp(fps, 10, 120);
        int gop = clampedFps * Math.Clamp(profile.KeyframeIntervalSeconds, 1, 5);
        string gopStr = gop.ToString(CultureInfo.InvariantCulture);
        bool is444 = profile.Chroma == VideoChromaFormat.Yuv444;
        string pixFmt = is444 ? "yuv444p" : "yuv420p";
        string colorRangeStr = profile.ColorRange == VideoColorRange.Full ? "pc" : "tv";
        int targetKbps = (int)Math.Clamp(profile.TargetBitrateBps / 1000u, 500u, 220_000u);
        int maxKbps = profile.MaxBitrateBps > 0 ? (int)Math.Clamp(profile.MaxBitrateBps / 1000u, 500u, 220_000u) : 0;

        switch (encoder)
        {
            case VideoHardwareEncoder.Nvenc:
            {
                string nvPreset = cpuPreset switch
                {
                    "ultrafast" => "p3",
                    "fast" => profile.IsHighFidelity && clampedFps <= 60 ? "p7" : "p6",
                    "medium" => "p7",
                    _ => profile.IsHighFidelity && clampedFps <= 60 ? "p7" : "p6"
                };

                var args = new List<string>
                {
                    "-c:v", "h264_nvenc",
                    "-preset", nvPreset
                };

                if (profile.IsLossless)
                {
                    args.AddRange([
                        "-profile:v", "high444p",
                        "-tune", "lossless",
                        "-rc", "constqp",
                        "-qp", "0",
                        "-g", gopStr
                    ]);
                }
                else if (profile.RateControl == VideoRateControlMode.Cbr)
                {
                    string k = $"{targetKbps}k";
                    args.AddRange([
                        "-profile:v", is444 ? "high444p" : "high",
                        "-tune", "hq",
                        "-multipass", "qres",
                        "-rc", "cbr",
                        "-b:v", k,
                        "-maxrate", k,
                        "-bufsize", k,
                        "-bf", "3",
                        "-b_ref_mode", "middle",
                        "-g", gopStr
                    ]);
                }
                else if (profile.RateControl == VideoRateControlMode.Vbr)
                {
                    string k = $"{targetKbps}k";
                    string mk = $"{Math.Max(targetKbps, maxKbps)}k";
                    string bk = $"{Math.Max(targetKbps, maxKbps) * 2}k";
                    args.AddRange([
                        "-profile:v", is444 ? "high444p" : "high",
                        "-tune", "hq",
                        "-multipass", "qres",
                        "-rc", "vbr",
                        "-b:v", k,
                        "-maxrate", mk,
                        "-bufsize", bk,
                        "-bf", "3",
                        "-b_ref_mode", "middle",
                        "-g", gopStr
                    ]);
                }
                else if (profile.UseHierarchicalConstQp || (profile.IsHighFidelity && maxKbps == 0))
                {
                    int qpI = Math.Clamp(profile.Qp - 2, 1, 51);
                    int qpP = Math.Clamp(profile.Qp, 1, 51);
                    int qpB = Math.Clamp(profile.Qp + 4, 1, 51);
                    args.AddRange([
                        "-profile:v", is444 ? "high444p" : "high",
                        "-tune", "hq",
                        "-rc", "constqp",
                        "-init_qpI", qpI.ToString(CultureInfo.InvariantCulture),
                        "-init_qpP", qpP.ToString(CultureInfo.InvariantCulture),
                        "-init_qpB", qpB.ToString(CultureInfo.InvariantCulture),
                        "-bf", "3",
                        "-b_ref_mode", "middle",
                        "-g", gopStr
                    ]);
                }
                else if (profile.IsHighFidelity)
                {
                    args.AddRange([
                        "-profile:v", is444 ? "high444p" : "high",
                        "-tune", "hq",
                        "-multipass", "qres",
                        "-rc", "vbr",
                        "-cq", profile.Qp.ToString(CultureInfo.InvariantCulture),
                        "-b:v", "0",
                        "-maxrate", $"{maxKbps}k",
                        "-bufsize", $"{maxKbps * 2}k",
                        "-bf", "3",
                        "-b_ref_mode", "middle",
                        "-g", gopStr
                    ]);
                }
                else if (liveRecording)
                {
                    int nvCq = Math.Clamp(profile.CpuCrf + 5, 19, 34);
                    string cqStr = nvCq.ToString(CultureInfo.InvariantCulture);
                    args.AddRange([
                        "-profile:v", "high",
                        "-tune", "hq",
                        "-multipass", "qres",
                        "-surfaces", "8",
                        "-rc", "vbr",
                        "-cq", cqStr,
                        "-b:v", "0",
                        "-bf", "3",
                        "-b_ref_mode", "middle",
                        "-g", gopStr
                    ]);
                }
                else
                {
                    string cqStr = profile.CpuCrf.ToString(CultureInfo.InvariantCulture);
                    args.AddRange(["-profile:v", "high", "-multipass", "qres", "-rc", "vbr", "-cq", cqStr, "-b:v", "0", "-bf", "3", "-b_ref_mode", "middle"]);
                }

                if (directD3d11Input && !is444 && !profile.IsLossless)
                {
                    args.AddRange(["-rgb_mode", "yuv420"]);
                }
                else
                {
                    args.AddRange(["-pix_fmt", pixFmt]);
                }
                args.AddRange(["-colorspace", "bt709", "-color_primaries", "bt709", "-color_trc", "bt709", "-color_range", colorRangeStr]);
                return [.. args];
            }

            case VideoHardwareEncoder.Amf:
            {
                var args = new List<string>
                {
                    "-c:v", "h264_amf",
                    "-quality", cpuPreset == "ultrafast" ? "speed" : cpuPreset is "fast" or "medium" ? "quality" : "balanced"
                };
                if (profile.RateControl == VideoRateControlMode.Cbr)
                {
                    string k = $"{targetKbps}k";
                    args.AddRange(["-rc", "cbr", "-b:v", k, "-maxrate", k, "-bufsize", k]);
                }
                else if (profile.RateControl == VideoRateControlMode.Vbr)
                {
                    string k = $"{targetKbps}k";
                    string mk = $"{Math.Max(targetKbps, maxKbps)}k";
                    args.AddRange(["-rc", "vbr_peak", "-b:v", k, "-maxrate", mk]);
                }
                else
                {
                    string qpStr = Math.Clamp(profile.CpuCrf, 0, 40).ToString(CultureInfo.InvariantCulture);
                    args.AddRange(["-rc", "cqp", "-qp_i", qpStr, "-qp_p", qpStr]);
                }
                if (liveRecording)
                    args.AddRange(["-usage", profile.IsHighFidelity ? "transcoding" : "ultralowlatency", "-bf", "0", "-g", gopStr]);
                if (!directD3d11Input)
                    args.AddRange(["-pix_fmt", "yuv420p"]);
                args.AddRange(["-colorspace", "bt709", "-color_primaries", "bt709", "-color_trc", "bt709", "-color_range", colorRangeStr]);
                return [.. args];
            }

            case VideoHardwareEncoder.Qsv:
            {
                var args = new List<string>
                {
                    "-c:v", "h264_qsv",
                    "-preset", cpuPreset == "ultrafast" ? "veryfast" : cpuPreset == "medium" ? "slow" : cpuPreset == "fast" ? "medium" : "faster"
                };
                if (profile.RateControl == VideoRateControlMode.Cbr)
                {
                    string k = $"{targetKbps}k";
                    args.AddRange(["-b:v", k, "-maxrate", k, "-bufsize", k]);
                }
                else if (profile.RateControl == VideoRateControlMode.Vbr)
                {
                    string k = $"{targetKbps}k";
                    string mk = $"{Math.Max(targetKbps, maxKbps)}k";
                    args.AddRange(["-b:v", k, "-maxrate", mk]);
                }
                else
                {
                    args.AddRange(["-global_quality", Math.Clamp(profile.CpuCrf, 1, 40).ToString(CultureInfo.InvariantCulture)]);
                }
                if (liveRecording)
                    args.AddRange(["-bf", "0", "-g", gopStr]);
                args.AddRange(["-pix_fmt", "yuv420p"]);
                args.AddRange(["-colorspace", "bt709", "-color_primaries", "bt709", "-color_trc", "bt709", "-color_range", colorRangeStr]);
                return [.. args];
            }

            default:
            {
                var args = new List<string>
                {
                    "-c:v", "libx264",
                    "-preset", cpuPreset
                };
                if (profile.IsLossless)
                {
                    args.AddRange(["-crf", "0"]);
                }
                else if (profile.RateControl == VideoRateControlMode.Cbr)
                {
                    string k = $"{targetKbps}k";
                    args.AddRange(["-b:v", k, "-minrate", k, "-maxrate", k, "-bufsize", k]);
                }
                else if (profile.RateControl == VideoRateControlMode.Vbr)
                {
                    string k = $"{targetKbps}k";
                    string mk = $"{Math.Max(targetKbps, maxKbps)}k";
                    args.AddRange(["-b:v", k, "-maxrate", mk, "-bufsize", $"{Math.Max(targetKbps, maxKbps) * 2}k"]);
                }
                else
                {
                    args.AddRange(["-crf", profile.CpuCrf.ToString(CultureInfo.InvariantCulture)]);
                    if (maxKbps > 0 && profile.IsHighFidelity)
                        args.AddRange(["-maxrate", $"{maxKbps}k", "-bufsize", $"{maxKbps * 2}k"]);
                }

                if (!profile.IsLossless)
                    args.AddRange(["-x264-params", "chroma-qp-offset=-4:aq-mode=2"]);

                if (liveRecording)
                {
                    args.AddRange(["-g", gopStr]);
                }
                args.AddRange(["-pix_fmt", pixFmt]);
                args.AddRange(["-colorspace", "bt709", "-color_primaries", "bt709", "-color_trc", "bt709", "-color_range", colorRangeStr]);
                return [.. args];
            }
        }
    }

    public static VideoHardwareEncoder ResolveHardwareEncoder(string? ffmpegPath, VideoHardwareEncoder requested)
    {
        if (requested == VideoHardwareEncoder.Cpu)
            return VideoHardwareEncoder.Cpu;
        if (requested != VideoHardwareEncoder.Auto)
            return requested;
        if (string.IsNullOrWhiteSpace(ffmpegPath) || !File.Exists(ffmpegPath))
            return VideoHardwareEncoder.Cpu;
        return DetectBestHardwareEncoder(ffmpegPath);
    }

    /// <summary>
    /// Probes the local GPU &amp; FFmpeg binary once and caches the best working H.264 hardware encoder
    /// (NVIDIA NVENC → AMD AMF → Intel QuickSync → CPU libx264).
    /// </summary>
    public static VideoHardwareEncoder DetectBestHardwareEncoder(string ffmpegPath)
    {
        if (string.IsNullOrWhiteSpace(ffmpegPath) || !File.Exists(ffmpegPath))
            return VideoHardwareEncoder.Cpu;

        lock (_encoderCacheLock)
        {
            if (_detectedEncoderCache.TryGetValue(ffmpegPath, out var cached))
                return cached;
        }

        var detected = ProbeHardwareEncoderCore(ffmpegPath);
        lock (_encoderCacheLock)
        {
            _detectedEncoderCache[ffmpegPath] = detected;
        }
        return detected;
    }

    private static VideoHardwareEncoder ProbeHardwareEncoderCore(string ffmpegPath)
    {
        string encodersList = "";
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = ffmpegPath,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            psi.ArgumentList.Add("-hide_banner");
            psi.ArgumentList.Add("-encoders");
            using var proc = Process.Start(psi);
            if (proc != null)
            {
                encodersList = proc.StandardOutput.ReadToEnd();
                proc.WaitForExit(2500);
            }
        }
        catch
        {
            return VideoHardwareEncoder.Cpu;
        }

        (VideoHardwareEncoder Kind, string CodecName)[] candidates =
        [
            (VideoHardwareEncoder.Nvenc, "h264_nvenc"),
            (VideoHardwareEncoder.Amf, "h264_amf"),
            (VideoHardwareEncoder.Qsv, "h264_qsv")
        ];

        foreach (var (kind, codec) in candidates)
        {
            if (!encodersList.Contains(codec, StringComparison.OrdinalIgnoreCase))
                continue;
            if (TestHardwareEncoderWorks(ffmpegPath, codec))
                return kind;
        }

        return VideoHardwareEncoder.Cpu;
    }

    private static bool TestHardwareEncoderWorks(string ffmpegPath, string codecName)
    {
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = ffmpegPath,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            string[] args =
            [
                "-hide_banner", "-loglevel", "error",
                "-f", "lavfi", "-i", "color=c=black:s=256x256:r=30",
                "-frames:v", "1",
                "-pix_fmt", "yuv420p",
                "-c:v", codecName,
                "-f", "null", "-"
            ];
            foreach (string a in args) psi.ArgumentList.Add(a);

            using var proc = Process.Start(psi);
            if (proc == null) return false;
            if (!proc.WaitForExit(3500))
            {
                try { proc.Kill(); } catch { }
                return false;
            }
            return proc.ExitCode == 0;
        }
        catch
        {
            return false;
        }
    }

    public static List<string> BuildGdigrabSegmentArgList(
        VideoRecordingOptions opt,
        string outputSegmentPath,
        VideoHardwareEncoder resolvedEncoder = VideoHardwareEncoder.Cpu)
    {
        var (w, h, fps, drawMouse, _, preset, profile) = ComputeEncodingParams(opt);
        string rangeStr = profile.ColorRange == VideoColorRange.Full ? "full" : "tv";
        var args = new List<string>
        {
            "-y", "-hide_banner", "-loglevel", "error",
            "-f", "gdigrab",
            "-framerate", fps.ToString(CultureInfo.InvariantCulture),
            "-draw_mouse", drawMouse.ToString(CultureInfo.InvariantCulture),
            "-offset_x", opt.PhysicalLeft.ToString(CultureInfo.InvariantCulture),
            "-offset_y", opt.PhysicalTop.ToString(CultureInfo.InvariantCulture),
            "-video_size", $"{w}x{h}",
            "-i", "desktop",
            // Exact floating-point zimg BT.709 RGB->YUV conversion (60.58 dB / 0.01 MAE vs swscale's 46 dB / 1.33 MAE!)
            // + canonical BT.709 VUI frame metadata (eliminates unknown/sRGB transfer mismatch across players!)
            "-vf", $"zscale=matrix=709:range={rangeStr},setparams=colorspace=bt709:color_primaries=bt709:color_trc=bt709:range={rangeStr}"
        };
        args.AddRange(BuildVideoCodecArgs(resolvedEncoder, profile, preset, directD3d11Input: false, liveRecording: true, fps: fps));
        args.Add(outputSegmentPath);
        return args;
    }

    public static List<string> BuildDdagrabSegmentArgList(
        VideoRecordingOptions opt,
        int outputIdx,
        int localOffsetX,
        int localOffsetY,
        string outputSegmentPath,
        VideoHardwareEncoder resolvedEncoder = VideoHardwareEncoder.Cpu,
        bool allowZeroCopy = true,
        int? overrideWidth = null,
        int? overrideHeight = null)
    {
        var (defW, defH, fps, drawMouse, _, preset, profile) = ComputeEncodingParams(opt);
        int w = Math.Max(16, (overrideWidth ?? defW) & ~1);
        int h = Math.Max(16, (overrideHeight ?? defH) & ~1);
        bool is444 = profile.Chroma == VideoChromaFormat.Yuv444;
        // Disable NVENC/AMF raw-RGB zero-copy for Full color range: FFmpeg h264_nvenc -rgb_mode hardcodes BT.601 Limited
        // internally (shifting Red/Green by 34-55/255 and clipping darks/brights!). zscale guarantees zero color loss!
        bool zeroCopy = allowZeroCopy && !is444 && !profile.IsLossless && profile.ColorRange != VideoColorRange.Full && SupportsZeroCopyD3d11(resolvedEncoder);
        string outPixFmt = is444 && resolvedEncoder is VideoHardwareEncoder.Cpu or VideoHardwareEncoder.Nvenc ? "yuv444p" : "yuv420p";
        string rangeStr = profile.ColorRange == VideoColorRange.Full ? "full" : "tv";

        // Exact floating-point zimg BT.709 RGB->YUV conversion + canonical BT.709 VUI frame metadata (zero color shift, 0.01 MAE!)
        string colorConvert = $"hwdownload,format=bgra,zscale=matrix=709:range={rangeStr},setparams=colorspace=bt709:color_primaries=bt709:color_trc=bt709:range={rangeStr},format={outPixFmt}";

        string filter = zeroCopy
            ? string.Create(CultureInfo.InvariantCulture,
                $"ddagrab=output_idx={outputIdx}:framerate={fps}:draw_mouse={drawMouse}:offset_x={localOffsetX}:offset_y={localOffsetY}:video_size={w}x{h}:output_fmt=bgra:allow_fallback=1")
            : string.Create(CultureInfo.InvariantCulture,
                $"ddagrab=output_idx={outputIdx}:framerate={fps}:draw_mouse={drawMouse}:offset_x={localOffsetX}:offset_y={localOffsetY}:video_size={w}x{h}:output_fmt=bgra:allow_fallback=1,{colorConvert}");

        var args = new List<string>
        {
            "-y", "-hide_banner", "-loglevel", "error",
            "-filter_complex", filter
        };
        args.AddRange(BuildVideoCodecArgs(resolvedEncoder, profile, preset, directD3d11Input: zeroCopy, liveRecording: true, fps: fps));
        args.Add(outputSegmentPath);
        return args;
    }

    // Legacy string wrapper preserved for existing unit tests & readable diagnostics
    public static string BuildGdigrabSegmentArgs(VideoRecordingOptions opt, string outputSegmentPath) =>
        string.Join(" ", BuildGdigrabSegmentArgList(opt, outputSegmentPath, VideoHardwareEncoder.Cpu)
            .Select(a => a.Contains(' ') ? $"\"{a}\"" : a));

    private static bool TryResolveDdaOutput(
        VideoRecordingOptions opt,
        out int outputIdx,
        out int localX,
        out int localY,
        out int clampedW,
        out int clampedH)
    {
        outputIdx = 0;
        localX = 0;
        localY = 0;
        clampedW = Math.Max(16, opt.PhysicalWidth & ~1);
        clampedH = Math.Max(16, opt.PhysicalHeight & ~1);

        if (opt.Backend == VideoCaptureBackend.GdiGrab)
            return false;

        try
        {
            int reqL = opt.PhysicalLeft;
            int reqT = opt.PhysicalTop;
            int reqR = reqL + Math.Max(16, opt.PhysicalWidth);
            int reqB = reqT + Math.Max(16, opt.PhysicalHeight);
            long reqArea = (long)(reqR - reqL) * (reqB - reqT);

            // Check primary monitor first (always DXGI output_idx=0), then any secondary monitor
            var monitors = ScreenCaptureService.ListDisplayMonitors();
            for (int i = 0; i < monitors.Count; i++)
            {
                var b = monitors[i].PhysicalBounds;
                int monL = b.X, monT = b.Y, monR = b.X + b.Width, monB = b.Y + b.Height;

                int interL = Math.Max(reqL, monL);
                int interT = Math.Max(reqT, monT);
                int interR = Math.Min(reqR, monR);
                int interB = Math.Min(reqB, monB);
                int iw = interR - interL;
                int ih = interB - interT;

                // Match monitor if >= 90% of capture rect is inside it (handles maximized/borderless game windows with -8px DWM margins!)
                if (iw >= 16 && ih >= 16 && reqArea > 0 && (long)iw * ih >= (long)(reqArea * 0.90))
                {
                    outputIdx = i;
                    localX = Math.Clamp(interL - monL, 0, Math.Max(0, b.Width - 16));
                    localY = Math.Clamp(interT - monT, 0, Math.Max(0, b.Height - 16));
                    clampedW = Math.Clamp(iw & ~1, 16, (b.Width - localX) & ~1);
                    clampedH = Math.Clamp(ih & ~1, 16, (b.Height - localY) & ~1);
                    return clampedW >= 16 && clampedH >= 16;
                }
            }
        }
        catch { }

        return false;
    }

    public bool Start(out string? errorMessage)
    {
        errorMessage = null;

        // Tier 0 (Primary for MP4 Hardware Capture): Native DXGI + D3D11 VideoProcessor + Direct NVENC B-Frame Pyramid.
        // Prefer running inside a headless isolated `SnipTen.exe --record-worker` process so the long-lived tray app
        // NEVER loads ~140 MB of NVIDIA D3D11/NVENC/MediaFoundation driver DLLs and reclaims 100% RAM/handles on stop!
        if (NativeDxgiVideoRecorder.CanUseNativeRecorder(_options))
        {
            string? nativeOut = null;
            try
            {
                nativeOut = GenerateUniqueOutputPath();
                if (IsolatedNativeRecorderClient.CanUseIsolatedWorker())
                {
                    var worker = new IsolatedNativeRecorderClient(_options, nativeOut);
                    if (worker.Start(out _))
                    {
                        _isolatedRecorder = worker;
                        _activeTimer.Start();
                        return true;
                    }
                    worker.Dispose();
                }

                var native = new NativeDxgiVideoRecorder(_options, nativeOut);
                if (native.Start(out _))
                {
                    _nativeRecorder = native;
                    _activeTimer.Start();
                    return true;
                }
                native.Dispose();
                if (File.Exists(nativeOut))
                    try { File.Delete(nativeOut); } catch { }
            }
            catch
            {
                if (!string.IsNullOrEmpty(nativeOut) && File.Exists(nativeOut))
                    try { File.Delete(nativeOut); } catch { }
            }
        }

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
        if (_isolatedRecorder != null)
        {
            _isolatedRecorder.Pause();
            return;
        }
        if (_nativeRecorder != null)
        {
            _nativeRecorder.Pause();
            return;
        }
        _systemAudio?.SetPaused(true);
        _micAudio?.SetPaused(true);
        StopCurrentVideoSegment();
    }

    /// <summary>
    /// Silently records a pressed key/hotkey timestamped to the active recording timeline.
    /// Nothing is displayed on screen during capture: native GPU capture composites the pill live
    /// into the encoder surface (zero save delay), while FFmpeg fallback burns it in via libass.
    /// </summary>
    public void RecordKeystroke(string label)
    {
        if (_isStopped || _isPaused || string.IsNullOrWhiteSpace(label)) return;

        if (_isolatedRecorder != null)
        {
            _isolatedRecorder.RecordKeystroke(label);
            return;
        }

        if (_nativeRecorder != null)
        {
            _nativeRecorder.RecordKeystroke(label);
            return;
        }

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
        if (_isolatedRecorder != null)
        {
            _isolatedRecorder.Resume();
            _activeTimer.Start();
            return;
        }
        if (_nativeRecorder != null)
        {
            _nativeRecorder.Resume();
            _activeTimer.Start();
            return;
        }
        StartNewVideoSegment();
        _systemAudio?.SetPaused(false);
        _micAudio?.SetPaused(false);
        _activeTimer.Start();
    }

    public async Task<VideoRecordingResult> StopAndFinalizeAsync()
    {
        if (_isStopped)
            return new VideoRecordingResult(false, null, Elapsed, "ALREADY_STOPPED");

        _isStopped = true;
        _activeTimer.Stop();

        if (_isolatedRecorder != null)
        {
            var worker = _isolatedRecorder;
            _isolatedRecorder = null;
            try
            {
                var workerRes = await worker.StopAndFinalizeAsync();
                worker.Dispose();
                return workerRes;
            }
            finally
            {
                CleanupSession();
            }
        }

        if (_nativeRecorder != null)
        {
            var native = _nativeRecorder;
            _nativeRecorder = null;
            try
            {
                var nativeRes = await native.StopAndFinalizeAsync();
                native.Dispose();
                return nativeRes;
            }
            finally
            {
                CleanupSession();
            }
        }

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
        if (_isolatedRecorder != null)
        {
            try { _isolatedRecorder.Cancel(); } catch { }
            try { _isolatedRecorder.Dispose(); } catch { }
            _isolatedRecorder = null;
        }
        if (_nativeRecorder != null)
        {
            try { _nativeRecorder.Cancel(); } catch { }
            try { _nativeRecorder.Dispose(); } catch { }
            _nativeRecorder = null;
        }
        try { StopCurrentVideoSegment(); } catch { }
        try { _systemAudio?.Stop(); } catch { }
        try { _micAudio?.Stop(); } catch { }
        CleanupSession();
    }

    private VideoHardwareEncoder GetActiveEncoder()
    {
        if (_forceCpuEncoder) return VideoHardwareEncoder.Cpu;
        _resolvedEncoder ??= ResolveHardwareEncoder(_ffmpegPath, _options.HardwareEncoder);
        return _resolvedEncoder.Value;
    }

    private void StartNewVideoSegment()
    {
        string segPath = Path.Combine(_sessionDir, $"seg_{_segments.Count:D3}.mp4");
        _segments.Add(segPath);
        var enc = GetActiveEncoder();

        if (!_forceGdiFallback && TryResolveDdaOutput(_options, out int outputIdx, out int localX, out int localY, out int ddaW, out int ddaH))
        {
            // Tier 1: True ZERO-COPY D3D11 VRAM -> GPU hardware encoder (NVENC / AMF) — 0 PCIe copies, 0 CPU swscale!
            var ddaArgs = BuildDdagrabSegmentArgList(_options, outputIdx, localX, localY, segPath, enc, allowZeroCopy: true, ddaW, ddaH);
            var proc = StartFfmpegProcess(ddaArgs);
            if (!proc.WaitForExit(450))
            {
                _activeFfmpeg = proc;
                return;
            }

            try { proc.Dispose(); } catch { }
            try { if (File.Exists(segPath)) File.Delete(segPath); } catch { }

            // Tier 2: If zero-copy failed on an unusual driver, try ddagrab + hwdownload + GPU encoder
            if (SupportsZeroCopyD3d11(enc))
            {
                var ddaDlGpuArgs = BuildDdagrabSegmentArgList(_options, outputIdx, localX, localY, segPath, enc, allowZeroCopy: false, ddaW, ddaH);
                var dlProc = StartFfmpegProcess(ddaDlGpuArgs);
                if (!dlProc.WaitForExit(450))
                {
                    _activeFfmpeg = dlProc;
                    return;
                }
                try { dlProc.Dispose(); } catch { }
                try { if (File.Exists(segPath)) File.Delete(segPath); } catch { }
            }

            // Tier 3: Try ddagrab + CPU x264
            if (enc != VideoHardwareEncoder.Cpu)
            {
                var ddaCpuArgs = BuildDdagrabSegmentArgList(_options, outputIdx, localX, localY, segPath, VideoHardwareEncoder.Cpu, allowZeroCopy: false, ddaW, ddaH);
                var cpuProc = StartFfmpegProcess(ddaCpuArgs);
                if (!cpuProc.WaitForExit(400))
                {
                    _forceCpuEncoder = true;
                    _activeFfmpeg = cpuProc;
                    return;
                }
                try { cpuProc.Dispose(); } catch { }
                try { if (File.Exists(segPath)) File.Delete(segPath); } catch { }
            }

            // Tier 4: Seamless fallback to gdigrab
            _forceGdiFallback = true;
        }

        var gdiArgs = BuildGdigrabSegmentArgList(_options, segPath, _forceCpuEncoder ? VideoHardwareEncoder.Cpu : enc);
        var gdiProc = StartFfmpegProcess(gdiArgs);
        if (!_forceCpuEncoder && enc != VideoHardwareEncoder.Cpu && gdiProc.WaitForExit(350))
        {
            try { gdiProc.Dispose(); } catch { }
            try { if (File.Exists(segPath)) File.Delete(segPath); } catch { }
            _forceCpuEncoder = true;
            var gdiCpuArgs = BuildGdigrabSegmentArgList(_options, segPath, VideoHardwareEncoder.Cpu);
            _activeFfmpeg = StartFfmpegProcess(gdiCpuArgs);
            return;
        }

        _activeFfmpeg = gdiProc;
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
        // Match OBS Studio behavior: AboveNormal priority stops 100%-loaded games from starving ddagrab frame capture
        try { proc.PriorityClass = ProcessPriorityClass.AboveNormal; } catch { }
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
        var (w, h, _, _, _, preset, profile) = ComputeEncodingParams(_options);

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
                VideoQuality.Original or VideoQuality.Custom => 3840,
                _ => 1280
            };
            string prefixFilter = assFilter != null ? $"{assFilter}," : "";
            string filter = $"{prefixFilter}fps={gifFps},scale='min({maxWidth},iw)':-1:flags=lanczos,split[s0][s1];[s0]palettegen=max_colors=256:stats_mode=diff[p];[s1][p]paletteuse=dither=bayer:bayer_scale=3";
            await RunFfmpegArgsAsync(["-y", "-hide_banner", "-loglevel", "error", "-i", videoInput, "-vf", filter, "-loop", "0", outputPath]);
            return;
        }

        if (_options.Format == VideoOutputFormat.Webm)
        {
            int vp8Crf = Math.Clamp(profile.CpuCrf, 4, 40);
            int vp8Mbps = (int)Math.Clamp((profile.MaxBitrateBps > 0 ? profile.MaxBitrateBps : profile.TargetBitrateBps) / 1_000_000u, 2u, 40u);
            string[] vp8Args = _options.Quality switch
            {
                VideoQuality.Low => ["-c:v", "libvpx", "-b:v", "1.5M", "-crf", "30", "-deadline", "realtime", "-cpu-used", "5"],
                VideoQuality.Medium => ["-c:v", "libvpx", "-b:v", "3M", "-crf", "24", "-deadline", "realtime", "-cpu-used", "5"],
                VideoQuality.Ultra => ["-c:v", "libvpx", "-b:v", "10M", "-crf", "14", "-deadline", "realtime", "-cpu-used", "5"],
                VideoQuality.Original => ["-c:v", "libvpx", "-b:v", "25M", "-crf", "8", "-deadline", "good", "-cpu-used", "3"],
                VideoQuality.Custom => ["-c:v", "libvpx", "-b:v", $"{vp8Mbps}M", "-crf", vp8Crf.ToString(CultureInfo.InvariantCulture), "-deadline", "realtime", "-cpu-used", "4"],
                _ => ["-c:v", "libvpx", "-b:v", "6M", "-crf", "18", "-deadline", "realtime", "-cpu-used", "5"]
            };
            string[] audioArgs = ["-c:a", "libopus", "-b:a", $"{audioBitrate}k"];
            await RunFfmpegArgsAsync(BuildMuxArgList(
                videoInput, outputPath, sysWav, micWav, vp8Args, audioArgs, assFilter,
                _options.SystemAudioVolumePercent, _options.MicrophoneVolumePercent));
            return;
        }

        // MP4: burn keystrokes via libass re-encode if recorded (fast GPU p1 with CPU fallback), otherwise instant lossless copy!
        var activeEnc = GetActiveEncoder();
        string[] mp4VideoArgs = assFilter != null
            ? BuildVideoCodecArgs(activeEnc, profile, preset, directD3d11Input: false, liveRecording: true, fps: _options.Fps)
            : ["-c:v", "copy"];
        string[] mp4AudioArgs = ["-c:a", "aac", "-b:a", $"{audioBitrate}k", "-movflags", "+faststart"];

        async Task RunMp4FinalizeAsync(string[] vidArgs)
        {
            if (sysWav == null && micWav == null)
            {
                var args = new List<string> { "-y", "-hide_banner", "-loglevel", "error", "-i", videoInput };
                if (assFilter != null)
                    args.AddRange(["-vf", assFilter]);
                args.AddRange(vidArgs);
                args.AddRange(["-movflags", "+faststart", outputPath]);
                await RunFfmpegArgsAsync(args);
            }
            else
            {
                await RunFfmpegArgsAsync(BuildMuxArgList(
                    videoInput, outputPath, sysWav, micWav,
                    vidArgs, mp4AudioArgs, assFilter,
                    _options.SystemAudioVolumePercent, _options.MicrophoneVolumePercent));
            }
        }

        try
        {
            await RunMp4FinalizeAsync(mp4VideoArgs);
        }
        catch when (assFilter != null && activeEnc != VideoHardwareEncoder.Cpu)
        {
            await RunMp4FinalizeAsync(BuildVideoCodecArgs(VideoHardwareEncoder.Cpu, profile, preset));
        }
    }

    public static string FormatAudioVolumeGain(int volumePercent)
    {
        double gain = Math.Clamp(volumePercent, 10, 200) / 100.0;
        return gain.ToString("0.00", CultureInfo.InvariantCulture);
    }

    public static List<string> BuildMuxArgList(
        string video,
        string output,
        string? sysWav,
        string? micWav,
        string[] videoCodecArgs,
        string[] audioCodecArgs,
        string? videoFilter = null,
        int systemAudioVolumePercent = 100,
        int microphoneVolumePercent = 100)
    {
        var args = new List<string> { "-y", "-hide_banner", "-loglevel", "error", "-i", video };
        if (sysWav != null && micWav != null)
        {
            string sysGain = FormatAudioVolumeGain(systemAudioVolumePercent);
            string micGain = FormatAudioVolumeGain(microphoneVolumePercent);
            // normalize=0 preserves exact per-track volume levels; alimiter prevents clipping on peaks
            string audioMixGraph =
                $"[1:a]volume={sysGain}[asys];[2:a]volume={micGain}[amic];[asys][amic]amix=inputs=2:duration=longest:dropout_transition=2:normalize=0,alimiter=limit=0.95[aout]";

            args.AddRange(["-i", sysWav, "-i", micWav]);
            if (!string.IsNullOrEmpty(videoFilter))
            {
                args.AddRange([
                    "-filter_complex", $"[0:v]{videoFilter}[vout];{audioMixGraph}",
                    "-map", "[vout]", "-map", "[aout]"]);
            }
            else
            {
                args.AddRange([
                    "-filter_complex", audioMixGraph,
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
            int singleVol = sysWav != null ? systemAudioVolumePercent : microphoneVolumePercent;
            int clampedVol = Math.Clamp(singleVol, 10, 200);
            args.AddRange(["-i", singleAudio, "-map", "0:v", "-map", "1:a"]);
            if (!string.IsNullOrEmpty(videoFilter))
                args.AddRange(["-vf", videoFilter]);
            if (clampedVol != 100)
                args.AddRange(["-af", $"volume={FormatAudioVolumeGain(clampedVol)}"]);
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
