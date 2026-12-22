using System.Text.Json;
using CodexMeter.Core.Models;

namespace CodexMeter.Core.Parsing;

/// <summary>Read-only earned reset information. Never infer the count from detail rows.</summary>
public static class ResetCreditsParser
{
    private const double MaxEpochSeconds = 253_402_300_799.0;

    public static ResetCredits? Parse(JsonElement element)
    {
        if (element.ValueKind != JsonValueKind.Object) return null;
        if (!element.TryGetProperty("availableCount", out var countProp) ||
            countProp.ValueKind != JsonValueKind.Number ||
            !countProp.TryGetInt32(out var count) ||
            count < 0)
        {
            return null;
        }

        if (!element.TryGetProperty("credits", out var rowsProp) ||
            rowsProp.ValueKind != JsonValueKind.Array)
        {
            return new ResetCredits(count, null, count > 0);
        }

        var rawCount = 0;
        var details = new List<ResetCredit>();
        foreach (var row in rowsProp.EnumerateArray())
        {
            rawCount++;
            if (rawCount > 100) continue;
            if (row.ValueKind != JsonValueKind.Object) continue;
            var status = AppServerQuotaParser.GetString(row, "status");
            if (!string.Equals(status, "available", StringComparison.Ordinal)) continue;

            if (row.TryGetProperty("expiresAt", out var expiryProp) && expiryProp.ValueKind != JsonValueKind.Null)
            {
                if (expiryProp.ValueKind != JsonValueKind.Number || !expiryProp.TryGetDouble(out var expiry))
                    continue;
                if (!double.IsFinite(expiry) || expiry < 0 || expiry > MaxEpochSeconds)
                    continue;

                var dt = DateTimeOffset.FromUnixTimeSeconds((long)Math.Truncate(expiry))
                    .AddSeconds(expiry - Math.Truncate(expiry));
                details.Add(new ResetCredit(dt));
            }
            else
            {
                details.Add(new ResetCredit(null));
            }
        }

        details.Sort((a, b) =>
            (a.ExpiresAt ?? DateTimeOffset.MaxValue).CompareTo(b.ExpiresAt ?? DateTimeOffset.MaxValue));

        var bounded = details.Take(count).ToList();
        var detailsIncomplete = rawCount != details.Count || details.Count != count;
        return new ResetCredits(count, bounded, detailsIncomplete);
    }
}
