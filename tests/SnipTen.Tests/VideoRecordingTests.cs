using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using SnipTen.Services;
using Xunit;

namespace SnipTen.Tests;

public sealed class VideoRecordingTests
{
    [Fact]
    public void BuildGdigrabSegmentArgsForcesEvenDimensionsAndSupportsNegativeMonitorOffsets()
    {
        var opts = new VideoRecordingOptions(
            PhysicalLeft: -1920,
            PhysicalTop: 15,
            PhysicalWidth: 1365,  // Odd -> must become 1364 for yuv420p
            PhysicalHeight: 767,  // Odd -> must become 766 for yuv420p
            Format: VideoOutputFormat.Mp4,
            Fps: 60,
            RecordSystemAudio: true,
            RecordMicrophone: false,
            DrawMouseCursor: true,
            OutputFolder: "C:\\Videos",
            FilePrefix: "Recording");

        string args = VideoRecordingService.BuildGdigrabSegmentArgs(opts, "C:\\tmp\\seg_000.mp4");

        Assert.Contains("-offset_x -1920", args);
        Assert.Contains("-offset_y 15", args);
        Assert.Contains("-video_size 1364x766", args);
        Assert.Contains("-framerate 60", args);
        Assert.Contains("-draw_mouse 1", args);
        Assert.Contains("-pix_fmt yuv420p", args);
    }

    [Fact]
    public void BuildGdigrabSegmentArgsCapsGifFramerate()
    {
        var opts = new VideoRecordingOptions(
            0, 0, 800, 600, VideoOutputFormat.Gif, Fps: 60,
            false, false, false, "C:\\Videos", "Recording");

        string args = VideoRecordingService.BuildGdigrabSegmentArgs(opts, "C:\\tmp\\seg.mp4");

        Assert.Contains("-framerate 20", args);
        Assert.Contains("-draw_mouse 0", args);
    }

