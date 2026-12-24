using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Win32;

namespace SnipTen.Installer;

internal sealed class PreConfigHotkey
{
    public int VirtualKey { get; set; }
    public bool Ctrl { get; set; }
    public bool Shift { get; set; }
    public bool Alt { get; set; }
    public bool Win { get; set; }

    public string FormatDisplay()
    {
        if (VirtualKey <= 0) return "Отключено";
        var parts = new List<string>(5);
        if (Ctrl) parts.Add("Ctrl");
        if (Alt) parts.Add("Alt");
        if (Shift) parts.Add("Shift");
        if (Win) parts.Add("Win");
        parts.Add(FormatVk(VirtualKey));
        return string.Join(" + ", parts);
    }

    private static string FormatVk(int vk)
    {
        if (vk is >= 0x41 and <= 0x5A) return ((char)vk).ToString();
        if (vk is >= 0x30 and <= 0x39) return ((char)vk).ToString();
        if (vk is >= 0x70 and <= 0x87) return $"F{vk - 0x6F}";
        if (vk is >= 0x60 and <= 0x69) return $"Num{vk - 0x60}";
        return vk switch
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
            0x2C => "PrtSc",
            0x2D => "Insert",
            0x2E => "Delete",
            0x5D => "Menu",
            0x90 => "NumLock",
            0x91 => "ScrollLock",
            _ => System.Windows.Input.KeyInterop.KeyFromVirtualKey(vk).ToString()
        };
    }

    public JsonObject ToJson() => new()
    {
        ["VirtualKey"] = VirtualKey,
        ["Ctrl"] = Ctrl,
        ["Shift"] = Shift,
        ["Alt"] = Alt,
        ["Win"] = Win
    };

    public static PreConfigHotkey? FromJson(JsonNode? node)
    {
        if (node is not JsonObject o) return null;
        return new PreConfigHotkey
        {
            VirtualKey = o["VirtualKey"] is JsonValue v && v.TryGetValue<int>(out int vk) ? vk : 0,
            Ctrl = o["Ctrl"] is JsonValue c && c.TryGetValue<bool>(out bool cb) && cb,
            Shift = o["Shift"] is JsonValue s && s.TryGetValue<bool>(out bool sb) && sb,
            Alt = o["Alt"] is JsonValue a && a.TryGetValue<bool>(out bool ab) && ab,
            Win = o["Win"] is JsonValue w && w.TryGetValue<bool>(out bool wb) && wb
        };
    }
}

internal sealed class PreConfigSettings
{
    public string Language { get; set; } = "ru";
    public int Theme { get; set; } = 0; // 0=System, 1=Dark, 2=Light
    public int PostCaptureBehavior { get; set; } = 0; // 0=OpenEditor, 1=QuietToast, 2=QuickMarkup
    public bool CaptureOnPrintScreen { get; set; } = true;
    public PreConfigHotkey CustomCaptureHotkey { get; set; } = new() { Ctrl = true, Shift = true, VirtualKey = 0x53 };
    public PreConfigHotkey CustomRepeatHotkey { get; set; } = new() { Ctrl = true, Shift = true, VirtualKey = 0x52 };
    public bool ShowMagnifierLoupe { get; set; } = true;
    public bool AutoRedactPersonalDataEnabled { get; set; } = true;
    public bool AutoCopyToClipboard { get; set; } = true;
    public bool AutoSaveScreenshots { get; set; } = true;
    public string AutoSaveFolder { get; set; } = GetDefaultScreenshotsFolder();
    public List<int> EnabledSaveFormats { get; set; } = [0]; // 0=Png
    public bool SmoothScrolling { get; set; } = true;
    public bool EnableAnimations { get; set; } = true;
    public bool RememberWindowBounds { get; set; } = true;
    public bool MinimizeToTrayOnClose { get; set; } = true;
    public bool AutoCheckUpdates { get; set; } = true;

    public static string GetDefaultScreenshotsFolder()
    {
        var pictures = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures);
        if (string.IsNullOrWhiteSpace(pictures))
            pictures = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        return Path.Combine(pictures, "Screenshots");
    }
}

internal sealed class InstallOptions
{
    public string InstallDirectory { get; set; } = InstallEngine.DefaultInstallDir;
    public bool CreateDesktopShortcut { get; set; } = true;
    public bool CreateStartMenuShortcut { get; set; } = true;
    public bool StartWithWindows { get; set; } = true;
    public bool LaunchAfterInstall { get; set; } = true;
    public PreConfigSettings AppConfig { get; set; } = new();
}

