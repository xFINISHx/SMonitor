using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using SMonitor.App.Services;
using SMonitor.App.UI.Pages;
using SMonitor.Core.Native;
using SMonitor.Core.Settings;
using Wpf.Ui.Controls;

namespace SMonitor.App.UI;

public partial class MainWindow : FluentWindow
{
    private readonly AppServices _svc;
    private readonly Dictionary<string, UserControl> _pages = new();
    private readonly DispatcherTimer _toastTimer;
    private bool _forceClose;

    public MainWindow(AppServices svc)
    {
        _svc = svc;
        InitializeComponent();

        VersionLabel.Text = "v" + UpdateService.CurrentVersion;
        _toastTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2.8) };
        _toastTimer.Tick += (_, _) => { _toastTimer.Stop(); ToastBanner.Visibility = Visibility.Collapsed; };

        SourceInitialized += (_, _) => _svc.ApplyAppearance(force: true);
        Loaded += (_, _) => _svc.ApplyAppearance(force: true);

        SelectPage("dashboard");
        RefreshUpdateBadge();
    }

    public void ApplyAppearance(bool isDark, BackdropMode backdrop)
    {
        SetResourceReference(ForegroundProperty, "TextFillColorPrimaryBrush");

        if (isDark)
        {
            ToastBanner.Background = new SolidColorBrush(Color.FromArgb(236, 30, 30, 40));
            ToastBanner.BorderBrush = new SolidColorBrush(Color.FromArgb(65, 255, 255, 255));
            ToastText.Foreground = Brushes.White;
        }
        else
        {
            ToastBanner.Background = new SolidColorBrush(Color.FromArgb(245, 250, 250, 254));
            ToastBanner.BorderBrush = new SolidColorBrush(Color.FromArgb(45, 0, 0, 0));
            ToastText.Foreground = new SolidColorBrush(Color.FromRgb(24, 24, 32));
        }

        var solidColor = isDark ? Color.FromRgb(0x1C, 0x1C, 0x22) : Color.FromRgb(0xF3, 0xF4, 0xF8);
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero)
        {
            Background = new SolidColorBrush(solidColor);
            return;
        }

        var hwndSource = HwndSource.FromHwnd(hwnd);

        int dark = isDark ? 1 : 0;
        Win32.DwmSetWindowAttribute(hwnd, Win32.DWMWA_USE_IMMERSIVE_DARK_MODE, ref dark, 4);
        int round = 2; // DWMWCP_ROUND
        Win32.DwmSetWindowAttribute(hwnd, Win32.DWMWA_WINDOW_CORNER_PREFERENCE, ref round, 4);

        if (backdrop == BackdropMode.None)
        {
            int sbNone = 1; // DWMSBT_NONE
            Win32.DwmSetWindowAttribute(hwnd, Win32.DWMWA_SYSTEMBACKDROP_TYPE, ref sbNone, 4);
            var zero = new Win32.MARGINS(0);
            Win32.DwmExtendFrameIntoClientArea(hwnd, ref zero);
            if (hwndSource?.CompositionTarget != null)
                hwndSource.CompositionTarget.BackgroundColor = solidColor;
            Background = new SolidColorBrush(solidColor);
        }
        else
        {
            var glass = new Win32.MARGINS(-1);
            Win32.DwmExtendFrameIntoClientArea(hwnd, ref glass);
            if (hwndSource?.CompositionTarget != null)
                hwndSource.CompositionTarget.BackgroundColor = Colors.Transparent;
            Background = Brushes.Transparent;
            int sbType = backdrop == BackdropMode.Mica ? 2 : 3; // 2=Mica, 3=Acrylic
            Win32.DwmSetWindowAttribute(hwnd, Win32.DWMWA_SYSTEMBACKDROP_TYPE, ref sbType, 4);
        }
    }

    private UserControl GetPage(string key)
    {
        if (_pages.TryGetValue(key, out var p)) return p;
        p = key switch
        {
            "monitors" => new MonitorsPage(_svc, this),
            "clipboard" => new ClipboardPage(_svc, this),
            "typing" => new TypingPage(_svc, this),
            "updates" => new UpdatesPage(_svc, this),
            "general" => new GeneralPage(_svc, this),
            _ => new DashboardPage(_svc, this),
        };
        _pages[key] = p;
        return p;
    }

    public void SelectPage(string key)
    {
        foreach (ListBoxItem item in NavList.Items)
        {
            if (string.Equals(item.Tag as string, key, StringComparison.OrdinalIgnoreCase))
            {
                if (NavList.SelectedItem != item) NavList.SelectedItem = item;
                break;
            }
        }
        NavigateTo(key);
    }

    private void OnNavSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (NavList.SelectedItem is ListBoxItem item && item.Tag is string key)
            NavigateTo(key);
    }

    private void NavigateTo(string key)
    {
        var page = GetPage(key);
        if (ReferenceEquals(PageHost.Content, page))
        {
            (page as IRefreshablePage)?.Refresh();
            return;
        }

        PageHost.Content = page;
        (page as IRefreshablePage)?.Refresh();

        if (_svc.Settings.Current.General.Animations)
        {
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            var dur = TimeSpan.FromMilliseconds(180);
            PageHost.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, dur) { EasingFunction = ease });
            PageSlide.BeginAnimation(System.Windows.Media.TranslateTransform.YProperty, new DoubleAnimation(12, 0, dur) { EasingFunction = ease });
        }
        else
        {
            PageHost.Opacity = 1;
            PageSlide.Y = 0;
        }
    }

    public void ShowAndActivate(string? page = null)
    {
        if (!IsVisible) Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
        Topmost = true; Topmost = false;
        Focus();
        if (!string.IsNullOrEmpty(page)) SelectPage(page);
        else (PageHost.Content as IRefreshablePage)?.Refresh();
    }

    public void RefreshUpdateBadge()
    {
        var u = _svc.Updates;
        bool hasAny = u.ReadyToInstall || u.HasUpdateAvailable;
        UpdateDot.Visibility = hasAny ? Visibility.Visible : Visibility.Collapsed;
        UpdateBanner.Visibility = hasAny ? Visibility.Visible : Visibility.Collapsed;
        if (hasAny)
        {
            UpdateBannerText.Text = u.ReadyToInstall
                ? Loc.T($"Обновление SMonitor v{u.AvailableVersion} готово к установке", $"SMonitor v{u.AvailableVersion} is ready to install")
                : Loc.T($"Доступна новая версия SMonitor v{u.AvailableVersion}", $"New SMonitor v{u.AvailableVersion} is available");
            UpdateBannerBtn.Content = u.ReadyToInstall
                ? Loc.T("Перезапустить и обновить", "Restart & Update")
                : Loc.T("Обновить", "Update");
        }
    }

    private async void OnBannerUpdateClick(object sender, RoutedEventArgs e)
    {
        UpdateBannerBtn.IsEnabled = false;
        await _svc.Updates.DownloadAndInstallAsync();
        UpdateBannerBtn.IsEnabled = true;
    }

    public void ShowToast(string message)
    {
        ToastText.Text = message;
        ToastBanner.Visibility = Visibility.Visible;
        ToastBanner.Opacity = 1;
        _toastTimer.Stop();
        _toastTimer.Start();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!_forceClose && _svc.Settings.Current.General.CloseToTray)
        {
            e.Cancel = true;
            Hide();
            return;
        }
        base.OnClosing(e);
    }

    public void ForceClose()
    {
        _forceClose = true;
        if (IsLoaded) Close();
    }
}

public interface IRefreshablePage
{
    void Refresh();
}
