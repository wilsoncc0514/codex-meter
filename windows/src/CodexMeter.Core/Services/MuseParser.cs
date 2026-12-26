using System.Text.Json;

namespace CodexMeter.Core.Services;

public sealed record MuseWindow(string Label, int Remaining, DateTimeOffset? ResetsAt);

public sealed record MuseSummary(
    string? TierName,
    bool IsActive,
    bool RequirePayment,
    IReadOnlyList<MuseWindow> Windows,
    string? ExtraTokens = null
);

public enum MuseStatusKind
{
    Disconnected,
    Connecting,
    Loading,
    Expired,
    Unavailable,
    Ready
}

public sealed record MuseStatus(MuseStatusKind Kind, MuseSummary? Summary = null, string? UserCode = null)
{
    public static MuseStatus Disconnected => new(MuseStatusKind.Disconnected);
    public static MuseStatus Connecting(string? userCode) => new(MuseStatusKind.Connecting, UserCode: userCode);
    public static MuseStatus Loading => new(MuseStatusKind.Loading);
    public static MuseStatus Expired => new(MuseStatusKind.Expired);
    public static MuseStatus Unavailable => new(MuseStatusKind.Unavailable);
    public static MuseStatus Ready(MuseSummary summary) => new(MuseStatusKind.Ready, Summary: summary);
}

public sealed class MuseCredentials
{
    public string AccessToken { get; set; } = "";
    public string? RefreshToken { get; set; }
    public DateTimeOffset? ExpiresAt { get; set; }
}

public static class MuseParser
{
    private const double MaxEpochSeconds = 253_402_300_799.0;

    public static bool IsTrustedVerificationUri(Uri? uri)
    {
        if (uri is null || !uri.IsAbsoluteUri) return false;
        if (!string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)) return false;
        if (!string.IsNullOrEmpty(uri.UserInfo) || !(uri.IsDefaultPort || uri.Port == 443)) return false;

        var host = uri.Host.ToLowerInvariant();
        return host is "meta.com" or "meta.ai" ||
               host.EndsWith(".meta.com", StringComparison.Ordinal) ||
               host.EndsWith(".meta.ai", StringComparison.Ordinal);
    }

    public static MuseSummary ParseSummary(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException("Invalid Muse key response.");

        var requirePayment = root.TryGetProperty("require_payment", out var rpEl) && rpEl.ValueKind == JsonValueKind.True;
        var isActive = root.TryGetProperty("is_subs_active", out var actEl) && actEl.ValueKind == JsonValueKind.True;
        var tierName = root.TryGetProperty("subs_tier_name", out var tierEl) && tierEl.ValueKind == JsonValueKind.String
            ? tierEl.GetString()?.Trim()
            : null;
        if (string.IsNullOrEmpty(tierName)) tierName = null;

        var windows = new List<MuseWindow>();
        if (root.TryGetProperty("subs_usage", out var usageEl) && usageEl.ValueKind == JsonValueKind.Object)
        {
            if (usageEl.TryGetProperty("window", out var wEl) && TryParseBucket(wEl, 300, "5 小时", out var wBucket))
                windows.Add(wBucket!);
            if (usageEl.TryGetProperty("weekly", out var wkEl) && TryParseBucket(wkEl, 10_080, "周", out var wkBucket))
                windows.Add(wkBucket!);
        }

        var effectiveActive = root.TryGetProperty("is_subs_active", out _) ? isActive : windows.Count > 0;
        return new MuseSummary(tierName, effectiveActive, requirePayment, windows);
    }

    // Muse 个人版没有公开用量 API。由用户的 Muse agent（奶蛙）定时把用量写成本地 JSON，app 优先读它。格式见 docs/muse-usage.md。
    public static MuseSummary? ParseLocalUsage(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return null;
            if (!root.TryGetProperty("weekly_used_percent", out var usedEl) ||
                !usedEl.TryGetDouble(out var used) || !double.IsFinite(used) || used < 0 || used > 100)
                return null;

            DateTimeOffset? reset = null;
            if (root.TryGetProperty("weekly_resets_at", out var resetEl) &&
                resetEl.ValueKind == JsonValueKind.String &&
                DateTimeOffset.TryParse(resetEl.GetString(), out var parsed))
                reset = parsed;

            var plan = root.TryGetProperty("plan", out var planEl) && planEl.ValueKind == JsonValueKind.String
                ? planEl.GetString()
                : null;
            var tier = plan == "free" ? "Muse 免费版" : (string.IsNullOrWhiteSpace(plan) ? "Muse" : plan);
            string? tokens = null;
            if (root.TryGetProperty("extra_tokens_remaining", out var extraEl) &&
                extraEl.TryGetDouble(out var extra) && double.IsFinite(extra) && extra >= 0)
                tokens = extra >= 100_000_000 ? $"{extra / 100_000_000:0.####}亿 token" : $"{extra:N0} token";

            var remaining = Math.Clamp(100 - (int)Math.Round(used, MidpointRounding.AwayFromZero), 0, 100);
            return new MuseSummary(tier, true, false, new[] { new MuseWindow("周", remaining, reset) }, tokens);
        }
        catch
        {
            return null;
        }
    }

    private static bool TryParseBucket(JsonElement el, int defaultMinutes, string defaultLabel, out MuseWindow? window)
    {
        window = null;
        if (el.ValueKind != JsonValueKind.Object) return false;
        if (!el.TryGetProperty("used_percent", out var usedEl) || !usedEl.TryGetDouble(out var used)) return false;
        if (!double.IsFinite(used) || used < 0 || used > 100) return false;

        var mins = el.TryGetProperty("window_duration_mins", out var mEl) && mEl.TryGetInt32(out var m) && m > 0
            ? m
            : defaultMinutes;

        DateTimeOffset? reset = null;
        if (el.TryGetProperty("resets_at", out var rEl) && rEl.TryGetDouble(out var epoch) && double.IsFinite(epoch) && epoch > 0)
        {
            var secs = epoch > 10_000_000_000 ? epoch / 1000.0 : epoch;
            if (secs <= MaxEpochSeconds)
                reset = DateTimeOffset.FromUnixTimeSeconds((long)Math.Truncate(secs));
        }

        var label = mins switch
        {
            300 => "5 小时",
            10_080 => "周",
            _ when mins % 1_440 == 0 => $"{mins / 1_440} 天",
            _ when mins % 60 == 0 => $"{mins / 60} 小时",
            _ => defaultLabel
        };

        var remaining = Math.Clamp(100 - (int)Math.Round(used, MidpointRounding.AwayFromZero), 0, 100);
        window = new MuseWindow(label, remaining, reset);
        return true;
    }
}
