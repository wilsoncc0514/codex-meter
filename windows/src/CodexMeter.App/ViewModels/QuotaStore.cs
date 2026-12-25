using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Forms;
using System.Windows.Threading;
using CodexMeter.Core.Models;
using CodexMeter.Core.Parsing;
using CodexMeter.Core.Recovery;
using CodexMeter.Core.Services;

namespace CodexMeter.App.ViewModels;

public sealed class QuotaStore : INotifyPropertyChanged, IDisposable
{
    private static readonly int[] AllowedVoiceIntervals = [1, 5, 10];

    private readonly SettingsStore _settings = new();
    private readonly HybridQuotaProvider _provider;
    private readonly AntigravityQuotaService _antigravity = new();
    private readonly WorkBuddyQuotaService _workBuddy = new();
    private readonly MuseQuotaService _muse = new();
    private readonly PublicResetNewsService _publicNews = new();
    private readonly SpeechBroadcastService _speech = new();
    private readonly NotificationBalloonService _notifications;

    private readonly QuotaRecoveryDetector _recoveryDetector = new();
    private readonly RecoveryAccountGate _recoveryGate = new();
    private readonly Dictionary<int, QuotaObservation> _recoveryObservations = [];
    private readonly Dictionary<int, QuotaRecoveryEvent> _pendingRecoveries = [];
    private readonly HashSet<int> _notifiedLevels = [];
    private readonly List<string> _notifiedRecoveryFingerprints;

    private readonly DispatcherTimer _mainTimer;
    private readonly DispatcherTimer _voiceTimer;
    private readonly DispatcherTimer _publicNewsTimer;
    private readonly DispatcherTimer _transientRetryTimer;
    private readonly DispatcherTimer _recoveryConfirmTimer;
    private readonly List<FileSystemWatcher> _sessionWatchers = [];
    private readonly Dispatcher _dispatcher;

    private CancellationTokenSource? _workBuddyCts;
    private int _workBuddyGeneration;
    private DateTimeOffset? _lastWorkBuddyRefresh;
    private CancellationTokenSource? _museCts;
    private int _museGeneration;
    private DateTimeOffset? _lastMuseRefresh;
    private Task? _antigravityTask;
    private DateTimeOffset? _lastAntigravityRefresh;
    private DateTimeOffset? _lastAntigravityReadyAt;
    private Task? _publicNewsTask;
    private Task? _codexRefreshTask;

    private DateTimeOffset _lastActivity = DateTimeOffset.UtcNow;
    private DateTimeOffset? _lastQuotaChange;
    private DateTimeOffset? _lastAutomaticCheck;
    private bool _speakAfterRefresh;

    private QuotaSnapshot _snapshot = QuotaSnapshot.Unavailable();
    private bool _isRefreshing;
    private int _completedRefreshSequence;
    private bool _voiceBroadcastEnabled;
    private int _voiceBroadcastIntervalMinutes;
    private bool _notificationsEnabled;
    private bool _launchAtLoginEnabled;
    private bool _publicNewsEnabled;
    private PublicResetNewsState _publicNewsState = PublicResetNewsState.Loading;
    private AntigravityStatus _antigravityStatus = AntigravityStatus.Loading;
    private AntigravitySource _antigravitySource = AntigravitySource.Unavailable;
    private bool _antigravityIsStale;
    private WorkBuddyStatus _workBuddyStatus = WorkBuddyStatus.Loading;
    private MuseStatus _museStatus = MuseStatus.Loading;
    private string? _settingsMessage;

    public event PropertyChangedEventHandler? PropertyChanged;
    public event Action<QuotaSnapshot>? RefreshCompleted;

