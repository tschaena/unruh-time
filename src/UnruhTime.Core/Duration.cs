using System.Globalization;
using System.Text.RegularExpressions;

namespace UnruhTime.Core;

/// <summary>Parsing and formatting of durations: "6h", "2h30m", "90m", "1:30", "2.5" (hours).</summary>
public static partial class Duration
{
    public static TimeSpan Parse(string text)
        => TryParse(text, out var value)
            ? value
            : throw new UnruhException(
                $"Invalid duration '{text}'. Use e.g. 6h, 2h30m, 90m, 1:30 or 2.5 (hours).");

    public static bool TryParse(string? text, out TimeSpan value)
    {
        value = TimeSpan.Zero;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var s = text.Trim().ToLowerInvariant().Replace(" ", string.Empty);

        var hm = HoursMinutes().Match(s);
        if (hm.Success && (hm.Groups[1].Success || hm.Groups[2].Success))
        {
            double hours = hm.Groups[1].Success ? ParseNumber(hm.Groups[1].Value) : 0;
            double minutes = hm.Groups[2].Success ? ParseNumber(hm.Groups[2].Value) : 0;
            value = FromMinutes(hours * 60 + minutes);
            return true;
        }

        var clock = Clock().Match(s);
        if (clock.Success)
        {
            var minutes = int.Parse(clock.Groups[2].Value, CultureInfo.InvariantCulture);
            if (minutes >= 60)
            {
                return false;
            }

            value = FromMinutes(int.Parse(clock.Groups[1].Value, CultureInfo.InvariantCulture) * 60 + minutes);
            return true;
        }

        if (Number().IsMatch(s))
        {
            value = FromMinutes(ParseNumber(s) * 60);
            return true;
        }

        return false;
    }

    /// <summary>"2:05", "-0:30".</summary>
    public static string FormatHm(TimeSpan value)
    {
        var totalMinutes = (long)Math.Round(value.TotalMinutes, MidpointRounding.AwayFromZero);
        var sign = totalMinutes < 0 ? "-" : string.Empty;
        totalMinutes = Math.Abs(totalMinutes);
        return $"{sign}{totalMinutes / 60}:{totalMinutes % 60:00}";
    }

    /// <summary>
    /// For display where time is not running: like <see cref="FormatHm"/>, but a duration that is not
    /// zero and rounds to no minute shows as "&lt;0:01" instead of "0:00".
    /// </summary>
    public static string FormatHmDisplay(TimeSpan value)
    {
        var text = FormatHm(value);
        return value != TimeSpan.Zero && Math.Abs(value.TotalMinutes) < 0.5
            ? (value < TimeSpan.Zero ? "-<0:01" : "<0:01")
            : text;
    }

    /// <summary>For the screen: <see cref="FormatHmDisplay"/> with the unit, "2:05 h", so it is not read as minutes:seconds.</summary>
    public static string FormatHmLabel(TimeSpan value) => FormatHmDisplay(value) + " h";

    /// <summary>"2:05:09", "-0:30:00", "0:00:42".</summary>
    public static string FormatHms(TimeSpan value)
    {
        var totalSeconds = (long)Math.Round(value.TotalSeconds, MidpointRounding.AwayFromZero);
        var sign = totalSeconds < 0 ? "-" : string.Empty;
        totalSeconds = Math.Abs(totalSeconds);
        return $"{sign}{totalSeconds / 3600}:{totalSeconds / 60 % 60:00}:{totalSeconds % 60:00}";
    }

    /// <summary>Decimal hours with two decimals, invariant culture: "2.08".</summary>
    public static string FormatHours(TimeSpan value)
        => Math.Round(value.TotalHours, 2, MidpointRounding.AwayFromZero).ToString("0.00", CultureInfo.InvariantCulture);

    /// <summary>Compact input form: "2h30m", "45m", "3h".</summary>
    public static string FormatShort(TimeSpan value)
    {
        var totalMinutes = (long)Math.Round(value.TotalMinutes);
        var h = totalMinutes / 60;
        var m = totalMinutes % 60;
        return (h, m) switch
        {
            (0, _) => $"{m}m",
            (_, 0) => $"{h}h",
            _ => $"{h}h{m}m",
        };
    }

    private static double ParseNumber(string s) => double.Parse(s.Replace(',', '.'), CultureInfo.InvariantCulture);

    private static TimeSpan FromMinutes(double minutes) => TimeSpan.FromMinutes(Math.Round(minutes));

    [GeneratedRegex(@"^(?:(\d+(?:[.,]\d+)?)h)?(?:(\d+)m(?:in)?)?$")]
    private static partial Regex HoursMinutes();

    [GeneratedRegex(@"^(\d+):(\d{1,2})$")]
    private static partial Regex Clock();

    [GeneratedRegex(@"^\d+(?:[.,]\d+)?$")]
    private static partial Regex Number();
}
