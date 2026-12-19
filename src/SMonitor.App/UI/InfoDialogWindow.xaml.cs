using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using SMonitor.App.Services;
using SMonitor.Core.Settings;
using Wpf.Ui.Controls;

namespace SMonitor.App.UI;

public partial class InfoDialogWindow : Window
{
    private Action? _primaryAction;
    private Action? _secondaryAction;
    private readonly bool _animations;

    private InfoDialogWindow(Window? owner, ThemeMode resolvedTheme, bool animations)
    {
        _animations = animations;
        InitializeComponent();

        if (owner != null && owner.IsVisible)
        {
            Owner = owner;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
        }
        else
        {
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
        }

        ApplyTheme(resolvedTheme);
        Loaded += OnLoaded;
    }

    public static void ShowWelcome(Window? owner, ThemeMode resolvedTheme, bool animations)
    {
        var win = new InfoDialogWindow(owner, resolvedTheme, animations);
        win.BadgeText.Text = $"SMonitor v{UpdateService.CurrentVersion} • {AppInfo.Author}";
        win.TitleText.Text = Loc.T("Добро пожаловать в SMonitor!", "Welcome to SMonitor!");
        win.BodyText.Text = Loc.T(
            "Это приложение абсолютно бесплатное — его сделал FINISH. Если SMonitor оказался вам полезен, вы можете по желанию поддержать автора донатом. Спасибо!",
            "This application is completely free and made by FINISH. If you find SMonitor useful, you can optionally support the author with a donation. Thank you!");
        win.BodyText.Visibility = Visibility.Visible;

        win.PrimaryBtn.Content = BuildHeartLabel(Loc.T("Поддержать автора", "Support Author"), Brushes.White);
        win.PrimaryBtn.Background = new SolidColorBrush(Color.FromRgb(0xE1, 0x1D, 0x48));
        win.PrimaryBtn.BorderBrush = new SolidColorBrush(Color.FromRgb(0xF4, 0x3F, 0x5E));
        win.PrimaryBtn.Foreground = Brushes.White;
        win._primaryAction = () =>
        {
            AppInfo.OpenDonatePage();
            win.Close();
        };

        win.SecondaryBtn.Content = Loc.T("Начать работу", "Get Started");
        win._secondaryAction = win.Close;

        win.Show();
        win.Activate();
    }

    public static void ShowWhatsNew(Window? owner, string version, string notes, ThemeMode resolvedTheme, bool animations)
    {
        var win = new InfoDialogWindow(owner, resolvedTheme, animations);
        win.BadgeText.Text = $"v{version} • {AppInfo.Author}";
        win.SubtitleText.Text = Loc.T("Приложение обновлено до новой версии", "The application has been updated to a new version");
        win.SubtitleText.Visibility = Visibility.Visible;
        win.TitleText.Text = Loc.T($"Что нового в SMonitor v{version}", $"What's New in SMonitor v{version}");
        win.NotesText.Text = notes;
        win.NotesCard.Visibility = Visibility.Visible;

        var heartTextBrush = resolvedTheme == ThemeMode.Dark
            ? new SolidColorBrush(Color.FromRgb(0xFB, 0x71, 0x85))
            : new SolidColorBrush(Color.FromRgb(0xBE, 0x12, 0x3C));
        win.PrimaryBtn.Content = BuildHeartLabel(Loc.T("Поддержать автора", "Support Author"), heartTextBrush);
        win.PrimaryBtn.Background = resolvedTheme == ThemeMode.Dark
            ? new SolidColorBrush(Color.FromArgb(44, 244, 63, 94))
            : new SolidColorBrush(Color.FromArgb(26, 244, 63, 94));
        win.PrimaryBtn.BorderBrush = new SolidColorBrush(Color.FromArgb(95, 244, 63, 94));
        win.PrimaryBtn.Foreground = heartTextBrush;
        win._primaryAction = AppInfo.OpenDonatePage;

        win.SecondaryBtn.Content = Loc.T("Отлично!", "Got it!");
        var accent = resolvedTheme switch
        {
            ThemeMode.Ios => Color.FromRgb(0x00, 0x7A, 0xFF),
            ThemeMode.VistaGlass => Color.FromRgb(0x02, 0x84, 0xC7),
            _ => Color.FromRgb(0x63, 0x66, 0xF1),
        };
        win.SecondaryBtn.Background = new SolidColorBrush(accent);
        win.SecondaryBtn.BorderBrush = new SolidColorBrush(accent);
        win.SecondaryBtn.Foreground = Brushes.White;
        win._secondaryAction = win.Close;

        win.Show();
        win.Activate();
    }

    private static StackPanel BuildHeartLabel(string text, Brush fg)
    {
        var sp = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        sp.Children.Add(new SymbolIcon
        {
            Symbol = SymbolRegular.Heart24,
            Filled = true,
            FontSize = 15,
            Foreground = fg,
            Margin = new Thickness(0, 0, 7, 0),
        });
        sp.Children.Add(new System.Windows.Controls.TextBlock
        {
            Text = text,
            Foreground = fg,
            VerticalAlignment = VerticalAlignment.Center,
        });
        return sp;
    }

