using System.IO;
using System.IO.Pipes;
using Velopack;

namespace SMonitor.App;

public static class Program
{
    public const string AppId = "SMonitor";
    private static readonly string PipeName = "SMonitor.Pipe." + Environment.UserName;

    /// <summary>Raised (on a pool thread) when another process forwards its command line to us.</summary>
    public static event Action<string[]>? CommandReceived;
    private static readonly List<string[]> EarlyCommands = new();
    private static bool _appReady;

    [STAThread]
    public static int Main(string[] args)
    {
        // Must be first: handles Velopack install/update/uninstall hooks and may exit the process.
        VelopackApp.Build()
            .OnBeforeUninstallFastCallback(_ => Services.Autostart.Set(false))
            .Run();

        using var mutex = new Mutex(true, "Local\\SMonitor.Singleton." + Environment.UserName, out bool first);
        if (!first)
        {
            ForwardToRunningInstance(args);
            return 0;
        }

        StartPipeServer();
        var app = new App(args);
        app.InitializeComponent();
        return app.Run();
    }

    public static void MarkReady()
    {
        List<string[]> pending;
        lock (EarlyCommands) { _appReady = true; pending = new(EarlyCommands); EarlyCommands.Clear(); }
        foreach (var p in pending) CommandReceived?.Invoke(p);
    }

    private static void ForwardToRunningInstance(string[] args)
    {
        // If started without arguments the user expects the window to appear.
        var payload = args.Length == 0 ? "--show" : string.Join('\u001f', args);
        for (int attempt = 0; attempt < 5; attempt++)
        {
            try
            {
                using var client = new NamedPipeClientStream(".", PipeName, PipeDirection.Out);
                client.Connect(1500);
                using var w = new StreamWriter(client) { AutoFlush = true };
                w.Write(payload);
                return;
            }
            catch { Thread.Sleep(200); }
        }
    }

    private static void StartPipeServer()
    {
        var t = new Thread(() =>
        {
            while (true)
            {
                try
                {
                    using var server = new NamedPipeServerStream(PipeName, PipeDirection.In, 1, PipeTransmissionMode.Byte, PipeOptions.CurrentUserOnly);
                    server.WaitForConnection();
                    using var r = new StreamReader(server);
                    var text = r.ReadToEnd();
                    if (string.IsNullOrWhiteSpace(text)) continue;
                    var args = text.Split('\u001f', StringSplitOptions.RemoveEmptyEntries);
                    lock (EarlyCommands)
                    {
                        if (!_appReady) { EarlyCommands.Add(args); continue; }
                    }
                    CommandReceived?.Invoke(args);
                }
                catch { Thread.Sleep(250); }
            }
        }) { IsBackground = true, Name = "SMonitor.Pipe" };
        t.Start();
    }
}
