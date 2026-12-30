using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Reflection;
using System.Text;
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

    public Dictionary<string, object?> ToJsonObject() => new(StringComparer.Ordinal)
    {
        ["VirtualKey"] = VirtualKey,
        ["Ctrl"] = Ctrl,
        ["Shift"] = Shift,
        ["Alt"] = Alt,
        ["Win"] = Win
    };

    public static PreConfigHotkey? FromJson(object? node)
    {
        if (node is not Dictionary<string, object?> o) return null;
        return new PreConfigHotkey
        {
            VirtualKey = Net48Compat.TryGetInt(o, "VirtualKey", out int vk) ? vk : 0,
            Ctrl = Net48Compat.TryGetBool(o, "Ctrl", out bool cb) && cb,
            Shift = Net48Compat.TryGetBool(o, "Shift", out bool sb) && sb,
            Alt = Net48Compat.TryGetBool(o, "Alt", out bool ab) && ab,
            Win = Net48Compat.TryGetBool(o, "Win", out bool wb) && wb
        };
    }
}

internal sealed class PreConfigSettings
{
    public string Language { get; set; } = "ru";
    public int Theme { get; set; } = 0; // 0=System, 1=Dark, 2=Light
    public int PostCaptureBehavior { get; set; } = 0; // 0=OpenEditor, 1=QuietToast
    public int ToastDurationSeconds { get; set; } = 5;
    public bool CaptureOnPrintScreen { get; set; } = true;
    public PreConfigHotkey CustomCaptureHotkey { get; set; } = new() { Ctrl = true, Shift = true, VirtualKey = 0x53 };
    public PreConfigHotkey CustomRepeatHotkey { get; set; } = new() { Ctrl = true, Shift = true, VirtualKey = 0x52 };
    public PreConfigHotkey CustomScrollingHotkey { get; set; } = new() { Ctrl = true, Shift = true, VirtualKey = 0x4C };
    public PreConfigHotkey CustomVideoHotkey { get; set; } = new() { Ctrl = true, Shift = true, VirtualKey = 0x56 };
    public bool ShowMagnifierLoupe { get; set; } = true;
    public bool ShowHexColorPicker { get; set; } = true;
    public int LoupeShowTrigger { get; set; } = 0; // 0=AlwaysOnCapture, 1=OnlyWhileSelecting, 2=ManualOnly
    public bool AutoRedactPersonalDataEnabled { get; set; } = true;
    public bool GameDndMode { get; set; } = false;
    public bool IncludeCursorInScreenshots { get; set; } = false;
    public bool PlayShutterSound { get; set; } = false;
    public bool AutoCopyToClipboard { get; set; } = true;
    public bool AutoSaveScreenshots { get; set; } = true;
    public string AutoSaveFolder { get; set; } = GetDefaultScreenshotsFolder();
    public bool OrganizeByYearMonth { get; set; } = false;
    public List<int> EnabledSaveFormats { get; set; } = [0]; // 0=Png
    public bool SmoothScrolling { get; set; } = true;
    public bool EnableAnimations { get; set; } = true;
    public bool RememberWindowBounds { get; set; } = true;
    public bool RememberModesAndTools { get; set; } = true;
    public bool MinimizeToTrayOnClose { get; set; } = true;
    public int TrayLeftClickAction { get; set; } = 0; // 0=NewSnip, 1=OpenMenu, 2=OpenApp, 3=RecordVideo, 4=OpenHistory
    public bool AutoCheckUpdates { get; set; } = true;
    public bool StartWithWindows { get; set; } = true;

    // Video pre-configuration (applied when Video Addon is enabled or imported)
    public string VideoSaveFolder { get; set; } = GetDefaultVideosFolder();
    public int VideoCaptureMode { get; set; } = 0; // 0=SelectRegion, 1=Display, 4=Window
    public int VideoFormat { get; set; } = 0; // 0=Mp4, 1=Gif, 2=Webm
    public int VideoFps { get; set; } = 30;
    public bool VideoRecordSystemAudio { get; set; } = true;
    public bool VideoRecordMicrophone { get; set; } = false;

    public bool HasExistingSettings { get; set; } = false;
    public Dictionary<string, object?>? ImportedBaseJson { get; set; }

    public static string GetDefaultScreenshotsFolder()
    {
        var pictures = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures);
        if (string.IsNullOrWhiteSpace(pictures))
            pictures = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        return Path.Combine(pictures, "Screenshots");
    }

    public static string GetDefaultVideosFolder()
    {
        var videos = Environment.GetFolderPath(Environment.SpecialFolder.MyVideos);
        if (string.IsNullOrWhiteSpace(videos))
            return GetDefaultScreenshotsFolder();
        return Path.Combine(videos, "SnipTen");
    }
}

