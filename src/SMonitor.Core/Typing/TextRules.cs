using SMonitor.Core.Settings;

namespace SMonitor.Core.Typing;

public enum CommaAction { None, BeforeCurrent, BeforePrev }

/// <summary>
/// Fast, offline, deterministic text-correction rules (Russian + English):
/// double capitals, proper names &amp; cities, Russian "ё", verb endings &amp; colloquialisms,
/// commas before conjunctions, merged word splitting, and duplicate word filtering.
/// </summary>
public static class TextRules
{
    private static readonly HashSet<string> RuProperNouns = BuildRuProperNouns();
    private static readonly HashSet<string> EnProperNouns = BuildEnProperNouns();
    private static readonly Dictionary<string, string> YoMap = BuildYoMap();
    private static readonly Dictionary<string, string> ColloquialRu = BuildColloquialRu();

    private static readonly HashSet<string> AllowedDuplicates = new(StringComparer.OrdinalIgnoreCase)
    {
        "ха", "хи", "хе", "да", "ну", "ой", "ай", "очень", "так", "чуть", "еле", "вот", "же", "бы",
        "ha", "he", "no", "yeah", "very", "so", "oh", "ah", "really",
    };

    private static readonly HashSet<string> RuShortPreps = new(StringComparer.OrdinalIgnoreCase)
    {
        "в", "с", "к", "у", "о", "и", "а", "я",
    };

    private static readonly HashSet<string> RuCommon2 = new(StringComparer.OrdinalIgnoreCase)
    {
        "не", "на", "по", "за", "от", "до", "из", "но", "то", "он", "мы", "вы", "ты", "да",
        "ну", "же", "бы", "ли", "во", "со", "ко", "об", "ни", "им", "их", "её", "ее", "ей", "уж",
    };

    private static readonly HashSet<string> EnCommon2 = new(StringComparer.OrdinalIgnoreCase)
    {
        "to", "in", "on", "of", "at", "by", "is", "it", "my", "we", "he", "be", "do", "go",
        "so", "no", "or", "as", "if", "an", "am", "up", "us", "me", "hi",
    };

    // Always-comma conjunctions in Russian (safe in all active modes)
    private static readonly HashSet<string> RuAlwaysComma = new(StringComparer.OrdinalIgnoreCase)
    {
        "но", "однако", "хотя", "чтобы", "чтоб",
        "который", "которая", "которое", "которые",
        "которого", "которой", "которому", "которым", "котором", "которую", "которых", "которыми",
    };

    // Words before "что" where we must NOT insert a comma right before "что"
    private static readonly HashSet<string> RuNoCommaBeforeChto = new(StringComparer.OrdinalIgnoreCase)
    {
        "потому", "потом", "из-за", "оттого", "для", "при", "на", "про", "за", "о", "об",
        "в", "во", "с", "со", "ни", "не", "ну", "а", "и", "но", "или", "да", "вот", "только",
        "то", "это", "как", "чем", "так", "все", "всё", "кто", "чего", "разве", "что", "если",
    };

    private static readonly HashSet<string> RuNoCommaBeforeA = new(StringComparer.OrdinalIgnoreCase)
    {
        "и", "но", "или", "да", "ну", "не", "ни", "а", "вот", "то",
    };

    private static readonly HashSet<string> RuNoCommaBeforeEsli = new(StringComparer.OrdinalIgnoreCase)
    {
        "и", "но", "а", "или", "даже", "только", "как", "ведь", "лишь", "ну", "не", "ни", "вот", "то",
    };

    private static readonly HashSet<string> RuExtraComma = new(StringComparer.OrdinalIgnoreCase)
    {
        "когда", "пока", "куда", "откуда", "почему", "зачем", "где", "будто", "словно", "поскольку", "ведь",
    };

    private static readonly HashSet<string> RuNoCommaBeforeExtra = new(StringComparer.OrdinalIgnoreCase)
    {
        "и", "но", "а", "или", "не", "ни", "вот", "даже", "только", "в", "на", "с", "к",
        "от", "до", "по", "за", "из", "у", "о", "об", "ну", "да", "то", "так", "как",
    };

    private static readonly HashSet<string> RuGreetings = new(StringComparer.OrdinalIgnoreCase)
    {
        "привет", "приветик", "здравствуй", "здравствуйте", "салют",
    };

    private static readonly HashSet<string> RuAfterGreetingComma = new(StringComparer.OrdinalIgnoreCase)
    {
        "как", "ты", "вы", "что", "я", "мы", "у", "есть", "можно", "можешь",
        "подскажи", "скинь", "глянь", "посмотри", "слушай", "скажи", "помоги",
    };