    private void ApplyTheme(ThemeMode resolved)
    {
        switch (resolved)
        {
            case ThemeMode.Ios:
                RootCard.Background = new SolidColorBrush(Color.FromArgb(245, 248, 249, 252));
                RootCard.BorderBrush = new SolidColorBrush(Color.FromArgb(35, 0, 0, 0));
                VersionBadge.Background = new SolidColorBrush(Color.FromArgb(26, 0, 122, 255));
                BadgeText.Foreground = new SolidColorBrush(Color.FromRgb(0x00, 0x7A, 0xFF));
                SetTextColors(Color.FromRgb(0x1C, 0x1C, 0x1E), Color.FromRgb(0x52, 0x52, 0x5B));
                NotesCard.Background = new SolidColorBrush(Color.FromArgb(230, 255, 255, 255));
                NotesCard.BorderBrush = new SolidColorBrush(Color.FromArgb(26, 0, 0, 0));
                SetNeutralSecondary(Color.FromArgb(230, 234, 236, 242), Color.FromArgb(30, 0, 0, 0), Color.FromRgb(0x1C, 0x1C, 0x1E));
                break;

            case ThemeMode.VistaGlass:
                var vistaGrad = new LinearGradientBrush
                {
                    StartPoint = new Point(0, 0),
                    EndPoint = new Point(1, 1),
                };
                vistaGrad.GradientStops.Add(new GradientStop(Color.FromArgb(242, 0xD4, 0xEC, 0xFF), 0.0));
                vistaGrad.GradientStops.Add(new GradientStop(Color.FromArgb(242, 0xD6, 0xF4, 0xF2), 0.4));
                vistaGrad.GradientStops.Add(new GradientStop(Color.FromArgb(242, 0xE2, 0xF6, 0xE9), 0.72));
                vistaGrad.GradientStops.Add(new GradientStop(Color.FromArgb(242, 0xE5, 0xE7, 0xFF), 1.0));
                RootCard.Background = vistaGrad;
                RootCard.BorderBrush = new SolidColorBrush(Color.FromArgb(205, 255, 255, 255));
                VersionBadge.Background = new SolidColorBrush(Color.FromArgb(38, 2, 132, 199));
                BadgeText.Foreground = new SolidColorBrush(Color.FromRgb(0x03, 0x69, 0xA1));
                SetTextColors(Color.FromRgb(0x12, 0x26, 0x3A), Color.FromRgb(0x3B, 0x55, 0x6E));
                NotesCard.Background = new SolidColorBrush(Color.FromArgb(180, 255, 255, 255));
                NotesCard.BorderBrush = new SolidColorBrush(Color.FromArgb(190, 255, 255, 255));
                SetNeutralSecondary(Color.FromArgb(185, 255, 255, 255), Color.FromArgb(190, 255, 255, 255), Color.FromRgb(0x12, 0x26, 0x3A));
                break;

            case ThemeMode.Light:
                RootCard.Background = new SolidColorBrush(Color.FromArgb(250, 250, 250, 254));
                RootCard.BorderBrush = new SolidColorBrush(Color.FromArgb(34, 0, 0, 0));
                VersionBadge.Background = new SolidColorBrush(Color.FromArgb(28, 79, 70, 229));
                BadgeText.Foreground = new SolidColorBrush(Color.FromRgb(0x43, 0x38, 0xCA));
                SetTextColors(Color.FromRgb(0x18, 0x18, 0x20), Color.FromRgb(0x4B, 0x55, 0x63));
                NotesCard.Background = new SolidColorBrush(Color.FromArgb(255, 244, 245, 250));
                NotesCard.BorderBrush = new SolidColorBrush(Color.FromArgb(26, 0, 0, 0));
                SetNeutralSecondary(Color.FromRgb(0xEC, 0xED, 0xF3), Color.FromArgb(34, 0, 0, 0), Color.FromRgb(0x18, 0x18, 0x20));
                break;

            default: // Dark
                RootCard.Background = new SolidColorBrush(Color.FromArgb(246, 26, 27, 36));
                RootCard.BorderBrush = new SolidColorBrush(Color.FromArgb(55, 255, 255, 255));
                VersionBadge.Background = new SolidColorBrush(Color.FromArgb(50, 99, 102, 241));
                BadgeText.Foreground = new SolidColorBrush(Color.FromRgb(0xC7, 0xD2, 0xFE));
                SetTextColors(Colors.White, Color.FromRgb(0xD1, 0xD5, 0xDB));
                NotesCard.Background = new SolidColorBrush(Color.FromArgb(18, 255, 255, 255));
                NotesCard.BorderBrush = new SolidColorBrush(Color.FromArgb(38, 255, 255, 255));
                SetNeutralSecondary(Color.FromArgb(34, 255, 255, 255), Color.FromArgb(48, 255, 255, 255), Colors.White);
                break;
        }
    }

    private void SetTextColors(Color primary, Color secondary)
    {
        var p = new SolidColorBrush(primary);
        var s = new SolidColorBrush(secondary);
        TitleText.Foreground = p;
        BodyText.Foreground = s;
        NotesText.Foreground = p;
        SubtitleText.Foreground = s;
        CloseIconBtn.Foreground = s;
    }

    private void SetNeutralSecondary(Color bg, Color border, Color fg)
    {
        SecondaryBtn.Background = new SolidColorBrush(bg);
        SecondaryBtn.BorderBrush = new SolidColorBrush(border);
        SecondaryBtn.Foreground = new SolidColorBrush(fg);
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (!_animations) return;
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        var dur = TimeSpan.FromMilliseconds(200);
        RootCard.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, dur) { EasingFunction = ease });
        CardScale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.94, 1.0, dur) { EasingFunction = ease });
        CardScale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.94, 1.0, dur) { EasingFunction = ease });
        CardSlide.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(14, 0, dur) { EasingFunction = ease });
    }

    private void OnHeaderMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Left)
        {
            try { DragMove(); } catch { }
        }
    }

    private void OnPrimaryClick(object sender, RoutedEventArgs e) => _primaryAction?.Invoke();
    private void OnSecondaryClick(object sender, RoutedEventArgs e) => _secondaryAction?.Invoke();
    private void OnCloseClick(object sender, RoutedEventArgs e) => Close();
}
