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
