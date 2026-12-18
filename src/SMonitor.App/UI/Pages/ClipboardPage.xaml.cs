using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using SMonitor.App.Services;
using SMonitor.App.UI.Helpers;
using SMonitor.Core.Clipboard;
using SMonitor.Core.Settings;

namespace SMonitor.App.UI.Pages;

public sealed class HistoryRow
{
    public ClipItem Item { get; }
    public string Title { get; }
    public string Meta { get; }
    public BitmapSource? Thumb { get; }
    public bool HasThumb => Thumb != null;

    public HistoryRow(ClipItem item)
    {
        Item = item;
        Title = item.Kind switch
        {
            ClipKind.Image => Loc.T($"Изображение {item.Width}×{item.Height}", $"Image {item.Width}×{item.Height}"),
            ClipKind.Screenshot => Loc.T($"Скриншот {item.Width}×{item.Height}", $"Screenshot {item.Width}×{item.Height}"),
            ClipKind.Files => Loc.T("Файлы: ", "Files: ") + item.Preview,
            _ => item.Preview,
        };
        Thumb = item.IsImage ? ThumbnailCache.GetThumbnail(item.ImagePath, 110) : null;
        var pin = item.Pinned ? "📌 " : "";
        var ocr = item.IsImage && !string.IsNullOrWhiteSpace(item.Ocr) ? " • OCR" : "";
        var src = string.IsNullOrWhiteSpace(item.Source) ? KindText(item.Kind) : item.Source;
        Meta = $"{pin}{src}{ocr} • {TimeFormat.Relative(item.Created)}";
    }

    public static string KindText(ClipKind k) => k switch
    {
        ClipKind.Text => Loc.T("Текст", "Text"),
        ClipKind.Image => Loc.T("Картинка", "Image"),
        ClipKind.Screenshot => Loc.T("Скриншот", "Screenshot"),
        _ => Loc.T("Файлы", "Files"),
    };
}

public partial class ClipboardPage : UserControl, IRefreshablePage
{
    private readonly AppServices _svc;
    private readonly MainWindow _win;
    private readonly DispatcherTimer _searchDebounce;
    private readonly DispatcherTimer _storeRefreshDebounce;
    private string _filter = "all";
    private bool _binding;

    public ClipboardPage(AppServices svc, MainWindow win)
    {
        _svc = svc;
        _win = win;
        InitializeComponent();
        SettingsView.DataContext = _svc.Settings.Current.Clipboard;

        _searchDebounce = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(120) };
        _searchDebounce.Tick += (_, _) => { _searchDebounce.Stop(); LoadHistory(); };

