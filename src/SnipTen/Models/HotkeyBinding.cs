using System.Text;
using System.Text.Json.Serialization;
using System.Windows.Input;
using SnipTen.Native;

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

    public static bool IsModifierVirtualKey(uint vk) => vk is
        NativeMethods.VK_CONTROL or NativeMethods.VK_LCONTROL or NativeMethods.VK_RCONTROL or
        NativeMethods.VK_SHIFT or NativeMethods.VK_LSHIFT or NativeMethods.VK_RSHIFT or
        NativeMethods.VK_MENU or NativeMethods.VK_LMENU or NativeMethods.VK_RMENU or
        NativeMethods.VK_LWIN or NativeMethods.VK_RWIN;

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

    public static string FormatModifiersPreview(bool ctrl, bool alt, bool shift, bool win, string promptText)
    {
        var parts = new List<string>(5);
        if (ctrl) parts.Add("Ctrl");
        if (alt) parts.Add("Alt");
        if (shift) parts.Add("Shift");
        if (win) parts.Add("Win");
        if (parts.Count == 0) return promptText;
        parts.Add("...");
        return string.Join(" + ", parts);
    }

    public static string FormatVirtualKeyName(int vk)
    {
        if (vk is >= 0x41 and <= 0x5A) return ((char)vk).ToString();
        if (vk is >= 0x30 and <= 0x39) return ((char)vk).ToString();
        if (vk is >= 0x70 and <= 0x87) return $"F{vk - 0x6F}";
        if (vk is >= 0x60 and <= 0x69) return $"Num{vk - 0x60}";

        string? known = vk switch
        {
            0x08 => "Backspace",
            0x09 => "Tab",
            0x0D => "Enter",
            0x13 => "Pause",
            0x14 => "CapsLock",
            0x1B => "Esc",
            0x20 => "Space",
            0x21 => "PgUp",
            0x22 => "PgDn",
            0x23 => "End",
            0x24 => "Home",
            0x25 => "Left",
            0x26 => "Up",
            0x27 => "Right",
            0x28 => "Down",
            0x2C => "PrtSc",
            0x2D => "Insert",
            0x2E => "Delete",
            0x5D => "Menu",
            0x6A => "Num*",
            0x6B => "Num+",
            0x6D => "Num-",
            0x6E => "Num.",
            0x6F => "Num/",
            0x90 => "NumLock",
            0x91 => "ScrollLock",
            0xA6 => "BrowserBack",
            0xA7 => "BrowserFwd",
            0xA8 => "BrowserRefresh",
            0xAC => "BrowserHome",
            0xAD => "VolMute",
            0xAE => "VolDown",
            0xAF => "VolUp",
            0xB0 => "MediaNext",
            0xB1 => "MediaPrev",
            0xB2 => "MediaStop",
            0xB3 => "MediaPlay",
            0xB4 => "Mail",
            0xB5 => "Media",
            0xB6 => "App1",
            0xB7 => "App2",
            0xBA => ";",
            0xBB => "=",
            0xBC => ",",
            0xBD => "-",
            0xBE => ".",
            0xBF => "/",
            0xC0 => "`",
            0xDB => "[",
            0xDC => "\\",
            0xDD => "]",
            0xDE => "'",
            _ => null
        };

        if (known != null) return known;

        // Win32 scan-code fallback for any exotic international / hardware key
        try
        {
            uint scan = NativeMethods.MapVirtualKey((uint)vk, 0);
            if (scan != 0)
            {
                var sb = new StringBuilder(64);
                int len = NativeMethods.GetKeyNameText((int)(scan << 16), sb, sb.Capacity);
                if (len > 0)
                    return sb.ToString();
            }
        }
        catch { }

        var wpfKey = KeyInterop.KeyFromVirtualKey(vk);
        return wpfKey != Key.None ? wpfKey.ToString() : $"Key 0x{vk:X2}";
    }
}
