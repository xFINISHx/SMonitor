using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using SMonitor.Core.Settings;
using Velopack;
using Velopack.Sources;

namespace SMonitor.App.Services;

/// <summary>
/// Zero-config remote updates via Velopack (GitHub Releases or static HTTPS feed).
/// Checks silently in the background, downloads delta packages, and updates in one click.
/// </summary>
public sealed partial class UpdateService : ObservableObject, IDisposable
{
    /// <summary>Built-in official release feed URL (e.g. https://github.com/owner/SMonitor).</summary>
    public const string BuiltInSourceUrl = "https://github.com/xFINISHx/SMonitor";

    private readonly UpdateSettings _s;
    private Timer? _timer;
    private UpdateInfo? _pending;
    private UpdateManager? _manager;
    private string _managerKey = "";
    private readonly SemaphoreSlim _gate = new(1, 1);

    [ObservableProperty] private string status = "";
    [ObservableProperty] private double progress;
    [ObservableProperty] private bool isBusy;
    [ObservableProperty] private bool readyToInstall;
    [ObservableProperty] private string? availableVersion;

    public bool HasUpdateAvailable => !string.IsNullOrEmpty(AvailableVersion);

    public event Action<string>? UpdateAvailable;
    public event Action<string>? UpdateReady;

    public UpdateService(UpdateSettings settings)
    {
        _s = settings;
        RefreshIdleStatus();
        Loc.LanguageChanged += RefreshIdleStatus;
    }

    public static string CurrentVersion
    {
        get
        {
            var v = typeof(UpdateService).Assembly.GetName().Version;
            return v == null ? "0.0.0" : $"{v.Major}.{v.Minor}.{v.Build}";
        }
    }

    private string EffectiveUrl =>
        !string.IsNullOrWhiteSpace(_s.SourceUrl) ? _s.SourceUrl.Trim() : BuiltInSourceUrl;

    private void RefreshIdleStatus()
    {
        if (IsBusy) return;
        if (ReadyToInstall && !string.IsNullOrEmpty(AvailableVersion))
        {
            Status = Loc.T(
                $"Версия {AvailableVersion} загружена и готова к установке",
                $"Version {AvailableVersion} is downloaded and ready to install");
            return;
        }
        if (!string.IsNullOrEmpty(AvailableVersion))
        {
            Status = Loc.T($"Доступна новая версия {AvailableVersion}", $"New version {AvailableVersion} is available");
            return;
        }
        if (string.IsNullOrEmpty(EffectiveUrl))
        {
            Status = Loc.T(
                "Обновления ещё не привязаны к репозиторию GitHub",
                "Updates are not linked to a GitHub repository yet");
            return;
        }
        Status = IsInstalled
            ? Loc.T($"Установлена актуальная версия ({CurrentVersion})", $"You are up to date (v{CurrentVersion})")
            : Loc.T("Для автообновления установите SMonitor через Setup.exe", "Install via Setup.exe to enable automatic updates");
    }

    private IUpdateSource? CreateSource()
    {
        var url = EffectiveUrl;
        if (url.Length == 0) return null;
        if (url.Contains("github.com", StringComparison.OrdinalIgnoreCase))
            return new GithubSource(url, null, _s.IncludePrerelease);
        if (Directory.Exists(url)) return new SimpleFileSource(new DirectoryInfo(url));
        return new SimpleWebSource(url);
    }

    private UpdateManager? Manager()
    {
        var key = $"{EffectiveUrl}|{_s.IncludePrerelease}";
        if (_manager != null && key == _managerKey) return _manager;
        var src = CreateSource();
        if (src == null) return null;
        _manager = new UpdateManager(src);
        _managerKey = key;
        return _manager;
    }

    private bool? _isInstalled;
    public bool IsInstalled
    {
        get
        {
            if (_isInstalled.HasValue) return _isInstalled.Value;
            try
            {
                if (_manager != null) { _isInstalled = _manager.IsInstalled; return _isInstalled.Value; }
                var src = CreateSource() ?? new SimpleWebSource("https://localhost.invalid/");
                _isInstalled = new UpdateManager(src).IsInstalled;
                return _isInstalled.Value;
            }
            catch { return false; }
        }
    }

