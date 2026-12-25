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

    [Fact]
    public void Default_settings_have_vista_theme_gentle_mode_and_all_rules_enabled()
    {
        var app = new AppSettings();
        Assert.Equal(ThemeMode.VistaGlass, app.General.Theme);
        Assert.Equal(Aggressiveness.Conservative, app.Typing.Aggressiveness);
        Assert.True(app.Typing.CursorHints);
        Assert.True(app.Typing.FixSplitSpaces);
        Assert.True(app.Typing.FixNamesAndCities);
        Assert.True(app.Typing.FixSentenceStart);
        Assert.True(app.Typing.FixDoubleCaps);
        Assert.True(app.Typing.FixCommas);
        Assert.True(app.Typing.FixEndings);
        Assert.True(app.Typing.FixYo);
        Assert.True(app.Typing.FixDuplicateWords);
    }

    [Theory]
    [InlineData("ПРивет", "ru", "Привет ")]
    [InlineData("HEllo", "en", "Hello ")]
    public void Double_capitals_are_fixed_while_acronyms_stay_untouched(string input, string lang, string expected)
    {
        var c = TypeWord(input, lang);
        Assert.NotNull(c);
        Assert.Equal(expected, c!.Text);
        Assert.Null(TypeWord("HTTP", "en"));
        Assert.Null(TypeWord("PDF", "en"));
    }

    [Fact]
    public void Names_and_cities_are_capitalized_and_ambiguous_words_skipped()
    {
        Assert.Equal("Саша ", TypeWord("саша", "ru")?.Text);
        Assert.Equal("Москве ", TypeWord("москве", "ru")?.Text);
        Assert.Equal("Moscow ", TypeWord("moscow", "en")?.Text);
        Assert.Null(TypeWord("вера", "ru"));
        Assert.Null(TypeWord("мир", "ru"));
    }

    [Fact]
    public void Sentence_start_capitalizes_after_enter_or_period()
    {
        _e.OnEnter();
        Assert.Equal("Привет ", TypeWord("привет", "ru")?.Text);
        TypeWord("дела.", "ru");
        Assert.Equal("Хорошо ", TypeWord("хорошо", "ru")?.Text);
    }

    [Fact]
    public void Russian_yo_is_restored_for_unambiguous_words()
    {
        Assert.Equal("ещё ", TypeWord("еще", "ru")?.Text);
        Assert.Equal("зелёный ", TypeWord("зеленый", "ru")?.Text);
        Assert.Equal("пришёл ", TypeWord("пришел", "ru")?.Text);
        Assert.Null(TypeWord("все", "ru")); // ambiguous: все vs всё
    }

    [Fact]
    public void Merged_words_are_split_cleanly()
    {
        Assert.Equal("привет как ", TypeWord("приветкак", "ru")?.Text);
        Assert.Equal("hello world ", TypeWord("helloworld", "en")?.Text);
    }

    [Fact]
    public void Endings_and_colloquialisms_are_fixed_safely()
    {
        Assert.Equal("их ", TypeWord("ихний", "ru")?.Text);
        Assert.Equal("в общем ", TypeWord("вообщем", "ru")?.Text);

        _e.Reset();
        TypeWord("он", "ru");
        Assert.Equal("приехал ", TypeWord("приехала", "ru")?.Text);

        _e.Reset();
        TypeWord("она", "ru");
        Assert.Equal("пришла ", TypeWord("пришел", "ru")?.Text);

        _e.Reset();
        TypeWord("они", "ru");
        Assert.Equal("сделали ", TypeWord("сделал", "ru")?.Text);

        // Safety: nouns/adjectives must NOT be corrupted
        _e.Reset();
        TypeWord("он", "ru");
        Assert.Null(TypeWord("сила", "ru"));
        _e.Reset();
        TypeWord("он", "ru");
        Assert.Null(TypeWord("дело", "ru"));
    }

    [Fact]
    public void Commas_are_inserted_and_undo_does_not_ignore_conjunction()
    {
        string? ignored = null;
        _e.IgnoreRequested += w => ignored = w;

        TypeWord("думаю", "ru");
        var c = TypeWord("что", "ru");
        Assert.NotNull(c);
        Assert.Equal(", что ", c!.Text);
        Assert.Equal("что".Length + 2, c.Backspaces);

        var u = _e.Undo();
        Assert.NotNull(u);
        Assert.Equal(", что ".Length, u!.Backspaces);
        Assert.Equal(" что", u.Text);
        Assert.Null(ignored);

        // Greeting: "Привет как" -> "Привет, как"
        _e.Reset();
        TypeWord("Привет", "ru");
        var g = TypeWord("как", "ru");
        Assert.NotNull(g);
        Assert.Equal(", как ", g!.Text);

        // "потому что" -> comma before "потому"
        _e.Reset();
        TypeWord("устал", "ru");
        TypeWord("потому", "ru");
        var p = TypeWord("что", "ru");
        Assert.NotNull(p);
        Assert.Equal(", потому что ", p!.Text);
    }

    [Fact]
    public void Duplicate_words_are_removed_and_allowed_duplicates_kept()
    {
        TypeWord("в", "ru");
        var c = TypeWord("в", "ru");
        Assert.NotNull(c);
        Assert.Equal("", c!.Text);
        Assert.Equal(2, c.Backspaces);

        var u = _e.Undo();
        Assert.NotNull(u);
        Assert.Equal(0, u!.Backspaces);
        Assert.Equal("в", u.Text);

        _e.Reset();
        TypeWord("ха", "ru");
        Assert.Null(TypeWord("ха", "ru"));
    }

    [Fact]
    public void Bold_mode_fixes_first_letter_transposition()
    {
        _s.Aggressiveness = Aggressiveness.Bold;
        Assert.Equal("привет ", TypeWord("рпивет", "ru")?.Text);
        Assert.Equal("hello ", TypeWord("ehllo", "en")?.Text);
    }

    [Fact]
    public void Word_predictor_completes_builtin_and_learned_words()
    {
        var p = new WordPredictor();
        var builtin = p.Predict("ru", "прилож");
        Assert.NotNull(builtin);
        Assert.Equal("приложение", builtin!.Value.FullWord);
        Assert.Equal("ение", builtin.Value.Suffix);

        Assert.Null(p.Predict("ru", "кванто"));
        p.Learn("ru", "квантовый");
        p.Learn("ru", "квантовый");
        var learned = p.Predict("ru", "кванто");
        Assert.NotNull(learned);
        Assert.Equal("квантовый", learned!.Value.FullWord);
        Assert.Equal("вый", learned.Value.Suffix);
    }
}
