using SMonitor.Core.Native;

namespace SMonitor.Core.Input;

/// <summary>Injects keyboard input. Everything sent here is tagged so our own hooks can ignore it.</summary>
public static class InputSender
{
    public static readonly UIntPtr Tag = new(0x534D4F4E); // "SMON"

    private static INPUT Key(ushort vk, ushort scan, uint flags) => new()
    {
        type = Win32.INPUT_KEYBOARD,
        U = new InputUnion { ki = new KEYBDINPUT { wVk = vk, wScan = scan, dwFlags = flags, dwExtraInfo = Tag } },
    };

    private static void Send(List<INPUT> list)
    {
        if (list.Count == 0) return;
        var arr = list.ToArray();
        Win32.SendInput((uint)arr.Length, arr, INPUT.Size);
    }

    private static void AddBackspaces(List<INPUT> l, int n)
    {
        for (int i = 0; i < n; i++)
        {
            l.Add(Key((ushort)Win32.VK_BACK, 0, 0));
            l.Add(Key((ushort)Win32.VK_BACK, 0, Win32.KEYEVENTF_KEYUP));
        }
    }

    private static void AddText(List<INPUT> l, string text)
    {
        foreach (char c in text)
        {
            if (c == '\n' || c == '\r') { l.Add(Key((ushort)Win32.VK_RETURN, 0, 0)); l.Add(Key((ushort)Win32.VK_RETURN, 0, Win32.KEYEVENTF_KEYUP)); continue; }
            l.Add(Key(0, c, Win32.KEYEVENTF_UNICODE));
            l.Add(Key(0, c, Win32.KEYEVENTF_UNICODE | Win32.KEYEVENTF_KEYUP));
        }
    }

    /// <summary>Atomically deletes <paramref name="backspaces"/> characters and types <paramref name="text"/>.</summary>
    public static void Replace(int backspaces, string text)
    {
        var l = new List<INPUT>(backspaces * 2 + text.Length * 2);
        AddBackspaces(l, backspaces);
        AddText(l, text);
        Send(l);
    }

    public static bool IsDown(int vk) => (Win32.GetAsyncKeyState(vk) & 0x8000) != 0;

    public static bool AnyModifierDown(bool includeShift = false) =>
        IsDown(Win32.VK_CONTROL) || IsDown(Win32.VK_MENU) || IsDown(Win32.VK_LWIN) || IsDown(Win32.VK_RWIN) ||
        (includeShift && IsDown(Win32.VK_SHIFT));

    private static INPUT ScanKey(ushort vk, bool up)
    {
        ushort scan = (ushort)Win32.MapVirtualKeyEx(vk, 0 /*MAPVK_VK_TO_VSC*/, IntPtr.Zero);
        uint flags = up ? Win32.KEYEVENTF_KEYUP : 0u;
        return Key(vk, scan, flags);
    }

    private static void ReleaseOtherModifiers(List<INPUT> l)
    {
        foreach (int vk in new[] { Win32.VK_LMENU, Win32.VK_RMENU, Win32.VK_LSHIFT, Win32.VK_RSHIFT, Win32.VK_LWIN, Win32.VK_RWIN })
            if (IsDown(vk)) l.Add(ScanKey((ushort)vk, true));
    }

    /// <summary>Sends Ctrl+V with proper scan codes; releases stray Alt/Shift/Win modifiers if held.</summary>
    public static void PasteChord()
    {
        var l = new List<INPUT>();
        ReleaseOtherModifiers(l);
        bool ctrl = IsDown(Win32.VK_CONTROL);
        if (!ctrl) l.Add(ScanKey((ushort)Win32.VK_LCONTROL, false));
        l.Add(ScanKey((ushort)Win32.VK_V, false));
        l.Add(ScanKey((ushort)Win32.VK_V, true));
        if (!ctrl) l.Add(ScanKey((ushort)Win32.VK_LCONTROL, true));
        Send(l);
    }

    public static void CopyChord()
    {
        var l = new List<INPUT>();
        ReleaseOtherModifiers(l);
        bool ctrl = IsDown(Win32.VK_CONTROL);
        if (!ctrl) l.Add(ScanKey((ushort)Win32.VK_LCONTROL, false));
        l.Add(ScanKey((ushort)Win32.VK_C, false));
        l.Add(ScanKey((ushort)Win32.VK_C, true));
        if (!ctrl) l.Add(ScanKey((ushort)Win32.VK_LCONTROL, true));
        Send(l);
    }

    /// <summary>Asks the window that currently has focus to switch to the given keyboard layout.</summary>
    public static void SwitchLayout(IntPtr hkl)
    {
        var fg = Win32.GetForegroundWindow();
        if (fg == IntPtr.Zero) return;
        uint tid = Win32.GetWindowThreadProcessId(fg, out _);
        var gti = new GUITHREADINFO { cbSize = System.Runtime.InteropServices.Marshal.SizeOf<GUITHREADINFO>() };
        IntPtr target = fg;
        if (Win32.GetGUIThreadInfo(tid, ref gti) && gti.hwndFocus != IntPtr.Zero) target = gti.hwndFocus;
        Win32.PostMessage(fg, Win32.WM_INPUTLANGCHANGEREQUEST, IntPtr.Zero, hkl);
        if (target != fg) Win32.PostMessage(target, Win32.WM_INPUTLANGCHANGEREQUEST, IntPtr.Zero, hkl);
    }
}
