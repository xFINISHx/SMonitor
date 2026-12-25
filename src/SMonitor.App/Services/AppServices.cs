using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;
using SMonitor.App.UI;
using SMonitor.App.UI.Controls;
using SMonitor.Core.Clipboard;
using SMonitor.Core.Input;
using SMonitor.Core.Monitors;
using SMonitor.Core.Settings;
using SMonitor.Core.Typing;
using Wpf.Ui.Appearance;
using Wpf.Ui.Controls;

namespace SMonitor.App.Services;

/// <summary>Composes and owns every core and UI service of the application.</summary>
public sealed class AppServices : IDisposable
{
    private bool _hotkeysSuspended;
    private ThemeMode? _appliedThemeMode;
    private bool? _appliedEffectiveDark;
    private bool? _appliedTransparency;
    private BackdropMode? _appliedBackdrop;
    private AppLanguage? _appliedLanguage;

    public SettingsService Settings { get; }
    public ClipStore Store { get; }
    public OcrService Ocr { get; }
    public OcrQueue OcrQueue { get; }
    public MonitorService Monitors { get; }
    public LayoutService Layouts { get; }
    public SpellService Spell { get; }
    public SoundService Sound { get; }
    public TypingService Typing { get; }
    public MessageWindow MessageWindow { get; }
    public HotkeyManager Hotkeys { get; }
    public ClipboardWatcher Watcher { get; }
    public ClipboardWriter Writer { get; }
    public PasteHoldHandler PasteHold { get; }
    public InputHook Hook { get; }
    public UpdateService Updates { get; }
    public AppCommands Commands { get; }

    public MainWindow MainWindow { get; }
    public PastePopupWindow Popup { get; }
    public MonitorOverlayWindow Overlay { get; }
    public CursorHintWindow HintWindow { get; }
    public TrayController Tray { get; }

