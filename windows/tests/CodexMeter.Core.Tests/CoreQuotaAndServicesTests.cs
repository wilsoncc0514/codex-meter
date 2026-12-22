using System.Text.Json;
using CodexMeter.Core.Models;
using CodexMeter.Core.Parsing;
using CodexMeter.Core.Recovery;
using CodexMeter.Core.Services;
using Xunit;

namespace CodexMeter.Core.Tests;

public sealed class CoreQuotaAndServicesTests
{
    [Fact]
    public void ParsesAppServerCamelCaseAndSelectsCodexBucket()
    {
        const string json = """
            {
              "rateLimitsByLimitId": {
                "model": {
                  "limitId": "codex_bengalfox",
                  "primary": { "usedPercent": 99, "resetsAt": 1900000000, "windowDurationMins": 300 }
                },
                "aggregate": {
                  "limitId": "codex",
                  "primary": { "usedPercent": 25, "resetsAt": 1900000000, "windowDurationMins": 300 },
                  "secondary": { "usedPercent": 12, "resetsAt": 1900500000, "windowDurationMins": 10080 }
                }
              },
              "rateLimitResetCredits": {
                "availableCount": 2,
                "credits": [
                  { "status": "available", "expiresAt": 1900000000 }
                ]
              }
            }
            """;

        using var doc = JsonDocument.Parse(json);
        var now = DateTimeOffset.FromUnixTimeSeconds(1785500000);
        var reading = AppServerQuotaParser.Parse(doc.RootElement, now);

        Assert.NotNull(reading);
        Assert.Equal(25, reading!.Window(300)!.UsedPercent);
        Assert.Equal(12, reading.Window(10_080)!.UsedPercent);
        Assert.NotNull(reading.ResetCredits);
        Assert.Equal(2, reading.ResetCredits!.AvailableCount);
        Assert.True(reading.ResetCredits.DetailsIncomplete);
    }

    [Fact]
    public void QuotaLogParserIgnoresTransientZeroWithinSameWindow()
    {
        var now = DateTimeOffset.FromUnixTimeSeconds(1800000000);
        var futureReset = now.AddHours(3).ToUnixTimeSeconds();
        var lines = new[]
        {
            $$"""{"timestamp":"2026-12-22T01:00:00Z","payload":{"rate_limits":{"limit_id":"codex","primary":{"used_percent":42,"resets_at":{{futureReset}},"window_minutes":300}}}}""",
            $$"""{"timestamp":"2026-12-22T01:01:00Z","payload":{"rate_limits":{"limit_id":"codex","primary":{"used_percent":0,"resets_at":{{futureReset}},"window_minutes":300}}}}"""
        };

        var reading = new QuotaLogParser().Parse(lines, now);
        Assert.Equal(QuotaDiagnostic.Ready, reading.Diagnostic);
        Assert.Equal(42, reading.Window(300)!.UsedPercent);
    }

    [Fact]
    public void RecoveryDetectorAndAccountGateEnforceConfirmationAndSwitchReset()
    {
        var gate = new RecoveryAccountGate();
        Assert.False(gate.CanCompare("acct-a"));
        Assert.True(gate.CanCompare("acct-a"));
        Assert.False(gate.CanCompare("acct-b"));

        var detector = new QuotaRecoveryDetector();
        var t0 = DateTimeOffset.UtcNow;
        var prev = new QuotaObservation(300, 15, t0.AddHours(3), t0);
        var curr = new QuotaObservation(300, 100, t0.AddHours(5), t0.AddMinutes(1));
        var evt = detector.Detect(prev, curr, t0.AddMinutes(1));

        Assert.NotNull(evt);
        Assert.Equal(QuotaRecoveryKind.EarlyReset, evt!.Kind);
        Assert.True(detector.Confirms(evt, new QuotaObservation(300, 98, t0.AddHours(5), t0.AddMinutes(2))));
    }

    [Fact]
    public void WorkBuddyParserParsesCreditPackagesAndRejectsInvalidExpiry()
    {
        const string json = """
            {"code":0,"data":{"Packages":[{"CapacityUnit":"credits","CycleRemainCapacity":"12.5","CycleTotalCapacity":"20"},{"CapacityUnit":"tokens","CycleRemainCapacity":100,"CycleTotalCapacity":100}]}}
            """;

        var balance = WorkBuddyParser.ParseSummary(json);
        Assert.Equal(12.5, balance.Remaining);
        Assert.Equal(20, balance.Total);
        Assert.Null(WorkBuddyParser.ComputeExpiry(0, DateTimeOffset.UtcNow));
        Assert.NotNull(WorkBuddyParser.ComputeExpiry(3600, DateTimeOffset.UtcNow));
    }

    [Fact]
    public void PublicResetNewsParsesEventsAndBoundsRetryAfter()
    {
        var now = DateTimeOffset.Parse("2026-10-28T02:00:00Z");
        const string json = """
            {"events":[{"id":"confirmed","status":"confirmed","title":"报道","updatedAt":"2026-10-28T01:00:00Z","confirmedAt":"2026-10-28T01:00:00Z","schedule":null}]}
            """;

        var evt = PublicResetNewsParser.Decode(json, now);
        Assert.NotNull(evt);
        Assert.Equal("confirmed", evt!.Id);
        Assert.Equal(900, (PublicResetNewsParser.RetryDate("10", now) - now).TotalSeconds);
        Assert.Equal(86400, (PublicResetNewsParser.RetryDate("999999", now) - now).TotalSeconds);
    }
}
