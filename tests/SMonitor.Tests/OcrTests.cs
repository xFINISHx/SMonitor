using System.Runtime.InteropServices.WindowsRuntime;
using SMonitor.Core.Clipboard;
using SMonitor.Core.Typing;
using Windows.Graphics.Imaging;
using Windows.Storage;

namespace SMonitor.Tests;

public class OcrTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "smonitor-ocr-" + Guid.NewGuid().ToString("N"));
    public OcrTests() { Directory.CreateDirectory(_dir); }
    public void Dispose() { Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools(); try { Directory.Delete(_dir, true); } catch { } }

    private static readonly Dictionary<char, string[]> Font5x7 = new()
    {
        ['H'] = new[] { "10001", "10001", "10001", "11111", "10001", "10001", "10001" },
        ['E'] = new[] { "11111", "10000", "10000", "11110", "10000", "10000", "11111" },
        ['L'] = new[] { "10000", "10000", "10000", "10000", "10000", "10000", "11111" },
        ['O'] = new[] { "01110", "10001", "10001", "10001", "10001", "10001", "01110" },
        ['W'] = new[] { "10001", "10001", "10001", "10101", "10101", "11011", "10001" },
        ['R'] = new[] { "11110", "10001", "10001", "11110", "10100", "10010", "10001" },
        ['D'] = new[] { "11110", "10001", "10001", "10001", "10001", "10001", "11110" },
        ['П'] = new[] { "11111", "10001", "10001", "10001", "10001", "10001", "10001" },
        ['Р'] = new[] { "11110", "10001", "10001", "11110", "10000", "10000", "10000" },
        ['И'] = new[] { "10001", "10001", "10011", "10101", "11001", "10001", "10001" },
        ['В'] = new[] { "11110", "10001", "10001", "11110", "10001", "10001", "11110" },
        ['Е'] = new[] { "11111", "10000", "10000", "11110", "10000", "10000", "11111" },
        ['Т'] = new[] { "11111", "00100", "00100", "00100", "00100", "00100", "00100" },
        ['М'] = new[] { "10001", "11011", "10101", "10101", "10001", "10001", "10001" },
        [' '] = new[] { "00000", "00000", "00000", "00000", "00000", "00000", "00000" },
    };

    private static async Task CreateTextPngAsync(string path, string text)
    {
        const int scale = 10;
        const int margin = 40;
        int w = margin * 2 + text.Length * 7 * scale;
        int h = margin * 2 + 7 * scale;
        var bgra = new byte[w * h * 4];
        Array.Fill<byte>(bgra, 255); // solid white background

        int cx = margin;
        foreach (char ch in text)
        {
            if (Font5x7.TryGetValue(ch, out var rows))
            {
                for (int r = 0; r < 7; r++)
                    for (int c = 0; c < 5; c++)
                        if (rows[r][c] == '1')
                            for (int dy = 0; dy < scale; dy++)
                                for (int dx = 0; dx < scale; dx++)
                                {
                                    int px = cx + c * scale + dx;
                                    int py = margin + r * scale + dy;
                                    int idx = (py * w + px) * 4;
                                    bgra[idx] = 0; bgra[idx + 1] = 0; bgra[idx + 2] = 0; bgra[idx + 3] = 255;
                                }
            }
            cx += 7 * scale;
        }

        File.WriteAllBytes(path, Array.Empty<byte>());
        var file = await StorageFile.GetFileFromPathAsync(path).AsTask();
        using var stream = await file.OpenAsync(FileAccessMode.ReadWrite).AsTask();
        var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, stream).AsTask();
        encoder.SetPixelData(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied, (uint)w, (uint)h, 96, 96, bgra);
        await encoder.FlushAsync().AsTask();
    }

    [Fact]
    public async Task Real_windows_ocr_recognizes_image_and_feeds_clip_search()
    {
        var spell = new SpellService();
        await spell.WarmUpAsync(new[] { "en", "ru" });
        var ocr = new OcrService(spell);
        if (!ocr.IsAvailable) return; // Machine has no Windows OCR language packs installed

        var imgPath = Path.Combine(_dir, "hello.png");
        await CreateTextPngAsync(imgPath, "HELLO WORLD");

        var recognized = await ocr.RecognizeAsync(imgPath);
        Assert.Contains("HELLO", recognized, StringComparison.OrdinalIgnoreCase);

        using var store = new ClipStore(_dir);
        var ls = new LayoutService(() => new[] { "en", "ru" });
        store.QueryVariants = token =>
        {
            var list = new List<string>();
            if (ls.Installed.ContainsKey("en") && ls.Installed.ContainsKey("ru"))
                list.Add(ls.ConvertText(token, "ru", "en"));
            return list;
        };

        var (stored, _) = store.Add(new ClipItem
        {
            Kind = ClipKind.Screenshot,
            ImagePath = imgPath,
            Width = 850,
            Height = 150,
            Hash = "ocr-hello",
            Source = "SnippingTool"
        });
        store.SetOcr(stored.Id, recognized);

        Assert.Single(store.Search("hello", null, false, 10));
        if (ls.Installed.ContainsKey("en") && ls.Installed.ContainsKey("ru"))
            Assert.Single(store.Search("руддщ", null, false, 10)); // typed in Russian layout still finds HELLO on image!
    }

    [Fact]
    public async Task Real_windows_ocr_reads_russian_without_latin_gibberish()
    {
        var spell = new SpellService();
        await spell.WarmUpAsync(new[] { "en", "ru" });
        var ocr = new OcrService(spell);
        if (!ocr.Languages.Any(l => l.StartsWith("ru", StringComparison.OrdinalIgnoreCase))) return;

        var imgPath = Path.Combine(_dir, "privet.png");
        await CreateTextPngAsync(imgPath, "ПРИВЕТ МИР");

        var recognized = await ocr.RecognizeAsync(imgPath);
        Assert.Contains("ПРИВЕТ", recognized, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("\n", recognized); // must NOT append a second en-US gibberish pass
        Assert.DoesNotContain("np", recognized, StringComparison.OrdinalIgnoreCase);
    }
}
