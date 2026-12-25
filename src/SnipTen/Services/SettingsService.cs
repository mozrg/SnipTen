using System.IO;
using System.Text;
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
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        AllowTrailingCommas = true,
        ReadCommentHandling = JsonCommentHandling.Skip
    };

    private readonly string _settingsPath;
    private readonly string _backupPath;
    private readonly bool _syncRegistry;
    private readonly object _saveLock = new();

    public AppSettings Current { get; private set; }

    public SettingsService()
    {
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var dir = Path.Combine(appData, "SnipTen");
        Directory.CreateDirectory(dir);
        _settingsPath = Path.Combine(dir, "settings.json");
        _backupPath = _settingsPath + ".bak";
        _syncRegistry = true;
        Current = LoadInternal();
    }

    /// <summary>
    /// Isolated constructor for automated tests (never touches HKCU\Run or user %AppData%).
    /// </summary>
    internal SettingsService(string customSettingsPath)
    {
        string? dir = Path.GetDirectoryName(customSettingsPath);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);
        _settingsPath = customSettingsPath;
        _backupPath = customSettingsPath + ".bak";
        _syncRegistry = false;
        Current = LoadInternal();
    }

    private AppSettings LoadInternal()
    {
        AppSettings? loaded = TryLoadFromFile(_settingsPath, out bool hasCustomHotkeys, out bool hasAutostartKey);
        if (loaded == null && File.Exists(_backupPath))
        {
            loaded = TryLoadFromFile(_backupPath, out hasCustomHotkeys, out hasAutostartKey);
            if (loaded != null)
            {
                // Restore primary settings file from healthy backup automatically
                try { File.Copy(_backupPath, _settingsPath, overwrite: true); } catch { }
            }
        }

        if (loaded != null)
        {
            loaded.EnsureHotkeysInitialized(migratedFromLegacy: !hasCustomHotkeys);
            loaded.EnsureDefaultsValid();
            loaded.RunAsAdminForGames = false;

            if (_syncRegistry)
            {
                bool regEnabled = IsAutostartEnabledInRegistry();
                if (hasAutostartKey)
                {
                    // Preserve user's StartWithWindows setting across updates (even if legacy task was removed
                    // or exe path changed) instead of silently resetting it to false!
                    if (loaded.StartWithWindows)
                        ApplyAutostart(true);
                    else if (regEnabled)
                        ApplyAutostart(false);
                }
                else
                {
                    loaded.StartWithWindows = regEnabled;
                }
            }

            return loaded;
        }

        var defaults = new AppSettings
        {
            StartWithWindows = _syncRegistry && IsAutostartEnabledInRegistry()
        };
        defaults.EnsureDefaultsValid();
        return defaults;
    }

    private static AppSettings? TryLoadFromFile(string path, out bool hasCustomHotkeys, out bool hasAutostartKey)
    {
        hasCustomHotkeys = false;
        hasAutostartKey = false;
        try
        {
            if (!File.Exists(path)) return null;
            var json = File.ReadAllText(path, Encoding.UTF8);
            if (string.IsNullOrWhiteSpace(json)) return null;

            hasCustomHotkeys = json.Contains("\"CustomCaptureHotkey\"", StringComparison.OrdinalIgnoreCase);
            hasAutostartKey = json.Contains("\"StartWithWindows\"", StringComparison.OrdinalIgnoreCase);
            return JsonSerializer.Deserialize<AppSettings>(json, JsonOptions);
        }
        catch
        {
            return null;
        }
    }

    public void Save(AppSettings? updated = null) => SaveInternal(updated, syncAutostartRegistry: true);

    /// <summary>
    /// Exports current settings to a clean portable UTF-8 JSON backup file.
    /// </summary>
    public void ExportToFile(string filePath)
    {
        string? dir = Path.GetDirectoryName(filePath);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);

        var json = JsonSerializer.Serialize(Current, JsonOptions);
        File.WriteAllText(filePath, json, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
    }

    /// <summary>
    /// Imports settings from a JSON backup file, validates all fields/hotkeys, and saves atomically.
    /// </summary>
    public bool TryImportFromFile(string filePath, out string? errorMessage)
    {
        errorMessage = null;
        try
        {
            if (!File.Exists(filePath))
            {
                errorMessage = "FILE_NOT_FOUND";
                return false;
            }

            string json = File.ReadAllText(filePath, Encoding.UTF8);
            if (string.IsNullOrWhiteSpace(json))
            {
                errorMessage = "EMPTY_FILE";
                return false;
            }

            bool hasCustomHotkeys = json.Contains("\"CustomCaptureHotkey\"", StringComparison.OrdinalIgnoreCase);
            var imported = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions);
            if (imported == null)
            {
                errorMessage = "INVALID_JSON";
                return false;
            }

            imported.EnsureHotkeysInitialized(migratedFromLegacy: !hasCustomHotkeys);
            imported.EnsureDefaultsValid();
            imported.RunAsAdminForGames = false;
            Save(imported);
            return true;
        }
        catch (Exception ex)
        {
            errorMessage = ex.Message;
            return false;
        }
    }

    /// <summary>
    /// Persists settings atomically without touching the registry (ideal for window drag/resize bounds).
    /// </summary>
    public void SaveBoundsOnly() => SaveInternal(null, syncAutostartRegistry: false);

    private void SaveInternal(AppSettings? updated, bool syncAutostartRegistry)
    {
        lock (_saveLock)
        {
            if (updated != null)
                Current = updated;

            try
            {
                if (_syncRegistry && syncAutostartRegistry)
                    ApplyAutostart(Current.StartWithWindows);

                var json = JsonSerializer.Serialize(Current, JsonOptions);
                string tmpPath = _settingsPath + ".tmp";

                using (var fs = new FileStream(tmpPath, FileMode.Create, FileAccess.Write, FileShare.None))
                using (var writer = new StreamWriter(fs, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false)))
                {
                    writer.Write(json);
                    writer.Flush();
                    fs.Flush(flushToDisk: true);
                }

                if (File.Exists(_settingsPath))
                {
                    try { File.Copy(_settingsPath, _backupPath, overwrite: true); } catch { }
                }

                File.Move(tmpPath, _settingsPath, overwrite: true);
            }
            catch
            {
                // Ignore IO errors gracefully
            }
        }
    }

    private static bool IsAutostartEnabledInRegistry()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunRegistryPath, writable: false);
            var val = key?.GetValue(AutostartValueName) as string;
            return !string.IsNullOrWhiteSpace(val);
        }
        catch
        {
            return false;
        }
    }

    private static void ApplyAutostart(bool enabled)
    {
        try
        {
            // Standard per-user non-elevated autostart only (never create elevated scheduled tasks in %LOCALAPPDATA%)
            using var key = Registry.CurrentUser.OpenSubKey(RunRegistryPath, writable: true);
            if (key == null) return;

            if (enabled)
            {
                var exePath = Environment.ProcessPath;
                if (!string.IsNullOrWhiteSpace(exePath))
                {
                    string expected = $"\"{exePath}\" --minimized";
                    string? current = key.GetValue(AutostartValueName) as string;
                    if (!string.Equals(current, expected, StringComparison.OrdinalIgnoreCase))
                        key.SetValue(AutostartValueName, expected);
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
