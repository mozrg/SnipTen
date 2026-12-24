using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using SnipTen.Native;
using WpfClipboard = System.Windows.Clipboard;
using WpfDataFormats = System.Windows.DataFormats;

namespace SnipTen.Services;

/// <summary>
/// Non-elevated fallback listener: when an Administrator-elevated fullscreen game (e.g. anti-cheat / UE5 game)
/// is focused, Windows UIPI blocks non-elevated keyboard hooks and instead executes Windows's built-in
/// PrintScreen clipboard copy. This listener detects that exact raw full-screen clipboard copy so SnipTen
/// still auto-saves the screenshot and notifies the user (without false-triggering on normal Ctrl+C copies).
/// </summary>
public sealed class ElevatedGamePrintScreenFallback : IDisposable
{
    private readonly Dispatcher _dispatcher;
    private readonly Func<bool> _shouldListen;
    private HwndSource? _hwndSource;
    private bool _listening;
    private long _lastHandledTick;
    private bool _disposed;

    public event Action<BitmapSource>? ElevatedGamePrintScreenCaptured;

    public ElevatedGamePrintScreenFallback(Dispatcher dispatcher, Func<bool> shouldListen)
    {
        _dispatcher = dispatcher;
        _shouldListen = shouldListen;
    }

    public void Start()
    {
        // Only needed when SnipTen is NOT elevated; when elevated, WH_KEYBOARD_LL intercepts PrintScreen directly!
        if (_disposed || _listening || ElevationService.IsRunningAsAdmin) return;

        void Init()
        {
            if (_disposed || _listening) return;
            var p = new HwndSourceParameters("SnipTenClipFallback")
            {
                ParentWindow = NativeMethods.HWND_MESSAGE,
                Width = 0,
                Height = 0,
                WindowStyle = 0
            };
            _hwndSource = new HwndSource(p);
            _hwndSource.AddHook(WndProc);
            _listening = NativeMethods.AddClipboardFormatListener(_hwndSource.Handle);
        }

        if (_dispatcher.CheckAccess()) Init();
        else _dispatcher.Invoke(Init);
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == NativeMethods.WM_CLIPBOARDUPDATE && !_disposed)
        {
            long now = Environment.TickCount64;
            if (now - _lastHandledTick > 900 &&
                now - ImageExportService.LastInternalCopyTick > 1800 &&
                _shouldListen() &&
                NativeMethods.IsForegroundProcessElevated())
            {
                _lastHandledTick = now;
                _ = _dispatcher.BeginInvoke(DispatcherPriority.Background, TryCaptureRawPrintScreenFromClipboard);
            }
        }
        return IntPtr.Zero;
    }

    private void TryCaptureRawPrintScreenFromClipboard()
    {
        try
        {
            if (_disposed || !_shouldListen()) return;
            if (Environment.TickCount64 - ImageExportService.LastInternalCopyTick <= 1800) return;

            var data = WpfClipboard.GetDataObject();
            if (data == null) return;

            // Built-in Windows PrintScreen places ONLY raw CF_BITMAP / CF_DIB — never FileDrop, HTML, or PNG!
            if (data.GetDataPresent(WpfDataFormats.FileDrop) ||
                data.GetDataPresent(WpfDataFormats.Html) ||
                data.GetDataPresent("PNG"))
                return;

            if (!WpfClipboard.ContainsImage()) return;

            var img = WpfClipboard.GetImage();
            if (img == null || img.PixelWidth < 320 || img.PixelHeight < 200) return;

            // Verify image dimensions match either the virtual screen or the foreground monitor (exact PrintScreen / Alt+PrintScreen signature)
            int vW = NativeMethods.GetSystemMetrics(NativeMethods.SM_CXVIRTUALSCREEN);
            int vH = NativeMethods.GetSystemMetrics(NativeMethods.SM_CYVIRTUALSCREEN);
            bool matchesVirtual = img.PixelWidth == vW && img.PixelHeight == vH;

            bool matchesFgMonitor = false;
            IntPtr fg = NativeMethods.GetForegroundWindow();
            if (fg != IntPtr.Zero && NativeMethods.GetWindowRect(fg, out var fgRect))
            {
                var mon = NativeMethods.MonitorFromPoint(new NativeMethods.POINT { X = (fgRect.Left + fgRect.Right) / 2, Y = (fgRect.Top + fgRect.Bottom) / 2 }, NativeMethods.MONITOR_DEFAULTTONEAREST);
                var mi = new NativeMethods.MONITORINFO { cbSize = Marshal.SizeOf<NativeMethods.MONITORINFO>() };
                if (NativeMethods.GetMonitorInfo(mon, ref mi))
                {
                    matchesFgMonitor = (img.PixelWidth == mi.rcMonitor.Width && img.PixelHeight == mi.rcMonitor.Height) ||
                                       (img.PixelWidth == fgRect.Width && img.PixelHeight == fgRect.Height);
                }
            }

            if (!matchesVirtual && !matchesFgMonitor) return;

            var normalized = ScreenCaptureService.NormalizeTo96DpiBgra32(img);
            ElevatedGamePrintScreenCaptured?.Invoke(normalized);
        }
        catch
        {
            // Clipboard temporarily locked by another app — ignore silently
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (_hwndSource != null)
        {
            try
            {
                if (_listening)
                    NativeMethods.RemoveClipboardFormatListener(_hwndSource.Handle);
                _hwndSource.RemoveHook(WndProc);
                _hwndSource.Dispose();
            }
            catch { }
            _hwndSource = null;
            _listening = false;
        }
    }
}
