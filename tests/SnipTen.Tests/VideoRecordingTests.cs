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
}
