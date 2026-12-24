using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using Microsoft.Win32;

namespace SnipTen.Installer;

internal sealed class InstallOptions
{
    public string InstallDirectory { get; set; } = InstallEngine.DefaultInstallDir;
    public bool CreateDesktopShortcut { get; set; } = true;
    public bool CreateStartMenuShortcut { get; set; } = true;
    public bool StartWithWindows { get; set; } = true;
    public bool LaunchAfterInstall { get; set; } = true;
}

internal static class InstallEngine
{
    public const string AppName = "SnipTen";
    public const string PayloadResourceName = "SnipTen.Payload.gz";
    private const string UninstallRegKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\SnipTen";
    private const string RunRegKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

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

    public static async Task InstallAsync(InstallOptions options, IProgress<(int Percent, string Status)> progress)
    {
        progress.Report((10, "Остановка запущенного SnipTen..."));
        await StopRunningAppAsync(null);

        progress.Report((30, "Подготовка папки установки..."));
        string dir = string.IsNullOrWhiteSpace(options.InstallDirectory)
            ? DefaultInstallDir
            : options.InstallDirectory.Trim();
        Directory.CreateDirectory(dir);

        string exePath = Path.Combine(dir, "SnipTen.exe");
        string uninstallerPath = Path.Combine(dir, "Uninstall.exe");

        progress.Report((55, "Распаковка файлов SnipTen..."));
        await ExtractPayloadAsync(exePath);

        // Copy installer itself as Uninstall.exe
        string? selfPath = Environment.ProcessPath;
        if (!string.IsNullOrEmpty(selfPath) &&
            !string.Equals(Path.GetFullPath(selfPath), Path.GetFullPath(uninstallerPath), StringComparison.OrdinalIgnoreCase))
        {
            File.Copy(selfPath, uninstallerPath, overwrite: true);
        }

        progress.Report((75, "Создание ярлыков..."));
        if (options.CreateDesktopShortcut)
            CreateShortcut(DesktopShortcutPath, exePath, "SnipTen — Быстрые скриншоты и редактор");
        else if (File.Exists(DesktopShortcutPath))
            TryDeleteFile(DesktopShortcutPath);

        if (options.CreateStartMenuShortcut)
            CreateShortcut(StartMenuShortcutPath, exePath, "SnipTen — Быстрые скриншоты и редактор");

        progress.Report((90, "Регистрация в Windows..."));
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

        // Update uninstaller & registry version if installed
        string? selfPath = Environment.ProcessPath;
        bool isInstalled = File.Exists(uninstallerPath) || !string.IsNullOrEmpty(GetExistingInstallDir());
        if (isInstalled && !string.IsNullOrEmpty(selfPath) &&
            !string.Equals(Path.GetFullPath(selfPath), Path.GetFullPath(uninstallerPath), StringComparison.OrdinalIgnoreCase))
        {
            try { File.Copy(selfPath, uninstallerPath, overwrite: true); } catch { }
            RegisterUninstallEntry(targetDir, exePath, uninstallerPath);
        }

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
            using var key = Registry.CurrentUser.OpenSubKey(RunRegKey, writable: true);
            if (key == null) return;
            if (enabled && !string.IsNullOrWhiteSpace(exePath))
                key.SetValue(AppName, $"\"{exePath}\" --minimized");
            else
                key.DeleteValue(AppName, throwOnMissingValue: false);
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
