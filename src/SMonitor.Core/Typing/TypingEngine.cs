using SMonitor.Core.Settings;

namespace SMonitor.Core.Typing;

public enum CorrectionKind { Layout, Typo, Manual, Undo }

/// <param name="Backspaces">How many characters to delete before the caret.</param>
/// <param name="Text">What to type afterwards.</param>
/// <param name="SwitchToLang">Switch the keyboard layout to this language afterwards (null = keep).</param>
public sealed record Correction(CorrectionKind Kind, int Backspaces, string Text, string? SwitchToLang, string Original, string Replacement);

/// <summary>
/// Pure typing-correction logic: tracks the word being typed and decides on corrections
/// (wrong keyboard layout / typos). No Win32 side effects – fully unit-testable.
/// </summary>
public sealed class TypingEngine
{
    private sealed record LineItem(string Text, IReadOnlyList<TypedKey>? Keys);
    private sealed record LastFix(Correction Fix, string Boundary, string OriginalLang);

    private readonly ILayoutProvider _layouts;
    private readonly ISpellChecker _spell;
    private readonly TypingSettings _s;

    private List<TypedKey> _token = new();
    private readonly List<LineItem> _line = new();
    private (IReadOnlyList<TypedKey> Keys, string Boundary)? _lastToken;
    private LastFix? _last;
    private bool _sentenceStart;
    private HashSet<string> _ignored = new(StringComparer.OrdinalIgnoreCase);
    private string _ignoredSource = "\0";

    public event Action<string>? IgnoreRequested;

    public TypingEngine(ILayoutProvider layouts, ISpellChecker spell, TypingSettings settings)
    {
        _layouts = layouts; _spell = spell; _s = settings;
    }

    public bool CanUndo => _last != null;
    public bool HasToken => _token.Count > 0;

    /// <summary>After a layout switch the keys already typed of the next word belong to the new layout.</summary>
    public void RetagToken(string lang) => _token = _token.Select(k => k with { Lang = lang }).ToList();

    // ---------------------------------------------------------------- state tracking

    public void Reset()
    {
        _token = new();
        _line.Clear();
        _lastToken = null;
        _last = null;
    }

    public void OnEnter() { Reset(); _sentenceStart = true; }

    public void OnKey(TypedKey k)
    {
        _last = null;
        _lastToken = null;
        if (_token.Count > 0 && _token[0].Lang != k.Lang) _token = new(); // layout changed mid-word
        _token.Add(k);
    }

    public void OnBackspace()
    {
        _last = null;
        _lastToken = null;
        if (_token.Count > 0) _token.RemoveAt(_token.Count - 1);
        else _line.Clear();
        // line history can no longer be trusted precisely
        if (_line.Count > 0 && _token.Count == 0) _line.Clear();
    }

    /// <summary>Space was typed. Returns a correction for the word that has just been completed.</summary>
    public Correction? OnSpace()
    {
        var tok = _token;
        _token = new();
        _last = null;
        _lastToken = null;
        if (tok.Count == 0)
        {
            AddLine(" ", null);
            return null;
        }

        string typed = Typed(tok, tok[0].Lang) ?? "";
        Correction? fix = _s.Enabled ? Evaluate(tok, typed) : null;

        if (fix != null)
        {
            AddLine(fix.Replacement, null);
            AddLine(" ", null);
            _last = new LastFix(fix, " ", tok[0].Lang);
            _sentenceStart = EndsSentence(fix.Replacement);
        }
        else
        {
            AddLine(typed, tok);
            AddLine(" ", null);
            _lastToken = (tok, " ");
            _sentenceStart = EndsSentence(typed);
        }
        return fix;
    }

    private static bool EndsSentence(string w) => w.Length > 0 && w[^1] is '.' or '!' or '?';

    private void AddLine(string text, IReadOnlyList<TypedKey>? keys)
    {
        _line.Add(new LineItem(text, keys));
        int total = _line.Sum(i => i.Text.Length);
        while (total > 300 && _line.Count > 0) { total -= _line[0].Text.Length; _line.RemoveAt(0); }
    }

    // ---------------------------------------------------------------- manual commands

    private string? NextLang(string current)
    {
        var langs = _layouts.EnabledLangs;
        if (langs.Count < 2) return null;
        int i = langs.ToList().IndexOf(current);
        return langs[(i + 1) % langs.Count];
    }