internal readonly record struct RuntimeCheckInfo(bool IsStandaloneBuild, bool HasDotNet8Desktop, string DetectedVersion);
internal readonly record struct DiskSpaceInfo(long RequiredBytes, long FreeBytes, bool HasEnoughSpace, string DriveName);

internal sealed class InstallOptions
{
    public string InstallDirectory { get; set; } = InstallEngine.DefaultInstallDir;
    public bool CreateDesktopShortcut { get; set; } = true;
    public bool CreateStartMenuShortcut { get; set; } = true;
    public bool StartWithWindows { get; set; } = true;
    public bool LaunchAfterInstall { get; set; } = true;
    public bool InstallVideoAddon { get; set; } = false;
    public bool AutoInstallDotNet8 { get; set; } = false;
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

    static InstallEngine()
    {
        Net48Compat.EnsureTls12();
    }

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

    public static bool IsStandaloneBuild
    {
        get
        {
            try
            {
                using var s = Assembly.GetExecutingAssembly().GetManifestResourceStream(PayloadResourceName);
                // Framework-dependent gzipped payload is ~7 MB; self-contained SnipTen-Standalone.exe is ~60+ MB
                return s != null && s.Length > 20L * 1024 * 1024;
            }
            catch { return false; }
        }
    }

    public static RuntimeCheckInfo CheckDotNet8DesktopRuntime()
    {
        if (IsStandaloneBuild)
            return new RuntimeCheckInfo(IsStandaloneBuild: true, HasDotNet8Desktop: true, DetectedVersion: "8.0 (bundled)");

        try
        {
            string[] roots =
            [
                Environment.GetEnvironmentVariable("DOTNET_ROOT") ?? "",
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "dotnet"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "dotnet")
            ];

            foreach (string root in roots)
            {
                if (string.IsNullOrWhiteSpace(root)) continue;
                string desktopDir = Path.Combine(root, "shared", "Microsoft.WindowsDesktop.App");
                if (!Directory.Exists(desktopDir)) continue;
                var v8 = Directory.GetDirectories(desktopDir, "8.*")
                    .Select(Path.GetFileName)
                    .Where(n => !string.IsNullOrWhiteSpace(n))
                    .OrderByDescending(n => n, StringComparer.OrdinalIgnoreCase)
                    .FirstOrDefault();
                if (!string.IsNullOrEmpty(v8))
                    return new RuntimeCheckInfo(IsStandaloneBuild: false, HasDotNet8Desktop: true, DetectedVersion: v8!);
            }
        }
        catch { }

