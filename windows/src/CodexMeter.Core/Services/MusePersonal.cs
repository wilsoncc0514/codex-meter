using System.Globalization;
using System.Text.RegularExpressions;

namespace CodexMeter.Core.Services;

public sealed record MusePersonal(int Remaining, string ResetLabel, string? Extra)
{
    public string Display => $"周剩余 {Remaining}% · {ResetLabel}重置\n额外剩余 {Extra ?? "未提供"}";

    // Desktop Muse only shows a calendar day. Don't manufacture a time or year.
    public static MusePersonal? Parse(string reset, string usage, string? extra)
    {
        if (reset.Length > 80 || usage.Length > 40) return null;
        var day = Regex.Match(reset.Trim(), @"^周限额重置时间[：:]\s*(\d{1,2})月(\d{1,2})日$");
        if (!day.Success || !int.TryParse(day.Groups[1].Value, out var month)
            || !int.TryParse(day.Groups[2].Value, out var date)
            || month is < 1 or > 12 || date < 1 || date > DateTime.DaysInMonth(2000, month)) return null;

        var value = Regex.Match(usage.Trim(), @"^已使用\s*(\d{1,3}(?:\.\d+)?)\s*[%％]$");
        if (!value.Success || !decimal.TryParse(value.Groups[1].Value, NumberStyles.AllowDecimalPoint,
            CultureInfo.InvariantCulture, out var used) || used > 100) return null;

        string? tokens = null;
        if (extra is { Length: <= 100 })
        {
            var match = Regex.Match(extra, @"剩余\s*([0-9]+(?:,[0-9]{3})*(?:\.[0-9]+)?)\s*([亿万]?)个?词元[）)]?$");
            if (match.Success) tokens = $"{match.Groups[1].Value}{match.Groups[2].Value} token";
        }
        return new MusePersonal(100 - (int)Math.Round(used, MidpointRounding.AwayFromZero),
            $"{month}月{date}日", tokens);
    }
}
