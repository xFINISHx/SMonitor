using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using SMonitor.App.Services;
using SMonitor.Core.Monitors;
using Wpf.Ui.Controls;

namespace SMonitor.App.UI.Pages;

public partial class DashboardPage : UserControl, IRefreshablePage
{
    private readonly AppServices _svc;
    private readonly MainWindow _win;
    private bool _binding;

    public DashboardPage(AppServices svc, MainWindow win)
    {
        _svc = svc;
        _win = win;
        InitializeComponent();
        _svc.Typing.Corrected += _ => Dispatcher.BeginInvoke(RefreshStats);
        _svc.Store.Changed += () => Dispatcher.BeginInvoke(RefreshStats);
        _svc.Monitors.TopologyChanged += () => Dispatcher.BeginInvoke(Refresh);
        Loc.LanguageChanged += () => Dispatcher.BeginInvoke(Refresh);
    }

    public void Refresh()
    {
        _binding = true;
        ClipActiveToggle.IsChecked = _svc.Settings.Current.Clipboard.Enabled && !_svc.Settings.Current.Clipboard.Paused;
        TypingActiveToggle.IsChecked = _svc.Settings.Current.Typing.Enabled;
        _binding = false;

        var m = _svc.Settings.Current.Monitors;
        var c = _svc.Settings.Current.Clipboard;
        HotkeysHintText.Text = Loc.T(
            $"{m.ModeToggleHotkey} — экран 1↔2  •  {c.PopupHotkey} (или удержание Ctrl+V) — меню вставки",
            $"{m.ModeToggleHotkey} — screen 1↔2  •  {c.PopupHotkey} (or hold Ctrl+V) — paste picker");

        RefreshStats();
        DrawMonitorCards();
    }

    private void RefreshStats()
    {
        var layout = _svc.Monitors.GetLayout();
        var phys = _svc.Monitors.Topology.GetPhysicalDisplays(layout);
        var topo = _svc.Monitors.Topology.GetTopology();

        int activeCount = phys.Count(d => d.IsActive);
        MonitorsCountText.Text = phys.Count > 0
            ? Loc.T($"{activeCount} из {phys.Count}", $"{activeCount} of {phys.Count}")
            : $"{layout.Count}";
        MonitorsDetailText.Text = topo switch
        {
            DisplayTopology.Internal => Loc.T("Режим: Только 1-й экран", "Mode: 1st Screen Only"),
            DisplayTopology.External => Loc.T("Режим: Только 2-й экран", "Mode: 2nd Screen Only"),
            DisplayTopology.Extend => Loc.T("Режим: Расширить", "Mode: Extend"),
            DisplayTopology.Clone => Loc.T("Режим: Дублировать", "Mode: Duplicate"),
            _ => Loc.T($"Активных мониторов: {layout.Count}", $"Active displays: {layout.Count}"),
        };

        BtnModeInternal.Appearance = topo == DisplayTopology.Internal ? ControlAppearance.Primary : ControlAppearance.Secondary;
        BtnModeExternal.Appearance = topo == DisplayTopology.External ? ControlAppearance.Primary : ControlAppearance.Secondary;
        BtnModeExtend.Appearance = topo == DisplayTopology.Extend ? ControlAppearance.Primary : ControlAppearance.Secondary;
        BtnModeClone.Appearance = topo == DisplayTopology.Clone ? ControlAppearance.Primary : ControlAppearance.Secondary;

        int clips = _svc.Store.Count();
        ClipCountText.Text = Loc.T($"{clips} записей", $"{clips} items");
        ClipOcrText.Text = _svc.Ocr.IsAvailable
            ? Loc.T($"OCR активен ({string.Join(", ", _svc.Ocr.Languages)})", $"OCR active ({string.Join(", ", _svc.Ocr.Languages)})")
            : Loc.T("OCR не найден в Windows — поиск только по тексту", "Windows OCR not found — text search only");

        int totalFixes = _svc.Typing.LayoutFixes + _svc.Typing.TypoFixes;
        TypingCountText.Text = Loc.T($"{totalFixes} исправлений", $"{totalFixes} fixes");
        TypingDetailText.Text = Loc.T(
            $"Раскладка: {_svc.Typing.LayoutFixes}  •  Опечатки: {_svc.Typing.TypoFixes}",
            $"Layout: {_svc.Typing.LayoutFixes}  •  Typos: {_svc.Typing.TypoFixes}");
    }