    public string? Render(IReadOnlyList<TypedKey> keys, string lang) => Convert(keys, lang);

    private string? Convert(IReadOnlyList<TypedKey> keys, string lang)
    {
        var parts = new List<string>();
        foreach (var k in keys)
        {
            var c = _layouts.Translate(k, lang);
            if (c == null) return null;
            parts.Add(c);
        }
        return string.Concat(parts);
    }

    public Correction? ConvertLastWord()
    {
        if (_token.Count > 0)
        {
            var from = _token[0].Lang;
            var to = NextLang(from);
            var typed = Typed(_token, from);
            var conv = to == null ? null : Convert(_token, to);
            if (to == null || typed == null || conv == null) return null;
            _token = _token.Select(k => k with { Lang = to }).ToList();
            return new Correction(CorrectionKind.Manual, typed.Length, conv, to, typed, conv);
        }
        if (_lastToken is { } lt)
        {
            var from = lt.Keys[0].Lang;
            var to = NextLang(from);
            var typed = Typed(lt.Keys, from);
            var conv = to == null ? null : Convert(lt.Keys, to);
            if (to == null || typed == null || conv == null) return null;
            Reset();
            return new Correction(CorrectionKind.Manual, typed.Length + lt.Boundary.Length, conv + lt.Boundary, to, typed, conv);
        }
        return null;
    }

    public Correction? ConvertLine()
    {
        var items = new List<LineItem>(_line);
        if (_token.Count > 0) items.Add(new LineItem(Typed(_token, _token[0].Lang) ?? "", _token));
        var firstKeys = items.Select(i => i.Keys).FirstOrDefault(k => k is { Count: > 0 });
        if (firstKeys == null) return null;
        var from = firstKeys[0].Lang;
        var to = NextLang(from);
        if (to == null) return null;

        string original = string.Concat(items.Select(i => i.Text));
        var sb = new System.Text.StringBuilder();
        foreach (var it in items)
        {
            if (it.Keys is { Count: > 0 } keys && keys[0].Lang == from) sb.Append(Convert(keys, to) ?? it.Text);
            else sb.Append(it.Text);
        }
        var result = sb.ToString();
        if (result == original) return null;
        Reset();
        return new Correction(CorrectionKind.Manual, original.Length, result, to, original, result);
    }

    public Correction? Undo()
    {
        if (_last is not { } l) return null;
        _last = null;
        var fix = l.Fix;
        IgnoreRequested?.Invoke(fix.Original.Trim());
        Reset();
        return new Correction(CorrectionKind.Undo, fix.Replacement.Length + l.Boundary.Length, fix.Original,
            fix.Kind == CorrectionKind.Layout ? l.OriginalLang : null, fix.Replacement, fix.Original);
    }

    // ---------------------------------------------------------------- decision logic

    private string? Typed(IReadOnlyList<TypedKey> keys, string lang) => Convert(keys, lang);

