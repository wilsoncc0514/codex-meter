using System.Globalization;
using System.Text.Json;

namespace CodexMeter.Core.Services;

public sealed record WorkBuddyBalance(
    double Remaining,
    double? Total,
    DateTimeOffset? CycleEnd = null,
    string? PackageName = null
);

public enum WorkBuddyStatusKind
{
    Disconnected,
    Connecting,
    Loading,
    Expired,
    Unavailable,
    Ready
}

public sealed record WorkBuddyStatus(WorkBuddyStatusKind Kind, WorkBuddyBalance? Balance = null)
{
    public static WorkBuddyStatus Disconnected => new(WorkBuddyStatusKind.Disconnected);
    public static WorkBuddyStatus Connecting => new(WorkBuddyStatusKind.Connecting);
    public static WorkBuddyStatus Loading => new(WorkBuddyStatusKind.Loading);
    public static WorkBuddyStatus Expired => new(WorkBuddyStatusKind.Expired);
    public static WorkBuddyStatus Unavailable => new(WorkBuddyStatusKind.Unavailable);
    public static WorkBuddyStatus Ready(WorkBuddyBalance balance) => new(WorkBuddyStatusKind.Ready, balance);
}

public sealed class WorkBuddyCredentials
{
    public string AccessToken { get; set; } = "";
    public string? RefreshToken { get; set; }
    public DateTimeOffset? ExpiresAt { get; set; }
    public string? Uid { get; set; }
    public string? Domain { get; set; }
}

public static class WorkBuddyParser
{
    public static WorkBuddyBalance ParseSummary(string json, DateTimeOffset? now = null)
    {
        var current = now ?? DateTimeOffset.UtcNow;
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object ||
            !root.TryGetProperty("code", out var codeEl) ||
            !codeEl.TryGetInt32(out var code) || code != 0 ||
            !root.TryGetProperty("data", out var dataEl) ||
            dataEl.ValueKind != JsonValueKind.Object)
        {
            throw new InvalidDataException("Invalid WorkBuddy summary envelope.");
        }

        List<(double Remain, double Total)>? creditPackages = null;
        var dates = new List<DateTimeOffset>();
        string? packageName = null;

        if (dataEl.TryGetProperty("Packages", out var packagesEl) && packagesEl.ValueKind == JsonValueKind.Array)
        {
            var rawCount = 0;
            creditPackages = [];
            foreach (var item in packagesEl.EnumerateArray())
            {
                rawCount++;
                if (item.ValueKind != JsonValueKind.Object) continue;

                var unit = item.TryGetProperty("CapacityUnit", out var unitEl) && unitEl.ValueKind == JsonValueKind.String
                    ? unitEl.GetString()
                    : null;
                if (unit is not null && !string.Equals(unit, "credits", StringComparison.OrdinalIgnoreCase))
                    continue;

                var remain = ParseFlexibleNumber(item, "CycleRemainCapacity")
                    ?? throw new InvalidDataException("Missing CycleRemainCapacity");
                var total = ParseFlexibleNumber(item, "CycleTotalCapacity")
                    ?? throw new InvalidDataException("Missing CycleTotalCapacity");
                creditPackages.Add((remain, total));

                if (packageName is null &&
                    item.TryGetProperty("PackageName", out var nameEl) &&
                    nameEl.ValueKind == JsonValueKind.String)
                {
                    var trimmed = nameEl.GetString()?.Trim();
                    if (!string.IsNullOrEmpty(trimmed)) packageName = trimmed;
                }

                if (ParseOptionalTimestamp(item, "CycleEndTime") is { } cycleEndDt) dates.Add(cycleEndDt);
                else if (ParseOptionalTimestamp(item, "ExpireTime") is { } expireDt) dates.Add(expireDt);
            }

            if (creditPackages.Count == 0 && rawCount > 0)
            {
                throw new InvalidDataException("No valid credits packages.");
            }
        }

        DateTimeOffset? cycleEnd = dates.Where(d => d > current).DefaultIfEmpty().Min();
        if (cycleEnd == default && dates.Count > 0) cycleEnd = dates.Max();
        if (dates.Count == 0) cycleEnd = null;

        var totalCredits = ParseFlexibleNumber(dataEl, "TotalCredits");
        return ComputeBalance(creditPackages, totalCredits, cycleEnd, packageName);
    }

    public static WorkBuddyBalance ComputeBalance(
        IReadOnlyList<(double Remain, double Total)>? packages,
        double? totalCredits,
        DateTimeOffset? cycleEnd = null,
        string? packageName = null)
    {
        if (packages is { Count: > 0 })
        {
            foreach (var (r, t) in packages)
            {
                if (!double.IsFinite(r) || !double.IsFinite(t) || r < 0 || t < 0)
                    throw new InvalidDataException("Invalid package values.");
            }

            var remaining = packages.Sum(p => p.Remain);
            var total = packages.Sum(p => p.Total);
            if (!double.IsFinite(remaining) || !double.IsFinite(total))
                throw new InvalidDataException("Non-finite sum.");

            if (total > 0)
            {
                return new WorkBuddyBalance(remaining, total, cycleEnd, packageName);
            }
        }

        if (totalCredits is null || !double.IsFinite(totalCredits.Value) || totalCredits.Value < 0)
        {
            throw new InvalidDataException("Missing valid TotalCredits.");
        }

        return new WorkBuddyBalance(totalCredits.Value, null, cycleEnd, packageName);
    }

    private static DateTimeOffset? ParseOptionalTimestamp(JsonElement obj, string propertyName)
    {
        if (!obj.TryGetProperty(propertyName, out var prop) || prop.ValueKind == JsonValueKind.Null)
            return null;

        if (prop.ValueKind == JsonValueKind.Number && prop.TryGetDouble(out var num) && double.IsFinite(num) && num > 0)
        {
            var secs = num > 10_000_000_000 ? num / 1000.0 : num;
            return secs <= 253_402_300_799 ? DateTimeOffset.FromUnixTimeSeconds((long)Math.Truncate(secs)) : null;
        }

        if (prop.ValueKind == JsonValueKind.String)
        {
            var raw = prop.GetString()?.Trim();
            if (string.IsNullOrEmpty(raw)) return null;
            if (double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var numStr) && double.IsFinite(numStr) && numStr > 0)
            {
                var secs = numStr > 10_000_000_000 ? numStr / 1000.0 : numStr;
                return secs <= 253_402_300_799 ? DateTimeOffset.FromUnixTimeSeconds((long)Math.Truncate(secs)) : null;
            }
            if (DateTimeOffset.TryParse(raw, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var dto))
                return dto;
        }

        return null;
    }

    public static DateTimeOffset? ComputeExpiry(double? expiresInSeconds, DateTimeOffset now) =>
        expiresInSeconds is > 0 && double.IsFinite(expiresInSeconds.Value)
            ? now.AddSeconds(expiresInSeconds.Value)
            : null;

    private static double? ParseFlexibleNumber(JsonElement obj, string propertyName)
    {
        if (!obj.TryGetProperty(propertyName, out var prop) || prop.ValueKind == JsonValueKind.Null)
            return null;

        return prop.ValueKind switch
        {
            JsonValueKind.Number when prop.TryGetDouble(out var d) && double.IsFinite(d) => d,
            JsonValueKind.String when double.TryParse(prop.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var d) && double.IsFinite(d) => d,
            _ => throw new InvalidDataException($"Invalid number for {propertyName}.")
        };
    }
}
