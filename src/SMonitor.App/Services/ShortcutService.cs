using System.Diagnostics;
using System.IO;
using System.Windows.Shell;
using SMonitor.Core.Monitors;

namespace SMonitor.App.Services;

public sealed record ShortcutSpec(string Title, string Arguments, string Description);

/// <summary>Creates .lnk files and a taskbar jump list that trigger actions in the running app.</summary>
public static class ShortcutService
{
    public static IReadOnlyList<ShortcutSpec> BuildSpecs(int monitorCount)
    {
        var list = new List<ShortcutSpec>
        {
            new(Loc.T("SMonitor – Только 1-й экран", "SMonitor - 1st Screen Only"), "--mode internal",
                Loc.T("Переключить вывод только на 1-й монитор", "Switch output to 1st monitor only")),
            new(Loc.T("SMonitor – Только 2-й экран", "SMonitor - 2nd Screen Only"), "--mode external",
                Loc.T("Переключить вывод только на 2-й монитор", "Switch output to 2nd monitor only")),
            new(Loc.T("SMonitor – Переключить 1 ↔ 2", "SMonitor - Toggle 1 vs 2"), "--mode toggle",
                Loc.T("Быстро переключиться между 1-м и 2-м экраном", "Toggle output between 1st and 2nd screen")),
            new(Loc.T("SMonitor – Расширить экраны", "SMonitor - Extend Displays"), "--mode extend",
                Loc.T("Включить расширенный рабочий стол на оба монитора", "Extend desktop across displays")),
            new(Loc.T("SMonitor – Дублировать экраны", "SMonitor - Duplicate Displays"), "--mode clone",
                Loc.T("Дублировать изображение на оба монитора", "Duplicate output across displays")),
            new(Loc.T("SMonitor – следующий монитор", "SMonitor - Next Monitor"), "--switch next",
                Loc.T("Переключить курсор и фокус на следующий монитор", "Move cursor & focus to next monitor")),
            new(Loc.T("SMonitor – предыдущий монитор", "SMonitor - Previous Monitor"), "--switch prev",
                Loc.T("Переключить курсор и фокус на предыдущий монитор", "Move cursor & focus to previous monitor")),
            new(Loc.T("SMonitor – окно на следующий монитор", "SMonitor - Move Window Next"), "--move next",
                Loc.T("Перенести активное окно на следующий монитор", "Move active window to next monitor")),
            new(Loc.T("SMonitor – буфер обмена", "SMonitor - Paste Picker"), "--clipboard",
                Loc.T("Открыть выбор вставки", "Open animated paste picker")),
            new(Loc.T("SMonitor – история буфера", "SMonitor - Clipboard History"), "--history",
                Loc.T("Открыть историю буфера обмена", "Open clipboard history")),
        };
        for (int i = 1; i <= Math.Max(2, monitorCount); i++)
            list.Add(new(Loc.T($"SMonitor – монитор {i}", $"SMonitor - Monitor {i}"), $"--switch {i}",
                Loc.T($"Переключиться на монитор {i}", $"Switch to monitor {i}")));
        return list;
    }

    public static string DesktopDir => Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
    public static string StartMenuDir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "SMonitor");

    private static string Sanitize(string s) => string.Concat(s.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c));

    public static string CreateShortcut(ShortcutSpec spec, string folder)
    {
        Directory.CreateDirectory(folder);
        var exe = Environment.ProcessPath ?? throw new InvalidOperationException("No process path");
        var path = Path.Combine(folder, Sanitize(spec.Title) + ".lnk");
        var type = Type.GetTypeFromProgID("WScript.Shell") ?? throw new InvalidOperationException("WScript.Shell is not available");
        dynamic shell = Activator.CreateInstance(type)!;
        dynamic lnk = shell.CreateShortcut(path);
        lnk.TargetPath = exe;
        lnk.Arguments = spec.Arguments;
        lnk.WorkingDirectory = Path.GetDirectoryName(exe);
        lnk.Description = spec.Description;
        lnk.IconLocation = exe + ",0";
        lnk.WindowStyle = 7; // minimised – the command runs in the background instance
        lnk.Save();
        System.Runtime.InteropServices.Marshal.FinalReleaseComObject(lnk);
        System.Runtime.InteropServices.Marshal.FinalReleaseComObject(shell);
        return path;
    }

    public static int CreateAll(IEnumerable<ShortcutSpec> specs, string folder)
    {
        int n = 0;
        foreach (var s in specs) { CreateShortcut(s, folder); n++; }
        return n;
    }

    public static void ApplyJumpList(int monitorCount)
    {
        try
        {
            var exe = Environment.ProcessPath;
            if (exe == null) return;
            var jl = new JumpList { ShowRecentCategory = false, ShowFrequentCategory = false };
            foreach (var s in BuildSpecs(Math.Min(monitorCount, 4)))
                jl.JumpItems.Add(new JumpTask
                {
                    Title = s.Title.Replace("SMonitor – ", "").Replace("SMonitor - ", ""),
                    Description = s.Description,
                    ApplicationPath = exe,
                    Arguments = s.Arguments,
                    IconResourcePath = exe,
                });
            JumpList.SetJumpList(System.Windows.Application.Current, jl);
        }
        catch { }
    }
}
