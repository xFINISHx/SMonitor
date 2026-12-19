using System.IO;
using System.Windows;
using SMonitor.App.Services;
using SMonitor.Core.Settings;

namespace SMonitor.App;

public partial class App : Application
{
    private readonly string[] _args;
    private AppServices? _svc;

    public App(string[] args)
    {
        _args = args;
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        ShutdownMode = ShutdownMode.OnExplicitShutdown;

        DispatcherUnhandledException += (_, ex) =>
        {
            LogCrash("Dispatcher", ex.Exception);
            ex.Handled = true;
        };
        AppDomain.CurrentDomain.UnhandledException += (_, ex) =>
        {
            if (ex.ExceptionObject is Exception err) LogCrash("AppDomain", err);
        };
        TaskScheduler.UnobservedTaskException += (_, ex) =>
        {
            LogCrash("Task", ex.Exception);
            ex.SetObserved();
        };

        _svc = new AppServices();
        _svc.Start();

        Program.CommandReceived += cmd => Dispatcher.BeginInvoke(() => _svc?.Commands.Execute(cmd));
        Program.MarkReady();

        bool hasCommand = _args.Any(a => a.ToLowerInvariant() is
            "--switch" or "--move" or "--mode" or "--monitors" or "--typing" or "--clipboard" or "--history" or "--settings" or "--convert-word" or "--convert-line" or "--check-update" or "--quit" or "--show");

        if (hasCommand)
        {
            _svc.Commands.Execute(_args);
        }
        else if (!_args.Any(a => string.Equals(a, "--background", StringComparison.OrdinalIgnoreCase)))
        {
            var g = _svc.Settings.Current.General;
            var curVer = UpdateService.CurrentVersion;
            bool isFreshInstall = !_svc.Settings.FileExistedOnStartup
                || (!g.FirstRunShown && !g.WelcomeShown && string.IsNullOrEmpty(g.LastSeenVersion));
            bool isUpdated = !isFreshInstall && !string.Equals(g.LastSeenVersion, curVer, StringComparison.OrdinalIgnoreCase);

            if (isFreshInstall || isUpdated || !g.StartMinimized)
                _svc.Commands.ShowMain();
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _svc?.Dispose();
        _svc = null;
        base.OnExit(e);
    }

    private static void LogCrash(string area, Exception ex)
    {
        try
        {
            var dir = SettingsService.DefaultDataDir;
            Directory.CreateDirectory(dir);
            File.AppendAllText(Path.Combine(dir, "crash.log"),
                $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] [{area}] {ex}\r\n\r\n");
        }
        catch { }
    }
}