    public QuotaStore(Dispatcher dispatcher, NotificationBalloonService notifications)
    {
        _dispatcher = dispatcher;
        _notifications = notifications;
        _provider = new HybridQuotaProvider(_settings);

        var saved = _settings.Current;
        _publicNewsEnabled = saved.PublicNewsEnabled;
        _notificationsEnabled = saved.NotificationsEnabled;
        _voiceBroadcastIntervalMinutes = AllowedVoiceIntervals.Contains(saved.VoiceBroadcastIntervalMinutes)
            ? saved.VoiceBroadcastIntervalMinutes : 1;
        _notifiedRecoveryFingerprints = [.. saved.NotifiedRecoveryFingerprints];
        _launchAtLoginEnabled = LaunchAtLoginService.IsEnabled();

        _mainTimer = new DispatcherTimer(DispatcherPriority.Background, _dispatcher) { Interval = TimeSpan.FromSeconds(60) };
        _mainTimer.Tick += (_, _) => OnMainTimerTick();

        _voiceTimer = new DispatcherTimer(DispatcherPriority.Background, _dispatcher);
        _voiceTimer.Tick += (_, _) => RequestVoiceBroadcast();

        _publicNewsTimer = new DispatcherTimer(DispatcherPriority.Background, _dispatcher) { Interval = TimeSpan.FromMinutes(15) };
        _publicNewsTimer.Tick += (_, _) => RefreshPublicNews();

        _transientRetryTimer = new DispatcherTimer(DispatcherPriority.Background, _dispatcher) { Interval = TimeSpan.FromSeconds(10) };
        _transientRetryTimer.Tick += (_, _) => { _transientRetryTimer.Stop(); Refresh(); };

        _recoveryConfirmTimer = new DispatcherTimer(DispatcherPriority.Background, _dispatcher) { Interval = TimeSpan.FromSeconds(8) };
        _recoveryConfirmTimer.Tick += (_, _) => { _recoveryConfirmTimer.Stop(); Refresh(); };
    }

    public QuotaSnapshot Snapshot { get => _snapshot; private set => SetField(ref _snapshot, value); }
    public bool IsRefreshing { get => _isRefreshing; private set => SetField(ref _isRefreshing, value); }
    public int CompletedRefreshSequence { get => _completedRefreshSequence; private set => SetField(ref _completedRefreshSequence, value); }
    public bool VoiceBroadcastEnabled { get => _voiceBroadcastEnabled; private set => SetField(ref _voiceBroadcastEnabled, value); }
    public int VoiceBroadcastIntervalMinutes { get => _voiceBroadcastIntervalMinutes; private set => SetField(ref _voiceBroadcastIntervalMinutes, value); }
    public bool NotificationsEnabled { get => _notificationsEnabled; private set => SetField(ref _notificationsEnabled, value); }
    public bool LaunchAtLoginEnabled { get => _launchAtLoginEnabled; private set => SetField(ref _launchAtLoginEnabled, value); }
    public bool PublicNewsEnabled { get => _publicNewsEnabled; private set => SetField(ref _publicNewsEnabled, value); }
    public PublicResetNewsState PublicNewsState { get => _publicNewsState; private set => SetField(ref _publicNewsState, value); }
    public AntigravityStatus AntigravityStatus { get => _antigravityStatus; private set => SetField(ref _antigravityStatus, value); }
    public AntigravitySource AntigravitySource { get => _antigravitySource; private set => SetField(ref _antigravitySource, value); }
    public bool AntigravityIsStale { get => _antigravityIsStale; private set => SetField(ref _antigravityIsStale, value); }
    public WorkBuddyStatus WorkBuddyStatus { get => _workBuddyStatus; private set => SetField(ref _workBuddyStatus, value); }
    public MuseStatus MuseStatus { get => _museStatus; private set => SetField(ref _museStatus, value); }
    public string? SettingsMessage { get => _settingsMessage; set => SetField(ref _settingsMessage, value); }

    public void Start()
    {
        Refresh(forceExternal: true);
        if (_publicNewsEnabled) StartPublicNews();
        StartSessionWatchers();
        _mainTimer.Start();
    }

    public void NoteUserActivity() => _lastActivity = DateTimeOffset.UtcNow;

    public void Refresh(bool forceExternal = false)
    {
        RefreshAntigravity(forceExternal);
        RefreshWorkBuddy(forceExternal);
        RefreshMuse(forceExternal);

        if (_isRefreshing || _codexRefreshTask is { IsCompleted: false }) return;
        IsRefreshing = true;

        _codexRefreshTask = Task.Run(() =>
        {
            var live = _provider.CurrentSnapshot();
            _dispatcher.Invoke(() =>
            {
                var shouldSpeak = _speakAfterRefresh;
                _speakAfterRefresh = false;
                IsRefreshing = false;
                Apply(live);
                CompletedRefreshSequence++;
                RefreshCompleted?.Invoke(Snapshot);
                if (shouldSpeak && VoiceBroadcastEnabled)
                {
                    Speak(Snapshot);
                }
            });
        });
    }

