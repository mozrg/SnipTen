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

    // Low-level universal hotkey recorder state (captures ALL keys & ALL modifier combos including PrintScreen, Win+*, Alt+*, Backspace, Delete, F1-F24, Media, OEM)
    private bool _isRecording;
    private Action<HotkeyBinding>? _onRecorded;
    private Action<bool, bool, bool, bool>? _onRecordingModifiersChanged;
    private Action? _onRecordingCancelled;
    private bool _recCtrl;
    private bool _recShift;
    private bool _recAlt;
    private bool _recWin;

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

    public void BeginRecording(
        Action<HotkeyBinding> onRecorded,
        Action<bool, bool, bool, bool> onModifiersChanged,
        Action onCancelled)
    {
        _recCtrl = _recShift = _recAlt = _recWin = false;
        _onRecorded = onRecorded;
        _onRecordingModifiersChanged = onModifiersChanged;
        _onRecordingCancelled = onCancelled;
        _isRecording = true;
    }

    public void CancelRecording()
    {
        _isRecording = false;
        _onRecorded = null;
        _onRecordingModifiersChanged = null;
        _onRecordingCancelled = null;
        _recCtrl = _recShift = _recAlt = _recWin = false;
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
        if (nCode >= 0)
        {
            int msg = wParam.ToInt32();
            bool isDown = msg == NativeMethods.WM_KEYDOWN || msg == NativeMethods.WM_SYSKEYDOWN;
            bool isUp = msg == NativeMethods.WM_KEYUP || msg == NativeMethods.WM_SYSKEYUP;

            if (isDown || isUp)
            {
                var hookStruct = Marshal.PtrToStructure<NativeMethods.KBDLLHOOKSTRUCT>(lParam);
                uint vk = hookStruct.vkCode;

                // 1. UNIVERSAL LOW-LEVEL HOTKEY RECORDER MODE
                if (_isRecording)
                {
                    if (HotkeyBinding.IsModifierVirtualKey(vk))
                    {
                        UpdateRecModifier(vk, isDown);
                        bool c = _recCtrl, s = _recShift, a = _recAlt, w = _recWin;
                        var cbMod = _onRecordingModifiersChanged;
                        _dispatcher.BeginInvoke(DispatcherPriority.Send, () => cbMod?.Invoke(c, a, s, w));
                        // Swallow Win key while recording so Start Menu doesn't pop open when recording Win+*!
                        if (vk is NativeMethods.VK_LWIN or NativeMethods.VK_RWIN)
                            return (IntPtr)1;
                        return NativeMethods.CallNextHookEx(_hookId, nCode, wParam, lParam);
                    }

                    // Capture non-modifier key on KEYDOWN (and also on KEYUP for PrintScreen in case Windows suppresses PrtSc keydown)
                    if (isDown || (isUp && vk == NativeMethods.VK_SNAPSHOT))
                    {
                        bool ctrl = _recCtrl || NativeMethods.IsKeyDown(NativeMethods.VK_CONTROL);
                        bool shift = _recShift || NativeMethods.IsKeyDown(NativeMethods.VK_SHIFT);
                        bool alt = _recAlt || NativeMethods.IsKeyDown(NativeMethods.VK_MENU);
                        bool win = _recWin || NativeMethods.IsKeyDown(NativeMethods.VK_LWIN) || NativeMethods.IsKeyDown(NativeMethods.VK_RWIN);

                        // Unmodified Escape cancels recording cleanly; modified Escape (Ctrl+Esc, Shift+Esc, Alt+Esc, Win+Esc) CAN be bound!
                        if (vk == NativeMethods.VK_ESCAPE && !ctrl && !shift && !alt && !win)
                        {
                            var cbCancel = _onRecordingCancelled;
                            CancelRecording();
                            _dispatcher.BeginInvoke(DispatcherPriority.Send, () => cbCancel?.Invoke());
                            return (IntPtr)1;
                        }

                        var captured = new HotkeyBinding
                        {
                            VirtualKey = (int)vk,
                            Ctrl = ctrl,
                            Shift = shift,
                            Alt = alt,
                            Win = win
                        };
                        var cbRec = _onRecorded;
                        CancelRecording();
                        _dispatcher.BeginInvoke(DispatcherPriority.Send, () => cbRec?.Invoke(captured));
                        return (IntPtr)1;
                    }

                    return NativeMethods.CallNextHookEx(_hookId, nCode, wParam, lParam);
                }

                // 2. NORMAL GLOBAL HOTKEY DISPATCH
                if (!IsSuppressed && (isDown || (isUp && vk == NativeMethods.VK_SNAPSHOT)))
                {
                    bool ctrl = NativeMethods.IsKeyDown(NativeMethods.VK_CONTROL);
                    bool shift = NativeMethods.IsKeyDown(NativeMethods.VK_SHIFT);
                    bool alt = NativeMethods.IsKeyDown(NativeMethods.VK_MENU);
                    bool win = NativeMethods.IsKeyDown(NativeMethods.VK_LWIN) || NativeMethods.IsKeyDown(NativeMethods.VK_RWIN);

                    if (CustomRepeatHotkey?.Matches(vk, ctrl, shift, alt, win) == true)
                        return TriggerAction(() => RepeatRegionTriggered?.Invoke());

                    if (CustomRulerHotkey?.Matches(vk, ctrl, shift, alt, win) == true)
                        return TriggerAction(() => RulerTriggered?.Invoke());

                    if (CustomQrHotkey?.Matches(vk, ctrl, shift, alt, win) == true)
                        return TriggerAction(() => QrScanTriggered?.Invoke());

                    if (CustomCaptureHotkey?.Matches(vk, ctrl, shift, alt, win) == true)
                        return TriggerAction(() => HotkeyTriggered?.Invoke());

                    if (CaptureOnPrintScreen && vk == NativeMethods.VK_SNAPSHOT && !ctrl && !shift && !alt && !win)
                        return TriggerAction(() => HotkeyTriggered?.Invoke());
                }
            }
        }

        return NativeMethods.CallNextHookEx(_hookId, nCode, wParam, lParam);
    }

    private void UpdateRecModifier(uint vk, bool down)
    {
        switch (vk)
        {
            case NativeMethods.VK_CONTROL or NativeMethods.VK_LCONTROL or NativeMethods.VK_RCONTROL:
                _recCtrl = down;
                break;
            case NativeMethods.VK_SHIFT or NativeMethods.VK_LSHIFT or NativeMethods.VK_RSHIFT:
                _recShift = down;
                break;
            case NativeMethods.VK_MENU or NativeMethods.VK_LMENU or NativeMethods.VK_RMENU:
                _recAlt = down;
                break;
            case NativeMethods.VK_LWIN or NativeMethods.VK_RWIN:
                _recWin = down;
                break;
        }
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
        CancelRecording();
        if (_hookId != IntPtr.Zero)
        {
            NativeMethods.UnhookWindowsHookEx(_hookId);
            _hookId = IntPtr.Zero;
        }
    }
}