    [Fact]
    public void ExtractVerifiedAddonZipExtractsFfmpegAndWritesSha256Manifest()
    {
        string tempRoot = Path.Combine(Path.GetTempPath(), $"snipten_addon_test_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempRoot);
        try
        {
            string zipPath = Path.Combine(tempRoot, "addon.zip");
            byte[] fakeBinary = Encoding.UTF8.GetBytes("FAKE_FFMPEG_BINARY_FOR_UNIT_TEST");
            string expectedBinHash = Convert.ToHexString(SHA256.HashData(fakeBinary)).ToLowerInvariant();

            using (var zip = ZipFile.Open(zipPath, ZipArchiveMode.Create))
            {
                var binEntry = zip.CreateEntry("bin/ffmpeg.exe");
                using (var s = binEntry.Open()) s.Write(fakeBinary, 0, fakeBinary.Length);

                var licEntry = zip.CreateEntry("LICENSE.txt");
                using (var sw = new StreamWriter(licEntry.Open())) sw.Write("GPL");
            }

            string zipHash = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(zipPath))).ToLowerInvariant();
            string outDir = Path.Combine(tempRoot, "installed");

            VideoAddonService.ExtractVerifiedAddonZip(zipPath, outDir, "v1.0.7", zipHash);

            string extractedExe = Path.Combine(outDir, "ffmpeg.exe");
            string manifestFile = Path.Combine(outDir, "addon.json");
            Assert.True(File.Exists(extractedExe));
            Assert.True(File.Exists(Path.Combine(outDir, "LICENSE.ffmpeg.txt")));
            Assert.True(File.Exists(manifestFile));

            var manifest = JsonSerializer.Deserialize<VideoAddonManifest>(File.ReadAllText(manifestFile));
            Assert.NotNull(manifest);
            Assert.Equal("v1.0.7", manifest!.Version);
            Assert.Equal(expectedBinHash, manifest.FfmpegSha256);
            Assert.Equal(zipHash, manifest.ZipSha256);
            Assert.True(UpdateService.VerifyFileSha256(extractedExe, manifest.FfmpegSha256));
        }
        finally
        {
            try { Directory.Delete(tempRoot, recursive: true); } catch { }
        }
    }

    [Fact]
    public void EnsureAdminOnlyDirectoryRejectsFileSquatting()
    {
        string tempFile = Path.Combine(Path.GetTempPath(), $"snipten_squat_{Guid.NewGuid():N}.tmp");
        try
        {
            File.WriteAllText(tempFile, "squat");
            Assert.Throws<IOException>(() => UpdateService.EnsureAdminOnlyDirectory(tempFile));
        }
        finally
        {
            if (File.Exists(tempFile)) File.Delete(tempFile);
        }
    }

    [Fact]
    public void BuildGdigrabSegmentArgsAppliesQualityAndCpuPreset()
    {
        var ultraFast = new VideoRecordingOptions(
            0, 0, 1920, 1080, VideoOutputFormat.Mp4, 60,
            true, false, true, "C:\\Videos", "Rec",
            Quality: VideoQuality.Ultra, Preset: VideoEncoderPreset.Ultrafast);
        string args1 = VideoRecordingService.BuildGdigrabSegmentArgs(ultraFast, "C:\\tmp\\s1.mp4");
        Assert.Contains("-crf 14", args1);
        Assert.Contains("-preset ultrafast", args1);

        var lowFast = new VideoRecordingOptions(
            0, 0, 1920, 1080, VideoOutputFormat.Mp4, 30,
            true, false, true, "C:\\Videos", "Rec",
            Quality: VideoQuality.Low, Preset: VideoEncoderPreset.Fast);
        string args2 = VideoRecordingService.BuildGdigrabSegmentArgs(lowFast, "C:\\tmp\\s2.mp4");
        Assert.Contains("-crf 28", args2);
        Assert.Contains("-preset fast", args2);
    }

    [Fact]
    public void SettingsServicePreservesAllUserSettingsAndRecoversFromBackup()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"snipten_cfg_test_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        string cfgPath = Path.Combine(tempDir, "settings.json");
        try
        {
            var svc = new SettingsService(cfgPath);
            var s = svc.Current;
            s.Language = "de";
            s.ShowMagnifierLoupe = false;
            s.ToastDurationSeconds = 8;
            s.StartWithWindows = true;
            s.SettingsWindowLeft = 240;
            s.SettingsWindowTop = 180;
            s.SettingsWindowWidth = 820;
            s.SettingsWindowHeight = 660;
            s.VideoCaptureMode = VideoCaptureMode.ActiveMonitor;
            s.VideoStartDelaySeconds = 3;
            s.VideoSaveFolder = @"D:\MyVideos";
            s.VideoQuality = VideoQuality.Ultra;
            s.VideoEncoderPreset = VideoEncoderPreset.Ultrafast;
            s.VideoAudioBitrateKbps = 256;
            s.VideoShowRecordingFrame = false;
            s.VideoCopyToClipboard = false;
            s.VideoShowToast = false;
            s.CustomCaptureHotkey = new Models.HotkeyBinding { Ctrl = true, Shift = true, VirtualKey = 0x46 };
            svc.Save();
            // Second save creates .bak backup
            svc.SaveBoundsOnly();

            // Reload normally -> every single setting must match
            var reloaded = new SettingsService(cfgPath).Current;
            Assert.Equal("de", reloaded.Language);
            Assert.False(reloaded.ShowMagnifierLoupe);
            Assert.Equal(8, reloaded.ToastDurationSeconds);
            Assert.True(reloaded.StartWithWindows);
            Assert.Equal(240, reloaded.SettingsWindowLeft);
            Assert.Equal(180, reloaded.SettingsWindowTop);
            Assert.Equal(820, reloaded.SettingsWindowWidth);
            Assert.Equal(660, reloaded.SettingsWindowHeight);
            Assert.Equal(VideoCaptureMode.ActiveMonitor, reloaded.VideoCaptureMode);
            Assert.Equal(3, reloaded.VideoStartDelaySeconds);
            Assert.Equal(@"D:\MyVideos", reloaded.VideoSaveFolder);
            Assert.Equal(VideoQuality.Ultra, reloaded.VideoQuality);
            Assert.Equal(VideoEncoderPreset.Ultrafast, reloaded.VideoEncoderPreset);
            Assert.Equal(256, reloaded.VideoAudioBitrateKbps);
            Assert.False(reloaded.VideoShowRecordingFrame);
            Assert.False(reloaded.VideoCopyToClipboard);
            Assert.False(reloaded.VideoShowToast);
            Assert.Equal(0x46, reloaded.CustomCaptureHotkey!.VirtualKey);

            // Simulate truncated settings.json (e.g. abrupt kill during update) -> must recover from .bak!
            File.WriteAllText(cfgPath, "{ \"Language\": ");
            var recovered = new SettingsService(cfgPath).Current;
            Assert.Equal("de", recovered.Language);
            Assert.Equal(240, recovered.SettingsWindowLeft);
            Assert.Equal(VideoCaptureMode.ActiveMonitor, recovered.VideoCaptureMode);
            Assert.Equal(@"D:\MyVideos", recovered.VideoSaveFolder);
        }
        finally
        {
            try { Directory.Delete(tempDir, recursive: true); } catch { }
        }
    }

    [Fact]
    public void SettingsServiceMigratesLegacyV106JsonWithoutResettingExistingFields()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"snipten_mig_test_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        string cfgPath = Path.Combine(tempDir, "settings.json");
        try
        {
            // Minimal v1.0.6 JSON without any v1.0.8 video/settings-bounds fields
            File.WriteAllText(cfgPath, """
            {
              "Language": "ru",
              "ShowMagnifierLoupe": false,
              "PostCaptureBehavior": 1,
              "ToastDurationSeconds": 3,
              "StartWithWindows": true,
              "AutoSaveFolder": "C:\\Users\\Test\\Shots",
              "CustomCaptureHotkey": { "VirtualKey": 70, "Ctrl": true, "Shift": true, "Alt": false, "Win": false }
            }
            """);

            var loaded = new SettingsService(cfgPath).Current;
            Assert.Equal("ru", loaded.Language);
            Assert.False(loaded.ShowMagnifierLoupe);
            Assert.Equal(Models.PostCaptureBehavior.QuietToast, loaded.PostCaptureBehavior);
            Assert.Equal(3, loaded.ToastDurationSeconds);
            Assert.True(loaded.StartWithWindows);
            Assert.Equal(@"C:\Users\Test\Shots", loaded.AutoSaveFolder);
            Assert.Equal(70, loaded.CustomCaptureHotkey!.VirtualKey);
            // New v1.0.8 defaults populated cleanly
            Assert.False(string.IsNullOrWhiteSpace(loaded.VideoSaveFolder));
            Assert.Equal(VideoQuality.High, loaded.VideoQuality);
            Assert.Equal(VideoCaptureMode.SelectRegion, loaded.VideoCaptureMode);
        }
        finally
        {
            try { Directory.Delete(tempDir, recursive: true); } catch { }
        }
    }

    [Fact]
    public void SecurityUrlAndFileValidatorsBlockDangerousInputs()
    {
        Assert.True(UpdateService.IsTrustedGitHubDownloadUrl("https://github.com/mozrg/SnipTen/releases/download/v1.0.9/SnipTenSetup.exe"));
        Assert.True(UpdateService.IsTrustedGitHubDownloadUrl("https://objects.githubusercontent.com/some/asset"));
        Assert.False(UpdateService.IsTrustedGitHubDownloadUrl("http://github.com/mozrg/SnipTen/releases/download/v1.0.9/SnipTenSetup.exe"));
        Assert.False(UpdateService.IsTrustedGitHubDownloadUrl("https://evil.example.com/SnipTenSetup.exe"));

        Assert.True(UpdateService.IsSafeExternalActionUrl("https://example.com/page"));
        Assert.True(UpdateService.IsSafeExternalActionUrl("mailto:user@example.com"));
        Assert.False(UpdateService.IsSafeExternalActionUrl("file:///C:/Windows/System32/cmd.exe"));
        Assert.False(UpdateService.IsSafeExternalActionUrl("ms-msdt:/id"));
        Assert.False(UpdateService.IsSafeExternalActionUrl(@"\\evil\share\payload.exe"));
    }

    [Fact]
    public void ExtractVerifiedAddonZipRejectsTamperedFfmpegWhenPinnedHashRequired()
    {
        string tempRoot = Path.Combine(Path.GetTempPath(), $"snipten_pin_test_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempRoot);
        try
        {
            string zipPath = Path.Combine(tempRoot, "tampered.zip");
            using (var zip = ZipFile.Open(zipPath, ZipArchiveMode.Create))
            {
                var binEntry = zip.CreateEntry("ffmpeg.exe");
                using var sw = new StreamWriter(binEntry.Open());
                sw.Write("MALICIOUS_PAYLOAD");
            }
            string zipHash = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(zipPath))).ToLowerInvariant();
            string outDir = Path.Combine(tempRoot, "out");

            Assert.Throws<UpdateVerificationException>(() =>
                VideoAddonService.ExtractVerifiedAddonZip(zipPath, outDir, "v1.0.9", zipHash, VideoAddonService.PinnedFfmpegExeSha256));
            Assert.False(File.Exists(Path.Combine(outDir, "ffmpeg.exe")));
        }
        finally
        {
            try { Directory.Delete(tempRoot, recursive: true); } catch { }
        }
    }

    [Fact]
    public void BuildDdagrabSegmentArgListUsesExpectedFilterAndEvenDimensions()
    {
        var opts = new VideoRecordingOptions(
            100, 50, 1281, 721, VideoOutputFormat.Mp4, 60,
            true, false, true, "C:\\Videos", "Rec",
            Quality: VideoQuality.High, Preset: VideoEncoderPreset.Veryfast, Backend: VideoCaptureBackend.DdaGrab);

        var args = VideoRecordingService.BuildDdagrabSegmentArgList(opts, outputIdx: 0, localOffsetX: 100, localOffsetY: 50, "C:\\tmp\\seg.mp4");
        string joined = string.Join(" ", args);

        Assert.Contains("ddagrab=output_idx=0:framerate=60:draw_mouse=1:offset_x=100:offset_y=50:video_size=1280x720", joined);
        Assert.Contains("hwdownload,format=bgra,format=yuv420p", joined);
        Assert.Contains("-crf 18", joined);
    }

    [Fact]
    public void CaptureHistoryServicePersistsAndPrunesDeletedFiles()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"snipten_hist_test_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        string histPath = Path.Combine(tempDir, "history.json");
        string imgFile = Path.Combine(tempDir, "shot1.png");
        string vidFile = Path.Combine(tempDir, "rec1.mp4");
        try
        {
            File.WriteAllBytes(imgFile, [1, 2, 3, 4]);
            File.WriteAllBytes(vidFile, [5, 6, 7, 8, 9]);

            var svc = new CaptureHistoryService(histPath);
            svc.RecordImage(imgFile, 1920, 1080);
            svc.RecordVideo(vidFile, TimeSpan.FromSeconds(12.5), 1280, 720);

            var reloaded = new CaptureHistoryService(histPath).GetEntries();
            Assert.Equal(2, reloaded.Count);
            Assert.True(reloaded[0].IsVideo);
            Assert.Equal(vidFile, reloaded[0].FilePath);
            Assert.False(reloaded[1].IsVideo);

            File.Delete(imgFile);
            var afterDelete = new CaptureHistoryService(histPath).GetEntries(onlyExisting: true);
            Assert.Single(afterDelete);
            Assert.Equal(vidFile, afterDelete[0].FilePath);
        }
        finally
        {
            try { Directory.Delete(tempDir, recursive: true); } catch { }
        }
    }

    [Fact]
    public async Task CompressImageToTargetSizeFitsUnderTargetLimit()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"snipten_cmp_test_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        string outFile = Path.Combine(tempDir, "out.jpg");
        try
        {
            // Create a noisy 1600x900 BGRA bitmap that is large as PNG/high-quality JPEG
            int w = 1600, h = 900;
            byte[] pixels = new byte[w * h * 4];
            new Random(42).NextBytes(pixels);
            for (int i = 3; i < pixels.Length; i += 4) pixels[i] = 255;

            var bmp = System.Windows.Media.Imaging.BitmapSource.Create(
                w, h, 96, 96, System.Windows.Media.PixelFormats.Bgra32, null, pixels, w * 4);
            bmp.Freeze();

            long limitBytes = 120 * 1024; // 120 KB strict limit
            var res = await MediaCompressionService.CompressImageToTargetSizeAsync(bmp, null, limitBytes, outFile);

            Assert.True(res.Success);
            Assert.True(File.Exists(outFile));
            Assert.True(res.OutputBytes <= limitBytes, $"Expected <= {limitBytes}, got {res.OutputBytes}");
        }
        finally
        {
            try { Directory.Delete(tempDir, recursive: true); } catch { }
        }
    }
}