        return new RuntimeCheckInfo(IsStandaloneBuild: false, HasDotNet8Desktop: false, DetectedVersion: "");
    }

    public static DiskSpaceInfo GetDiskSpaceInfo(string targetDir, bool includeVideoAddon, bool includeDotNet8Runtime = false)
    {
        long baseBytes = IsStandaloneBuild ? 80L * 1024 * 1024 : 36L * 1024 * 1024;
        long addonBytes = includeVideoAddon ? 44L * 1024 * 1024 : 0L;
        long runtimeBytes = includeDotNet8Runtime ? 160L * 1024 * 1024 : 0L;
        long required = baseBytes + addonBytes + runtimeBytes;

        try
        {
            string? root = Path.GetPathRoot(Path.GetFullPath(string.IsNullOrWhiteSpace(targetDir) ? DefaultInstallDir : targetDir));
            if (!string.IsNullOrWhiteSpace(root))
            {
                var drive = new DriveInfo(root);
                if (drive.IsReady)
                {
                    long free = drive.AvailableFreeSpace;
                    return new DiskSpaceInfo(required, free, free >= required + 20L * 1024 * 1024, drive.Name.TrimEnd('\\'));
                }
            }
        }
        catch { }

        return new DiskSpaceInfo(required, -1, true, "");
    }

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
        if (!File.Exists(SettingsFilePath)) return new PreConfigSettings();
        return TryLoadSettingsFromJsonFile(SettingsFilePath, out var cfg, out _) ? cfg : new PreConfigSettings();
    }

    public static bool TryLoadSettingsFromJsonFile(string path, out PreConfigSettings cfg, out string? error)
    {
        cfg = new PreConfigSettings();
        error = null;
        try
        {
            if (!File.Exists(path)) { error = "File not found"; return false; }
            var root = Net48Compat.ParseJsonObject(File.ReadAllText(path, Encoding.UTF8));
            if (root == null) { error = "Invalid JSON object"; return false; }

            cfg.HasExistingSettings = true;
            cfg.ImportedBaseJson = Net48Compat.DeepCloneObject(root);

            if (Net48Compat.TryGetString(root, "Language", out string lang) && !string.IsNullOrWhiteSpace(lang))
                cfg.Language = lang;
            if (Net48Compat.TryGetInt(root, "Theme", out int theme))
                cfg.Theme = Net48Compat.Clamp(theme, 0, 2);
            if (Net48Compat.TryGetInt(root, "PostCaptureBehavior", out int post))
                cfg.PostCaptureBehavior = post == 1 ? 1 : 0;
            if (Net48Compat.TryGetInt(root, "ToastDurationSeconds", out int td))
                cfg.ToastDurationSeconds = Net48Compat.Clamp(td, 0, 120);
            if (Net48Compat.TryGetBool(root, "CaptureOnPrintScreen", out bool printSc))
                cfg.CaptureOnPrintScreen = printSc;

            if (root.TryGetValue("CustomCaptureHotkey", out var chNode) && PreConfigHotkey.FromJson(chNode) is PreConfigHotkey ch)
                cfg.CustomCaptureHotkey = ch;
            if (root.TryGetValue("CustomRepeatHotkey", out var rhNode) && PreConfigHotkey.FromJson(rhNode) is PreConfigHotkey rh)
                cfg.CustomRepeatHotkey = rh;
            if (root.TryGetValue("CustomScrollingHotkey", out var shNode) && PreConfigHotkey.FromJson(shNode) is PreConfigHotkey sh)
                cfg.CustomScrollingHotkey = sh;
            if (root.TryGetValue("CustomVideoHotkey", out var vhNode) && PreConfigHotkey.FromJson(vhNode) is PreConfigHotkey vh)
                cfg.CustomVideoHotkey = vh;

            if (Net48Compat.TryGetBool(root, "ShowMagnifierLoupe", out bool loupe))
                cfg.ShowMagnifierLoupe = loupe;
            if (Net48Compat.TryGetBool(root, "ShowHexColorPicker", out bool hexP))
                cfg.ShowHexColorPicker = hexP;
            if (Net48Compat.TryGetInt(root, "LoupeShowTrigger", out int ltrig))
                cfg.LoupeShowTrigger = Net48Compat.Clamp(ltrig, 0, 2);
            if (Net48Compat.TryGetBool(root, "AutoRedactPersonalDataEnabled", out bool autoRedact))
                cfg.AutoRedactPersonalDataEnabled = autoRedact;
            if (Net48Compat.TryGetBool(root, "GameDndMode", out bool gDnd))
                cfg.GameDndMode = gDnd;
            if (Net48Compat.TryGetBool(root, "IncludeCursorInScreenshots", out bool incCur))
                cfg.IncludeCursorInScreenshots = incCur;
            if (Net48Compat.TryGetBool(root, "PlayShutterSound", out bool shut))
                cfg.PlayShutterSound = shut;
            if (Net48Compat.TryGetBool(root, "AutoCopyToClipboard", out bool autoCopy))
                cfg.AutoCopyToClipboard = autoCopy;
            if (Net48Compat.TryGetBool(root, "AutoSaveScreenshots", out bool autoSave))
                cfg.AutoSaveScreenshots = autoSave;
            if (Net48Compat.TryGetString(root, "AutoSaveFolder", out string folder) && !string.IsNullOrWhiteSpace(folder))
                cfg.AutoSaveFolder = folder;
            if (Net48Compat.TryGetBool(root, "OrganizeByYearMonth", out bool orgYm))
                cfg.OrganizeByYearMonth = orgYm;
            if (Net48Compat.TryGetBool(root, "SmoothScrolling", out bool smooth))
                cfg.SmoothScrolling = smooth;
            if (Net48Compat.TryGetBool(root, "EnableAnimations", out bool anim))
                cfg.EnableAnimations = anim;
            if (Net48Compat.TryGetBool(root, "RememberWindowBounds", out bool rem))
                cfg.RememberWindowBounds = rem;
            if (Net48Compat.TryGetBool(root, "RememberCaptureMode", out bool remCap))
                cfg.RememberModesAndTools = remCap;
            if (Net48Compat.TryGetBool(root, "MinimizeToTrayOnClose", out bool tray))
                cfg.MinimizeToTrayOnClose = tray;
            if (Net48Compat.TryGetInt(root, "TrayLeftClickAction", out int trayClick))
                cfg.TrayLeftClickAction = Net48Compat.Clamp(trayClick, 0, 4);
            if (Net48Compat.TryGetBool(root, "AutoCheckUpdates", out bool upd))
                cfg.AutoCheckUpdates = upd;
            if (Net48Compat.TryGetBool(root, "StartWithWindows", out bool swb))
                cfg.StartWithWindows = swb;
            else
                cfg.StartWithWindows = IsAutostartInRegistry();

            if (Net48Compat.TryGetString(root, "VideoSaveFolder", out string vfolder) && !string.IsNullOrWhiteSpace(vfolder))
                cfg.VideoSaveFolder = vfolder;
            if (Net48Compat.TryGetInt(root, "VideoCaptureMode", out int vmode))
                cfg.VideoCaptureMode = vmode is 0 or 1 or 4 ? vmode : 0;
            if (Net48Compat.TryGetInt(root, "VideoFormat", out int vfmt))
                cfg.VideoFormat = Net48Compat.Clamp(vfmt, 0, 2);
            if (Net48Compat.TryGetInt(root, "VideoFps", out int vfps))
                cfg.VideoFps = vfps is 15 or 24 or 30 or 60 or 90 or 120 ? vfps : 30;
            if (Net48Compat.TryGetBool(root, "VideoRecordSystemAudio", out bool vsys))
                cfg.VideoRecordSystemAudio = vsys;
            if (Net48Compat.TryGetBool(root, "VideoRecordMicrophone", out bool vmic))
                cfg.VideoRecordMicrophone = vmic;

            if (root.TryGetValue("EnabledSaveFormats", out var fmtsRaw) && fmtsRaw is object[] arr && arr.Length > 0)
            {
                var parsed = new List<int>();
                foreach (var item in arr)
                {
                    if (item is int fi && fi is >= 0 and <= 6) parsed.Add(fi);
                    else if (item is long fl && fl is >= 0 and <= 6) parsed.Add((int)fl);
                }
                if (parsed.Count > 0)
                    cfg.EnabledSaveFormats = parsed.Distinct().ToList();
            }

            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }

    public static void WriteInitialAppSettings(InstallOptions options)
    {
        try
        {
            string? dir = Path.GetDirectoryName(SettingsFilePath);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);

            var c = options.AppConfig;
            Dictionary<string, object?> root;
            if (c.ImportedBaseJson != null)
            {
                root = Net48Compat.DeepCloneObject(c.ImportedBaseJson);
            }
            else if (File.Exists(SettingsFilePath))
            {
                try
                {
                    root = Net48Compat.ParseJsonObject(File.ReadAllText(SettingsFilePath, Encoding.UTF8))
                        ?? new Dictionary<string, object?>(StringComparer.Ordinal);
                }
                catch
                {
                    root = new Dictionary<string, object?>(StringComparer.Ordinal);
                }
            }
            else
            {
                root = new Dictionary<string, object?>(StringComparer.Ordinal);
            }

            bool hadExisting = File.Exists(SettingsFilePath) && root.Count > 0 && c.ImportedBaseJson == null;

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
                root["ToastDurationSeconds"] = Net48Compat.Clamp(c.ToastDurationSeconds, 0, 120);
                root["CaptureOnPrintScreen"] = c.CaptureOnPrintScreen;
                root["CustomCaptureHotkey"] = c.CustomCaptureHotkey.ToJsonObject();
                root["CustomRepeatHotkey"] = c.CustomRepeatHotkey.ToJsonObject();
                root["CustomScrollingHotkey"] = c.CustomScrollingHotkey.ToJsonObject();
                root["ShowMagnifierLoupe"] = c.ShowMagnifierLoupe;
                root["ShowHexColorPicker"] = c.ShowHexColorPicker;
                root["LoupeShowTrigger"] = Net48Compat.Clamp(c.LoupeShowTrigger, 0, 2);
                root["AutoRedactPersonalDataEnabled"] = c.AutoRedactPersonalDataEnabled;
                root["GameDndMode"] = c.GameDndMode;
                root["IncludeCursorInScreenshots"] = c.IncludeCursorInScreenshots;
                root["PlayShutterSound"] = c.PlayShutterSound;
                root["AutoCopyToClipboard"] = c.AutoCopyToClipboard;
                root["AutoSaveScreenshots"] = c.AutoSaveScreenshots;
                root["AutoSaveFolder"] = string.IsNullOrWhiteSpace(c.AutoSaveFolder)
                    ? PreConfigSettings.GetDefaultScreenshotsFolder()
                    : c.AutoSaveFolder.Trim();
                root["OrganizeByYearMonth"] = c.OrganizeByYearMonth;

                int existingDef = Net48Compat.TryGetInt(root, "DefaultSaveFormat", out int d) ? d : -1;
                root["DefaultSaveFormat"] = formats.Contains(existingDef) ? existingDef : formats[0];
                root["EnabledSaveFormats"] = formats.Cast<object?>().ToArray();

                if (!hadExisting || options.SmoothAnimWasChanged)
                {
                    root["SmoothScrolling"] = c.SmoothScrolling;
                    root["EnableAnimations"] = c.EnableAnimations;
                }
                root["RememberWindowBounds"] = c.RememberWindowBounds;
                root["RememberCaptureMode"] = c.RememberModesAndTools;
                root["RememberEditorTools"] = c.RememberModesAndTools;
                root["RememberVideoEditorOptions"] = c.RememberModesAndTools;
                root["MinimizeToTrayOnClose"] = c.MinimizeToTrayOnClose;
                root["TrayLeftClickAction"] = Net48Compat.Clamp(c.TrayLeftClickAction, 0, 4);
                root["AutoCheckUpdates"] = c.AutoCheckUpdates;
                root["StartWithWindows"] = options.StartWithWindows;

                if (options.InstallVideoAddon)
                {
                    root["CustomVideoHotkey"] = c.CustomVideoHotkey.ToJsonObject();
                    root["VideoSaveFolder"] = string.IsNullOrWhiteSpace(c.VideoSaveFolder)
                        ? PreConfigSettings.GetDefaultVideosFolder()
                        : c.VideoSaveFolder.Trim();
                    root["VideoCaptureMode"] = c.VideoCaptureMode is 0 or 1 or 4 ? c.VideoCaptureMode : 0;
                    root["VideoFormat"] = Net48Compat.Clamp(c.VideoFormat, 0, 2);
                    root["VideoFps"] = c.VideoFps is 15 or 24 or 30 or 60 or 90 or 120 ? c.VideoFps : 30;
                    root["VideoRecordSystemAudio"] = c.VideoRecordSystemAudio;
                    root["VideoRecordMicrophone"] = c.VideoRecordMicrophone;
                }
            }

            string json = Net48Compat.SerializePrettyJson(root);
            string tmpPath = SettingsFilePath + ".tmp";
            string bakPath = SettingsFilePath + ".bak";
            File.WriteAllText(tmpPath, json, new UTF8Encoding(false));
            if (File.Exists(SettingsFilePath))
            {
                try { File.Copy(SettingsFilePath, bakPath, overwrite: true); } catch { }
            }
            Net48Compat.MoveOverwrite(tmpPath, SettingsFilePath);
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
        progress.Report((6, "Остановка запущенного SnipTen..."));
        await StopRunningAppAsync(null);

        // Automatically download & install official Microsoft .NET 8 Desktop Runtime when missing on Standard build
        if (!IsStandaloneBuild && options.AutoInstallDotNet8 && !CheckDotNet8DesktopRuntime().HasDotNet8Desktop)
        {
            await DownloadAndInstallDotNet8RuntimeAsync(progress);
        }

        progress.Report((46, "Подготовка папки установки..."));
        string dir = string.IsNullOrWhiteSpace(options.InstallDirectory)
            ? DefaultInstallDir
            : options.InstallDirectory.Trim();
        EnsureNotReparsePointDirectory(dir);
        Directory.CreateDirectory(dir);

        string exePath = Path.Combine(dir, "SnipTen.exe");
        string uninstallerPath = Path.Combine(dir, "Uninstall.exe");

        progress.Report((54, "Распаковка файлов SnipTen..."));
        await ExtractPayloadAsync(exePath);

        string selfPath = Net48Compat.CurrentExePath;
        if (!string.IsNullOrEmpty(selfPath) && File.Exists(selfPath) &&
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

        progress.Report((94, "Регистрация в Windows..."));
        RemoveLegacyElevatedAutostartTask();
        RegisterUninstallEntry(dir, exePath, uninstallerPath);
        SetAutostart(exePath, options.StartWithWindows);

        progress.Report((100, "Установка завершена!"));
    }

    private static async Task DownloadAndInstallDotNet8RuntimeAsync(IProgress<(int Percent, string Status)> progress)
    {
        const string metadataUrl = "https://builds.dotnet.microsoft.com/dotnet/release-metadata/8.0/releases.json";
        string tempExe = Path.Combine(Path.GetTempPath(), $"windowsdesktop-runtime-8-x64.{Guid.NewGuid():N}.exe");
        try
        {
            progress.Report((12, "Поиск официального .NET 8 Desktop Runtime..."));
            using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(6) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd($"SnipTenSetup/{InstallerVersion}");

            string metaText = await http.GetStringAsync(metadataUrl);
            var metaRoot = Net48Compat.ParseJsonObject(metaText);
            string? dlUrl = null;
            string? expectedSha512 = null;
            string rtVer = "8.0";

            if (metaRoot != null && metaRoot.TryGetValue("releases", out var relRaw) && relRaw is object[] releases)
            {
                foreach (var item in releases)
                {
                    if (item is not Dictionary<string, object?> rel) continue;
                    if (!rel.TryGetValue("windowsdesktop", out var wdRaw) || wdRaw is not Dictionary<string, object?> wd) continue;
                    if (Net48Compat.TryGetString(wd, "version", out string vStr) && !string.IsNullOrWhiteSpace(vStr))
                        rtVer = vStr;
                    if (!wd.TryGetValue("files", out var filesRaw) || filesRaw is not object[] files) continue;
                    foreach (var fItem in files)
                    {
                        if (fItem is not Dictionary<string, object?> f) continue;
                        if (!Net48Compat.TryGetString(f, "rid", out string rid) || !rid.Equals("win-x64", StringComparison.OrdinalIgnoreCase)) continue;
                        if (!Net48Compat.TryGetString(f, "name", out string name) || !name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) continue;
                        if (Net48Compat.TryGetString(f, "url", out string u) && IsTrustedMicrosoftUrl(u))
                        {
                            dlUrl = u;
                            if (Net48Compat.TryGetString(f, "hash", out string h) && h.Length == 128)
                                expectedSha512 = h.ToLowerInvariant();
                            break;
                        }
                    }
                    if (!string.IsNullOrWhiteSpace(dlUrl)) break;
                }
            }

            if (string.IsNullOrWhiteSpace(dlUrl) || string.IsNullOrWhiteSpace(expectedSha512))
                throw new InvalidOperationException("Не удалось получить ссылку на официальный .NET 8 Desktop Runtime.");

            progress.Report((16, $"Загрузка .NET 8 Desktop Runtime {rtVer}..."));
            using (var resp = await http.GetAsync(dlUrl, HttpCompletionOption.ResponseHeadersRead))
            {
                resp.EnsureSuccessStatusCode();
                long total = resp.Content.Headers.ContentLength ?? 0;
                using var input = await resp.Content.ReadAsStreamAsync();
                using var output = new FileStream(tempExe, FileMode.Create, FileAccess.Write, FileShare.None, 81920, true);
                byte[] buf = new byte[81920];
                long done = 0;
                int read;
                while ((read = await input.ReadAsync(buf, 0, buf.Length)) > 0)
                {
                    await output.WriteAsync(buf, 0, read);
                    done += read;
                    if (total > 0)
                    {
                        int pct = 16 + (int)Math.Round(18.0 * done / total);
                        progress.Report((pct, $"Загрузка .NET 8 Runtime ({done / (1024.0 * 1024.0):0.0} / {total / (1024.0 * 1024.0):0.0} МБ)..."));
                    }
                }
            }

            progress.Report((35, "Проверка SHA-512 подлинности .NET 8 Runtime..."));
            string actualSha512 = await Task.Run(() => Net48Compat.ComputeSha512Hex(tempExe));
            if (!Net48Compat.FixedTimeEqualsHex(actualSha512, expectedSha512))
                throw new InvalidOperationException("Ошибка проверки SHA-512 загруженного .NET 8 Desktop Runtime.");

            progress.Report((38, $"Установка .NET 8 Desktop Runtime {rtVer} (подтвердите UAC)..."));
            var psi = new ProcessStartInfo
            {
                FileName = tempExe,
                Arguments = "/install /passive /norestart",
                UseShellExecute = true,
                Verb = "runas"
            };
            using var proc = Process.Start(psi)
                ?? throw new InvalidOperationException("Не удалось запустить установщик .NET 8 Desktop Runtime.");
            await Task.Run(() => proc.WaitForExit());

            if (proc.ExitCode != 0 && proc.ExitCode != 3010 && proc.ExitCode != 1638)
            {
                throw new InvalidOperationException($"Установка .NET 8 Desktop Runtime завершилась с кодом {proc.ExitCode}.");
            }

            progress.Report((44, ".NET 8 Desktop Runtime установлен!"));
        }
        finally
        {
            TryDeleteFile(tempExe);
        }
    }

    public static async Task RunSilentUpdateAsync(string targetDir, int? oldPid, IProgress<(int Percent, string Status)> progress)
    {
        progress.Report((15, "Ожидание завершения SnipTen..."));
        await StopRunningAppAsync(oldPid);

        if (string.IsNullOrWhiteSpace(targetDir))
            targetDir = GetExistingInstallDir() ?? DefaultInstallDir;
        EnsureNotReparsePointDirectory(targetDir);
        Directory.CreateDirectory(targetDir);

        string exePath = Path.Combine(targetDir, "SnipTen.exe");
        string uninstallerPath = Path.Combine(targetDir, "Uninstall.exe");

        progress.Report((55, "Обновление файлов SnipTen..."));
        await ExtractPayloadAsync(exePath);

        string selfPath = Net48Compat.CurrentExePath;
        bool isInstalled = File.Exists(uninstallerPath) || !string.IsNullOrEmpty(GetExistingInstallDir());
        if (isInstalled && !string.IsNullOrEmpty(selfPath) && File.Exists(selfPath) &&
            !string.Equals(Path.GetFullPath(selfPath), Path.GetFullPath(uninstallerPath), StringComparison.OrdinalIgnoreCase))
        {
            try { File.Copy(selfPath, uninstallerPath, overwrite: true); } catch { }
            RegisterUninstallEntry(targetDir, exePath, uninstallerPath);
        }

        progress.Report((80, "Очистка устаревших задач..."));
        RemoveLegacyElevatedAutostartTask();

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

    public static async Task UninstallAsync(string targetDir, bool removeUserData, IProgress<(int Percent, string Status)> progress)
    {
        progress.Report((20, "Остановка SnipTen..."));
        await StopRunningAppAsync(null);

        progress.Report((50, "Удаление ярлыков и автозапуска..."));
        TryDeleteFile(DesktopShortcutPath);
        TryDeleteFile(StartMenuShortcutPath);
        SetAutostart("", enabled: false);

        progress.Report((75, "Удаление записи из Windows..."));
        try { Registry.CurrentUser.DeleteSubKeyTree(UninstallRegKey, throwOnMissingSubKey: false); } catch { }

        progress.Report((88, "Удаление файлов программы..."));
        string exePath = Path.Combine(targetDir, "SnipTen.exe");
        TryDeleteFile(exePath);

        if (removeUserData)
        {
            progress.Report((93, "Очистка настроек, истории и модуля видео..."));
            string[] dataDirs =
            [
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), AppName),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), AppName),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), AppName)
            ];
            foreach (string d in dataDirs)
            {
                try { if (Directory.Exists(d)) Directory.Delete(d, recursive: true); } catch { }
            }
        }
        else
        {
            try
            {
                string addonsDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), AppName, "addons");
                if (Directory.Exists(addonsDir)) Directory.Delete(addonsDir, recursive: true);
            }
            catch { }
        }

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
                        proc.Kill();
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
                        proc.Kill();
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
        using var resStream = asm.GetManifestResourceStream(PayloadResourceName);
        if (resStream == null)
        {
            throw new InvalidOperationException("Встроенный пакет SnipTen.exe не найден внутри установщика. Пересоберите релиз через build-release.ps1.");
        }

        string tempPath = destinationExePath + ".tmp";
        using (var gz = new GZipStream(resStream, CompressionMode.Decompress))
        using (var fs = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            await gz.CopyToAsync(fs);
        }

        for (int attempt = 0; attempt < 10; attempt++)
        {
            try
            {
                Net48Compat.MoveOverwrite(tempPath, destinationExePath);
                return;
            }
            catch (IOException)
            {
                await Task.Delay(250);
            }
        }

        Net48Compat.MoveOverwrite(tempPath, destinationExePath);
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
            key?.SetValue("DisplayName", AppName);
            key?.SetValue("DisplayVersion", InstallerVersion);
            key?.SetValue("Publisher", AppName);
            key?.SetValue("DisplayIcon", $"\"{exePath}\",0");
            key?.SetValue("InstallLocation", installDir);
            key?.SetValue("UninstallString", $"\"{uninstallerPath}\" --uninstall");
            key?.SetValue("QuietUninstallString", $"\"{uninstallerPath}\" --uninstall --silent");
            key?.SetValue("URLInfoAbout", "https://github.com/mozrg/SnipTen");
            key?.SetValue("InstallDate", DateTime.Now.ToString("yyyyMMdd"));
            key?.SetValue("EstimatedSize", (int)sizeKb, RegistryValueKind.DWord);
            key?.SetValue("NoModify", 1, RegistryValueKind.DWord);
            key?.SetValue("NoRepair", 1, RegistryValueKind.DWord);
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
                object? parsed = Net48Compat.ParseJson(await resp.Content.ReadAsStringAsync());
                var releases = new List<Dictionary<string, object?>>();
                if (parsed is object[] arr)
                {
                    foreach (var it in arr)
                        if (it is Dictionary<string, object?> d) releases.Add(d);
                }
                else if (parsed is Dictionary<string, object?> single)
                {
                    releases.Add(single);
                }

                foreach (var rel in releases)
                {
                    if (!rel.TryGetValue("assets", out var assetsRaw) || assetsRaw is not object[] assets)
                        continue;
                    tag = Net48Compat.TryGetString(rel, "tag_name", out string tg) ? tg : "";
                    string? sumsUrl = null;
                    string? apiDigest = null;

                    foreach (var aObj in assets)
                    {
                        if (aObj is not Dictionary<string, object?> a) continue;
                        string n = Net48Compat.TryGetString(a, "name", out string ns) ? ns : "";
                        string u = Net48Compat.TryGetString(a, "browser_download_url", out string us) ? us : "";
                        if (n.Equals(addonName, StringComparison.OrdinalIgnoreCase))
                        {
                            zipUrl = u;
                            if (Net48Compat.TryGetString(a, "digest", out string d))
                            {
                                d = d.Trim();
                                if (d.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase)) d = d.Substring(7).Trim();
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
                                    if (sp == 64 && t.Substring(sp + 1).Trim().TrimStart('*').EndsWith(addonName, StringComparison.OrdinalIgnoreCase))
                                    {
                                        expectedSha = t.Substring(0, 64).ToLowerInvariant();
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
                string.IsNullOrWhiteSpace(expectedSha) || expectedSha!.Length != 64)
                return;

            progress.Report((74, "Загрузка модуля записи видео..."));
            using (var dlResp = await http.GetAsync(zipUrl, HttpCompletionOption.ResponseHeadersRead))
            {
                dlResp.EnsureSuccessStatusCode();
                long total = dlResp.Content.Headers.ContentLength ?? 0;
                using var input = await dlResp.Content.ReadAsStreamAsync();
                using var output = new FileStream(tempZip, FileMode.Create, FileAccess.Write, FileShare.None, 81920, true);
                byte[] buf = new byte[81920];
                long done = 0;
                int read;
                while ((read = await input.ReadAsync(buf, 0, buf.Length)) > 0)
                {
                    await output.WriteAsync(buf, 0, read);
                    done += read;
                    if (total > 0)
                    {
                        int pct = 74 + (int)Math.Round(10.0 * done / total);
                        progress.Report((pct, $"Загрузка модуля записи видео ({done / (1024.0 * 1024.0):0.0} / {total / (1024.0 * 1024.0):0.0} МБ)..."));
                    }
                }
            }

            progress.Report((85, "Проверка SHA-256 модуля видео..."));
            string actualZipSha = await Task.Run(() => Net48Compat.ComputeSha256Hex(tempZip));
            if (!Net48Compat.FixedTimeEqualsHex(actualZipSha, expectedSha))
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

                string ffHashCheck = Net48Compat.ComputeSha256Hex(ffmpegTmp);
                if (!Net48Compat.FixedTimeEqualsHex(ffHashCheck, pinnedFfmpegSha256))
                {
                    TryDeleteFile(ffmpegTmp);
                    return;
                }

                Net48Compat.MoveOverwrite(ffmpegTmp, ffmpegDest);
                var lic = zip.Entries.FirstOrDefault(e => e.Name.StartsWith("LICENSE", StringComparison.OrdinalIgnoreCase));
                if (lic != null) try { lic.ExtractToFile(Path.Combine(addonDir, "LICENSE.ffmpeg.txt"), overwrite: true); } catch { }
            }

            var manifest = new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                ["Version"] = tag,
                ["FfmpegVersion"] = "9.1-essentials",
                ["ZipSha256"] = expectedSha,
                ["FfmpegSha256"] = pinnedFfmpegSha256,
                ["InstalledUtc"] = DateTime.UtcNow.ToString("O")
            };
            File.WriteAllText(Path.Combine(addonDir, "addon.json"), Net48Compat.SerializePrettyJson(manifest), new UTF8Encoding(false));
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

    private static bool IsTrustedMicrosoftUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url) || !Uri.TryCreate(url, UriKind.Absolute, out var uri)) return false;
        if (!string.Equals(uri.Scheme, "https", StringComparison.OrdinalIgnoreCase)) return false;
        string host = uri.Host.ToLowerInvariant();
        return host == "builds.dotnet.microsoft.com" || host == "download.visualstudio.microsoft.com" || host == "aka.ms";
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
