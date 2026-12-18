using System.Runtime.InteropServices;
using SMonitor.Core.Native;

namespace SMonitor.Core.Input;

public readonly record struct KeyEvent(uint Vk, uint Scan, bool Down, bool Injected, bool Extended, bool OwnInjected, IntPtr Hkl);

/// <summary>
/// Low level keyboard + mouse hook living on its own thread with its own message loop, so slow UI work
/// can never make system-wide typing laggy. Callbacks must be fast.
/// </summary>
public sealed class InputHook : IDisposable
{
    private Thread? _thread;
    private uint _threadId;
    private IntPtr _kbHook, _mouseHook;
    private Win32.HookProc? _kbProc, _mouseProc;
    private readonly ManualResetEventSlim _ready = new(false);

    /// <summary>Return true to swallow the key.</summary>
    public Func<KeyEvent, bool>? KeyFilter;
    public Action<int, POINT>? MouseButton;

    public bool IsRunning => _kbHook != IntPtr.Zero;

    public void Start()
    {
        if (_thread != null) return;
        _thread = new Thread(Run) { IsBackground = true, Name = "SMonitor.InputHook" };
        _thread.SetApartmentState(ApartmentState.STA);
        _thread.Start();
        _ready.Wait(3000);
    }

    private void Run()
    {
        _threadId = Win32.GetCurrentThreadId();
        _kbProc = KeyboardProc;
        _mouseProc = MouseProc;
        var mod = Win32.GetModuleHandle(null);
        _kbHook = Win32.SetWindowsHookEx(Win32.WH_KEYBOARD_LL, _kbProc, mod, 0);
        _mouseHook = Win32.SetWindowsHookEx(Win32.WH_MOUSE_LL, _mouseProc, mod, 0);
        _ready.Set();
        while (Win32.GetMessage(out var msg, IntPtr.Zero, 0, 0) > 0)
        {
            Win32.TranslateMessage(ref msg);
            Win32.DispatchMessage(ref msg);
        }
        if (_kbHook != IntPtr.Zero) Win32.UnhookWindowsHookEx(_kbHook);
        if (_mouseHook != IntPtr.Zero) Win32.UnhookWindowsHookEx(_mouseHook);
        _kbHook = _mouseHook = IntPtr.Zero;
    }

    private IntPtr KeyboardProc(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0)
        {
            try
            {
                var k = Marshal.PtrToStructure<KBDLLHOOKSTRUCT>(lParam);
                int msg = (int)wParam;
                bool down = msg == Win32.WM_KEYDOWN || msg == Win32.WM_SYSKEYDOWN;
                bool injected = (k.flags & Win32.LLKHF_INJECTED) != 0;
                bool own = injected && k.dwExtraInfo == InputSender.Tag;
                var ev = new KeyEvent(k.vkCode, k.scanCode, down, injected, (k.flags & Win32.LLKHF_EXTENDED) != 0, own,
                                      down ? Win32.GetForegroundKeyboardLayout() : IntPtr.Zero);
                var f = KeyFilter;
                if (f != null && f(ev)) return (IntPtr)1;
            }
            catch { /* never break the user's keyboard */ }
        }
        return Win32.CallNextHookEx(_kbHook, nCode, wParam, lParam);
    }

    private IntPtr MouseProc(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0)
        {
            try
            {
                int msg = (int)wParam;
                if (msg is Win32.WM_LBUTTONDOWN or Win32.WM_RBUTTONDOWN or Win32.WM_MBUTTONDOWN or Win32.WM_XBUTTONDOWN)
                {
                    var m = Marshal.PtrToStructure<MSLLHOOKSTRUCT>(lParam);
                    MouseButton?.Invoke(msg, m.pt);
                }
            }
            catch { }
        }
        return Win32.CallNextHookEx(_mouseHook, nCode, wParam, lParam);
    }

    public void Dispose()
    {
        if (_thread == null) return;
        Win32.PostThreadMessage(_threadId, Win32.WM_QUIT, UIntPtr.Zero, IntPtr.Zero);
        _thread.Join(1500);
        _thread = null;
    }
}
