using System.Windows;
using System.Windows.Interop;
using Microsoft.Win32;
using SnipTen.Models;
using SnipTen.Native;
using WpfApplication = System.Windows.Application;

namespace SnipTen.Services;

public sealed class ThemeService
{
    private ResourceDictionary? _activeThemeDict;

    public bool IsDarkActive { get; private set; } = true;

    public event Action<bool>? ThemeChanged;

    public void ApplyTheme(AppThemePreference preference)
    {
        bool useDark = preference switch
        {
            AppThemePreference.Dark => true,
            AppThemePreference.Light => false,
            _ => !IsSystemLightTheme()
        };

        IsDarkActive = useDark;
        var uri = new Uri(useDark ? "Themes/DarkTheme.xaml" : "Themes/LightTheme.xaml", UriKind.Relative);
        var dict = new ResourceDictionary { Source = uri };

        var merged = WpfApplication.Current?.Resources.MergedDictionaries;
        if (merged != null)
        {
            if (_activeThemeDict != null)
                merged.Remove(_activeThemeDict);
            merged.Insert(0, dict);
        }

        _activeThemeDict = dict;

        if (WpfApplication.Current != null)
        {
            foreach (Window win in WpfApplication.Current.Windows)
            {
                ApplyWindowDarkFrame(win, useDark);
            }
        }

        ThemeChanged?.Invoke(useDark);
    }

    public static void ApplyWindowDarkFrame(Window window, bool isDark)
    {
        try
        {
            var hwnd = new WindowInteropHelper(window).Handle;
            if (hwnd == IntPtr.Zero) return;
            int value = isDark ? 1 : 0;
            NativeMethods.DwmSetWindowAttribute(hwnd, NativeMethods.DWMWA_USE_IMMERSIVE_DARK_MODE, ref value, sizeof(int));
        }
        catch
        {
            // Ignore on older Win10 builds
        }
    }

    private static bool IsSystemLightTheme()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            if (key?.GetValue("AppsUseLightTheme") is int val)
                return val != 0;
        }
        catch
        {
            // Default to dark theme if registry read fails
        }
        return false;
    }
}
