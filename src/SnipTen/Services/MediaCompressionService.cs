using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace SnipTen.Services;

public sealed record VideoClipSegment(double Start, double End)
{
    public double Duration => Math.Max(0, End - Start);
}

public sealed record VideoCropRect(int X, int Y, int Width, int Height)
{
    public static VideoCropRect? ClampToEven(int x, int y, int width, int height, int sourceWidth, int sourceHeight)
    {
        if (sourceWidth < 16 || sourceHeight < 16) return null;
        int cx = Math.Clamp(x & ~1, 0, Math.Max(0, sourceWidth - 16));
        int cy = Math.Clamp(y & ~1, 0, Math.Max(0, sourceHeight - 16));
        int maxW = (sourceWidth - cx) & ~1;
        int maxH = (sourceHeight - cy) & ~1;
        int cw = Math.Clamp(width & ~1, 16, Math.Max(16, maxW));
        int ch = Math.Clamp(height & ~1, 16, Math.Max(16, maxH));
        if (cx == 0 && cy == 0 && cw >= (sourceWidth & ~1) && ch >= (sourceHeight & ~1))
            return null; // Full frame -> no crop needed
        return new VideoCropRect(cx, cy, cw, ch);
    }
}

public sealed record VideoEditExportOptions(
    IReadOnlyList<VideoClipSegment> Segments,
    bool HasAudio,
    bool FastStreamCopy,
    VideoCropRect? Crop = null,
    double Speed = 1.0,
    bool MuteAudio = false,
    VideoHardwareEncoder HardwareEncoder = VideoHardwareEncoder.Auto);

public sealed record MediaProcessResult(
    bool Success,
    string? OutputPath,
    long OriginalBytes,
    long OutputBytes,
    string? ErrorMessage = null);

/// <summary>
/// Handles "Compress for Send" (fitting images or videos under messenger size limits like Discord 8/10 MB
/// or Telegram 25/50 MB) and fast/frame-accurate Video Trimming via the pinned SHA-256 verified FFmpeg binary.
/// Uses ProcessStartInfo.ArgumentList everywhere for complete argument-injection immunity.
/// </summary>
public static partial class MediaCompressionService
{
    public static bool IsVideoExtension(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return false;
        string ext = Path.GetExtension(path);
        return ext.Equals(".mp4", StringComparison.OrdinalIgnoreCase)
            || ext.Equals(".webm", StringComparison.OrdinalIgnoreCase)
            || ext.Equals(".mkv", StringComparison.OrdinalIgnoreCase)
            || ext.Equals(".mov", StringComparison.OrdinalIgnoreCase);
    }

    public static string GenerateDerivedOutputPath(string sourcePath, string suffix, string? overrideExtension = null)
    {
        string dir = Path.GetDirectoryName(sourcePath) ?? Environment.GetFolderPath(Environment.SpecialFolder.MyPictures);
        string name = Path.GetFileNameWithoutExtension(sourcePath);
        string ext = string.IsNullOrWhiteSpace(overrideExtension) ? Path.GetExtension(sourcePath) : overrideExtension;
        if (!ext.StartsWith('.')) ext = "." + ext;

        int counter = 0;
        while (true)
        {
            string candidate = counter == 0 ? $"{name}_{suffix}{ext}" : $"{name}_{suffix}_{counter}{ext}";
            string full = Path.Combine(dir, candidate);
            if (!File.Exists(full)) return full;
            counter++;
        }
    }