    public void TogglePublicNews()
    {
        PublicNewsEnabled = !PublicNewsEnabled;
        _settings.Save(d => d.PublicNewsEnabled = PublicNewsEnabled);
        if (PublicNewsEnabled)
        {
            StartPublicNews();
        }
        else
        {
            _publicNewsTimer.Stop();
            _publicNewsTask = null;
            PublicNewsState = PublicResetNewsState.Loading;
        }
    }

    public void ToggleNotifications()
    {
        NotificationsEnabled = !NotificationsEnabled;
        _settings.Save(d => d.NotificationsEnabled = NotificationsEnabled);
        SettingsMessage = NotificationsEnabled ? "额度通知已开启" : "额度通知已关闭";
    }

    public void ToggleLaunchAtLogin()
    {
        var target = !LaunchAtLoginEnabled;
        if (LaunchAtLoginService.SetEnabled(target, out var error))
        {
            LaunchAtLoginEnabled = LaunchAtLoginService.IsEnabled();
            SettingsMessage = LaunchAtLoginEnabled ? "已开启登录时启动" : "已关闭登录时启动";
        }
        else
        {
            LaunchAtLoginEnabled = LaunchAtLoginService.IsEnabled();
            SettingsMessage = $"登录启动设置失败：{error}";
        }
    }

    public void ToggleVoiceBroadcast()
    {
        if (VoiceBroadcastEnabled)
        {
            VoiceBroadcastEnabled = false;
            _speakAfterRefresh = false;
            _voiceTimer.Stop();
            _speech.Stop();
        }
        else
        {
            VoiceBroadcastEnabled = true;
            RequestVoiceBroadcast();
            ScheduleVoiceTimer();
        }
    }

    public void SetVoiceBroadcastInterval(int minutes)
    {
        if (!AllowedVoiceIntervals.Contains(minutes)) return;
        VoiceBroadcastIntervalMinutes = minutes;
        _settings.Save(d => d.VoiceBroadcastIntervalMinutes = minutes);
        if (VoiceBroadcastEnabled) ScheduleVoiceTimer();
    }

    public void OpenCodexForLogin()
    {
        var appExe = CodexWindowsExecutableLocator.ResolveDesktopAppLaunchTarget();
        if (appExe is null)
        {
            SettingsMessage = "未找到 Codex 桌面端，请先安装并登录 Codex";
            return;
        }
        try
        {
            Process.Start(new ProcessStartInfo(appExe) { UseShellExecute = true });
            SettingsMessage = "请在 Codex 中完成登录，然后返回刷新";
        }
        catch
        {
            SettingsMessage = "无法打开 Codex，请手动打开并登录";
        }
    }

    public void ConnectWorkBuddy()
    {
        _workBuddyCts?.Cancel();
        _workBuddyCts?.Dispose();
        _workBuddyCts = new CancellationTokenSource();
        var ct = _workBuddyCts.Token;
        var gen = ++_workBuddyGeneration;
        WorkBuddyStatus = WorkBuddyStatus.Connecting;

        _ = Task.Run(async () =>
        {
            try
            {
                var (state, authUri) = await _workBuddy.BeginLoginAsync(ct);
                ct.ThrowIfCancellationRequested();
                Process.Start(new ProcessStartInfo(authUri.ToString()) { UseShellExecute = true });
                await _workBuddy.CompleteLoginAsync(state, ct);
                var result = await _workBuddy.FetchAsync(ct);
                _dispatcher.Invoke(() =>
                {
                    if (gen != _workBuddyGeneration) return;
                    WorkBuddyStatus = result;
                });
            }
            catch (OperationCanceledException)
            {
                // Cancelled by user or newer request.
            }
            catch
            {
                _dispatcher.Invoke(() =>
                {
                    if (gen != _workBuddyGeneration) return;
                    WorkBuddyStatus = WorkBuddyStatus.Unavailable;
                });
            }
        }, ct);
    }

