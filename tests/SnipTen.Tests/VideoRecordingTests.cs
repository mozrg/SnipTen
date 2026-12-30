using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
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
        Assert.Contains("-crf 15", args1);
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
            s.VideoCaptureMode = VideoCaptureMode.Display;
            s.VideoTargetDisplay = "ALL";
            s.VideoTargetWindowProcess = "notepad";
            s.VideoTargetWindowTitle = "Notes";
            s.VideoMicrophoneDeviceId = "{0.0.1.00000000}.{test-mic-id}";
            s.VideoKeystrokePosition = KeystrokeOverlayPosition.TopRight;
            s.VideoShowStartToast = false;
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
            Assert.Equal(VideoCaptureMode.Display, reloaded.VideoCaptureMode);
            Assert.Equal("ALL", reloaded.VideoTargetDisplay);
            Assert.Equal("notepad", reloaded.VideoTargetWindowProcess);
            Assert.Equal("Notes", reloaded.VideoTargetWindowTitle);
            Assert.Equal("{0.0.1.00000000}.{test-mic-id}", reloaded.VideoMicrophoneDeviceId);
            Assert.Equal(KeystrokeOverlayPosition.TopRight, reloaded.VideoKeystrokePosition);
            Assert.False(reloaded.VideoShowStartToast);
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
            Assert.Equal(VideoCaptureMode.Display, recovered.VideoCaptureMode);
            Assert.Equal("ALL", recovered.VideoTargetDisplay);
            Assert.Equal(KeystrokeOverlayPosition.TopRight, recovered.VideoKeystrokePosition);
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
        Assert.Contains("hwdownload,format=bgra,zscale=matrix=709:range=full,setparams=colorspace=bt709:color_primaries=bt709:color_trc=bt709:range=full,format=yuv420p", joined);
        Assert.Contains("-crf 18", joined);
        Assert.Contains("-x264-params chroma-qp-offset=-4:aq-mode=2", joined);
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

    [Fact]
    public void SettingsServiceMigratesLegacyV109AllMonitorsAndPrimaryMonitorToDisplayMode()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"snipten_v1010_mig_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            string cfgAll = Path.Combine(tempDir, "all.json");
            File.WriteAllText(cfgAll, "{ \"VideoCaptureMode\": 3 }");
            var loadedAll = new SettingsService(cfgAll).Current;
            Assert.Equal(VideoCaptureMode.Display, loadedAll.VideoCaptureMode);
            Assert.Equal("ALL", loadedAll.VideoTargetDisplay);

            string cfgPrimary = Path.Combine(tempDir, "primary.json");
            File.WriteAllText(cfgPrimary, "{ \"VideoCaptureMode\": 2 }");
            var loadedPrimary = new SettingsService(cfgPrimary).Current;
            Assert.Equal(VideoCaptureMode.Display, loadedPrimary.VideoCaptureMode);
            Assert.Equal("", loadedPrimary.VideoTargetDisplay);

            string cfgWindow = Path.Combine(tempDir, "window.json");
            File.WriteAllText(cfgWindow, "{ \"VideoCaptureMode\": 4, \"VideoTargetWindowProcess\": \"code\" }");
            var loadedWindow = new SettingsService(cfgWindow).Current;
            Assert.Equal(VideoCaptureMode.Window, loadedWindow.VideoCaptureMode);
            Assert.Equal("code", loadedWindow.VideoTargetWindowProcess);
        }
        finally
        {
            try { Directory.Delete(tempDir, recursive: true); } catch { }
        }
    }

    [Theory]
    [InlineData(KeystrokeOverlayPosition.BottomLeft, ",1,")]
    [InlineData(KeystrokeOverlayPosition.BottomCenter, ",2,")]
    [InlineData(KeystrokeOverlayPosition.BottomRight, ",3,")]
    [InlineData(KeystrokeOverlayPosition.TopLeft, ",7,")]
    [InlineData(KeystrokeOverlayPosition.TopCenter, ",8,")]
    [InlineData(KeystrokeOverlayPosition.TopRight, ",9,")]
    public void BuildKeystrokesAssContentMapsAllSixScreenPositionsAndEscapesSpecialChars(
        KeystrokeOverlayPosition pos, string expectedAlignmentToken)
    {
        var events = new List<RecordedKeystrokeEvent>
        {
            new(0.25, 1.50, "Ctrl + Shift + {A}\\B"),
            new(1.50, 2.85, "Enter")
        };

        string ass = VideoRecordingService.BuildKeystrokesAssContent(events, 1920, 1080, pos);

        Assert.Contains("PlayResX: 1920", ass);
        Assert.Contains("PlayResY: 1080", ass);
        Assert.Contains(expectedAlignmentToken, ass);
        Assert.Contains(@"Dialogue: 0,0:00:00.25,0:00:01.50,KeyBadge,,0,0,0,,{\fad(75,190)}\hCtrl + Shift + \{A\}\\B\h", ass);
        Assert.Contains(@"Dialogue: 0,0:00:01.50,0:00:02.85,KeyBadge,,0,0,0,,{\fad(75,190)}\hEnter\h", ass);

        string escapedPath = VideoRecordingService.EscapeFfmpegFilterPath(@"C:\Users\Test's\keystrokes.ass");
        Assert.Equal(@"C\:/Users/Test\'s/keystrokes.ass", escapedPath);
    }

    [Fact]
    public void DeviceAndMonitorEnumeratorsRunSafely()
    {
        var monitors = ScreenCaptureService.ListDisplayMonitors();
        Assert.NotEmpty(monitors);
        Assert.True(monitors[0].IsPrimary);
        Assert.True(monitors[0].PhysicalBounds.Width >= 320);
        Assert.True(monitors[0].PhysicalBounds.Height >= 240);

        var mics = WasapiAudioRecorder.ListCaptureMicrophones();
        Assert.NotNull(mics);
    }

    [Fact]
    public async Task FfmpegBurnsKeystrokesAssIntoMp4CleanlyWhenAddonInstalled()
    {
        if (!VideoAddonService.VerifyInstalledBinaryIntegrity(out string ffmpegPath))
            return; // Skip gracefully on CI runners without local FFmpeg addon

        string tempDir = Path.Combine(Path.GetTempPath(), $"snipten_ass_test_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            string assPath = Path.Combine(tempDir, "keystrokes.ass");
            string outMp4 = Path.Combine(tempDir, "burned.mp4");
            string assContent = VideoRecordingService.BuildKeystrokesAssContent(
                [new RecordedKeystrokeEvent(0.05, 0.90, "Ctrl + Shift + V")],
                640, 360, KeystrokeOverlayPosition.BottomRight);
            await File.WriteAllTextAsync(assPath, assContent, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));

            string filter = $"ass='{VideoRecordingService.EscapeFfmpegFilterPath(assPath)}'";
            var psi = new System.Diagnostics.ProcessStartInfo
            {
                FileName = ffmpegPath,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardError = true
            };
            foreach (string a in new[]
            {
                "-y", "-hide_banner", "-loglevel", "error",
                "-f", "lavfi", "-i", "color=c=#181A24:s=640x360:d=1:r=24",
                "-vf", filter,
                "-c:v", "libx264", "-preset", "ultrafast", "-pix_fmt", "yuv420p",
                outMp4
            })
            {
                psi.ArgumentList.Add(a);
            }

            using var proc = System.Diagnostics.Process.Start(psi)!;
            string err = await proc.StandardError.ReadToEndAsync();
            await proc.WaitForExitAsync();

            Assert.True(proc.ExitCode == 0, $"FFmpeg ASS burn-in failed ({proc.ExitCode}): {err}");
            Assert.True(File.Exists(outMp4));
            Assert.True(new FileInfo(outMp4).Length > 1024);

            // Also verify filmstrip thumbnail extraction for the NLE video trimmer
            var thumbs = await MediaCompressionService.ExtractTimelineThumbnailsAsync(ffmpegPath, outMp4, 1.0, frameCount: 6);
            Assert.NotEmpty(thumbs);
        }
        finally
        {
            try { Directory.Delete(tempDir, recursive: true); } catch { }
        }
    }

    [Fact]
    public void BuildKeystrokesAssContentSupportsCustomNormalizedScreenPosition()
    {
        var events = new List<RecordedKeystrokeEvent> { new(0.1, 1.4, "Ctrl + C") };
        string ass = VideoRecordingService.BuildKeystrokesAssContent(
            events, 1920, 1080, KeystrokeOverlayPosition.Custom, customX: 0.75, customY: 0.25);

        // 1920 * 0.75 = 1440, 1080 * 0.25 = 270
        Assert.Contains(@"{\an5\pos(1440,270)\fad(75,190)}", ass);
    }

    [Fact]
    public void NudgeSelectionRectMovesAndResizesByExactSinglePixelsWithinBounds()
    {
        var r = new System.Windows.Int32Rect(100, 200, 300, 150);

        // Move by 1px
        var moved = ImageExportService.NudgeSelectionRect(r, 1920, 1080, dx: 1, dy: -1, resize: false);
        Assert.Equal(new System.Windows.Int32Rect(101, 199, 300, 150), moved);

        // Shift+Arrow resize right/bottom by 1px
        var resized = ImageExportService.NudgeSelectionRect(r, 1920, 1080, dx: -1, dy: 1, resize: true);
        Assert.Equal(new System.Windows.Int32Rect(100, 200, 299, 151), resized);

        // Ctrl+Shift+Arrow adjust top/left edge by 1px (right/bottom stays anchored)
        var topLeft = ImageExportService.NudgeSelectionRect(r, 1920, 1080, dx: 1, dy: -1, resize: true, topLeftEdge: true);
        Assert.Equal(new System.Windows.Int32Rect(101, 199, 299, 151), topLeft);

        // Clamps safely at screen boundary
        var atEdge = ImageExportService.NudgeSelectionRect(new System.Windows.Int32Rect(0, 0, 100, 100), 1920, 1080, dx: -5, dy: -5, resize: false);
        Assert.Equal(0, atEdge.X);
        Assert.Equal(0, atEdge.Y);
    }

    [Fact]
    public void MagnifierCalloutAnnotationRendersAndHitTestsCleanly()
    {
        int w = 400, h = 300;
        byte[] px = new byte[w * h * 4];
        for (int i = 0; i < px.Length; i += 4) { px[i] = 40; px[i + 1] = 80; px[i + 2] = 180; px[i + 3] = 255; }
        var bmp = System.Windows.Media.Imaging.BitmapSource.Create(w, h, 96, 96, System.Windows.Media.PixelFormats.Bgra32, null, px, w * 4);
        bmp.Freeze();

        var mag = new Models.MagnifierCalloutAnnotation
        {
            SourceCenter = new System.Windows.Point(80, 90),
            CalloutCenter = new System.Windows.Point(260, 150),
            CalloutRadius = 70,
            ZoomFactor = 2.5
        };

        Assert.True(mag.HitTest(new System.Windows.Point(80, 90), 8));
        Assert.True(mag.HitTest(new System.Windows.Point(260, 150), 8));
        Assert.False(mag.HitTest(new System.Windows.Point(390, 290), 4));

        var clone = (Models.MagnifierCalloutAnnotation)mag.Clone();
        clone.Translate(10, -5);
        Assert.Equal(90, clone.SourceCenter.X);
        Assert.Equal(270, clone.CalloutCenter.X);

        var rendered = ImageExportService.RenderComposite(bmp, [mag]);
        Assert.Equal(w, rendered.PixelWidth);
        Assert.Equal(h, rendered.PixelHeight);
    }

    [Fact]
    public void FfmpegVideoPlayerComputesEvenAspectPreservingHdDimensions()
    {
        Assert.Equal((1280, 720), FfmpegVideoPlayer.ComputePreviewDimensions(1920, 1080));
        Assert.Equal((1280, 720), FfmpegVideoPlayer.ComputePreviewDimensions(2560, 1440));
        Assert.Equal((800, 600), FfmpegVideoPlayer.ComputePreviewDimensions(800, 600));
        Assert.Equal((640, 480), FfmpegVideoPlayer.ComputePreviewDimensions(641, 481));
    }

    [Fact]
    public void BuildMultiSegmentFilterComplexGeneratesValidConcatGraphForVideoAudioAndGif()
    {
        var segs = new List<VideoClipSegment> { new(0.5, 2.0), new(4.0, 6.5) };

        string av = MediaCompressionService.BuildMultiSegmentFilterComplex(segs, hasAudio: true, isGif: false);
        Assert.Contains("[0:v]trim=start=0.5:end=2,setpts=PTS-STARTPTS[v0];", av);
        Assert.Contains("[0:a]atrim=start=0.5:end=2,asetpts=PTS-STARTPTS[a0];", av);
        Assert.Contains("[v0][a0][v1][a1]concat=n=2:v=1:a=1[vout][aout]", av);

        string gif = MediaCompressionService.BuildMultiSegmentFilterComplex(segs, hasAudio: false, isGif: true);
        Assert.Contains("concat=n=2:v=1:a=0[vcat];", gif);
        Assert.Contains("paletteuse=", gif);
    }

    [Fact]
    public async Task ExportEditedVideoAsyncStitchesMultipleKeptSegmentsCuttingOutMiddle()
    {
        if (!VideoAddonService.VerifyInstalledBinaryIntegrity(out string ffmpegPath))
            return;

        string tempDir = Path.Combine(Path.GetTempPath(), $"snipten_multicut_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            string srcMp4 = Path.Combine(tempDir, "src.mp4");
            string outMp4 = Path.Combine(tempDir, "cut.mp4");

            // Create a 3.0s test clip with video + sine audio
            var psi = new System.Diagnostics.ProcessStartInfo
            {
                FileName = ffmpegPath,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardError = true
            };
            foreach (string a in new[]
            {
                "-y", "-hide_banner", "-loglevel", "error",
                "-f", "lavfi", "-i", "testsrc2=s=320x240:r=24:d=3",
                "-f", "lavfi", "-i", "sine=frequency=440:duration=3",
                "-c:v", "libx264", "-preset", "ultrafast", "-pix_fmt", "yuv420p",
                "-c:a", "aac", "-shortest", srcMp4
            })
            {
                psi.ArgumentList.Add(a);
            }
            using (var p = System.Diagnostics.Process.Start(psi)!)
            {
                await p.WaitForExitAsync();
                Assert.Equal(0, p.ExitCode);
            }

            // Cut out the middle [0.8..2.0], keeping [0.0..0.8] + [2.0..3.0] => ~1.8s final clip!
            var kept = new List<VideoClipSegment> { new(0.0, 0.8), new(2.0, 3.0) };
            var res = await MediaCompressionService.ExportEditedVideoAsync(
                ffmpegPath, srcMp4, kept, hasAudio: true, fastStreamCopy: true, outMp4);

            Assert.True(res.Success, res.ErrorMessage);
            Assert.True(File.Exists(outMp4));
            var info = await MediaCompressionService.ProbeVideoInfoAsync(ffmpegPath, outMp4);
            Assert.True(info.HasAudio);
            Assert.InRange(info.DurationSeconds, 1.4, 2.2);
        }
        finally
        {
            try { Directory.Delete(tempDir, recursive: true); } catch { }
        }
    }

    [Fact]
    public void ToastDurationZeroDisablesNotificationsAndPersistsWithoutClampingToThree()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"snipten_toast0_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        string cfgPath = Path.Combine(tempDir, "settings.json");
        try
        {
            var svc = new SettingsService(cfgPath);
            svc.Current.ToastDurationSeconds = 0;
            svc.Save();

            var reloaded = new SettingsService(cfgPath).Current;
            Assert.Equal(0, reloaded.ToastDurationSeconds);

            svc.Current.ToastDurationSeconds = 45;
            svc.Save();
            Assert.Equal(45, new SettingsService(cfgPath).Current.ToastDurationSeconds);

            var s = new Models.AppSettings { ToastDurationSeconds = 999 };
            s.EnsureDefaultsValid();
            Assert.Equal(120, s.ToastDurationSeconds);
        }
        finally
        {
            try { Directory.Delete(tempDir, recursive: true); } catch { }
        }
    }

    [Fact]
    public void TrayCustomizationSettingsPersistAndResetCleanly()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"snipten_tray_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        string cfgPath = Path.Combine(tempDir, "settings.json");
        try
        {
            var svc = new SettingsService(cfgPath);
            var s = svc.Current;
            s.TrayLeftClickAction = Models.TrayLeftClickAction.OpenMenu;
            s.TrayShowHeader = false;
            s.TrayCompactMode = true;
            s.TrayShowRuler = false;
            s.TrayShowQrScan = false;
            s.TrayShowDelay3 = false;
            s.TrayShowDelay5 = false;
            s.TrayShowRestartAdmin = false;
            svc.Save();

            var reloaded = new SettingsService(cfgPath).Current;
            Assert.Equal(Models.TrayLeftClickAction.OpenMenu, reloaded.TrayLeftClickAction);
            Assert.False(reloaded.TrayShowHeader);
            Assert.True(reloaded.TrayCompactMode);
            Assert.False(reloaded.TrayShowRuler);
            Assert.False(reloaded.TrayShowQrScan);
            Assert.False(reloaded.TrayShowDelay3);
            Assert.False(reloaded.TrayShowDelay5);
            Assert.False(reloaded.TrayShowRestartAdmin);
            Assert.True(reloaded.TrayShowNewSnip);

            reloaded.ResetTrayToDefault();
            Assert.Equal(Models.TrayLeftClickAction.NewSnip, reloaded.TrayLeftClickAction);
            Assert.True(reloaded.TrayShowHeader);
            Assert.False(reloaded.TrayCompactMode);
            Assert.True(reloaded.TrayShowRuler);
            Assert.True(reloaded.TrayShowDelay5);
            Assert.True(reloaded.TrayShowScrolling);
        }
        finally
        {
            try { Directory.Delete(tempDir, recursive: true); } catch { }
        }
    }

    [Fact]
    public void VideoCropAndSpeedAndMuteFilterComplexBuildsAccurately()
    {
        var crop = VideoCropRect.ClampToEven(101, 51, 801, 451, 1920, 1080);
        Assert.NotNull(crop);
        Assert.Equal(0, crop!.X % 2);
        Assert.Equal(0, crop.Y % 2);
        Assert.Equal(0, crop.Width % 2);
        Assert.Equal(0, crop.Height % 2);

        // Full-frame crop returns null so fast stream-copy remains eligible
        Assert.Null(VideoCropRect.ClampToEven(0, 0, 1920, 1080, 1920, 1080));

        // Single segment + crop + 2x speed + mute
        var single = MediaCompressionService.BuildEditedFilterComplex(
            [new VideoClipSegment(1.0, 5.0)],
            hasAudio: true, isGif: false, crop: crop, speed: 2.0, muteAudio: true);
        Assert.Contains($"crop={crop.Width}:{crop.Height}:{crop.X}:{crop.Y}", single);
        Assert.Contains("setpts=PTS/2", single);
        Assert.DoesNotContain("[aout]", single);
        Assert.DoesNotContain("atempo=", single);

        // Multi-segment + 0.5x speed + audio kept
        var multi = MediaCompressionService.BuildEditedFilterComplex(
            [new VideoClipSegment(0, 2.0), new VideoClipSegment(4.0, 7.0)],
            hasAudio: true, isGif: false, crop: crop, speed: 0.5, muteAudio: false);
        Assert.Contains("concat=n=2:v=1:a=1[vout][aout]", multi);
        Assert.Contains("atempo=0.5", multi);
        Assert.Contains("setpts=PTS/0.5", multi);
    }

    [Fact]
    public void ScrollingCaptureStitchesOverlappingFramesAndHandlesStickyHeaders()
    {
        // Build a synthetic 160x320 scrolling document with unique per-row gradient/stripe texture
        const int w = 160;
        const int docH = 320;
        const int frameH = 160;
        const int scrollShift = 64;
        int stride = w * 4;

        byte[] doc = new byte[stride * docH];
        for (int y = 0; y < docH; y++)
        {
            for (int x = 0; x < w; x++)
            {
                int idx = y * stride + x * 4;
                doc[idx] = (byte)((y * 7 + x * 3) % 251);
                doc[idx + 1] = (byte)((y * 13 + (x / 4) * 17) % 241);
                doc[idx + 2] = (byte)(((y / 5) * 37 + x * 5) % 233);
                doc[idx + 3] = 255;
            }
        }

        static BitmapSource SliceFrame(byte[] fullDoc, int width, int startY, int height, bool stickyHeader)
        {
            int st = width * 4;
            byte[] buf = new byte[st * height];
            Buffer.BlockCopy(fullDoc, startY * st, buf, 0, st * height);
            if (stickyHeader)
            {
                // Paint fixed 24px sticky top navbar identically on every frame
                for (int y = 0; y < 24; y++)
                    for (int x = 0; x < width; x++)
                    {
                        int i = y * st + x * 4;
                        buf[i] = 40; buf[i + 1] = 44; buf[i + 2] = 52; buf[i + 3] = 255;
                    }
            }
            var wb = new WriteableBitmap(width, height, 96, 96, PixelFormats.Bgra32, null);
            wb.WritePixels(new Int32Rect(0, 0, width, height), buf, st, 0);
            wb.Freeze();
            return wb;
        }

        // Plain scrolling document (3 frames shifted by 64px each -> 160 + 64 + 64 = 288px)
        var f1 = SliceFrame(doc, w, 0, frameH, stickyHeader: false);
        var f2 = SliceFrame(doc, w, scrollShift, frameH, stickyHeader: false);
        var f3 = SliceFrame(doc, w, scrollShift * 2, frameH, stickyHeader: false);
        var f3Dup = SliceFrame(doc, w, scrollShift * 2, frameH, stickyHeader: false);

        var stitched = ScrollingCaptureService.StitchFrames([f1, f2, f3, f3Dup]);
        Assert.Equal(w, stitched.PixelWidth);
        Assert.Equal(frameH + scrollShift * 2, stitched.PixelHeight);

        // Sticky-header scrolling document (24px fixed bar at top of both frames)
        var sh1 = SliceFrame(doc, w, 0, frameH, stickyHeader: true);
        var sh2 = SliceFrame(doc, w, scrollShift, frameH, stickyHeader: true);
        var stitchedSticky = ScrollingCaptureService.StitchFrames([sh1, sh2]);
        Assert.Equal(frameH + scrollShift, stitchedSticky.PixelHeight);
    }

    [Fact]
    public void SpotlightDimsOutsideWhilePreservingBrightCutout()
    {
        const int w = 120, h = 100;
        var white = new WriteableBitmap(w, h, 96, 96, PixelFormats.Bgra32, null);
        byte[] fill = new byte[w * h * 4];
        Array.Fill(fill, (byte)255);
        white.WritePixels(new Int32Rect(0, 0, w, h), fill, w * 4, 0);
        white.Freeze();

        var sp = new Models.SpotlightAnnotation
        {
            Start = new System.Windows.Point(40, 30),
            End = new System.Windows.Point(80, 70),
            DimOpacity = 0.70,
            BorderColor = Colors.DeepSkyBlue
        };

        var rendered = ImageExportService.RenderComposite(white, [sp]);
        byte[] outPx = new byte[w * h * 4];
        rendered.CopyPixels(outPx, w * 4, 0);

        // Inside spotlight center (60, 50) must stay pure bright white
        int insideIdx = (50 * w + 60) * 4;
        Assert.True(outPx[insideIdx] > 245 && outPx[insideIdx + 1] > 245 && outPx[insideIdx + 2] > 245);

        // Outside spotlight (10, 10) must be visibly darkened
        int outsideIdx = (10 * w + 10) * 4;
        Assert.True(outPx[outsideIdx] < 110 && outPx[outsideIdx + 1] < 110 && outPx[outsideIdx + 2] < 110);
    }

    [Fact]
    public void ImageCollageStitchesRightAndBottomCleanly()
    {
        static BitmapSource Solid(int w, int h, byte r, byte g, byte b)
        {
            var wb = new WriteableBitmap(w, h, 96, 96, PixelFormats.Bgra32, null);
            byte[] buf = new byte[w * h * 4];
            for (int i = 0; i < buf.Length; i += 4) { buf[i] = b; buf[i + 1] = g; buf[i + 2] = r; buf[i + 3] = 255; }
            wb.WritePixels(new Int32Rect(0, 0, w, h), buf, w * 4, 0);
            wb.Freeze();
            return wb;
        }

        var a = Solid(100, 80, 220, 40, 40);
        var b = Solid(140, 60, 40, 120, 230);

        var right = ImageCollageService.Stitch(a, b, Models.StitchDirection.Right, gapPx: 10);
        Assert.Equal(250, right.PixelWidth);
        Assert.Equal(80, right.PixelHeight);

        var bottom = ImageCollageService.Stitch(a, b, Models.StitchDirection.Bottom, gapPx: 10);
        Assert.Equal(140, bottom.PixelWidth);
        Assert.Equal(150, bottom.PixelHeight);
    }

    [Fact]
    public void WatermarkStampsPixelsInSelectedCorner()
    {
        const int w = 240, h = 140;
        var wb = new WriteableBitmap(w, h, 96, 96, PixelFormats.Bgra32, null);
        byte[] fill = new byte[w * h * 4];
        Array.Fill(fill, (byte)255);
        wb.WritePixels(new Int32Rect(0, 0, w, h), fill, w * 4, 0);
        wb.Freeze();

        var settings = new Models.AppSettings
        {
            WatermarkText = "SnipTen Test",
            WatermarkPosition = Models.WatermarkPosition.BottomRight,
            WatermarkOpacity = 80,
            WatermarkFontSize = 18
        };

        var stamped = WatermarkService.ApplyWatermark(wb, settings);
        Assert.Equal(w, stamped.PixelWidth);
        Assert.Equal(h, stamped.PixelHeight);

        byte[] outPx = new byte[w * h * 4];
        stamped.CopyPixels(outPx, w * 4, 0);
        // Bottom-right quadrant should contain non-white stamped pixels
        bool changed = false;
        for (int y = h / 2; y < h; y++)
            for (int x = w / 2; x < w; x++)
                if (outPx[(y * w + x) * 4] < 240) changed = true;
        Assert.True(changed);
    }

    [Fact]
    public void FileOrganizationFormatsTokensSubfoldersAndCleansOldMediaOnly()
    {
        var ts = new DateTime(2026, 12, 25, 18, 30, 45);
        string formatted = FileOrganizationService.FormatFileName(
            "{date}_{app}_{mode}_{w}x{h}", "Screenshot", ts, "Chrome:Dev?", "Region", 1920, 1080);
        Assert.Equal("2026-12-25_Chrome_Dev__Region_1920x1080", formatted);

        string fallback = FileOrganizationService.FormatFileName("", "Screenshot", ts);
        Assert.Equal("Screenshot 2026-12-25 183045", fallback);

        string sub = FileOrganizationService.ResolveTargetDirectory(@"C:\Shots", organizeByYearMonth: true, ts);
        Assert.EndsWith("2026-12", sub);

        string tempDir = Path.Combine(Path.GetTempPath(), $"SnipTen_CleanTest_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            string oldPng = Path.Combine(tempDir, "old.png");
            string newPng = Path.Combine(tempDir, "new.png");
            string oldTxt = Path.Combine(tempDir, "keep_notes.txt");
            string monthDir = Path.Combine(tempDir, "2026-10");
            Directory.CreateDirectory(monthDir);
            string oldSubMp4 = Path.Combine(monthDir, "clip.mp4");

            File.WriteAllBytes(oldPng, new byte[100]);
            File.WriteAllBytes(newPng, new byte[100]);
            File.WriteAllText(oldTxt, "do not delete");
            File.WriteAllBytes(oldSubMp4, new byte[200]);

            File.SetLastWriteTime(oldPng, ts.AddDays(-45));
            File.SetLastWriteTime(oldTxt, ts.AddDays(-90));
            File.SetLastWriteTime(oldSubMp4, ts.AddDays(-40));
            File.SetLastWriteTime(newPng, ts.AddDays(-2));

            var res = FileOrganizationService.CleanupOldMediaFiles([tempDir], olderThanDays: 30, sendToRecycleBin: false, nowOverride: ts);
            Assert.Equal(2, res.DeletedCount);
            Assert.Equal(300, res.FreedBytes);
            Assert.False(File.Exists(oldPng));
            Assert.False(File.Exists(oldSubMp4));
            Assert.False(Directory.Exists(monthDir)); // Empty YYYY-MM subfolder cleaned up
            Assert.True(File.Exists(newPng));
            Assert.True(File.Exists(oldTxt)); // Unrelated .txt preserved!
        }
        finally
        {
            try { Directory.Delete(tempDir, recursive: true); } catch { }
        }
    }

    [Fact]
    public void SettingsBackupExportImportRoundtripsAllV1014Options()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"SnipTen_BackupTest_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            string srcCfg = Path.Combine(tempDir, "src.json");
            string exportFile = Path.Combine(tempDir, "backup.json");
            string dstCfg = Path.Combine(tempDir, "dst.json");

            var svc1 = new SettingsService(srcCfg);
            var s = svc1.Current;
            s.GameDndMode = true;
            s.IncludeCursorInScreenshots = true;
            s.PlayShutterSound = true;
            s.VideoAutoStopMinutes = 15;
            s.FileNameTemplate = "{date}_{app}";
            s.OrganizeByYearMonth = true;
            s.AutoCleanupEnabled = true;
            s.AutoCleanupDays = 60;
            s.AutoCleanupUseRecycleBin = false;
            s.WatermarkAutoApply = true;
            s.WatermarkText = "@Miver";
            s.WatermarkPosition = Models.WatermarkPosition.TopLeft;
            s.WatermarkOpacity = 70;
            s.TrayShowScrolling = false;
            svc1.Save();
            svc1.ExportToFile(exportFile);

            var svc2 = new SettingsService(dstCfg);
            bool ok = svc2.TryImportFromFile(exportFile, out string? err);
            Assert.True(ok, err);

            var r = svc2.Current;
            Assert.True(r.GameDndMode);
            Assert.True(r.IncludeCursorInScreenshots);
            Assert.True(r.PlayShutterSound);
            Assert.Equal(15, r.VideoAutoStopMinutes);
            Assert.Equal("{date}_{app}", r.FileNameTemplate);
            Assert.True(r.OrganizeByYearMonth);
            Assert.True(r.AutoCleanupEnabled);
            Assert.Equal(60, r.AutoCleanupDays);
            Assert.False(r.AutoCleanupUseRecycleBin);
            Assert.True(r.WatermarkAutoApply);
            Assert.Equal("@Miver", r.WatermarkText);
            Assert.Equal(Models.WatermarkPosition.TopLeft, r.WatermarkPosition);
            Assert.Equal(70, r.WatermarkOpacity);
            Assert.False(r.TrayShowScrolling);
        }
        finally
        {
            try { Directory.Delete(tempDir, recursive: true); } catch { }
        }
    }

    [Fact]
    public void ShutterWavSynthesisProducesValidRiffWaveBuffer()
    {
        byte[] wav = ShutterSoundService.BuildShutterWav();
        Assert.True(wav.Length > 500);
        Assert.Equal((byte)'R', wav[0]);
        Assert.Equal((byte)'I', wav[1]);
        Assert.Equal((byte)'F', wav[2]);
        Assert.Equal((byte)'F', wav[3]);
        Assert.Equal((byte)'W', wav[8]);
        Assert.Equal((byte)'A', wav[9]);
        Assert.Equal((byte)'V', wav[10]);
        Assert.Equal((byte)'E', wav[11]);
    }

    [Fact]
    public void AllSixLanguagesContainNewV1014LocalizationKeys()
    {
        var loc = new LocalizationService();
        string[] langs = ["ru", "en", "uk", "de", "es", "fr"];
        string[] requiredKeys =
        [
            "VideoTrimCropBtn", "VideoTrimMuteExport", "VideoTrimSaveFrameBtn", "VideoTrimFrameToEditorBtn",
            "SettingsVideoAutoStop", "SettingsVideoPauseHotkey", "ModeScrolling", "TrayScrolling",
            "SettingsGameDnd", "SettingsIncludeCursor", "SettingsShutterSound",
            "ToolSpotlight", "ToolStitch", "ToolWatermark",
            "SettingsFileTemplate", "SettingsOrganizeMonth", "SettingsAutoCleanup",
            "SettingsBackupTitle", "SettingsExportBtn", "SettingsImportBtn"
        ];

        foreach (string lang in langs)
        {
            loc.ApplyLanguage(lang);
            foreach (string key in requiredKeys)
            {
                string val = loc[key];
                Assert.False(string.IsNullOrWhiteSpace(val), $"Missing key {key} in {lang}");
                Assert.NotEqual(key, val);
            }
            Assert.False(string.IsNullOrWhiteSpace(loc["VideoTrimOverwriteTooltip"]));
            Assert.False(string.IsNullOrWhiteSpace(loc["WatermarkPosPickerHint"]));
            Assert.False(string.IsNullOrWhiteSpace(loc["WatermarkPickOnScreenHint"]));
        }
    }

    [Fact]
    public void ReorderedVideoSegmentsPreserveExactPlaybackOrderInFilterGraph()
    {
        // User puts late clip [10..15s] BEFORE early clip [0..4s]
        var reordered = new List<VideoClipSegment>
        {
            new(10.0, 15.0),
            new(0.0, 4.0)
        };
        string filter = MediaCompressionService.BuildEditedFilterComplex(reordered, hasAudio: true, isGif: false);
        int posFirst = filter.IndexOf("trim=start=10:end=15", StringComparison.Ordinal);
        int posSecond = filter.IndexOf("trim=start=0:end=4", StringComparison.Ordinal);
        Assert.True(posFirst >= 0 && posSecond > posFirst, "Reordered clips must keep user-chosen sequence order!");
    }

    [Fact]
    public void WatermarkCustomCoordinatesRenderAtTargetPointAndPersist()
    {
        const int w = 300, h = 200;
        var wb = new WriteableBitmap(w, h, 96, 96, PixelFormats.Bgra32, null);
        byte[] fill = new byte[w * h * 4];
        Array.Fill(fill, (byte)255);
        wb.WritePixels(new Int32Rect(0, 0, w, h), fill, w * 4, 0);
        wb.Freeze();

        var settings = new Models.AppSettings
        {
            WatermarkText = "CUSTOM",
            WatermarkPosition = Models.WatermarkPosition.Custom,
            WatermarkCustomX = 0.20,
            WatermarkCustomY = 0.25,
            WatermarkOpacity = 85,
            WatermarkFontSize = 18
        };
        settings.EnsureDefaultsValid();

        var stamped = WatermarkService.ApplyWatermark(wb, settings);
        byte[] outPx = new byte[w * h * 4];
        stamped.CopyPixels(outPx, w * 4, 0);

        // Top-left quadrant around (60, 50) must contain watermark pixels, while bottom-right stays untouched white
        bool topLeftChanged = false;
        for (int y = 20; y < 80; y++)
            for (int x = 10; x < 120; x++)
                if (outPx[(y * w + x) * 4] < 240) topLeftChanged = true;

        bool bottomRightClean = true;
        for (int y = 140; y < 195; y++)
            for (int x = 180; x < 295; x++)
                if (outPx[(y * w + x) * 4] < 250) bottomRightClean = false;

        Assert.True(topLeftChanged);
        Assert.True(bottomRightClean);
    }

    [Fact]
    public void ColorFormatServiceFormatsHexRgbAndHslAccurately()
    {
        Assert.Equal("#2F4BE0", ColorFormatService.FormatColor(47, 75, 224, Models.ColorPickerFormat.HexWithHash));
        Assert.Equal("2F4BE0", ColorFormatService.FormatColor(47, 75, 224, Models.ColorPickerFormat.HexNoHash));
        Assert.Equal("rgb(47, 75, 224)", ColorFormatService.FormatColor(47, 75, 224, Models.ColorPickerFormat.Rgb));
        Assert.Equal("hsl(231, 74%, 53%)", ColorFormatService.FormatColor(47, 75, 224, Models.ColorPickerFormat.Hsl));
    }

    [Fact]
    public void IndependentLoupeHexScrollingSettingsPersistAndMigrateQuickMarkup()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"SnipTen_CapSet_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            string cfg = Path.Combine(tempDir, "settings.json");
            var svc = new SettingsService(cfg);
            var s = svc.Current;
            s.PostCaptureBehavior = Models.PostCaptureBehavior.QuickMarkup;
            s.ShowMagnifierLoupe = false;
            s.ShowHexColorPicker = true;
            s.ColorCopyFormat = Models.ColorPickerFormat.Rgb;
            s.LoupeShowCrosshair = false;
            s.LoupeShowCoordinates = false;
            s.LoupeShowHint = false;
            s.ScrollStepNotches = 6;
            s.ScrollStepDelayMs = 450;
            s.ScrollMaxFrames = 60;
            s.ScrollMaxHeightPx = 40000;
            s.ScrollAutoStopAtEnd = false;
            s.ScrollSkipStickyHeaders = false;
            svc.Save();

            var loaded = new SettingsService(cfg).Current;
            // QuickMarkup in PostCaptureBehavior migrates cleanly to OpenEditor
            Assert.Equal(Models.PostCaptureBehavior.OpenEditor, loaded.PostCaptureBehavior);
            Assert.False(loaded.ShowMagnifierLoupe);
            Assert.True(loaded.ShowHexColorPicker);
            Assert.Equal(Models.ColorPickerFormat.Rgb, loaded.ColorCopyFormat);
            Assert.False(loaded.LoupeShowCrosshair);
            Assert.False(loaded.LoupeShowCoordinates);
            Assert.False(loaded.LoupeShowHint);
            Assert.Equal(6, loaded.ScrollStepNotches);
            Assert.Equal(450, loaded.ScrollStepDelayMs);
            Assert.Equal(60, loaded.ScrollMaxFrames);
            Assert.Equal(40000, loaded.ScrollMaxHeightPx);
            Assert.False(loaded.ScrollAutoStopAtEnd);
            Assert.False(loaded.ScrollSkipStickyHeaders);
        }
        finally
        {
            try { Directory.Delete(tempDir, recursive: true); } catch { }
        }
    }

    [Fact]
    public void LoupeWiderZoomOutStepsFormattingAndModeIconsWorkAccurately()
    {
        // Wider zoom-out labels down to 1.2x plus classic high-zoom levels up to 26x
        Assert.Equal("1.2×", Views.CaptureOverlayWindow.FormatLoupeZoomLabel(111));
        Assert.Equal("1.5×", Views.CaptureOverlayWindow.FormatLoupeZoomLabel(89));
        Assert.Equal("2×", Views.CaptureOverlayWindow.FormatLoupeZoomLabel(65));
        Assert.Equal("3×", Views.CaptureOverlayWindow.FormatLoupeZoomLabel(45));
        Assert.Equal("4×", Views.CaptureOverlayWindow.FormatLoupeZoomLabel(33));
        Assert.Equal("5×", Views.CaptureOverlayWindow.FormatLoupeZoomLabel(25));
        Assert.Equal("12×", Views.CaptureOverlayWindow.FormatLoupeZoomLabel(11));
        Assert.Equal("26×", Views.CaptureOverlayWindow.FormatLoupeZoomLabel(5));

        // EnsureDefaultsValid preserves wide zoom-out values up to 111 and enforces odd grid sizes
        var s = new Models.AppSettings { LoupeGridSize = 88 };
        s.EnsureDefaultsValid();
        Assert.Equal(89, s.LoupeGridSize);

        s.LoupeGridSize = 200;
        s.EnsureDefaultsValid();
        Assert.Equal(111, s.LoupeGridSize);

        // Distinct icons for Loupe-only, HEX-only, and Both together
        Assert.Equal("IconLoupe", Views.CaptureOverlayWindow.ResolveLoupeToolbarIconKey(true, false));
        Assert.Equal("IconEyedropper", Views.CaptureOverlayWindow.ResolveLoupeToolbarIconKey(false, true));
        Assert.Equal("IconLoupeHex", Views.CaptureOverlayWindow.ResolveLoupeToolbarIconKey(true, true));
        Assert.Equal("IconLoupeHex", Views.CaptureOverlayWindow.ResolveLoupeToolbarIconKey(false, false));

        // Separate show-on-capture trigger modes: AlwaysOnCapture, OnlyWhileSelecting, ManualOnly
        Assert.True(Views.CaptureOverlayWindow.ShouldDisplayLoupeCard(true, true, false, Models.LoupeDisplayTrigger.AlwaysOnCapture, isDragging: false, manualOverride: false));
        Assert.False(Views.CaptureOverlayWindow.ShouldDisplayLoupeCard(true, true, false, Models.LoupeDisplayTrigger.OnlyWhileSelecting, isDragging: false, manualOverride: false));
        Assert.True(Views.CaptureOverlayWindow.ShouldDisplayLoupeCard(true, true, false, Models.LoupeDisplayTrigger.OnlyWhileSelecting, isDragging: true, manualOverride: false));
        Assert.False(Views.CaptureOverlayWindow.ShouldDisplayLoupeCard(false, true, true, Models.LoupeDisplayTrigger.ManualOnly, isDragging: true, manualOverride: false));
        Assert.True(Views.CaptureOverlayWindow.ShouldDisplayLoupeCard(true, true, false, Models.LoupeDisplayTrigger.ManualOnly, isDragging: false, manualOverride: true));
    }

    [Fact]
    public void ComprehensiveModeAndToolMemorySettingsPersistAcrossRestarts()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"SnipTen_Mem_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            string cfg = Path.Combine(tempDir, "settings.json");
            var svc = new SettingsService(cfg);
            var s = svc.Current;
            s.RememberCaptureMode = false;
            s.RememberQuickMarkupOnOverlay = true;
            s.RememberEditorTools = false;
            s.RememberVideoEditorOptions = true;
            s.RememberLastSettingsTab = true;
            s.LastSettingsTab = "Video";
            s.VideoTrimFastCopy = false;
            s.VideoTrimMuteExport = true;
            s.VideoTrimSpeed = 1.5;
            s.LoupeShowTrigger = Models.LoupeDisplayTrigger.OnlyWhileSelecting;
            svc.Save();

            var loaded = new SettingsService(cfg).Current;
            Assert.False(loaded.RememberCaptureMode);
            Assert.True(loaded.RememberQuickMarkupOnOverlay);
            Assert.False(loaded.RememberEditorTools);
            Assert.True(loaded.RememberVideoEditorOptions);
            Assert.True(loaded.RememberLastSettingsTab);
            Assert.Equal("Video", loaded.LastSettingsTab);
            Assert.False(loaded.VideoTrimFastCopy);
            Assert.True(loaded.VideoTrimMuteExport);
            Assert.Equal(1.5, loaded.VideoTrimSpeed);
            Assert.Equal(Models.LoupeDisplayTrigger.OnlyWhileSelecting, loaded.LoupeShowTrigger);
        }
        finally
        {
            try { Directory.Delete(tempDir, recursive: true); } catch { }
        }
    }

    [Fact]
    public void ShutterSoundServiceLoadsAllThreeCalmEmbeddedWavPresets()
    {
        foreach (var preset in new[]
        {
            Models.ShutterSoundPreset.SoftShutter,
            Models.ShutterSoundPreset.CalmClick,
            Models.ShutterSoundPreset.SoftTap
        })
        {
            byte[] wav = ShutterSoundService.BuildShutterWav(preset);
            Assert.True(wav.Length > 1000);
            Assert.Equal((byte)'R', wav[0]);
            Assert.Equal((byte)'I', wav[1]);
            Assert.Equal((byte)'F', wav[2]);
            Assert.Equal((byte)'F', wav[3]);
            Assert.Equal((byte)'W', wav[8]);
            Assert.Equal((byte)'A', wav[9]);
            Assert.Equal((byte)'V', wav[10]);
            Assert.Equal((byte)'E', wav[11]);
        }
    }

    [Theory]
    [InlineData(VideoHardwareEncoder.Cpu, "libx264", "-crf")]
    [InlineData(VideoHardwareEncoder.Nvenc, "h264_nvenc", "-cq")]
    [InlineData(VideoHardwareEncoder.Amf, "h264_amf", "-qp_i")]
    [InlineData(VideoHardwareEncoder.Qsv, "h264_qsv", "-global_quality")]
    public void BuildVideoCodecArgsMapsAllHardwareAndCpuEncoders(
        VideoHardwareEncoder encoder, string expectedCodec, string expectedQualityFlag)
    {
        var args = VideoRecordingService.BuildVideoCodecArgs(encoder, 18, "veryfast");
        Assert.Contains(expectedCodec, args);
        Assert.Contains(expectedQualityFlag, args);
        Assert.Contains("yuv420p", args);
    }

    [Fact]
    public void BuildDdagrabSegmentArgListUsesZeroCopyForLimitedAndZscaleBt709ForFullRange()
    {
        // Full color range (default High): bypasses NVENC's BT.601-Limited -rgb_mode and uses floating-point zscale BT.709 Full!
        var fullOpt = new VideoRecordingOptions(0, 0, 1920, 1080, VideoOutputFormat.Mp4, 60, true, false, true, "C:\\tmp", "Video");
        var nvFullArgs = VideoRecordingService.BuildDdagrabSegmentArgList(fullOpt, 0, 0, 0, "seg.mp4", VideoHardwareEncoder.Nvenc);
        string nvFullFilter = nvFullArgs[nvFullArgs.IndexOf("-filter_complex") + 1];
        Assert.Contains("hwdownload,format=bgra,zscale=matrix=709:range=full,setparams=colorspace=bt709:color_primaries=bt709:color_trc=bt709:range=full,format=yuv420p", nvFullFilter);
        Assert.Contains("h264_nvenc", nvFullArgs);
        Assert.Contains("-tune", nvFullArgs);
        Assert.Contains("hq", nvFullArgs);
        Assert.Contains("-multipass", nvFullArgs);
        Assert.Contains("qres", nvFullArgs);
        Assert.Contains("-bf", nvFullArgs);
        Assert.Contains("3", nvFullArgs);
        Assert.Contains("-b_ref_mode", nvFullArgs);
        Assert.Contains("middle", nvFullArgs);
        Assert.Contains("-colorspace", nvFullArgs);
        Assert.Contains("bt709", nvFullArgs);
        Assert.Contains("-color_range", nvFullArgs);
        Assert.Contains("pc", nvFullArgs);

        // Limited color range: zero-copy D3D11 VRAM path enabled for NVENC & AMF
        var limOpt = fullOpt with { Quality = VideoQuality.Custom, CustomQp = 24, ColorRange = VideoColorRange.Limited };
        var nvLimArgs = VideoRecordingService.BuildDdagrabSegmentArgList(limOpt, 0, 0, 0, "seg.mp4", VideoHardwareEncoder.Nvenc);
        string nvLimFilter = nvLimArgs[nvLimArgs.IndexOf("-filter_complex") + 1];
        Assert.DoesNotContain("hwdownload", nvLimFilter);
        Assert.DoesNotContain("-pix_fmt", nvLimArgs);
        Assert.Contains("-rgb_mode", nvLimArgs);
        Assert.Contains("yuv420", nvLimArgs);

        var amfArgs = VideoRecordingService.BuildDdagrabSegmentArgList(limOpt, 0, 0, 0, "seg.mp4", VideoHardwareEncoder.Amf);
        string amfFilter = amfArgs[amfArgs.IndexOf("-filter_complex") + 1];
        Assert.DoesNotContain("hwdownload", amfFilter);
        Assert.DoesNotContain("-pix_fmt", amfArgs);
        Assert.Contains("h264_amf", amfArgs);
        Assert.Contains("ultralowlatency", amfArgs);

        var cpuArgs = VideoRecordingService.BuildDdagrabSegmentArgList(fullOpt, 0, 0, 0, "seg.mp4", VideoHardwareEncoder.Cpu);
        string cpuFilter = cpuArgs[cpuArgs.IndexOf("-filter_complex") + 1];
        Assert.Contains("hwdownload,format=bgra,zscale=matrix=709:range=full,setparams=colorspace=bt709:color_primaries=bt709:color_trc=bt709:range=full,format=yuv420p", cpuFilter);
        Assert.Contains("libx264", cpuArgs);
        Assert.Contains("-x264-params", cpuArgs);
        Assert.Contains("chroma-qp-offset=-4:aq-mode=2", cpuArgs);
    }

    [Fact]
    public void BuildMuxArgListAppliesPerTrackVolumesNormalizeZeroAndLimiter()
    {
        var dualArgs = VideoRecordingService.BuildMuxArgList(
            "video.mp4", "out.mp4", "sys.wav", "mic.wav",
            ["-c:v", "copy"], ["-c:a", "aac"],
            videoFilter: null,
            systemAudioVolumePercent: 45,
            microphoneVolumePercent: 140);

        int fcIdx = dualArgs.IndexOf("-filter_complex");
        Assert.True(fcIdx >= 0);
        string graph = dualArgs[fcIdx + 1];
        Assert.Contains("[1:a]volume=0.45[asys];[2:a]volume=1.40[amic];", graph);
        Assert.Contains("amix=inputs=2:duration=longest:dropout_transition=2:normalize=0,alimiter=limit=0.95[aout]", graph);

        var singleArgs = VideoRecordingService.BuildMuxArgList(
            "video.mp4", "out.mp4", null, "mic.wav",
            ["-c:v", "copy"], ["-c:a", "aac"],
            videoFilter: null,
            systemAudioVolumePercent: 100,
            microphoneVolumePercent: 150);

        int afIdx = singleArgs.IndexOf("-af");
        Assert.True(afIdx >= 0);
        Assert.Equal("volume=1.50", singleArgs[afIdx + 1]);
    }

    [Fact]
    public void CanvasTransformsRotateFlipResizeAndAutoTrimSolidBordersCleanly()
    {
        // Build 100x60 bitmap with dark border (20px on left/right, 10px on top/bottom) and bright center block
        int w = 100, h = 60;
        byte[] px = new byte[w * h * 4];
        for (int y = 0; y < h; y++)
        {
            for (int x = 0; x < w; x++)
            {
                int i = (y * w + x) * 4;
                bool inside = x >= 20 && x < 80 && y >= 10 && y < 50;
                px[i] = inside ? (byte)240 : (byte)20;
                px[i + 1] = inside ? (byte)220 : (byte)20;
                px[i + 2] = inside ? (byte)80 : (byte)20;
                px[i + 3] = 255;
            }
        }
        var bmp = System.Windows.Media.Imaging.BitmapSource.Create(w, h, 96, 96, System.Windows.Media.PixelFormats.Bgra32, null, px, w * 4);
        bmp.Freeze();

        var rot = ImageExportService.Rotate90(bmp, clockwise: true);
        Assert.Equal(60, rot.PixelWidth);
        Assert.Equal(100, rot.PixelHeight);

        var flipped = ImageExportService.Flip(bmp, horizontal: true);
        Assert.Equal(100, flipped.PixelWidth);
        Assert.Equal(60, flipped.PixelHeight);

        var resized = ImageExportService.ResizeBitmap(bmp, 50, 30);
        Assert.Equal(50, resized.PixelWidth);
        Assert.Equal(30, resized.PixelHeight);

        Assert.Equal((200, 120), ImageExportService.FitSizeKeepingAspect(100, 60, 200, null));
        Assert.Equal((50, 30), ImageExportService.FitSizeKeepingAspect(100, 60, null, 30));

        var trimmed = ImageExportService.AutoTrimSolidBorders(bmp, tolerance: 10, paddingPx: 2);
        Assert.NotNull(trimmed);
        // Content is 60x40 + 2px padding on each side = 64x44
        Assert.Equal(64, trimmed!.PixelWidth);
        Assert.Equal(44, trimmed.PixelHeight);
    }

    [Fact]
    public void ImageCollageServiceSupportsCustomGapBackgroundAndBeforeAfterBadges()
    {
        byte[] pxA = new byte[160 * 120 * 4];
        byte[] pxB = new byte[160 * 120 * 4];
        for (int i = 0; i < pxA.Length; i += 4)
        {
            pxA[i] = 30; pxA[i + 1] = 40; pxA[i + 2] = 60; pxA[i + 3] = 255;
            pxB[i] = 50; pxB[i + 1] = 90; pxB[i + 2] = 40; pxB[i + 3] = 255;
        }
        var a = System.Windows.Media.Imaging.BitmapSource.Create(160, 120, 96, 96, System.Windows.Media.PixelFormats.Bgra32, null, pxA, 160 * 4);
        var b = System.Windows.Media.Imaging.BitmapSource.Create(160, 120, 96, 96, System.Windows.Media.PixelFormats.Bgra32, null, pxB, 160 * 4);
        a.Freeze();
        b.Freeze();

        var stitched = ImageCollageService.Stitch(
            a, b, Models.StitchDirection.Right,
            gapPx: 16,
            backgroundColor: ImageCollageService.GetBackgroundColor(StitchBackground.Transparent),
            firstBadge: "До",
            secondBadge: "После");

        Assert.Equal(160 + 16 + 160, stitched.PixelWidth);
        Assert.Equal(120, stitched.PixelHeight);
    }

    [Fact]
    public void VideoGpuEncoderAudioVolumesAndStitchSettingsPersistCleanly()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"SnipTen_v1016_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            string cfg = Path.Combine(tempDir, "settings.json");
            var svc = new SettingsService(cfg);
            svc.Current.VideoHardwareEncoder = VideoHardwareEncoder.Nvenc;
            svc.Current.VideoSystemAudioVolumePercent = 65;
            svc.Current.VideoMicrophoneVolumePercent = 135;
            svc.Current.StitchGapPx = 16;
            svc.Current.StitchBackground = StitchBackground.Light;
            svc.Current.StitchBeforeAfterBadges = true;
            svc.Save();

            var loaded = new SettingsService(cfg).Current;
            Assert.Equal(VideoHardwareEncoder.Nvenc, loaded.VideoHardwareEncoder);
            Assert.Equal(65, loaded.VideoSystemAudioVolumePercent);
            Assert.Equal(135, loaded.VideoMicrophoneVolumePercent);
            Assert.Equal(16, loaded.StitchGapPx);
            Assert.Equal(StitchBackground.Light, loaded.StitchBackground);
            Assert.True(loaded.StitchBeforeAfterBadges);
        }
        finally
        {
            try { Directory.Delete(tempDir, recursive: true); } catch { }
        }
    }

    [Fact]
    public void RenderArrowHandlesVeryShortArrowsWithoutClampException()
    {
        byte[] px = new byte[64 * 64 * 4];
        var bmp = System.Windows.Media.Imaging.BitmapSource.Create(64, 64, 96, 96, System.Windows.Media.PixelFormats.Bgra32, null, px, 64 * 4);
        bmp.Freeze();

        var tinyArrow = new Models.ShapeAnnotation
        {
            Kind = Models.ShapeKind.Arrow,
            Start = new System.Windows.Point(10, 10),
            End = new System.Windows.Point(14, 13), // length = 5px (< 14px!)
            StrokeColor = System.Windows.Media.Colors.Red,
            Thickness = 4
        };

        var rendered = ImageExportService.RenderComposite(bmp, [tinyArrow]);
        Assert.Equal(64, rendered.PixelWidth);
        Assert.Equal(64, rendered.PixelHeight);
    }

    [Fact]
    public void NativeDxgiRecorderEligibilityMatchesFormatBackendAndEncoder()
    {
        var baseOpts = new VideoRecordingOptions(
            0, 0, 1920, 1080, VideoOutputFormat.Mp4, 60,
            true, false, true, "C:\\Videos", "Rec",
            Backend: VideoCaptureBackend.Auto,
            HardwareEncoder: VideoHardwareEncoder.Auto);

        Assert.True(NativeDxgiVideoRecorder.CanUseNativeRecorder(baseOpts));
        Assert.True(NativeDxgiVideoRecorder.CanUseNativeRecorder(baseOpts with { Backend = VideoCaptureBackend.DdaGrab, HardwareEncoder = VideoHardwareEncoder.Nvenc }));
        Assert.True(NativeDxgiVideoRecorder.CanUseNativeRecorder(baseOpts with { HardwareEncoder = VideoHardwareEncoder.Amf }));
        Assert.True(NativeDxgiVideoRecorder.CanUseNativeRecorder(baseOpts with { HardwareEncoder = VideoHardwareEncoder.Qsv }));

        // Explicit CPU x264, GdiGrab, GIF, and WebM route to FFmpeg directly
        Assert.False(NativeDxgiVideoRecorder.CanUseNativeRecorder(baseOpts with { HardwareEncoder = VideoHardwareEncoder.Cpu }));
        Assert.False(NativeDxgiVideoRecorder.CanUseNativeRecorder(baseOpts with { Backend = VideoCaptureBackend.GdiGrab }));
        Assert.False(NativeDxgiVideoRecorder.CanUseNativeRecorder(baseOpts with { Format = VideoOutputFormat.Gif }));
        Assert.False(NativeDxgiVideoRecorder.CanUseNativeRecorder(baseOpts with { Format = VideoOutputFormat.Webm }));
    }

    [Fact]
    public void NativeDxgiRecorderBitrateKeystrokeLayoutFadeAndCursorHelpersWorkCleanly()
    {
        uint lowBr = NativeDxgiVideoRecorder.ComputeTargetVideoBitrate(1920, 1080, 60, VideoQuality.Low);
        uint highBr = NativeDxgiVideoRecorder.ComputeTargetVideoBitrate(1920, 1080, 60, VideoQuality.High);
        uint ultraBr = NativeDxgiVideoRecorder.ComputeTargetVideoBitrate(1920, 1080, 60, VideoQuality.Ultra);
        Assert.True(lowBr < highBr && highBr < ultraBr);
        Assert.Equal(42u, NativeDxgiVideoRecorder.ComputeH264Level(1920, 1080, 60));
        Assert.Equal(51u, NativeDxgiVideoRecorder.ComputeH264Level(2560, 1440, 60));
        Assert.Equal(52u, NativeDxgiVideoRecorder.ComputeH264Level(3840, 2160, 60));
        // Guard exact D3D11_VIDEO_PROCESSOR_COLOR_SPACE bitfield: Full RGB input (Nominal=2), Limited 16-235 BT.709 output (Matrix=1, Nominal=1)
        Assert.Equal(0x20u, NativeDxgiVideoRecorder.VpColorSpaceFullRgbInput);
        Assert.Equal(0x14u, NativeDxgiVideoRecorder.VpColorSpaceBt709LimitedOutput);

        Assert.Equal(16000u, NativeDxgiVideoRecorder.ComputeMfAacBytesPerSecond(128));
        Assert.Equal(24000u, NativeDxgiVideoRecorder.ComputeMfAacBytesPerSecond(192));
        Assert.Equal(24000u, NativeDxgiVideoRecorder.ComputeMfAacBytesPerSecond(320)); // Inbox AAC MFT caps at 192 kbps

        // Custom edge clamping prevents wide keystroke combos from clipping off-screen
        var customEdge = NativeDxgiVideoRecorder.ComputeKeystrokePillRect(
            1920, 1080, 260, 52, KeystrokeOverlayPosition.Custom, 0.01, 0.99);
        Assert.True(customEdge.Left >= 8);
        Assert.True(customEdge.Top + customEdge.Height <= 1072);

        var bottomCenter = NativeDxgiVideoRecorder.ComputeKeystrokePillRect(
            1920, 1080, 200, 50, KeystrokeOverlayPosition.BottomCenter, 0.5, 0.5);
        Assert.Equal((1920 - 200) / 2, bottomCenter.Left);
        Assert.True(bottomCenter.Top > 950);

        // Hardware fade-in (75 ms) and fade-out (190 ms)
        Assert.Equal(0f, NativeDxgiVideoRecorder.ComputeKeystrokeFadeAlpha(0.5, 1.0, 2.35));
        Assert.InRange(NativeDxgiVideoRecorder.ComputeKeystrokeFadeAlpha(1.0375, 1.0, 2.35), 0.45f, 0.55f);
        Assert.Equal(1f, NativeDxgiVideoRecorder.ComputeKeystrokeFadeAlpha(1.5, 1.0, 2.35));
        Assert.InRange(NativeDxgiVideoRecorder.ComputeKeystrokeFadeAlpha(2.255, 1.0, 2.35), 0.45f, 0.55f);
        Assert.Equal(0f, NativeDxgiVideoRecorder.ComputeKeystrokeFadeAlpha(2.40, 1.0, 2.35));

        // Monochrome 8x2 cursor (fullHeight=4): row0 AND=10100000, XOR=00100000 -> px0 transparent, px1 black, px2 xor-white, px3 black
        byte[] mono = [0b1010_0000, 0b1111_1111, 0b0010_0000, 0b0000_0000];
        uint[] bgra = new uint[8 * 2];
        NativeDxgiVideoRecorder.ConvertMonochromeCursorToBgra(mono, 8, 4, 1, bgra);
        Assert.Equal(0x00000000u, bgra[0]); // AND=1, XOR=0 -> transparent
        Assert.Equal(0xFF000000u, bgra[1]); // AND=0, XOR=0 -> black
        Assert.Equal(0xFFFFFFFFu, bgra[2]); // AND=1, XOR=1 -> crisp white
        Assert.Equal(0xFF000000u, bgra[3]); // AND=0, XOR=0 -> black
    }

    [Fact]
    public void WasapiResamplerAndMixerScaleVolumesAndSoftLimitPeaks()
    {
        // 44.1 kHz -> 48 kHz resampling produces proportional frame count
        short[] src441 = new short[441 * 2];
        for (int i = 0; i < 441; i++)
        {
            src441[i * 2] = 10000;
            src441[i * 2 + 1] = -10000;
        }
        short[] dst48 = new short[600 * 2];
        int resampled = WasapiAudioRecorder.ResampleStereoPcm(src441, 441, 44100, 48000, dst48);
        Assert.Equal(480, resampled);
        Assert.Equal(10000, dst48[100 * 2]);
        Assert.Equal(-10000, dst48[100 * 2 + 1]);

        // Dual-track 200% + 200% peak mix must soft-limit smoothly without integer wraparound!
        short[] sys = [28000, -28000, 10000, -10000];
        short[] mic = [28000, -28000, 0, 0];
        short[] mixed = new short[4];
        WasapiAudioRecorder.MixStereoPcmWithLimiter(sys, mic, 4, 200, 200, mixed);
        Assert.True(mixed[0] > 29000 && mixed[0] <= short.MaxValue);
        Assert.True(mixed[1] < -29000 && mixed[1] >= short.MinValue);
        Assert.InRange(mixed[2], 19500, 20500); // 10000 * 2.0
    }

    [Fact]
    public void DirectNvEncCalibrationAndTargetBitrateCodecArgsWorkCleanly()
    {
        // Direct NVENC target QP decreases (sharper) as quality increases
        byte qLow = NvEncDirectEncoder.ComputeTargetQuality(VideoQuality.Low);
        byte qMed = NvEncDirectEncoder.ComputeTargetQuality(VideoQuality.Medium);
        byte qHigh = NvEncDirectEncoder.ComputeTargetQuality(VideoQuality.High);
        byte qUltra = NvEncDirectEncoder.ComputeTargetQuality(VideoQuality.Ultra);
        Assert.True(qLow > qMed && qMed > qHigh && qHigh > qUltra);

        // Hard VBV peak cap increases cleanly across quality tiers and resolutions
        uint capLow = NvEncDirectEncoder.ComputeMaxBitRate(1920, 1080, 60, VideoQuality.Low);
        uint capHigh = NvEncDirectEncoder.ComputeMaxBitRate(1920, 1080, 60, VideoQuality.High);
        uint cap4k = NvEncDirectEncoder.ComputeMaxBitRate(3840, 2160, 60, VideoQuality.High);
        Assert.True(capLow < capHigh && capHigh < cap4k);
        Assert.InRange(capHigh, 5_500_000u, 7_000_000u);

        // 8-slot ring buffer cleanly supports bf=3 B-frame pyramid and 3-frame GPU overlap
        Assert.True(NvEncDirectEncoder.RecommendedRingPoolSize >= 8);
        Assert.Equal(3, NvEncDirectEncoder.MaxInFlightFrames);

        // Existing VideoEncoderPreset maps cleanly onto dedicated NVENC presets (no new settings!)
        Assert.Equal(NvEncDirectEncoder.NV_ENC_PRESET_P3_GUID, NvEncDirectEncoder.ComputePresetAndTuning(VideoEncoderPreset.Ultrafast).PresetGuid);
        Assert.Equal(NvEncDirectEncoder.NV_ENC_PRESET_P6_GUID, NvEncDirectEncoder.ComputePresetAndTuning(VideoEncoderPreset.Veryfast).PresetGuid);
        Assert.Equal(NvEncDirectEncoder.NV_ENC_PRESET_P6_GUID, NvEncDirectEncoder.ComputePresetAndTuning(VideoEncoderPreset.Fast).PresetGuid);
        Assert.Equal(NvEncDirectEncoder.NV_ENC_PRESET_P7_GUID, NvEncDirectEncoder.ComputePresetAndTuning(VideoEncoderPreset.Quality).PresetGuid);

        // Direct NVENC respects explicit AMD/QSV/CPU choices and GIF/WebM formats
        var baseOpts = new VideoRecordingOptions(0, 0, 1920, 1080, VideoOutputFormat.Mp4, 60, true, false, true, "C:\\Videos", "Rec");
        Assert.False(NvEncDirectEncoder.CanUseDirectNvEnc(baseOpts with { HardwareEncoder = VideoHardwareEncoder.Cpu }));
        Assert.False(NvEncDirectEncoder.CanUseDirectNvEnc(baseOpts with { HardwareEncoder = VideoHardwareEncoder.Amf }));
        Assert.False(NvEncDirectEncoder.CanUseDirectNvEnc(baseOpts with { HardwareEncoder = VideoHardwareEncoder.Qsv }));
        Assert.False(NvEncDirectEncoder.CanUseDirectNvEnc(baseOpts with { Format = VideoOutputFormat.Gif }));

        // Upgraded GPU 2-Pass NVENC target-size compressor args (powers existing Compress dialog!)
        var nvTarget = string.Join(" ", MediaCompressionService.BuildTargetBitrateVideoCodecArgs(VideoHardwareEncoder.Nvenc, 1200, allowAdvancedNvenc: true));
        Assert.Contains("-c:v h264_nvenc", nvTarget);
        Assert.Contains("-profile:v high", nvTarget);
        Assert.Contains("-multipass qres", nvTarget);
        Assert.Contains("-bf 2", nvTarget);
        Assert.Contains("-nonref_p 1", nvTarget);
        Assert.Contains("-b:v 1200k", nvTarget);

        // Safe fallback disables multipass/B-frames for older GPUs
        var nvSafe = string.Join(" ", MediaCompressionService.BuildTargetBitrateVideoCodecArgs(VideoHardwareEncoder.Nvenc, 1200, allowAdvancedNvenc: false));
        Assert.Contains("-c:v h264_nvenc", nvSafe);
        Assert.DoesNotContain("-multipass", nvSafe);

        var cpuTarget = string.Join(" ", MediaCompressionService.BuildTargetBitrateVideoCodecArgs(VideoHardwareEncoder.Cpu, 900));
        Assert.Contains("-c:v libx264", cpuTarget);
        Assert.Contains("-profile:v high", cpuTarget);
        Assert.Contains("-b:v 900k", cpuTarget);
    }

    [Fact]
    public void NativeMp4MuxerWritesValidBFrameCttsElstBt709AndAacAtoms()
    {
        // Minimal valid Annex-B SPS (NAL type 7, High Profile 0x64, Level 4.2 0x2A) + PPS (NAL type 8)
        byte[] seqHdr =
        [
            0x00, 0x00, 0x00, 0x01, 0x67, 0x64, 0x00, 0x2A, 0xAC, 0xD9, 0x40, 0x78,
            0x00, 0x00, 0x00, 0x01, 0x68, 0xEE, 0x3C, 0xB0
        ];
        Assert.True(NativeMp4Muxer.TryExtractSpsPpsFromAnnexB(seqHdr, out byte[] sps, out byte[] pps));
        Assert.Equal(0x67, sps[0]);
        Assert.Equal(0x68, pps[0]);

        byte[] asc48 = NativeMp4Muxer.BuildDefaultAacLcAudioSpecificConfig(48000, 2);
        Assert.Equal([0x11, 0x90], asc48);

        string tmpMp4 = Path.Combine(Path.GetTempPath(), $"snipten_mux_test_{Guid.NewGuid():N}.mp4");
        try
        {
            long dur = 10_000_000L / 60;
            byte[] idrAu = [0x00, 0x00, 0x00, 0x01, 0x65, 0x88, 0x84, 0x21, 0xA0];
            byte[] sliceAu = [0x00, 0x00, 0x00, 0x01, 0x41, 0x9A, 0x24, 0x6C];
            byte[] aacFrame = [0x21, 0x10, 0x04, 0x60, 0x8C, 0x1C];

            using (var mux = new NativeMp4Muxer(tmpMp4, 1920, 1080, 60, seqHdr, hasAudio: true, audioSampleRate: 48000, audioChannels: 2, audioBitrateBps: 192_000, audioSpecificConfig: asc48))
            {
                // Out-of-order bf=3 pyramid decode order: I0 (pts 0), P4 (pts 4), B2 (pts 2), B1 (pts 1), B3 (pts 3)
                mux.WriteVideoSampleAnnexB(idrAu, 0 * dur, isKeyFrame: true);
                mux.WriteVideoSampleAnnexB(sliceAu, 4 * dur, isKeyFrame: false);
                mux.WriteVideoSampleAnnexB(sliceAu, 2 * dur, isKeyFrame: false);
                mux.WriteVideoSampleAnnexB(sliceAu, 1 * dur, isKeyFrame: false);
                mux.WriteVideoSampleAnnexB(sliceAu, 3 * dur, isKeyFrame: false);
                mux.WriteAudioSample(aacFrame, 1024);
                mux.WriteAudioSample(aacFrame, 1024);
                mux.FinalizeFile();
                Assert.Equal(5, mux.VideoSampleCount);
                Assert.Equal(2, mux.AudioSampleCount);
            }

            byte[] bytes = File.ReadAllBytes(tmpMp4);
            string ascii = System.Text.Encoding.Latin1.GetString(bytes);
            Assert.Contains("ftyp", ascii);
            Assert.Contains("mdat", ascii);
            Assert.Contains("moov", ascii);
            Assert.Contains("avc1", ascii);
            Assert.Contains("avcC", ascii);
            Assert.Contains("colrnclx", ascii);
            Assert.Contains("ctts", ascii);
            Assert.Contains("elst", ascii);
            Assert.Contains("co64", ascii);
            Assert.Contains("mp4a", ascii);
            Assert.Contains("esds", ascii);
        }
        finally
        {
            try { if (File.Exists(tmpMp4)) File.Delete(tmpMp4); } catch { }
        }
    }

    [Fact]
    public void ResolveQualityProfileCoversAllPresetsFlexibleModesAndHighFps()
    {
        var pLow = VideoRecordingService.ResolveQualityProfile(1920, 1080, 60, VideoQuality.Low);
        var pMed = VideoRecordingService.ResolveQualityProfile(1920, 1080, 60, VideoQuality.Medium);
        var pHigh = VideoRecordingService.ResolveQualityProfile(1920, 1080, 60, VideoQuality.High);
        var pUltra = VideoRecordingService.ResolveQualityProfile(1920, 1080, 60, VideoQuality.Ultra);
        var pOrig = VideoRecordingService.ResolveQualityProfile(
            1920, 1080, 60, VideoQuality.Original,
            chromaFormat: VideoChromaFormat.Yuv444, colorRange: VideoColorRange.Full);

        Assert.True(pLow.Qp > pMed.Qp && pMed.Qp > pHigh.Qp && pHigh.Qp > pUltra.Qp && pUltra.Qp > pOrig.Qp);
        Assert.True(pLow.MaxBitrateBps < pHigh.MaxBitrateBps && pHigh.MaxBitrateBps < pUltra.MaxBitrateBps && pUltra.MaxBitrateBps < pOrig.MaxBitrateBps);
        Assert.True(pOrig.IsHighFidelity);
        Assert.False(pOrig.IsLossless);
        Assert.Equal(VideoChromaFormat.Yuv444, pOrig.Chroma);
        Assert.Equal(VideoColorRange.Full, pOrig.ColorRange);
        Assert.Equal(5, pOrig.KeyframeIntervalSeconds);

        // Custom Lossless (QP 0)
        var pLossless = VideoRecordingService.ResolveQualityProfile(
            1920, 1080, 60, VideoQuality.Custom,
            VideoRateControlMode.QualityVbr, customQp: 0, customBitrateMbps: 0,
            VideoChromaFormat.Yuv444, VideoColorRange.Full, keyframeIntervalSeconds: 1);
        Assert.True(pLossless.IsLossless);
        Assert.True(pLossless.IsHighFidelity);
        Assert.Equal(0u, pLossless.MaxBitrateBps);
        Assert.Equal(100u, pLossless.MfQuality);
        Assert.Equal(1, pLossless.KeyframeIntervalSeconds);

        // Custom CBR 50 Mbps
        var pCbr = VideoRecordingService.ResolveQualityProfile(
            1920, 1080, 120, VideoQuality.Custom,
            VideoRateControlMode.Cbr, customQp: 18, customBitrateMbps: 50,
            VideoChromaFormat.Yuv420, VideoColorRange.Limited, keyframeIntervalSeconds: 2);
        Assert.Equal(VideoRateControlMode.Cbr, pCbr.RateControl);
        Assert.Equal(50_000_000u, pCbr.TargetBitrateBps);
        Assert.Equal(50_000_000u, pCbr.MaxBitrateBps);

        // Custom VBR 30 Mbps -> 45 Mbps peak
        var pVbr = VideoRecordingService.ResolveQualityProfile(
            1920, 1080, 60, VideoQuality.Custom,
            VideoRateControlMode.Vbr, customQp: 18, customBitrateMbps: 30);
        Assert.Equal(30_000_000u, pVbr.TargetBitrateBps);
        Assert.Equal(45_000_000u, pVbr.MaxBitrateBps);

        // High FPS & high-bitrate H.264 levels (prevents NV_ENC_ERR_INVALID_PARAM on 1080p60 > 38 Mbps!) + MultiPass
        Assert.Equal(42u, NativeDxgiVideoRecorder.ComputeH264Level(1920, 1080, 60, 20_000_000));
        Assert.Equal(51u, NativeDxgiVideoRecorder.ComputeH264Level(1920, 1080, 60, 50_000_000));
        Assert.Equal(51u, NativeDxgiVideoRecorder.ComputeH264Level(1920, 1080, 120));
        Assert.Equal(52u, NativeDxgiVideoRecorder.ComputeH264Level(2560, 1440, 120));
        Assert.Equal(60u, NativeDxgiVideoRecorder.ComputeH264Level(3840, 2160, 120));
        Assert.Equal(0x24u, NativeDxgiVideoRecorder.VpColorSpaceBt709FullOutput);
        Assert.Equal(NvEncDirectEncoder.NV_ENC_PRESET_P6_GUID, NvEncDirectEncoder.ComputePresetAndTuning(VideoEncoderPreset.Veryfast).PresetGuid);
        Assert.Equal(NvEncDirectEncoder.NV_ENC_PRESET_P7_GUID, NvEncDirectEncoder.ComputePresetAndTuning(VideoEncoderPreset.Quality).PresetGuid);
        Assert.Equal(0u, NvEncDirectEncoder.ComputeMultiPassMode(VideoEncoderPreset.Ultrafast));
        Assert.Equal(1u, NvEncDirectEncoder.ComputeMultiPassMode(VideoEncoderPreset.Veryfast));
        Assert.Equal(1u, NvEncDirectEncoder.ComputeMultiPassMode(VideoEncoderPreset.Fast));
        Assert.Equal(2u, NvEncDirectEncoder.ComputeMultiPassMode(VideoEncoderPreset.Quality));
        Assert.True(pOrig.UseHierarchicalConstQp);
        // DXGI dirty-rect crop intersection helper for Smart VFR static window/region deduplication
        Assert.False(NativeDxgiVideoRecorder.RectsIntersect(0, 130, 1920, 940, 0, 0, 1920, 120));
        Assert.True(NativeDxgiVideoRecorder.RectsIntersect(100, 110, 200, 200, 0, 0, 1920, 120));
    }

    [Fact]
    public void FfmpegCodecArgsHonorFlexibleQualityChromaColorRangeAndLossless()
    {
        var orig444 = new VideoRecordingOptions(
            0, 0, 1920, 1080, VideoOutputFormat.Mp4, 120,
            true, false, true, "C:\\Videos", "Rec",
            Quality: VideoQuality.Original,
            Preset: VideoEncoderPreset.Quality,
            ChromaFormat: VideoChromaFormat.Yuv444,
            ColorRange: VideoColorRange.Full);

        string cpuArgs = string.Join(" ", VideoRecordingService.BuildGdigrabSegmentArgList(orig444, "C:\\tmp\\s.mp4", VideoHardwareEncoder.Cpu));
        Assert.Contains("-framerate 120", cpuArgs);
        Assert.Contains("-preset medium", cpuArgs);
        Assert.Contains("-crf 15", cpuArgs);
        Assert.Contains("-pix_fmt yuv444p", cpuArgs);
        Assert.Contains("-color_range pc", cpuArgs);
        Assert.Contains("zscale=matrix=709:range=full,setparams=colorspace=bt709:color_primaries=bt709:color_trc=bt709:range=full", cpuArgs);
        Assert.Contains("-x264-params chroma-qp-offset=-4:aq-mode=2", cpuArgs);

        string nvOrigArgs = string.Join(" ", VideoRecordingService.BuildGdigrabSegmentArgList(orig444, "C:\\tmp\\s.mp4", VideoHardwareEncoder.Nvenc));
        Assert.Contains("-rc constqp -init_qpI 15 -init_qpP 17 -init_qpB 21", nvOrigArgs);
        Assert.Contains("-bf 3 -b_ref_mode middle", nvOrigArgs);

        var losslessCustom = orig444 with
        {
            Quality = VideoQuality.Custom,
            RateControlMode = VideoRateControlMode.QualityVbr,
            CustomQp = 0,
            CustomBitrateMbps = 0
        };
        string nvLossless = string.Join(" ", VideoRecordingService.BuildGdigrabSegmentArgList(losslessCustom, "C:\\tmp\\s.mp4", VideoHardwareEncoder.Nvenc));
        Assert.Contains("-profile:v high444p", nvLossless);
        Assert.Contains("-tune lossless", nvLossless);
        Assert.Contains("-qp 0", nvLossless);

        var cbrCustom = orig444 with
        {
            Quality = VideoQuality.Custom,
            RateControlMode = VideoRateControlMode.Cbr,
            CustomBitrateMbps = 40,
            ChromaFormat = VideoChromaFormat.Yuv420,
            ColorRange = VideoColorRange.Limited
        };
        string cpuCbr = string.Join(" ", VideoRecordingService.BuildGdigrabSegmentArgList(cbrCustom, "C:\\tmp\\s.mp4", VideoHardwareEncoder.Cpu));
        Assert.Contains("-b:v 40000k", cpuCbr);
        Assert.Contains("-minrate 40000k", cpuCbr);
        Assert.Contains("-maxrate 40000k", cpuCbr);
        Assert.Contains("-pix_fmt yuv420p", cpuCbr);
    }

    [Fact]
    public void NativeMp4MuxerWritesHigh444AvcCExtensionAndFullRangeColr()
    {
        // High 4:4:4 Predictive SPS (profile_idc = 244 = 0xF4) + PPS
        byte[] seqHdr444 =
        [
            0x00, 0x00, 0x00, 0x01, 0x67, 0xF4, 0x00, 0x2A, 0xAC, 0xD9, 0x40, 0x78,
            0x00, 0x00, 0x00, 0x01, 0x68, 0xEE, 0x3C, 0xB0
        ];
        string tmpMp4 = Path.Combine(Path.GetTempPath(), $"snipten_mux444_test_{Guid.NewGuid():N}.mp4");
        try
        {
            byte[] idrAu = [0x00, 0x00, 0x00, 0x01, 0x65, 0x88, 0x84, 0x21, 0xA0];
            using (var mux = new NativeMp4Muxer(
                tmpMp4, 1920, 1080, 60, seqHdr444,
                hasAudio: false, fullColorRange: true, chromaFormatIdc: 3))
            {
                mux.WriteVideoSampleAnnexB(idrAu, 0, isKeyFrame: true);
                mux.FinalizeFile();
            }

            byte[] bytes = File.ReadAllBytes(tmpMp4);
            // Verify colr nclx full_range_flag = 0x80
            byte[] expectedColr = [(byte)'n', (byte)'c', (byte)'l', (byte)'x', 0x00, 0x01, 0x00, 0x01, 0x00, 0x01, 0x80];
            Assert.True(bytes.AsSpan().IndexOf(expectedColr) >= 0, "Expected BT.709 Full Range (0x80) nclx colr atom");

            // Verify ISO 14496-15 High 4:4:4 avcC extension bytes: 0xFC|3=0xFF, 0xF8, 0xF8, 0x00
            byte[] expectedExt = [0xFF, 0xF8, 0xF8, 0x00];
            Assert.True(bytes.AsSpan().IndexOf(expectedExt) >= 0, "Expected High 4:4:4 avcC chroma extension bytes");
        }
        finally
        {
            try { if (File.Exists(tmpMp4)) File.Delete(tmpMp4); } catch { }
        }
    }

    [Fact]
    public void NativeMp4MuxerSupportsVfrWithBFramesStripsFillerNalusAndPreservesExactTotalDuration()
    {
        byte[] seqHdr =
        [
            0x00, 0x00, 0x00, 0x01, 0x67, 0x64, 0x00, 0x2A, 0xAC, 0xD9, 0x40, 0x78,
            0x00, 0x00, 0x00, 0x01, 0x68, 0xEE, 0x3C, 0xB0
        ];
        string tmpMp4 = Path.Combine(Path.GetTempPath(), $"snipten_vfr_test_{Guid.NewGuid():N}.mp4");
        try
        {
            // Access unit containing an IDR slice + a 64-byte Filler Data NALU (0x0C) that must be stripped
            byte[] fillerPayload = new byte[64];
            Array.Fill(fillerPayload, (byte)0xFF);
            byte[] idrWithFiller = [0x00, 0x00, 0x00, 0x01, 0x65, 0x88, 0x84, 0x21, 0xA0, 0x00, 0x00, 0x00, 0x01, 0x0C, .. fillerPayload];
            byte[] sliceAu = [0x00, 0x00, 0x00, 0x01, 0x41, 0x9A, 0x24, 0x6C];

            // Non-uniform VFR timestamps (e.g. 0s, 0.50s static pause, then 60fps motion with B-frame reorder)
            // Decode order: I(0.0s), P(0.550s), B(0.517s), B(0.500s), B(0.533s), ending at 1.000s wall-clock!
            using (var mux = new NativeMp4Muxer(tmpMp4, 1920, 1080, 60, seqHdr, fullColorRange: true))
            {
                mux.WriteVideoSampleAnnexB(idrWithFiller, 0, isKeyFrame: true);
                mux.WriteVideoSampleAnnexB(sliceAu, 5_500_000, isKeyFrame: false);
                mux.WriteVideoSampleAnnexB(sliceAu, 5_166_667, isKeyFrame: false);
                mux.WriteVideoSampleAnnexB(sliceAu, 5_000_000, isKeyFrame: false);
                mux.WriteVideoSampleAnnexB(sliceAu, 5_333_333, isKeyFrame: false);
                mux.FinalizeFile(totalDuration100Ns: 10_000_000); // Exact 1.000s total duration
                Assert.Equal(5, mux.VideoSampleCount);
            }

            byte[] bytes = File.ReadAllBytes(tmpMp4);
            string ascii = System.Text.Encoding.Latin1.GetString(bytes);
            Assert.Contains("stts", ascii);
            Assert.Contains("ctts", ascii);
            Assert.Contains("elst", ascii);
            // Filler payload (64x 0xFF) must NOT be present in mdat!
            Assert.True(bytes.AsSpan().IndexOf(fillerPayload) < 0, "Filler Data NALU (type 12) should be stripped");
            // Check mvhd movie duration == 1000 ms (at MovieTimescale=1000)
            int mvhdIdx = bytes.AsSpan().IndexOf("mvhd"u8);
            Assert.True(mvhdIdx > 0);
            uint mvhdDurationMs = System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan(mvhdIdx + 20, 4));
            Assert.InRange(mvhdDurationMs, 995u, 1005u);
        }
        finally
        {
            try { if (File.Exists(tmpMp4)) File.Delete(tmpMp4); } catch { }
        }
    }

    [Fact]
    public void WindowTitleBarExclusionHandlesFullscreenClassicAndCustomChromeWindows()
    {
        var mon = new Native.NativeMethods.RECT { Left = 0, Top = 0, Right = 1920, Bottom = 1080 };
        var virt = mon;

        // 1. True fullscreen window -> must NOT be cropped
        var fullWin = new Native.NativeMethods.RECT { Left = 0, Top = 0, Right = 1920, Bottom = 1080 };
        var resFull = Native.WindowEnumerator.ComputeTitleBarExcludedBounds(
            fullWin, virt, mon, fullWin, hasCaptionStyle: true,
            dwmCaptionButtonsBottom: 30, titleBarInfoBottomOffset: 31, titleBarInvisible: false, systemTitleBarHeight: 31);
        Assert.Equal(fullWin, resFull);

        // 2. Classic Win32 windowed game (1280x720 client inside 1280x751 frame) -> exact client rect!
        var gameExt = new Native.NativeMethods.RECT { Left = 100, Top = 100, Right = 1380, Bottom = 851 };
        var gameCli = new Native.NativeMethods.RECT { Left = 100, Top = 131, Right = 1380, Bottom = 851 };
        var resGame = Native.WindowEnumerator.ComputeTitleBarExcludedBounds(
            gameExt, virt, mon, gameCli, hasCaptionStyle: true,
            dwmCaptionButtonsBottom: 30, titleBarInfoBottomOffset: 31, titleBarInvisible: false, systemTitleBarHeight: 31);
        Assert.Equal(100, resGame.Left);
        Assert.Equal(131, resGame.Top);
        Assert.Equal(1280, resGame.Width);
        Assert.Equal(720, resGame.Height);

        // 3. Modern custom-chrome / DWM-extended window (Explorer / Discord / Browser, non-fullscreen) -> top bar trimmed!
        var explorerExt = new Native.NativeMethods.RECT { Left = 412, Top = 143, Right = 1390, Bottom = 817 };
        var explorerCli = new Native.NativeMethods.RECT { Left = 413, Top = 143, Right = 1389, Bottom = 816 };
        var resExplorer = Native.WindowEnumerator.ComputeTitleBarExcludedBounds(
            explorerExt, virt, mon, explorerCli, hasCaptionStyle: true,
            dwmCaptionButtonsBottom: 30, titleBarInfoBottomOffset: 31, titleBarInvisible: false, systemTitleBarHeight: 31);
        Assert.Equal(413, resExplorer.Left);
        Assert.Equal(174, resExplorer.Top); // 143 + 31
        Assert.Equal(1389, resExplorer.Right);
        Assert.Equal(816, resExplorer.Bottom);

        // 4. Maximized (non-fullscreen, taskbar visible: Bottom=1040 < 1080) custom-chrome window -> title bar trimmed!
        var maxWin = new Native.NativeMethods.RECT { Left = 0, Top = 0, Right = 1920, Bottom = 1040 };
        var resMax = Native.WindowEnumerator.ComputeTitleBarExcludedBounds(
            maxWin, virt, mon, maxWin, hasCaptionStyle: true,
            dwmCaptionButtonsBottom: 30, titleBarInfoBottomOffset: 23, titleBarInvisible: false, systemTitleBarHeight: 31);
        Assert.Equal(31, resMax.Top);
        Assert.Equal(1040, resMax.Bottom);

        // 5. Borderless captionless floating window (no WS_CAPTION, no caption buttons) -> untouched!
        var borderless = new Native.NativeMethods.RECT { Left = 200, Top = 200, Right = 1000, Bottom = 700 };
        var resBorderless = Native.WindowEnumerator.ComputeTitleBarExcludedBounds(
            borderless, virt, mon, borderless, hasCaptionStyle: false,
            dwmCaptionButtonsBottom: 0, titleBarInfoBottomOffset: 0, titleBarInvisible: true, systemTitleBarHeight: 31);
        Assert.Equal(borderless, resBorderless);
    }

    [Fact]
    public void SettingsServicePersistsFlexibleVideoQualityAndExcludeTitleBarDefaults()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"SnipTen_v1018_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            // Legacy JSON without new fields -> ExcludeWindowTitleBar defaults to true!
            string legacyCfg = Path.Combine(tempDir, "legacy.json");
            File.WriteAllText(legacyCfg, "{ \"VideoQuality\": 2 }");
            var legacy = new SettingsService(legacyCfg).Current;
            Assert.True(legacy.VideoExcludeWindowTitleBar);
            Assert.Equal(VideoChromaFormat.Yuv420, legacy.VideoChromaFormat);
            Assert.Equal(VideoColorRange.Full, legacy.VideoColorRange);

            // Round-trip all new flexible video quality settings
            string cfg = Path.Combine(tempDir, "settings.json");
            var svc = new SettingsService(cfg);
            svc.Current.VideoQuality = VideoQuality.Custom;
            svc.Current.VideoRateControlMode = VideoRateControlMode.Cbr;
            svc.Current.VideoCustomQp = 0;
            svc.Current.VideoCustomBitrateMbps = 75;
            svc.Current.VideoChromaFormat = VideoChromaFormat.Yuv444;
            svc.Current.VideoColorRange = VideoColorRange.Full;
            svc.Current.VideoKeyframeIntervalSeconds = 1;
            svc.Current.VideoFps = 120;
            svc.Current.VideoEncoderPreset = VideoEncoderPreset.Quality;
            svc.Current.VideoExcludeWindowTitleBar = false;
            svc.Save();

            var loaded = new SettingsService(cfg).Current;
            Assert.Equal(VideoQuality.Custom, loaded.VideoQuality);
            Assert.Equal(VideoRateControlMode.Cbr, loaded.VideoRateControlMode);
            Assert.Equal(0, loaded.VideoCustomQp);
            Assert.Equal(75, loaded.VideoCustomBitrateMbps);
            Assert.Equal(VideoChromaFormat.Yuv444, loaded.VideoChromaFormat);
            Assert.Equal(VideoColorRange.Full, loaded.VideoColorRange);
            Assert.Equal(1, loaded.VideoKeyframeIntervalSeconds);
            Assert.Equal(120, loaded.VideoFps);
            Assert.Equal(VideoEncoderPreset.Quality, loaded.VideoEncoderPreset);
            Assert.False(loaded.VideoExcludeWindowTitleBar);
        }
        finally
        {
            try { Directory.Delete(tempDir, recursive: true); } catch { }
        }
    }

    [Fact]
    public async Task NativeDxgiDirectNvEncHardwareVerificationOriginal420And444AndLossless()
    {
        if (!NvEncDirectEncoder.IsNvEnc12Available() || !VideoAddonService.VerifyInstalledBinaryIntegrity(out string ffmpegPath))
            return; // Gracefully skip on headless CI runners without NVIDIA GPU / local FFmpeg

        var mon = ScreenCaptureService.GetPrimaryMonitorPhysicalRect();
        int capW = Math.Min(640, mon.Width & ~1);
        int capH = Math.Min(360, mon.Height & ~1);
        if (capW < 128 || capH < 128) return;

        string tempDir = Path.Combine(Path.GetTempPath(), $"SnipTen_nvenc_e2e_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            (string Name, VideoRecordingOptions Opts, string ExpectedPixFmt)[] cases =
            [
                ("orig_420_full", new VideoRecordingOptions(
                    mon.X, mon.Y, capW, capH, VideoOutputFormat.Mp4, 60, false, false, false, tempDir, "Test",
                    Quality: VideoQuality.Original, Preset: VideoEncoderPreset.Fast,
                    ChromaFormat: VideoChromaFormat.Yuv420, ColorRange: VideoColorRange.Full), "yuvj420p"),
                ("orig_444_full", new VideoRecordingOptions(
                    mon.X, mon.Y, capW, capH, VideoOutputFormat.Mp4, 60, false, false, false, tempDir, "Test",
                    Quality: VideoQuality.Original, Preset: VideoEncoderPreset.Fast,
                    ChromaFormat: VideoChromaFormat.Yuv444, ColorRange: VideoColorRange.Full), "yuvj444p"),
                ("custom_444_lossless", new VideoRecordingOptions(
                    mon.X, mon.Y, capW, capH, VideoOutputFormat.Mp4, 60, false, false, false, tempDir, "Test",
                    Quality: VideoQuality.Custom, Preset: VideoEncoderPreset.Veryfast,
                    RateControlMode: VideoRateControlMode.QualityVbr, CustomQp: 0, CustomBitrateMbps: 0,
                    ChromaFormat: VideoChromaFormat.Yuv444, ColorRange: VideoColorRange.Full, KeyframeIntervalSeconds: 1), "yuvj444p"),
                ("custom_cbr_120fps", new VideoRecordingOptions(
                    mon.X, mon.Y, capW, capH, VideoOutputFormat.Mp4, 120, false, false, false, tempDir, "Test",
                    Quality: VideoQuality.Custom, Preset: VideoEncoderPreset.Veryfast,
                    RateControlMode: VideoRateControlMode.Cbr, CustomBitrateMbps: 30,
                    ChromaFormat: VideoChromaFormat.Yuv420, ColorRange: VideoColorRange.Limited, KeyframeIntervalSeconds: 2), "yuv420p")
            ];

            foreach (var (name, opts, expectedPixFmt) in cases)
            {
                string outMp4 = Path.Combine(tempDir, $"{name}.mp4");
                using var rec = new NativeDxgiVideoRecorder(opts, outMp4);
                bool started = rec.Start(out string? startErr);
                if (!started)
                {
                    // On locked/RDP sessions DuplicateOutput can fail with E_ACCESSDENIED -> skip cleanly
                    if (startErr?.Contains("DuplicateOutput", StringComparison.OrdinalIgnoreCase) == true)
                        return;
                    Assert.Fail($"{name}: NativeDxgiVideoRecorder.Start failed: {startErr}");
                }

                Assert.True(rec.IsUsingDirectNvEnc, $"{name}: Expected Direct NVENC active!");
                await Task.Delay(350);
                var res = await rec.StopAndFinalizeAsync();
                Assert.True(res.Success, $"{name}: Finalize failed: {res.ErrorMessage}");
                Assert.True(File.Exists(outMp4) && new FileInfo(outMp4).Length > 1024, $"{name}: Output MP4 missing or too small");

                // Decode every single frame with FFmpeg and inspect stream info + zero decode errors
                var psi = new System.Diagnostics.ProcessStartInfo
                {
                    FileName = ffmpegPath,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardError = true
                };
                foreach (string a in new[] { "-hide_banner", "-i", outMp4, "-f", "null", "-" })
                    psi.ArgumentList.Add(a);

                using var proc = System.Diagnostics.Process.Start(psi)!;
                string stderr = await proc.StandardError.ReadToEndAsync();
                await proc.WaitForExitAsync();

                Assert.True(proc.ExitCode == 0, $"{name}: FFmpeg decode failed ({proc.ExitCode}): {stderr}");
                Assert.Contains("h264", stderr);
                Assert.Contains("bt709", stderr);
                Assert.True(
                    stderr.Contains(expectedPixFmt, StringComparison.OrdinalIgnoreCase) ||
                    (expectedPixFmt == "yuvj420p" && stderr.Contains("yuv420p(pc", StringComparison.OrdinalIgnoreCase)) ||
                    (expectedPixFmt == "yuvj444p" && stderr.Contains("yuv444p(pc", StringComparison.OrdinalIgnoreCase)),
                    $"{name}: Expected {expectedPixFmt} in FFmpeg output, got:\n{stderr}");
            }
        }
        finally
        {
            try { Directory.Delete(tempDir, recursive: true); } catch { }
        }
    }
}
