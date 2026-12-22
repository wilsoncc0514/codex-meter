namespace CodexMeter.Core.Recovery;

public static class RefreshPolicy
{
    public static TimeSpan Interval(
        DateTimeOffset? lastActivity,
        DateTimeOffset? lastChange,
        bool isPowerSaver = false,
        DateTimeOffset? now = null)
    {
        if (isPowerSaver) return TimeSpan.FromSeconds(300);

        var current = now ?? DateTimeOffset.UtcNow;
        DateTimeOffset? recent = (lastActivity, lastChange) switch
        {
            (not null, not null) => lastActivity > lastChange ? lastActivity : lastChange,
            (not null, null) => lastActivity,
            (null, not null) => lastChange,
            _ => null
        };

        if (recent is null || (current - recent.Value).TotalSeconds >= 600)
        {
            return TimeSpan.FromSeconds(300);
        }

        return TimeSpan.FromSeconds(60);
    }
}

/// <summary>An unknown or changed account must not inherit another account's baseline.</summary>
public sealed class RecoveryAccountGate
{
    private string? _identity;

    public bool CanCompare(string? next)
    {
        if (string.IsNullOrEmpty(next))
        {
            _identity = null;
            return false;
        }
        var matches = string.Equals(_identity, next, StringComparison.Ordinal);
        _identity = next;
        return matches;
    }
}
