using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using SMonitor.App.Services;

namespace SMonitor.App.UI.Pages;

public partial class UpdatesPage : UserControl, IRefreshablePage
{
    private readonly AppServices _svc;
    private readonly MainWindow _win;

    public UpdatesPage(AppServices svc, MainWindow win)
    {
        _svc = svc;
        _win = win;
        InitializeComponent();
        DataContext = _svc.Settings.Current.Updates;
        _svc.Updates.PropertyChanged += OnUpdateServiceChanged;
        Loc.LanguageChanged += () => Dispatcher.BeginInvoke(Refresh);
    }

    private void OnUpdateServiceChanged(object? sender, PropertyChangedEventArgs e)
    {
        Dispatcher.BeginInvoke(SyncUi);
    }

    public void Refresh()
    {
        VersionText.Text = $"SMonitor v{UpdateService.CurrentVersion}";
        InstallModeText.Text = _svc.Updates.IsInstalled
            ? Loc.T("Установлено", "Installed")
            : Loc.T("Портативный запуск", "Portable");
        SyncUi();
    }

    private void SyncUi()
    {
        var u = _svc.Updates;
        StatusText.Text = u.Status;
        PrimaryActionBtn.IsEnabled = !u.IsBusy;

        DownloadBar.Visibility = u.IsBusy || (u.Progress > 0 && u.Progress < 100)
            ? Visibility.Visible : Visibility.Collapsed;
        DownloadBar.Value = u.Progress;
        DownloadBar.IsIndeterminate = u.IsBusy && u.Progress <= 0;

        if (u.ReadyToInstall)
            PrimaryActionBtn.Content = Loc.T("Перезапустить и обновить", "Restart & Update");
        else if (u.HasUpdateAvailable)
            PrimaryActionBtn.Content = Loc.T($"Обновить до v{u.AvailableVersion}", $"Update to v{u.AvailableVersion}");
        else
            PrimaryActionBtn.Content = Loc.T("Проверить обновления", "Check for Updates");

        _win.RefreshUpdateBadge();
    }

    private void OnWhatsNewClick(object sender, RoutedEventArgs e)
    {
        var g = _svc.Settings.Current.General;
        var ver = UpdateService.CurrentVersion;
        InfoDialogWindow.ShowWhatsNew(
            _win,
            ver,
            AppInfo.GetWhatsNew(ver, _svc.Settings.Current.Updates),
            _svc.ResolveTheme(g.Theme),
            g.Animations);
    }

    private async void OnPrimaryActionClick(object sender, RoutedEventArgs e)
    {
        var u = _svc.Updates;
        if (u.ReadyToInstall)
            u.ApplyAndRestart();
        else if (u.HasUpdateAvailable)
            await u.DownloadAndInstallAsync();
        else
            await u.CheckAsync(true);
    }
}