    public void DisconnectWorkBuddy()
    {
        _workBuddyCts?.Cancel();
        _workBuddyCts?.Dispose();
        _workBuddyCts = null;
        _lastWorkBuddyRefresh = null;
        var gen = ++_workBuddyGeneration;
        WorkBuddyStatus = WorkBuddyStatus.Loading;

        _ = Task.Run(() =>
        {
            bool success;
            try
            {
                _workBuddy.Disconnect();
                success = true;
            }
            catch
            {
                success = false;
            }
            _dispatcher.Invoke(() =>
            {
                if (gen != _workBuddyGeneration) return;
                WorkBuddyStatus = success ? WorkBuddyStatus.Disconnected : WorkBuddyStatus.Unavailable;
            });
        });
    }

    public void ConnectMuse()
    {
        _museCts?.Cancel();
        _museCts?.Dispose();
        _museCts = new CancellationTokenSource();
        var ct = _museCts.Token;
        var gen = ++_museGeneration;
        MuseStatus = MuseStatus.Connecting(null);

        _ = Task.Run(async () =>
        {
            try
            {
                var (deviceCode, userCode, verificationUri, interval) = await _muse.BeginLoginAsync(ct);
                ct.ThrowIfCancellationRequested();
                _dispatcher.Invoke(() =>
                {
                    if (gen != _museGeneration) return;
                    MuseStatus = MuseStatus.Connecting(userCode);
                });
                Process.Start(new ProcessStartInfo(verificationUri.ToString()) { UseShellExecute = true });
                await _muse.CompleteLoginAsync(deviceCode, interval, ct);
                var result = await _muse.FetchAsync(ct);
                _dispatcher.Invoke(() =>
                {
                    if (gen != _museGeneration) return;
                    MuseStatus = result;
                });
            }
            catch (OperationCanceledException)
            {
                // Cancelled by user or newer request.
            }
            catch
            {
                _dispatcher.Invoke(() =>
                {
                    if (gen != _museGeneration) return;
                    MuseStatus = MuseStatus.Unavailable;
                });
            }
        }, ct);
    }

    public void DisconnectMuse()
    {
        _museCts?.Cancel();
        _museCts?.Dispose();
        _museCts = null;
        _lastMuseRefresh = null;
        var gen = ++_museGeneration;
        MuseStatus = MuseStatus.Loading;

        _ = Task.Run(() =>
        {
            bool success;
            try
            {
                _muse.Disconnect();
                success = true;
            }
            catch
            {
                success = false;
            }
            _dispatcher.Invoke(() =>
            {
                if (gen != _museGeneration) return;
                MuseStatus = success ? MuseStatus.Disconnected : MuseStatus.Unavailable;
            });
        });
    }

    public void CopyDiagnostics()
    {
        var exePath = Environment.ProcessPath ?? "unknown";
        var agText = AntigravityStatus.Kind switch
        {
            AntigravityStatusKind.Loading => "loading",
            AntigravityStatusKind.Unavailable => "unavailable",
            AntigravityStatusKind.Ready =>
                $"ready ({AntigravityStatus.Windows.Count} windows, source: {(AntigravitySource == AntigravitySource.Summary ? "RetrieveUserQuotaSummary" : "GetUserStatus")}, stale: {(AntigravityIsStale ? "yes" : "no")})",
            _ => "unknown"
        };
        var wbText = WorkBuddyStatus.Kind switch
        {
            WorkBuddyStatusKind.Disconnected => "disconnected",
            WorkBuddyStatusKind.Connecting => "connecting",
            WorkBuddyStatusKind.Loading => "loading",
            WorkBuddyStatusKind.Expired => "expired",
            WorkBuddyStatusKind.Unavailable => "unavailable",
            WorkBuddyStatusKind.Ready => "ready",
            _ => "unknown"
        };
        var museText = MuseStatus.Kind switch
        {
            MuseStatusKind.Disconnected => "disconnected",
            MuseStatusKind.Connecting => "connecting",
            MuseStatusKind.Loading => "loading",
            MuseStatusKind.Expired => "expired",
            MuseStatusKind.Unavailable => "unavailable",
            MuseStatusKind.Ready => $"ready ({MuseStatus.Summary?.Windows.Count ?? 0} windows)",
            _ => "unknown"
        };

        var text = $"""
            Codex 额度 0.5.0 (21) [Windows]
            Path: {exePath}
            Status: {Snapshot.DiagnosticText}
            Source: {Snapshot.SourceName}
            Codex CLI: {CodexWindowsExecutableLocator.DiagnosticExecutablePath()}
            Login required: {(Snapshot.RequiresCodexLogin ? "yes" : "no")}
            Window: {Snapshot.PrimaryWindowMinutes} minutes
            Remaining: {(Snapshot.IsUnavailable ? "unknown" : $"{Snapshot.RemainingPercent}%")}
            Antigravity: {agText}
            WorkBuddy: {wbText}
            Muse: {museText}
            """;

        System.Windows.Clipboard.SetText(text);
        SettingsMessage = "诊断信息已复制（不含会话内容）";
    }

