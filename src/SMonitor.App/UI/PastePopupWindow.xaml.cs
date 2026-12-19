using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using SMonitor.App.Services;
using SMonitor.App.UI.Helpers;
using SMonitor.Core.Clipboard;
using SMonitor.Core.Input;
using SMonitor.Core.Monitors;
using SMonitor.Core.Native;
using SMonitor.Core.Settings;

namespace SMonitor.App.UI;

public sealed class PopupClipRow
{
    public int Number { get; }
    public string KeyBadge => Number <= 9 ? Number.ToString() : "•";
    public ClipItem Item { get; }
    public string Title { get; }
    public string Meta { get; }
    public BitmapSource? Thumb { get; }
    public bool HasThumb => Thumb != null;
    public string OcrSnippet { get; }
    public bool HasOcr => !string.IsNullOrEmpty(OcrSnippet);

    public PopupClipRow(int index1, ClipItem item)
    {
        Number = index1;
        Item = item;
        Title = item.Kind switch
        {
            ClipKind.Image => Loc.T($"Изображение {item.Width}×{item.Height}", $"Image {item.Width}×{item.Height}"),
            ClipKind.Screenshot => Loc.T($"Скриншот {item.Width}×{item.Height}", $"Screenshot {item.Width}×{item.Height}"),
            ClipKind.Files => Loc.T("Файлы: ", "Files: ") + item.Preview,
            _ => item.Preview,
        };
        Thumb = item.IsImage ? ThumbnailCache.GetThumbnail(item.ImagePath, 140) : null;
        if (item.IsImage && !string.IsNullOrWhiteSpace(item.Ocr))
        {
            var flat = string.Join(" ", item.Ocr.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)).Trim();
            OcrSnippet = flat.Length > 80 ? "OCR: " + flat[..80] + "…" : "OCR: " + flat;
        }
        else OcrSnippet = "";

        var pin = item.Pinned ? "📌 " : "";
        var src = string.IsNullOrWhiteSpace(item.Source) ? Pages.HistoryRow.KindText(item.Kind) : item.Source;
        Meta = $"{pin}{src} • {TimeFormat.Relative(item.Created)}";
    }
}

public partial class PastePopupWindow : Window
{
    private readonly AppServices _svc;
    private readonly DispatcherTimer _autoClose;
    private readonly DispatcherTimer _searchDebounce;
    private IntPtr _targetHwnd;
    private bool _closingApp;
    private bool _isPasting;

    public PastePopupWindow(AppServices svc)
    {
        _svc = svc;
        InitializeComponent();
        ApplyTheme(ThemeMode.Dark, true);

        _autoClose = new DispatcherTimer();
        _autoClose.Tick += (_, _) => ClosePopup();

        _searchDebounce = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(90) };
        _searchDebounce.Tick += (_, _) => { _searchDebounce.Stop(); RefreshItems(); };

