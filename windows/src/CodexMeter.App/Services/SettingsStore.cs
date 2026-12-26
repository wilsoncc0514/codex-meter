using System.Text.Json;

namespace CodexMeter.App.Services;

public sealed class AppStateData
{
    public bool PublicNewsEnabled { get; set; }
    public bool NotificationsEnabled { get; set; } = true;
    public int VoiceBroadcastIntervalMinutes { get; set; } = 1;
    public List<string> NotifiedRecoveryFingerprints { get; set; } = [];

}

public sealed class SettingsStore
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    private readonly string _stateFilePath;
    private readonly object _lock = new();
    private AppStateData _data;

    public SettingsStore()
    {
        var dir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "CodexMeter");
        Directory.CreateDirectory(dir);
        _stateFilePath = Path.Combine(dir, "state.json");
        _data = LoadFromDisk();
    }

    public AppStateData Current
    {
        get { lock (_lock) return _data; }
    }

    public void Save(Action<AppStateData> mutate)
    {
        lock (_lock)
        {
            mutate(_data);
            try
            {
                var json = JsonSerializer.Serialize(_data, JsonOptions);
                File.WriteAllText(_stateFilePath, json);
            }
            catch
            {
                // Best effort persistence.
            }
        }
    }

    private AppStateData LoadFromDisk()
    {
        try
        {
            if (!File.Exists(_stateFilePath)) return new AppStateData();
            var json = File.ReadAllText(_stateFilePath);
            return JsonSerializer.Deserialize<AppStateData>(json) ?? new AppStateData();
        }
        catch
        {
            return new AppStateData();
        }
    }
}
