using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using SMonitor.App.Services;
using SMonitor.App.UI.Helpers;
using SMonitor.Core.Native;
using SMonitor.Core.Settings;

namespace SMonitor.App.UI;

/// <summary>Non-activating floating word completion pill displayed near the text caret.</summary>
public partial class CursorHintWindow : Window
{
    private readonly AppServices _svc;

    public CursorHintWindow(AppServices svc)
    {
        _svc = svc;
        InitializeComponent();
        ApplyTheme(ThemeMode.VistaGlass, false);
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var hwnd = new WindowInteropHelper(this).Handle;
        long ex = Win32.GetWindowLong(hwnd, Win32.GWL_EXSTYLE);
        Win32.SetWindowLong(hwnd, Win32.GWL_EXSTYLE,
            ex | Win32.WS_EX_TRANSPARENT | Win32.WS_EX_NOACTIVATE | Win32.WS_EX_TOOLWINDOW);
    }

    public void ApplyTheme(ThemeMode resolved, bool isDark)
    {
        if (resolved == ThemeMode.Ios)
        {
            RootCard.Background = new SolidColorBrush(Color.FromArgb(242, 248, 249, 252));
            RootCard.BorderBrush = new SolidColorBrush(Color.FromArgb(55, 0, 122, 255));
            PrefixText.Foreground = new SolidColorBrush(Color.FromRgb(0x52, 0x52, 0x5B));
            SuffixText.Foreground = new SolidColorBrush(Color.FromRgb(0x00, 0x7A, 0xFF));
            TabPill.Background = new SolidColorBrush(Color.FromArgb(26, 0, 122, 255));
            TabText.Foreground = new SolidColorBrush(Color.FromRgb(0x00, 0x7A, 0xFF));
        }
        else if (resolved == ThemeMode.VistaGlass)
        {
            var grad = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 1) };
            grad.GradientStops.Add(new GradientStop(Color.FromArgb(242, 0xD4, 0xEC, 0xFF), 0.0));
            grad.GradientStops.Add(new GradientStop(Color.FromArgb(242, 0xDA, 0xF5, 0xF1), 0.55));
            grad.GradientStops.Add(new GradientStop(Color.FromArgb(242, 0xE5, 0xE8, 0xFF), 1.0));
            RootCard.Background = grad;
            RootCard.BorderBrush = new SolidColorBrush(Color.FromArgb(215, 255, 255, 255));
            PrefixText.Foreground = new SolidColorBrush(Color.FromRgb(0x3B, 0x55, 0x6E));
            SuffixText.Foreground = new SolidColorBrush(Color.FromRgb(0x03, 0x69, 0xA1));
            TabPill.Background = new SolidColorBrush(Color.FromArgb(40, 2, 132, 199));
            TabText.Foreground = new SolidColorBrush(Color.FromRgb(0x03, 0x69, 0xA1));
        }
        else if (isDark)
        {
            RootCard.Background = new SolidColorBrush(Color.FromArgb(238, 26, 27, 36));
            RootCard.BorderBrush = new SolidColorBrush(Color.FromArgb(65, 255, 255, 255));
            PrefixText.Foreground = new SolidColorBrush(Color.FromRgb(0xD1, 0xD5, 0xDB));
            SuffixText.Foreground = new SolidColorBrush(Color.FromRgb(0xA5, 0xB4, 0xFC));
            TabPill.Background = new SolidColorBrush(Color.FromArgb(50, 99, 102, 241));
            TabText.Foreground = new SolidColorBrush(Color.FromRgb(0xC7, 0xD2, 0xFE));
        }
        else
        {
            RootCard.Background = new SolidColorBrush(Color.FromArgb(245, 250, 250, 254));
            RootCard.BorderBrush = new SolidColorBrush(Color.FromArgb(40, 0, 0, 0));
            PrefixText.Foreground = new SolidColorBrush(Color.FromRgb(0x4B, 0x55, 0x63));
            SuffixText.Foreground = new SolidColorBrush(Color.FromRgb(0x43, 0x38, 0xCA));
            TabPill.Background = new SolidColorBrush(Color.FromArgb(26, 79, 70, 229));
            TabText.Foreground = new SolidColorBrush(Color.FromRgb(0x43, 0x38, 0xCA));
        }
    }

    public void UpdateHint(string? prefix, string? suffix)
    {
        if (string.IsNullOrEmpty(prefix) || string.IsNullOrEmpty(suffix))
        {
            if (IsVisible) Hide();
            return;
        }

        if (!DpiHelper.TryGetCaretScreenPoint(out var anchor))
        {
            if (IsVisible) Hide();
            return;
        }

        PrefixText.Text = prefix;
        SuffixText.Text = suffix;

        UpdateLayout();
        Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        double w = DesiredSize.Width > 20 ? DesiredSize.Width : 160;
        double h = DesiredSize.Height > 16 ? DesiredSize.Height : 40;

        var layout = _svc.Monitors.GetLayout();
        var mon = layout.FromPoint(anchor.X, anchor.Y) ?? layout.Monitors.FirstOrDefault();
        if (mon != null)
        {
            var pt = DpiHelper.PositionPopup(anchor, w, h, mon, yOffsetDip: 6);
            Left = pt.X;
            Top = pt.Y;
        }

        bool wasVisible = IsVisible;
        if (!wasVisible) Show();

        RootCard.BeginAnimation(OpacityProperty, null);
        if (!wasVisible && _svc.Settings.Current.General.Animations)
            RootCard.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(110)));
        else
            RootCard.Opacity = 1;
    }
}