    private void OnMainTimerTick()
    {
        var now = DateTimeOffset.UtcNow;
        var isPowerSaver = SystemInformation.PowerStatus.PowerLineStatus == PowerLineStatus.Offline
            && SystemInformation.PowerStatus.BatteryLifePercent <= 0.20f;
        var interval = RefreshPolicy.Interval(_lastActivity, _lastQuotaChange, isPowerSaver, now);

        if (_lastAutomaticCheck is null || (now - _lastAutomaticCheck.Value) >= interval)
        {
            _lastAutomaticCheck = now;
            Refresh();
        }
    }

    private void RefreshAntigravity(bool force)
    {
        if (_antigravityTask is { IsCompleted: false }) return;
        var now = DateTimeOffset.UtcNow;
        if (!force && _lastAntigravityRefresh.HasValue && (now - _lastAntigravityRefresh.Value).TotalSeconds < 60)
            return;

        _lastAntigravityRefresh = now;
        _antigravityTask = Task.Run(async () =>
        {
            var result = await _antigravity.FetchDetailedAsync();
            _dispatcher.Invoke(() =>
            {
                var applyTime = DateTimeOffset.UtcNow;
                switch (result.Status.Kind)
                {
                    case AntigravityStatusKind.Ready:
                        AntigravityStatus = result.Status;
                        AntigravitySource = result.Source;
                        AntigravityIsStale = false;
                        _lastAntigravityReadyAt = applyTime;
                        break;
                    case AntigravityStatusKind.Unavailable:
                        if (result.HasRunningDaemon &&
                            AntigravityStatus.Kind == AntigravityStatusKind.Ready &&
                            _lastAntigravityReadyAt.HasValue &&
                            (applyTime - _lastAntigravityReadyAt.Value).TotalMinutes < 5)
                        {
                            AntigravityIsStale = true;
                        }
                        else
                        {
                            AntigravityStatus = AntigravityStatus.Unavailable;
                            AntigravitySource = AntigravitySource.Unavailable;
                            AntigravityIsStale = false;
                        }
                        break;
                    case AntigravityStatusKind.Loading:
                        AntigravityStatus = AntigravityStatus.Loading;
                        break;
                }
            });
        });
    }

    private void RefreshWorkBuddy(bool force)
    {
        if (_workBuddyCts is not null && WorkBuddyStatus.Kind == WorkBuddyStatusKind.Connecting) return;
        var now = DateTimeOffset.UtcNow;
        if (!force && _lastWorkBuddyRefresh.HasValue && (now - _lastWorkBuddyRefresh.Value).TotalSeconds < 60)
            return;

        _lastWorkBuddyRefresh = now;
        var gen = _workBuddyGeneration;
        _ = Task.Run(async () =>
        {
            var result = await _workBuddy.FetchAsync();
            _dispatcher.Invoke(() =>
            {
                if (gen != _workBuddyGeneration) return;
                WorkBuddyStatus = result;
            });
        });
    }

    private void RefreshMuse(bool force)
    {
        if (_museCts is not null && MuseStatus.Kind == MuseStatusKind.Connecting) return;
        var now = DateTimeOffset.UtcNow;
        if (!force && _lastMuseRefresh.HasValue && (now - _lastMuseRefresh.Value).TotalSeconds < 60)
            return;

        _lastMuseRefresh = now;
        var gen = _museGeneration;
        _ = Task.Run(async () =>
        {
            var result = await _muse.FetchAsync();
            _dispatcher.Invoke(() =>
            {
                if (gen != _museGeneration) return;
                MuseStatus = result;
            });
        });
    }

