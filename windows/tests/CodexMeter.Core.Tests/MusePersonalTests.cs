using CodexMeter.Core.Services;
using Xunit;

namespace CodexMeter.Core.Tests;

public class MusePersonalTests
{
    [Theory]
    [InlineData(2000000000, "20亿 token")]
    [InlineData(0, "0 token")]
    public void FileTokensAreSeparateFromPlan(int count, string expected)
    {
        var json = System.Text.Json.JsonSerializer.Serialize(new { weekly_used_percent = 94, extra_tokens_remaining = count, plan = "free" });
        var summary = MuseParser.ParseLocalUsage(json);
        Assert.Equal("Muse 免费版", summary?.TierName);
        Assert.Equal(expected, summary?.ExtraTokens);
    }

    [Fact]
    public void WeeklyAndExtraAreSeparate()
    {
        var result = MusePersonal.Parse("周限额重置时间：12月31日", "已使用 93%", "已使用 0%（剩余 20\u00a0亿个词元）");
        Assert.Equal(new MusePersonal(7, "12月31日", "20亿 token"), result);
        Assert.Equal("周剩余 7% · 12月31日重置\n额外剩余 20亿 token", result!.Display);
    }

    [Theory]
    [InlineData("已使用 0%", 100)]
    [InlineData("已使用100％", 0)]
    [InlineData("已使用 40.2%", 60)]
    public void MissingExtraIsNotZero(string usage, int remaining)
    {
        var result = MusePersonal.Parse("周限额重置时间：1月1日", usage, null);
        Assert.Equal(new MusePersonal(remaining, "1月1日", null), result);
    }

    [Theory]
    [InlineData("周限额重置时间：2月30日", "已使用 1%")]
    [InlineData("周限额重置时间：1月1日", "已使用 101%")]
    [InlineData("周限额重置时间：1月1日", "已使用 0%（剩余 1 亿个词元）")]
    [InlineData("月限额重置时间：1月1日", "已使用 50%")]
    public void RejectUnrelatedOrInvalidRows(string reset, string usage) =>
        Assert.Null(MusePersonal.Parse(reset, usage, null));
}
