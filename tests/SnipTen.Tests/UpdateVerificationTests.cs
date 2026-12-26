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

    [Fact]
    public void UpdateChangelogParserGroupsFlatMultilingualBulletsAndSplitsLeadAndDetail()
    {
        string raw = """
            - Новый нативный GPU-движок записи видео (DXGI + NVENC): стабильные 60 FPS в играх и мгновенное сохранение.
            - Улучшена плавность прокрутки — добавлено автозакрытие выпадающих списков.
            - Исправлен сбой при коротких стрелках в редакторе снимков.
            - **Full Changelog**: https://github.com/mozrg/SnipTen/compare/v1.0.15...v1.0.16
            """;

        var sections = UpdateChangelogParser.Parse(raw);

        Assert.Equal(3, sections.Count);
        Assert.Equal(ChangelogCategory.New, sections[0].Category);
        Assert.Equal(ChangelogCategory.Improved, sections[1].Category);
        Assert.Equal(ChangelogCategory.Fixed, sections[2].Category);

        // Lead + Detail split preserves parentheses inside lead and capitalizes detail cleanly
        var newItem = Assert.Single(sections[0].Items);
        Assert.Equal("Новый нативный GPU-движок записи видео (DXGI + NVENC)", newItem.Lead);
        Assert.Equal("Стабильные 60 FPS в играх и мгновенное сохранение.", newItem.Detail);

        var impItem = Assert.Single(sections[1].Items);
        Assert.Equal("Улучшена плавность прокрутки", impItem.Lead);
        Assert.Equal("Добавлено автозакрытие выпадающих списков.", impItem.Detail);

        var fixItem = Assert.Single(sections[2].Items);
        Assert.Null(fixItem.Lead);
        Assert.Contains("Исправлен сбой", fixItem.Detail);
    }

    [Fact]
    public void UpdateChangelogParserPreservesExplicitMarkdownHeadingsAndHandlesEmptyInput()
    {
        Assert.Empty(UpdateChangelogParser.Parse(null));
        Assert.Empty(UpdateChangelogParser.Parse("   \n---  "));

        string md = """
            ## What's Changed
            ### New Features
            - **Hardware NVENC**: Zero-copy D3D11 encoding with `nvEncodeAPI64.dll`.
            ### Bug Fixes
            - Fixed ComboBox dropdown staying open while scrolling.
            """;

        var sections = UpdateChangelogParser.Parse(md);
        Assert.Equal(2, sections.Count);
        Assert.Equal(ChangelogCategory.New, sections[0].Category);
        Assert.Equal("New Features", sections[0].Title);
        Assert.Equal("Hardware NVENC", sections[0].Items[0].Lead);
        Assert.Equal("Zero-copy D3D11 encoding with nvEncodeAPI64.dll.", sections[0].Items[0].Detail);

        Assert.Equal(ChangelogCategory.Fixed, sections[1].Category);
        Assert.Equal("Bug Fixes", sections[1].Title);
    }
}