    /// <summary>
    /// Compresses a BitmapSource (or image file) to fit strictly under targetSizeBytes as an optimized JPEG.
    /// Runs 100% natively in .NET/WPF with zero external dependencies (works even without the Video Addon).
    /// </summary>
    public static Task<MediaProcessResult> CompressImageToTargetSizeAsync(
        BitmapSource? inMemorySource,
        string? sourceFilePath,
        long targetSizeBytes,
        string outputPath,
        CancellationToken ct = default)
    {
        return Task.Run(() =>
        {
            try
            {
                targetSizeBytes = Math.Max(32 * 1024, targetSizeBytes);

                BitmapSource bmp;
                long originalBytes = 0;

                if (inMemorySource != null)
                {
                    bmp = inMemorySource.IsFrozen ? inMemorySource : (BitmapSource)inMemorySource.GetAsFrozen();
                    using var msOrig = new MemoryStream();
                    var pngEnc = new PngBitmapEncoder();
                    pngEnc.Frames.Add(BitmapFrame.Create(bmp));
                    pngEnc.Save(msOrig);
                    originalBytes = msOrig.Length;
                }
                else if (!string.IsNullOrWhiteSpace(sourceFilePath) && File.Exists(sourceFilePath))
                {
                    originalBytes = new FileInfo(sourceFilePath).Length;
                    var loaded = new BitmapImage();
                    loaded.BeginInit();
                    loaded.CacheOption = BitmapCacheOption.OnLoad;
                    loaded.UriSource = new Uri(sourceFilePath, UriKind.Absolute);
                    loaded.EndInit();
                    loaded.Freeze();
                    bmp = loaded;
                }
                else
                {
                    return new MediaProcessResult(false, null, 0, 0, "NO_IMAGE_SOURCE");
                }

                double[] scales = [1.0, 0.85, 0.72, 0.60, 0.48, 0.36, 0.26, 0.18];
                byte[]? bestBytes = null;

                foreach (double scale in scales)
                {
                    ct.ThrowIfCancellationRequested();
                    BitmapSource candidate = scale < 0.999
                        ? ScaleBitmap(bmp, scale)
                        : bmp;

                    // Quick check at quality 92 first
                    byte[] highBytes = EncodeJpeg(candidate, 92);
                    if (highBytes.Length <= targetSizeBytes)
                    {
                        bestBytes = highBytes;
                        break;
                    }

                    // Check minimum acceptable quality for this scale (32)
                    byte[] minBytes = EncodeJpeg(candidate, 32);
                    bestBytes = minBytes;
                    if (minBytes.Length > targetSizeBytes)
                        continue; // Need smaller resolution scale

                    // Binary search highest quality in [32..91] that fits under targetSizeBytes
                    int lo = 32, hi = 91;
                    byte[] bestAtScale = minBytes;
                    while (lo <= hi)
                    {
                        ct.ThrowIfCancellationRequested();
                        int mid = (lo + hi) / 2;
                        byte[] encoded = EncodeJpeg(candidate, mid);
                        if (encoded.Length <= targetSizeBytes)
                        {
                            bestAtScale = encoded;
                            lo = mid + 1;
                        }
                        else
                        {
                            hi = mid - 1;
                        }
                    }

                    bestBytes = bestAtScale;
                    break;
                }

                if (bestBytes == null)
                    return new MediaProcessResult(false, null, originalBytes, 0, "ENCODE_FAILED");

                string? outDir = Path.GetDirectoryName(outputPath);
                if (!string.IsNullOrEmpty(outDir))
                    Directory.CreateDirectory(outDir);

                File.WriteAllBytes(outputPath, bestBytes);
                return new MediaProcessResult(true, outputPath, originalBytes, bestBytes.Length);
            }
            catch (OperationCanceledException)
            {
                return new MediaProcessResult(false, null, 0, 0, "CANCELLED");
            }
            catch (Exception ex)
            {
                return new MediaProcessResult(false, null, 0, 0, ex.Message);
            }
        }, ct);
    }

    private static BitmapSource ScaleBitmap(BitmapSource source, double scale)
    {
        var tb = new TransformedBitmap(source, new ScaleTransform(scale, scale));
        tb.Freeze();
        return tb;
    }

    private static byte[] EncodeJpeg(BitmapSource bmp, int quality)
    {
        using var ms = new MemoryStream();
        var enc = new JpegBitmapEncoder { QualityLevel = Math.Clamp(quality, 15, 100) };
        enc.Frames.Add(BitmapFrame.Create(bmp));
        enc.Save(ms);
        return ms.ToArray();
    }

    /// <summary>
    /// Probes video duration, dimensions, and audio presence via ffmpeg -i stderr (no ffprobe required).
    /// </summary>
    public static async Task<(double DurationSeconds, int Width, int Height, bool HasAudio)> ProbeVideoInfoAsync(
        string verifiedFfmpegPath, string videoPath, CancellationToken ct = default)
    {
        var psi = new ProcessStartInfo
        {
            FileName = verifiedFfmpegPath,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardError = true,
            RedirectStandardOutput = true
        };
        psi.ArgumentList.Add("-hide_banner");
        psi.ArgumentList.Add("-i");
        psi.ArgumentList.Add(videoPath);

        using var proc = new Process { StartInfo = psi };
        proc.Start();
        string stderr = await proc.StandardError.ReadToEndAsync(ct);
        await proc.WaitForExitAsync(ct);

        double dur = 0;
        var m = DurationRegex().Match(stderr);
        if (m.Success)
        {
            int h = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
            int min = int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
            double sec = double.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture);
            dur = h * 3600 + min * 60 + sec;
        }

        int w = 0, hPx = 0;
        var dimMatch = VideoStreamDimRegex().Match(stderr);
        if (dimMatch.Success)
        {
            int.TryParse(dimMatch.Groups[1].Value, CultureInfo.InvariantCulture, out w);
            int.TryParse(dimMatch.Groups[2].Value, CultureInfo.InvariantCulture, out hPx);
        }

