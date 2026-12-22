using System.Globalization;
using System.Text.Json;
using CodexMeter.Core.Models;

namespace CodexMeter.Core.Parsing;

public static class AppServerQuotaParser
{
    public static QuotaReading? Parse(JsonElement result, DateTimeOffset? now = null)
    {
        if (result.ValueKind != JsonValueKind.Object) return null;
        var timestamp = now ?? DateTimeOffset.UtcNow;

        var buckets = QuotaBuckets(result);
        JsonElement? preferred = null;
        foreach (var bucket in buckets)
        {
            var limitId = GetString(bucket, "limitId") ?? GetString(bucket, "limit_id");
            if (string.Equals(limitId, "codex", StringComparison.Ordinal))
            {
                preferred = bucket;
                break;
            }
            preferred ??= bucket;
        }

        if (preferred is null) return null;

        var windows = new List<QuotaWindow>();
        foreach (var key in new[] { "primary", "secondary" })
        {
            if (preferred.Value.TryGetProperty(key, out var windowEl) && ParseWindow(windowEl) is { } w)
            {
                windows.Add(w);
            }
        }

        if (windows.Count == 0) return null;
        windows.Sort((a, b) => a.WindowMinutes.CompareTo(b.WindowMinutes));

        ResetCredits? credits = null;
        if (result.TryGetProperty("rateLimitResetCredits", out var creditsEl))
        {
            credits = ResetCreditsParser.Parse(creditsEl);
        }

        return new QuotaReading(
            Windows: windows,
            DataTimestamp: timestamp,
            CheckedAt: timestamp,
            Diagnostic: QuotaDiagnostic.Ready,
            QuotaEventCount: 1,
            ResetCredits: credits
        );
    }

    private static List<JsonElement> QuotaBuckets(JsonElement result)
    {
        var buckets = new List<JsonElement>();
        if (TryGetObject(result, "rateLimits", out var rateLimits) ||
            TryGetObject(result, "rate_limits", out rateLimits))
        {
            buckets.Add(rateLimits);
        }

        if (TryGetObject(result, "rateLimitsByLimitId", out var byId) ||
            TryGetObject(result, "rate_limits_by_limit_id", out byId))
        {
            foreach (var prop in byId.EnumerateObject())
            {
                if (prop.Value.ValueKind == JsonValueKind.Object)
                {
                    buckets.Add(prop.Value);
                }
            }
        }
        return buckets;
    }

    private static QuotaWindow? ParseWindow(JsonElement obj)
    {
        if (obj.ValueKind != JsonValueKind.Object) return null;
        var usedPercent = GetNumber(obj, "usedPercent") ?? GetNumber(obj, "used_percent");
        var resetsAt = GetNumber(obj, "resetsAt") ?? GetNumber(obj, "resets_at");
        var minutes = GetInt(obj, "windowDurationMins")
            ?? GetInt(obj, "windowMinutes")
            ?? GetInt(obj, "window_minutes");

        if (usedPercent is null || resetsAt is null || minutes is null) return null;
        if (!double.IsFinite(usedPercent.Value) || !double.IsFinite(resetsAt.Value)) return null;
        if (usedPercent < 0 || usedPercent > 100 || minutes <= 0) return null;

        var resetDate = DateTimeOffset.FromUnixTimeSeconds((long)Math.Truncate(resetsAt.Value))
            .AddSeconds(resetsAt.Value - Math.Truncate(resetsAt.Value));
        return new QuotaWindow(usedPercent.Value, resetDate, minutes.Value);
    }

    internal static bool TryGetObject(JsonElement element, string name, out JsonElement obj)
    {
        if (element.ValueKind == JsonValueKind.Object &&
            element.TryGetProperty(name, out obj) &&
            obj.ValueKind == JsonValueKind.Object)
        {
            return true;
        }
        obj = default;
        return false;
    }

    public static string? GetString(JsonElement element, string name)
    {
        if (element.ValueKind == JsonValueKind.Object &&
            element.TryGetProperty(name, out var prop) &&
            prop.ValueKind == JsonValueKind.String)
        {
            return prop.GetString();
        }
        return null;
    }

    internal static double? GetNumber(JsonElement element, string name)
    {
        if (element.ValueKind != JsonValueKind.Object || !element.TryGetProperty(name, out var prop))
            return null;
        return prop.ValueKind switch
        {
            JsonValueKind.Number when prop.TryGetDouble(out var d) => d,
            JsonValueKind.String when double.TryParse(prop.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var d) => d,
            _ => null
        };
    }

    public static int? GetInt(JsonElement element, string name)
    {
        if (element.ValueKind != JsonValueKind.Object || !element.TryGetProperty(name, out var prop))
            return null;
        return prop.ValueKind switch
        {
            JsonValueKind.Number when prop.TryGetInt32(out var i) => i,
            JsonValueKind.Number when prop.TryGetDouble(out var d) && double.IsFinite(d) => (int)d,
            JsonValueKind.String when int.TryParse(prop.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var i) => i,
            _ => null
        };
    }
}
