using System.Windows.Interop;
using SMonitor.Core.Native;

namespace SMonitor.App.Services;

/// <summary>Invisible message-only window: receives WM_HOTKEY and WM_CLIPBOARDUPDATE.</summary>
public sealed class MessageWindow : IDisposable
{
    private readonly HwndSource _source;
    public IntPtr Handle => _source.Handle;
    public event Action<int>? HotkeyPressed;
    public event Action? ClipboardUpdated;

    public MessageWindow()
    {
        var p = new HwndSourceParameters("SMonitor.MessageWindow")
        {
            ParentWindow = Win32.HWND_MESSAGE,
            WindowStyle = 0,
            Width = 0,
            Height = 0,
        };
        _source = new HwndSource(p);
        _source.AddHook(WndProc);
        Win32.AddClipboardFormatListener(Handle);
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        switch (msg)
        {
            case Win32.WM_HOTKEY:
                HotkeyPressed?.Invoke(wParam.ToInt32());
                handled = true;
                break;
            case Win32.WM_CLIPBOARDUPDATE:
                ClipboardUpdated?.Invoke();
                handled = true;
                break;
        }
        return IntPtr.Zero;
    }

    public void Dispose()
    {
        Win32.RemoveClipboardFormatListener(Handle);
        _source.RemoveHook(WndProc);
        _source.Dispose();
    }
}
