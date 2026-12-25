using System.Collections.Concurrent;

namespace SMonitor.Core.Typing;

/// <summary>
/// Lightweight offline prefix word predictor for cursor autocomplete hints.
/// Combines a curated RU/EN high-frequency dictionary with words learned from the user's own typing.
/// </summary>
public sealed class WordPredictor
{
    private readonly ConcurrentDictionary<string, int> _ruPersonal = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, int> _enPersonal = new(StringComparer.OrdinalIgnoreCase);

    private static readonly string[] RuCommon =
    {
        "приложение", "программа", "сообщение", "пожалуйста", "здравствуйте", "обязательно",
        "информация", "настройка", "настройки", "компьютер", "документ", "документы",
        "результат", "возможность", "получилось", "получится", "отправил", "отправить",
        "посмотреть", "проверить", "написать", "рассказать", "интересно", "правильно",
        "нормально", "понятно", "конечно", "спасибо", "извините", "договорились",
        "подскажи", "подскажите", "сегодня", "завтра", "понедельник", "вторник",
        "четверг", "пятница", "суббота", "воскресенье", "уведомление", "обновление",
        "обновления", "переключение", "клавиатура", "раскладка", "автокоррекция",
        "скриншот", "скриншоты", "монитор", "мониторы", "поддержка", "разработка",
        "исправление", "презентация", "совещание", "работает", "сделаем", "подтвердить",
        "загрузить", "установить", "использовать", "перезагрузить", "проблема", "вопрос",
        "ответ", "время", "сейчас", "потом", "раньше", "позже", "быстро", "медленно",
        "красиво", "удобно", "отлично", "замечательно", "прекрасно", "действительно",
        "вероятно", "наверное", "например", "кстати", "вообще", "поэтому", "потому",
        "который", "которая", "которые", "сколько", "почему", "откуда", "никогда",
        "всегда", "иногда", "обычно", "сначала", "наконец", "просто", "точно", "нужно",
        "можно", "нельзя", "хочется", "нравится", "думаю", "знаешь", "видишь", "слышишь",
        "помнишь", "будешь", "можешь", "хочешь", "делаешь", "говоришь", "привет",
        "хорошо", "плохо", "много", "немного", "слишком", "достаточно", "необходимо",
        "интернет", "телефон", "браузер", "страница", "кнопка", "окно", "панель",
        "список", "таблица", "график", "картинка", "изображение", "видео", "аудио",
        "файл", "папка", "архив", "ссылка", "адрес", "почта", "пароль", "аккаунт",
        "пользователь", "администратор", "сервер", "клиент", "система", "версия",
        "релиз", "проект", "задача", "задачи", "команда", "компания", "работа",
        "офис", "встреча", "звонок", "письмо", "отчёт", "план", "график", "бюджет",
        "договор", "оплата", "доставка", "магазин", "заказ", "клиент", "сервис",
        "качество", "безопасность", "производительность", "интерфейс", "дизайн",
        "прозрачность", "анимация", "оформление", "тема", "градиент", "экран",
        "курсор", "буфер", "история", "поиск", "фильтр", "сортировка", "удалить",
        "сохранить", "отменить", "применить", "закрыть", "открыть", "добавить",
        "изменить", "создать", "выбрать", "перейти", "вернуться", "продолжить",
        "завершить", "выполнить", "запустить", "остановить", "переместить", "скопировать",
        "вставить", "вырезать", "выделить", "очистить", "обновить", "скачать",
        "подключить", "отключить", "включить", "выключить", "настроить", "проверка",
        "ошибка", "ошибки", "исправлено", "добавлено", "улучшено", "готово",
        "подожди", "подождите", "минуту", "минутку", "секунду", "секундочку",
        "позвони", "напиши", "скинь", "пришли", "покажи", "помоги", "помогите",
        "объясни", "расскажи", "спроси", "уточни", "проверь", "посмотри",
        "внимательно", "аккуратно", "спокойно", "серьёзно", "честно", "откровенно",
        "приблизительно", "примерно", "буквально", "фактически", "практически",
        "теоретически", "автоматически", "вручную", "одновременно", "последовательно",
        "самостоятельно", "дополнительно", "предварительно", "окончательно",
        "благодарю", "поздравляю", "извиняюсь", "согласен", "согласна", "уверен", "уверена",
        "надеюсь", "кажется", "оказывается", "получается", "приходится", "остаётся",
        "начинается", "заканчивается", "продолжается", "меняется", "появляется",
        "исчезает", "происходит", "случается", "выглядит", "звучит", "работают",
        "москва", "санкт-петербург", "новосибирск", "екатеринбург", "краснодар",
        "владивосток", "калининград", "нижний", "казань", "самара", "воронеж",
    };

