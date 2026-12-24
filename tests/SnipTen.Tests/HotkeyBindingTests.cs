using SnipTen.Models;
using Xunit;

namespace SnipTen.Tests;

public sealed class HotkeyBindingTests
{
    [Theory]
    [InlineData(0x2C, false, false, false, false, "PrtSc")]
    [InlineData(0x08, true, false, false, false, "Ctrl + Backspace")]
    [InlineData(0x2E, false, true, false, false, "Shift + Delete")]
    [InlineData(0x53, false, true, false, true, "Shift + Win + S")]
    [InlineData(0x1B, false, false, true, false, "Alt + Esc")]
    [InlineData(0x87, true, false, true, false, "Ctrl + Alt + F24")]
    public void FormatsAnyKeyAndModifierCombinationCleanly(
        int vk, bool ctrl, bool shift, bool alt, bool win, string expected)
    {
        var binding = new HotkeyBinding
        {
            VirtualKey = vk,
            Ctrl = ctrl,
            Shift = shift,
            Alt = alt,
            Win = win
        };

        Assert.True(binding.IsEnabled);
        Assert.Equal(expected, binding.FormatDisplay());
    }

    [Fact]
    public void MatchesOnlyExactModifierAndKeyCombination()
    {
        var binding = new HotkeyBinding { VirtualKey = 0x53, Ctrl = true, Shift = true };

        Assert.True(binding.Matches(0x53, ctrl: true, shift: true, alt: false, win: false));
        Assert.False(binding.Matches(0x53, ctrl: true, shift: true, alt: true, win: false));
        Assert.False(binding.Matches(0x52, ctrl: true, shift: true, alt: false, win: false));
    }
}
