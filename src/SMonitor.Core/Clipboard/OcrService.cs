using SMonitor.Core.Typing;
using Windows.Globalization;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Storage;

namespace SMonitor.Core.Clipboard;

/// <summary>
/// Recognises text on images with the built-in Windows OCR (offline).
/// Prefers the Cyrillic-capable "ru" engine (which also reads Latin cleanly) and never mixes
/// Latin-only en-US gibberish onto Russian screenshots.
/// </summary>
public sealed class OcrService
{
    private readonly ISpellChecker? _spell;
    private readonly List<OcrEngine> _engines = new();
    private OcrEngine? _ruEngine;
    private OcrEngine? _enEngine;
    private bool _init;

    public OcrService(ISpellChecker? spell = null) => _spell = spell;

    public IReadOnlyList<string> Languages { get { Init(); return _engines.Select(e => e.RecognizerLanguage.LanguageTag).ToList(); } }
    public bool IsAvailable { get { Init(); return _engines.Count > 0; } }

    private void Init()
    {
        if (_init) return;
        _init = true;
        try
        {
            foreach (var tag in new[] { "ru", "en-US", "en" })
            {
                try
                {
                    var lang = new Language(tag);
                    if (!OcrEngine.IsLanguageSupported(lang)) continue;
                    var e = OcrEngine.TryCreateFromLanguage(lang);
                    if (e == null) continue;
                    if (!_engines.Any(x => x.RecognizerLanguage.LanguageTag.StartsWith(lang.LanguageTag[..2], StringComparison.OrdinalIgnoreCase)))
                    {
                        _engines.Add(e);
                        if (e.RecognizerLanguage.LanguageTag.StartsWith("ru", StringComparison.OrdinalIgnoreCase))
                            _ruEngine ??= e;
                        else if (e.RecognizerLanguage.LanguageTag.StartsWith("en", StringComparison.OrdinalIgnoreCase))
                            _enEngine ??= e;
                    }
                }
                catch { }
            }
            if (_engines.Count == 0 && OcrEngine.TryCreateFromUserProfileLanguages() is { } fallback)
                _engines.Add(fallback);
        }
        catch { }
    }

    public async Task<string> RecognizeAsync(string imagePath)
    {
        Init();
        if (_engines.Count == 0 || !File.Exists(imagePath)) return "";
        var file = await StorageFile.GetFileFromPathAsync(imagePath).AsTask().ConfigureAwait(false);
        using var stream = await file.OpenReadAsync().AsTask().ConfigureAwait(false);
        var decoder = await BitmapDecoder.CreateAsync(stream).AsTask().ConfigureAwait(false);

        uint max = OcrEngine.MaxImageDimension;
        uint w = decoder.PixelWidth, h = decoder.PixelHeight;
        var transform = new BitmapTransform();
        if (w > max || h > max)
        {
            double k = (double)max / Math.Max(w, h);
            transform.ScaledWidth = (uint)Math.Max(1, w * k);
            transform.ScaledHeight = (uint)Math.Max(1, h * k);
        }
        else if (Math.Min(w, h) < 120 && w * 2 <= max && h * 2 <= max)
        {
            // Tiny snippets: upscale so small glyphs reach ~20px height required by Windows OCR.
            transform.ScaledWidth = w * 2;
            transform.ScaledHeight = h * 2;
            transform.InterpolationMode = BitmapInterpolationMode.Fant;
        }

        using var bmp = await decoder.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied, transform,
            ExifOrientationMode.IgnoreExifOrientation, ColorManagementMode.DoNotColorManage).AsTask().ConfigureAwait(false);

        var primary = _ruEngine ?? _engines[0];
        string primaryText = await RecognizeWithAsync(primary, bmp).ConfigureAwait(false);

        if (_enEngine == null || ReferenceEquals(primary, _enEngine))
            return primaryText;

        if (!ContainsCyrillic(primaryText))
        {
            string enOnly = await RecognizeWithAsync(_enEngine, bmp).ConfigureAwait(false);
            return string.IsNullOrWhiteSpace(enOnly) ? primaryText : enOnly;
        }

        // If the ru engine produced real Cyrillic words, trust it immediately and skip en-US.
        if (HasRealRussianWord(primaryText))
            return primaryText;

        // Edge case: ru engine may have misread a stylized/pixel-art English image as Cyrillic.
        string enAlt = await RecognizeWithAsync(_enEngine, bmp).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(enAlt)) return primaryText;

        return ScoreText(enAlt, "en") > ScoreText(primaryText, "ru") ? enAlt : primaryText;
    }

    private bool HasRealRussianWord(string text)
    {
        if (_spell == null || !_spell.IsAvailable("ru")) return false;
        foreach (var token in Tokenize(text))
            if (token.Length >= 2 && token.Any(IsCyrillicChar) && _spell.Check("ru", token))
                return true;
        return false;
    }

    private int ScoreText(string text, string lang)
    {
        int score = 0;
        bool spellReady = _spell != null && _spell.IsAvailable(lang);
        foreach (var token in Tokenize(text))
        {
            if (token.Any(char.IsDigit) && token.Any(char.IsLetter)) { score -= 4; continue; }
            bool mixedInner = token.Length >= 3 && token.Skip(1).Any(char.IsUpper) && token.Any(char.IsLower);
            if (mixedInner) score -= 3;
            if (spellReady && token.Length >= 2 && _spell!.Check(lang, token)) score += 5;
        }
        return score;
    }

    private static IEnumerable<string> Tokenize(string text)
    {
        int start = -1;
        for (int i = 0; i <= text.Length; i++)
        {
            bool ok = i < text.Length && (char.IsLetterOrDigit(text[i]));
            if (ok && start < 0) start = i;
            else if (!ok && start >= 0) { yield return text[start..i]; start = -1; }
        }
    }

    private static async Task<string> RecognizeWithAsync(OcrEngine engine, SoftwareBitmap bmp)
    {
        try
        {
            var res = await engine.RecognizeAsync(bmp).AsTask().ConfigureAwait(false);
            return string.IsNullOrWhiteSpace(res.Text) ? "" : res.Text.Trim();
        }
        catch { return ""; }
    }

    private static bool IsCyrillicChar(char c) => (c >= 'А' && c <= 'я') || c == 'Ё' || c == 'ё';
    private static bool ContainsCyrillic(string s) => s.Any(IsCyrillicChar);
}