    private static readonly HashSet<string> RuShortPastVerbs = new(StringComparer.OrdinalIgnoreCase)
    {
        "был", "была", "было", "были",
        "дал", "дала", "дало", "дали",
        "жил", "жила", "жило", "жили",
        "пил", "пила", "пило", "пили",
        "пел", "пела", "пело", "пели",
        "ел", "ела", "ело", "ели",
        "спал", "спала", "спало", "спали",
        "ждал", "ждала", "ждало", "ждали",
        "взял", "взяла", "взяло", "взяли",
        "знал", "знала", "знало", "знали",
        "стал", "стала", "стало", "стали",
        "упал", "упала", "упало", "упали",
        "шел", "шёл", "шла", "шло", "шли",
    };

    public static bool IsAllowedDuplicate(string core) => AllowedDuplicates.Contains(core);

    /// <summary>Fixes accidental double capitals like "ПРивет" -> "Привет", "HEllo" -> "Hello".</summary>
    public static string? TryFixDoubleCaps(string core)
    {
        if (core.Length < 3) return null;
        if (!char.IsUpper(core[0]) || !char.IsUpper(core[1])) return null;
        // Must contain at least one lowercase letter (do NOT touch acronyms like PDF, HTTP, СССР)
        bool hasLower = false;
        for (int i = 2; i < core.Length; i++)
        {
            if (char.IsUpper(core[i])) return null; // mixed like "ABcD" or "HTTPs" — skip
            if (char.IsLower(core[i])) hasLower = true;
        }
        if (!hasLower) return null;
        return char.ToUpperInvariant(core[0]) + core[1..].ToLowerInvariant();
    }

    /// <summary>Capitalizes known names, cities, countries when typed in lowercase.</summary>
    public static string? TryCapitalizeProperNoun(string lang, string core)
    {
        if (core.Length == 0) return null;
        if (!core.All(c => char.IsLower(c) || c == '-')) return null;

        if (lang == "ru")
        {
            if (RuProperNouns.Contains(core))
                return CapitalizeHyphenated(core);
            return null;
        }
        if (lang == "en")
        {
            if (core == "i") return "I";
            if (EnProperNouns.Contains(core))
                return CapitalizeHyphenated(core);
        }
        return null;
    }

    private static string CapitalizeHyphenated(string s)
    {
        if (!s.Contains('-'))
            return char.ToUpperInvariant(s[0]) + s[1..];
        var parts = s.Split('-');
        for (int i = 0; i < parts.Length; i++)
            if (parts[i].Length > 0)
                parts[i] = char.ToUpperInvariant(parts[i][0]) + parts[i][1..];
        return string.Join("-", parts);
    }

    /// <summary>Replaces unambiguous Russian words missing "ё" (e.g. "еще" -> "ещё", "зеленый" -> "зелёный").</summary>
    public static string? TryFixYo(string core)
    {
        if (core.Length < 2) return null;
        string lower = core.ToLowerInvariant();
        if (!lower.Contains('е')) return null;
        if (!YoMap.TryGetValue(lower, out var fixedLower)) return null;
        return MatchCase(core, fixedLower);
    }

    /// <summary>Fixes frequent Russian colloquial / grammatical errors ("ихний" -> "их", "вообщем" -> "в общем").</summary>
    public static string? TryFixColloquial(string lang, string core)
    {
        if (lang != "ru" || core.Length < 4) return null;
        string lower = core.ToLowerInvariant();
        if (!ColloquialRu.TryGetValue(lower, out var fixedLower)) return null;
        return MatchCase(core, fixedLower);
    }

