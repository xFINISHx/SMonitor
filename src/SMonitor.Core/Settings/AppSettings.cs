using CommunityToolkit.Mvvm.ComponentModel;

namespace SMonitor.Core.Settings;

public enum CursorMode { Remember, Center, KeepRelative }
public enum PasteMode { Off, Hold, Always }
public enum PopupPosition { Caret, Cursor, ScreenCenter }
public enum Aggressiveness { Off, Conservative, Normal, Bold }
public enum ThemeMode { Dark, Light, System, Ios, VistaGlass }
public enum BackdropMode { Acrylic, Mica, None }
public enum SoundStyle { Click, Tick, Pop }
public enum AppLanguage { System, Ru, En }

public sealed partial class GeneralSettings : ObservableObject
{
    [ObservableProperty] private bool autostart = true;
    [ObservableProperty] private bool startMinimized = true;
    [ObservableProperty] private bool closeToTray = true;
    [ObservableProperty] private AppLanguage language = AppLanguage.System;
    [ObservableProperty] private ThemeMode theme = ThemeMode.VistaGlass;
    [ObservableProperty] private BackdropMode backdrop = BackdropMode.Acrylic;
    [ObservableProperty] private bool transparency = true;
    [ObservableProperty] private bool animations = true;
    [ObservableProperty] private bool firstRunShown;
    [ObservableProperty] private bool welcomeShown;
    [ObservableProperty] private string lastSeenVersion = "";
}

public sealed partial class MonitorSettings : ObservableObject
{
    [ObservableProperty] private bool enabled = true;
    [ObservableProperty] private string nextHotkey = "Ctrl+Alt+Right";
    [ObservableProperty] private string prevHotkey = "Ctrl+Alt+Left";
    [ObservableProperty] private string moveWindowNextHotkey = "Ctrl+Alt+Shift+Right";
    [ObservableProperty] private string moveWindowPrevHotkey = "Ctrl+Alt+Shift+Left";
    [ObservableProperty] private string modeToggleHotkey = "Ctrl+Alt+M";
    [ObservableProperty] private string modeInternalHotkey = "Ctrl+Alt+F1";
    [ObservableProperty] private string modeExternalHotkey = "Ctrl+Alt+F2";
    [ObservableProperty] private string modeExtendHotkey = "Ctrl+Alt+F3";
    [ObservableProperty] private string modeCloneHotkey = "Ctrl+Alt+F4";
    /// <summary>Modifier for direct jump: Modifier+1..9 jumps to monitor N, Modifier+Shift+N moves window.</summary>
    [ObservableProperty] private string jumpModifier = "Ctrl+Alt";
    [ObservableProperty] private CursorMode cursorMode = CursorMode.Remember;
    [ObservableProperty] private bool focusWindow = true;
    [ObservableProperty] private bool wrapAround = true;
    [ObservableProperty] private bool showOverlay = true;
    [ObservableProperty] private int overlayMs = 900;
}

public sealed partial class ClipboardSettings : ObservableObject
{
    [ObservableProperty] private bool enabled = true;
    [ObservableProperty] private bool captureText = true;
    [ObservableProperty] private bool captureImages = true;
    [ObservableProperty] private bool captureFiles = true;
    [ObservableProperty] private int maxItems = 1000;
    [ObservableProperty] private int maxImageMb = 25;
    [ObservableProperty] private int retentionDays = 30;
    [ObservableProperty] private bool ocrEnabled = true;
    [ObservableProperty] private string excludedApps = "KeePass;KeePassXC;1Password;Bitwarden;LastPass;Dashlane;NordPass;Enpass";
    [ObservableProperty] private PasteMode pasteMode = PasteMode.Hold;
    [ObservableProperty] private int holdMs = 320;
    [ObservableProperty] private string popupHotkey = "Ctrl+Alt+V";
    [ObservableProperty] private string historyHotkey = "Ctrl+Alt+H";
    [ObservableProperty] private int popupItems = 7;
    [ObservableProperty] private PopupPosition popupPosition = PopupPosition.Caret;
    [ObservableProperty] private int popupAutoCloseSec = 12;
    [ObservableProperty] private bool paused;
}

public sealed partial class TypingSettings : ObservableObject
{
    [ObservableProperty] private bool enabled = true;
    [ObservableProperty] private bool fixLayout = true;
    [ObservableProperty] private bool fixTypos = true;
    [ObservableProperty] private bool switchLayout = true;
    [ObservableProperty] private bool undoWithBackspace = true;
    [ObservableProperty] private bool cursorHints = true;
    [ObservableProperty] private bool fixSplitSpaces = true;
    [ObservableProperty] private bool fixNamesAndCities = true;
    [ObservableProperty] private bool fixSentenceStart = true;
    [ObservableProperty] private bool fixDoubleCaps = true;
    [ObservableProperty] private bool fixCommas = true;
    [ObservableProperty] private bool fixEndings = true;
    [ObservableProperty] private bool fixYo = true;
    [ObservableProperty] private bool fixDuplicateWords = true;
    [ObservableProperty] private bool sound = true;
    [ObservableProperty] private int soundVolume = 60;
    [ObservableProperty] private SoundStyle soundStyle = SoundStyle.Click;
    [ObservableProperty] private bool english = true;
    [ObservableProperty] private bool russian = true;
    [ObservableProperty] private int minWordLength = 3;
    [ObservableProperty] private Aggressiveness aggressiveness = Aggressiveness.Conservative;
    [ObservableProperty] private bool disableInFullscreen = true;
    [ObservableProperty] private string excludedApps = "WindowsTerminal;cmd;powershell;pwsh;conhost;devenv;Code;idea64;pycharm64;webstorm64;rider64;clion64;sublime_text;nvim;vim;putty;mstsc;vmware;VirtualBoxVM;javaw";
    [ObservableProperty] private string convertWordHotkey = "Pause";
    [ObservableProperty] private string convertLineHotkey = "Shift+Pause";
    [ObservableProperty] private string ignoredWords = "";
}

public sealed partial class UpdateSettings : ObservableObject
{
    /// <summary>HTTP(S) folder with the Velopack release feed, or a GitHub repository URL.</summary>
    [ObservableProperty] private string sourceUrl = "";
    [ObservableProperty] private bool autoCheck = true;
    [ObservableProperty] private bool autoDownload = true;
    [ObservableProperty] private int intervalHours = 6;
    [ObservableProperty] private bool includePrerelease;
    [ObservableProperty] private string pendingReleaseNotesVersion = "";
    [ObservableProperty] private string pendingReleaseNotes = "";
}

public sealed class AppSettings
{
    public GeneralSettings General { get; set; } = new();
    public MonitorSettings Monitors { get; set; } = new();
    public ClipboardSettings Clipboard { get; set; } = new();
    public TypingSettings Typing { get; set; } = new();
    public UpdateSettings Updates { get; set; } = new();
}
