namespace CodexMeter.Core.Models;

public sealed record QuotaWindow(
    double UsedPercent,
    DateTimeOffset ResetsAt,
    int WindowMinutes
);

public enum QuotaDiagnostic
{
    Ready,
    NoSessionDirectories,
    NoSessionFiles,
    NoQuotaEvents,
    UnsupportedFormat,
    Expired
}

public static class QuotaDiagnosticExtensions
{
    public static string ToUserMessage(this QuotaDiagnostic diagnostic) => diagnostic switch
    {
        QuotaDiagnostic.Ready => "额度数据可用",
        QuotaDiagnostic.NoSessionDirectories => "未找到 Codex 会话目录",
        QuotaDiagnostic.NoSessionFiles => "未找到 Codex 会话日志",
        QuotaDiagnostic.NoQuotaEvents => "日志中尚无额度记录",
        QuotaDiagnostic.UnsupportedFormat => "发现额度记录，但格式暂不兼容",
        QuotaDiagnostic.Expired => "额度记录已过期，等待 Codex 写入新数据",
        _ => "未知状态"
    };
}

public enum QuotaFreshness
{
    Current,
    Delayed,
    Stale
}

public static class QuotaFreshnessEvaluator
{
    public static QuotaFreshness Evaluate(DateTimeOffset dataTimestamp, DateTimeOffset now)
    {
        var ageSeconds = Math.Max(0, (now - dataTimestamp).TotalSeconds);
        if (ageSeconds <= 5 * 60) return QuotaFreshness.Current;
        if (ageSeconds <= 30 * 60) return QuotaFreshness.Delayed;
        return QuotaFreshness.Stale;
    }
}

public sealed record ResetCredit(DateTimeOffset? ExpiresAt);

public sealed record ResetCredits(
    int AvailableCount,
    IReadOnlyList<ResetCredit>? Credits,
    bool DetailsIncomplete
);

public sealed record QuotaReading(
    IReadOnlyList<QuotaWindow> Windows,
    DateTimeOffset? DataTimestamp,
    DateTimeOffset CheckedAt,
    QuotaDiagnostic Diagnostic,
    int QuotaEventCount,
    ResetCredits? ResetCredits = null,
    string? AccountIdentity = null
)
{
    public QuotaFreshness? Freshness =>
        DataTimestamp.HasValue ? QuotaFreshnessEvaluator.Evaluate(DataTimestamp.Value, CheckedAt) : null;

    public QuotaWindow? Window(int minutes) =>
        Windows.FirstOrDefault(w => w.WindowMinutes == minutes);
}

public sealed record QuotaObservation(
    int WindowMinutes,
    int RemainingPercent,
    DateTimeOffset ResetsAt,
    DateTimeOffset ObservedAt
);

public sealed record QuotaSnapshot
{
    public ResetCredits? ResetCredits { get; init; }
    public string? AccountIdentity { get; init; }
    public int RemainingPercent { get; init; }
    public int WeeklyRemainingPercent { get; init; }
    public DateTimeOffset ResetDate { get; init; }
    public DateTimeOffset WeeklyResetDate { get; init; }
    public DateTimeOffset? DataTimestamp { get; init; }
    public DateTimeOffset CheckedAt { get; init; }
    public int PrimaryWindowMinutes { get; init; }
    public int WeeklyWindowMinutes { get; init; }
    public QuotaDiagnostic Diagnostic { get; init; }
    public string SourceName { get; init; } = "额度未获取";
    public string? SourceNote { get; init; }
    public bool RequiresCodexLogin { get; init; }
    public bool IsUnavailable { get; init; }

