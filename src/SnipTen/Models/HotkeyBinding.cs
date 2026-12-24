using System.Text.Json.Serialization;
using System.Windows.Input;

namespace SnipTen.Models;

public sealed class HotkeyBinding
{
    public int VirtualKey { get; set; }
    public bool Ctrl { get; set; }
    public bool Shift { get; set; }
    public bool Alt { get; set; }
    public bool Win { get; set; }

    [JsonIgnore]
    public bool IsEnabled => VirtualKey > 0;

    public bool Matches(uint vkCode, bool ctrl, bool shift, bool alt, bool win)
    {
        return VirtualKey > 0
            && (uint)VirtualKey == vkCode
            && Ctrl == ctrl
            && Shift == shift
            && Alt == alt
            && Win == win;
    }

    public HotkeyBinding Clone() => new()
    {
        VirtualKey = VirtualKey,
        Ctrl = Ctrl,
        Shift = Shift,
        Alt = Alt,
        Win = Win
    };

    public string FormatDisplay(string disabledText = "Отключено")
    {
        if (VirtualKey <= 0) return disabledText;

        var parts = new List<string>(5);
        if (Ctrl) parts.Add("Ctrl");
        if (Alt) parts.Add("Alt");
        if (Shift) parts.Add("Shift");
        if (Win) parts.Add("Win");
        parts.Add(FormatVirtualKeyName(VirtualKey));
        return string.Join(" + ", parts);
    }

    public static bool IsModifierKey(Key key) => key is
        Key.LeftCtrl or Key.RightCtrl or
        Key.LeftShift or Key.RightShift or
        Key.LeftAlt or Key.RightAlt or
        Key.LWin or Key.RWin or
        Key.System or Key.None;

    public static HotkeyBinding? FromKeyEvent(Key key, ModifierKeys modifiers)
    {
        if (IsModifierKey(key)) return null;
        int vk = KeyInterop.VirtualKeyFromKey(key);
        if (vk <= 0) return null;

        return new HotkeyBinding
        {
            VirtualKey = vk,
            Ctrl = modifiers.HasFlag(ModifierKeys.Control),
            Shift = modifiers.HasFlag(ModifierKeys.Shift),
            Alt = modifiers.HasFlag(ModifierKeys.Alt),
            Win = modifiers.HasFlag(ModifierKeys.Windows)
        };
    }

    public static string FormatVirtualKeyName(int vk)
    {
        if (vk is >= 0x41 and <= 0x5A) return ((char)vk).ToString();
        if (vk is >= 0x30 and <= 0x39) return ((char)vk).ToString();
        if (vk is >= 0x70 and <= 0x87) return $"F{vk - 0x6F}";
        if (vk is >= 0x60 and <= 0x69) return $"Num{vk - 0x60}";

        return vk switch
        {
            0x2C => "PrtSc",
            0x20 => "Space",
            0x09 => "Tab",
            0x0D => "Enter",
            0x13 => "Pause",
            0x2D => "Insert",
            0x2E => "Delete",
            0x24 => "Home",
            0x23 => "End",
            0x21 => "PgUp",
            0x22 => "PgDn",
            0x25 => "Left",
            0x26 => "Up",
            0x27 => "Right",
            0x28 => "Down",
            0xBA => ";",
            0xBB => "+",
            0xBC => ",",
            0xBD => "-",
            0xBE => ".",
            0xBF => "/",
            0xC0 => "`",
            0xDB => "[",
            0xDC => "\\",
            0xDD => "]",
            0xDE => "'",
            0x6A => "Num*",
            0x6B => "Num+",
            0x6D => "Num-",
            0x6E => "Num.",
            0x6F => "Num/",
            _ => KeyInterop.KeyFromVirtualKey(vk).ToString()
        };
    }
}
