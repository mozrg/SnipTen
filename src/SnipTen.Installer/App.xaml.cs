using System.Windows;
using WpfApplication = System.Windows.Application;

namespace SnipTen.Installer;

public partial class App : WpfApplication
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        bool isUninstall = e.Args.Any(a => a.Equals("--uninstall", StringComparison.OrdinalIgnoreCase));
        bool isUpdate = e.Args.Any(a => a.Equals("--update", StringComparison.OrdinalIgnoreCase));
        bool isSilent = e.Args.Any(a => a.Equals("--silent", StringComparison.OrdinalIgnoreCase));

        string? dirArg = GetArgValue(e.Args, "--dir");
        int? pidArg = int.TryParse(GetArgValue(e.Args, "--pid"), out int pid) ? pid : null;

        var mode = isUninstall ? SetupMode.Uninstall
            : isUpdate ? SetupMode.Update
            : SetupMode.Install;

        var win = new MainWindow(mode, dirArg, pidArg, isSilent);
        MainWindow = win;
        win.Show();
    }

    private static string? GetArgValue(string[] args, string flag)
    {
        for (int i = 0; i < args.Length - 1; i++)
        {
            if (args[i].Equals(flag, StringComparison.OrdinalIgnoreCase))
                return args[i + 1];
        }
        return null;
    }
}
