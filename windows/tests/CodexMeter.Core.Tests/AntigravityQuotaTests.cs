using CodexMeter.Core.Services;
using Xunit;

namespace CodexMeter.Core.Tests;

public sealed class AntigravityQuotaTests
{
    [Fact]
    public void ParsesTopLevelGroupsAndSorts5hBeforeWeekly()
    {
        const string json = """
            {
              "groups": [
                {
                  "displayName": "Gemini Models",
                  "buckets": [
                    { "bucketId": "gemini-weekly", "window": "weekly", "remainingFraction": 0.64, "resetTime": "2026-12-29T00:00:00Z" },
                    { "bucketId": "gemini-5h", "window": "5h", "remainingFraction": 0.82, "resetTime": "2026-12-22T05:00:00Z" }
                  ]
                }
              ]
            }
            """;

        var windows = AntigravityQuotaParser.ParseSummary(json);
        Assert.Equal(2, windows.Count);
        Assert.Equal("5h", windows[0].Window);
        Assert.Equal(82, windows[0].Remaining);
        Assert.Equal("weekly", windows[1].Window);
        Assert.Equal(64, windows[1].Remaining);
    }

    [Fact]
    public void TreatsExhaustedProto3OmittedFractionWithResetTimeAsZeroAndSkipsDisabled()
    {
        const string json = """
            {
              "groups": [
                {
                  "displayName": "Gemini",
                  "buckets": [
                    { "bucketId": "gemini-5h", "resetTime": "2026-12-22T05:00:00Z" },
                    { "window": "weekly", "remainingAmount": "0" },
                    { "window": "5h", "remainingFraction": 0.9, "disabled": true }
                  ]
                },
                { "displayName": "Empty" }
              ]
            }
            """;

        var windows = AntigravityQuotaParser.ParseSummary(json);
        Assert.Equal(2, windows.Count);
        Assert.Equal("5h", windows[0].Window);
        Assert.Equal(0, windows[0].Remaining);
        Assert.Equal("weekly", windows[1].Window);
        Assert.Equal(0, windows[1].Remaining);
    }

    [Fact]
    public void SkipsMissingFractionWithoutDiscardingOtherWindows()
    {
        const string json = """
            {"response":{"groups":[{"displayName":"Gemini","buckets":[{"window":"5h"},{"window":"weekly","remainingFraction":0.5}]}]}}
            """;

        var windows = AntigravityQuotaParser.ParseSummary(json);
        Assert.Single(windows);
        Assert.Equal("weekly", windows[0].Window);
        Assert.Equal(50, windows[0].Remaining);
    }

    [Fact]
    public void FallsBackToUserStatusWithModelOrAlias()
    {
        const string json = """
            {
              "userStatus": {
                "cascadeModelConfigData": {
                  "clientModelConfigs": [
                    { "modelOrAlias": { "model": "gemini-3-pro" }, "quotaInfo": { "remainingFraction": 0.45 } },
                    { "label": "Unknown", "quotaInfo": { "resetTime": "2026-12-01T10:00:00Z" } },
                    { "label": "Disabled", "quotaInfo": { "remainingFraction": 0.9, "disabled": true } }
                  ]
                }
              }
            }
            """;

        var windows = AntigravityQuotaParser.ParseUserStatus(json);
        Assert.Single(windows);
        Assert.Equal("gemini-3-pro", windows[0].Group);
        Assert.Equal("模型额度（降级）", windows[0].Window);
        Assert.Equal(45, windows[0].Remaining);
    }

    [Fact]
    public void MergesSameFamilyModelsWithIdenticalQuotaInUserStatus()
    {
        const string json = """
            {
              "userStatus": {
                "cascadeModelConfigData": {
                  "clientModelConfigs": [
                    { "label": "Gemini 3 Pro (High)", "quotaInfo": { "remainingFraction": 0.8, "resetTime": "2026-12-24T12:00:00Z" } },
                    { "label": "Gemini 3 Pro (Low)", "quotaInfo": { "remainingFraction": 0.8, "resetTime": "2026-12-24T12:00:00Z" } },
                    { "label": "Gemini 3 Flash", "quotaInfo": { "remainingFraction": 1.0 } },
                    { "label": "Claude Sonnet 4.5", "quotaInfo": { "remainingFraction": 0.8, "resetTime": "2026-12-24T12:00:00Z" } },
                    { "label": "Claude Opus 4.5", "quotaInfo": { "remainingFraction": 0.8, "resetTime": "2026-12-24T12:00:00Z" } }
                  ]
                }
              }
            }
            """;

        var windows = AntigravityQuotaParser.ParseUserStatus(json);
        Assert.Equal(3, windows.Count);
        Assert.Equal("Gemini（2 个模型）", windows[0].Group);
        Assert.Equal("Gemini 3 Flash", windows[1].Group);
        Assert.Equal("Claude（2 个模型）", windows[2].Group);
    }

    [Fact]
    public void DiscoversNewestLiveDaemonFilesEvenPastSixteenStaleFiles()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"ag-daemon-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var baseTime = new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc);
            for (var i = 0; i < 20; i++)
            {
                var p = Path.Combine(tempDir, $"dead-{i}.json");
                File.WriteAllText(p, """{"pid":1001,"httpPort":50000,"csrfToken":"dead"}""");
                File.SetLastWriteTimeUtc(p, baseTime.AddSeconds(i));
            }

            var olderLive = Path.Combine(tempDir, "live-old.json");
            File.WriteAllText(olderLive, """{"pid":2001,"httpPort":50001,"csrfToken":"old"}""");
            File.SetLastWriteTimeUtc(olderLive, baseTime.AddSeconds(100));

            var newerLive = Path.Combine(tempDir, "live-new.json");
            File.WriteAllText(newerLive, """{"pid":2002,"httpPort":50002,"csrfToken":"new"}""");
            File.SetLastWriteTimeUtc(newerLive, baseTime.AddSeconds(200));

            var discovered = AntigravityQuotaParser.DiscoverEndpoints(tempDir, pid => pid is 2001 or 2002);
            Assert.Equal([50002, 50001], discovered.Select(e => e.HttpPort!.Value).ToArray());
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public async Task PrefersSummaryEndpointOverEarlierUserStatusFallback()
    {
        var endpoints = new[]
        {
            new AntigravityEndpoint(1, 41001, "t1"),
            new AntigravityEndpoint(2, 41002, "t2")
        };

        var result = await AntigravityQuotaParser.FetchDetailedAsync(endpoints, (method, port, _, _, _) =>
        {
            if (port == 41001 && method == "GetUserStatus")
            {
                return Task.FromResult((200, """{"userStatus":{"cascadeModelConfigData":{"clientModelConfigs":[{"label":"Model A","quotaInfo":{"remainingFraction":0.3}}]}}}"""));
            }
            if (port == 41002 && method == "RetrieveUserQuotaSummary")
            {
                return Task.FromResult((200, """{"groups":[{"displayName":"Gemini","buckets":[{"window":"5h","remainingFraction":0.9}]}]}"""));
            }
            return Task.FromResult((404, ""));
        });

        Assert.Equal(AntigravitySource.Summary, result.Source);
        Assert.True(result.HasRunningDaemon);
        Assert.Equal(AntigravityStatusKind.Ready, result.Status.Kind);
        Assert.Equal(90, result.Status.Windows[0].Remaining);
    }
}
