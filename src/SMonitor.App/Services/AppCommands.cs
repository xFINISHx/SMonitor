using System.Windows;
using SMonitor.App.UI;

namespace SMonitor.App.Services;

/// <summary>Every user-triggerable action: hotkeys, tray menu, shortcuts and command line all end up here (UI thread).</summary>
public sealed class AppCommands
{
    private readonly AppServices _svc;
    public AppCommands(AppServices svc) => _svc = svc;

    public void Execute(string[] args)
    {
        if (args.Length == 0) { ShowMain(); return; }
        for (int i = 0; i < args.Length; i++)
        {
            string a = args[i].ToLowerInvariant();
            string? next = i + 1 < args.Length ? args[i + 1] : null;
            switch (a)
            {
                case "--switch": SwitchMonitor(next ?? "next"); i++; break;
                case "--move": MoveWindow(next ?? "next"); i++; break;
                case "--mode": SetDisplayMode(next ?? "toggle"); i++; break;
                case "--clipboard": ShowPastePopup(); break;
                case "--history": ShowHistory(); break;
                case "--monitors": ShowMain("monitors"); break;
                case "--typing": ShowMain("typing"); break;
                case "--settings": ShowMain("general"); break;
                case "--convert-word": _svc.Typing.RequestConvertWord(); break;
                case "--convert-line": _svc.Typing.RequestConvertLine(); break;
                case "--check-update": _ = _svc.Updates.CheckAsync(true); ShowMain("updates"); break;
                case "--quit": Quit(); break;
                case "--show": ShowMain(); break;
                case "--background": break;
            }
        }
    }

    public bool SwitchMonitor(string target)
    {
        var m = _svc.Monitors;
        return target.ToLowerInvariant() switch
        {
            "next" => m.SwitchRelative(+1),
            "prev" or "previous" => m.SwitchRelative(-1),
            var n when int.TryParse(n, out var idx) => m.SwitchToIndex(idx),
            _ => false,
        };
    }

    public bool MoveWindow(string target)
    {
        var m = _svc.Monitors;
        return target.ToLowerInvariant() switch
        {
            "next" => m.MoveWindowRelative(+1),
            "prev" or "previous" => m.MoveWindowRelative(-1),
            var n when int.TryParse(n, out var idx) => m.MoveWindowToIndex(idx),
            _ => false,
        };
    }

    public bool SetDisplayMode(string mode)
    {
        var m = _svc.Monitors;
        return mode.ToLowerInvariant() switch
        {
            "1" or "internal" or "primary" => m.SetDisplayMode(Core.Monitors.DisplayTopology.Internal),
            "2" or "external" or "second" => m.SetDisplayMode(Core.Monitors.DisplayTopology.External),
            "extend" => m.SetDisplayMode(Core.Monitors.DisplayTopology.Extend),
            "clone" or "duplicate" => m.SetDisplayMode(Core.Monitors.DisplayTopology.Clone),
            "toggle" => m.ToggleDisplayMode(),
            _ => false,
        };
    }

    public void ShowPastePopup() => _svc.Popup.ShowPopup();

    public void ShowHistory() => ShowMain("clipboard");

    public void ShowMain(string? page = null)
    {
        var w = _svc.MainWindow;
        w.ShowAndActivate(page);
    }

    public void Quit()
    {
        _svc.Updates.ApplyOnExit();
        _svc.HintWindow.Hide();
        _svc.MainWindow.ForceClose();
        _svc.Popup.ForceClose();
        Application.Current.Shutdown();
    }
}
