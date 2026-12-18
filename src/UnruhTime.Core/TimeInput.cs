using System.Globalization;

namespace UnruhTime.Core;

/// <summary>Parses user-entered points in time: "10:30" (today), "2027-01-05 10:30", "-15m" (15 minutes ago).</summary>
public static class TimeInput
{
    // "Hmm" would not parse "930" (H reads two digits), so three digits get a leading zero instead (see TryParseTime).
    private static readonly string[] TimeFormats = ["H:mm", "HH:mm", "H:mm:ss", "HH:mm:ss", "HHmm"];
    private static readonly string[] DateTimeFormats = ["yyyy-MM-dd H:mm", "yyyy-MM-dd HH:mm", "yyyy-MM-ddTHH:mm"];

    public static DateTimeOffset Parse(string text, DateTimeOffset nowUtc, TimeZoneInfo zone)
        => TryParse(text, nowUtc, zone, out var value)
            ? value
            : throw new UnruhException($"Invalid time '{text}'. Use HH:mm, yyyy-MM-dd HH:mm or -15m.");

    /// <summary>Parses a time of day ("9:30", "0930") on a given local day.</summary>
    public static bool TryParseOn(DateOnly day, string? text, TimeZoneInfo zone, out DateTimeOffset value)
    {
        value = default;
        if (string.IsNullOrWhiteSpace(text) || !TryParseTime(text.Trim(), out var time))
        {
            return false;
        }

        var local = day.ToDateTime(time);
        value = new DateTimeOffset(local, zone.GetUtcOffset(local));
        return true;
    }

    public static bool TryParse(string? text, DateTimeOffset nowUtc, TimeZoneInfo zone, out DateTimeOffset value)
    {
        value = default;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var s = text.Trim();

        // relative: "-15m", "-1h30m"
        if (s.StartsWith('-') && Duration.TryParse(s[1..], out var ago))
        {
            value = nowUtc - ago;
            return true;
        }

        DateTime local;
        if (TryParseTime(s, out var time))
        {
            local = TimeZoneInfo.ConvertTime(nowUtc, zone).Date + time.ToTimeSpan();
        }
        else if (!DateTime.TryParseExact(s, DateTimeFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out local))
        {
            return false;
        }

        value = new DateTimeOffset(local, zone.GetUtcOffset(local));
        return true;
    }

    /// <summary>A time of day: "9:30", "09:30:15", "0930", "930".</summary>
    private static bool TryParseTime(string s, out TimeOnly time)
    {
        if (s.Length == 3 && s.All(char.IsAsciiDigit))
        {
            s = "0" + s;
        }

        return TimeOnly.TryParseExact(s, TimeFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out time);
    }
}
