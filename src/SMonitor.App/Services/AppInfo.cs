using System.Diagnostics;
using SMonitor.Core.Settings;

namespace SMonitor.App.Services;

public static class AppInfo
{
    public const string Author = "FINISH";
    public const string DonateUrl = "https://spasibomir.ru/pay/36857";

    public static void OpenDonatePage()
    {
        try
        {
            Process.Start(new ProcessStartInfo(DonateUrl) { UseShellExecute = true });
        }
        catch { }
    }

    public static string GetWhatsNew(string version, UpdateSettings? updateSettings = null)
    {
        if (string.Equals(version, "1.0.4", StringComparison.OrdinalIgnoreCase))
        {
            return Loc.T(
                "• Новые режимы автоисправления: Бережно / Баланс / Смело\n" +
                "• Подсказки у курсора (дописывание слов по Tab)\n" +
                "• Разделение слипшихся слов (приветкак → привет как)\n" +
                "• Блок «Знаки и заглавные»: имена и города, начало предложения, две заглавные, запятые, окончания, буква «ё» и удаление повторов слов\n" +
                "• Тема «Vista Градиент» выбрана темой по умолчанию",
                "• New auto-correction modes: Gentle / Balanced / Bold\n" +
                "• Cursor word completion hints (press Tab to accept)\n" +
                "• Split merged words (helloworld → hello world)\n" +
                "• Punctuation & capitalization rules: names & cities, sentence start, double caps, commas, endings, Russian «ё», and duplicate word removal\n" +
                "• Vista Gradient set as the default theme");
        }

        if (updateSettings != null
            && !string.Equals(version, "1.0.3", StringComparison.OrdinalIgnoreCase)
            && string.Equals(updateSettings.PendingReleaseNotesVersion, version, StringComparison.OrdinalIgnoreCase)
            && !string.IsNullOrWhiteSpace(updateSettings.PendingReleaseNotes))
        {
            return updateSettings.PendingReleaseNotes.Trim();
        }

        if (string.Equals(version, "1.0.3", StringComparison.OrdinalIgnoreCase))
        {
            return Loc.T(
                "• Исправление мелких багов\n• Добавлены новые темы оформления",
                "• Minor bug fixes\n• New visual themes added");
        }

        return Loc.T(
            "• Исправление мелких багов и улучшения стабильности",
            "• Minor bug fixes and stability improvements");
    }
}
