using System.Windows;
using SnipTen.Services;
using Xunit;
using WpfRect = System.Windows.Rect;

namespace SnipTen.Tests;

public sealed class PersonalDataRedactionTests
{
    private static List<OcrWordToken> MakeLine(string text, double startX = 40, double y = 40, double wordGap = 8)
    {
        var words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var list = new List<OcrWordToken>(words.Length);
        double x = startX;
        foreach (string w in words)
        {
            double width = Math.Max(14, w.Length * 9);
            list.Add(new OcrWordToken(w, new WpfRect(x, y, width, 20)));
            x += width + wordGap;
        }
        return list;
    }

    [Theory]
    [InlineData("Contact: alex.petrov@example.com for invoice", "alex.petrov@example.com")]
    [InlineData("user+billing@sub.company.co.uk", "user+billing@sub.company.co.uk")]
    [InlineData("Почта: support @ snipten.org", "support @ snipten.org")]
    public void DetectsEmailsIncludingOcrSpacesAroundAt(string line, string expectedFragment)
    {
        var hits = PersonalDataRedactionService.ExtractHitsFromLines(
            [MakeLine(line)], scale: 1.0, pad: 0, origW: 1200, origH: 800);

        var email = Assert.Single(hits, h => h.Kind == PersonalDataKind.Email);
        Assert.Equal(expectedFragment, email.MatchedText);
        Assert.True(email.Bounds.Width > 20);
        Assert.True(email.Bounds.Height > 10);
    }

    [Theory]
    [InlineData("Телефон: +7 (999) 123-45-67")]
    [InlineData("Тел. 8 916 555-01-99")]
    [InlineData("Call +1 (415) 555-0199 now")]
    [InlineData("UA: +380 67 123 45 67")]
    [InlineData("DE: +49 30 1234567")]
    [InlineData("Local (495) 777-88-99")]
    [InlineData("Office (415) 555-0199")]
    public void DetectsInternationalAndLocalPhoneNumbers(string line)
    {
        var hits = PersonalDataRedactionService.ExtractHitsFromLines(
            [MakeLine(line)], scale: 1.0, pad: 0, origW: 1200, origH: 800);

        Assert.Contains(hits, h => h.Kind == PersonalDataKind.Phone);
    }

    [Theory]
    [InlineData("Card: 4532 0151 1283 0366")] // Luhn-valid Visa
    [InlineData("Card: 4532-0151-1283-0366")]
    [InlineData("5425233430109903")]           // Luhn-valid Mastercard (unspaced)
    [InlineData("3782 8224 6310 005")]         // Luhn-valid 15-digit Amex
    [InlineData("4276 3800 1234 5678")]        // Classic 4x4 grouped card
    public void DetectsBankCardNumbers(string line)
    {
        var hits = PersonalDataRedactionService.ExtractHitsFromLines(
            [MakeLine(line)], scale: 1.0, pad: 0, origW: 1200, origH: 800);

        Assert.Contains(hits, h => h.Kind == PersonalDataKind.BankCard);
    }

    [Theory]
    [InlineData("Order #4821 paid on 2026-12-25")]
    [InlineData("Date: 25.12.2026 at 14:35:00")]
    [InlineData("Server IP 192.168.100.254:8080")]
    [InlineData("Price: 12 450 RUB, SKU 987654321")]
    [InlineData("Tracking ID 12345678901234")] // 14 digits, fails Luhn, not 4x4 grouped
    [InlineData("Just normal text @mention without domain")]
    public void DoesNotFlagDatesOrdersIpsOrInvalidNumbers(string line)
    {
        var hits = PersonalDataRedactionService.ExtractHitsFromLines(
            [MakeLine(line)], scale: 1.0, pad: 0, origW: 1200, origH: 800);

        Assert.Empty(hits);
    }

    [Fact]
    public void MapsScaledPaddedMultiWordCoordinatesBackToOriginalImageSpace()
    {
        // Simulate scale=2.0 and pad=24 for a 4-word card number at original X=100..280, Y=50..65
        const double scale = 2.0;
        const int pad = 24;
        var tokens = new List<OcrWordToken>
        {
            new("Card:", new WpfRect(pad + 20 * scale, pad + 50 * scale, 40 * scale, 15 * scale)),
            new("4532", new WpfRect(pad + 100 * scale, pad + 50 * scale, 35 * scale, 15 * scale)),
            new("7562", new WpfRect(pad + 145 * scale, pad + 50 * scale, 35 * scale, 15 * scale)),
            new("7902", new WpfRect(pad + 190 * scale, pad + 50 * scale, 35 * scale, 15 * scale)),
            new("4115", new WpfRect(pad + 235 * scale, pad + 50 * scale, 45 * scale, 15 * scale))
        };

        var hits = PersonalDataRedactionService.ExtractHitsFromLines(
            [tokens], scale, pad, origW: 400, origH: 200);

        var hit = Assert.Single(hits, h => h.Kind == PersonalDataKind.BankCard);
        // Original span is X=100..280, Y=50..65 with safety margin (-5/+5 on X, -3/+3 on Y)
        Assert.InRange(hit.Bounds.Left, 94.9, 95.1);
        Assert.InRange(hit.Bounds.Right, 284.9, 285.1);
        Assert.InRange(hit.Bounds.Top, 46.9, 47.1);
        Assert.InRange(hit.Bounds.Bottom, 67.9, 68.1);
    }

    [Fact]
    public void MergesDuplicateOverlappingHitsFromMultipleOcrPasses()
    {
        var hits = new List<SensitiveRegion>
        {
            new(new WpfRect(100, 50, 160, 22), PersonalDataKind.Email, "a@b.com"),
            new(new WpfRect(104, 51, 158, 22), PersonalDataKind.Email, "a@b.com"),
            new(new WpfRect(100, 120, 140, 22), PersonalDataKind.Phone, "+7 999 123-45-67")
        };

        var merged = PersonalDataRedactionService.MergeOverlappingHits(hits);

        Assert.Equal(2, merged.Count);
        Assert.Equal(100, merged[0].Bounds.Left);
        Assert.Equal(262, merged[0].Bounds.Right);
    }

    [Theory]
    [InlineData("4532015112830366", true)]
    [InlineData("5425233430109903", true)]
    [InlineData("4532015112830367", false)]
    [InlineData("12345678901234", false)]
    public void LuhnChecksumValidatesCorrectly(string digits, bool expected)
    {
        Assert.Equal(expected, PersonalDataRedactionService.PassesLuhn(digits));
    }
}
