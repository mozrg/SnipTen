using System.ComponentModel;
using System.Diagnostics;
using System.Security.Principal;

namespace SnipTen.Services;

public static class ElevationService
{
    public const string ScheduledTaskName = "SnipTenAutoStart";

    private static bool? _isAdminCache;

    public static bool IsRunningAsAdmin
    {
        get
        {
            if (_isAdminCache.HasValue) return _isAdminCache.Value;
            try
            {
                using var identity = WindowsIdentity.GetCurrent();
                var principal = new WindowsPrincipal(identity);
                _isAdminCache = principal.IsInRole(WindowsBuiltInRole.Administrator);
            }
            catch
            {
                _isAdminCache = false;
            }
            return _isAdminCache.Value;
        }
    }

    public static void WaitForPreviousProcessIfRequested(string[] args)
    {
        for (int i = 0; i < args.Length - 1; i++)
        {
            if (args[i].Equals("--wait-pid", StringComparison.OrdinalIgnoreCase) &&
                int.TryParse(args[i + 1], out int prevPid) &&
                prevPid > 0 &&
                prevPid != Environment.ProcessId)
            {
                try
                {
                    using var proc = Process.GetProcessById(prevPid);
                    proc.WaitForExit(6000);
                }
                catch
                {
                    // Process already exited
                }
                break;
            }
        }
    }

    /// <summary>
    /// When an Administrator instance of SnipTen starts while a non-admin instance is already in the tray,
    /// cleanly shuts down the older non-admin SnipTen process(es) so the elevated instance can take over.
    /// </summary>
    public static bool TryReplaceExistingNonAdminInstances()
    {
        if (!IsRunningAsAdmin) return false;
        bool replacedAny = false;
        int myPid = Environment.ProcessId;
        try
        {
            foreach (var p in Process.GetProcessesByName("SnipTen"))
            {
                using (p)
                {
                    if (p.Id == myPid) continue;
                    try
                    {
                        p.CloseMainWindow();
                        if (!p.WaitForExit(500))
                        {
                            p.Kill();
                            p.WaitForExit(3000);
                        }
                        replacedAny = true;
                    }
                    catch { }
                }
            }
        }
        catch { }

        if (replacedAny)
            Thread.Sleep(200);
        return replacedAny;
    }

    /// <summary>
    /// Relaunches SnipTen via standard Windows UAC ("runas") so it can capture PrintScreen and show
    /// the capture overlay over Administrator-elevated games and system windows.
    /// Returns true if the user approved UAC and the elevated process started.
    /// </summary>
    public static bool TryRestartAsAdministrator(bool startMinimized)
    {
        string? exePath = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(exePath)) return false;

        string args = $"--wait-pid {Environment.ProcessId}";
        if (startMinimized) args += " --minimized";

        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = exePath,
                Arguments = args,
                UseShellExecute = true,
                Verb = "runas"
            };
            Process.Start(psi);
            return true;
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            // User cancelled UAC prompt
            return false;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Registers or removes a Windows Task Scheduler logon task with highest privileges when running elevated,
    /// allowing Start-with-Windows to launch elevated without a UAC prompt at every reboot.
    /// </summary>
    public static bool ConfigureElevatedAutostartTask(bool enable, string? exePath)
    {
        if (!IsRunningAsAdmin) return false;

        try
        {
            if (enable)
            {
                if (string.IsNullOrWhiteSpace(exePath)) return false;
                string tr = $"\\\"{exePath}\\\" --minimized";
                return RunSchtasks($"/Create /TN \"{ScheduledTaskName}\" /TR \"{tr}\" /SC ONLOGON /RL HIGHEST /F");
            }
            else
            {
                return RunSchtasks($"/Delete /TN \"{ScheduledTaskName}\" /F");
            }
        }
        catch
        {
            return false;
        }
    }

    public static bool IsElevatedAutostartTaskPresent()
    {
        try
        {
            return RunSchtasks($"/Query /TN \"{ScheduledTaskName}\"");
        }
        catch
        {
            return false;
        }
    }

    private static bool RunSchtasks(string arguments)
    {
        using var proc = Process.Start(new ProcessStartInfo
        {
            FileName = "schtasks.exe",
            Arguments = arguments,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        });
        if (proc == null) return false;
        proc.WaitForExit(4000);
        return proc.ExitCode == 0;
    }
}