    private void DrawMonitorCards()
    {
        DisplaysGrid.Children.Clear();
        var layout = _svc.Monitors.GetLayout();
        var phys = _svc.Monitors.Topology.GetPhysicalDisplays(layout);
        DisplaysGrid.Columns = Math.Max(1, phys.Count);

        foreach (var d in phys)
        {
            var card = new Border
            {
                Margin = new Thickness(4),
                Padding = new Thickness(14, 12, 14, 12),
                CornerRadius = new CornerRadius(10),
                BorderThickness = new Thickness(d.IsActive ? 2 : 1),
                Cursor = Cursors.Hand,
                Background = d.IsActive
                    ? new SolidColorBrush(Color.FromArgb(48, 99, 102, 241))
                    : new SolidColorBrush(Color.FromArgb(24, 128, 128, 140)),
                BorderBrush = d.IsActive
                    ? new SolidColorBrush(Color.FromRgb(99, 102, 241))
                    : new SolidColorBrush(Color.FromArgb(80, 150, 150, 165)),
            };

            var sp = new StackPanel();
            var top = new DockPanel();
            var pill = new Border
            {
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(7, 2, 7, 2),
                Background = d.IsActive
                    ? new SolidColorBrush(Color.FromArgb(55, 16, 185, 129))
                    : new SolidColorBrush(Color.FromArgb(40, 150, 150, 165)),
                Child = new System.Windows.Controls.TextBlock
                {
                    Text = d.IsActive ? Loc.T("Активен", "Active") : Loc.T("Отключён", "Inactive"),
                    FontSize = 11,
                    FontWeight = FontWeights.SemiBold,
                }
            };
            DockPanel.SetDock(pill, Dock.Right);
            top.Children.Add(pill);
            top.Children.Add(new System.Windows.Controls.TextBlock
            {
                Text = $"{d.Index}. {d.Title}",
                FontSize = 14,
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center
            });
            sp.Children.Add(top);

            string info = d.IsActive && d.Bounds.Width > 0
                ? $"{d.Connector} • {d.Bounds.Width}×{d.Bounds.Height}" + (d.IsPrimary ? Loc.T(" • Основной", " • Primary") : "")
                : Loc.T($"{d.Connector} • Нажмите, чтобы переключить вывод сюда", $"{d.Connector} • Click to switch output here");
            sp.Children.Add(new System.Windows.Controls.TextBlock
            {
                Text = info,
                FontSize = 12,
                Opacity = 0.72,
                Margin = new Thickness(0, 4, 0, 0)
            });

            card.Child = sp;
            int idx = d.Index;
            card.MouseLeftButtonUp += (_, _) => _svc.Commands.SwitchMonitor(idx.ToString());
            DisplaysGrid.Children.Add(card);
        }
    }

    private void OnToggleDisplay(object sender, RoutedEventArgs e) => _svc.Commands.SetDisplayMode("toggle");

    private void OnModeClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement fe && fe.Tag is string mode)
            _svc.Commands.SetDisplayMode(mode);
    }

    private void OnClipToggle(object sender, RoutedEventArgs e)
    {
        if (_binding) return;
        bool on = ClipActiveToggle.IsChecked == true;
        _svc.Settings.Current.Clipboard.Enabled = true;
        _svc.Settings.Current.Clipboard.Paused = !on;
    }

    private void OnTypingToggle(object sender, RoutedEventArgs e)
    {
        if (_binding) return;
        _svc.Settings.Current.Typing.Enabled = TypingActiveToggle.IsChecked == true;
    }

    private void OnOpenPopup(object sender, RoutedEventArgs e) => _svc.Commands.ShowPastePopup();
    private void OnOpenHistory(object sender, RoutedEventArgs e) => _win.SelectPage("clipboard");
    private void OnOpenMonitors(object sender, RoutedEventArgs e) => _win.SelectPage("monitors");
}