    public static QuotaSnapshot FromReading(QuotaReading reading, string sourceName)
    {
        var primary = reading.Window(300)
            ?? reading.Window(10_080)
            ?? reading.Windows.OrderBy(w => w.WindowMinutes).FirstOrDefault();

        var weekly = reading.Window(10_080)
            ?? reading.Windows.OrderByDescending(w => w.WindowMinutes).FirstOrDefault();

        if (primary is null)
        {
            return Unavailable(reading.Diagnostic, reading.CheckedAt, reading.DataTimestamp);
        }

        var effectiveWeekly = weekly ?? primary;
        return new QuotaSnapshot
        {
            ResetCredits = reading.ResetCredits,
            AccountIdentity = reading.AccountIdentity,
            RemainingPercent = ComputeRemaining(primary.UsedPercent),
            WeeklyRemainingPercent = ComputeRemaining(effectiveWeekly.UsedPercent),
            ResetDate = primary.ResetsAt,
            WeeklyResetDate = effectiveWeekly.ResetsAt,
            DataTimestamp = reading.DataTimestamp,
            CheckedAt = reading.CheckedAt,
            PrimaryWindowMinutes = primary.WindowMinutes,
            WeeklyWindowMinutes = effectiveWeekly.WindowMinutes,
            Diagnostic = reading.Diagnostic,
            SourceName = sourceName,
            SourceNote = null,
            RequiresCodexLogin = false,
            IsUnavailable = false
        };
    }

    public static QuotaSnapshot Unavailable(
        QuotaDiagnostic diagnostic = QuotaDiagnostic.NoQuotaEvents,
        DateTimeOffset? checkedAt = null,
        DateTimeOffset? dataTimestamp = null)
    {
        var now = checkedAt ?? DateTimeOffset.UtcNow;
        return new QuotaSnapshot
        {
            RemainingPercent = 0,
            WeeklyRemainingPercent = 0,
            ResetDate = now,
            WeeklyResetDate = now,
            DataTimestamp = dataTimestamp,
            CheckedAt = now,
            PrimaryWindowMinutes = 300,
            WeeklyWindowMinutes = 10_080,
            Diagnostic = diagnostic,
            SourceName = "额度未获取",
            SourceNote = null,
            RequiresCodexLogin = false,
            IsUnavailable = true
        };
    }

    public bool HasSeparateWeeklyQuota => IsUnavailable || PrimaryWindowMinutes != WeeklyWindowMinutes;

    public QuotaFreshness? Freshness =>
        DataTimestamp.HasValue ? QuotaFreshnessEvaluator.Evaluate(DataTimestamp.Value, CheckedAt) : null;

    public string FreshnessLabel => Freshness switch
    {
        QuotaFreshness.Current => "实时",
        QuotaFreshness.Delayed => "数据延迟",
        QuotaFreshness.Stale => "数据已过期",
        null => IsUnavailable ? Diagnostic.ToUserMessage() : "缺少数据时间",
        _ => "未知"
    };

    public string CompactSource
    {
        get
        {
            if (SourceName.StartsWith("官方", StringComparison.Ordinal)) return "实时";
            if (SourceName.Contains("日志", StringComparison.Ordinal)) return "日志降级";
            if (SourceName.Contains("缓存", StringComparison.Ordinal)) return "缓存";
            return SourceName;
        }
    }

    public string CompactUpdateTime =>
        IsUnavailable ? "未获取" : $"更新于 {CheckedAt.LocalDateTime:HH:mm}";

    public string PercentText => IsUnavailable ? "—" : $"{RemainingPercent}%";
    public string WeeklyPercentText => IsUnavailable ? "—" : $"{WeeklyRemainingPercent}%";
    public int DisplayRemainingPercent => IsUnavailable ? 0 : RemainingPercent;

    public string PrimaryQuotaLabel => $"{WindowLabel(PrimaryWindowMinutes)}额度剩余";
    public string PrimaryQuotaShortLabel => PrimaryWindowMinutes == 300 ? "5h " : WindowLabel(PrimaryWindowMinutes);
    public string PrimaryQuotaSpeechLabel => PrimaryWindowMinutes == 300 ? "五小时" : WindowLabel(PrimaryWindowMinutes);