    /// <summary>
    /// Fixes Russian past-tense verb gender/number agreement immediately following "он / она / оно / они"
    /// (e.g. "он приехала" -> "он приехал", "она пришёл" -> "она пришла").
    /// Uses a triple-paradigm Hunspell check (-л / -ла / -ли) to avoid corrupting nouns or adjectives.
    /// </summary>
    public static string? TryFixVerbEnding(string lang, string? prevWord, string core, ISpellChecker spell)
    {
        if (lang != "ru" || string.IsNullOrEmpty(prevWord) || core.Length < 3) return null;
        if (core.All(char.IsUpper)) return null;

        string prev = prevWord.ToLowerInvariant();
        if (prev is not ("он" or "она" or "оно" or "они")) return null;

        string lower = core.ToLowerInvariant();
        if (lower.Length < 5 && !RuShortPastVerbs.Contains(lower)) return null;

        // 1) Irregular "шёл" family (пришёл, ушёл, пошёл, нашёл, прошёл, дошёл, зашёл, подошёл, перешёл, обошёл, шёл)
        string? irregular = TryFixShelFamily(prev, lower, spell);
        if (irregular != null)
            return irregular == lower ? null : MatchCase(core, irregular);

        // 2) Reflexive past tense (-лся / -лась / -лось / -лись)
        string? reflStem = null;
        string? curRefl = null;
        if (lower.EndsWith("лся")) { reflStem = lower[..^3]; curRefl = "лся"; }
        else if (lower.EndsWith("лась")) { reflStem = lower[..^4]; curRefl = "лась"; }
        else if (lower.EndsWith("лось")) { reflStem = lower[..^4]; curRefl = "лось"; }
        else if (lower.EndsWith("лись")) { reflStem = lower[..^4]; curRefl = "лись"; }

        if (reflStem != null && reflStem.Length >= 2)
        {
            string want = prev switch { "он" => "лся", "она" => "лась", "оно" => "лось", _ => "лись" };
            if (curRefl == want) return null;
            string cand = reflStem + want;
            if (spell.Check("ru", reflStem + "лся") && spell.Check("ru", reflStem + "лась") && spell.Check("ru", reflStem + "лись")
                && spell.Check("ru", cand))
                return MatchCase(core, cand);
            return null;
        }

        // 3) Regular past tense (-л / -ла / -ло / -ли)
        string? stem = null;
        string? curEnd = null;
        if (lower.EndsWith("ла")) { stem = lower[..^2]; curEnd = "ла"; }
        else if (lower.EndsWith("ло")) { stem = lower[..^2]; curEnd = "ло"; }
        else if (lower.EndsWith("ли")) { stem = lower[..^2]; curEnd = "ли"; }
        else if (lower.EndsWith("л")) { stem = lower[..^1]; curEnd = "л"; }

        if (stem == null || stem.Length < 2) return null;
        string targetEnd = prev switch { "он" => "л", "она" => "ла", "оно" => "ло", _ => "ли" };
        if (curEnd == targetEnd) return null;

        string candidate = stem + targetEnd;
        // Triple-paradigm check: genuine past-tense verb has -л, -ла, -ли in Russian dictionary
        if (spell.Check("ru", stem + "л") && spell.Check("ru", stem + "ла") && spell.Check("ru", stem + "ли")
            && spell.Check("ru", candidate))
            return MatchCase(core, candidate);

        return null;
    }

    private static string? TryFixShelFamily(string prev, string lower, ISpellChecker spell)
    {
        string? prefix = null;
        if (lower.EndsWith("шёл")) prefix = lower[..^3];
        else if (lower.EndsWith("шел")) prefix = lower[..^3];
        else if (lower.EndsWith("шла")) prefix = lower[..^3];
        else if (lower.EndsWith("шло")) prefix = lower[..^3];
        else if (lower.EndsWith("шли")) prefix = lower[..^3];

        if (prefix == null) return null;
        if (!spell.Check("ru", prefix + "шла") || !spell.Check("ru", prefix + "шли")) return null;

        return prev switch
        {
            "он" => prefix + "шёл",
            "она" => prefix + "шла",
            "оно" => prefix + "шло",
            _ => prefix + "шли",
        };
    }

    /// <summary>Decides whether to insert a comma before the current word (or before "потому" in "потому что").</summary>
    public static CommaAction TryCommaAction(string lang, string? prevRaw, string? prev2Raw, string currentCore, Aggressiveness mode)
    {
        if (lang != "ru" || mode == Aggressiveness.Off) return CommaAction.None;
        if (string.IsNullOrWhiteSpace(prevRaw) || string.IsNullOrEmpty(currentCore)) return CommaAction.None;

        // Already punctuated after previous word
        char lastPrev = prevRaw[^1];
        if (lastPrev is ',' or '.' or '!' or '?' or ':' or ';' or '(' or '—' or '-' or '«' or '"')
            return CommaAction.None;

        string prev = TypingEngine.Core(prevRaw).ToLowerInvariant();
        if (prev.Length == 0) return CommaAction.None;
        string cur = currentCore.ToLowerInvariant();

        // "потому что" -> ", потому что"
        if (cur == "что" && prev == "потому")
        {
            if (string.IsNullOrWhiteSpace(prev2Raw)) return CommaAction.None;
            char last2 = prev2Raw[^1];
            if (last2 is ',' or '.' or '!' or '?' or ':' or ';' or '(' or '—' or '-') return CommaAction.None;
            if (TypingEngine.Core(prev2Raw).Length >= 2) return CommaAction.BeforePrev;
            return CommaAction.None;
        }

        // Greeting: "привет как" -> "привет, как"
        if (RuGreetings.Contains(prev) && RuAfterGreetingComma.Contains(cur))
            return CommaAction.BeforeCurrent;

        if (RuAlwaysComma.Contains(cur))
        {
            if (prev is "и" or "а" or "но" or "или" or "да" or "ну") return CommaAction.None;
            return CommaAction.BeforeCurrent;
        }

        if (cur == "что")
            return RuNoCommaBeforeChto.Contains(prev) ? CommaAction.None : CommaAction.BeforeCurrent;

        if (cur == "а")
            return (prev.Length < 2 || RuNoCommaBeforeA.Contains(prev)) ? CommaAction.None : CommaAction.BeforeCurrent;

        if (cur == "если")
            return RuNoCommaBeforeEsli.Contains(prev) ? CommaAction.None : CommaAction.BeforeCurrent;

        if (mode is Aggressiveness.Normal or Aggressiveness.Bold && RuExtraComma.Contains(cur))
            return RuNoCommaBeforeExtra.Contains(prev) ? CommaAction.None : CommaAction.BeforeCurrent;

        return CommaAction.None;
    }

