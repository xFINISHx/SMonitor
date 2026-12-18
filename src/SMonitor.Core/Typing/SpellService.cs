using System.Reflection;
using WeCantSpell.Hunspell;

namespace SMonitor.Core.Typing;

public interface ISpellChecker
{
    bool IsAvailable(string lang);
    bool Check(string lang, string word);
    IReadOnlyList<string> Suggest(string lang, string word);
}

/// <summary>Hunspell based spell checker (en_US + ru_RU dictionaries embedded in the assembly), loaded lazily.</summary>
public sealed class SpellService : ISpellChecker
{
    private readonly Dictionary<string, Lazy<WordList?>> _lists = new();
    private readonly HashSet<string> _user = new(StringComparer.OrdinalIgnoreCase);

    public SpellService()
    {
        foreach (var (lang, file) in new[] { ("en", "en_US"), ("ru", "ru_RU") })
            _lists[lang] = new Lazy<WordList?>(() => Load(file), LazyThreadSafetyMode.ExecutionAndPublication);
    }

    private static WordList? Load(string name)
    {
        try
        {
            var asm = typeof(SpellService).Assembly;
            using var aff = asm.GetManifestResourceStream($"dict.{name}.aff");
            using var dic = asm.GetManifestResourceStream($"dict.{name}.dic");
            if (aff == null || dic == null) return null;
            return WordList.CreateFromStreams(dic, aff);
        }
        catch { return null; }
    }

    /// <summary>Starts loading dictionaries on a background thread so the first correction is instant.</summary>
    public Task WarmUpAsync(IEnumerable<string> langs) => Task.Run(() =>
    {
        foreach (var l in langs) if (_lists.TryGetValue(l, out var lazy)) _ = lazy.Value;
    });

    public void SetUserWords(IEnumerable<string> words)
    {
        lock (_user) { _user.Clear(); foreach (var w in words) if (w.Length > 0) _user.Add(w); }
    }

    public bool IsAvailable(string lang) => _lists.TryGetValue(lang, out var l) && l.Value != null;

    public bool Check(string lang, string word)
    {
        if (word.Length == 0) return true;
        lock (_user) if (_user.Contains(word)) return true;
        if (!_lists.TryGetValue(lang, out var l) || l.Value is not { } wl) return true; // unknown → never "wrong"
        word = word.Replace('’', '\'');
        if (wl.Check(word)) return true;
        if (lang == "ru" && word.Contains('ё') && wl.Check(word.Replace('ё', 'е'))) return true;
        if (lang == "ru" && word.Contains('Ё') && wl.Check(word.Replace('Ё', 'Е'))) return true;
        return false;
    }

    public IReadOnlyList<string> Suggest(string lang, string word)
    {
        if (!_lists.TryGetValue(lang, out var l) || l.Value is not { } wl) return Array.Empty<string>();
        try { return wl.Suggest(word.Replace('’', '\'')).Take(8).ToList(); }
        catch { return Array.Empty<string>(); }
    }
}
