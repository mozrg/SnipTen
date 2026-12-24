using System.IO;
using System.Security.Cryptography;
using System.Text;
using SnipTen.Services;
using Xunit;

namespace SnipTen.Tests;

public sealed class UpdateVerificationTests
{
    [Fact]
    public void ParsesSha256SumsTextCorrectly()
    {
        string h1 = new('a', 64);
        string h2 = new('B', 64);
        string content = $"""
            # SHA-256 checksums
            {h1}  SnipTenSetup.exe
            {h2} *release/SnipTen-Standalone.exe
            invalid_line_here
            """;

        var map = UpdateService.ParseSha256Sums(content);

        Assert.Equal(2, map.Count);
        Assert.Equal(h1, map["SnipTenSetup.exe"]);
        Assert.Equal(h2.ToLowerInvariant(), map["SnipTen-Standalone.exe"]);
    }

    [Theory]
    [InlineData("sha256:0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef", "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef")]
    [InlineData("SHA256:ABCDEF0123456789ABCDEF0123456789ABCDEF0123456789ABCDEF0123456789", "abcdef0123456789abcdef0123456789abcdef0123456789abcdef0123456789")]
    [InlineData("md5:1234", null)]
    [InlineData("", null)]
    public void ParsesGitHubApiSha256Digest(string input, string? expected)
    {
        Assert.Equal(expected, UpdateService.ParseSha256Digest(input));
    }

    [Fact]
    public async Task VerifiesActualFileSha256AndRejectsTamperedFile()
    {
        string tmp = Path.Combine(Path.GetTempPath(), $"snipten_hash_test_{Guid.NewGuid():N}.bin");
        try
        {
            byte[] data = Encoding.UTF8.GetBytes("SnipTen release payload verification test");
            await File.WriteAllBytesAsync(tmp, data);
            string goodHash = Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant();
            string badHash = (goodHash[0] == '0' ? "1" : "0") + goodHash[1..];

            Assert.True(await UpdateService.VerifyFileSha256Async(tmp, goodHash));
            Assert.True(UpdateService.VerifyFileSha256(tmp, goodHash));
            Assert.False(await UpdateService.VerifyFileSha256Async(tmp, badHash));
            Assert.False(UpdateService.VerifyFileSha256(tmp, badHash));
        }
        finally
        {
            if (File.Exists(tmp)) File.Delete(tmp);
        }
    }

    [Fact]
    public void SelectsLocalizedUpdateNotesMatchingAppLanguageWithFallback()
    {
        string json = """
        {
          "v1.0.6": {
            "ru": ["Исправлена безопасность", "Добавлен SHA-256"],
            "en": ["Security fix", "Added SHA-256"],
            "de": ["Sicherheitsfix", "SHA-256 hinzugefügt"]
          }
        }
        """;

        var parsed = UpdateService.ParseLocalizedNotesJson(json, "v1.0.6");
        var info = new UpdateInfo
        {
            Version = new Version(1, 0, 6),
            TagName = "v1.0.6",
            ReleaseNotes = "Raw fallback",
            LocalizedNotes = parsed,
            ReleasePageUrl = "https://github.com/mozrg/SnipTen/releases/tag/v1.0.6"
        };

        Assert.Contains("Sicherheitsfix", info.GetLocalizedNotes("de"));
        Assert.Contains("Добавлен SHA-256", info.GetLocalizedNotes("ru-RU"));
        // Unlisted language falls back cleanly to English
        Assert.Contains("Added SHA-256", info.GetLocalizedNotes("fr"));
    }
}