    public void StartBackgroundChecks()
    {
        _timer?.Dispose();
        _timer = new Timer(async _ =>
        {
            if (_s.AutoCheck) await CheckAsync(false);
        }, null, TimeSpan.FromSeconds(20), TimeSpan.FromHours(Math.Clamp(_s.IntervalHours, 1, 168)));
    }

    public async Task CheckAsync(bool manual)
    {
        if (!await _gate.WaitAsync(0)) return;
        try
        {
            IsBusy = true; Progress = 0;
            var mgr = Manager();
            if (mgr == null)
            {
                Status = Loc.T(
                    "Обновления ещё не привязаны к репозиторию GitHub",
                    "Updates are not linked to a GitHub repository yet");
                return;
            }
            if (!mgr.IsInstalled)
            {
                Status = Loc.T(
                    "Для автообновления установите SMonitor через Setup.exe",
                    "Install via Setup.exe to enable automatic updates");
                return;
            }

            Status = Loc.T("Проверка обновлений…", "Checking for updates…");
            var info = await mgr.CheckForUpdatesAsync();
            if (info == null)
            {
                _pending = null; ReadyToInstall = false; AvailableVersion = null;
                OnPropertyChanged(nameof(HasUpdateAvailable));
                Status = Loc.T($"Установлена последняя версия ({CurrentVersion})", $"You are up to date (v{CurrentVersion})");
                return;
            }

            _pending = info;
            AvailableVersion = info.TargetFullRelease.Version.ToString();
            if (!string.IsNullOrWhiteSpace(info.TargetFullRelease.NotesMarkdown))
            {
                _s.PendingReleaseNotesVersion = AvailableVersion ?? "";
                _s.PendingReleaseNotes = info.TargetFullRelease.NotesMarkdown;
            }
            OnPropertyChanged(nameof(HasUpdateAvailable));
            Status = Loc.T($"Доступна версия {AvailableVersion}", $"Version {AvailableVersion} is available");
            UpdateAvailable?.Invoke(AvailableVersion);

            if (_s.AutoDownload || manual)
                await DownloadCoreAsync(mgr, info);
        }
        catch (Exception ex)
        {
            Status = Loc.T("Не удалось проверить обновления: ", "Update check failed: ") + Short(ex);
        }
        finally { IsBusy = false; _gate.Release(); }
    }

    public async Task DownloadAndInstallAsync()
    {
        if (ReadyToInstall) { ApplyAndRestart(); return; }
        if (!await _gate.WaitAsync(0)) return;
        bool downloaded = false;
        try
        {
            IsBusy = true;
            var mgr = Manager();
            if (mgr == null || _pending == null) return;
            await DownloadCoreAsync(mgr, _pending);
            downloaded = ReadyToInstall;
        }
        catch (Exception ex)
        {
            Status = Loc.T("Ошибка загрузки: ", "Download failed: ") + Short(ex);
        }
        finally { IsBusy = false; _gate.Release(); }

        if (downloaded) ApplyAndRestart();
    }

    private async Task DownloadCoreAsync(UpdateManager mgr, UpdateInfo info)
    {
        var ver = info.TargetFullRelease.Version.ToString();
        Status = Loc.T($"Загрузка обновления {ver}…", $"Downloading update {ver}…");
        await mgr.DownloadUpdatesAsync(info, p => Progress = p);
        Progress = 100;
        ReadyToInstall = true;
        Status = Loc.T(
            $"Версия {ver} загружена и готова к установке",
            $"Version {ver} is downloaded and ready to install");
        UpdateReady?.Invoke(ver);
    }

    /// <summary>Applies the downloaded update right now and restarts the app.</summary>
    public void ApplyAndRestart()
    {
        if (_pending == null || _manager == null) return;
        _manager.ApplyUpdatesAndRestart(_pending.TargetFullRelease);
    }

    /// <summary>If an update is downloaded but the user did not restart, install it silently when the app exits.</summary>
    public void ApplyOnExit()
    {
        try
        {
            if (ReadyToInstall && _pending != null && _manager != null)
                _manager.WaitExitThenApplyUpdates(_pending.TargetFullRelease, true, false);
        }
        catch { }
    }

    private static string Short(Exception ex) => ex.Message.Length > 140 ? ex.Message[..140] + "…" : ex.Message;

    public void Dispose()
    {
        Loc.LanguageChanged -= RefreshIdleStatus;
        _timer?.Dispose();
    }
}