        _storeRefreshDebounce = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(150) };
        _storeRefreshDebounce.Tick += (_, _) =>
        {
            _storeRefreshDebounce.Stop();
            if (IsVisible && HistoryView.Visibility == Visibility.Visible) LoadHistory();
        };

        _svc.Store.Changed += () => Dispatcher.BeginInvoke(() =>
        {
            _storeRefreshDebounce.Stop();
            _storeRefreshDebounce.Start();
        });
        Loc.LanguageChanged += () => Dispatcher.BeginInvoke(Refresh);
    }

    public void Refresh()
    {
        _binding = true;
        var c = _svc.Settings.Current.Clipboard;
        SelectComboTag(PasteModeBox, c.PasteMode.ToString());
        SelectComboTag(PopupPosBox, c.PopupPosition.ToString());
        _binding = false;

        UpdateSliderLabels();
        OcrLangsHint.Text = _svc.Ocr.IsAvailable
            ? Loc.T($"Установлены языки Windows OCR: {string.Join(", ", _svc.Ocr.Languages)}",
                    $"Installed Windows OCR languages: {string.Join(", ", _svc.Ocr.Languages)}")
            : Loc.T("Языковые пакеты Windows OCR не обнаружены", "No Windows OCR language packs detected");

        LoadHistory();
    }

    private void UpdateSliderLabels()
    {
        if (!IsInitialized) return;
        var c = _svc.Settings.Current.Clipboard;
        if (HoldMsText != null) HoldMsText.Text = $"{c.HoldMs} " + Loc.T("мс", "ms");
        if (AutoCloseText != null) AutoCloseText.Text = $"{c.PopupAutoCloseSec} " + Loc.T("с", "s");
        if (MaxImgText != null) MaxImgText.Text = $"{c.MaxImageMb} " + Loc.T("МБ", "MB");
        if (RetentionText != null) RetentionText.Text = $"{c.RetentionDays} " + Loc.T("дн", "d");
    }

    private void OnSliderLabelsUpdate(object sender, RoutedPropertyChangedEventArgs<double> e) => UpdateSliderLabels();

    private static void SelectComboTag(ComboBox box, string tag)
    {
        foreach (ComboBoxItem item in box.Items)
            if (string.Equals(item.Tag as string, tag, StringComparison.Ordinal))
            {
                box.SelectedItem = item;
                break;
            }
    }

    private void OnTabChanged(object sender, RoutedEventArgs e)
    {
        if (HistoryView == null || SettingsView == null) return;
        bool hist = TabHistory.IsChecked == true;
        HistoryView.Visibility = hist ? Visibility.Visible : Visibility.Collapsed;
        SettingsView.Visibility = hist ? Visibility.Collapsed : Visibility.Visible;
        if (hist) LoadHistory();
    }

    private void OnFilterChanged(object sender, RoutedEventArgs e)
    {
        if (sender is RadioButton rb && rb.Tag is string tag)
        {
            _filter = tag;
            if (IsLoaded) LoadHistory();
        }
    }

    private void OnSearchChanged(object sender, TextChangedEventArgs e)
    {
        SearchHint.Visibility = string.IsNullOrEmpty(SearchBox.Text) ? Visibility.Visible : Visibility.Collapsed;
        _searchDebounce.Stop();
        _searchDebounce.Start();
    }

    private void LoadHistory()
    {
        long? prevId = (ClipList.SelectedItem as HistoryRow)?.Item.Id;

        ICollection<ClipKind>? kinds = _filter switch
        {
            "text" => new[] { ClipKind.Text, ClipKind.Files },
            "image" => new[] { ClipKind.Image },
            "screenshot" => new[] { ClipKind.Screenshot },
            _ => null,
        };
        bool pinnedOnly = _filter == "pinned";
        var items = _svc.Store.Search(SearchBox.Text ?? "", kinds, pinnedOnly, 300, 0, pinnedFirst: true);
        var rows = items.Select(i => new HistoryRow(i)).ToList();

        ClipList.ItemsSource = rows;
        CountLabel.Text = Loc.T(
            $"Показано: {rows.Count} (всего в базе: {_svc.Store.Count()})",
            $"Shown: {rows.Count} (total stored: {_svc.Store.Count()})");
        EmptyHistoryText.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        if (prevId.HasValue)
        {
            var match = rows.FirstOrDefault(r => r.Item.Id == prevId.Value);
            if (match != null) ClipList.SelectedItem = match;
        }
        if (ClipList.SelectedItem == null && rows.Count > 0)
            ClipList.SelectedIndex = 0;
        else if (rows.Count == 0)
            ShowDetail(null);
    }

    private void OnClipSelected(object sender, SelectionChangedEventArgs e)
    {
        ShowDetail((ClipList.SelectedItem as HistoryRow)?.Item);
    }

    private void ShowDetail(ClipItem? item)
    {
        if (item == null)
        {
            DetailPanel.Visibility = Visibility.Collapsed;
            NoSelectionText.Visibility = Visibility.Visible;
            DetailImage.Source = null;
            return;
        }

        NoSelectionText.Visibility = Visibility.Collapsed;
        DetailPanel.Visibility = Visibility.Visible;
        PinBtn.Content = item.Pinned ? Loc.T("Открепить", "Unpin") : Loc.T("Закрепить", "Pin");
        var kind = HistoryRow.KindText(item.Kind);
        var src = string.IsNullOrWhiteSpace(item.Source) ? kind : $"{kind} • {item.Source}";
        DetailMeta.Text = Loc.T(
            $"{src} • {item.Created.ToLocalTime():g} • Использований: {item.UseCount}",
            $"{src} • {item.Created.ToLocalTime():g} • Used: {item.UseCount}");

        if (item.IsImage)
        {
            DetailText.Visibility = Visibility.Collapsed;
            DetailImageGrid.Visibility = Visibility.Visible;
            DetailImage.Source = ThumbnailCache.GetThumbnail(item.ImagePath, 0);
            DetailOcrText.Text = string.IsNullOrWhiteSpace(item.Ocr)
                ? Loc.T("(текст не распознан или отсутствует)", "(no text detected)")
                : item.Ocr;
        }
        else
        {
            DetailImageGrid.Visibility = Visibility.Collapsed;
            DetailImage.Source = null;
            DetailText.Visibility = Visibility.Visible;
            DetailText.Text = item.Text ?? "";
        }
    }

    private ClipItem? SelectedItem => (ClipList.SelectedItem as HistoryRow)?.Item;

    private void OnCopyClick(object sender, RoutedEventArgs e)
    {
        if (SelectedItem is { } it && _svc.Writer.Set(it))
            _win.ShowToast(Loc.T("Скопировано в буфер обмена", "Copied to clipboard"));
    }

    private void OnPinClick(object sender, RoutedEventArgs e)
    {
        if (SelectedItem is { } it)
        {
            _svc.Store.SetPinned(it.Id, !it.Pinned);
            _win.ShowToast(!it.Pinned ? Loc.T("Запись закреплена", "Item pinned") : Loc.T("Запись откреплена", "Item unpinned"));
        }
    }

    private void OnDeleteClick(object sender, RoutedEventArgs e)
    {
        if (SelectedItem is { } it)
        {
            DetailImage.Source = null;
            _svc.Store.Delete(it.Id);
            _win.ShowToast(Loc.T("Запись удалена", "Item deleted"));
        }
    }

    private void OnCopyOcrClick(object sender, RoutedEventArgs e)
    {
        if (SelectedItem is { } it && !string.IsNullOrWhiteSpace(it.Ocr))
        {
            Clipboard.SetText(it.Ocr);
            _win.ShowToast(Loc.T("Текст с картинки скопирован", "OCR text copied"));
        }
    }

    private async void OnReOcrClick(object sender, RoutedEventArgs e)
    {
        if (SelectedItem is not { } it || !it.IsImage || string.IsNullOrEmpty(it.ImagePath)) return;
        DetailOcrText.Text = Loc.T("Распознавание…", "Recognizing…");
        var text = await _svc.Ocr.RecognizeAsync(it.ImagePath);
        _svc.Store.SetOcr(it.Id, text);
        DetailOcrText.Text = string.IsNullOrWhiteSpace(text) ? Loc.T("(текст не найден)", "(no text found)") : text;
        _win.ShowToast(string.IsNullOrWhiteSpace(text)
            ? Loc.T("Текст не найден", "No text found")
            : Loc.T("Текст распознан и добавлен в поиск", "Text recognized and indexed"));
    }

    private void OnClearHistory(object sender, RoutedEventArgs e)
    {
        DetailImage.Source = null;
        _svc.Store.Clear(keepPinned: true);
        _win.ShowToast(Loc.T("Незакреплённые записи очищены", "Unpinned items cleared"));
    }

    private void OnBackfillOcr(object sender, RoutedEventArgs e)
    {
        _svc.OcrQueue.Backfill(forceAll: true);
        _win.ShowToast(Loc.T("Запущена фоновая переиндексация изображений", "Background image re-indexing started"));
    }

    private void OnPasteModeChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_binding) return;
        if (PasteModeBox.SelectedItem is ComboBoxItem item && item.Tag is string tag && Enum.TryParse<PasteMode>(tag, out var m))
            _svc.Settings.Current.Clipboard.PasteMode = m;
    }

    private void OnPopupPosChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_binding) return;
        if (PopupPosBox.SelectedItem is ComboBoxItem item && item.Tag is string tag && Enum.TryParse<PopupPosition>(tag, out var p))
            _svc.Settings.Current.Clipboard.PopupPosition = p;
    }
}
