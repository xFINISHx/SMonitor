using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Channels;
using System.Windows;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using SMonitor.Core.Clipboard;
using SMonitor.Core.Monitors;
using SMonitor.Core.Native;
using SMonitor.Core.Settings;

namespace SMonitor.App.Services;

/// <summary>Background OCR of newly captured images; updates the search index when text was found.</summary>
public sealed class OcrQueue : IDisposable
{
    private readonly ClipStore _store;
    private readonly OcrService _ocr;
    private readonly Channel<(long id, string path)> _channel = Channel.CreateUnbounded<(long, string)>(
        new UnboundedChannelOptions { SingleReader = true });
    private readonly CancellationTokenSource _cts = new();
    private readonly Task _worker;
    private int _disposed;

    public int Pending => _channel.Reader.CanCount ? _channel.Reader.Count : 0;

    public OcrQueue(ClipStore store, OcrService ocr)
    {
        _store = store;
        _ocr = ocr;
        _worker = Task.Run(RunAsync);
    }

    public void Enqueue(long id, string path)
    {
        if (Volatile.Read(ref _disposed) != 0) return;
        _channel.Writer.TryWrite((id, path));
    }

    private async Task RunAsync()
    {
        try
        {
            await foreach (var (id, path) in _channel.Reader.ReadAllAsync(_cts.Token).ConfigureAwait(false))
            {
                try
                {
                    var text = await _ocr.RecognizeAsync(path).ConfigureAwait(false);
                    if (!string.IsNullOrWhiteSpace(text))
                        _store.SetOcr(id, text);
                }
                catch (OperationCanceledException) when (_cts.IsCancellationRequested)
                {
                    break;
                }
                catch { /* OCR is best effort */ }
            }
        }
        catch (OperationCanceledException) { /* normal shutdown */ }
    }

    /// <summary>Re-scan images that were stored while OCR was off, or all images when forced.</summary>
    public void Backfill(bool forceAll = false)
    {
        foreach (var it in _store.Search("", new[] { ClipKind.Image, ClipKind.Screenshot }, false, 200))
            if ((forceAll || string.IsNullOrEmpty(it.Ocr)) && it.ImagePath != null)
                Enqueue(it.Id, it.ImagePath);
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        _channel.Writer.TryComplete();
        _cts.Cancel();
        try { _worker.Wait(TimeSpan.FromSeconds(1)); } catch { }
        _cts.Dispose();
    }
}

/// <summary>Watches the system clipboard and stores new content (text, images, screenshots, files) in the history.</summary>
public sealed class ClipboardWatcher
{
    private static readonly HashSet<string> ScreenshotApps = new(StringComparer.OrdinalIgnoreCase)
    {
        "ScreenClippingHost", "SnippingTool", "SnipAndSketch", "ScreenSketch", "ShareX", "Lightshot", "PicPick",
        "Greenshot", "Snagit32", "SnagitEditor", "Flameshot", "Gyazo", "Monosnap", "LightShot",
    };

    private readonly ClipStore _store;
    private readonly ClipboardSettings _s;
    private readonly OcrQueue _ocr;
    private readonly MonitorService _monitors;
    private readonly DispatcherTimer _debounce;
    private uint _ignoreSeq;
    private int _adds;

    public event Action<ClipItem>? Captured;

