using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;
using SMonitor.App.Services;
using SMonitor.App.UI.Helpers;
using SMonitor.Core.Monitors;
using SMonitor.Core.Native;
using SMonitor.Core.Settings;

namespace SMonitor.App.UI;

public partial class MonitorOverlayWindow : Window
{
    private readonly AppServices _svc;
    private readonly DispatcherTimer _hideTimer;
    private bool _isDark = true;

    public MonitorOverlayWindow(AppServices svc)
    {
        _svc = svc;
        InitializeComponent();
        ApplyTheme(ThemeMode.Dark, true);

        _hideTimer = new DispatcherTimer();
        _hideTimer.Tick += (_, _) => { _hideTimer.Stop(); FadeOut(); };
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
        _isDark = isDark;
        if (resolved == ThemeMode.Ios)
        {
            RootCard.Background = new SolidColorBrush(Color.FromArgb(236, 247, 247, 250));
            RootCard.BorderBrush = new SolidColorBrush(Color.FromArgb(45, 0, 122, 255));
            TitleText.Foreground = new SolidColorBrush(Color.FromRgb(0x1C, 0x1C, 0x1E));
            DetailText.Foreground = new SolidColorBrush(Color.FromRgb(0x52, 0x52, 0x5B));
            PrimaryPill.Background = new SolidColorBrush(Color.FromArgb(28, 0, 122, 255));
            PrimaryPillText.Foreground = new SolidColorBrush(Color.FromRgb(0x00, 0x7A, 0xFF));
        }
        else if (resolved == ThemeMode.VistaGlass)
        {
            var grad = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 1) };
            grad.GradientStops.Add(new GradientStop(Color.FromArgb(238, 0xD4, 0xEC, 0xFF), 0.0));
            grad.GradientStops.Add(new GradientStop(Color.FromArgb(238, 0xD8, 0xF5, 0xF1), 0.5));
            grad.GradientStops.Add(new GradientStop(Color.FromArgb(238, 0xE5, 0xE8, 0xFF), 1.0));
            RootCard.Background = grad;
            RootCard.BorderBrush = new SolidColorBrush(Color.FromArgb(215, 255, 255, 255));
            TitleText.Foreground = new SolidColorBrush(Color.FromRgb(0x12, 0x26, 0x3A));
            DetailText.Foreground = new SolidColorBrush(Color.FromRgb(0x3B, 0x55, 0x6E));
            PrimaryPill.Background = new SolidColorBrush(Color.FromArgb(42, 2, 132, 199));
            PrimaryPillText.Foreground = new SolidColorBrush(Color.FromRgb(0x03, 0x69, 0xA1));
        }
        else if (isDark)
        {
            RootCard.Background = new SolidColorBrush(Color.FromArgb(232, 24, 24, 30));
            RootCard.BorderBrush = new SolidColorBrush(Color.FromArgb(65, 255, 255, 255));
            TitleText.Foreground = Brushes.White;
            DetailText.Foreground = new SolidColorBrush(Color.FromRgb(210, 214, 224));
            PrimaryPill.Background = new SolidColorBrush(Color.FromArgb(55, 99, 102, 241));
            PrimaryPillText.Foreground = new SolidColorBrush(Color.FromRgb(165, 180, 252));
        }
        else
        {
            RootCard.Background = new SolidColorBrush(Color.FromArgb(238, 250, 250, 254));
            RootCard.BorderBrush = new SolidColorBrush(Color.FromArgb(40, 0, 0, 0));
            TitleText.Foreground = new SolidColorBrush(Color.FromRgb(24, 24, 32));
            DetailText.Foreground = new SolidColorBrush(Color.FromRgb(75, 85, 99));
            PrimaryPill.Background = new SolidColorBrush(Color.FromArgb(30, 79, 70, 229));
            PrimaryPillText.Foreground = new SolidColorBrush(Color.FromRgb(67, 56, 202));
        }
    }

    public void ShowMonitor(MonitorInfo target, MonitorLayout layout)
    {
        _hideTimer.Stop();

        IndexText.Text = target.Index.ToString();
        TitleText.Text = Services.Loc.T($"Монитор {target.Index}", $"Monitor {target.Index}");
        PrimaryPill.Visibility = target.IsPrimary ? Visibility.Visible : Visibility.Collapsed;
        int pct = (int)Math.Round(target.Dpi / 96.0 * 100);
        DetailText.Text = $"{target.Bounds.Width} × {target.Bounds.Height} • {pct}%";

        BuildMiniMap(target, layout);

        // Measure to know final size before positioning
        UpdateLayout();
        Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        double w = DesiredSize.Width > 0 ? DesiredSize.Width : 280;
        double h = DesiredSize.Height > 0 ? DesiredSize.Height : 110;

        var work = DpiHelper.ToDip(target.Work, target);
        Left = work.Left + (work.Width - w) / 2.0;
        Top = work.Bottom - h - 36;

        if (!IsVisible) Show();

        bool anim = _svc.Settings.Current.General.Animations;
        RootCard.BeginAnimation(OpacityProperty, null);
        CardScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
        CardScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
        CardSlide.BeginAnimation(TranslateTransform.YProperty, null);

        if (anim)
        {
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            var dur = TimeSpan.FromMilliseconds(170);
            RootCard.BeginAnimation(OpacityProperty, new DoubleAnimation(RootCard.Opacity < 0.2 ? 0 : RootCard.Opacity, 1, dur) { EasingFunction = ease });
            CardScale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.92, 1.0, dur) { EasingFunction = ease });
            CardScale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.92, 1.0, dur) { EasingFunction = ease });
            CardSlide.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(12, 0, dur) { EasingFunction = ease });
        }
        else
        {
            RootCard.Opacity = 1;
            CardScale.ScaleX = 1;
            CardScale.ScaleY = 1;
            CardSlide.Y = 0;
        }

        int ms = Math.Clamp(_svc.Settings.Current.Monitors.OverlayMs, 300, 5000);
        _hideTimer.Interval = TimeSpan.FromMilliseconds(ms);
        _hideTimer.Start();
    }

    private void BuildMiniMap(MonitorInfo active, MonitorLayout layout)
    {
        MiniMap.Children.Clear();
        if (layout.Count == 0)
        {
            MiniMap.Visibility = Visibility.Collapsed;
            return;
        }
        MiniMap.Visibility = Visibility.Visible;

        int minX = layout.Monitors.Min(m => m.Bounds.Left);
        int minY = layout.Monitors.Min(m => m.Bounds.Top);
        int maxX = layout.Monitors.Max(m => m.Bounds.Right);
        int maxY = layout.Monitors.Max(m => m.Bounds.Bottom);

        double totalW = Math.Max(1, maxX - minX);
        double totalH = Math.Max(1, maxY - minY);
        double maxCanvasH = 26;
        double scale = Math.Min(180.0 / totalW, maxCanvasH / totalH);

        MiniMap.Width = Math.Max(40, totalW * scale);
        MiniMap.Height = Math.Max(18, totalH * scale);

        foreach (var m in layout.Monitors)
        {
            bool isActive = m.Index == active.Index;
            var rect = new Border
            {
                Width = Math.Max(12, m.Bounds.Width * scale - 2),
                Height = Math.Max(10, m.Bounds.Height * scale - 2),
                CornerRadius = new CornerRadius(3),
                BorderThickness = new Thickness(isActive ? 1.5 : 1),
                Background = isActive
                    ? new SolidColorBrush(Color.FromRgb(99, 102, 241))
                    : new SolidColorBrush(_isDark ? Color.FromArgb(45, 255, 255, 255) : Color.FromArgb(28, 0, 0, 0)),
                BorderBrush = isActive
                    ? new SolidColorBrush(Color.FromRgb(165, 180, 252))
                    : new SolidColorBrush(_isDark ? Color.FromArgb(90, 255, 255, 255) : Color.FromArgb(70, 0, 0, 0)),
            };
            Canvas.SetLeft(rect, (m.Bounds.Left - minX) * scale + 1);
            Canvas.SetTop(rect, (m.Bounds.Top - minY) * scale + 1);
            MiniMap.Children.Add(rect);
        }
    }

    private void FadeOut()
    {
        if (!_svc.Settings.Current.General.Animations)
        {
            RootCard.Opacity = 0;
            Hide();
            return;
        }
        var anim = new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(200))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn }
        };
        anim.Completed += (_, _) =>
        {
            if (!_hideTimer.IsEnabled) Hide();
        };
        RootCard.BeginAnimation(OpacityProperty, anim);
    }
}