    public AppServices()
    {
        var dataDir = SettingsService.DefaultDataDir;
        Settings = new SettingsService(System.IO.Path.Combine(dataDir, "settings.json"));
        var s = Settings.Current;
        _appliedLanguage = s.General.Language;
        Loc.Apply(s.General.Language);

        Layouts = new LayoutService(EnabledLangs);
        Store = new ClipStore(dataDir)
        {
            QueryVariants = token =>
            {
                var langs = Layouts.Installed.Keys.ToList();
                var list = new List<string>();
                foreach (var from in langs)
                    foreach (var to in langs)
                        if (from != to)
                            list.Add(Layouts.ConvertText(token, from, to));
                return list;
            }
        };

        Spell = new SpellService();
        _ = Spell.WarmUpAsync(new[] { "en", "ru" });
        Ocr = new OcrService(Spell);
        OcrQueue = new OcrQueue(Store, Ocr);
        if (s.Clipboard.OcrEnabled)
            Task.Run(() => OcrQueue.Backfill());

        Monitors = new MonitorService(s.Monitors);
        Sound = new SoundService();
        Typing = new TypingService(s.Typing, Layouts, Spell, Sound)
        {
            IsPasswordFocused = () => UiaHelper.IsPasswordFocused()
        };
        Typing.WordIgnored += word =>
        {
            if (string.IsNullOrWhiteSpace(word)) return;
            Application.Current?.Dispatcher?.BeginInvoke(() =>
            {
                var cur = Settings.Current.Typing.IgnoredWords ?? "";
                var parts = cur.Split(new[] { ';', ',', '\n' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
                if (!parts.Contains(word, StringComparer.OrdinalIgnoreCase))
                {
                    parts.Add(word);
                    Settings.Current.Typing.IgnoredWords = string.Join("; ", parts);
                }
            });
        };

        MessageWindow = new MessageWindow();
        Hotkeys = new HotkeyManager(MessageWindow);
        Watcher = new ClipboardWatcher(Store, s.Clipboard, OcrQueue, Monitors);
        Writer = new ClipboardWriter(Store, Watcher);
        MessageWindow.ClipboardUpdated += Watcher.OnClipboardUpdated;

        PasteHold = new PasteHoldHandler(
            () => Settings.Current.Clipboard.PasteMode,
            () => Settings.Current.Clipboard.HoldMs,
            () => Settings.Current.Clipboard.Enabled
                  && !Settings.Current.Clipboard.Paused
                  && Popup?.IsVisible != true
                  && Store.Count() > 0);
        PasteHold.ShowRequested += () => Application.Current?.Dispatcher?.BeginInvoke(() => Popup?.ShowPopup());

        Hook = new InputHook
        {
            KeyFilter = e => PasteHold.Handle(e) || Typing.OnKey(e),
            MouseButton = (_, _) => Typing.OnMouse(),
        };

        Updates = new UpdateService(s.Updates);
        Updates.UpdateAvailable += ver => Application.Current?.Dispatcher?.BeginInvoke(() =>
        {
            if (!Settings.Current.Updates.AutoDownload)
                Tray?.Notify(Loc.T("Доступно обновление SMonitor", "SMonitor Update Available"),
                    Loc.T($"Вышла новая версия {ver}. Нажмите для обновления.", $"Version {ver} is available. Click to update."));
            MainWindow?.RefreshUpdateBadge();
        });
        Updates.UpdateReady += ver => Application.Current?.Dispatcher?.BeginInvoke(() =>
        {
            Tray?.Notify(Loc.T("Обновление SMonitor готово", "SMonitor Update Ready"),
                Loc.T($"Версия {ver} загружена и готова к установке.", $"Version {ver} is downloaded and ready to install."));
            MainWindow?.RefreshUpdateBadge();
        });

        Commands = new AppCommands(this);

        Overlay = new MonitorOverlayWindow(this);
        Popup = new PastePopupWindow(this);
        HintWindow = new CursorHintWindow(this);
        MainWindow = new MainWindow(this);
        Tray = new TrayController(this);

        Typing.HintChanged += (prefix, suffix) => Application.Current?.Dispatcher?.BeginInvoke(() =>
            HintWindow.UpdateHint(prefix, suffix));

        HotkeyBox.RecordingChanged = SuspendHotkeys;

        Monitors.Switched += m => Application.Current?.Dispatcher?.BeginInvoke(() =>
        {
            if (Settings.Current.Monitors.ShowOverlay)
                Overlay.ShowMonitor(m, Monitors.GetLayout());
        });

        Settings.Changed += () => Application.Current?.Dispatcher?.BeginInvoke(ApplySettings);
    }

    private IEnumerable<string> EnabledLangs()
    {
        var t = Settings.Current.Typing;
        if (t.English) yield return "en";
        if (t.Russian) yield return "ru";
    }

    public void Start()
    {
        ApplySettings();
        Hook.Start();
        Updates.StartBackgroundChecks();
    }

    public void SuspendHotkeys(bool suspend)
    {
        _hotkeysSuspended = suspend;
        if (suspend) Hotkeys.Clear();
        else Hotkeys.Apply(Settings.Current, Commands);
    }

    public void ApplySettings()
    {
        var s = Settings.Current;
        Autostart.Set(s.General.Autostart);

        if (!_hotkeysSuspended)
            Hotkeys.Apply(s, Commands);

        Typing.UpdateHotkeys();
        Spell.SetUserWords((s.Typing.IgnoredWords ?? "")
            .Split(new[] { ';', ',', '\n' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));

        ShortcutService.ApplyJumpList(Monitors.GetLayout().Count);
        Tray.SyncChecks();
        ApplyLanguage(force: false);
        ApplyAppearance(force: false);
    }

    public void ApplyLanguage(bool force = false)
    {
        var lang = Settings.Current.General.Language;
        if (!force && _appliedLanguage == lang) return;
        _appliedLanguage = lang;
        Loc.Apply(lang);

        if (!_hotkeysSuspended)
            Hotkeys.Apply(Settings.Current, Commands);
        ShortcutService.ApplyJumpList(Monitors.GetLayout().Count);
        Tray.RebuildMenu();
        MainWindow.RefreshUpdateBadge();
    }

    public ThemeMode ResolveTheme(ThemeMode mode) => mode switch
    {
        ThemeMode.System => IsWindowsLightTheme() ? ThemeMode.Light : ThemeMode.Dark,
        _ => mode,
    };

    public void ApplyAppearance(bool force = false)
    {
        var g = Settings.Current.General;
        var resolved = ResolveTheme(g.Theme);
        bool isDark = resolved == ThemeMode.Dark;
        var wpfTheme = isDark ? ApplicationTheme.Dark : ApplicationTheme.Light;
        bool transparency = g.Transparency;
        var backdrop = g.Backdrop == BackdropMode.None ? BackdropMode.Acrylic : g.Backdrop;

        if (!force && _appliedThemeMode == resolved && _appliedEffectiveDark == isDark
            && _appliedTransparency == transparency && _appliedBackdrop == backdrop)
            return;

        try
        {
            if (force || _appliedEffectiveDark != isDark || _appliedThemeMode != resolved)
            {
                ApplicationThemeManager.Apply(wpfTheme, WindowBackdropType.None, updateAccent: true);
                if (resolved == ThemeMode.Ios)
                    ApplicationAccentColorManager.Apply(Color.FromRgb(0x00, 0x7A, 0xFF), ApplicationTheme.Light);
                else if (resolved == ThemeMode.VistaGlass)
                    ApplicationAccentColorManager.Apply(Color.FromRgb(0x02, 0x84, 0xC7), ApplicationTheme.Light);
                else
                    ApplicationAccentColorManager.ApplySystemAccent();
            }

            _appliedThemeMode = resolved;
            _appliedEffectiveDark = isDark;
            _appliedTransparency = transparency;
            _appliedBackdrop = backdrop;

            MainWindow.ApplyAppearance(resolved, isDark, transparency, backdrop);
            Popup.ApplyTheme(resolved, isDark);
            Overlay.ApplyTheme(resolved, isDark);
            HintWindow.ApplyTheme(resolved, isDark);
        }
        catch { }
    }

    private static bool IsWindowsLightTheme()
    {
        try
        {
            using var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return k?.GetValue("AppsUseLightTheme") is int v && v != 0;
        }
        catch { return false; }
    }

    public void Dispose()
    {
        Hook.Dispose();
        Hotkeys.Dispose();
        PasteHold.Dispose();
        Typing.Dispose();
        OcrQueue.Dispose();
        MessageWindow.Dispose();
        Updates.Dispose();
        Tray.Dispose();
        Sound.Dispose();
        Store.Dispose();
        Settings.Dispose();
    }
}
