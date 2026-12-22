using System.Globalization;
using System.Text.Json;

namespace CodexMeter.Core.Services;

public sealed record WorkBuddyBalance(double Remaining, double? Total);

public enum WorkBuddyStatusKind
{
    Disconnected,
    Connecting,
    Loading,
    Unavailable,
    Ready
}

public sealed record WorkBuddyStatus(WorkBuddyStatusKind Kind, WorkBuddyBalance? Balance = null)
{
    public static WorkBuddyStatus Disconnected => new(WorkBuddyStatusKind.Disconnected);
    public static WorkBuddyStatus Connecting => new(WorkBuddyStatusKind.Connecting);
    public static WorkBuddyStatus Loading => new(WorkBuddyStatusKind.Loading);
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
    public static WorkBuddyBalance ParseSummary(string json)
    {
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
            }

            if (creditPackages.Count == 0 && rawCount > 0)
            {
                throw new InvalidDataException("No valid credits packages.");
            }
        }

        var totalCredits = ParseFlexibleNumber(dataEl, "TotalCredits");
        return ComputeBalance(creditPackages, totalCredits);
    }

    public static WorkBuddyBalance ComputeBalance(
        IReadOnlyList<(double Remain, double Total)>? packages,
        double? totalCredits)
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
                return new WorkBuddyBalance(remaining, total);
            }
        }

        if (totalCredits is null || !double.IsFinite(totalCredits.Value) || totalCredits.Value < 0)
        {
            throw new InvalidDataException("Missing valid TotalCredits.");
        }

        return new WorkBuddyBalance(totalCredits.Value, null);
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
