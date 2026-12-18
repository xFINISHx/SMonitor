using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using SMonitor.App.Services;
using SMonitor.Core.Monitors;
using SMonitor.Core.Settings;
using Wpf.Ui.Controls;

namespace SMonitor.App.UI.Pages;

public partial class MonitorsPage : UserControl, IRefreshablePage
{
    private readonly AppServices _svc;
    private readonly MainWindow _win;
    private bool _binding;

    public MonitorsPage(AppServices svc, MainWindow win)
    {
        _svc = svc;
        _win = win;
        InitializeComponent();
        DataContext = _svc.Settings.Current.Monitors;
        _svc.Monitors.TopologyChanged += () => Dispatcher.BeginInvoke(Refresh);
        Loc.LanguageChanged += () => Dispatcher.BeginInvoke(Refresh);
    }

    public void Refresh()
    {
        _binding = true;
        var mode = _svc.Settings.Current.Monitors.CursorMode.ToString();
        foreach (ComboBoxItem item in CursorModeBox.Items)
            if (string.Equals(item.Tag as string, mode, StringComparison.Ordinal))
            {
                CursorModeBox.SelectedItem = item;
                break;
            }
        _binding = false;

        UpdateOverlayMsLabel();

        var layout = _svc.Monitors.GetLayout();
        var phys = _svc.Monitors.Topology.GetPhysicalDisplays(layout);
        var topo = _svc.Monitors.Topology.GetTopology();

        BtnModeInternal.Appearance = topo == DisplayTopology.Internal ? ControlAppearance.Primary : ControlAppearance.Secondary;
        BtnModeExternal.Appearance = topo == DisplayTopology.External ? ControlAppearance.Primary : ControlAppearance.Secondary;
        BtnModeExtend.Appearance = topo == DisplayTopology.Extend ? ControlAppearance.Primary : ControlAppearance.Secondary;
        BtnModeClone.Appearance = topo == DisplayTopology.Clone ? ControlAppearance.Primary : ControlAppearance.Secondary;

        DrawPhysicalCards(phys);
        DrawLayout(layout);
        ShortcutsList.ItemsSource = ShortcutService.BuildSpecs(Math.Max(layout.Count, phys.Count));
    }

    private void UpdateOverlayMsLabel()
    {
        if (!IsInitialized || OverlayMsText == null) return;
        OverlayMsText.Text = $"{_svc.Settings.Current.Monitors.OverlayMs} " + Loc.T("мс", "ms");
    }

    private void OnOverlayMsChanged(object sender, RoutedPropertyChangedEventArgs<double> e) => UpdateOverlayMsLabel();

    private void DrawPhysicalCards(IReadOnlyList<PhysicalDisplay> phys)
    {
        DisplaysGrid.Children.Clear();
        DisplaysGrid.Columns = Math.Max(1, phys.Count);

        foreach (var d in phys)
        {
            var card = new Border
            {
                Margin = new Thickness(4),
                Padding = new Thickness(12, 10, 12, 10),
                CornerRadius = new CornerRadius(8),
                BorderThickness = new Thickness(d.IsActive ? 2 : 1),
                Cursor = Cursors.Hand,
                Background = d.IsActive
                    ? new SolidColorBrush(Color.FromArgb(52, 99, 102, 241))
                    : new SolidColorBrush(Color.FromArgb(24, 128, 128, 140)),
                BorderBrush = d.IsActive
                    ? new SolidColorBrush(Color.FromRgb(99, 102, 241))
                    : new SolidColorBrush(Color.FromArgb(85, 150, 150, 165)),
            };

            var sp = new StackPanel();
            var top = new DockPanel();
            var badge = new Border
            {
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(7, 2, 7, 2),
                Background = d.IsActive
                    ? new SolidColorBrush(Color.FromArgb(55, 16, 185, 129))
                    : new SolidColorBrush(Color.FromArgb(40, 150, 150, 165)),
                Child = new System.Windows.Controls.TextBlock
                {
                    Text = d.IsActive ? Loc.T("Активен", "Active") : Loc.T("Выключен", "Inactive"),
                    FontSize = 11,
                    FontWeight = FontWeights.SemiBold,
                }
            };
            DockPanel.SetDock(badge, Dock.Right);
            top.Children.Add(badge);
            top.Children.Add(new System.Windows.Controls.TextBlock
            {
                Text = $"{d.Index}. {d.Title}",
                FontSize = 13.5,
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center
            });
            sp.Children.Add(top);

            string sub = d.IsActive && d.Bounds.Width > 0
                ? $"{d.Connector} • {d.Bounds.Width}×{d.Bounds.Height} ({(int)Math.Round(d.Dpi / 96.0 * 100)}%)" + (d.IsPrimary ? Loc.T(" • Основной", " • Primary") : "")
                : Loc.T($"{d.Connector} • Нажмите, чтобы включить только этот экран", $"{d.Connector} • Click to switch output to this display");
            sp.Children.Add(new System.Windows.Controls.TextBlock
            {
                Text = sub,
                FontSize = 11.5,
                Opacity = 0.72,
                Margin = new Thickness(0, 4, 0, 0)
            });

            card.Child = sp;
            int idx = d.Index;
            card.MouseLeftButtonUp += (_, _) => _svc.Commands.SwitchMonitor(idx.ToString());
            DisplaysGrid.Children.Add(card);
        }
    }