    public ClipboardWatcher(ClipStore store, ClipboardSettings s, OcrQueue ocr, MonitorService monitors)
    {
        _store = store; _s = s; _ocr = ocr; _monitors = monitors;
        _debounce = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(120) };
        _debounce.Tick += (_, _) => { _debounce.Stop(); _ = CaptureAsync(); };
    }

    /// <summary>Call right after we put something on the clipboard ourselves so it is not captured again.</summary>
    public void IgnoreCurrent() => _ignoreSeq = Win32.GetClipboardSequenceNumber();

    public void OnClipboardUpdated()
    {
        if (!_s.Enabled || _s.Paused) return;
        _debounce.Stop();
        _debounce.Start();
    }

    private static IDataObject? GetData()
    {
        for (int i = 0; i < 8; i++)
        {
            try { return Clipboard.GetDataObject(); }
            catch (COMException) { Thread.Sleep(35); }
            catch (ExternalException) { Thread.Sleep(35); }
        }
        return null;
    }

    private static bool Has(IDataObject d, string fmt)
    {
        try { return d.GetDataPresent(fmt, false); } catch { return false; }
    }

    private static string SourceName()
    {
        var owner = Win32.GetClipboardOwner();
        var name = owner != IntPtr.Zero ? Win32.GetProcessNameFromWindow(owner) : "";
        if (string.IsNullOrEmpty(name)) name = Win32.GetProcessNameFromWindow(Win32.GetForegroundWindow());
        return name;
    }

    private async Task CaptureAsync()
    {
        try
        {
            if (!_s.Enabled || _s.Paused) return;
            if (Win32.GetClipboardSequenceNumber() == _ignoreSeq) return;

            string source = SourceName();
            var excluded = (_s.ExcludedApps ?? "").Split(new[] { ';', ',', '\n' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (excluded.Any(e => string.Equals(e, source, StringComparison.OrdinalIgnoreCase))) return;

            var data = GetData();
            if (data == null) return;

            // Password managers and Windows itself mark sensitive data with these formats.
            if (Has(data, "ExcludeClipboardContentFromMonitorProcessing")) return;
            if (Has(data, "CanIncludeInClipboardHistory"))
            {
                try
                {
                    if (data.GetData("CanIncludeInClipboardHistory") is MemoryStream ms && ms.Length >= 4 && new BinaryReader(ms).ReadInt32() == 0) return;
                }
                catch { }
            }

            bool hasFiles = Has(data, DataFormats.FileDrop);
            bool hasText = Has(data, DataFormats.UnicodeText) || Has(data, DataFormats.Text);
            bool hasImage = Has(data, "PNG") || Has(data, DataFormats.Bitmap) || Has(data, DataFormats.Dib);
            bool screenTool = ScreenshotApps.Contains(source);

            if (hasFiles && _s.CaptureFiles) { CaptureFiles(data, source); return; }
            if (hasImage && _s.CaptureImages && (!hasText || screenTool)) { await CaptureImageAsync(data, source); return; }
            if (hasText && _s.CaptureText) { CaptureText(data, source); return; }
            if (hasImage && _s.CaptureImages) await CaptureImageAsync(data, source);
        }
        catch { /* never let clipboard trouble crash the app */ }
    }

    private void CaptureText(IDataObject data, string source)
    {
        string? text = null;
        try { text = data.GetData(DataFormats.UnicodeText, true) as string ?? data.GetData(DataFormats.Text, true) as string; } catch { }
        if (string.IsNullOrWhiteSpace(text)) return;
        if (text.Length > 1_000_000) text = text[..1_000_000];
        Store(new ClipItem { Kind = ClipKind.Text, Text = text, Source = source, Hash = ClipStore.HashOf(text) });
    }

    private void CaptureFiles(IDataObject data, string source)
    {
        string[]? files = null;
        try { files = data.GetData(DataFormats.FileDrop) as string[]; } catch { }
        if (files == null || files.Length == 0) return;
        var text = string.Join("\n", files);
        Store(new ClipItem { Kind = ClipKind.Files, Text = text, Source = source, Hash = ClipStore.HashOf("files:" + text) });
    }

    private async Task CaptureImageAsync(IDataObject data, string source)
    {
        byte[]? png = null;
        BitmapSource? bmp = null;

        try
        {
            if (Has(data, "PNG") && data.GetData("PNG", false) is MemoryStream ps)
            {
                png = ps.ToArray();
                var dec = BitmapDecoder.Create(new MemoryStream(png), BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
                bmp = dec.Frames[0];
                bmp.Freeze();
            }
        }
        catch { png = null; bmp = null; }

        if (bmp == null)
        {
            for (int i = 0; i < 5 && bmp == null; i++)
            {
                try { bmp = Clipboard.GetImage(); }
                catch (COMException) { await Task.Delay(40); }
            }
            if (bmp == null) return;
            if (bmp.CanFreeze) bmp.Freeze();
        }

        int w = bmp.PixelWidth, h = bmp.PixelHeight;
        var layout = _monitors.GetLayout();
        bool screenshot = ScreenshotApps.Contains(source)
                          || layout.Monitors.Any(m => (m.Bounds.Width == w && m.Bounds.Height == h));
        long limit = (long)Math.Max(1, _s.MaxImageMb) * 1024 * 1024;
        var dir = _store.ImagesDir;
        var frozen = bmp;

        var item = await Task.Run(() =>
        {
            var bytes = png;
            if (bytes == null)
            {
                var enc = new PngBitmapEncoder();
                enc.Frames.Add(BitmapFrame.Create(frozen));
                using var ms = new MemoryStream();
                enc.Save(ms);
                bytes = ms.ToArray();
            }
            if (bytes.Length > limit) return null;
            var hash = ClipStore.HashOf(bytes);
            var path = Path.Combine(dir, hash[..24] + ".png");
            if (!File.Exists(path)) File.WriteAllBytes(path, bytes);
            return new ClipItem
            {
                Kind = screenshot ? ClipKind.Screenshot : ClipKind.Image,
                ImagePath = path, Width = w, Height = h, Source = source, Hash = hash,
            };
        });
        if (item != null) Store(item);
    }

    private void Store(ClipItem item)
    {
        var (stored, isNew) = _store.Add(item);
        if (isNew && stored.IsImage && stored.ImagePath != null && _s.OcrEnabled) _ocr.Enqueue(stored.Id, stored.ImagePath);
        if (++_adds % 25 == 0) _ = Task.Run(() => _store.Prune(_s.MaxItems, _s.RetentionDays));
        Captured?.Invoke(stored);
    }
}

/// <summary>Puts a history item back on the clipboard (without re-capturing it).</summary>
public sealed class ClipboardWriter
{
    private readonly ClipStore _store;
    private readonly ClipboardWatcher _watcher;

    public ClipboardWriter(ClipStore store, ClipboardWatcher watcher) { _store = store; _watcher = watcher; }

    public bool Set(ClipItem item)
    {
        try
        {
            if (item.Kind == ClipKind.Text)
            {
                if (!Win32.SetClipboardTextNative(item.Text ?? "")) return false;
                _watcher.IgnoreCurrent();
                _store.Touch(item.Id);
                return true;
            }

            DataObject data = new();
            switch (item.Kind)
            {
                case ClipKind.Files:
                    var paths = new System.Collections.Specialized.StringCollection();
                    foreach (var p in (item.Text ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries)) paths.Add(p.TrimEnd('\r'));
                    data.SetFileDropList(paths);
                    break;
                default:
                    if (item.ImagePath == null || !File.Exists(item.ImagePath)) return false;
                    var bytes = File.ReadAllBytes(item.ImagePath);
                    var bmp = new BitmapImage();
                    bmp.BeginInit();
                    bmp.CacheOption = BitmapCacheOption.OnLoad;
                    bmp.StreamSource = new MemoryStream(bytes);
                    bmp.EndInit();
                    bmp.Freeze();
                    data.SetImage(bmp);
                    data.SetData("PNG", new MemoryStream(bytes)); // keeps transparency for apps that understand it
                    break;
            }

            for (int i = 0; i < 8; i++)
            {
                try
                {
                    Clipboard.SetDataObject(data, true);
                    _watcher.IgnoreCurrent();
                    _store.Touch(item.Id);
                    return true;
                }
                catch (COMException) { Thread.Sleep(40); }
            }
        }
        catch { }
        return false;
    }
}