        Deactivated += (_, _) => { if (!_isPasting) ClosePopup(); };
        PreviewMouseMove += (_, _) => ResetAutoClose();
        PreviewKeyDown += OnWindowPreviewKeyDown;
    }

    public void ApplyTheme(ThemeMode resolved, bool isDark)
    {
        if (resolved == ThemeMode.Ios)
        {
            RootCard.Background = new SolidColorBrush(Color.FromArgb(240, 247, 247, 250));
            RootCard.BorderBrush = new SolidColorBrush(Color.FromArgb(40, 0, 122, 255));
            HeaderBar.BorderBrush = new SolidColorBrush(Color.FromArgb(24, 0, 0, 0));
            FooterBar.BorderBrush = new SolidColorBrush(Color.FromArgb(20, 0, 0, 0));
            var iosText = new SolidColorBrush(Color.FromRgb(0x1C, 0x1C, 0x1E));
            Foreground = iosText;
            SearchBox.Foreground = iosText;
            SearchBox.CaretBrush = new SolidColorBrush(Color.FromRgb(0x00, 0x7A, 0xFF));
        }
        else if (resolved == ThemeMode.VistaGlass)
        {
            var grad = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 1) };
            grad.GradientStops.Add(new GradientStop(Color.FromArgb(242, 0xD4, 0xEC, 0xFF), 0.0));
            grad.GradientStops.Add(new GradientStop(Color.FromArgb(242, 0xD8, 0xF5, 0xF1), 0.5));
            grad.GradientStops.Add(new GradientStop(Color.FromArgb(242, 0xE5, 0xE8, 0xFF), 1.0));
            RootCard.Background = grad;
            RootCard.BorderBrush = new SolidColorBrush(Color.FromArgb(215, 255, 255, 255));
            HeaderBar.BorderBrush = new SolidColorBrush(Color.FromArgb(140, 255, 255, 255));
            FooterBar.BorderBrush = new SolidColorBrush(Color.FromArgb(120, 255, 255, 255));
            var vistaText = new SolidColorBrush(Color.FromRgb(0x12, 0x26, 0x3A));
            Foreground = vistaText;
            SearchBox.Foreground = vistaText;
            SearchBox.CaretBrush = new SolidColorBrush(Color.FromRgb(0x02, 0x84, 0xC7));
        }
        else if (isDark)
        {
            RootCard.Background = new SolidColorBrush(Color.FromArgb(242, 26, 26, 33));
            RootCard.BorderBrush = new SolidColorBrush(Color.FromArgb(65, 255, 255, 255));
            HeaderBar.BorderBrush = new SolidColorBrush(Color.FromArgb(30, 255, 255, 255));
            FooterBar.BorderBrush = new SolidColorBrush(Color.FromArgb(25, 255, 255, 255));
            Foreground = Brushes.White;
            SearchBox.Foreground = Brushes.White;
            SearchBox.CaretBrush = Brushes.White;
        }
        else
        {
            RootCard.Background = new SolidColorBrush(Color.FromArgb(246, 250, 250, 254));
            RootCard.BorderBrush = new SolidColorBrush(Color.FromArgb(40, 0, 0, 0));
            HeaderBar.BorderBrush = new SolidColorBrush(Color.FromArgb(24, 0, 0, 0));
            FooterBar.BorderBrush = new SolidColorBrush(Color.FromArgb(20, 0, 0, 0));
            var darkText = new SolidColorBrush(Color.FromRgb(24, 24, 32));
            Foreground = darkText;
            SearchBox.Foreground = darkText;
            SearchBox.CaretBrush = darkText;
        }
    }

    public void ShowPopup()
    {
        var fg = Win32.GetForegroundWindow();
        var myHwnd = new WindowInteropHelper(this).Handle;
        if (fg != IntPtr.Zero && fg != myHwnd)
            _targetHwnd = fg;

        SearchBox.Text = "";
        SearchPlaceholder.Visibility = Visibility.Visible;
        RefreshItems();

        // Determine target monitor & position
        var layout = _svc.Monitors.GetLayout();
        var posMode = _svc.Settings.Current.Clipboard.PopupPosition;
        POINT anchor;
        if (posMode == PopupPosition.Caret)
            anchor = DpiHelper.GetCaretOrCursorScreenPoint();
        else
            Win32.GetCursorPos(out anchor);

        var targetMon = layout.FromPoint(anchor.X, anchor.Y) ?? layout.Monitors.FirstOrDefault();

        UpdateLayout();
        Measure(new Size(Width, 600));
        double estW = Width;
        double estH = Math.Min(500, DesiredSize.Height > 60 ? DesiredSize.Height : 360);

        if (targetMon != null)
        {
            if (posMode == PopupPosition.ScreenCenter)
            {
                var work = DpiHelper.ToDip(targetMon.Work, targetMon);
                Left = work.Left + (work.Width - estW) / 2.0;
                Top = work.Top + (work.Height - estH) / 2.0;
            }
            else
            {
                var pt = DpiHelper.PositionPopup(anchor, estW, estH, targetMon);
                Left = pt.X;
                Top = pt.Y;
            }
        }

        Show();
        Activate();
        MonitorService.ForceForeground(new WindowInteropHelper(this).Handle, allowAltHack: false);

        if (_svc.Settings.Current.General.Animations)
        {
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            var dur = TimeSpan.FromMilliseconds(160);
            RootCard.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, dur) { EasingFunction = ease });
            CardScale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.94, 1.0, dur) { EasingFunction = ease });
            CardScale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.94, 1.0, dur) { EasingFunction = ease });
            CardSlide.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(10, 0, dur) { EasingFunction = ease });
        }
        else
        {
            RootCard.Opacity = 1;
            CardScale.ScaleX = 1;
            CardScale.ScaleY = 1;
            CardSlide.Y = 0;
        }

        SearchBox.Focus();
        ResetAutoClose();
    }

    private void RefreshItems()
    {
        int limit = Math.Clamp(_svc.Settings.Current.Clipboard.PopupItems, 3, 15);
        var q = SearchBox.Text ?? "";
        var items = _svc.Store.Search(q, null, false, limit, 0, pinnedFirst: string.IsNullOrWhiteSpace(q));
        var rows = items.Select((it, i) => new PopupClipRow(i + 1, it)).ToList();
        ItemsList.ItemsSource = rows;
        EmptyText.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        ItemsList.Visibility = rows.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        if (rows.Count > 0) ItemsList.SelectedIndex = 0;
    }

    private void ResetAutoClose()
    {
        _autoClose.Stop();
        int sec = _svc.Settings.Current.Clipboard.PopupAutoCloseSec;
        if (sec > 0 && IsVisible)
        {
            _autoClose.Interval = TimeSpan.FromSeconds(Math.Clamp(sec, 3, 120));
            _autoClose.Start();
        }
    }

    public void ClosePopup()
    {
        _autoClose.Stop();
        _searchDebounce.Stop();
        if (IsVisible) Hide();
        _svc.PasteHold.PopupClosed();
    }

    private async Task PasteRowAsync(PopupClipRow? row)
    {
        if (row == null || _isPasting) { if (!_isPasting) ClosePopup(); return; }
        _isPasting = true;
        try
        {
            var target = _targetHwnd;
            ClosePopup();

            // Exit WPF's input handler cleanly before touching clipboard & focus.
            await Task.Delay(30);
            bool ok = _svc.Writer.Set(row.Item);
            if (!ok || target == IntPtr.Zero || !Win32.IsWindow(target)) return;

            // If user just pressed a hotkey with Alt/Win, wait briefly for release so Ctrl+V isn't mangled.
            for (int i = 0; i < 14; i++)
            {
                if (!InputSender.IsDown(Win32.VK_MENU) &&
                    !InputSender.IsDown(Win32.VK_LWIN) &&
                    !InputSender.IsDown(Win32.VK_RWIN))
                    break;
                await Task.Delay(15);
            }

            MonitorService.ForceForeground(target, allowAltHack: false);
            for (int i = 0; i < 18; i++)
            {
                if (Win32.GetForegroundWindow() == target) break;
                await Task.Delay(15);
                MonitorService.ForceForeground(target, allowAltHack: false);
            }

            await Task.Delay(45);
            InputSender.PasteChord();
        }
        finally
        {
            _isPasting = false;
        }
    }

    private void OnSearchChanged(object sender, TextChangedEventArgs e)
    {
        SearchPlaceholder.Visibility = string.IsNullOrEmpty(SearchBox.Text) ? Visibility.Visible : Visibility.Collapsed;
        _searchDebounce.Stop();
        _searchDebounce.Start();
        ResetAutoClose();
    }

    private void OnWindowPreviewKeyDown(object sender, KeyEventArgs e)
    {
        ResetAutoClose();
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            ClosePopup();
            return;
        }
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            _ = PasteRowAsync(ItemsList.SelectedItem as PopupClipRow);
            return;
        }

        // Quick number paste: 1..9 when search box is empty, or Alt+1..9 anytime
        int num = NumberFromKey(e.Key == Key.System ? e.SystemKey : e.Key);
        if (num >= 1 && num <= 9 && (string.IsNullOrEmpty(SearchBox.Text) || Keyboard.Modifiers.HasFlag(ModifierKeys.Alt)))
        {
            if (ItemsList.ItemsSource is List<PopupClipRow> rows && num <= rows.Count)
            {
                e.Handled = true;
                _ = PasteRowAsync(rows[num - 1]);
            }
        }
    }

    private void OnSearchKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Down && ItemsList.Items.Count > 0)
        {
            e.Handled = true;
            ItemsList.SelectedIndex = Math.Min(ItemsList.Items.Count - 1, Math.Max(0, ItemsList.SelectedIndex + 1));
            ItemsList.ScrollIntoView(ItemsList.SelectedItem);
        }
        else if (e.Key == Key.Up && ItemsList.Items.Count > 0)
        {
            e.Handled = true;
            ItemsList.SelectedIndex = Math.Max(0, ItemsList.SelectedIndex - 1);
            ItemsList.ScrollIntoView(ItemsList.SelectedItem);
        }
    }

    private void OnListKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            _ = PasteRowAsync(ItemsList.SelectedItem as PopupClipRow);
        }
    }

    private void OnItemClick(object sender, MouseButtonEventArgs e)
    {
        var dep = e.OriginalSource as DependencyObject;
        while (dep != null && dep is not ListBoxItem)
            dep = VisualTreeHelper.GetParent(dep);
        if (dep is ListBoxItem lbi && lbi.DataContext is PopupClipRow row)
        {
            e.Handled = true;
            _ = PasteRowAsync(row);
        }
    }

    private void OnOpenHistoryClick(object sender, RoutedEventArgs e)
    {
        ClosePopup();
        _svc.Commands.ShowHistory();
    }

    private static int NumberFromKey(Key k) => k switch
    {
        >= Key.D1 and <= Key.D9 => k - Key.D0,
        >= Key.NumPad1 and <= Key.NumPad9 => k - Key.NumPad0,
        _ => 0,
    };

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!_closingApp)
        {
            e.Cancel = true;
            ClosePopup();
            return;
        }
        base.OnClosing(e);
    }

    public void ForceClose() { _closingApp = true; Close(); }
}