    /// <summary>Splits two merged words (e.g. "приветкак" -> "привет как", "helloworld" -> "hello world").</summary>
    public static string? TrySplitMerged(string lang, string core, ISpellChecker spell, Aggressiveness mode)
    {
        if (mode == Aggressiveness.Off || core.Length < 4 || core.Length > 28) return null;
        if (!core.All(char.IsLetter)) return null;

        string? best = null;
        int bestScore = int.MinValue;

        for (int i = 1; i < core.Length; i++)
        {
            string a = core[..i];
            string b = core[i..];

            if (lang == "ru")
            {
                if (a.Length == 1 && (!RuShortPreps.Contains(a) || b.Length < 3)) continue;
                if (b.Length == 1) continue;
                if (mode == Aggressiveness.Conservative)
                {
                    if (a.Length == 2 && !RuCommon2.Contains(a) && b.Length < 3) continue;
                    if (b.Length == 2 && !RuCommon2.Contains(b) && a.Length < 3) continue;
                }
            }
            else if (lang == "en")
            {
                if (a.Length == 1 && !string.Equals(a, "i", StringComparison.OrdinalIgnoreCase) && !string.Equals(a, "a", StringComparison.OrdinalIgnoreCase)) continue;
                if (a.Length == 1 && b.Length < 3) continue;
                if (b.Length == 1) continue;
                if (mode == Aggressiveness.Conservative)
                {
                    if (a.Length == 2 && !EnCommon2.Contains(a) && b.Length < 3) continue;
                    if (b.Length == 2 && !EnCommon2.Contains(b) && a.Length < 3) continue;
                }
            }
            else continue;

            bool okA = spell.Check(lang, a) || TryCapitalizeProperNoun(lang, a) != null;
            bool okB = spell.Check(lang, b) || TryCapitalizeProperNoun(lang, b) != null;
            if (!okA || !okB) continue;

            // Prefer balanced splits where both words are substantial
            int score = Math.Min(a.Length, b.Length) * 10 - Math.Abs(a.Length - b.Length);
            if (a.Length >= 3 && b.Length >= 3) score += 20;
            if (score > bestScore)
            {
                bestScore = score;
                best = a + " " + b;
            }
        }
        return best;
    }

    public static string MatchCase(string template, string replacement)
    {
        if (template.Length == 0 || replacement.Length == 0) return replacement;
        if (template.All(c => !char.IsLetter(c) || char.IsUpper(c)) && template.Any(char.IsLetter))
            return replacement.ToUpperInvariant();
        if (char.IsUpper(template[0]))
            return char.ToUpperInvariant(replacement[0]) + replacement[1..];
        return replacement;
    }

    // ------------------------------------------------------------------ built-in dictionaries