    private static readonly string[] EnCommon =
    {
        "application", "configuration", "documentation", "information", "development",
        "environment", "performance", "immediately", "understand", "everything",
        "something", "anything", "nothing", "tomorrow", "yesterday", "available",
        "important", "different", "following", "including", "regarding", "wonderful",
        "beautiful", "experience", "suggestion", "notification", "clipboard", "screenshot",
        "keyboard", "monitor", "settings", "download", "install", "restart", "update",
        "updates", "project", "problem", "question", "answer", "message", "please",
        "thanks", "thank", "welcome", "because", "however", "although", "between",
        "through", "without", "another", "before", "should", "would", "could",
        "might", "actually", "probably", "definitely", "certainly", "especially",
        "generally", "usually", "already", "always", "never", "sometimes", "together",
        "meeting", "schedule", "calendar", "document", "account", "password",
        "computer", "windows", "browser", "internet", "address", "company", "service",
        "support", "version", "release", "feature", "features", "improvement",
        "interface", "transparency", "animation", "gradient", "shortcut", "shortcuts",
        "automatically", "manually", "completely", "successfully", "unfortunately",
        "implementation", "architecture", "repository", "production", "background",
    };

    public void Learn(string lang, string word)
    {
        if (word.Length < 5 || word.Length > 32) return;
        if (!word.All(c => char.IsLetter(c) || c == '-')) return;
        var dict = lang == "ru" ? _ruPersonal : lang == "en" ? _enPersonal : null;
        if (dict == null) return;
        string lower = word.ToLowerInvariant();
        if (dict.Count > 2500 && !dict.ContainsKey(lower)) return;
        dict.AddOrUpdate(lower, 1, (_, c) => Math.Min(c + 1, 1000));
    }

    /// <summary>
    /// Predicts a completion for <paramref name="prefix"/> (at least 4 letters).
    /// Returns (fullWord, suffixToInsert) or null if no strong completion exists.
    /// </summary>
    public (string FullWord, string Suffix)? Predict(string lang, string prefix)
    {
        if (prefix.Length < 4 || prefix.Length > 24) return null;
        if (!prefix.All(char.IsLetter)) return null;

        string lower = prefix.ToLowerInvariant();
        var personal = lang == "ru" ? _ruPersonal : lang == "en" ? _enPersonal : null;
        var builtIn = lang == "ru" ? RuCommon : lang == "en" ? EnCommon : null;
        if (builtIn == null || personal == null) return null;

        // 1) Check user's own frequently typed words first (count >= 2)
        string? bestPersonal = null;
        int bestCount = 1;
        foreach (var kv in personal)
        {
            if (kv.Value > bestCount
                && kv.Key.Length >= lower.Length + 2
                && kv.Key.StartsWith(lower, StringComparison.Ordinal))
            {
                bestCount = kv.Value;
                bestPersonal = kv.Key;
            }
        }
        if (bestPersonal != null)
            return FormatMatch(prefix, bestPersonal);

        // 2) Built-in high-frequency list (prefer shorter/more common match; avoid ambiguous when too many matches on 4 chars)
        string? firstMatch = null;
        int matchCount = 0;
        foreach (var word in builtIn)
        {
            if (word.Length >= lower.Length + 2 && word.StartsWith(lower, StringComparison.Ordinal))
            {
                matchCount++;
                firstMatch ??= word;
                if (matchCount > 3) break;
            }
        }

        if (firstMatch == null) return null;
        if (lower.Length == 4 && matchCount > 3) return null; // wait for 1 more char when too ambiguous

        return FormatMatch(prefix, firstMatch);
    }

    private static (string FullWord, string Suffix) FormatMatch(string prefix, string matchLower)
    {
        string suffix = matchLower[prefix.Length..];
        if (prefix.All(char.IsUpper))
            suffix = suffix.ToUpperInvariant();
        return (prefix + suffix, suffix);
    }
}
