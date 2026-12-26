using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using System.Windows.Threading;
using SnipTen.Models;

namespace SnipTen.Native;

public sealed class GlobalKeyboardHook : IDisposable
{
    private const int HotkeyIdPrintScreen = 0x5101;
    private const int HotkeyIdCapture = 0x5102;
    private const int HotkeyIdRepeat = 0x5103;
    private const int HotkeyIdRuler = 0x5104;
    private const int HotkeyIdQr = 0x5105;
    private const int HotkeyIdVideo = 0x5106;
    private const int HotkeyIdVideoPause = 0x5107;
    private const int HotkeyIdScrolling = 0x5108;

    private readonly Dispatcher _dispatcher;
    private readonly NativeMethods.LowLevelKeyboardProc _proc;
    private IntPtr _hookId = IntPtr.Zero;
    private HwndSource? _hotkeyMessageWindow;
    private readonly HashSet<int> _registeredHotkeyIds = [];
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

    // 256-bit precomputed bitmask of all configured hotkey VirtualKeys so 98% of keypresses in games & typing
    // exit HookCallback in 2 CPU instructions without calling GetAsyncKeyState 5x on every keystroke!
    private ulong _hkMask0, _hkMask1, _hkMask2, _hkMask3;

    public bool CaptureOnPrintScreen { get; set; } = true;
    public HotkeyBinding? CustomCaptureHotkey { get; set; }
    public HotkeyBinding? CustomRepeatHotkey { get; set; }
    public HotkeyBinding? CustomRulerHotkey { get; set; }
    public HotkeyBinding? CustomQrHotkey { get; set; }
    public HotkeyBinding? CustomVideoHotkey { get; set; }
    public HotkeyBinding? CustomVideoPauseHotkey { get; set; }
    public HotkeyBinding? CustomScrollingHotkey { get; set; }
    public bool IsSuppressed { get; set; }
    /// <summary>
    /// Optional lightweight keystroke label callback active ONLY during video recording when "Show keystrokes" is enabled.
    /// Zero overhead when null.
    /// </summary>
    public Action<string>? KeystrokeMonitor { get; set; }

