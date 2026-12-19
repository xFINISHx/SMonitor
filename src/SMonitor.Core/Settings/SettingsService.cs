using System.Text.Json;
using System.Text.Json.Serialization;

namespace SMonitor.Core.Settings;

/// <summary>Loads/saves <see cref="AppSettings"/> as JSON and raises <see cref="Changed"/> (debounced) on any change.</summary>
public sealed class SettingsService : IDisposable
{
    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
        PropertyNameCaseInsensitive = true,
    };

    private readonly string _path;
    private readonly object _gate = new();
    private Timer? _debounce;

    public AppSettings Current { get; private set; } = new();
    public bool FileExistedOnStartup { get; private set; }
    public event Action? Changed;

    public SettingsService(string path)
    {
        _path = path;
        Load();
        Hook();
    }

    public static string DefaultDataDir =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SMonitor");

    private void Load()
    {
        FileExistedOnStartup = File.Exists(_path);
        try
        {
            if (FileExistedOnStartup)
            {
                var loaded = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(_path), Json);
                if (loaded != null)
                {
                    if (loaded.General.Backdrop == BackdropMode.None)
                    {
                        loaded.General.Transparency = false;
                        loaded.General.Backdrop = BackdropMode.Acrylic;
                    }
                    Current = loaded;
                }
            }
        }
        catch
        {
            // Corrupt file: keep a backup and fall back to defaults.
            try { File.Copy(_path, _path + ".bad", true); } catch { }
            Current = new AppSettings();
        }
    }

    private void Hook()
    {
        foreach (var o in new System.ComponentModel.INotifyPropertyChanged[]
                 { Current.General, Current.Monitors, Current.Clipboard, Current.Typing, Current.Updates })
            o.PropertyChanged += (_, _) => OnAnyChanged();
    }

    private void OnAnyChanged()
    {
        lock (_gate)
        {
            _debounce?.Dispose();
            _debounce = new Timer(_ => { Save(); Changed?.Invoke(); }, null, 250, Timeout.Infinite);
        }
    }

    public void Save()
    {
        lock (_gate)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
                var tmp = _path + ".tmp";
                File.WriteAllText(tmp, JsonSerializer.Serialize(Current, Json));
                File.Move(tmp, _path, true);
            }
            catch { /* disk problems must never crash the app */ }
        }
    }

    public void Dispose() { _debounce?.Dispose(); Save(); }
}