    private bool IsIgnored(string typed)
    {
        if (!ReferenceEquals(_ignoredSource, _s.IgnoredWords))
        {
            _ignoredSource = _s.IgnoredWords;
            _ignored = new HashSet<string>(
                (_s.IgnoredWords ?? "").Split(new[] { ';', '\n', ',' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
                StringComparer.OrdinalIgnoreCase);
        }
        return _ignored.Contains(typed);
    }

    private static readonly char[] Forbidden = "@\\_#$%^&*=+|~".ToCharArray();

    private static bool ShouldSkip(string typed) =>
        typed.Any(char.IsDigit) || typed.IndexOfAny(Forbidden) >= 0 || typed.Contains("://") || typed.Contains("..");

    /// <summary>Strips leading/trailing non-letters (punctuation typed together with the word).</summary>
    public static string Core(string s)
    {
        int a = 0, b = s.Length;
        while (a < b && !char.IsLetter(s[a])) a++;
        while (b > a && !char.IsLetter(s[b - 1]) && s[b - 1] != '\'') b--;
        while (b > a && s[b - 1] == '\'') b--;
        return s[a..b];
    }

    private static bool HasInnerUpper(string core)
    {
        for (int i = 1; i < core.Length; i++)
            if (char.IsUpper(core[i]) && !core.All(char.IsUpper)) return true;
        return false;
    }

    private bool Known(string lang, string core)
    {
        if (core.Contains('-'))
        {
            return core.Split('-', StringSplitOptions.RemoveEmptyEntries)
                       .All(p => p.Length <= 1 || _spell.Check(lang, p));
        }
        return _spell.Check(lang, core);
    }

    private Correction? Evaluate(IReadOnlyList<TypedKey> tok, string typed)
    {
        string lang = tok[0].Lang;
        if (tok.Any(k => k.Lang != lang || k.Literal != null)) return null;
        var langs = _layouts.EnabledLangs;
        if (!langs.Contains(lang) || !_spell.IsAvailable(lang)) return null;
        if (typed.Length == 0 || IsIgnored(typed) || ShouldSkip(typed)) return null;

        string core = Core(typed);
        if (core.Length == 0 || HasInnerUpper(core)) return null;
        if (Known(lang, core)) return null;

        // 1) wrong keyboard layout?
        if (_s.FixLayout)
        {
            foreach (var other in langs)
            {
                if (other == lang || !_spell.IsAvailable(other)) continue;
                var conv = Convert(tok, other);
                if (conv == null || ShouldSkip(conv)) continue;
                var coreB = Core(conv);
                if (coreB.Length < Math.Max(2, _s.MinWordLength)) continue;
                if (HasInnerUpper(coreB) || !coreB.All(c => char.IsLetter(c) || c == '-' || c == '\'')) continue;
                if (Known(other, coreB))
                    return new Correction(CorrectionKind.Layout, typed.Length + 1, conv + " ",
                        _s.SwitchLayout ? other : null, typed, conv);
            }
        }

        // 2) ordinary typo
        if (_s.FixTypos && _s.Aggressiveness != Aggressiveness.Off) return TryTypo(lang, typed, core);
        return null;
    }

    private Correction? TryTypo(string lang, string typed, string core)
    {
        if (core.Length < 4 || core.All(char.IsUpper) || HasInnerUpper(core)) return null;
        if (char.IsUpper(core[0]) && !_sentenceStart) return null; // probably a proper name
        if (!core.All(c => char.IsLetter(c) || c == '\'')) return null;

        int max = _s.Aggressiveness == Aggressiveness.Normal && core.Length >= 6 ? 2 : 1;
        string lower = core.ToLowerInvariant();
        var cands = new List<(string word, int dist)>();
        foreach (var sug in _spell.Suggest(lang, core))
        {
            if (sug.Length == 0 || sug.Contains(' ') || sug.Contains('-')) continue;
            if (char.ToLowerInvariant(sug[0]) != char.ToLowerInvariant(core[0])) continue;
            var sl = sug.ToLowerInvariant();
            if (sug.Skip(1).Any(char.IsUpper) || (char.IsUpper(sug[0]) && !char.IsUpper(core[0]))) continue;
            int d = Osa(lower, sl);
            if (d >= 1 && d <= max) cands.Add((sug, d));
        }
        if (cands.Count == 0) return null;

        int best = cands.Min(c => c.dist);
        var top = cands.Where(c => c.dist == best).ToList();
        if (_s.Aggressiveness == Aggressiveness.Conservative && top.Count != 1) return null;
        var chosen = top[0].word;
        if (char.IsUpper(core[0])) chosen = char.ToUpperInvariant(chosen[0]) + chosen[1..];

        int a = typed.IndexOf(core, StringComparison.Ordinal);
        string repl = typed[..a] + chosen + typed[(a + core.Length)..];
        if (repl == typed) return null;
        return new Correction(CorrectionKind.Typo, typed.Length + 1, repl + " ", null, typed, repl);
    }

    /// <summary>Optimal string alignment (Damerau–Levenshtein with adjacent transpositions).</summary>
    public static int Osa(string a, string b)
    {
        var d = new int[a.Length + 1, b.Length + 1];
        for (int i = 0; i <= a.Length; i++) d[i, 0] = i;
        for (int j = 0; j <= b.Length; j++) d[0, j] = j;
        for (int i = 1; i <= a.Length; i++)
            for (int j = 1; j <= b.Length; j++)
            {
                int cost = a[i - 1] == b[j - 1] ? 0 : 1;
                d[i, j] = Math.Min(Math.Min(d[i - 1, j] + 1, d[i, j - 1] + 1), d[i - 1, j - 1] + cost);
                if (i > 1 && j > 1 && a[i - 1] == b[j - 2] && a[i - 2] == b[j - 1])
                    d[i, j] = Math.Min(d[i, j], d[i - 2, j - 2] + 1);
            }
        return d[a.Length, b.Length];
    }
}