        bool hasAudio = stderr.Contains("Audio:", StringComparison.OrdinalIgnoreCase);
        return (dur, w, hPx, hasAudio);
    }

    public static async Task<double> ProbeVideoDurationSecondsAsync(string verifiedFfmpegPath, string videoPath, CancellationToken ct = default)
    {
        var info = await ProbeVideoInfoAsync(verifiedFfmpegPath, videoPath, ct);
        return info.DurationSeconds;
    }

    /// <summary>
    /// Extracts lightweight filmstrip thumbnails across the video for the NLE timeline track.
    /// </summary>
    public static async Task<List<BitmapSource>> ExtractTimelineThumbnailsAsync(
        string verifiedFfmpegPath,
        string videoPath,
        double durationSeconds,
        int frameCount = 12,
        CancellationToken ct = default)
    {
        var frames = new List<BitmapSource>();
        if (!File.Exists(verifiedFfmpegPath) || !File.Exists(videoPath) || durationSeconds <= 0.1)
            return frames;

        frameCount = Math.Clamp(frameCount, 4, 20);
        string tempDir = Path.Combine(Path.GetTempPath(), $"SnipTen_Thumbs_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);

        try
        {
            double fps = frameCount / Math.Max(0.4, durationSeconds);
            string fpsStr = fps.ToString("0.####", CultureInfo.InvariantCulture);
            string outPattern = Path.Combine(tempDir, "thumb_%02d.jpg");

            var psi = new ProcessStartInfo
            {
                FileName = verifiedFfmpegPath,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardError = true,
                RedirectStandardOutput = true
            };
            foreach (string a in new[]
            {
                "-y", "-hide_banner", "-loglevel", "error",
                "-i", videoPath,
                "-vf", $"fps={fpsStr},scale=160:-1:flags=fast_bilinear",
                "-frames:v", frameCount.ToString(CultureInfo.InvariantCulture),
                "-q:v", "6",
                outPattern
            })
            {
                psi.ArgumentList.Add(a);
            }

            using var proc = new Process { StartInfo = psi };
            proc.Start();
            using var reg = ct.Register(() => { try { if (!proc.HasExited) proc.Kill(); } catch { } });
            await proc.WaitForExitAsync(ct);

            foreach (string file in Directory.EnumerateFiles(tempDir, "thumb_*.jpg").OrderBy(f => f, StringComparer.Ordinal))
            {
                ct.ThrowIfCancellationRequested();
                try
                {
                    byte[] bytes = await File.ReadAllBytesAsync(file, ct);
                    using var ms = new MemoryStream(bytes);
                    var bmp = new BitmapImage();
                    bmp.BeginInit();
                    bmp.CacheOption = BitmapCacheOption.OnLoad;
                    bmp.StreamSource = ms;
                    bmp.EndInit();
                    bmp.Freeze();
                    frames.Add(bmp);
                }
                catch { }
            }
        }
        catch { }
        finally
        {
            try { Directory.Delete(tempDir, recursive: true); } catch { }
        }

        return frames;
    }

    /// <summary>
    /// Compresses a video to fit cleanly under targetSizeBytes (e.g., 8 MB / 10 MB Discord, 25 MB, 50 MB Telegram)
    /// using GPU-accelerated 2-pass NVENC / AMF / QSV (with automatic CPU fallback), smart downscaling,
    /// and a gentle text-preserving micro-denoiser when bitrate is tight.
    /// </summary>
    public static Task<MediaProcessResult> CompressVideoToTargetSizeAsync(
        string verifiedFfmpegPath,
        string inputPath,
        long targetSizeBytes,
        string outputPath,
        IProgress<double>? progress = null,
        CancellationToken ct = default)
    {
        return CompressVideoToTargetSizeAsync(
            verifiedFfmpegPath,
            inputPath,
            targetSizeBytes,
            outputPath,
            VideoHardwareEncoder.Auto,
            progress,
            ct);
    }

    public static async Task<MediaProcessResult> CompressVideoToTargetSizeAsync(
        string verifiedFfmpegPath,
        string inputPath,
        long targetSizeBytes,
        string outputPath,
        VideoHardwareEncoder hardwareEncoder,
        IProgress<double>? progress = null,
        CancellationToken ct = default)
    {
        if (!File.Exists(inputPath))
            return new MediaProcessResult(false, null, 0, 0, "FILE_NOT_FOUND");

        long origBytes = new FileInfo(inputPath).Length;
        targetSizeBytes = Math.Max(256 * 1024, targetSizeBytes);

        try
        {
            var info = await ProbeVideoInfoAsync(verifiedFfmpegPath, inputPath, ct);
            double durationSec = info.DurationSeconds > 0.1 ? info.DurationSeconds : 5.0;

            // Leave 10% container + VBR overshoot safety margin
            double totalBitrateKbps = (targetSizeBytes * 8.0 / 1000.0 / durationSec) * 0.90;
            int audioKbps = !info.HasAudio ? 0 : totalBitrateKbps >= 1800 ? 128 : totalBitrateKbps >= 700 ? 96 : 64;
            int videoKbps = Math.Max(150, (int)Math.Floor(totalBitrateKbps - audioKbps));

            // Smart downscaling + exact BT.709 color conversion (prevents contrast shift on Full-range sources!)
            string scaleFilter = videoKbps < 650
                ? "scale='min(854,iw)':-2:out_color_matrix=bt709:out_range=tv:flags=lanczos+accurate_rnd+full_chroma_int"
                : videoKbps < 1500
                    ? "scale='min(1280,iw)':-2:out_color_matrix=bt709:out_range=tv:flags=lanczos+accurate_rnd+full_chroma_int"
                    : "scale=trunc(iw/2)*2:trunc(ih/2)*2:out_color_matrix=bt709:out_range=tv:flags=accurate_rnd+full_chroma_int";
            string vfChain = videoKbps < 2500 ? $"{scaleFilter},hqdn3d=1.2:1.0:3.0:2.5" : scaleFilter;

            string? outDir = Path.GetDirectoryName(outputPath);
            if (!string.IsNullOrEmpty(outDir))
                Directory.CreateDirectory(outDir);

            List<string> BuildArgs(VideoHardwareEncoder enc, bool allowAdvancedNvenc)
            {
                var a = new List<string>
                {
                    "-y", "-hide_banner", "-loglevel", "info",
                    "-i", inputPath,
                    "-vf", vfChain
                };
                a.AddRange(BuildTargetBitrateVideoCodecArgs(enc, videoKbps, allowAdvancedNvenc));
                a.AddRange([
                    "-colorspace", "bt709",
                    "-color_primaries", "bt709",
                    "-color_trc", "bt709",
                    "-color_range", "tv"
                ]);
                if (info.HasAudio)
                    a.AddRange(["-c:a", "aac", "-b:a", $"{audioKbps}k"]);
                else
                    a.Add("-an");
                a.AddRange(["-movflags", "+faststart", outputPath]);
                return a;
            }

            var resolvedEnc = VideoRecordingService.ResolveHardwareEncoder(verifiedFfmpegPath, hardwareEncoder);

            try
            {
                await RunFfmpegWithProgressAsync(verifiedFfmpegPath, BuildArgs(resolvedEnc, allowAdvancedNvenc: true), durationSec, progress, ct);
            }
            catch (Exception) when (!ct.IsCancellationRequested && resolvedEnc == VideoHardwareEncoder.Nvenc)
            {
                TryDelete(outputPath);
                try
                {
                    await RunFfmpegWithProgressAsync(verifiedFfmpegPath, BuildArgs(VideoHardwareEncoder.Nvenc, allowAdvancedNvenc: false), durationSec, progress, ct);
                }
                catch (Exception) when (!ct.IsCancellationRequested)
                {
                    TryDelete(outputPath);
                    await RunFfmpegWithProgressAsync(verifiedFfmpegPath, BuildArgs(VideoHardwareEncoder.Cpu, allowAdvancedNvenc: false), durationSec, progress, ct);
                }
            }
            catch (Exception) when (!ct.IsCancellationRequested && resolvedEnc != VideoHardwareEncoder.Cpu)
            {
                TryDelete(outputPath);
                await RunFfmpegWithProgressAsync(verifiedFfmpegPath, BuildArgs(VideoHardwareEncoder.Cpu, allowAdvancedNvenc: false), durationSec, progress, ct);
            }

            if (!File.Exists(outputPath) || new FileInfo(outputPath).Length < 128)
                return new MediaProcessResult(false, null, origBytes, 0, "OUTPUT_EMPTY");

            long finalBytes = new FileInfo(outputPath).Length;
            return new MediaProcessResult(true, outputPath, origBytes, finalBytes);
        }
        catch (OperationCanceledException)
        {
            TryDelete(outputPath);
            return new MediaProcessResult(false, null, origBytes, 0, "CANCELLED");
        }
        catch (Exception ex)
        {
            TryDelete(outputPath);
            return new MediaProcessResult(false, null, origBytes, 0, ex.Message);
        }
    }

    public static string[] BuildTargetBitrateVideoCodecArgs(
        VideoHardwareEncoder encoder,
        int videoKbps,
        bool allowAdvancedNvenc = true)
    {
        int clamped = Math.Max(150, videoKbps);
        string bv = $"{clamped}k";
        string maxr = $"{(int)(clamped * 1.15)}k";
        string buf = $"{clamped * 2}k";

        return encoder switch
        {
            VideoHardwareEncoder.Nvenc => allowAdvancedNvenc
                ? [
                    "-c:v", "h264_nvenc", "-profile:v", "high", "-preset", "p6", "-tune", "hq", "-multipass", "qres", "-rc", "vbr",
                    "-b:v", bv, "-maxrate", maxr, "-bufsize", buf,
                    "-bf", "2", "-nonref_p", "1", "-g", "300", "-pix_fmt", "yuv420p"
                ]
                : [
                    "-c:v", "h264_nvenc", "-profile:v", "high", "-preset", "p4", "-rc", "vbr",
                    "-b:v", bv, "-maxrate", maxr, "-bufsize", buf,
                    "-g", "300", "-pix_fmt", "yuv420p"
                ],
            VideoHardwareEncoder.Amf => [
                "-c:v", "h264_amf", "-profile:v", "high", "-quality", "quality", "-rc", "vbr_latency",
                "-b:v", bv, "-maxrate", maxr, "-bufsize", buf,
                "-g", "300", "-pix_fmt", "yuv420p"
            ],
            VideoHardwareEncoder.Qsv => [
                "-c:v", "h264_qsv", "-profile:v", "high", "-preset", "medium",
                "-b:v", bv, "-maxrate", maxr, "-bufsize", buf,
                "-g", "300", "-pix_fmt", "nv12"
            ],
            _ => [
                "-c:v", "libx264", "-profile:v", "high", "-preset", "fast",
                "-x264-params", "chroma-qp-offset=-4:aq-mode=2",
                "-b:v", bv, "-maxrate", maxr, "-bufsize", buf,
                "-g", "300", "-pix_fmt", "yuv420p"
            ]
        };
    }

    /// <summary>
    /// Trims a video to [startSeconds..endSeconds] using fast stream-copy or frame-accurate H.264 re-encode.
    /// </summary>
    public static async Task<MediaProcessResult> TrimVideoAsync(
        string verifiedFfmpegPath,
        string inputPath,
        double startSeconds,
        double endSeconds,
        bool fastStreamCopy,
        string outputPath,
        IProgress<double>? progress = null,
        CancellationToken ct = default)
    {
        if (!File.Exists(inputPath))
            return new MediaProcessResult(false, null, 0, 0, "FILE_NOT_FOUND");

        long origBytes = new FileInfo(inputPath).Length;
        double start = Math.Max(0, startSeconds);
        double duration = Math.Max(0.2, endSeconds - start);

        try
        {
            string? outDir = Path.GetDirectoryName(outputPath);
            if (!string.IsNullOrEmpty(outDir))
                Directory.CreateDirectory(outDir);

            var args = new List<string> { "-y", "-hide_banner", "-loglevel", "info" };
            string startStr = start.ToString("0.###", CultureInfo.InvariantCulture);
            string durStr = duration.ToString("0.###", CultureInfo.InvariantCulture);

            if (fastStreamCopy && !Path.GetExtension(outputPath).Equals(".gif", StringComparison.OrdinalIgnoreCase))
            {
                args.AddRange(["-ss", startStr, "-i", inputPath, "-t", durStr, "-c", "copy", "-movflags", "+faststart", outputPath]);
            }
            else if (Path.GetExtension(outputPath).Equals(".gif", StringComparison.OrdinalIgnoreCase))
            {
                string gifFilter = "split[s0][s1];[s0]palettegen=max_colors=256:stats_mode=diff[p];[s1][p]paletteuse=dither=bayer:bayer_scale=3";
                args.AddRange(["-ss", startStr, "-i", inputPath, "-t", durStr, "-vf", gifFilter, "-loop", "0", outputPath]);
            }
            else
            {
                args.AddRange([
                    "-ss", startStr, "-i", inputPath, "-t", durStr,
                    "-c:v", "libx264", "-preset", "veryfast", "-crf", "18", "-pix_fmt", "yuv420p",
                    "-c:a", "aac", "-b:a", "192k", "-movflags", "+faststart", outputPath
                ]);
            }

            await RunFfmpegWithProgressAsync(verifiedFfmpegPath, args, duration, progress, ct);

            if (!File.Exists(outputPath) || new FileInfo(outputPath).Length < 128)
                return new MediaProcessResult(false, null, origBytes, 0, "OUTPUT_EMPTY");

            return new MediaProcessResult(true, outputPath, origBytes, new FileInfo(outputPath).Length);
        }
        catch (OperationCanceledException)
        {
            TryDelete(outputPath);
            return new MediaProcessResult(false, null, origBytes, 0, "CANCELLED");
        }
        catch (Exception ex)
        {
            TryDelete(outputPath);
            return new MediaProcessResult(false, null, origBytes, 0, ex.Message);
        }
    }

    /// <summary>
    /// Builds an FFmpeg filter_complex graph that slices and concatenates multiple kept segments frame-accurately.
    /// </summary>
    public static string BuildMultiSegmentFilterComplex(
        IReadOnlyList<VideoClipSegment> segments,
        bool hasAudio,
        bool isGif)
    {
        return BuildEditedFilterComplex(segments, hasAudio, isGif, crop: null, speed: 1.0, muteAudio: false);
    }

    /// <summary>
    /// Builds an FFmpeg filter_complex graph supporting multi-segment cuts, spatial crop, playback speed (0.5x..2x),
    /// and audio mute with frame-accurate sync.
    /// </summary>
    public static string BuildEditedFilterComplex(
        IReadOnlyList<VideoClipSegment> segments,
        bool hasAudio,
        bool isGif,
        VideoCropRect? crop = null,
        double speed = 1.0,
        bool muteAudio = false)
    {
        double spd = Math.Clamp(speed, 0.5, 2.0);
        bool hasSpeed = Math.Abs(spd - 1.0) > 0.01;
        string spdStr = spd.ToString("0.###", CultureInfo.InvariantCulture);
        bool keepAudio = hasAudio && !isGif && !muteAudio;
        string cropPart = crop != null
            ? $",crop={crop.Width}:{crop.Height}:{crop.X}:{crop.Y}"
            : "";
        string speedVideoPart = hasSpeed ? $",setpts=PTS/{spdStr}" : "";
        string speedAudioPart = hasSpeed ? $",atempo={spdStr}" : "";

        var sb = new System.Text.StringBuilder();

        if (segments.Count == 1)
        {
            string s = Math.Max(0, segments[0].Start).ToString("0.###", CultureInfo.InvariantCulture);
            string e = Math.Max(segments[0].Start + 0.1, segments[0].End).ToString("0.###", CultureInfo.InvariantCulture);
            string vLabel = isGif ? "[vcat]" : "[vout]";
            sb.Append($"[0:v]trim=start={s}:end={e},setpts=PTS-STARTPTS{cropPart}{speedVideoPart}{vLabel}");
            if (keepAudio)
            {
                sb.Append($";[0:a]atrim=start={s}:end={e},asetpts=PTS-STARTPTS{speedAudioPart}[aout]");
            }
            if (isGif)
            {
                sb.Append(";[vcat]split[s0][s1];[s0]palettegen=max_colors=256:stats_mode=diff[p];[s1][p]paletteuse=dither=bayer:bayer_scale=3[vout]");
            }
            return sb.ToString();
        }

        var concatInputs = new System.Text.StringBuilder();
        for (int i = 0; i < segments.Count; i++)
        {
            string s = Math.Max(0, segments[i].Start).ToString("0.###", CultureInfo.InvariantCulture);
            string e = Math.Max(segments[i].Start + 0.1, segments[i].End).ToString("0.###", CultureInfo.InvariantCulture);

            sb.Append($"[0:v]trim=start={s}:end={e},setpts=PTS-STARTPTS{cropPart}{speedVideoPart}[v{i}];");
            if (keepAudio)
            {
                sb.Append($"[0:a]atrim=start={s}:end={e},asetpts=PTS-STARTPTS{speedAudioPart}[a{i}];");
                concatInputs.Append($"[v{i}][a{i}]");
            }
            else
            {
                concatInputs.Append($"[v{i}]");
            }
        }

        if (isGif)
        {
            sb.Append($"{concatInputs}concat=n={segments.Count}:v=1:a=0[vcat];");
            sb.Append("[vcat]split[s0][s1];[s0]palettegen=max_colors=256:stats_mode=diff[p];[s1][p]paletteuse=dither=bayer:bayer_scale=3[vout]");
        }
        else if (keepAudio)
        {
            sb.Append($"{concatInputs}concat=n={segments.Count}:v=1:a=1[vout][aout]");
        }
        else
        {
            sb.Append($"{concatInputs}concat=n={segments.Count}:v=1:a=0[vout]");
        }

        return sb.ToString();
    }

    /// <summary>
    /// Extracts a single full-resolution PNG frame at the exact timestamp (honoring optional crop) for saving or editing.
    /// </summary>
    public static async Task<BitmapSource?> ExtractExactFrameAsync(
        string verifiedFfmpegPath,
        string videoPath,
        double seconds,
        VideoCropRect? crop = null,
        CancellationToken ct = default)
    {
        if (!File.Exists(verifiedFfmpegPath) || !File.Exists(videoPath))
            return null;

        var psi = new ProcessStartInfo
        {
            FileName = verifiedFfmpegPath,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };

        var args = new List<string>
        {
            "-hide_banner", "-loglevel", "error",
            "-ss", Math.Max(0, seconds).ToString("0.###", CultureInfo.InvariantCulture),
            "-i", videoPath,
            "-an", "-sn",
            "-frames:v", "1"
        };
        if (crop != null)
            args.AddRange(["-vf", $"crop={crop.Width}:{crop.Height}:{crop.X}:{crop.Y}"]);
        args.AddRange(["-f", "image2pipe", "-vcodec", "png", "pipe:1"]);

        foreach (string a in args)
            psi.ArgumentList.Add(a);

        using var proc = new Process { StartInfo = psi };
        proc.Start();
        using var reg = ct.Register(() => { try { if (!proc.HasExited) proc.Kill(); } catch { } });

        using var ms = new MemoryStream();
        var copyTask = proc.StandardOutput.BaseStream.CopyToAsync(ms, ct);
        var errTask = proc.StandardError.ReadToEndAsync(ct);
        await Task.WhenAll(copyTask, errTask);
        await proc.WaitForExitAsync(ct);

        if (ms.Length < 64) return null;
        ms.Position = 0;

        var bmp = new BitmapImage();
        bmp.BeginInit();
        bmp.CacheOption = BitmapCacheOption.OnLoad;
        bmp.StreamSource = ms;
        bmp.EndInit();
        bmp.Freeze();
        return ScreenCaptureService.NormalizeTo96DpiBgra32(bmp);
    }

    /// <summary>
    /// Exports either a single trimmed segment (fast copy or re-encode) or multiple kept NLE segments
    /// cleanly stitched together (removing deleted middle sections frame-accurately).
    /// </summary>
    public static Task<MediaProcessResult> ExportEditedVideoAsync(
        string verifiedFfmpegPath,
        string inputPath,
        IReadOnlyList<VideoClipSegment> segments,
        bool hasAudio,
        bool fastStreamCopy,
        string outputPath,
        IProgress<double>? progress = null,
        CancellationToken ct = default)
    {
        return ExportEditedVideoAsync(
            verifiedFfmpegPath,
            inputPath,
            new VideoEditExportOptions(segments, hasAudio, fastStreamCopy),
            outputPath,
            progress,
            ct);
    }

    public static async Task<MediaProcessResult> ExportEditedVideoAsync(
        string verifiedFfmpegPath,
        string inputPath,
        VideoEditExportOptions options,
        string outputPath,
        IProgress<double>? progress = null,
        CancellationToken ct = default)
    {
        // Preserve exact user-arranged montage clip order (never re-sort by Start!)
        var valid = options.Segments
            .Where(s => s.End - s.Start >= 0.15)
            .ToList();

        if (valid.Count == 0)
            return new MediaProcessResult(false, null, 0, 0, "NO_SEGMENTS");

        double speed = Math.Clamp(options.Speed, 0.5, 2.0);
        bool hasSpeed = Math.Abs(speed - 1.0) > 0.01;
        bool hasCrop = options.Crop != null;
        string ext = Path.GetExtension(outputPath).ToLowerInvariant();
        bool isGif = ext == ".gif";
        bool isWebm = ext == ".webm";

        // Ultra-fast stream copy is safe ONLY for single-segment cuts without spatial crop, speed change, or mute
        if (valid.Count == 1 && !hasCrop && !hasSpeed && !options.MuteAudio && !isGif && options.FastStreamCopy)
        {
            return await TrimVideoAsync(
                verifiedFfmpegPath, inputPath, valid[0].Start, valid[0].End,
                fastStreamCopy: true, outputPath, progress, ct);
        }

        if (!File.Exists(inputPath))
            return new MediaProcessResult(false, null, 0, 0, "FILE_NOT_FOUND");

        long origBytes = new FileInfo(inputPath).Length;
        double totalDuration = Math.Max(0.2, valid.Sum(s => s.Duration) / speed);
        bool keepAudio = options.HasAudio && !isGif && !options.MuteAudio;

        try
        {
            string? outDir = Path.GetDirectoryName(outputPath);
            if (!string.IsNullOrEmpty(outDir))
                Directory.CreateDirectory(outDir);

            string filterComplex = BuildEditedFilterComplex(valid, options.HasAudio, isGif, options.Crop, speed, options.MuteAudio);
            List<string> BuildArgs(VideoHardwareEncoder encoder)
            {
                var a = new List<string>
                {
                    "-y", "-hide_banner", "-loglevel", "info",
                    "-i", inputPath,
                    "-filter_complex", filterComplex,
                    "-map", "[vout]"
                };

                if (isGif)
                {
                    a.AddRange(["-loop", "0", outputPath]);
                }
                else if (isWebm)
                {
                    if (keepAudio) a.AddRange(["-map", "[aout]"]);
                    else a.Add("-an");
                    a.AddRange(["-c:v", "libvpx", "-b:v", "4M", "-crf", "20", "-deadline", "realtime", "-cpu-used", "5"]);
                    if (keepAudio) a.AddRange(["-c:a", "libopus", "-b:a", "192k"]);
                    a.Add(outputPath);
                }
                else
                {
                    if (keepAudio) a.AddRange(["-map", "[aout]"]);
                    else a.Add("-an");
                    var editProfile = new ResolvedVideoQualityProfile(
                        VideoRateControlMode.QualityVbr,
                        Qp: 18,
                        CpuCrf: 18,
                        TargetBitrateBps: 8_000_000,
                        MaxBitrateBps: 0,
                        MfQuality: 78,
                        Chroma: VideoChromaFormat.Yuv420,
                        ColorRange: VideoColorRange.Full,
                        KeyframeIntervalSeconds: 4,
                        IsLossless: false,
                        IsHighFidelity: false,
                        UseHierarchicalConstQp: true);
                    a.AddRange(VideoRecordingService.BuildVideoCodecArgs(encoder, editProfile, "veryfast"));
                    if (keepAudio) a.AddRange(["-c:a", "aac", "-b:a", "192k"]);
                    a.AddRange(["-movflags", "+faststart", outputPath]);
                }

                return a;
            }

            var resolvedEnc = (!isGif && !isWebm)
                ? VideoRecordingService.ResolveHardwareEncoder(verifiedFfmpegPath, options.HardwareEncoder)
                : VideoHardwareEncoder.Cpu;

            try
            {
                await RunFfmpegWithProgressAsync(verifiedFfmpegPath, BuildArgs(resolvedEnc), totalDuration, progress, ct);
            }
            catch (Exception) when (!ct.IsCancellationRequested && resolvedEnc != VideoHardwareEncoder.Cpu)
            {
                TryDelete(outputPath);
                await RunFfmpegWithProgressAsync(verifiedFfmpegPath, BuildArgs(VideoHardwareEncoder.Cpu), totalDuration, progress, ct);
            }

            if (!File.Exists(outputPath) || new FileInfo(outputPath).Length < 128)
                return new MediaProcessResult(false, null, origBytes, 0, "OUTPUT_EMPTY");

            return new MediaProcessResult(true, outputPath, origBytes, new FileInfo(outputPath).Length);
        }
        catch (OperationCanceledException)
        {
            TryDelete(outputPath);
            return new MediaProcessResult(false, null, origBytes, 0, "CANCELLED");
        }
        catch (Exception ex)
        {
            TryDelete(outputPath);
            return new MediaProcessResult(false, null, origBytes, 0, ex.Message);
        }
    }

    private static async Task RunFfmpegWithProgressAsync(
        string ffmpegPath,
        IReadOnlyList<string> argList,
        double totalDurationSeconds,
        IProgress<double>? progress,
        CancellationToken ct)
    {
        var psi = new ProcessStartInfo
        {
            FileName = ffmpegPath,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardError = true,
            RedirectStandardOutput = true
        };
        foreach (string a in argList)
            psi.ArgumentList.Add(a);

        using var proc = new Process { StartInfo = psi };
        proc.Start();

        using var reg = ct.Register(() =>
        {
            try { if (!proc.HasExited) proc.Kill(); } catch { }
        });

        string? lastErrorLine = null;
        while (true)
        {
            string? line = await proc.StandardError.ReadLineAsync(ct);
            if (line == null) break;

            var tm = TimeRegex().Match(line);
            if (tm.Success && totalDurationSeconds > 0.05)
            {
                int h = int.Parse(tm.Groups[1].Value, CultureInfo.InvariantCulture);
                int min = int.Parse(tm.Groups[2].Value, CultureInfo.InvariantCulture);
                double sec = double.Parse(tm.Groups[3].Value, CultureInfo.InvariantCulture);
                double cur = h * 3600 + min * 60 + sec;
                progress?.Report(Math.Clamp(cur / totalDurationSeconds * 100.0, 0, 99));
            }
            else if (!string.IsNullOrWhiteSpace(line))
            {
                lastErrorLine = line;
            }
        }

        await proc.WaitForExitAsync(ct);
        if (proc.ExitCode != 0)
            throw new InvalidOperationException(lastErrorLine ?? $"FFmpeg exited with code {proc.ExitCode}");

        progress?.Report(100);
    }

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); } catch { }
    }

    [GeneratedRegex(@"Duration:\s*(\d+):(\d+):(\d+(?:\.\d+)?)")]
    private static partial Regex DurationRegex();

    [GeneratedRegex(@"Video:.*?,\s*(\d{2,5})x(\d{2,5})(?:\s|,|\[)")]
    private static partial Regex VideoStreamDimRegex();

    [GeneratedRegex(@"time=(\d+):(\d+):(\d+(?:\.\d+)?)")]
    private static partial Regex TimeRegex();
}