    private static HashSet<string> BuildRuProperNouns()
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void AddDeclinedA(params string[] stems)
        {
            foreach (var s in stems)
            {
                set.Add(s + "а"); set.Add(s + "ы"); set.Add(s + "е"); set.Add(s + "у"); set.Add(s + "ой"); set.Add(s + "ою");
            }
        }
        void AddDeclinedKa(params string[] stems) // names/cities ending in -ка/-ша/-жа/-ча/-га/-ха -> -и instead of -ы
        {
            foreach (var s in stems)
            {
                set.Add(s + "а"); set.Add(s + "и"); set.Add(s + "е"); set.Add(s + "у"); set.Add(s + "ой"); set.Add(s + "ей");
            }
        }
        void AddDeclinedYa(params string[] stems)
        {
            foreach (var s in stems)
            {
                set.Add(s + "я"); set.Add(s + "и"); set.Add(s + "е"); set.Add(s + "ю"); set.Add(s + "ей");
            }
        }
        void AddDeclinedIya(params string[] stems)
        {
            foreach (var s in stems)
            {
                set.Add(s + "ия"); set.Add(s + "ии"); set.Add(s + "ию"); set.Add(s + "ией");
            }
        }
        void AddDeclinedMasc(params string[] words)
        {
            foreach (var w in words)
            {
                set.Add(w); set.Add(w + "а"); set.Add(w + "у"); set.Add(w + "ом"); set.Add(w + "е");
            }
        }
        void AddDeclinedIy(params string[] stems)
        {
            foreach (var s in stems)
            {
                set.Add(s + "ий"); set.Add(s + "ия"); set.Add(s + "ию"); set.Add(s + "ием"); set.Add(s + "ии");
            }
        }
        void AddDeclinedEy(params string[] stems)
        {
            foreach (var s in stems)
            {
                set.Add(s + "ей"); set.Add(s + "ея"); set.Add(s + "ею"); set.Add(s + "еем"); set.Add(s + "ее");
            }
        }

        // Popular Russian first names & diminutives
        AddDeclinedKa("саш", "маш", "даш", "паш", "миш", "наташ", "ксюш", "серёж", "сереж", "лёш", "леш", "алёш", "алеш", "вик", "ольг", "инг", "иг");
        AddDeclinedA("дим", "вов", "анн", "елен", "лен", "свет", "светлан", "ир", "ирин", "марин", "алин", "полин", "карин", "кристин", "диан", "галин", "ларис", "тамар", "оксан", "екатерин", "елизавет", "маргарит", "людмил", "варвар", "ульян", "ян", "никит", "ильин", "таньк");
        AddDeclinedYa("ван", "кол", "тан", "ан", "кат", "ол", "наст", "юл", "жен", "пет", "вас", "гриш", "бор", "кост", "сен", "фед", "толя".TrimEnd('я'), "дарь", "софь", "наталь", "татья".TrimEnd('я') + "н");
        AddDeclinedIya("анастас", "виктор", "евген", "ксен", "мар", "натал", "соф", "юл", "валер", "лид");
        AddDeclinedMasc("макс", "максим", "артём", "артем", "александр", "антон", "борис", "вадим", "валентин", "виктор", "владимир", "владислав", "вячеслав", "денис", "егор", "иван", "кирилл", "константин", "леонид", "матвей", "михаил", "олег", "павел", "пётр", "петр", "руслан", "станислав", "степан", "тимофей", "фёдор", "федор", "ярослав", "данил", "даниил", "игорь".TrimEnd('ь'));
        AddDeclinedIy("алекс", "анатол", "аркад", "арсен", "валер", "васил", "витал", "геннад", "георг", "григор", "дмитр", "евген", "савел", "юр");
        AddDeclinedEy("алекс", "андр", "матв", "серг", "тимоф");
        foreach (var extra in new[] { "игорь", "игоря", "игорю", "игорем", "игоре", "илья", "ильи", "илье", "илью", "ильей", "ильёй", "павла", "павлу", "павлом", "павле", "петра", "петру", "петром", "петре", "татьяна", "татьяны", "татьяне", "татьяну", "татьяной", "даша", "даши", "даше", "дашу", "дашей", "катя", "кати", "кате", "катю", "катей", "оля", "оли", "оле", "олю", "олей", "таня", "тани", "тане", "таню", "таней", "аня", "ани", "ане", "аню", "аней", "ваня", "вани", "ване", "ваню", "ваней", "коля", "коли", "коле", "колю", "колей", "петя", "пети", "пете", "петю", "петей", "вася", "васи", "васе", "васю", "васей", "женя", "жени", "жене", "женю", "женей", "костя", "кости", "косте", "костю", "костей", "настя", "насти", "насте", "настю", "настей", "юля", "юли", "юле", "юлю", "юлей", "толя", "толи", "толе", "толю", "толей", "боря", "бори", "боре", "борю", "борей" })
            set.Add(extra);