internal static class InstallEngine
{
    public const string AppName = "SnipTen";
    public const string PayloadResourceName = "SnipTen.Payload.gz";
    private const string UninstallRegKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\SnipTen";
    private const string RunRegKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

    public static string SettingsFilePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        AppName,
        "settings.json");

    public static string InstallerVersion
    {
        get
        {
            var v = Assembly.GetExecutingAssembly().GetName().Version;
            return v != null ? $"{v.Major}.{v.Minor}.{Math.Max(0, v.Build)}" : "1.0.0";
        }
    }

    public static string DefaultInstallDir => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Programs",
        AppName);

    public static string DesktopShortcutPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
        $"{AppName}.lnk");

    public static string StartMenuShortcutPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.Programs),
        $"{AppName}.lnk");

    public static bool HasEmbeddedPayload =>
        Assembly.GetExecutingAssembly().GetManifestResourceInfo(PayloadResourceName) != null;

    public static string? GetExistingInstallDir()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(UninstallRegKey, false);
            return key?.GetValue("InstallLocation") as string;
        }
        catch { return null; }
    }

    public static PreConfigSettings LoadExistingAppSettings()
    {
        var cfg = new PreConfigSettings();
        try
        {
            if (!File.Exists(SettingsFilePath)) return cfg;
            var root = JsonNode.Parse(File.ReadAllText(SettingsFilePath))?.AsObject();
            if (root == null) return cfg;

            if (root["Language"]?.GetValue<string>() is string lang && !string.IsNullOrWhiteSpace(lang))
                cfg.Language = lang;
            if (root["Theme"] is JsonValue tv && tv.TryGetValue<int>(out int theme))
                cfg.Theme = Math.Clamp(theme, 0, 2);
            if (root["PostCaptureBehavior"] is JsonValue pv && pv.TryGetValue<int>(out int post))
                cfg.PostCaptureBehavior = Math.Clamp(post, 0, 2);
            if (root["CaptureOnPrintScreen"] is JsonValue ps && ps.TryGetValue<bool>(out bool printSc))
                cfg.CaptureOnPrintScreen = printSc;
            if (PreConfigHotkey.FromJson(root["CustomCaptureHotkey"]) is PreConfigHotkey ch)
                cfg.CustomCaptureHotkey = ch;
            if (PreConfigHotkey.FromJson(root["CustomRepeatHotkey"]) is PreConfigHotkey rh)
                cfg.CustomRepeatHotkey = rh;
            if (root["ShowMagnifierLoupe"] is JsonValue ml && ml.TryGetValue<bool>(out bool loupe))
                cfg.ShowMagnifierLoupe = loupe;
            if (root["AutoRedactPersonalDataEnabled"] is JsonValue ar && ar.TryGetValue<bool>(out bool autoRedact))
                cfg.AutoRedactPersonalDataEnabled = autoRedact;
            if (root["AutoCopyToClipboard"] is JsonValue ac && ac.TryGetValue<bool>(out bool autoCopy))
                cfg.AutoCopyToClipboard = autoCopy;
            if (root["AutoSaveScreenshots"] is JsonValue asv && asv.TryGetValue<bool>(out bool autoSave))
                cfg.AutoSaveScreenshots = autoSave;
            if (root["AutoSaveFolder"]?.GetValue<string>() is string folder && !string.IsNullOrWhiteSpace(folder))
                cfg.AutoSaveFolder = folder;
            if (root["SmoothScrolling"] is JsonValue sm && sm.TryGetValue<bool>(out bool smooth))
                cfg.SmoothScrolling = smooth;
            if (root["EnableAnimations"] is JsonValue ea && ea.TryGetValue<bool>(out bool anim))
                cfg.EnableAnimations = anim;
            if (root["RememberWindowBounds"] is JsonValue rb && rb.TryGetValue<bool>(out bool rem))
                cfg.RememberWindowBounds = rem;
            if (root["MinimizeToTrayOnClose"] is JsonValue mt && mt.TryGetValue<bool>(out bool tray))
                cfg.MinimizeToTrayOnClose = tray;
            if (root["AutoCheckUpdates"] is JsonValue au && au.TryGetValue<bool>(out bool upd))
                cfg.AutoCheckUpdates = upd;

            if (root["EnabledSaveFormats"] is JsonArray arr && arr.Count > 0)
            {
                var parsed = new List<int>();
                foreach (var item in arr)
                {
                    if (item is JsonValue iv && iv.TryGetValue<int>(out int fmt) && fmt is >= 0 and <= 6)
                        parsed.Add(fmt);
                }
                if (parsed.Count > 0)
                    cfg.EnabledSaveFormats = parsed.Distinct().ToList();
            }
        }
        catch { }

        return cfg;
    }

    public static void WriteInitialAppSettings(InstallOptions options)
    {
        try
        {
            string? dir = Path.GetDirectoryName(SettingsFilePath);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);

            JsonObject root;
            if (File.Exists(SettingsFilePath))
            {
                try
                {
                    root = JsonNode.Parse(File.ReadAllText(SettingsFilePath))?.AsObject() ?? new JsonObject();
                }
                catch
                {
                    root = new JsonObject();
                }
            }
            else
            {
                root = new JsonObject();
            }

            var c = options.AppConfig;
            var formats = c.EnabledSaveFormats.Count > 0 ? c.EnabledSaveFormats.Distinct().ToList() : [0];

            root["Language"] = c.Language;
            root["Theme"] = c.Theme;
            root["PostCaptureBehavior"] = c.PostCaptureBehavior;
            root["CaptureOnPrintScreen"] = c.CaptureOnPrintScreen;
            root["CustomCaptureHotkey"] = c.CustomCaptureHotkey.ToJson();
            root["CustomRepeatHotkey"] = c.CustomRepeatHotkey.ToJson();
            root["ShowMagnifierLoupe"] = c.ShowMagnifierLoupe;
            root["AutoRedactPersonalDataEnabled"] = c.AutoRedactPersonalDataEnabled;
            root["AutoCopyToClipboard"] = c.AutoCopyToClipboard;
            root["AutoSaveScreenshots"] = c.AutoSaveScreenshots;
            root["AutoSaveFolder"] = string.IsNullOrWhiteSpace(c.AutoSaveFolder)
                ? PreConfigSettings.GetDefaultScreenshotsFolder()
                : c.AutoSaveFolder.Trim();
            root["DefaultSaveFormat"] = formats[0];

            var fmtArr = new JsonArray();
            foreach (int f in formats)
                fmtArr.Add(f);
            root["EnabledSaveFormats"] = fmtArr;

            root["SmoothScrolling"] = c.SmoothScrolling;
            root["EnableAnimations"] = c.EnableAnimations;
            root["RememberWindowBounds"] = c.RememberWindowBounds;
            root["MinimizeToTrayOnClose"] = c.MinimizeToTrayOnClose;
            root["AutoCheckUpdates"] = c.AutoCheckUpdates;
            root["StartWithWindows"] = options.StartWithWindows;

            var json = root.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(SettingsFilePath, json);
        }
        catch { }
    }

    public static async Task InstallAsync(InstallOptions options, IProgress<(int Percent, string Status)> progress)
    {
        progress.Report((10, "Остановка запущенного SnipTen..."));
        await StopRunningAppAsync(null);

        progress.Report((28, "Подготовка папки установки..."));
        string dir = string.IsNullOrWhiteSpace(options.InstallDirectory)
            ? DefaultInstallDir
            : options.InstallDirectory.Trim();
        Directory.CreateDirectory(dir);

        string exePath = Path.Combine(dir, "SnipTen.exe");
        string uninstallerPath = Path.Combine(dir, "Uninstall.exe");

        progress.Report((52, "Распаковка файлов SnipTen..."));
        await ExtractPayloadAsync(exePath);

        // Copy installer itself as Uninstall.exe
        string? selfPath = Environment.ProcessPath;
        if (!string.IsNullOrEmpty(selfPath) &&
            !string.Equals(Path.GetFullPath(selfPath), Path.GetFullPath(uninstallerPath), StringComparison.OrdinalIgnoreCase))
        {
            File.Copy(selfPath, uninstallerPath, overwrite: true);
        }

        progress.Report((70, "Сохранение начальных настроек SnipTen..."));
        WriteInitialAppSettings(options);

        progress.Report((82, "Создание ярлыков..."));
        if (options.CreateDesktopShortcut)
            CreateShortcut(DesktopShortcutPath, exePath, "SnipTen — Быстрые скриншоты и редактор");
        else if (File.Exists(DesktopShortcutPath))
            TryDeleteFile(DesktopShortcutPath);

        if (options.CreateStartMenuShortcut)
            CreateShortcut(StartMenuShortcutPath, exePath, "SnipTen — Быстрые скриншоты и редактор");

        progress.Report((92, "Регистрация в Windows..."));
        RemoveLegacyElevatedAutostartTask();
        RegisterUninstallEntry(dir, exePath, uninstallerPath);
        SetAutostart(exePath, options.StartWithWindows);

        progress.Report((100, "Установка завершена!"));
    }

    public static async Task RunSilentUpdateAsync(string targetDir, int? oldPid, IProgress<(int Percent, string Status)> progress)
    {
        progress.Report((15, "Ожидание завершения SnipTen..."));
        await StopRunningAppAsync(oldPid);

        Directory.CreateDirectory(targetDir);
        string exePath = Path.Combine(targetDir, "SnipTen.exe");
        string uninstallerPath = Path.Combine(targetDir, "Uninstall.exe");

        progress.Report((55, "Обновление файлов SnipTen..."));
        await ExtractPayloadAsync(exePath);

        // Update uninstaller & registry version if installed (never overwrite user settings.json during update)
        string? selfPath = Environment.ProcessPath;
        bool isInstalled = File.Exists(uninstallerPath) || !string.IsNullOrEmpty(GetExistingInstallDir());
        if (isInstalled && !string.IsNullOrEmpty(selfPath) &&
            !string.Equals(Path.GetFullPath(selfPath), Path.GetFullPath(uninstallerPath), StringComparison.OrdinalIgnoreCase))
        {
            try { File.Copy(selfPath, uninstallerPath, overwrite: true); } catch { }
            RegisterUninstallEntry(targetDir, exePath, uninstallerPath);
        }

        progress.Report((80, "Очистка устаревших задач..."));
        RemoveLegacyElevatedAutostartTask();

        progress.Report((90, "Запуск обновлённого SnipTen..."));
        LaunchApp(exePath);
        progress.Report((100, "Готово!"));
    }

    public static async Task UninstallAsync(string targetDir, IProgress<(int Percent, string Status)> progress)
    {
        progress.Report((20, "Остановка SnipTen..."));
        await StopRunningAppAsync(null);

        progress.Report((50, "Удаление ярлыков и автозапуска..."));
        TryDeleteFile(DesktopShortcutPath);
        TryDeleteFile(StartMenuShortcutPath);
        SetAutostart("", enabled: false);

        progress.Report((75, "Удаление записи из Windows..."));
        try { Registry.CurrentUser.DeleteSubKeyTree(UninstallRegKey, throwOnMissingSubKey: false); } catch { }

        progress.Report((90, "Удаление файлов программы..."));
        string exePath = Path.Combine(targetDir, "SnipTen.exe");
        TryDeleteFile(exePath);

        // Schedule delayed removal of targetDir (containing running Uninstall.exe)
        if (Directory.Exists(targetDir))
        {
            try
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = "cmd.exe",
                    Arguments = $"/c ping 127.0.0.1 -n 3 >nul & rmdir /s /q \"{targetDir}\"",
                    CreateNoWindow = true,
                    WindowStyle = ProcessWindowStyle.Hidden,
                    UseShellExecute = false
                });
            }
            catch { }
        }

        progress.Report((100, "SnipTen удалён."));
    }

    public static void LaunchApp(string exePath)
    {
        if (!File.Exists(exePath)) return;
        Process.Start(new ProcessStartInfo
        {
            FileName = exePath,
            WorkingDirectory = Path.GetDirectoryName(exePath) ?? "",
            UseShellExecute = true
        });
    }

    private static async Task StopRunningAppAsync(int? specificPid)
    {
        if (specificPid.HasValue)
        {
            try
            {
                using var proc = Process.GetProcessById(specificPid.Value);
                if (!proc.HasExited)
                {
                    proc.WaitForExit(3000);
                    if (!proc.HasExited)
                    {
                        proc.Kill(entireProcessTree: true);
                        proc.WaitForExit(3000);
                    }
                }
            }
            catch { }
        }

        foreach (var proc in Process.GetProcessesByName("SnipTen"))
        {
            try
            {
                if (!proc.HasExited)
                {
                    proc.CloseMainWindow();
                    if (!proc.WaitForExit(1500))
                    {
                        proc.Kill(entireProcessTree: true);
                        proc.WaitForExit(2000);
                    }
                }
            }
            catch { }
            finally { proc.Dispose(); }
        }

        await Task.Delay(250);
    }

    private static async Task ExtractPayloadAsync(string destinationExePath)
    {
        var asm = Assembly.GetExecutingAssembly();
        await using var resStream = asm.GetManifestResourceStream(PayloadResourceName);
        if (resStream == null)
        {
            throw new InvalidOperationException("Встроенный пакет SnipTen.exe не найден внутри установщика. Пересоберите релиз через build-release.ps1.");
        }

        string tempPath = destinationExePath + ".tmp";
        await using (var gz = new GZipStream(resStream, CompressionMode.Decompress))
        await using (var fs = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            await gz.CopyToAsync(fs);
        }

        for (int attempt = 0; attempt < 10; attempt++)
        {
            try
            {
                File.Move(tempPath, destinationExePath, overwrite: true);
                return;
            }
            catch (IOException)
            {
                await Task.Delay(250);
            }
        }

        File.Move(tempPath, destinationExePath, overwrite: true);
    }

    private static void RegisterUninstallEntry(string installDir, string exePath, string uninstallerPath)
    {
        try
        {
            long sizeKb = 512;
            try
            {
                long total = 0;
                if (File.Exists(exePath)) total += new FileInfo(exePath).Length;
                if (File.Exists(uninstallerPath)) total += new FileInfo(uninstallerPath).Length;
                sizeKb = Math.Max(256, total / 1024);
            }
            catch { }

            using var key = Registry.CurrentUser.CreateSubKey(UninstallRegKey);
            key.SetValue("DisplayName", AppName);
            key.SetValue("DisplayVersion", InstallerVersion);
            key.SetValue("Publisher", AppName);
            key.SetValue("DisplayIcon", $"\"{exePath}\",0");
            key.SetValue("InstallLocation", installDir);
            key.SetValue("UninstallString", $"\"{uninstallerPath}\" --uninstall");
            key.SetValue("QuietUninstallString", $"\"{uninstallerPath}\" --uninstall --silent");
            key.SetValue("URLInfoAbout", "https://github.com/mozrg/SnipTen");
            key.SetValue("InstallDate", DateTime.Now.ToString("yyyyMMdd"));
            key.SetValue("EstimatedSize", (int)sizeKb, RegistryValueKind.DWord);
            key.SetValue("NoModify", 1, RegistryValueKind.DWord);
            key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
        }
        catch { }
    }

    private static void SetAutostart(string exePath, bool enabled)
    {
        try
        {
            RemoveLegacyElevatedAutostartTask();
            using var key = Registry.CurrentUser.OpenSubKey(RunRegKey, writable: true);
            if (key == null) return;
            if (enabled && !string.IsNullOrWhiteSpace(exePath))
                key.SetValue(AppName, $"\"{exePath}\" --minimized");
            else
                key.DeleteValue(AppName, throwOnMissingValue: false);
        }
        catch { }
    }

    private static void RemoveLegacyElevatedAutostartTask()
    {
        try
        {
            using var p = Process.Start(new ProcessStartInfo
            {
                FileName = "schtasks.exe",
                Arguments = "/Delete /TN \"SnipTenAutoStart\" /F",
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            });
            p?.WaitForExit(3500);
        }
        catch { }
    }

    private static void CreateShortcut(string shortcutPath, string targetExePath, string description)
    {
        try
        {
            var dir = Path.GetDirectoryName(shortcutPath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

            var shellType = Type.GetTypeFromProgID("WScript.Shell");
            if (shellType == null) return;
            dynamic? shell = Activator.CreateInstance(shellType);
            if (shell == null) return;

            dynamic shortcut = shell.CreateShortcut(shortcutPath);
            shortcut.TargetPath = targetExePath;
            shortcut.WorkingDirectory = Path.GetDirectoryName(targetExePath) ?? "";
            shortcut.Description = description;
            shortcut.IconLocation = $"{targetExePath},0";
            shortcut.Save();
        }
        catch { }
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path)) File.Delete(path);
        }
        catch { }
    }
}
