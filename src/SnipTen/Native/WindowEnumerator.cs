using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace SnipTen.Native;

internal sealed record WindowCandidate(IntPtr Handle, string Title, NativeMethods.RECT Bounds, string ProcessName = "");

internal static class WindowEnumerator
{
    public static List<WindowCandidate> GetSelectableAppWindows()
    {
        var virt = new NativeMethods.RECT
        {
            Left = NativeMethods.GetSystemMetrics(NativeMethods.SM_XVIRTUALSCREEN),
            Top = NativeMethods.GetSystemMetrics(NativeMethods.SM_YVIRTUALSCREEN),
            Right = NativeMethods.GetSystemMetrics(NativeMethods.SM_XVIRTUALSCREEN) + NativeMethods.GetSystemMetrics(NativeMethods.SM_CXVIRTUALSCREEN),
            Bottom = NativeMethods.GetSystemMetrics(NativeMethods.SM_YVIRTUALSCREEN) + NativeMethods.GetSystemMetrics(NativeMethods.SM_CYVIRTUALSCREEN)
        };

        var raw = GetVisibleWindows(virt);
        var results = new List<WindowCandidate>();
        foreach (var w in raw)
        {
            if (w.Bounds.Width < 120 || w.Bounds.Height < 80) continue;
            if (w.Title.Equals("Shell_TrayWnd", StringComparison.OrdinalIgnoreCase)) continue;
            string procName = TryGetProcessName(w.Handle);
            if (procName.Equals("SnipTen", StringComparison.OrdinalIgnoreCase)) continue;
            results.Add(w with { ProcessName = procName });
        }
        return results;
    }

    public static bool TryFindWindowPhysicalRect(string? processName, string? title, out System.Windows.Int32Rect rect)
    {
        rect = System.Windows.Int32Rect.Empty;
        if (string.IsNullOrWhiteSpace(processName) && string.IsNullOrWhiteSpace(title))
            return false;

        var windows = GetSelectableAppWindows();
        WindowCandidate? match = null;

        if (!string.IsNullOrWhiteSpace(processName) && !string.IsNullOrWhiteSpace(title))
        {
            match = windows.FirstOrDefault(w =>
                w.ProcessName.Equals(processName, StringComparison.OrdinalIgnoreCase) &&
                w.Title.Equals(title, StringComparison.OrdinalIgnoreCase));
        }

        if (match == null && !string.IsNullOrWhiteSpace(processName))
        {
            match = windows.FirstOrDefault(w =>
                w.ProcessName.Equals(processName, StringComparison.OrdinalIgnoreCase));
        }

        if (match == null && !string.IsNullOrWhiteSpace(title))
        {
            match = windows.FirstOrDefault(w =>
                w.Title.Contains(title, StringComparison.OrdinalIgnoreCase));
        }

        if (match != null && match.Bounds.Width >= 32 && match.Bounds.Height >= 32)
        {
            rect = new System.Windows.Int32Rect(match.Bounds.Left, match.Bounds.Top, match.Bounds.Width, match.Bounds.Height);
            return true;
        }
        return false;
    }

    private static string TryGetProcessName(IntPtr hWnd)
    {
        try
        {
            NativeMethods.GetWindowThreadProcessId(hWnd, out uint pid);
            if (pid == 0) return "";
            using var p = Process.GetProcessById((int)pid);
            return p.ProcessName;
        }
        catch
        {
            return "";
        }
    }

    private static readonly HashSet<string> IgnoredClasses = new(StringComparer.OrdinalIgnoreCase)
    {
        "Progman",
        "WorkerW",
        "Button",
        "Windows.UI.Core.CoreWindow",
        "Shell_SecondaryTrayWnd",
        "ForegroundStaging",
        "ApplicationManager_DesktopShellWindow",
        "EdgeUiInputTopWndClass",
        "MultitaskingViewFrame",
        "Xaml_WindowedPopupClass"
    };

    public static List<WindowCandidate> GetVisibleWindows(NativeMethods.RECT virtualBounds)
    {
        var results = new List<WindowCandidate>();
        uint currentPid = (uint)Environment.ProcessId;
        var classSb = new StringBuilder(256);
        var titleSb = new StringBuilder(256);

        NativeMethods.EnumWindows((hWnd, _) =>
        {
            if (!NativeMethods.IsWindowVisible(hWnd) || NativeMethods.IsIconic(hWnd))
                return true;

            NativeMethods.GetWindowThreadProcessId(hWnd, out uint pid);
            if (pid == currentPid)
                return true;

            int exStyle = NativeMethods.GetWindowLong(hWnd, NativeMethods.GWL_EXSTYLE);
            if ((exStyle & NativeMethods.WS_EX_TOOLWINDOW) != 0)
                return true;

            if (NativeMethods.DwmGetWindowAttribute(hWnd, NativeMethods.DWMWA_CLOAKED, out int cloaked, sizeof(int)) == 0 && cloaked != 0)
                return true;

            classSb.Clear();
            NativeMethods.GetClassName(hWnd, classSb, classSb.Capacity);
            string className = classSb.ToString();
            if (IgnoredClasses.Contains(className))
                return true;

            NativeMethods.RECT rect;
            if (NativeMethods.DwmGetWindowAttribute(hWnd, NativeMethods.DWMWA_EXTENDED_FRAME_BOUNDS, out rect, Marshal.SizeOf<NativeMethods.RECT>()) != 0)
            {
                if (!NativeMethods.GetWindowRect(hWnd, out rect))
                    return true;
            }

            // Clip to virtual desktop bounds
            int left = Math.Max(rect.Left, virtualBounds.Left);
            int top = Math.Max(rect.Top, virtualBounds.Top);
            int right = Math.Min(rect.Right, virtualBounds.Right);
            int bottom = Math.Min(rect.Bottom, virtualBounds.Bottom);

            if (right - left < 24 || bottom - top < 24)
                return true;

            titleSb.Clear();
            NativeMethods.GetWindowText(hWnd, titleSb, titleSb.Capacity);
            string title = titleSb.ToString();

            // Skip untitled invisible helper windows except the taskbar
            if (string.IsNullOrWhiteSpace(title) && !className.Equals("Shell_TrayWnd", StringComparison.OrdinalIgnoreCase))
                return true;

            results.Add(new WindowCandidate(
                hWnd,
                string.IsNullOrWhiteSpace(title) ? className : title,
                new NativeMethods.RECT { Left = left, Top = top, Right = right, Bottom = bottom }));

            return true;
        }, IntPtr.Zero);

        return results;
    }
}