    public string MenuBarTitle(DateTimeOffset now)
    {
        if (IsUnavailable) return "— | 无数据";
        var prefix = Freshness == QuotaFreshness.Stale ? "! " : "";
        return $"{prefix}{PercentText} | {CompactResetText(ResetDate, now)}";
    }

    public string? WeeklyMenuBarTitle(DateTimeOffset now)
    {
        if (IsUnavailable || !HasSeparateWeeklyQuota) return null;
        var prefix = Freshness == QuotaFreshness.Stale ? "! " : "";
        return $"{prefix}周 {WeeklyPercentText} | {CompactResetText(WeeklyResetDate, now)}";
    }

    public string ShortResetText(DateTimeOffset now) =>
        IsUnavailable ? "—" : CompactResetText(ResetDate, now);

    public string ResetText(DateTimeOffset now) =>
        IsUnavailable ? "暂无重置信息" : RelativeResetText(ResetDate, now);

    public string ResetClockText =>
        IsUnavailable ? "未同步" : ResetDate.LocalDateTime.ToString("HH:mm");

    public string WeeklyResetDateText =>
        IsUnavailable ? "—" : $"{WeeklyResetDate.LocalDateTime:M月d日}恢复";

    public string DiagnosticText
    {
        get
        {
            if (IsUnavailable)
            {
                return SourceNote is not null ? $"{Diagnostic.ToUserMessage()} · {SourceNote}" : Diagnostic.ToUserMessage();
            }
            if (!DataTimestamp.HasValue)
            {
                return SourceNote ?? "额度可用，但缺少数据时间";
            }
            var dataText = DataTimestamp.Value.LocalDateTime.ToString("M月d日 HH:mm");
            var checkedText = CheckedAt.LocalDateTime.ToString("HH:mm");
            var baseText = $"数据 {dataText} · 检查 {checkedText} · {FreshnessLabel}";
            return SourceNote is not null ? $"{baseText} · {SourceNote}" : baseText;
        }
    }

    public IReadOnlyList<QuotaObservation> QuotaObservations
    {
        get
        {
            if (IsUnavailable) return [];
            var observedAt = DataTimestamp ?? CheckedAt;
            var list = new List<QuotaObservation>
            {
                new(PrimaryWindowMinutes, RemainingPercent, ResetDate, observedAt)
            };
            if (WeeklyWindowMinutes != PrimaryWindowMinutes)
            {
                list.Add(new(WeeklyWindowMinutes, WeeklyRemainingPercent, WeeklyResetDate, observedAt));
            }
            return list;
        }
    }

    public static int ComputeRemaining(double usedPercent) =>
        Math.Clamp(100 - (int)Math.Round(usedPercent, MidpointRounding.AwayFromZero), 0, 100);

    public static string CompactResetText(DateTimeOffset target, DateTimeOffset now)
    {
        var seconds = Math.Max((long)(target - now).TotalSeconds, 0);
        var days = seconds / 86_400;
        var hours = (seconds % 86_400) / 3_600;
        var minutes = (seconds % 3_600) / 60;
        if (days > 0) return $"{days}d{hours}h";
        if (hours > 0) return $"{hours}h{minutes}m";
        return $"{minutes}m";
    }

    public static string RelativeResetText(DateTimeOffset target, DateTimeOffset now)
    {
        var seconds = Math.Max((long)(target - now).TotalSeconds, 0);
        var days = seconds / 86_400;
        var hours = (seconds % 86_400) / 3_600;
        var minutes = (seconds % 3_600) / 60;
        if (days > 0) return $"{days}天{hours}小时后";
        if (hours > 0) return $"{hours}小时{minutes}分后";
        return $"{minutes}分后";
    }

    public static string WindowLabel(int minutes) => minutes switch
    {
        300 => "5 小时",
        10_080 => "周",
        _ when minutes % 1_440 == 0 => $"{minutes / 1_440} 天",
        _ when minutes % 60 == 0 => $"{minutes / 60} 小时",
        _ => $"{minutes} 分钟"
    };
}
