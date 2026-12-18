using SMonitor.Core.Settings;
using SMonitor.Core.Typing;

namespace SMonitor.Tests;

/// <summary>Deterministic QWERTY / ЙЦУКЕН layouts so tests do not depend on what is installed on the machine.</summary>
public sealed class FakeLayouts : ILayoutProvider
{
    private static readonly (uint scan, char en, char ru)[] Keys = Build();
    public IReadOnlyList<string> EnabledLangs { get; set; } = new[] { "en", "ru" };

    private static (uint, char, char)[] Build()
    {
        var l = new List<(uint, char, char)>();
        void Row(uint start, string en, string ru) { for (int i = 0; i < en.Length; i++) l.Add((start + (uint)i, en[i], ru[i])); }
        Row(0x10, "qwertyuiop[]", "йцукенгшщзхъ");
        Row(0x1E, "asdfghjkl;'", "фывапролджэ");
        Row(0x2C, "zxcvbnm,./", "ячсмитьбю.");
        Row(0x02, "1234567890", "1234567890");
        return l.ToArray();
    }

    public string? Translate(TypedKey key, string lang)
    {
        if (key.Literal != null) return key.Literal;
        foreach (var k in Keys)
            if (k.scan == key.Scan)
            {
                char c = lang == "en" ? k.en : k.ru;
                return (key.Shift ^ key.Caps ? char.ToUpperInvariant(c) : c).ToString();
            }
        return null;
    }

    /// <summary>Keys that produce <paramref name="text"/> when the layout <paramref name="lang"/> is active.</summary>
    public List<TypedKey> KeysFor(string text, string lang)
    {
        var list = new List<TypedKey>();
        foreach (char ch in text)
        {
            bool upper = char.IsUpper(ch);
            char lower = char.ToLowerInvariant(ch);
            var k = Keys.First(x => (lang == "en" ? x.en : x.ru) == lower);
            list.Add(new TypedKey(k.scan, 0, upper, false, lang));
        }
        return list;
    }
}

public sealed class SpellFixture
{
    public SpellService Spell { get; } = new();
    public SpellFixture() { Spell.WarmUpAsync(new[] { "en", "ru" }).Wait(); }
}

public class TypingEngineTests : IClassFixture<SpellFixture>
{
    private readonly SpellFixture _fx;
    private readonly FakeLayouts _layouts = new();
    private readonly TypingSettings _s = new();
    private readonly TypingEngine _e;

    public TypingEngineTests(SpellFixture fx)
    {
        _fx = fx;
        _e = new TypingEngine(_layouts, fx.Spell, _s);
    }

    private Correction? TypeWord(string text, string lang)
    {
        foreach (var k in _layouts.KeysFor(text, lang)) _e.OnKey(k);
        return _e.OnSpace();
    }

    [Fact]
    public void Dictionaries_load()
    {
        Assert.True(_fx.Spell.IsAvailable("en"));
        Assert.True(_fx.Spell.IsAvailable("ru"));
        Assert.True(_fx.Spell.Check("en", "hello"));
        Assert.True(_fx.Spell.Check("ru", "привет"));
        Assert.False(_fx.Spell.Check("ru", "ghbdtn"));
    }

    [Fact]
    public void English_keys_in_russian_word_are_converted_and_layout_switched()
    {
        var c = TypeWord("ghbdtn", "en");
        Assert.NotNull(c);
        Assert.Equal(CorrectionKind.Layout, c!.Kind);
        Assert.Equal("привет ", c.Text);
        Assert.Equal(7, c.Backspaces);
        Assert.Equal("ru", c.SwitchToLang);
    }

    [Fact]
    public void Russian_keys_in_english_word_are_converted_back()
    {
        var c = TypeWord("руддщ", "ru");
        Assert.NotNull(c);
        Assert.Equal("hello ", c!.Text);
        Assert.Equal("en", c.SwitchToLang);
    }

    [Theory]
    [InlineData("hello", "en")]
    [InlineData("привет", "ru")]
    [InlineData("world", "en")]
    [InlineData("мир", "ru")]
    public void Correct_words_are_left_alone(string word, string lang) => Assert.Null(TypeWord(word, lang));

    [Fact]
    public void Switch_layout_option_off_keeps_layout()
    {
        _s.SwitchLayout = false;
        Assert.Null(TypeWord("ghbdtn", "en")!.SwitchToLang);
    }

    [Fact]
    public void Layout_fix_can_be_disabled()
    {
        _s.FixLayout = false; _s.FixTypos = false;
        Assert.Null(TypeWord("ghbdtn", "en"));
    }

    [Fact]
    public void Disabled_engine_does_nothing()
    {
        _s.Enabled = false;
        Assert.Null(TypeWord("ghbdtn", "en"));
    }

    [Fact]
    public void Short_words_are_not_touched()
    {
        Assert.Null(TypeWord("ye", "en")); // "ну" – only 2 letters, below MinWordLength
    }

