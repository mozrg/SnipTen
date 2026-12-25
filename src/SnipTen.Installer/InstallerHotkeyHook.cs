using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Threading;

namespace SnipTen.Installer;

internal sealed class InstallerHotkeyHook : IDisposable
{
    private const int WH_KEYBOARD_LL = 13;
    private const int WM_KEYDOWN = 0x0100;
    private const int WM_KEYUP = 0x0101;
    private const int WM_SYSKEYDOWN = 0x0104;
    private const int WM_SYSKEYUP = 0x0105;

    private delegate IntPtr LowLevelKeyboardProc(int nCode, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    private struct KBDLLHOOKSTRUCT
    {
        public uint vkCode;
        public uint scanCode;
        public uint flags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    [DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    private static extern IntPtr SetWindowsHookEx(int idHook, LowLevelKeyboardProc lpfn, IntPtr hMod, uint dwThreadId);

    [DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    private static extern bool UnhookWindowsHookEx(IntPtr hhk);

    [DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr GetModuleHandle(string? lpModuleName);

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int vKey);

    private readonly Dispatcher _dispatcher;
    private readonly LowLevelKeyboardProc _proc;
    private IntPtr _hookId;
    private Action<PreConfigHotkey>? _onRecorded;
    private Action? _onCancelled;
    private bool _ctrl, _shift, _alt, _win;

    public InstallerHotkeyHook(Dispatcher dispatcher)
    {
        _dispatcher = dispatcher;
        _proc = Callback;
    }

    public void Start(Action<PreConfigHotkey> onRecorded, Action onCancelled)
    {
        Stop();
        _ctrl = _shift = _alt = _win = false;
        _onRecorded = onRecorded;
        _onCancelled = onCancelled;
        using var proc = Process.GetCurrentProcess();
        using var mod = proc.MainModule;
        _hookId = SetWindowsHookEx(WH_KEYBOARD_LL, _proc, GetModuleHandle(mod?.ModuleName), 0);
    }

    public void Stop()
    {
        _onRecorded = null;
        _onCancelled = null;
        if (_hookId != IntPtr.Zero)
        {
            UnhookWindowsHookEx(_hookId);
            _hookId = IntPtr.Zero;
        }
    }

    private static bool IsDown(int vk) => (GetAsyncKeyState(vk) & 0x8000) != 0;

    private IntPtr Callback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0 && _onRecorded != null)
        {
            int msg = wParam.ToInt32();
            bool down = msg == WM_KEYDOWN || msg == WM_SYSKEYDOWN;
            bool up = msg == WM_KEYUP || msg == WM_SYSKEYUP;
            if (down || up)
            {
                var st = Marshal.PtrToStructure<KBDLLHOOKSTRUCT>(lParam);
                uint vk = st.vkCode;

                if (vk is 0x10 or 0xA0 or 0xA1 or 0x11 or 0xA2 or 0xA3 or 0x12 or 0xA4 or 0xA5 or 0x5B or 0x5C)
                {
                    if (vk is 0x11 or 0xA2 or 0xA3) _ctrl = down;
                    else if (vk is 0x10 or 0xA0 or 0xA1) _shift = down;
                    else if (vk is 0x12 or 0xA4 or 0xA5) _alt = down;
                    else if (vk is 0x5B or 0x5C) _win = down;
                    if (vk is 0x5B or 0x5C) return (IntPtr)1;
                    return CallNextHookEx(_hookId, nCode, wParam, lParam);
                }

                if (down || (up && vk == 0x2C))
                {
                    bool c = _ctrl || IsDown(0x11);
                    bool s = _shift || IsDown(0x10);
                    bool a = _alt || IsDown(0x12);
                    bool w = _win || IsDown(0x5B) || IsDown(0x5C);

                    if (vk == 0x1B && !c && !s && !a && !w)
                    {
                        var cancel = _onCancelled;
                        Stop();
                        _dispatcher.BeginInvoke((Action)(() => cancel?.Invoke()));
                        return (IntPtr)1;
                    }

                    var hk = new PreConfigHotkey { VirtualKey = (int)vk, Ctrl = c, Shift = s, Alt = a, Win = w };
                    var rec = _onRecorded;
                    Stop();
                    _dispatcher.BeginInvoke((Action)(() => rec?.Invoke(hk)));
                    return (IntPtr)1;
                }
            }
        }
        return CallNextHookEx(_hookId, nCode, wParam, lParam);
    }

    public void Dispose() => Stop();
}