    private void StartPublicNews()
    {
        RefreshPublicNews();
        if (!_publicNewsTimer.IsEnabled) _publicNewsTimer.Start();
    }

    private void RefreshPublicNews()
    {
        if (!PublicNewsEnabled || _publicNewsTask is { IsCompleted: false }) return;
        _publicNewsTask = Task.Run(async () =>
        {
            var result = await _publicNews.FetchAsync();
            _dispatcher.Invoke(() =>
            {
                if (!PublicNewsEnabled) return;
                PublicNewsState = result;
            });
        });
    }

    private void Apply(QuotaSnapshot newSnapshot)
    {
        if (!newSnapshot.IsUnavailable &&
            (Snapshot.RemainingPercent != newSnapshot.RemainingPercent ||
             Snapshot.WeeklyRemainingPercent != newSnapshot.WeeklyRemainingPercent ||
             Snapshot.ResetDate != newSnapshot.ResetDate ||
             Snapshot.WeeklyResetDate != newSnapshot.WeeklyResetDate))
        {
            _lastQuotaChange = DateTimeOffset.UtcNow;
        }

        EvaluateQuotaRecovery(newSnapshot);
        Snapshot = newSnapshot;
        _settings.SaveCachedSnapshot(newSnapshot);
        EvaluateNotifications();
        UpdateTransientRefresh(newSnapshot);
    }

    private void UpdateTransientRefresh(QuotaSnapshot snap)
    {
        var needsFastRetry = snap.SourceName.Contains("实时查询异常", StringComparison.Ordinal) ||
                             snap.SourceName == "实时接口暂时不可用";
        if (!needsFastRetry)
        {
            _transientRetryTimer.Stop();
            return;
        }
        if (!_transientRetryTimer.IsEnabled) _transientRetryTimer.Start();
    }

    private void EvaluateNotifications()
    {
        if (!NotificationsEnabled || Snapshot.IsUnavailable || Snapshot.Freshness == QuotaFreshness.Stale) return;
        var remaining = Snapshot.RemainingPercent;
        var resetText = Snapshot.ResetText(DateTimeOffset.UtcNow);
        if (remaining <= 10 && _notifiedLevels.Add(10))
        {
            _notifications.Show("Codex 额度接近耗尽", $"当前{Snapshot.PrimaryQuotaShortLabel}剩余 {remaining}%，建议放慢高消耗任务。", ToolTipIcon.Warning);
        }
        else if (remaining <= 20 && _notifiedLevels.Add(20))
        {
            _notifications.Show("Codex 额度偏低", $"当前{Snapshot.PrimaryQuotaShortLabel}剩余 {remaining}%，距离额度恢复 {resetText}。", ToolTipIcon.Info);
        }
    }

    private void EvaluateQuotaRecovery(QuotaSnapshot snap)
    {
        if (snap.IsUnavailable || snap.Freshness == QuotaFreshness.Stale || !snap.SourceName.StartsWith("官方", StringComparison.Ordinal))
        {
            _recoveryObservations.Clear();
            _pendingRecoveries.Clear();
            _ = _recoveryGate.CanCompare(null);
            return;
        }

        var observations = snap.QuotaObservations;
        if (!_recoveryGate.CanCompare(snap.AccountIdentity) || !NotificationsEnabled)
        {
            _pendingRecoveries.Clear();
            _recoveryObservations.Clear();
            foreach (var obs in observations) _recoveryObservations[obs.WindowMinutes] = obs;
            return;
        }

        var detectedCandidate = false;
        foreach (var obs in observations)
        {
            var w = obs.WindowMinutes;
            if (_pendingRecoveries.TryGetValue(w, out var pending) && obs.ObservedAt > pending.DetectedAt)
            {
                _pendingRecoveries.Remove(w);
                if (_recoveryDetector.Confirms(pending, obs))
                {
                    DeliverRecoveryNotification(pending, obs);
                }
            }

            if (!_pendingRecoveries.ContainsKey(w) &&
                _recoveryObservations.TryGetValue(w, out var previous) &&
                _recoveryDetector.Detect(previous, obs, obs.ObservedAt) is { } evt &&
                !_notifiedRecoveryFingerprints.Contains(evt.Fingerprint))
            {
                _pendingRecoveries[w] = evt;
                detectedCandidate = true;
            }

            _recoveryObservations[w] = obs;
        }

        if (detectedCandidate && !_recoveryConfirmTimer.IsEnabled)
        {
            _recoveryConfirmTimer.Start();
        }
    }

