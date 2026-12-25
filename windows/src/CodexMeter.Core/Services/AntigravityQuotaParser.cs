using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace CodexMeter.Core.Services;

public sealed record AntigravityWindow(
    string Group,
    string Window,
    int Remaining,
    DateTimeOffset? Reset
);

public enum AntigravitySource
{
    Summary,
    UserStatusFallback,
    Unavailable
}

public enum AntigravityStatusKind
{
    Loading,
    Unavailable,
    Ready
}

public sealed record AntigravityStatus(
    AntigravityStatusKind Kind,
    IReadOnlyList<AntigravityWindow> Windows
)
{
    public static AntigravityStatus Loading => new(AntigravityStatusKind.Loading, []);
    public static AntigravityStatus Unavailable => new(AntigravityStatusKind.Unavailable, []);
    public static AntigravityStatus Ready(IReadOnlyList<AntigravityWindow> windows) =>
        new(AntigravityStatusKind.Ready, windows);
}

public sealed record AntigravityFetchResult(
    AntigravityStatus Status,
    AntigravitySource Source,
    bool HasRunningDaemon
);

public sealed record AntigravityEndpoint(
    int? Pid,
    int? HttpPort,
    string? CsrfToken
);

public static class AntigravityQuotaParser
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private sealed class SummaryResponseDto
    {
        public SummaryBodyDto? Response { get; set; }
        public List<GroupDto>? Groups { get; set; }
    }

    private sealed class SummaryBodyDto
    {
        public List<GroupDto>? Groups { get; set; }
    }

    private sealed class GroupDto
    {
        public string? DisplayName { get; set; }
        public List<BucketDto>? Buckets { get; set; }
    }

    private sealed class BucketDto
    {
        public string? BucketId { get; set; }
        public string? DisplayName { get; set; }
        public string? Window { get; set; }
        public double? RemainingFraction { get; set; }
        public JsonElement? RemainingAmount { get; set; }
        public string? ResetTime { get; set; }
        public bool? Disabled { get; set; }
    }

    private sealed class UserStatusResponseDto
    {
        public UserStatusDto? UserStatus { get; set; }
    }

    private sealed class UserStatusDto
    {
        public CascadeModelConfigDataDto? CascadeModelConfigData { get; set; }
    }

    private sealed class CascadeModelConfigDataDto
    {
        public List<ClientModelConfigDto>? ClientModelConfigs { get; set; }
    }

    private sealed class ClientModelConfigDto
    {
        public string? Label { get; set; }
        public string? ModelId { get; set; }
        public ModelOrAliasDto? ModelOrAlias { get; set; }
        public QuotaInfoDto? QuotaInfo { get; set; }
    }

    private sealed class ModelOrAliasDto
    {
        public string? Model { get; set; }
    }

    private sealed class QuotaInfoDto
    {
        public double? RemainingFraction { get; set; }
        public string? ResetTime { get; set; }
        public bool? Disabled { get; set; }
    }

    public static IReadOnlyList<AntigravityWindow> ParseSummary(string json)
    {
        var dto = JsonSerializer.Deserialize<SummaryResponseDto>(json, JsonOptions)
            ?? throw new JsonException("Empty summary response");
        var groups = dto.Response?.Groups ?? dto.Groups ?? [];
        var result = new List<AntigravityWindow>();

        foreach (var group in groups.Take(20))
        {
            var groupWindows = new List<AntigravityWindow>();
            var groupName = Truncate(group.DisplayName ?? "模型额度", 80);

            foreach (var bucket in (group.Buckets ?? []).Take(20))
            {
                if (bucket.Disabled == true) continue;
                var window = ResolveWindow(bucket);
                if (window is null) continue;

                var reset = ParseTimestamp(bucket.ResetTime);
                double fraction;
                if (bucket.RemainingFraction.HasValue)
                {
                    var explicitFraction = bucket.RemainingFraction.Value;
                    if (!double.IsFinite(explicitFraction) || explicitFraction < 0 || explicitFraction > 1)
                        continue;
                    fraction = explicitFraction;
                }
                else if (reset.HasValue || ParseInt64(bucket.RemainingAmount) == 0)
                {
                    // Proto3 JSON omits 0.0 default values when a bucket is exhausted.
                    fraction = 0;
                }
                else
                {
                    continue;
                }

                var remaining = (int)Math.Round(fraction * 100.0, MidpointRounding.AwayFromZero);
                groupWindows.Add(new AntigravityWindow(groupName, Truncate(window, 40), remaining, reset));
            }

            result.AddRange(groupWindows
                .Select((w, idx) => (Window: w, Index: idx))
                .OrderBy(x => WindowSortRank(x.Window.Window))
                .ThenBy(x => x.Index)
                .Select(x => x.Window));
        }

        return result;
    }

    public static IReadOnlyList<AntigravityWindow> ParseUserStatus(string json)
    {
        var dto = JsonSerializer.Deserialize<UserStatusResponseDto>(json, JsonOptions)
            ?? throw new JsonException("Empty user status response");
        var configs = dto.UserStatus?.CascadeModelConfigData?.ClientModelConfigs ?? [];
        var raw = new List<(string Name, string Family, int Remaining, DateTimeOffset? Reset)>();

        foreach (var config in configs.Take(50))
        {
            var quota = config.QuotaInfo;
            if (quota is null || quota.Disabled == true) continue;
            if (!quota.RemainingFraction.HasValue) continue;
            var fraction = quota.RemainingFraction.Value;
            if (!double.IsFinite(fraction) || fraction < 0 || fraction > 1) continue;

            var name = config.Label ?? config.ModelId ?? config.ModelOrAlias?.Model;
            if (string.IsNullOrWhiteSpace(name)) continue;

            var trimmed = Truncate(name, 80);
            var reset = ParseTimestamp(quota.ResetTime);
            var remaining = (int)Math.Round(fraction * 100.0, MidpointRounding.AwayFromZero);
            raw.Add((trimmed, ModelFamilyKey(trimmed), remaining, reset));
        }

        return raw
            .GroupBy(item => (item.Family, item.Remaining, ResetEpoch: item.Reset?.ToUnixTimeSeconds()))
            .Select(group =>
            {
                var first = group.First();
                var count = group.Count();
                var displayGroup = count == 1 ? first.Name : Truncate($"{first.Family}（{count} 个模型）", 80);
                return new AntigravityWindow(displayGroup, "模型额度（降级）", first.Remaining, first.Reset);
            })
            .ToList();
    }

    private static string ModelFamilyKey(string name)
    {
        var lower = name.ToLowerInvariant();
        if (lower.Contains("gemini", StringComparison.Ordinal)) return "Gemini";
        if (lower.Contains("claude", StringComparison.Ordinal)) return "Claude";
        if (lower.Contains("gpt", StringComparison.Ordinal)) return "GPT";
        return name;
    }

    public static IReadOnlyList<AntigravityEndpoint> DiscoverEndpoints(
        string directory,
        Func<int, bool> isProcessAlive)
    {
        if (!Directory.Exists(directory)) return [];

        IEnumerable<string> jsonFiles;
        try
        {
            jsonFiles = Directory.EnumerateFiles(directory, "*.json", SearchOption.TopDirectoryOnly);
        }
        catch
        {
            return [];
        }

        var ordered = jsonFiles
            .Select(path =>
            {
                try
                {
                    var info = new FileInfo(path);
                    if (!info.Exists || info.Length > 65536) return (Path: (string?)null, Time: DateTime.MinValue);
                    return (Path: path, Time: info.LastWriteTimeUtc);
                }
                catch
                {
                    return (Path: (string?)null, Time: DateTime.MinValue);
                }
            })
            .Where(x => x.Path is not null)
            .OrderByDescending(x => x.Time);

        var endpoints = new List<AntigravityEndpoint>();
        foreach (var entry in ordered)
        {
            try
            {
                var content = File.ReadAllText(entry.Path!, Encoding.UTF8);
                var ep = JsonSerializer.Deserialize<AntigravityEndpoint>(content, JsonOptions);
                if (ep is null || ep.HttpPort is not (>= 1 and <= 65535)) continue;
                if (string.IsNullOrEmpty(ep.CsrfToken)) continue;
                if (ep.Pid.HasValue && !isProcessAlive(ep.Pid.Value)) continue;

                endpoints.Add(ep);
                if (endpoints.Count >= 16) break;
            }
            catch
            {
                continue;
            }
        }
        return endpoints;
    }

    public static async Task<AntigravityFetchResult> FetchDetailedAsync(
        IReadOnlyList<AntigravityEndpoint> endpoints,
        Func<string, int, string, string, CancellationToken, Task<(int StatusCode, string Body)>> transport,
        CancellationToken cancellationToken = default)
    {
        if (endpoints.Count == 0)
        {
            return new AntigravityFetchResult(AntigravityStatus.Unavailable, AntigravitySource.Unavailable, false);
        }

        IReadOnlyList<AntigravityWindow>? fallbackWindows = null;

        foreach (var endpoint in endpoints)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (endpoint.HttpPort is not (>= 1 and <= 65535) || string.IsNullOrEmpty(endpoint.CsrfToken))
                continue;

            var port = endpoint.HttpPort.Value;
            var token = endpoint.CsrfToken;

            var summary = await TryQueryAsync("RetrieveUserQuotaSummary", port, token, "{}", ParseSummary, transport, cancellationToken);
            if (summary is { Count: > 0 })
            {
                return new AntigravityFetchResult(AntigravityStatus.Ready(summary), AntigravitySource.Summary, true);
            }

            if (fallbackWindows is null)
            {
                const string metadataPayload = """{"metadata":{"ideName":"antigravity","extensionName":"antigravity","locale":"en"}}""";
                var userStatus = await TryQueryAsync("GetUserStatus", port, token, metadataPayload, ParseUserStatus, transport, cancellationToken);
                if (userStatus is null || userStatus.Count == 0)
                {
                    userStatus = await TryQueryAsync("GetUserStatus", port, token, "{}", ParseUserStatus, transport, cancellationToken);
                }
                if (userStatus is { Count: > 0 })
                {
                    fallbackWindows = userStatus;
                }
            }
        }

        if (fallbackWindows is not null)
        {
            return new AntigravityFetchResult(AntigravityStatus.Ready(fallbackWindows), AntigravitySource.UserStatusFallback, true);
        }

        return new AntigravityFetchResult(AntigravityStatus.Unavailable, AntigravitySource.Unavailable, true);
    }

    private static async Task<IReadOnlyList<AntigravityWindow>?> TryQueryAsync(
        string method,
        int port,
        string token,
        string payload,
        Func<string, IReadOnlyList<AntigravityWindow>> parser,
        Func<string, int, string, string, CancellationToken, Task<(int StatusCode, string Body)>> transport,
        CancellationToken cancellationToken)
    {
        try
        {
            var (statusCode, body) = await transport(method, port, token, payload, cancellationToken);
            if (statusCode != 200 || string.IsNullOrWhiteSpace(body)) return null;
            return parser(body);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            return null;
        }
    }

    private static int WindowSortRank(string window) => window.ToLowerInvariant() switch
    {
        "5h" => 0,
        "weekly" => 1,
        _ => 2
    };

    private static string? ResolveWindow(BucketDto bucket)
    {
        if (!string.IsNullOrWhiteSpace(bucket.Window))
            return bucket.Window.Trim();

        foreach (var hint in new[] { bucket.BucketId, bucket.DisplayName })
        {
            if (string.IsNullOrWhiteSpace(hint)) continue;
            var lower = hint.Trim().ToLowerInvariant();
            if (lower.Contains("5h", StringComparison.Ordinal) ||
                lower.Contains("five hour", StringComparison.Ordinal) ||
                lower.Contains("five_hour", StringComparison.Ordinal))
            {
                return "5h";
            }
            if (lower.Contains("weekly", StringComparison.Ordinal))
            {
                return "weekly";
            }
        }

        return string.IsNullOrWhiteSpace(bucket.DisplayName) ? null : bucket.DisplayName.Trim();
    }

    private static long? ParseInt64(JsonElement? element)
    {
        if (element is null) return null;
        var el = element.Value;
        return el.ValueKind switch
        {
            JsonValueKind.Number when el.TryGetInt64(out var val) => val,
            JsonValueKind.String when long.TryParse(el.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var val) => val,
            _ => null
        };
    }

    private static DateTimeOffset? ParseTimestamp(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        return DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var dto)
            ? dto
            : null;
    }

    private static string Truncate(string value, int maxLength) =>
        value.Length <= maxLength ? value : value[..maxLength];
}
