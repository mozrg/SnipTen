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
}