    private void DeliverRecoveryNotification(QuotaRecoveryEvent evt, QuotaObservation observation)
    {
        if (_notifiedRecoveryFingerprints.Contains(evt.Fingerprint)) return;
        _notifiedRecoveryFingerprints.Insert(0, evt.Fingerprint);
        if (_notifiedRecoveryFingerprints.Count > 50)
        {
            _notifiedRecoveryFingerprints.RemoveRange(50, _notifiedRecoveryFingerprints.Count - 50);
        }
        _settings.Save(d => d.NotifiedRecoveryFingerprints = [.. _notifiedRecoveryFingerprints]);
        _notifiedLevels.Clear();

        var label = QuotaSnapshot.WindowLabel(evt.WindowMinutes);
        var (title, body) = evt.Kind switch
        {
            QuotaRecoveryKind.ScheduledReset => ($"Codex {label}额度已重置", $"当前剩余 {observation.RemainingPercent}%。"),
            QuotaRecoveryKind.EarlyReset => ($"Codex {label}额度提前恢复", $"剩余额度从 {evt.PreviousRemainingPercent}% 提升至 {observation.RemainingPercent}%，可能是服务端补偿或统一重置。"),
            _ => ($"Codex {label}额度大幅回升", $"剩余额度从 {evt.PreviousRemainingPercent}% 提升至 {observation.RemainingPercent}%，可能是服务端补偿或统一重置。")
        };

        _notifications.Show(title, body, ToolTipIcon.Info);
    }

    private void RequestVoiceBroadcast()
    {
        _speakAfterRefresh = true;
        Refresh();
    }

    private void ScheduleVoiceTimer()
    {
        _voiceTimer.Stop();
        _voiceTimer.Interval = TimeSpan.FromMinutes(VoiceBroadcastIntervalMinutes);
        _voiceTimer.Start();
    }

    private void Speak(QuotaSnapshot snap)
    {
        if (snap.IsUnavailable) return;
        var text = $"Codex {snap.PrimaryQuotaSpeechLabel}额度剩余 {snap.RemainingPercent}%，距离额度恢复 {snap.ResetText(DateTimeOffset.UtcNow)}。";
        _speech.Speak(text);
    }

    private void StartSessionWatchers()
    {
        foreach (var root in SessionQuotaReader.DefaultRoots())
        {
            if (!Directory.Exists(root)) continue;
            try
            {
                var watcher = new FileSystemWatcher(root, "*.jsonl")
                {
                    IncludeSubdirectories = true,
                    NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.FileName
                };
                FileSystemEventHandler handler = (_, _) => _dispatcher.BeginInvoke(() =>
                {
                    _lastActivity = DateTimeOffset.UtcNow;
                    Refresh();
                });
                watcher.Changed += handler;
                watcher.Created += handler;
                watcher.Renamed += (_, _) => _dispatcher.BeginInvoke(() =>
                {
                    _lastActivity = DateTimeOffset.UtcNow;
                    Refresh();
                });
                watcher.EnableRaisingEvents = true;
                _sessionWatchers.Add(watcher);
            }
            catch
            {
                // Ignore watcher failure on inaccessible directories.
            }
        }
    }

    private bool SetField<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return false;
        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        return true;
    }

    public void Dispose()
    {
        _mainTimer.Stop();
        _voiceTimer.Stop();
        _publicNewsTimer.Stop();
        _transientRetryTimer.Stop();
        _recoveryConfirmTimer.Stop();
        foreach (var w in _sessionWatchers) w.Dispose();
        _sessionWatchers.Clear();
        _workBuddyCts?.Cancel();
        _workBuddyCts?.Dispose();
        _museCts?.Cancel();
        _museCts?.Dispose();
        _antigravity.Dispose();
        _workBuddy.Dispose();
        _muse.Dispose();
        _publicNews.Dispose();
        _speech.Dispose();
    }
}
