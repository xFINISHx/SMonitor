using System.Windows;
using System.Windows.Controls;
using SMonitor.App.Services;
using SMonitor.Core.Settings;

namespace SMonitor.App.UI.Pages;

public partial class TypingPage : UserControl, IRefreshablePage
{
    private readonly AppServices _svc;
    private readonly MainWindow _win;
    private bool _binding;

    public TypingPage(AppServices svc, MainWindow win)
    {
        _svc = svc;
        _win = win;
        InitializeComponent();
        DataContext = _svc.Settings.Current.Typing;
        _svc.Typing.Corrected += _ => Dispatcher.BeginInvoke(RefreshStats);
        Loc.LanguageChanged += () => Dispatcher.BeginInvoke(Refresh);
    }

    public void Refresh()
    {
        _binding = true;
        var t = _svc.Settings.Current.Typing;
        SyncAggButtons(t.Aggressiveness);
        SelectComboTag(SoundStyleBox, t.SoundStyle.ToString());
        _binding = false;

        UpdateAggDesc(t.Aggressiveness);
        UpdateMinLenLabel();

        var installed = _svc.Layouts.Installed.Keys.ToList();
        LayoutStatusText.Text = installed.Count >= 2
            ? Loc.T(
                $"Обнаружены системные раскладки: {string.Join(", ", installed)} • Встроенные словари RU/EN готовы",
                $"Detected system layouts: {string.Join(", ", installed)} • Built-in RU/EN dictionaries ready")
            : Loc.T(
                $"Обнаружены раскладки: {(installed.Count == 0 ? "нет" : string.Join(", ", installed))} — для автопереключения нужны RU и EN в Windows",
                $"Detected layouts: {(installed.Count == 0 ? "none" : string.Join(", ", installed))} — both RU and EN layouts in Windows are required");

        RefreshStats();
    }

    private void SyncAggButtons(Aggressiveness agg)
    {
        if (agg == Aggressiveness.Off) agg = Aggressiveness.Conservative;
        ModeGentleBtn.IsChecked = agg == Aggressiveness.Conservative;
        ModeBalancedBtn.IsChecked = agg == Aggressiveness.Normal;
        ModeBoldBtn.IsChecked = agg == Aggressiveness.Bold;
    }

    private void UpdateAggDesc(Aggressiveness agg)
    {
        if (AggDescText == null) return;
        AggDescText.Text = agg switch
        {
            Aggressiveness.Normal => Loc.T("Подходит почти всем", "Works great for most people"),
            Aggressiveness.Bold => Loc.T("Исправляет больше, но чаще придётся отменять", "Fixes more, may require undo more often"),
            _ => Loc.T("Только явные опечатки и безопасные правки", "Only obvious typos and safe fixes"),
        };
    }

    private void UpdateMinLenLabel()
    {
        if (!IsInitialized || MinWordText == null) return;
        MinWordText.Text = $"{_svc.Settings.Current.Typing.MinWordLength} " + Loc.T("симв.", "ch");
    }

    private void OnMinLenChanged(object sender, RoutedPropertyChangedEventArgs<double> e) => UpdateMinLenLabel();

    private void RefreshStats()
    {
        StatsBadge.Text = Loc.T(
            $"Раскладка: {_svc.Typing.LayoutFixes}  •  Опечатки: {_svc.Typing.TypoFixes}  •  Правила: {_svc.Typing.RuleFixes}",
            $"Layout: {_svc.Typing.LayoutFixes}  •  Typos: {_svc.Typing.TypoFixes}  •  Rules: {_svc.Typing.RuleFixes}");
    }

    private static void SelectComboTag(ComboBox box, string tag)
    {
        foreach (ComboBoxItem item in box.Items)
            if (string.Equals(item.Tag as string, tag, StringComparison.Ordinal))
            {
                box.SelectedItem = item;
                break;
            }
    }

    private void OnAggModeChecked(object sender, RoutedEventArgs e)
    {
        if (_binding || !IsInitialized) return;
        if (sender is RadioButton rb && rb.Tag is string tag && Enum.TryParse<Aggressiveness>(tag, out var v))
        {
            _svc.Settings.Current.Typing.Aggressiveness = v;
            UpdateAggDesc(v);
        }
    }

    private void OnSoundStyleChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_binding) return;
        if (SoundStyleBox.SelectedItem is ComboBoxItem item && item.Tag is string tag && Enum.TryParse<SoundStyle>(tag, out var v))
            _svc.Settings.Current.Typing.SoundStyle = v;
    }

    private void OnTestSound(object sender, RoutedEventArgs e)
    {
        var t = _svc.Settings.Current.Typing;
        _svc.Sound.Play(t.SoundStyle, Math.Max(20, t.SoundVolume));
    }
}
