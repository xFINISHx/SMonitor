using System.Globalization;
using System.Windows;
using SMonitor.Core.Settings;

namespace SMonitor.App.Services;

/// <summary>Live Russian / English UI localization backed by merged XAML string dictionaries.</summary>
public static class Loc
{
    public static bool IsRussian { get; private set; } = true;
    public static event Action? LanguageChanged;

    public static bool ResolveIsRussian(AppLanguage lang) => lang switch
    {
        AppLanguage.Ru => true,
        AppLanguage.En => false,
        _ => CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("ru", StringComparison.OrdinalIgnoreCase),
    };

    public static void Apply(AppLanguage lang)
    {
        bool ru = ResolveIsRussian(lang);
        IsRussian = ru;

        var app = Application.Current;
        if (app != null)
        {
            var dictUri = new Uri(
                ru ? "pack://application:,,,/Resources/Lang/Strings.ru.xaml"
                   : "pack://application:,,,/Resources/Lang/Strings.en.xaml",
                UriKind.Absolute);

            var dicts = app.Resources.MergedDictionaries;
            int idx = -1;
            for (int i = 0; i < dicts.Count; i++)
            {
                if (dicts[i].Source?.OriginalString?.Contains("Resources/Lang/Strings.", StringComparison.OrdinalIgnoreCase) == true)
                {
                    idx = i;
                    break;
                }
            }

            var fresh = new ResourceDictionary { Source = dictUri };
            if (idx >= 0) dicts[idx] = fresh;
            else dicts.Add(fresh);
        }

        LanguageChanged?.Invoke();
    }

    public static string T(string ru, string en) => IsRussian ? ru : en;

    public static string Get(string key, string fallback = "") =>
        Application.Current?.TryFindResource(key) as string ?? fallback;
}