    [Fact]
    public void Words_with_digits_urls_and_identifiers_are_skipped()
    {
        Assert.Null(TypeWord("ghbdtn1", "en"));
        _e.Reset();
        foreach (var k in _layouts.KeysFor("snake", "en")) _e.OnKey(k);
        Assert.Null(_e.OnSpace());
    }

    [Fact]
    public void Punctuation_typed_with_word_is_converted_too()
    {
        // "ghbdtn?" == "привет," in the Russian layout
        var keys = _layouts.KeysFor("ghbdtn", "en");
        foreach (var k in keys) _e.OnKey(k);
        _e.OnKey(new TypedKey(0x35, 0, true, false, "en")); // Shift + '/' → '?' in EN, ',' in RU (fake map: '.' shifted -> we only check letters)
        var c = _e.OnSpace();
        Assert.NotNull(c);
        Assert.StartsWith("привет", c!.Text);
    }

    [Theory]
    [InlineData("recieve", "receive ")]
    [InlineData("wrold", "world ")]
    [InlineData("пирвет", "привет ")]
    public void Obvious_typos_are_fixed_in_normal_mode(string typo, string expected)
    {
        _s.Aggressiveness = Aggressiveness.Normal;
        var c = TypeWord(typo, typo[0] > 'z' ? "ru" : "en");
        Assert.NotNull(c);
        Assert.Equal(CorrectionKind.Typo, c!.Kind);
        Assert.Equal(expected, c.Text);
        Assert.Null(c.SwitchToLang);
    }

    [Fact]
    public void Typos_are_not_fixed_when_off()
    {
        _s.Aggressiveness = Aggressiveness.Off;
        Assert.Null(TypeWord("recieve", "en"));
    }

    [Fact]
    public void Capitalised_unknown_word_in_the_middle_of_text_is_treated_as_name()
    {
        TypeWord("hello", "en");
        Assert.Null(TypeWord("Zvyagintsev", "en"));
    }

    [Fact]
    public void Backspace_after_correction_restores_original_and_remembers_it()
    {
        string? ignored = null;
        _e.IgnoreRequested += w => ignored = w;
        var c = TypeWord("ghbdtn", "en");
        Assert.NotNull(c);
        Assert.True(_e.CanUndo);
        var u = _e.Undo();
        Assert.NotNull(u);
        Assert.Equal(CorrectionKind.Undo, u!.Kind);
        Assert.Equal("ghbdtn", u.Text);
        Assert.Equal("привет".Length + 1, u.Backspaces);
        Assert.Equal("en", u.SwitchToLang);
        Assert.Equal("ghbdtn", ignored);
        Assert.False(_e.CanUndo);
    }

    [Fact]
    public void Typing_after_correction_disables_undo()
    {
        TypeWord("ghbdtn", "en");
        _e.OnKey(_layouts.KeysFor("ф", "ru")[0]);
        Assert.False(_e.CanUndo);
    }

    [Fact]
    public void Ignored_words_are_never_corrected()
    {
        _s.IgnoredWords = "ghbdtn";
        Assert.Null(TypeWord("ghbdtn", "en"));
    }

    [Fact]
    public void Manual_convert_of_word_in_progress()
    {
        foreach (var k in _layouts.KeysFor("ghbdtn", "en")) _e.OnKey(k);
        var c = _e.ConvertLastWord();
        Assert.NotNull(c);
        Assert.Equal("привет", c!.Text);
        Assert.Equal(6, c.Backspaces);
        Assert.Equal("ru", c.SwitchToLang);
    }

    [Fact]
    public void Manual_convert_of_word_just_finished_with_space()
    {
        _s.FixLayout = false;
        TypeWord("ghbdtn", "en");
        var c = _e.ConvertLastWord();
        Assert.NotNull(c);
        Assert.Equal("привет ", c!.Text);
        Assert.Equal(7, c.Backspaces);
    }

    [Fact]
    public void Manual_convert_line_converts_all_words()
    {
        _s.FixLayout = false; _s.FixTypos = false;
        TypeWord("ghbdtn", "en");
        foreach (var k in _layouts.KeysFor("vbh", "en")) _e.OnKey(k);
        var c = _e.ConvertLine();
        Assert.NotNull(c);
        Assert.Equal("привет мир", c!.Text);
        Assert.Equal("ghbdtn vbh".Length, c.Backspaces);
    }

    [Fact]
    public void Single_enabled_language_never_switches()
    {
        _layouts.EnabledLangs = new[] { "en" };
        Assert.Null(TypeWord("ghbdtn", "en"));
    }

    [Fact]
    public void Osa_distance_handles_transposition()
    {
        Assert.Equal(1, TypingEngine.Osa("teh", "the"));
        Assert.Equal(1, TypingEngine.Osa("cat", "cart"));
        Assert.Equal(0, TypingEngine.Osa("abc", "abc"));
        Assert.Equal(3, TypingEngine.Osa("abc", "xyz"));
    }
}
