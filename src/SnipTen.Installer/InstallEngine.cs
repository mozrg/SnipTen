using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Reflection;
using System.Security.Cryptography;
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
    public bool StartWithWindows { get; set; } = true;
    public bool HasExistingSettings { get; set; } = false;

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
    public bool InstallVideoAddon { get; set; } = false;
    public bool PreserveExistingSettings { get; set; } = false;
    public bool LanguageWasChanged { get; set; } = false;
    public bool AutostartWasChanged { get; set; } = false;
    public bool SmoothAnimWasChanged { get; set; } = false;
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

            cfg.HasExistingSettings = true;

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
            if (root["StartWithWindows"] is JsonValue sw && sw.TryGetValue<bool>(out bool swb))
                cfg.StartWithWindows = swb;
            else
                cfg.StartWithWindows = IsAutostartInRegistry();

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
            bool hadExisting = File.Exists(SettingsFilePath) && root.Count > 0;

            // When updating over an existing installation without opening Step 2 (Pre-Config),
            // preserve EVERY user setting untouched — only apply explicit Step 0/1 overrides!
            if (hadExisting && options.PreserveExistingSettings)
            {
                if (options.LanguageWasChanged)
                    root["Language"] = c.Language;
                if (options.AutostartWasChanged)
                    root["StartWithWindows"] = options.StartWithWindows;
            }
            else
            {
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

                // Preserve existing DefaultSaveFormat if it is still among selected formats
                int existingDef = root["DefaultSaveFormat"] is JsonValue dv && dv.TryGetValue<int>(out int d) ? d : -1;
                root["DefaultSaveFormat"] = formats.Contains(existingDef) ? existingDef : formats[0];

                var fmtArr = new JsonArray();
                foreach (int f in formats)
                    fmtArr.Add(f);
                root["EnabledSaveFormats"] = fmtArr;

                if (!hadExisting || options.SmoothAnimWasChanged)
                {
                    root["SmoothScrolling"] = c.SmoothScrolling;
                    root["EnableAnimations"] = c.EnableAnimations;
                }
                root["RememberWindowBounds"] = c.RememberWindowBounds;
                root["MinimizeToTrayOnClose"] = c.MinimizeToTrayOnClose;
                root["AutoCheckUpdates"] = c.AutoCheckUpdates;
                root["StartWithWindows"] = options.StartWithWindows;
            }

            // Atomic write with .bak backup so settings.json can never be truncated
            var json = root.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
            string tmpPath = SettingsFilePath + ".tmp";
            string bakPath = SettingsFilePath + ".bak";
            File.WriteAllText(tmpPath, json, new System.Text.UTF8Encoding(false));
            if (File.Exists(SettingsFilePath))
            {
                try { File.Copy(SettingsFilePath, bakPath, overwrite: true); } catch { }
            }
            File.Move(tmpPath, SettingsFilePath, overwrite: true);
        }
        catch { }
    }

    private static bool IsAutostartInRegistry()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunRegKey, writable: false);
            return !string.IsNullOrWhiteSpace(key?.GetValue(AppName) as string);
        }
        catch { return false; }
    }

    public static async Task InstallAsync(InstallOptions options, IProgress<(int Percent, string Status)> progress)
    {
        progress.Report((10, "Остановка запущенного SnipTen..."));
        await StopRunningAppAsync(null);

        progress.Report((28, "Подготовка папки установки..."));
        string dir = string.IsNullOrWhiteSpace(options.InstallDirectory)
            ? DefaultInstallDir
            : options.InstallDirectory.Trim();
        EnsureNotReparsePointDirectory(dir);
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

        progress.Report((66, "Сохранение начальных настроек SnipTen..."));
        WriteInitialAppSettings(options);

        if (options.InstallVideoAddon)
        {
            await TryDownloadAndInstallVideoAddonAsync(progress);
        }

        progress.Report((88, "Создание ярлыков..."));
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

        EnsureNotReparsePointDirectory(targetDir);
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

        // Preserve user's StartWithWindows preference if enabled in settings.json or registry
        try
        {
            var existing = LoadExistingAppSettings();
            if ((existing.HasExistingSettings && existing.StartWithWindows) || IsAutostartInRegistry())
            {
                SetAutostart(exePath, enabled: true);
            }
        }
        catch { }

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
        try
        {
            string addonsDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), AppName, "addons");
            if (Directory.Exists(addonsDir)) Directory.Delete(addonsDir, recursive: true);
        }
        catch { }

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

    private static async Task TryDownloadAndInstallVideoAddonAsync(IProgress<(int Percent, string Status)> progress)
    {
        const string addonName = "SnipTen-VideoAddon-win-x64.zip";
        string tempZip = Path.Combine(Path.GetTempPath(), $"{addonName}.{Guid.NewGuid():N}.tmp");
        try
        {
            progress.Report((70, "Поиск модуля записи видео на GitHub..."));
            using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(4) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd($"SnipTenSetup/{InstallerVersion}");
            http.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");

            string? zipUrl = null;
            string? expectedSha = null;
            string tag = "";

            foreach (string api in new[]
            {
                "https://api.github.com/repos/mozrg/SnipTen/releases/latest",
                "https://api.github.com/repos/mozrg/SnipTen/releases?per_page=8"
            })
            {
                using var resp = await http.GetAsync(api);
                if (!resp.IsSuccessStatusCode) continue;
                using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
                var releases = doc.RootElement.ValueKind == JsonValueKind.Array
                    ? doc.RootElement.EnumerateArray().ToList()
                    : [doc.RootElement];

                foreach (var rel in releases)
                {
                    if (!rel.TryGetProperty("assets", out var assets) || assets.ValueKind != JsonValueKind.Array)
                        continue;
                    tag = rel.TryGetProperty("tag_name", out var tEl) ? tEl.GetString() ?? "" : "";
                    string? sumsUrl = null;
                    string? apiDigest = null;

                    foreach (var a in assets.EnumerateArray())
                    {
                        string n = a.TryGetProperty("name", out var nEl) ? nEl.GetString() ?? "" : "";
                        string u = a.TryGetProperty("browser_download_url", out var uEl) ? uEl.GetString() ?? "" : "";
                        if (n.Equals(addonName, StringComparison.OrdinalIgnoreCase))
                        {
                            zipUrl = u;
                            if (a.TryGetProperty("digest", out var dEl) && dEl.ValueKind == JsonValueKind.String)
                            {
                                string d = (dEl.GetString() ?? "").Trim();
                                if (d.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase)) d = d[7..].Trim();
                                if (d.Length == 64) apiDigest = d.ToLowerInvariant();
                            }
                        }
                        else if (n.Equals("SHA256SUMS.txt", StringComparison.OrdinalIgnoreCase))
                        {
                            sumsUrl = u;
                        }
                    }

                    if (!string.IsNullOrWhiteSpace(zipUrl))
                    {
                        expectedSha = apiDigest;
                        if (!string.IsNullOrWhiteSpace(sumsUrl))
                        {
                            try
                            {
                                string sumsText = await http.GetStringAsync(sumsUrl);
                                foreach (string line in sumsText.Split('\n'))
                                {
                                    string t = line.Trim();
                                    int sp = t.IndexOfAny([' ', '\t']);
                                    if (sp == 64 && t[(sp + 1)..].Trim().TrimStart('*').EndsWith(addonName, StringComparison.OrdinalIgnoreCase))
                                    {
                                        expectedSha = t[..64].ToLowerInvariant();
                                        break;
                                    }
                                }
                            }
                            catch { }
                        }
                        break;
                    }
                }
                if (!string.IsNullOrWhiteSpace(zipUrl)) break;
            }

            if (string.IsNullOrWhiteSpace(zipUrl) || !IsTrustedGitHubUrl(zipUrl) ||
                string.IsNullOrWhiteSpace(expectedSha) || expectedSha.Length != 64)
                return;

            progress.Report((74, "Загрузка модуля записи видео..."));
            using (var dlResp = await http.GetAsync(zipUrl, HttpCompletionOption.ResponseHeadersRead))
            {
                dlResp.EnsureSuccessStatusCode();
                long total = dlResp.Content.Headers.ContentLength ?? 0;
                await using var input = await dlResp.Content.ReadAsStreamAsync();
                await using var output = new FileStream(tempZip, FileMode.Create, FileAccess.Write, FileShare.None, 81920, true);
                byte[] buf = new byte[81920];
                long done = 0;
                int read;
                while ((read = await input.ReadAsync(buf)) > 0)
                {
                    await output.WriteAsync(buf.AsMemory(0, read));
                    done += read;
                    if (total > 0)
                    {
                        int pct = 74 + (int)Math.Round(10.0 * done / total);
                        progress.Report((pct, $"Загрузка модуля записи видео ({done / (1024.0 * 1024.0):0.0} / {total / (1024.0 * 1024.0):0.0} МБ)..."));
                    }
                }
            }

            progress.Report((85, "Проверка SHA-256 модуля видео..."));
            byte[] actualBytes;
            await using (var fs = File.OpenRead(tempZip))
                actualBytes = await SHA256.HashDataAsync(fs);
            byte[] expectedBytes = Convert.FromHexString(expectedSha);
            if (!CryptographicOperations.FixedTimeEquals(actualBytes, expectedBytes))
                return;

            progress.Report((87, "Распаковка модуля записи видео..."));
            const string pinnedFfmpegSha256 = "ed8f66cb877087a96f5bbb40a2944f0e764f2ad8870d5cb647360d912e62bc07";
            string addonDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), AppName, "addons", "video");
            EnsureNotReparsePointDirectory(addonDir);
            Directory.CreateDirectory(addonDir);
            string ffmpegTmp = Path.Combine(addonDir, $"ffmpeg.{Guid.NewGuid():N}.tmp");
            string ffmpegDest = Path.Combine(addonDir, "ffmpeg.exe");
            using (var zip = ZipFile.OpenRead(tempZip))
            {
                var ff = zip.Entries.FirstOrDefault(e => e.Name.Equals("ffmpeg.exe", StringComparison.OrdinalIgnoreCase));
                if (ff == null) return;
                ff.ExtractToFile(ffmpegTmp, overwrite: true);

                string ffHashCheck;
                using (var ffs = File.OpenRead(ffmpegTmp))
                    ffHashCheck = Convert.ToHexString(SHA256.HashData(ffs)).ToLowerInvariant();
                if (!string.Equals(ffHashCheck, pinnedFfmpegSha256, StringComparison.OrdinalIgnoreCase))
                {
                    TryDeleteFile(ffmpegTmp);
                    return;
                }

                File.Move(ffmpegTmp, ffmpegDest, overwrite: true);
                var lic = zip.Entries.FirstOrDefault(e => e.Name.StartsWith("LICENSE", StringComparison.OrdinalIgnoreCase));
                if (lic != null) try { lic.ExtractToFile(Path.Combine(addonDir, "LICENSE.ffmpeg.txt"), overwrite: true); } catch { }
            }

            var manifest = new JsonObject
            {
                ["Version"] = tag,
                ["FfmpegVersion"] = "9.1-essentials",
                ["ZipSha256"] = expectedSha,
                ["FfmpegSha256"] = pinnedFfmpegSha256,
                ["InstalledUtc"] = DateTime.UtcNow.ToString("O")
            };
            File.WriteAllText(Path.Combine(addonDir, "addon.json"), manifest.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
        }
        catch
        {
            // Never abort main SnipTen installation if user is offline; addon can always be downloaded later in Settings
        }
        finally
        {
            TryDeleteFile(tempZip);
        }
    }

    private static bool IsTrustedGitHubUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url) || !Uri.TryCreate(url, UriKind.Absolute, out var uri)) return false;
        if (!string.Equals(uri.Scheme, "https", StringComparison.OrdinalIgnoreCase)) return false;
        string host = uri.Host.ToLowerInvariant();
        return host == "github.com" || host.EndsWith(".githubusercontent.com", StringComparison.Ordinal);
    }

    private static void EnsureNotReparsePointDirectory(string dirPath)
    {
        if (File.Exists(dirPath))
            throw new IOException($"Security check failed: '{dirPath}' is a file.");
        if (Directory.Exists(dirPath) && (File.GetAttributes(dirPath) & FileAttributes.ReparsePoint) != 0)
            throw new UnauthorizedAccessException($"Security check failed: '{dirPath}' is a symlink or junction.");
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
