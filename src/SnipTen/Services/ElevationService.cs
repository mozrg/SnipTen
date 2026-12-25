using System.ComponentModel;
using System.Diagnostics;
using System.Security.Principal;

namespace SnipTen.Services;

public static class ElevationService
{
    public const string LegacyScheduledTaskName = "SnipTenAutoStart";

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
    /// Relaunches SnipTen manually via standard Windows UAC ("runas") so it can capture PrintScreen
    /// and display the capture overlay over Administrator-elevated games and system windows.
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
    /// Returns true if the legacy elevated scheduled task SnipTenAutoStart (v1.0.4/v1.0.5) still exists.
    /// </summary>
    public static bool IsLegacyElevatedAutostartTaskPresent()
    {
        try
        {
            using var proc = Process.Start(new ProcessStartInfo
            {
                FileName = "schtasks.exe",
                Arguments = $"/Query /TN \"{LegacyScheduledTaskName}\"",
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            });
            if (proc == null) return false;
            proc.WaitForExit(3500);
            return proc.ExitCode == 0;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Prompts UAC to delete the legacy SnipTenAutoStart elevated scheduled task when running non-admin.
    /// </summary>
    public static bool TryRemoveLegacyTaskInteractive()
    {
        if (IsRunningAsAdmin)
        {
            RemoveLegacyElevatedAutostartTask();
            return !IsLegacyElevatedAutostartTaskPresent();
        }

        try
        {
            using var proc = Process.Start(new ProcessStartInfo
            {
                FileName = "schtasks.exe",
                Arguments = $"/Delete /TN \"{LegacyScheduledTaskName}\" /F",
                UseShellExecute = true,
                Verb = "runas",
                WindowStyle = ProcessWindowStyle.Hidden
            });
            if (proc == null) return false;
            proc.WaitForExit(8000);
            return !IsLegacyElevatedAutostartTaskPresent();
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Deletes the legacy SnipTenAutoStart elevated scheduled task (from v1.0.4/v1.0.5)
    /// to eliminate privilege escalation risk from user-writable %LOCALAPPDATA%.
    /// </summary>
    public static void RemoveLegacyElevatedAutostartTask()
    {
        try
        {
            using var proc = Process.Start(new ProcessStartInfo
            {
                FileName = "schtasks.exe",
                Arguments = $"/Delete /TN \"{LegacyScheduledTaskName}\" /F",
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            });
            proc?.WaitForExit(4000);
        }
        catch { }
    }
}
