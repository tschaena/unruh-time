using UnruhTime.Core;

namespace UnruhTime.Tests;

public class DurationTests
{
    [Theory]
    [InlineData("6h", 360)]
    [InlineData("2h30m", 150)]
    [InlineData("2h 30m", 150)]
    [InlineData("90m", 90)]
    [InlineData("45min", 45)]
    [InlineData("1.5h", 90)]
    [InlineData("1,5h", 90)]
    [InlineData("1:30", 90)]
    [InlineData("0:05", 5)]
    [InlineData("2.5", 150)]
    [InlineData("2,5", 150)]
    [InlineData("4", 240)]
    [InlineData("0", 0)]
    public void Parses(string text, int minutes)
        => Assert.Equal(TimeSpan.FromMinutes(minutes), Duration.Parse(text));

    [Theory]
    [InlineData("")]
    [InlineData("abc")]
    [InlineData("1:75")]
    [InlineData("-2h")]
    [InlineData("h")]
    public void RejectsInvalid(string text)
    {
        Assert.False(Duration.TryParse(text, out _));
        Assert.Throws<UnruhException>(() => Duration.Parse(text));
    }

    [Fact]
    public void Formats()
    {
        Assert.Equal("2:05", Duration.FormatHm(TimeSpan.FromMinutes(125)));
        Assert.Equal("-0:30", Duration.FormatHm(TimeSpan.FromMinutes(-30)));
        Assert.Equal("2:05:09", Duration.FormatHms(new TimeSpan(2, 5, 9)));
        Assert.Equal("0:00:42", Duration.FormatHms(TimeSpan.FromSeconds(42)));
        Assert.Equal("-0:30:00", Duration.FormatHms(TimeSpan.FromMinutes(-30)));
        Assert.Equal("26:00:00", Duration.FormatHms(TimeSpan.FromHours(26)));
        Assert.Equal("2.08", Duration.FormatHours(TimeSpan.FromMinutes(125)));
        Assert.Equal("2h5m", Duration.FormatShort(TimeSpan.FromMinutes(125)));
        Assert.Equal("3h", Duration.FormatShort(TimeSpan.FromHours(3)));
        Assert.Equal("45m", Duration.FormatShort(TimeSpan.FromMinutes(45)));
    }

    [Theory]
    [InlineData(0, "0:00")]
    [InlineData(20, "<0:01")]
    [InlineData(-20, "-<0:01")]
    [InlineData(30, "0:01")]
    [InlineData(3 * 3600 + 29 * 60 + 40, "3:30")]
    [InlineData(-90 * 60, "-1:30")]
    public void FormatsForDisplayWithoutSeconds(int seconds, string expected)
        => Assert.Equal(expected, Duration.FormatHmDisplay(TimeSpan.FromSeconds(seconds)));
}
