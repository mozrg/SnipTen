using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace SnipTen.Native;

internal sealed record WindowCandidate(
    IntPtr Handle,
    string Title,
    NativeMethods.RECT Bounds,
    string ProcessName = "",
    NativeMethods.RECT? ClientBounds = null)
{
    public NativeMethods.RECT EffectiveClientBounds => ClientBounds ?? Bounds;
}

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

    public static bool TryFindWindowPhysicalRect(
        string? processName,
        string? title,
        out System.Windows.Int32Rect rect,
        bool excludeTitleBar = false)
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

        if (match != null)
        {
            var b = excludeTitleBar ? match.EffectiveClientBounds : match.Bounds;
            if (b.Width >= 32 && b.Height >= 32)
            {
                rect = new System.Windows.Int32Rect(b.Left, b.Top, b.Width, b.Height);
                return true;
            }
        }
        return false;
    }

    /// <summary>
    /// Pure geometry resolver that removes the window title bar (close/minimize/maximize strip)
    /// when a window is NOT fullscreen, supporting both classic Win32 non-client title bars
    /// and modern DWM extended-frame / custom-chrome apps (Explorer, Chrome, Edge, Discord, VS Code, Electron).
    /// Fullscreen and borderless captionless windows are returned untouched.
    /// </summary>
    internal static NativeMethods.RECT ComputeTitleBarExcludedBounds(
        NativeMethods.RECT extBounds,
        NativeMethods.RECT virtualBounds,
        NativeMethods.RECT monitorBounds,
        NativeMethods.RECT? clientScreenRect,
        bool hasCaptionStyle,
        int dwmCaptionButtonsBottom,
        int titleBarInfoBottomOffset,
        bool titleBarInvisible,
        int systemTitleBarHeight)
    {
        // Fullscreen window covers the full monitor — never crop!
        bool coversFullMonitor =
            monitorBounds.Width >= 320 && monitorBounds.Height >= 240 &&
            extBounds.Left <= monitorBounds.Left + 2 &&
            extBounds.Top <= monitorBounds.Top + 2 &&
            extBounds.Right >= monitorBounds.Right - 2 &&
            extBounds.Bottom >= monitorBounds.Bottom - 2;
        if (coversFullMonitor)
            return extBounds;

        // Case 1: Classic Win32 / DirectX / OpenGL / Java / standard app window where OS draws non-client title bar
        // (GetClientRect + ClientToScreen gives the exact pixel-accurate content viewport below the title bar).
        if (clientScreenRect.HasValue)
        {
            var cli = clientScreenRect.Value;
            int clientTopOffset = cli.Top - extBounds.Top;
            if (clientTopOffset >= 16 && clientTopOffset <= Math.Min(120, extBounds.Height / 2))
            {
                int l = Math.Max(Math.Max(cli.Left, extBounds.Left), virtualBounds.Left);
                int t = Math.Max(Math.Max(cli.Top, extBounds.Top), virtualBounds.Top);
                int r = Math.Min(Math.Min(cli.Right, extBounds.Right), virtualBounds.Right);
                int b = Math.Min(Math.Min(cli.Bottom, extBounds.Bottom), virtualBounds.Bottom);
                if (r - l >= 32 && b - t >= 32)
                    return new NativeMethods.RECT { Left = l, Top = t, Right = r, Bottom = b };
            }
        }

        // Case 2: DWM extended-frame / custom-chrome windows (Explorer, Chrome/Brave/Edge, Discord, VS Code, Electron, WinUI)
        // where client area extends to extBounds.Top (clientTopOffset == 0), yet a real title bar with close/min/max exists!
        int capBtnTrim = dwmCaptionButtonsBottom > 0 && dwmCaptionButtonsBottom < 120
            ? dwmCaptionButtonsBottom + 1
            : 0;
        int tiTrim = titleBarInfoBottomOffset > 0 && titleBarInfoBottomOffset < 120
            ? titleBarInfoBottomOffset
            : 0;
        int stdTrim = systemTitleBarHeight > 0 && systemTitleBarHeight < 120
            ? systemTitleBarHeight
            : 31;

        if (!titleBarInvisible && (hasCaptionStyle || capBtnTrim > 0))
        {
            int topTrim = Math.Max(capBtnTrim, Math.Max(tiTrim, stdTrim));
            topTrim = Math.Clamp(topTrim, 0, Math.Min(120, extBounds.Height / 3));
            if (topTrim >= 16)
            {
                int l = extBounds.Left;
                int r = extBounds.Right;
                int b = extBounds.Bottom;
                // Trim subtle 1px window borders on left/right/bottom if client rect sits cleanly inside extBounds
                if (clientScreenRect.HasValue)
                {
                    var cli = clientScreenRect.Value;
                    if (cli.Left > extBounds.Left && cli.Left - extBounds.Left <= 12) l = cli.Left;
                    if (cli.Right < extBounds.Right && extBounds.Right - cli.Right <= 12) r = cli.Right;
                    if (cli.Bottom < extBounds.Bottom && extBounds.Bottom - cli.Bottom <= 12) b = cli.Bottom;
                }

                l = Math.Max(l, virtualBounds.Left);
                int t = Math.Max(extBounds.Top + topTrim, virtualBounds.Top);
                r = Math.Min(r, virtualBounds.Right);
                b = Math.Min(b, virtualBounds.Bottom);
                if (r - l >= 32 && b - t >= 32)
                    return new NativeMethods.RECT { Left = l, Top = t, Right = r, Bottom = b };
            }
        }

        // Case 3: Borderless / frameless window with no caption bar -> return untouched
        return extBounds;
    }

    internal static NativeMethods.RECT ComputeClientBoundsWithoutTitleBar(
        IntPtr hWnd,
        NativeMethods.RECT extBounds,
        NativeMethods.RECT virtualBounds)
    {
        try
        {
            var monBounds = virtualBounds;
            IntPtr hMon = NativeMethods.MonitorFromWindow(hWnd, NativeMethods.MONITOR_DEFAULTTONEAREST);
            if (hMon != IntPtr.Zero)
            {
                var mi = new NativeMethods.MONITORINFO { cbSize = Marshal.SizeOf<NativeMethods.MONITORINFO>() };
                if (NativeMethods.GetMonitorInfo(hMon, ref mi))
                    monBounds = mi.rcMonitor;
            }

            NativeMethods.RECT? clientScreenRect = null;
            if (NativeMethods.GetClientRect(hWnd, out var cli) && cli.Width >= 32 && cli.Height >= 32)
            {
                var tl = new NativeMethods.POINT { X = 0, Y = 0 };
                var br = new NativeMethods.POINT { X = cli.Right, Y = cli.Bottom };
                if (NativeMethods.ClientToScreen(hWnd, ref tl) && NativeMethods.ClientToScreen(hWnd, ref br))
                {
                    clientScreenRect = new NativeMethods.RECT
                    {
                        Left = tl.X,
                        Top = tl.Y,
                        Right = br.X,
                        Bottom = br.Y
                    };
                }
            }

            int style = NativeMethods.GetWindowLong(hWnd, NativeMethods.GWL_STYLE);
            bool hasCaptionStyle = (style & NativeMethods.WS_CAPTION) == NativeMethods.WS_CAPTION;

            int dwmCapBottom = 0;
            if (NativeMethods.DwmGetWindowAttribute(
                    hWnd, NativeMethods.DWMWA_CAPTION_BUTTON_BOUNDS,
                    out NativeMethods.RECT capBtn, Marshal.SizeOf<NativeMethods.RECT>()) == 0 &&
                capBtn.Bottom > capBtn.Top)
            {
                dwmCapBottom = capBtn.Bottom;
            }

            bool titleBarInvisible = false;
            int tiBottomOffset = 0;
            var ti = new NativeMethods.TITLEBARINFO { cbSize = Marshal.SizeOf<NativeMethods.TITLEBARINFO>() };
            if (NativeMethods.GetTitleBarInfo(hWnd, ref ti))
            {
                titleBarInvisible = (ti.state0 & NativeMethods.STATE_SYSTEM_INVISIBLE) != 0;
                if (!titleBarInvisible && ti.rcTitleBar.Bottom > extBounds.Top)
                    tiBottomOffset = ti.rcTitleBar.Bottom - extBounds.Top;
            }

            int sysTitleBarHeight = 31;
            try
            {
                uint dpi = NativeMethods.GetDpiForWindow(hWnd);
                if (dpi < 72) dpi = 96;
                int cyCap = NativeMethods.GetSystemMetricsForDpi(NativeMethods.SM_CYCAPTION, dpi);
                int cyFrame = NativeMethods.GetSystemMetricsForDpi(NativeMethods.SM_CYSIZEFRAME, dpi)
                            + NativeMethods.GetSystemMetricsForDpi(NativeMethods.SM_CXPADDEDBORDER, dpi);
                if (cyCap + cyFrame > 0)
                    sysTitleBarHeight = cyCap + cyFrame;
            }
            catch
            {
                int cyCap = NativeMethods.GetSystemMetrics(NativeMethods.SM_CYCAPTION);
                int cyFrame = NativeMethods.GetSystemMetrics(NativeMethods.SM_CYSIZEFRAME)
                            + NativeMethods.GetSystemMetrics(NativeMethods.SM_CXPADDEDBORDER);
                if (cyCap + cyFrame > 0)
                    sysTitleBarHeight = cyCap + cyFrame;
            }

            return ComputeTitleBarExcludedBounds(
                extBounds,
                virtualBounds,
                monBounds,
                clientScreenRect,
                hasCaptionStyle,
                dwmCapBottom,
                tiBottomOffset,
                titleBarInvisible,
                sysTitleBarHeight);
        }
        catch
        {
            return extBounds;
        }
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

            var clippedBounds = new NativeMethods.RECT { Left = left, Top = top, Right = right, Bottom = bottom };
            var clientBounds = className.Equals("Shell_TrayWnd", StringComparison.OrdinalIgnoreCase)
                ? clippedBounds
                : ComputeClientBoundsWithoutTitleBar(hWnd, clippedBounds, virtualBounds);

            results.Add(new WindowCandidate(
                hWnd,
                string.IsNullOrWhiteSpace(title) ? className : title,
                clippedBounds,
                ClientBounds: clientBounds));

            return true;
        }, IntPtr.Zero);

        return results;
    }
}
