using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using SMonitor.App.Services;
using SMonitor.Core.Settings;

namespace SMonitor.App.UI.Pages;

public partial class GeneralPage : UserControl, IRefreshablePage
{
    private readonly AppServices _svc;
    private readonly MainWindow _win;
    private bool _binding;

    public GeneralPage(AppServices svc, MainWindow win)
    {
        _svc = svc;
        _win = win;
        InitializeComponent();
        DataContext = _svc.Settings.Current.General;
        Loc.LanguageChanged += () => Dispatcher.BeginInvoke(Refresh);
    }

    public void Refresh()
    {
        _binding = true;
        var g = _svc.Settings.Current.General;
        SelectComboTag(LanguageBox, g.Language.ToString());
        SelectComboTag(ThemeBox, g.Theme.ToString());
        SelectComboTag(BackdropBox, (g.Backdrop == BackdropMode.None ? BackdropMode.Acrylic : g.Backdrop).ToString());
        TransparencyToggle.IsChecked = g.Transparency;
        UpdateBackdropRowState(g.Transparency);
        _binding = false;

        DataDirHint.Text = SettingsService.DefaultDataDir;
        var fails = _svc.Hotkeys.Failures;
        if (fails.Count > 0)
        {
            ConflictCard.Visibility = Visibility.Visible;
            ConflictList.Text = Loc.T(
                "Не удалось зарегистрировать (занято другим приложением): ",
                "Failed to register (already in use by another app): ") + string.Join(", ", fails);
        }
        else
        {
            ConflictCard.Visibility = Visibility.Collapsed;
        }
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

    private void OnLanguageChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_binding) return;
        if (LanguageBox.SelectedItem is ComboBoxItem item && item.Tag is string tag && Enum.TryParse<AppLanguage>(tag, out var l))
        {
            _svc.Settings.Current.General.Language = l;
            _svc.ApplyLanguage(force: true);
        }
    }

    private void OnThemeChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_binding) return;
        if (ThemeBox.SelectedItem is ComboBoxItem item && item.Tag is string tag && Enum.TryParse<ThemeMode>(tag, out var t))
        {
            _svc.Settings.Current.General.Theme = t;
            _svc.ApplyAppearance(force: true);
        }
    }

    private void UpdateBackdropRowState(bool enabled)
    {
        BackdropRow.IsEnabled = enabled;
        BackdropRow.Opacity = enabled ? 1.0 : 0.45;
    }

    private void OnTransparencyToggled(object sender, RoutedEventArgs e)
    {
        if (_binding || !IsLoaded) return;
        bool on = TransparencyToggle.IsChecked == true;
        _svc.Settings.Current.General.Transparency = on;
        UpdateBackdropRowState(on);
        _svc.ApplyAppearance(force: true);
    }

    private void OnBackdropChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_binding) return;
        if (BackdropBox.SelectedItem is ComboBoxItem item && item.Tag is string tag && Enum.TryParse<BackdropMode>(tag, out var b))
        {
            _svc.Settings.Current.General.Backdrop = b;
            _svc.ApplyAppearance(force: true);
        }
    }

    private void OnOpenDataDir(object sender, RoutedEventArgs e)
    {
        try
        {
            System.IO.Directory.CreateDirectory(SettingsService.DefaultDataDir);
            Process.Start(new ProcessStartInfo("explorer.exe", SettingsService.DefaultDataDir) { UseShellExecute = true });
        }
        catch (Exception ex) { _win.ShowToast(Loc.T("Ошибка: ", "Error: ") + ex.Message); }
    }

    private void OnQuitClick(object sender, RoutedEventArgs e) => _svc.Commands.Quit();
}