        // Cities & regions
        AddDeclinedA("москв", "самар", "уф", "махачкал", "тул", "пенз", "астан", "алмат", "вен", "варшав", "праг", "европ", "америк", "канад", "украин", "молд", "волг");
        AddDeclinedKa("астрахан".TrimEnd('н')); // handled below
        AddDeclinedMasc(
            "питер", "санкт-петербург", "петербург", "новосибирск", "екатеринбург", "челябинск", "омск", "ростов",
            "красноярск", "воронеж", "волгоград", "краснодар", "саратов", "ижевск", "барнаул", "иркутск",
            "ульяновск", "хабаровск", "ярославль".TrimEnd('ь'), "владивосток", "томск", "оренбург", "новокузнецк",
            "киров", "калининград", "курск", "ставрополь".TrimEnd('ь'), "брянск", "белгород", "сургут",
            "архангельск", "смоленск", "мурманск", "череповец", "саранск", "якутск", "владикавказ", "подольск",
            "тамбов", "стерлитамак", "петрозаводск", "нижневартовск", "новороссийск", "таганрог", "сыктывкар",
            "нальчик", "нижнекамск", "дзержинск", "братск", "ангарск", "энгельс",
            "минск", "киев", "ташкент", "ереван", "бишкек", "душанбе", "кишинёв", "кишинев",
            "лондон", "париж", "берлин", "мадрид", "рим", "стамбул", "дубай", "пекин", "сеул",
            "нью-йорк", "вашингтон", "лос-анджелес", "сидней", "казахстан", "узбекистан", "азербайджан",
            "китай", "урал", "кавказ", "крым", "байкал");

        AddDeclinedA("калуг", "вологд", "костром", "маскв".Trim()); // remove typo
        set.Remove("масква"); set.Remove("масквы"); set.Remove("маскве"); set.Remove("маскву"); set.Remove("масквой"); set.Remove("масквою");
        AddDeclinedKa("калуг", "вологд", "костром", "рязан".TrimEnd('н'));
        AddDeclinedIya("росс", "белорусс", "грузин".TrimEnd('н'), "армен", "герман", "франц", "итал", "испан", "турц", "япон", "коре".TrimEnd('е'), "инд", "англ", "великобритан", "аз", "австрал");
        foreach (var geo in new[]
        {
            "казань", "казани", "казанью", "пермь", "перми", "пермью", "тюмень", "тюмени", "тюменью",
            "рязань", "рязани", "рязанью", "тверь", "твери", "тверью", "астрахань", "астрахани", "астраханью",
            "сибирь", "сибири", "сибирью", "беларусь", "беларуси", "беларусью", "польша", "польши", "польше", "польшу", "польшей",
            "чехия", "чехии", "чехию", "чехией", "грузия", "грузии", "грузию", "грузией", "корея", "кореи", "корее", "корею", "кореей",
            "африка", "африки", "африке", "африку", "африкой", "сочи", "тольятти", "кемерово", "иваново", "токио", "тбилиси", "баку", "чикаго", "майами", "торонто",
            "чебоксары", "чебоксар", "чебоксарах", "чебоксарам", "химки", "химок", "химках", "грозный", "грозном", "грозного",
            "ярославль", "ярославля", "ярославле", "ярославлю", "ставрополь", "ставрополя", "ставрополе", "ставрополю",
            "йошкар-ола", "йошкар-оле", "йошкар-олы", "йошкар-олу", "нижний", "нижнем", "нижнего",
        })
            set.Add(geo);

        // Remove ambiguous common Russian nouns so we never misfire
        foreach (var amb in new[]
        {
            "вера", "веры", "вере", "веру", "верой",
            "любовь", "любви", "любовью",
            "надежда", "надежды", "надежде", "надежду", "надеждой",
            "слава", "славы", "славе", "славу", "славой",
            "роман", "романа", "роману", "романом", "романе",
            "лев", "льва", "льву", "львом", "льве",
            "орёл", "орел", "орла", "орлу", "орлом", "орле",
            "мир", "мира", "миру", "миром", "мире",
            "иг", "ига", "иге", "игу", "игой", "игей", "астраха", "астрахи", "астрахе", "астраху", "астрахой", "астрахей",
            "ряза", "рязи", "рязе", "рязу", "рязой", "рязей", "грузия", "нижний", "нижнем", "нижнего",
        })
            set.Remove(amb);

        // Keep "грузия" & forms
        set.Add("грузия"); set.Add("грузии"); set.Add("грузию"); set.Add("грузией");

