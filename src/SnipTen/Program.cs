using System.Runtime.CompilerServices;
using SnipTen.Services;

namespace SnipTen;

internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        // Headless isolated video recording worker mode: skips WPF (PresentationFramework / d3d9 / wpfgfx) completely!
        // Keeps the long-lived tray process free of ~140 MB of D3D11/NVENC/MediaFoundation driver DLLs and
        // releases 100% of GPU/driver RAM and handles back to Windows the instant recording stops.
        if (args.Length > 0 && string.Equals(args[0], "--record-worker", StringComparison.OrdinalIgnoreCase))
        {
            int parentPid = args.Length > 1 && int.TryParse(args[1], out int parsedPid) ? parsedPid : 0;
            return NativeRecorderWorkerHost.RunWorkerProcess(parentPid);
        }

        return RunWpfApplication();
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int RunWpfApplication()
    {
        var app = new App();
        app.InitializeComponent();
        return app.Run();
    }
}
