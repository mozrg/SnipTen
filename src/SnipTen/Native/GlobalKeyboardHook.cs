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
    public SecondaryHotkeyOption SecondaryHotkey { get; set; } = SecondaryHotkeyOption.CtrlShiftS;
    public RepeatHotkeyOption RepeatHotkey { get; set; } = RepeatHotkeyOption.CtrlShiftR;
    public bool IsSuppressed { get; set; }

    public event Action? HotkeyTriggered;
    public event Action? RepeatRegionTriggered;

    public GlobalKeyboardHook(Dispatcher dispatcher)
    {
        _dispatcher = dispatcher;
        _proc = HookCallback;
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
                bool ctrl = NativeMethods.IsKeyDown(NativeMethods.VK_CONTROL);
                bool shift = NativeMethods.IsKeyDown(NativeMethods.VK_SHIFT);
                bool alt = NativeMethods.IsKeyDown(NativeMethods.VK_MENU);
                bool win = NativeMethods.IsKeyDown(NativeMethods.VK_LWIN) || NativeMethods.IsKeyDown(NativeMethods.VK_RWIN);

                if (!win)
                {
                    // Check Repeat Last Region hotkey first (so Shift+PrintScreen doesn't collide with PrintScreen)
                    bool repeatTriggered = RepeatHotkey switch
                    {
                        RepeatHotkeyOption.CtrlShiftR => hookStruct.vkCode == NativeMethods.VK_R && ctrl && shift && !alt,
                        RepeatHotkeyOption.AltR => hookStruct.vkCode == NativeMethods.VK_R && !ctrl && !shift && alt,
                        RepeatHotkeyOption.ShiftPrintScreen => hookStruct.vkCode == NativeMethods.VK_SNAPSHOT && shift && !ctrl && !alt,
                        _ => false
                    };

                    if (repeatTriggered)
                    {
                        long now = Environment.TickCount64;
                        if (now - _lastTriggerTick > 350)
                        {
                            _lastTriggerTick = now;
                            _dispatcher.BeginInvoke(DispatcherPriority.Normal, () => RepeatRegionTriggered?.Invoke());
                        }
                        return (IntPtr)1;
                    }

                    bool captureTriggered = false;
                    if (CaptureOnPrintScreen && hookStruct.vkCode == NativeMethods.VK_SNAPSHOT)
                    {
                        captureTriggered = true;
                    }
                    else if (SecondaryHotkey != SecondaryHotkeyOption.None && hookStruct.vkCode == NativeMethods.VK_S)
                    {
                        captureTriggered = SecondaryHotkey switch
                        {
                            SecondaryHotkeyOption.CtrlShiftS => ctrl && shift && !alt,
                            SecondaryHotkeyOption.AltS => !ctrl && !shift && alt,
                            SecondaryHotkeyOption.CtrlAltS => ctrl && !shift && alt,
                            _ => false
                        };
                    }

                    if (captureTriggered)
                    {
                        long now = Environment.TickCount64;
                        if (now - _lastTriggerTick > 350)
                        {
                            _lastTriggerTick = now;
                            _dispatcher.BeginInvoke(DispatcherPriority.Normal, () => HotkeyTriggered?.Invoke());
                        }
                        return (IntPtr)1;
                    }
                }
            }
        }

        return NativeMethods.CallNextHookEx(_hookId, nCode, wParam, lParam);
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