    private void DrawLayout(MonitorLayout layout)
    {
        LayoutCanvas.Children.Clear();
        if (layout.Count == 0) return;

        var cur = _svc.Monitors.CurrentMonitor(layout);
        int minX = layout.Monitors.Min(m => m.Bounds.Left);
        int minY = layout.Monitors.Min(m => m.Bounds.Top);
        int maxX = layout.Monitors.Max(m => m.Bounds.Right);
        int maxY = layout.Monitors.Max(m => m.Bounds.Bottom);

        double totalW = Math.Max(1, maxX - minX);
        double totalH = Math.Max(1, maxY - minY);
        double scale = Math.Min(520.0 / totalW, 78.0 / totalH);

        LayoutCanvas.Width = Math.Max(120, totalW * scale);
        LayoutCanvas.Height = Math.Max(56, totalH * scale);

        foreach (var mon in layout.Monitors)
        {
            bool active = cur != null && cur.Index == mon.Index;
            var card = new Border
            {
                Width = Math.Max(70, mon.Bounds.Width * scale - 6),
                Height = Math.Max(46, mon.Bounds.Height * scale - 6),
                CornerRadius = new CornerRadius(7),
                BorderThickness = new Thickness(active ? 2 : 1),
                Cursor = Cursors.Hand,
                Background = active
                    ? new SolidColorBrush(Color.FromArgb(75, 99, 102, 241))
                    : new SolidColorBrush(Color.FromArgb(30, 128, 128, 140)),
                BorderBrush = active
                    ? new SolidColorBrush(Color.FromRgb(99, 102, 241))
                    : new SolidColorBrush(Color.FromArgb(110, 160, 160, 180)),
            };

            int dpiPct = (int)Math.Round(mon.Dpi / 96.0 * 100);
            var sp = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
            string label = Loc.T($"Рабочий стол {mon.Index}", $"Desktop {mon.Index}");
            sp.Children.Add(new System.Windows.Controls.TextBlock
            {
                Text = mon.IsPrimary ? $"{label} ★" : label,
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                HorizontalAlignment = HorizontalAlignment.Center
            });
            sp.Children.Add(new System.Windows.Controls.TextBlock
            {
                Text = $"{mon.Bounds.Width}×{mon.Bounds.Height} ({dpiPct}%)",
                FontSize = 10,
                Opacity = 0.72,
                HorizontalAlignment = HorizontalAlignment.Center
            });
            card.Child = sp;

            int idx = mon.Index;
            card.MouseLeftButtonUp += (_, _) =>
            {
                _svc.Commands.SwitchMonitor(idx.ToString());
                DrawLayout(_svc.Monitors.GetLayout());
            };

            Canvas.SetLeft(card, (mon.Bounds.Left - minX) * scale + 3);
            Canvas.SetTop(card, (mon.Bounds.Top - minY) * scale + 3);
            LayoutCanvas.Children.Add(card);
        }
    }

    private void OnRefreshLayout(object sender, RoutedEventArgs e) => Refresh();
    private void OnToggleDisplay(object sender, RoutedEventArgs e) => _svc.Commands.SetDisplayMode("toggle");
    private void OnModeClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement fe && fe.Tag is string mode)
            _svc.Commands.SetDisplayMode(mode);
    }

    private void OnTestOverlay(object sender, RoutedEventArgs e)
    {
        var layout = _svc.Monitors.GetLayout();
        var cur = _svc.Monitors.CurrentMonitor(layout) ?? layout.Monitors.FirstOrDefault();
        if (cur != null) _svc.Overlay.ShowMonitor(cur, layout);
    }

    private void OnCursorModeChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_binding) return;
        if (CursorModeBox.SelectedItem is ComboBoxItem item && item.Tag is string tag &&
            Enum.TryParse<CursorMode>(tag, out var parsed))
        {
            _svc.Settings.Current.Monitors.CursorMode = parsed;
        }
    }

    private void OnCreateDesktopAll(object sender, RoutedEventArgs e)
    {
        try
        {
            var layout = _svc.Monitors.GetLayout();
            var phys = _svc.Monitors.Topology.GetPhysicalDisplays(layout);
            int n = ShortcutService.CreateAll(ShortcutService.BuildSpecs(Math.Max(layout.Count, phys.Count)), ShortcutService.DesktopDir);
            _win.ShowToast(Loc.T($"Создано {n} ярлыков на Рабочем столе", $"Created {n} shortcuts on Desktop"));
        }
        catch (Exception ex) { _win.ShowToast(Loc.T("Ошибка: ", "Error: ") + ex.Message); }
    }

    private void OnCreateStartMenuAll(object sender, RoutedEventArgs e)
    {
        try
        {
            var layout = _svc.Monitors.GetLayout();
            var phys = _svc.Monitors.Topology.GetPhysicalDisplays(layout);
            int n = ShortcutService.CreateAll(ShortcutService.BuildSpecs(Math.Max(layout.Count, phys.Count)), ShortcutService.StartMenuDir);
            _win.ShowToast(Loc.T($"Создано {n} ярлыков в меню Пуск", $"Created {n} shortcuts in Start Menu"));
        }
        catch (Exception ex) { _win.ShowToast(Loc.T("Ошибка: ", "Error: ") + ex.Message); }
    }

    private void OnCreateOneShortcut(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement fe && fe.Tag is ShortcutSpec spec)
        {
            try
            {
                ShortcutService.CreateShortcut(spec, ShortcutService.DesktopDir);
                _win.ShowToast(Loc.T($"Ярлык «{spec.Title}» создан на Рабочем столе", $"Shortcut \"{spec.Title}\" created on Desktop"));
            }
            catch (Exception ex) { _win.ShowToast(Loc.T("Ошибка: ", "Error: ") + ex.Message); }
        }
    }
}