        return set;
    }

    private static HashSet<string> BuildEnProperNouns() => new(StringComparer.OrdinalIgnoreCase)
    {
        "moscow", "london", "paris", "berlin", "madrid", "rome", "prague", "vienna", "warsaw",
        "istanbul", "dubai", "tokyo", "beijing", "seoul", "chicago", "miami", "sydney", "toronto",
        "washington", "california", "texas", "florida", "russia", "ukraine", "belarus", "kazakhstan",
        "germany", "france", "italy", "spain", "poland", "turkey", "china", "japan", "korea",
        "india", "america", "canada", "australia", "england", "europe", "asia", "africa",
        "monday", "tuesday", "wednesday", "thursday", "friday", "saturday", "sunday",
        "january", "february", "april", "june", "july", "august", "september", "october", "november", "december",
        "windows", "github", "google", "microsoft", "apple", "telegram", "discord", "youtube",
    };

    private static Dictionary<string, string> BuildYoMap()
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        void Add(string withYo) => map[withYo.Replace('ё', 'е')] = withYo;
        void AddAdj(string stemYo)
        {
            foreach (var e in new[] { "ый", "ая", "ое", "ые", "ого", "ому", "ым", "ом", "ую", "ой", "ых", "ыми" })
                Add(stemYo + e);
        }
        void AddAdjSoft(string stemYo) // лёгкий, чёткий
        {
            foreach (var e in new[] { "ий", "ая", "ое", "ие", "ого", "ому", "им", "ом", "ую", "ой", "их", "ими" })
                Add(stemYo + e);
        }
        void AddNounMasc(string stemYo)
        {
            foreach (var e in new[] { "", "а", "у", "ом", "е", "ы", "ов", "ам", "ами", "ах" })
                Add(stemYo + e);
        }
        void AddVerbEt(string stemYo) // живёт, идёт, берёт...
        {
            foreach (var e in new[] { "ёт", "ём", "ёте", "ёшь", "ётся", "ёмся", "ётесь", "ёшься" })
                Add(stemYo + e);
        }

        // Top unambiguous words
        foreach (var w in new[]
        {
            "ещё", "всё-таки", "вперёд", "всерьёз", "причём", "нипочём", "почём", "вдвоём", "втроём",
            "живьём", "напролёт", "ёлки-палки", "трёх", "четырёх", "её", "неё", "моё", "твоё", "своё",
            "пришёл", "ушёл", "пошёл", "нашёл", "прошёл", "дошёл", "зашёл", "подошёл", "перешёл", "произошёл", "обошёл",
            "нёс", "принёс", "отнёс", "перенёс", "вёз", "привёз", "отвёз", "замёрз", "стёр",
            "привёл", "провёл", "перевёл", "завёл", "навёл", "подвёл", "приобрёл", "изобрёл",
            "лёд", "мёд", "мёда", "мёду", "мёдом", "клён", "ёж", "ёжик", "ёжика", "пёс", "чёрт",
            "ёлка", "ёлки", "ёлке", "ёлку", "ёлкой", "тётя", "тёти", "тёте", "тётю", "тётей",
            "свёкла", "свёклы", "свёкле", "свёклу", "свёклой",
            "щётка", "щётки", "щётке", "щётку", "щёткой", "щёки", "щёк",
            "слёзы", "слёз", "слёзам", "слёзами", "слёзах",
            "звёзды", "звёзд", "звёздам", "звёздами", "звёздах",
            "колёса", "колёс", "колёсам", "колёсами", "колёсах",
            "вёдра", "вёдер", "зёрна", "зёрен", "брёвна", "брёвен", "рёбра", "рёбер", "гнёзда", "гнёзд", "вёсла", "пчёлы",
            "ребёнок", "ребёнка", "ребёнку", "ребёнком", "ребёнке",
            "котёнок", "котёнка", "котёнку", "котёнком",
            "учёба", "учёбы", "учёбе", "учёбу", "учёбой",
            "ковёр", "костёр", "шатёр", "кошелёк", "мотылёк", "огонёк", "денёк", "пенёк", "уголёк", "пузырёк", "зверёк", "паренёк",
            "везёт", "повезёт", "течёт", "печёт", "трёт", "умрёт", "цветёт", "плетёт", "метёт", "врёт", "врёшь", "врём", "врёте",
            "поёт", "поёшь", "поёте", // omit "поем" (ambiguous with поесть)
            "чёрно-белый", "чётко", "тепло" /* no ё */, "легко" /* no ё */, "серьёзно", "надёжно", "весело" /* no ё */, "дёшево", "определённо",
        })
        {
            if (w.Contains('ё')) Add(w);
        }

        // Adjectives with ё
        foreach (var a in new[]
        {
            "зелён", "тёпл", "чёрн", "жёлт", "тёмн", "тяжёл", "весёл", "серьёзн", "надёжн",
            "твёрд", "определённ", "дешёв", "четвёрт", "учён", "солён", "варён", "жарен" /* no */,
            "удивлённ", "влюблённ", "смущённ", "разрешённ", "запрещённ", "включённ", "выключённ",
        })
        {
            if (a.Contains('ё')) AddAdj(a);
        }
        foreach (var a in new[] { "лёгк", "чётк", "жёстк" }) AddAdjSoft(a);

        // Nouns with ё
        foreach (var n in new[]
        {
            "самолёт", "вертолёт", "полёт", "перелёт", "взлёт", "счёт", "отчёт", "расчёт", "учёт", "зачёт", "почёт",
            "приём", "объём", "подъём", "разъём", "проём", "водоём", "наём",
            "актёр", "режиссёр", "тренажёр", "дирижёр", "шахтёр", "шофёр", "партнёр", "боксёр", "стажёр", "волонтёр", "монтёр", "контролёр",
            "чертёж", "платёж", "крепёж", "намёк", "упрёк", "посёлок", "перекрёсток",
        })
            AddNounMasc(n);

        // Verbs with -ёт/-ём/-ёте/-ёшь
        foreach (var v in new[]
        {
            "жив", "ид", "прид", "пойд", "дойд", "уйд", "найд", "пройд", "подойд", "произойд",
            "возьм", "пойм", "начн", "верн", "принес", "отнес", "перенес", "жд", "подожд",
            "да", "отда", "переда", "прода", "созда", "вста", "оста", "доста", "уста",
            "пь", "бь", "ль", "шь", "зов", "позов", "назов", "бер", "собер", "убер",
            "раст", "жм", "нажм", "привед", "провед", "перевед", "завед",
            "упад", "попад", "пропад", "клад", "украд", "нес", "вез", "привез", "отвез",
        })
            AddVerbEt(v);

        // Remove any accidental ambiguous keys
        foreach (var amb in new[] { "все", "поем", "моем", "весел", "небо", "узнаем", "передохнем", "совершенен" })
            map.Remove(amb);

        return map;
    }

    private static Dictionary<string, string> BuildColloquialRu() => new(StringComparer.OrdinalIgnoreCase)
    {
        ["ихний"] = "их", ["ихняя"] = "их", ["ихнее"] = "их", ["ихние"] = "их",
        ["ихнего"] = "их", ["ихнему"] = "их", ["ихним"] = "их", ["ихнем"] = "их",
        ["ихнюю"] = "их", ["ихней"] = "их", ["ихних"] = "их", ["ихними"] = "их",
        ["евонный"] = "его", ["евонная"] = "его", ["евонное"] = "его", ["евонные"] = "его", ["евоного"] = "его",
        ["ейный"] = "её", ["ейная"] = "её", ["ейное"] = "её", ["ейные"] = "её",
        ["ложить"] = "класть", ["ложит"] = "кладёт", ["ложишь"] = "кладёшь",
        ["ложим"] = "кладём", ["ложите"] = "кладёте", ["ложат"] = "кладут",
        ["зделал"] = "сделал", ["зделала"] = "сделала", ["зделали"] = "сделали",
        ["зделаю"] = "сделаю", ["зделает"] = "сделает", ["зделать"] = "сделать",
        ["вообщем"] = "в общем", ["вобщем"] = "в общем", ["вобще"] = "вообще",
        ["врятли"] = "вряд ли", ["врядли"] = "вряд ли",
        ["извеняюсь"] = "извиняюсь", ["извени"] = "извини", ["извените"] = "извините",
        ["пожалуста"] = "пожалуйста", ["пожалуйсто"] = "пожалуйста",
        ["здраствуйте"] = "здравствуйте", ["здраствуй"] = "здравствуй",
        ["симпатишный"] = "симпатичный", ["координально"] = "кардинально",
        ["черезчур"] = "чересчур", ["досвидания"] = "до свидания", ["досвиданья"] = "до свидания",
        ["помоему"] = "по-моему", ["потвоему"] = "по-твоему",
        ["незачто"] = "не за что", ["что-бы"] = "чтобы", ["как-бы"] = "как бы",
        ["агенство"] = "агентство", ["будующее"] = "будущее", ["будующий"] = "будущий",
        ["следущий"] = "следующий", ["придти"] = "прийти",
        ["выйграть"] = "выиграть", ["выйграл"] = "выиграл", ["выйграла"] = "выиграла", ["выйграли"] = "выиграли",
        ["пробывать"] = "пробовать", ["попробывать"] = "попробовать", ["попробывал"] = "попробовал",
    };
}
