using SMonitor.Core.Input;
using SMonitor.Core.Native;
using SMonitor.Core.Settings;

namespace SMonitor.App.Services;

/// <summary>Registers all global hotkeys (RegisterHotKey) from the settings and dispatches them to actions.</summary>
public sealed class HotkeyManager : IDisposable
{
    private readonly MessageWindow _window;
    private readonly Dictionary<int, (string name, Action action)> _registered = new();
    private int _nextId = 100;

    public List<string> Failures { get; } = new();

    public HotkeyManager(MessageWindow window)
    {
        _window = window;
        _window.HotkeyPressed += id =>
        {
            if (_registered.TryGetValue(id, out var h))
            {
                try { h.action(); } catch { /* an action must never kill the message loop */ }
            }
        };
    }

    public void Clear()
    {
        foreach (var id in _registered.Keys) Win32.UnregisterHotKey(_window.Handle, id);
        _registered.Clear();
        Failures.Clear();
    }

    private void Register(string name, string hotkeyText, Action action)
    {
        if (!Hotkey.TryParse(hotkeyText, out var hk)) return;
        // Plain keys without any modifier would break normal typing – refuse them here (the typing module handles those itself).
        if (hk.Modifiers == 0) return;
        int id = _nextId++;
        if (Win32.RegisterHotKey(_window.Handle, id, hk.Modifiers | Win32.MOD_NOREPEAT, hk.VirtualKey))
            _registered[id] = (name, action);
        else
            Failures.Add($"{name} ({hk})");
    }

    public void Apply(AppSettings s, AppCommands cmd)
    {
        Clear();
        if (s.Monitors.Enabled)
        {
            Register(Loc.T("Следующий монитор", "Next monitor"), s.Monitors.NextHotkey, () => cmd.SwitchMonitor("next"));
            Register(Loc.T("Предыдущий монитор", "Previous monitor"), s.Monitors.PrevHotkey, () => cmd.SwitchMonitor("prev"));
            Register(Loc.T("Окно на следующий монитор", "Move window next"), s.Monitors.MoveWindowNextHotkey, () => cmd.MoveWindow("next"));
            Register(Loc.T("Окно на предыдущий монитор", "Move window prev"), s.Monitors.MoveWindowPrevHotkey, () => cmd.MoveWindow("prev"));
            Register(Loc.T("Переключить 1 ↔ 2 экран", "Toggle 1 ↔ 2 screen"), s.Monitors.ModeToggleHotkey, () => cmd.SetDisplayMode("toggle"));
            Register(Loc.T("Только 1-й экран", "1st screen only"), s.Monitors.ModeInternalHotkey, () => cmd.SetDisplayMode("internal"));
            Register(Loc.T("Только 2-й экран", "2nd screen only"), s.Monitors.ModeExternalHotkey, () => cmd.SetDisplayMode("external"));
            Register(Loc.T("Расширить экраны", "Extend displays"), s.Monitors.ModeExtendHotkey, () => cmd.SetDisplayMode("extend"));
            Register(Loc.T("Дублировать экраны", "Duplicate displays"), s.Monitors.ModeCloneHotkey, () => cmd.SetDisplayMode("clone"));

            uint mod = Hotkey.ParseModifiers(s.Monitors.JumpModifier);
            if (mod != 0)
                for (int n = 1; n <= 9; n++)
                {
                    int idx = n;
                    Register(Loc.T($"Монитор {n}", $"Monitor {n}"), Hotkey.Format(mod, (uint)('0' + n)), () => cmd.SwitchMonitor(idx.ToString()));
                    if ((mod & Win32.MOD_SHIFT) == 0)
                        Register(Loc.T($"Окно на монитор {n}", $"Move window to {n}"), Hotkey.Format(mod | Win32.MOD_SHIFT, (uint)('0' + n)), () => cmd.MoveWindow(idx.ToString()));
                }
        }
        if (s.Clipboard.Enabled)
        {
            Register(Loc.T("Выбор вставки", "Paste picker"), s.Clipboard.PopupHotkey, cmd.ShowPastePopup);
            Register(Loc.T("История буфера", "Clipboard history"), s.Clipboard.HistoryHotkey, cmd.ShowHistory);
        }
    }

    public void Dispose() => Clear();
}
