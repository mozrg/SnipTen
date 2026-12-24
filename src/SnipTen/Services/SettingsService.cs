using System.IO;
using System.Text.Json;
using Microsoft.Win32;
using SnipTen.Models;

namespace SnipTen.Services;

public sealed class SettingsService
{
    private const string RunRegistryPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string AutostartValueName = "SnipTen";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true
    };

    private readonly string _settingsPath;

    public AppSettings Current { get; private set; }

    public SettingsService()
    {
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var dir = Path.Combine(appData, "SnipTen");
        Directory.CreateDirectory(dir);
        _settingsPath = Path.Combine(dir, "settings.json");
        Current = LoadInternal();
    }

    private AppSettings LoadInternal()
    {
        try
        {
            if (File.Exists(_settingsPath))
            {
                var json = File.ReadAllText(_settingsPath);
                bool hasCustomHotkeys = json.Contains("\"CustomCaptureHotkey\"", StringComparison.Ordinal);
                var loaded = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions);
                if (loaded != null)
                {
                    if (string.IsNullOrWhiteSpace(loaded.AutoSaveFolder))
                        loaded.AutoSaveFolder = AppSettings.GetDefaultScreenshotsFolder();
                    loaded.EnsureHotkeysInitialized(migratedFromLegacy: !hasCustomHotkeys);
                    loaded.StartWithWindows = IsAutostartEnabledInRegistry();
                    return loaded;
                }
            }
        }
        catch
        {
            // Fall back to defaults on corrupt settings file
        }

        var defaults = new AppSettings
        {
            StartWithWindows = IsAutostartEnabledInRegistry()
        };
        return defaults;
    }

    public void Save(AppSettings? updated = null)
    {
        if (updated != null)
            Current = updated;

        try
        {
            ApplyAutostart(Current.StartWithWindows, Current.RunAsAdminForGames);
            var json = JsonSerializer.Serialize(Current, JsonOptions);
            File.WriteAllText(_settingsPath, json);
        }
        catch
        {
            // Ignore IO errors gracefully
        }
    }

    private static bool IsAutostartEnabledInRegistry()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunRegistryPath, writable: false);
            var val = key?.GetValue(AutostartValueName) as string;
            if (!string.IsNullOrWhiteSpace(val)) return true;
        }
        catch { }

        return ElevationService.IsElevatedAutostartTaskPresent();
    }

    private static void ApplyAutostart(bool enabled, bool runAsAdminForGames)
    {
        try
        {
            var exePath = Environment.ProcessPath;
            if (enabled && runAsAdminForGames && ElevationService.IsRunningAsAdmin && !string.IsNullOrWhiteSpace(exePath))
            {
                // Use Task Scheduler with RL HIGHEST so elevated autostart launches cleanly without UAC on every reboot
                if (ElevationService.ConfigureElevatedAutostartTask(true, exePath))
                {
                    using var runKey = Registry.CurrentUser.OpenSubKey(RunRegistryPath, writable: true);
                    runKey?.DeleteValue(AutostartValueName, throwOnMissingValue: false);
                    return;
                }
            }

            if (ElevationService.IsRunningAsAdmin)
                ElevationService.ConfigureElevatedAutostartTask(false, exePath);

            using var key = Registry.CurrentUser.OpenSubKey(RunRegistryPath, writable: true);
            if (key == null) return;

            if (enabled)
            {
                if (!string.IsNullOrWhiteSpace(exePath))
                {
                    key.SetValue(AutostartValueName, $"\"{exePath}\" --minimized");
                }
            }
            else
            {
                key.DeleteValue(AutostartValueName, throwOnMissingValue: false);
            }
        }
        catch
        {
            // Non-fatal if restricted by policy
        }
    }
}
