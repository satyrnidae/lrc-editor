// Tests for TimeFormat: mm:ss.xx formatting and lenient parsing.

namespace LrcEditor.Core.Tests;

public class TimeFormatTests
{
    [Theory]
    [InlineData(12400, "00:12.40")]
    [InlineData(12405, "00:12.41")]
    [InlineData(0, "00:00.00")]
    [InlineData(6_000_000, "100:00.00")]
    public void Format_ProducesCentiseconds(long ms, string expected) => Assert.Equal(expected, TimeFormat.Format(ms));

    [Theory]
    [InlineData(80689, "01:20.689")]
    [InlineData(80690, "01:20.690")]
    [InlineData(0, "00:00.000")]
    [InlineData(-5, "00:00.000")]
    [InlineData(6_000_001, "100:00.001")]
    public void FormatExact_KeepsMillisecondsAndParsesBack(long ms, string expected)
    {
        Assert.Equal(expected, TimeFormat.FormatExact(ms));
        Assert.True(TimeFormat.TryParse(expected, out var parsed));
        Assert.Equal(Math.Max(0, ms), parsed);
    }

    [Theory]
    [InlineData("00:12.40", 12400)]
    [InlineData("1:02", 62000)]
    [InlineData("00:12.4", 12400)]
    [InlineData("00:12.345", 12345)]
    public void TryParse_Accepts(string text, long expected)
    {
        Assert.True(TimeFormat.TryParse(text, out var ms));
        Assert.Equal(expected, ms);
    }

    [Theory]
    [InlineData("abc")]
    [InlineData("")]
    [InlineData("00:75.00")]
    [InlineData("-1:00")]
    [InlineData("00:12.4567")]
    public void TryParse_Rejects(string text) => Assert.False(TimeFormat.TryParse(text, out _));
}
