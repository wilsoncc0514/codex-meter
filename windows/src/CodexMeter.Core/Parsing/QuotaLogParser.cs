using System.Globalization;
using System.Text.Json;
using CodexMeter.Core.Models;

namespace CodexMeter.Core.Parsing;

public sealed class QuotaLogParser
{
    private readonly record struct WindowCandidate(QuotaWindow Window, DateTimeOffset? Timestamp);

    public QuotaReading Parse(IEnumerable<string> lines, DateTimeOffset? now = null)
    {
        var checkTime = now ?? DateTimeOffset.UtcNow;
        var candidates = new List<WindowCandidate>();
        var quotaEventCount = 0;
        var aggregateEventCount = 0;

        foreach (var line in lines)
        {
            if (!line.Contains("\"rate_limits\"", StringComparison.Ordinal)) continue;
            try
            {
                using var doc = JsonDocument.Parse(line);
                var root = doc.RootElement;
                if (!AppServerQuotaParser.TryGetObject(root, "payload", out var payload)) continue;
                if (!AppServerQuotaParser.TryGetObject(payload, "rate_limits", out var rateLimits)) continue;

                quotaEventCount++;
                var limitId = AppServerQuotaParser.GetString(rateLimits, "limit_id");
                if (!string.Equals(limitId, "codex", StringComparison.Ordinal)) continue;

                aggregateEventCount++;
                var ts = ParseDate(AppServerQuotaParser.GetString(root, "timestamp"));
                candidates.AddRange(ExtractWindows(rateLimits, ts));
            }
            catch (JsonException)
            {
                continue;
            }
        }

        if (quotaEventCount == 0)
        {
            return new QuotaReading([], null, checkTime, QuotaDiagnostic.NoQuotaEvents, 0);
        }

        if (aggregateEventCount == 0 || candidates.Count == 0)
        {
            return new QuotaReading([], null, checkTime, QuotaDiagnostic.UnsupportedFormat, quotaEventCount);
        }

        var active = candidates.Where(c => c.Window.ResetsAt > checkTime).ToList();
        if (active.Count == 0)
        {
            var maxTs = candidates.Where(c => c.Timestamp.HasValue).Select(c => c.Timestamp!.Value).DefaultIfEmpty().Max();
            return new QuotaReading(
                [],
                candidates.Any(c => c.Timestamp.HasValue) ? maxTs : null,
                checkTime,
                QuotaDiagnostic.Expired,
                quotaEventCount);
        }

        var windows = active
            .Select(c => c.Window.WindowMinutes)
            .Distinct()
            .Select(duration =>
            {
                var durationCandidates = active.Where(c => c.Window.WindowMinutes == duration).ToList();
                var latestReset = durationCandidates.Max(c => c.Window.ResetsAt);
                var sameWindow = durationCandidates
                    .Where(c => Math.Abs((c.Window.ResetsAt - latestReset).TotalSeconds) <= 120)
                    .ToList();

                return sameWindow
                    .OrderByDescending(c => c.Window.UsedPercent)
                    .ThenByDescending(c => c.Timestamp ?? DateTimeOffset.MinValue)
                    .First()
                    .Window;
            })
            .OrderBy(w => w.WindowMinutes)
            .ToList();

        var matchingTimestamps = active.Where(c => c.Timestamp.HasValue).Select(c => c.Timestamp!.Value).ToList();
        DateTimeOffset? dataTimestamp = matchingTimestamps.Count > 0 ? matchingTimestamps.Max() : null;

        return new QuotaReading(
            windows,
            dataTimestamp,
            checkTime,
            QuotaDiagnostic.Ready,
            quotaEventCount);
    }

    private static IEnumerable<WindowCandidate> ExtractWindows(JsonElement rateLimits, DateTimeOffset? timestamp)
    {
        foreach (var key in new[] { "primary", "secondary", "individual_limit" })
        {
            if (!rateLimits.TryGetProperty(key, out var value)) continue;
            foreach (var c in ExtractWindowsRecursively(value, timestamp, 0))
                yield return c;
        }
    }

    private static IEnumerable<WindowCandidate> ExtractWindowsRecursively(JsonElement value, DateTimeOffset? timestamp, int depth)
    {
        if (depth >= 4) yield break;

        if (value.ValueKind == JsonValueKind.Object)
        {
            var usedPercent = AppServerQuotaParser.GetNumber(value, "used_percent");
            var resetsAt = AppServerQuotaParser.GetNumber(value, "resets_at");
            var windowMinutes = AppServerQuotaParser.GetInt(value, "window_minutes");

            if (usedPercent is not null && resetsAt is not null && windowMinutes is not null &&
                double.IsFinite(usedPercent.Value) && double.IsFinite(resetsAt.Value) &&
                usedPercent >= 0 && usedPercent <= 100 && windowMinutes > 0)
            {
                var resetDate = DateTimeOffset.FromUnixTimeSeconds((long)Math.Truncate(resetsAt.Value))
                    .AddSeconds(resetsAt.Value - Math.Truncate(resetsAt.Value));
                yield return new WindowCandidate(new QuotaWindow(usedPercent.Value, resetDate, windowMinutes.Value), timestamp);
                yield break;
            }

            foreach (var prop in value.EnumerateObject())
            {
                foreach (var c in ExtractWindowsRecursively(prop.Value, timestamp, depth + 1))
                    yield return c;
            }
        }
        else if (value.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in value.EnumerateArray())
            {
                foreach (var c in ExtractWindowsRecursively(item, timestamp, depth + 1))
                    yield return c;
            }
        }
    }

    private static DateTimeOffset? ParseDate(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        if (DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var dto))
            return dto;
        return null;
    }
}
