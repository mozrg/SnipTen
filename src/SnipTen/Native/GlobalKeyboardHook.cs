using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Threading;
using SnipTen.Models;

namespace SnipTen.Native;

public sealed class GlobalKeyboardHook : IDisposable
{
    private readonly Dispatcher _dispatcher;
    private readonly NativeMethods.LowLevelKeyboardProc _proc;
    private IntPtr _hookId = IntPtr.Zero;
    private long _lastTriggerTick;
    private bool _disposed;

    public bool CaptureOnPrintScreen { get; set; } = true;
    public HotkeyBinding? CustomCaptureHotkey { get; set; }
    public HotkeyBinding? CustomRepeatHotkey { get; set; }
    public HotkeyBinding? CustomRulerHotkey { get; set; }
    public HotkeyBinding? CustomQrHotkey { get; set; }
    public bool IsSuppressed { get; set; }

    public event Action? HotkeyTriggered;
    public event Action? RepeatRegionTriggered;
    public event Action? RulerTriggered;
    public event Action? QrScanTriggered;

    public GlobalKeyboardHook(Dispatcher dispatcher)
    {
        _dispatcher = dispatcher;
        _proc = HookCallback;
    }

    public void ApplySettings(AppSettings settings)
    {
        CaptureOnPrintScreen = settings.CaptureOnPrintScreen;
        CustomCaptureHotkey = settings.CustomCaptureHotkey?.Clone();
        CustomRepeatHotkey = settings.CustomRepeatHotkey?.Clone();
        CustomRulerHotkey = settings.CustomRulerHotkey?.Clone();
        CustomQrHotkey = settings.CustomQrHotkey?.Clone();
    }

    public void Install()
    {
        if (_hookId != IntPtr.Zero) return;
        using var curProcess = Process.GetCurrentProcess();
        using var curModule = curProcess.MainModule;
        var moduleHandle = NativeMethods.GetModuleHandle(curModule?.ModuleName);
        _hookId = NativeMethods.SetWindowsHookEx(NativeMethods.WH_KEYBOARD_LL, _proc, moduleHandle, 0);
    }

    private IntPtr HookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0 && !IsSuppressed)
        {
            int msg = wParam.ToInt32();
            if (msg == NativeMethods.WM_KEYDOWN || msg == NativeMethods.WM_SYSKEYDOWN)
            {
                var hookStruct = Marshal.PtrToStructure<NativeMethods.KBDLLHOOKSTRUCT>(lParam);
                uint vk = hookStruct.vkCode;

                bool ctrl = NativeMethods.IsKeyDown(NativeMethods.VK_CONTROL);
                bool shift = NativeMethods.IsKeyDown(NativeMethods.VK_SHIFT);
                bool alt = NativeMethods.IsKeyDown(NativeMethods.VK_MENU);
                bool win = NativeMethods.IsKeyDown(NativeMethods.VK_LWIN) || NativeMethods.IsKeyDown(NativeMethods.VK_RWIN);

                // Check specific custom bindings first (so e.g. Shift+PrintScreen beats plain PrintScreen)
                if (CustomRepeatHotkey?.Matches(vk, ctrl, shift, alt, win) == true)
                {
                    return TriggerAction(() => RepeatRegionTriggered?.Invoke());
                }

                if (CustomRulerHotkey?.Matches(vk, ctrl, shift, alt, win) == true)
                {
                    return TriggerAction(() => RulerTriggered?.Invoke());
                }

                if (CustomQrHotkey?.Matches(vk, ctrl, shift, alt, win) == true)
                {
                    return TriggerAction(() => QrScanTriggered?.Invoke());
                }

                if (CustomCaptureHotkey?.Matches(vk, ctrl, shift, alt, win) == true)
                {
                    return TriggerAction(() => HotkeyTriggered?.Invoke());
                }

                if (CaptureOnPrintScreen && vk == NativeMethods.VK_SNAPSHOT && !ctrl && !shift && !alt && !win)
                {
                    return TriggerAction(() => HotkeyTriggered?.Invoke());
                }
            }
        }

        return NativeMethods.CallNextHookEx(_hookId, nCode, wParam, lParam);
    }

    private IntPtr TriggerAction(Action action)
    {
        long now = Environment.TickCount64;
        if (now - _lastTriggerTick > 350)
        {
            _lastTriggerTick = now;
            _dispatcher.BeginInvoke(DispatcherPriority.Normal, action);
        }
        return (IntPtr)1;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (_hookId != IntPtr.Zero)
        {
            NativeMethods.UnhookWindowsHookEx(_hookId);
            _hookId = IntPtr.Zero;
        }
    }
}