    public event Action? HotkeyTriggered;
    public event Action? RepeatRegionTriggered;
    public event Action? RulerTriggered;
    public event Action? QrScanTriggered;
    public event Action? VideoRecordTriggered;
    public event Action? VideoPauseResumeTriggered;
    public event Action? ScrollingCaptureTriggered;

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
        CustomVideoHotkey = settings.CustomVideoHotkey?.Clone();
        CustomVideoPauseHotkey = settings.CustomVideoPauseHotkey?.Clone();
        CustomScrollingHotkey = settings.CustomScrollingHotkey?.Clone();
        RebuildHotkeyBitmask();
        SyncKernelHotkeys();
    }

    private void RebuildHotkeyBitmask()
    {
        ulong m0 = 0, m1 = 0, m2 = 0, m3 = 0;
        void AddVk(int vk)
        {
            if (vk <= 0 || vk > 255) return;
            switch (vk >> 6)
            {
                case 0: m0 |= 1UL << (vk & 63); break;
                case 1: m1 |= 1UL << (vk & 63); break;
                case 2: m2 |= 1UL << (vk & 63); break;
                case 3: m3 |= 1UL << (vk & 63); break;
            }
        }

        if (CaptureOnPrintScreen) AddVk(NativeMethods.VK_SNAPSHOT);
        if (CustomCaptureHotkey?.IsEnabled == true) AddVk(CustomCaptureHotkey.VirtualKey);
        if (CustomRepeatHotkey?.IsEnabled == true) AddVk(CustomRepeatHotkey.VirtualKey);
        if (CustomRulerHotkey?.IsEnabled == true) AddVk(CustomRulerHotkey.VirtualKey);
        if (CustomQrHotkey?.IsEnabled == true) AddVk(CustomQrHotkey.VirtualKey);
        if (CustomVideoHotkey?.IsEnabled == true) AddVk(CustomVideoHotkey.VirtualKey);
        if (CustomVideoPauseHotkey?.IsEnabled == true) AddVk(CustomVideoPauseHotkey.VirtualKey);
        if (CustomScrollingHotkey?.IsEnabled == true) AddVk(CustomScrollingHotkey.VirtualKey);

        _hkMask0 = m0; _hkMask1 = m1; _hkMask2 = m2; _hkMask3 = m3;
    }

    private bool IsKeyInFastMask(uint vk)
    {
        if (vk > 255) return false;
        ulong bit = 1UL << ((int)vk & 63);
        return ((int)vk >> 6) switch
        {
            0 => (_hkMask0 & bit) != 0,
            1 => (_hkMask1 & bit) != 0,
            2 => (_hkMask2 & bit) != 0,
            _ => (_hkMask3 & bit) != 0
        };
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
        UnregisterAllKernelHotkeys();
    }

    public void CancelRecording()
    {
        bool wasRecording = _isRecording;
        _isRecording = false;
        _onRecorded = null;
        _onRecordingModifiersChanged = null;
        _onRecordingCancelled = null;
        _recCtrl = _recShift = _recAlt = _recWin = false;
        if (wasRecording && !_disposed)
            SyncKernelHotkeys();
    }

    public void Install()
    {
        if (_hookId == IntPtr.Zero)
        {
            using var curProcess = Process.GetCurrentProcess();
            using var curModule = curProcess.MainModule;
            var moduleHandle = NativeMethods.GetModuleHandle(curModule?.ModuleName);
            _hookId = NativeMethods.SetWindowsHookEx(NativeMethods.WH_KEYBOARD_LL, _proc, moduleHandle, 0);
        }

        EnsureMessageWindow();
        SyncKernelHotkeys();
    }

    /// <summary>
    /// Creates a hidden message-only HWND to receive kernel-level WM_HOTKEY events.
    /// Unlike WH_KEYBOARD_LL, RegisterHotKey works even when an elevated (Admin) or fullscreen DirectX game has focus,
    /// and grants SnipTen foreground activation permission so the capture overlay can appear on top of fullscreen games.
    /// </summary>
    private void EnsureMessageWindow()
    {
        if (_hotkeyMessageWindow != null || _disposed) return;

        void CreateWindow()
        {
            if (_hotkeyMessageWindow != null || _disposed) return;
            var p = new HwndSourceParameters("SnipTenHotkeySink")
            {
                ParentWindow = NativeMethods.HWND_MESSAGE,
                Width = 0,
                Height = 0,
                WindowStyle = 0
            };
            _hotkeyMessageWindow = new HwndSource(p);
            _hotkeyMessageWindow.AddHook(HotkeyWndProc);
        }

        if (_dispatcher.CheckAccess()) CreateWindow();
        else _dispatcher.Invoke(CreateWindow);
    }

    private void SyncKernelHotkeys()
    {
        if (_disposed || _isRecording || _hotkeyMessageWindow == null) return;

        void Sync()
        {
            if (_disposed || _isRecording || _hotkeyMessageWindow == null) return;
            UnregisterAllKernelHotkeysCore();
            IntPtr hwnd = _hotkeyMessageWindow.Handle;
            if (hwnd == IntPtr.Zero) return;

            if (CaptureOnPrintScreen)
                TryRegisterKernelHotkey(hwnd, HotkeyIdPrintScreen, NativeMethods.MOD_NOREPEAT, NativeMethods.VK_SNAPSHOT);

            RegisterBindingIfValid(hwnd, HotkeyIdCapture, CustomCaptureHotkey);
            RegisterBindingIfValid(hwnd, HotkeyIdRepeat, CustomRepeatHotkey);
            RegisterBindingIfValid(hwnd, HotkeyIdRuler, CustomRulerHotkey);
            RegisterBindingIfValid(hwnd, HotkeyIdQr, CustomQrHotkey);
            RegisterBindingIfValid(hwnd, HotkeyIdVideo, CustomVideoHotkey);
            RegisterBindingIfValid(hwnd, HotkeyIdVideoPause, CustomVideoPauseHotkey);
            RegisterBindingIfValid(hwnd, HotkeyIdScrolling, CustomScrollingHotkey);
        }

        if (_dispatcher.CheckAccess()) Sync();
        else _dispatcher.BeginInvoke(Sync);
    }

    private void RegisterBindingIfValid(IntPtr hwnd, int id, HotkeyBinding? binding)
    {
        if (binding is null || !binding.IsEnabled) return;
        // Skip duplicate registration if binding is plain PrintScreen already covered above
        if (CaptureOnPrintScreen && binding.VirtualKey == NativeMethods.VK_SNAPSHOT &&
            !binding.Ctrl && !binding.Shift && !binding.Alt && !binding.Win)
            return;

        uint mods = NativeMethods.MOD_NOREPEAT;
        if (binding.Ctrl) mods |= NativeMethods.MOD_CONTROL;
        if (binding.Shift) mods |= NativeMethods.MOD_SHIFT;
        if (binding.Alt) mods |= NativeMethods.MOD_ALT;
        if (binding.Win) mods |= NativeMethods.MOD_WIN;

        TryRegisterKernelHotkey(hwnd, id, mods, (uint)binding.VirtualKey);
    }

    private void TryRegisterKernelHotkey(IntPtr hwnd, int id, uint modifiers, uint vk)
    {
        // Best-effort: if another system app (e.g. Explorer for Win+Shift+S) already owns a combo,
        // WH_KEYBOARD_LL still intercepts it cleanly for normal windows.
        if (NativeMethods.RegisterHotKey(hwnd, id, modifiers, vk))
        {
            _registeredHotkeyIds.Add(id);
        }
    }

    private void UnregisterAllKernelHotkeys()
    {
        if (_hotkeyMessageWindow == null) return;
        if (_dispatcher.CheckAccess()) UnregisterAllKernelHotkeysCore();
        else _dispatcher.Invoke(UnregisterAllKernelHotkeysCore);
    }

    private void UnregisterAllKernelHotkeysCore()
    {
        if (_hotkeyMessageWindow == null) return;
        IntPtr hwnd = _hotkeyMessageWindow.Handle;
        foreach (int id in _registeredHotkeyIds)
        {
            try { NativeMethods.UnregisterHotKey(hwnd, id); } catch { }
        }
        _registeredHotkeyIds.Clear();
    }

    private IntPtr HotkeyWndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == NativeMethods.WM_HOTKEY && !IsSuppressed && !_isRecording)
        {
            int id = wParam.ToInt32();
            Action? action = id switch
            {
                HotkeyIdPrintScreen or HotkeyIdCapture => () => HotkeyTriggered?.Invoke(),
                HotkeyIdRepeat => () => RepeatRegionTriggered?.Invoke(),
                HotkeyIdRuler => () => RulerTriggered?.Invoke(),
                HotkeyIdQr => () => QrScanTriggered?.Invoke(),
                HotkeyIdVideo => () => VideoRecordTriggered?.Invoke(),
                HotkeyIdVideoPause => () => VideoPauseResumeTriggered?.Invoke(),
                HotkeyIdScrolling => () => ScrollingCaptureTriggered?.Invoke(),
                _ => null
            };

            if (action != null)
            {
                long now = Environment.TickCount64;
                if (now - _lastTriggerTick > 350)
                {
                    _lastTriggerTick = now;
                    _dispatcher.BeginInvoke(DispatcherPriority.Send, action);
                }
                handled = true;
            }
        }
        return IntPtr.Zero;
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
                // Zero-allocation direct read of KBDLLHOOKSTRUCT.vkCode (first 4 bytes at lParam)
                uint vk = (uint)Marshal.ReadInt32(lParam);

                // Ultra-fast pass-through for normal typing & gaming keys when not recording hotkeys/keystrokes:
                // skips ALL 5 GetAsyncKeyState P/Invokes and 8 HotkeyBinding checks in 2 CPU instructions!
                if (!_isRecording)
                {
                    if (IsSuppressed)
                        return NativeMethods.CallNextHookEx(_hookId, nCode, wParam, lParam);
                    if (KeystrokeMonitor == null && !IsKeyInFastMask(vk))
                        return NativeMethods.CallNextHookEx(_hookId, nCode, wParam, lParam);
                }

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

                    var ksMonitor = KeystrokeMonitor;
                    if (ksMonitor != null && isDown && !HotkeyBinding.IsModifierVirtualKey(vk))
                    {
                        // Invoke directly (VideoRecordingService.RecordKeystroke is thread-safe & lock-free/O(1))
                        // without waking the WPF UI Dispatcher on every keypress during gameplay!
                        string label = new HotkeyBinding
                        {
                            VirtualKey = (int)vk,
                            Ctrl = ctrl,
                            Shift = shift,
                            Alt = alt,
                            Win = win
                        }.FormatDisplay("");
                        if (!string.IsNullOrWhiteSpace(label))
                            ksMonitor(label);
                    }

                    if (CustomRepeatHotkey?.Matches(vk, ctrl, shift, alt, win) == true)
                        return TriggerAction(() => RepeatRegionTriggered?.Invoke());

                    if (CustomRulerHotkey?.Matches(vk, ctrl, shift, alt, win) == true)
                        return TriggerAction(() => RulerTriggered?.Invoke());

                    if (CustomQrHotkey?.Matches(vk, ctrl, shift, alt, win) == true)
                        return TriggerAction(() => QrScanTriggered?.Invoke());

                    if (CustomVideoHotkey?.Matches(vk, ctrl, shift, alt, win) == true)
                        return TriggerAction(() => VideoRecordTriggered?.Invoke());

                    if (CustomVideoPauseHotkey?.Matches(vk, ctrl, shift, alt, win) == true)
                        return TriggerAction(() => VideoPauseResumeTriggered?.Invoke());

                    if (CustomScrollingHotkey?.Matches(vk, ctrl, shift, alt, win) == true)
                        return TriggerAction(() => ScrollingCaptureTriggered?.Invoke());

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
            _dispatcher.BeginInvoke(DispatcherPriority.Send, action);
        }
        return (IntPtr)1;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _isRecording = false;
        _onRecorded = null;
        _onRecordingModifiersChanged = null;
        _onRecordingCancelled = null;

        if (_hookId != IntPtr.Zero)
        {
            NativeMethods.UnhookWindowsHookEx(_hookId);
            _hookId = IntPtr.Zero;
        }

        if (_hotkeyMessageWindow != null)
        {
            try
            {
                UnregisterAllKernelHotkeys();
                _hotkeyMessageWindow.RemoveHook(HotkeyWndProc);
                _hotkeyMessageWindow.Dispose();
            }
            catch { }
            _hotkeyMessageWindow = null;
        }
    }
}
