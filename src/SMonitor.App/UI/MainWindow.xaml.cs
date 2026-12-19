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
    private static readonly string[] ThemeBrushKeys =
    {
        "CardBackgroundFillColorDefaultBrush",
        "CardStrokeColorDefaultBrush",
        "LayerFillColorDefaultBrush",
        "ControlFillColorDefaultBrush",
        "ControlFillColorSecondaryBrush",
        "TextFillColorPrimaryBrush",
        "TextFillColorSecondaryBrush",
    };

    private readonly AppServices _svc;
    private readonly Dictionary<string, UserControl> _pages = new();
    private readonly DispatcherTimer _toastTimer;
    private bool _forceClose;
    private bool _noticeOpen;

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

    public void ApplyAppearance(ThemeMode resolved, bool isDark, bool transparency, BackdropMode backdrop)
    {
        foreach (var k in ThemeBrushKeys)
            Resources.Remove(k);

        Color solidColor;
        switch (resolved)
        {
            case ThemeMode.Ios:
                solidColor = Color.FromRgb(0xF2, 0xF2, 0xF7);
                Resources["CardBackgroundFillColorDefaultBrush"] = new SolidColorBrush(
                    transparency ? Color.FromArgb(0xDD, 0xFB, 0xFC, 0xFE) : Color.FromRgb(0xFF, 0xFF, 0xFF));
                Resources["CardStrokeColorDefaultBrush"] = new SolidColorBrush(Color.FromArgb(0x1A, 0x00, 0x00, 0x00));
                Resources["LayerFillColorDefaultBrush"] = new SolidColorBrush(
                    transparency ? Color.FromArgb(0xB8, 0xF7, 0xF7, 0xFC) : Color.FromRgb(0xF8, 0xF8, 0xFC));
                Resources["ControlFillColorDefaultBrush"] = new SolidColorBrush(
                    transparency ? Color.FromArgb(0xCC, 0xF2, 0xF2, 0xF7) : Color.FromRgb(0xEA, 0xEA, 0xEE));
                Resources["ControlFillColorSecondaryBrush"] = new SolidColorBrush(Color.FromArgb(0x14, 0x00, 0x7A, 0xFF));
                Resources["TextFillColorPrimaryBrush"] = new SolidColorBrush(Color.FromRgb(0x1C, 0x1C, 0x1E));
                Resources["TextFillColorSecondaryBrush"] = new SolidColorBrush(Color.FromRgb(0x6E, 0x6E, 0x73));
                RootGrid.Background = new SolidColorBrush(
                    transparency ? Color.FromArgb(0xA8, 0xF2, 0xF2, 0xF7) : solidColor);
                break;

            case ThemeMode.VistaGlass:
                solidColor = Color.FromRgb(0xD4, 0xEC, 0xFF);
                var grad = new LinearGradientBrush
                {
                    StartPoint = new Point(0, 0),
                    EndPoint = new Point(1, 1),
                };
                if (transparency)
                {
                    grad.GradientStops.Add(new GradientStop(Color.FromArgb(0xB0, 0xC9, 0xE9, 0xFF), 0.0));
                    grad.GradientStops.Add(new GradientStop(Color.FromArgb(0xA8, 0xCC, 0xF5, 0xF2), 0.38));
                    grad.GradientStops.Add(new GradientStop(Color.FromArgb(0xA8, 0xDC, 0xF7, 0xEA), 0.72));
                    grad.GradientStops.Add(new GradientStop(Color.FromArgb(0xB0, 0xE0, 0xE2, 0xFF), 1.0));
                }
                else
                {
                    grad.GradientStops.Add(new GradientStop(Color.FromRgb(0xD4, 0xEC, 0xFF), 0.0));
                    grad.GradientStops.Add(new GradientStop(Color.FromRgb(0xD6, 0xF4, 0xF2), 0.38));
                    grad.GradientStops.Add(new GradientStop(Color.FromRgb(0xE2, 0xF6, 0xE9), 0.72));
                    grad.GradientStops.Add(new GradientStop(Color.FromRgb(0xE5, 0xE7, 0xFF), 1.0));
                }
                Resources["CardBackgroundFillColorDefaultBrush"] = new SolidColorBrush(
                    transparency ? Color.FromArgb(0xB5, 0xFF, 0xFF, 0xFF) : Color.FromArgb(0xCE, 0xFF, 0xFF, 0xFF));
                Resources["CardStrokeColorDefaultBrush"] = new SolidColorBrush(Color.FromArgb(0xBB, 0xFF, 0xFF, 0xFF));
                Resources["LayerFillColorDefaultBrush"] = new SolidColorBrush(
                    transparency ? Color.FromArgb(0x85, 0xFF, 0xFF, 0xFF) : Color.FromArgb(0xA8, 0xFF, 0xFF, 0xFF));
                Resources["ControlFillColorDefaultBrush"] = new SolidColorBrush(Color.FromArgb(0xA8, 0xEB, 0xF7, 0xFF));
                Resources["ControlFillColorSecondaryBrush"] = new SolidColorBrush(Color.FromArgb(0x22, 0x02, 0x84, 0xC7));
                Resources["TextFillColorPrimaryBrush"] = new SolidColorBrush(Color.FromRgb(0x12, 0x26, 0x3A));
                Resources["TextFillColorSecondaryBrush"] = new SolidColorBrush(Color.FromRgb(0x3B, 0x55, 0x6E));
                RootGrid.Background = grad;
                break;

            default:
                solidColor = isDark ? Color.FromRgb(0x1C, 0x1C, 0x22) : Color.FromRgb(0xF3, 0xF4, 0xF8);
                RootGrid.Background = transparency ? Brushes.Transparent : new SolidColorBrush(solidColor);
                break;
        }

        SetResourceReference(ForegroundProperty, "TextFillColorPrimaryBrush");

        if (isDark)
        {
            ToastBanner.Background = new SolidColorBrush(Color.FromArgb(236, 30, 30, 40));
            ToastBanner.BorderBrush = new SolidColorBrush(Color.FromArgb(65, 255, 255, 255));
            ToastText.Foreground = Brushes.White;
            DonateHeaderBtn.Background = new SolidColorBrush(Color.FromArgb(36, 244, 63, 94));
            DonateHeaderBtn.BorderBrush = new SolidColorBrush(Color.FromArgb(95, 244, 63, 94));
            DonateHeaderBtn.Foreground = new SolidColorBrush(Color.FromRgb(0xFE, 0xCD, 0xD3));
        }
        else
        {
            ToastBanner.Background = new SolidColorBrush(Color.FromArgb(245, 250, 250, 254));
            ToastBanner.BorderBrush = new SolidColorBrush(Color.FromArgb(45, 0, 0, 0));
            ToastText.Foreground = new SolidColorBrush(Color.FromRgb(24, 24, 32));
            DonateHeaderBtn.Background = new SolidColorBrush(Color.FromArgb(28, 244, 63, 94));
            DonateHeaderBtn.BorderBrush = new SolidColorBrush(Color.FromArgb(80, 244, 63, 94));
            DonateHeaderBtn.Foreground = new SolidColorBrush(Color.FromRgb(0xBE, 0x12, 0x3C));
        }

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

        if (!transparency)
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
        CheckPendingNotices();
    }

    public void CheckPendingNotices()
    {
        if (_noticeOpen) return;
        var g = _svc.Settings.Current.General;
        var curVer = UpdateService.CurrentVersion;
        bool isFresh = !_svc.Settings.FileExistedOnStartup && !g.WelcomeShown;
        bool needWelcome = !g.WelcomeShown && (isFresh || (!g.FirstRunShown && string.IsNullOrEmpty(g.LastSeenVersion)));
        bool needWhatsNew = !needWelcome && !string.Equals(g.LastSeenVersion, curVer, StringComparison.OrdinalIgnoreCase);

        if (!needWelcome && !needWhatsNew) return;

        _noticeOpen = true;
        var resolved = _svc.ResolveTheme(g.Theme);
        bool anim = g.Animations;

        g.FirstRunShown = true;
        g.WelcomeShown = true;
        g.LastSeenVersion = curVer;
        _svc.Settings.Save();

        Dispatcher.BeginInvoke(() =>
        {
            try
            {
                if (needWelcome)
                    InfoDialogWindow.ShowWelcome(this, resolved, anim);
                else
                    InfoDialogWindow.ShowWhatsNew(this, curVer, AppInfo.GetWhatsNew(curVer, _svc.Settings.Current.Updates), resolved, anim);
            }
            finally
            {
                _noticeOpen = false;
            }
        }, DispatcherPriority.ApplicationIdle);
    }

    private void OnDonateClick(object sender, RoutedEventArgs e) => AppInfo.OpenDonatePage();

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
