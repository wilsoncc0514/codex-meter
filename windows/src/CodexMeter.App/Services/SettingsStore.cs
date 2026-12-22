using System.Text.Json;
using CodexMeter.Core.Models;

namespace CodexMeter.App.Services;

public sealed class AppStateData
{
    public bool PublicNewsEnabled { get; set; }
    public bool NotificationsEnabled { get; set; }
    public int VoiceBroadcastIntervalMinutes { get; set; } = 1;
    public List<string> NotifiedRecoveryFingerprints { get; set; } = [];

    public int? CachedRemainingPercent { get; set; }
    public int? CachedWeeklyRemainingPercent { get; set; }
    public DateTimeOffset? CachedResetDate { get; set; }
    public DateTimeOffset? CachedWeeklyResetDate { get; set; }
    public DateTimeOffset? CachedDataTimestamp { get; set; }
    public DateTimeOffset? CachedCheckedAt { get; set; }
    public int? CachedPrimaryWindowMinutes { get; set; }
    public int? CachedWeeklyWindowMinutes { get; set; }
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

    public QuotaSnapshot? LoadCachedSnapshot()
    {
        lock (_lock)
        {
            if (_data.CachedRemainingPercent is null ||
                _data.CachedWeeklyRemainingPercent is null ||
                _data.CachedResetDate is null ||
                _data.CachedWeeklyResetDate is null ||
                _data.CachedCheckedAt is null)
            {
                return null;
            }

            return new QuotaSnapshot
            {
                RemainingPercent = _data.CachedRemainingPercent.Value,
                WeeklyRemainingPercent = _data.CachedWeeklyRemainingPercent.Value,
                ResetDate = _data.CachedResetDate.Value,
                WeeklyResetDate = _data.CachedWeeklyResetDate.Value,
                DataTimestamp = _data.CachedDataTimestamp,
                CheckedAt = _data.CachedCheckedAt.Value,
                PrimaryWindowMinutes = _data.CachedPrimaryWindowMinutes ?? 300,
                WeeklyWindowMinutes = _data.CachedWeeklyWindowMinutes ?? 10_080,
                Diagnostic = QuotaDiagnostic.Ready,
                SourceName = "本机缓存",
                IsUnavailable = false
            };
        }
    }

    public void SaveCachedSnapshot(QuotaSnapshot snapshot)
    {
        if (snapshot.IsUnavailable) return;
        Save(d =>
        {
            d.CachedRemainingPercent = snapshot.RemainingPercent;
            d.CachedWeeklyRemainingPercent = snapshot.WeeklyRemainingPercent;
            d.CachedResetDate = snapshot.ResetDate;
            d.CachedWeeklyResetDate = snapshot.WeeklyResetDate;
            d.CachedDataTimestamp = snapshot.DataTimestamp;
            d.CachedCheckedAt = snapshot.CheckedAt;
            d.CachedPrimaryWindowMinutes = snapshot.PrimaryWindowMinutes;
            d.CachedWeeklyWindowMinutes = snapshot.WeeklyWindowMinutes;
        });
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
