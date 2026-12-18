using System.Windows.Controls;
using System.Windows.Media.Imaging;
using Hardcodet.Wpf.TaskbarNotification;
using SMonitor.App.Services;
using SMonitor.Core.Monitors;

namespace SMonitor.App.UI;

/// <summary>System tray icon, quick toggles, display mode switcher and notifications.</summary>
public sealed class TrayController : IDisposable
{
    private readonly AppServices _svc;
    private readonly TaskbarIcon _icon;
    private MenuItem _modeInternal = null!, _modeExternal = null!, _modeExtend = null!, _modeClone = null!;
    private MenuItem _pauseClipItem = null!;
    private MenuItem _typingItem = null!;

    public TrayController(AppServices svc)
    {
        _svc = svc;
        _icon = new TaskbarIcon
        {
            IconSource = new BitmapImage(new Uri("pack://application:,,,/Resources/app.ico")),
        };
        _icon.TrayMouseDoubleClick += (_, _) => _svc.Commands.ShowMain();
        _icon.TrayLeftMouseUp += (_, _) => _svc.Commands.ShowMain();

        RebuildMenu();
    }

    public void RebuildMenu()
    {
        _icon.ToolTipText = Loc.T(
            "SMonitor — мониторы, буфер обмена, автокоррекция",
            "SMonitor — monitors, multi-clipboard, auto-correct");

        _modeInternal = CheckItem(Loc.T("Только 1-й экран", "1st Screen Only"), () => _svc.Commands.SetDisplayMode("internal"));
        _modeExternal = CheckItem(Loc.T("Только 2-й экран", "2nd Screen Only"), () => _svc.Commands.SetDisplayMode("external"));
        _modeExtend = CheckItem(Loc.T("Расширить экраны", "Extend Displays"), () => _svc.Commands.SetDisplayMode("extend"));
        _modeClone = CheckItem(Loc.T("Дублировать экраны", "Duplicate Displays"), () => _svc.Commands.SetDisplayMode("clone"));

        _pauseClipItem = new MenuItem { Header = Loc.T("Пауза буфера обмена", "Pause Clipboard History"), IsCheckable = true };
        _pauseClipItem.Click += (_, _) => _svc.Settings.Current.Clipboard.Paused = _pauseClipItem.IsChecked;

        _typingItem = new MenuItem { Header = Loc.T("Автокоррекция текста", "Typing Auto-Correct"), IsCheckable = true };
        _typingItem.Click += (_, _) => _svc.Settings.Current.Typing.Enabled = _typingItem.IsChecked;

        var menu = new ContextMenu();
        menu.Opened += (_, _) => SyncChecks();

        menu.Items.Add(Item(Loc.T("Открыть SMonitor", "Open SMonitor"), () => _svc.Commands.ShowMain()));
        menu.Items.Add(new Separator());
        menu.Items.Add(Item(Loc.T("Переключить 1 ↔ 2 экран", "Toggle 1st ↔ 2nd Screen"), () => _svc.Commands.SetDisplayMode("toggle")));
        menu.Items.Add(_modeInternal);
        menu.Items.Add(_modeExternal);
        menu.Items.Add(_modeExtend);
        menu.Items.Add(_modeClone);
        menu.Items.Add(new Separator());
        menu.Items.Add(Item(Loc.T("Следующий монитор (курсор)", "Next Monitor (cursor)"), () => _svc.Commands.SwitchMonitor("next")));
        menu.Items.Add(Item(Loc.T("Предыдущий монитор (курсор)", "Previous Monitor (cursor)"), () => _svc.Commands.SwitchMonitor("prev")));
        menu.Items.Add(Item(Loc.T("Выбор вставки", "Paste Picker"), () => _svc.Commands.ShowPastePopup()));
        menu.Items.Add(Item(Loc.T("История буфера", "Clipboard History"), () => _svc.Commands.ShowHistory()));
        menu.Items.Add(new Separator());
        menu.Items.Add(_pauseClipItem);
        menu.Items.Add(_typingItem);
        menu.Items.Add(new Separator());
        menu.Items.Add(Item(Loc.T("Проверить обновления", "Check for Updates"), () => { _ = _svc.Updates.CheckAsync(true); _svc.Commands.ShowMain("updates"); }));
        menu.Items.Add(Item(Loc.T("Выход", "Quit"), () => _svc.Commands.Quit()));

        _icon.ContextMenu = menu;
        SyncChecks();
    }

    private static MenuItem Item(string header, Action onClick)
    {
        var mi = new MenuItem { Header = header };
        mi.Click += (_, _) => onClick();
        return mi;
    }

    private static MenuItem CheckItem(string header, Action onClick)
    {
        var mi = new MenuItem { Header = header, IsCheckable = true };
        mi.Click += (_, _) => onClick();
        return mi;
    }

    public void SyncChecks()
    {
        if (_pauseClipItem == null) return;
        _pauseClipItem.IsChecked = _svc.Settings.Current.Clipboard.Paused;
        _typingItem.IsChecked = _svc.Settings.Current.Typing.Enabled;

        var topo = _svc.Monitors.Topology.GetTopology();
        _modeInternal.IsChecked = topo == DisplayTopology.Internal;
        _modeExternal.IsChecked = topo == DisplayTopology.External;
        _modeExtend.IsChecked = topo == DisplayTopology.Extend;
        _modeClone.IsChecked = topo == DisplayTopology.Clone;
    }

    public void Notify(string title, string message)
    {
        try { _icon.ShowBalloonTip(title, message, BalloonIcon.Info); }
        catch { }
    }

    public void Dispose() => _icon.Dispose();
}
