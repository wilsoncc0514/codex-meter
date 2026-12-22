using System.Globalization;
using System.Text.Json;

namespace CodexMeter.Core.Services;

public sealed record PublicResetSchedule(DateTimeOffset From, DateTimeOffset Through);

public sealed record PublicResetEvent(
    string Id,
    string Status,
    string Title,
    DateTimeOffset UpdatedAt,
    DateTimeOffset? ConfirmedAt,
    PublicResetSchedule? Schedule
)
{
    public bool IsCurrent(DateTimeOffset now) => Status switch
    {
        "confirmed" => (now - (ConfirmedAt ?? UpdatedAt)).TotalSeconds is >= 0 and <= 24 * 3600,
        "announced" when Schedule is not null => Schedule.From <= Schedule.Through && now <= Schedule.Through,
        "announced" => (now - UpdatedAt).TotalSeconds is >= 0 and <= 48 * 3600,
        _ => false
    };

    public static PublicResetEvent? SelectCurrent(IEnumerable<PublicResetEvent> events, DateTimeOffset now)
    {
        return events
            .Where(e => e.IsCurrent(now))
            .OrderByDescending(e => string.Equals(e.Status, "confirmed", StringComparison.Ordinal))
            .ThenByDescending(e => string.Equals(e.Status, "confirmed", StringComparison.Ordinal)
                ? (e.ConfirmedAt ?? e.UpdatedAt)
                : DateTimeOffset.MinValue)
            .ThenByDescending(e => e.Schedule is not null && e.Schedule.From <= now && now <= e.Schedule.Through)
            .ThenBy(e => e.Schedule?.From ?? DateTimeOffset.MaxValue)
            .ThenByDescending(e => e.UpdatedAt)
            .FirstOrDefault();
    }
}

public enum PublicResetNewsKind
{
    Loading,
    Unavailable,
    Empty,
    Event
}

public sealed record PublicResetNewsState(
    PublicResetNewsKind Kind,
    PublicResetEvent? Event = null,
    bool Stale = false
)
{
    public static PublicResetNewsState Loading => new(PublicResetNewsKind.Loading);
    public static PublicResetNewsState Unavailable => new(PublicResetNewsKind.Unavailable);
    public static PublicResetNewsState Empty => new(PublicResetNewsKind.Empty);
    public static PublicResetNewsState FromEvent(PublicResetEvent evt, bool stale) =>
        new(PublicResetNewsKind.Event, evt, stale);
}

public static class PublicResetNewsParser
{
    public static PublicResetEvent? Decode(string json, DateTimeOffset now)
    {
        using var doc = JsonDocument.Parse(json);
        if (doc.RootElement.ValueKind != JsonValueKind.Object ||
            !doc.RootElement.TryGetProperty("events", out var eventsEl) ||
            eventsEl.ValueKind != JsonValueKind.Array)
        {
            throw new JsonException("Missing events array.");
        }

        var events = new List<PublicResetEvent>();
        foreach (var item in eventsEl.EnumerateArray().Take(200))
        {
            if (item.ValueKind != JsonValueKind.Object) throw new JsonException("Invalid event item.");
            var id = GetRequiredString(item, "id");
            var status = GetRequiredString(item, "status");
            var title = GetRequiredString(item, "title");
            var updatedAt = ParseRequiredTimestamp(item, "updatedAt");
            var confirmedAt = ParseOptionalTimestamp(item, "confirmedAt");

            PublicResetSchedule? schedule = null;
            if (item.TryGetProperty("schedule", out var schedEl) && schedEl.ValueKind != JsonValueKind.Null)
            {
                if (schedEl.ValueKind != JsonValueKind.Object) throw new JsonException("Invalid schedule.");
                schedule = new PublicResetSchedule(
                    ParseRequiredTimestamp(schedEl, "from"),
                    ParseRequiredTimestamp(schedEl, "through")
                );
            }

            events.Add(new PublicResetEvent(id, status, title, updatedAt, confirmedAt, schedule));
        }

        return PublicResetEvent.SelectCurrent(events, now);
    }

    public static DateTimeOffset RetryDate(string? retryAfterHeader, DateTimeOffset now)
    {
        const double minSeconds = 15 * 60;
        const double maxSeconds = 24 * 3600;

        if (!string.IsNullOrWhiteSpace(retryAfterHeader))
        {
            if (double.TryParse(retryAfterHeader, NumberStyles.Float, CultureInfo.InvariantCulture, out var seconds) &&
                double.IsFinite(seconds))
            {
                return now.AddSeconds(Math.Clamp(seconds, minSeconds, maxSeconds));
            }

            if (DateTimeOffset.TryParseExact(
                retryAfterHeader,
                "r",
                CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal,
                out var date))
            {
                var delta = (date - now).TotalSeconds;
                return now.AddSeconds(Math.Clamp(delta, minSeconds, maxSeconds));
            }
        }

        return now.AddSeconds(minSeconds);
    }

    private static string GetRequiredString(JsonElement obj, string name)
    {
        if (!obj.TryGetProperty(name, out var prop) || prop.ValueKind != JsonValueKind.String)
            throw new JsonException($"Missing string '{name}'.");
        return prop.GetString()!;
    }

    private static DateTimeOffset ParseRequiredTimestamp(JsonElement obj, string name)
    {
        var raw = GetRequiredString(obj, name);
        if (!DateTimeOffset.TryParse(raw, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var dto))
            throw new JsonException($"Invalid timestamp '{name}'.");
        return dto;
    }

    private static DateTimeOffset? ParseOptionalTimestamp(JsonElement obj, string name)
    {
        if (!obj.TryGetProperty(name, out var prop) || prop.ValueKind == JsonValueKind.Null)
            return null;
        if (prop.ValueKind != JsonValueKind.String ||
            !DateTimeOffset.TryParse(prop.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var dto))
        {
            throw new JsonException($"Invalid timestamp '{name}'.");
        }
        return dto;
    }
}
