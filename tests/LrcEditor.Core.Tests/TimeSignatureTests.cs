// Tests for TimeSignature: parsing of "beats/unit" text and the allowed ranges.
namespace LrcEditor.Core.Tests;

public sealed class TimeSignatureTests
{
    [Theory]
    [InlineData("4/4", 4, 4)]
    [InlineData("6/8", 6, 8)]
    [InlineData(" 3 / 4 ", 3, 4)]
    [InlineData("12/16", 12, 16)]
    public void TryParse_Valid(string text, int beats, int unit)
    {
        Assert.True(TimeSignature.TryParse(text, out var sig));
        Assert.Equal(new TimeSignature(beats, unit), sig);
    }

    [Theory]
    [InlineData("0/4")]
    [InlineData("33/4")]
    [InlineData("4/3")]
    [InlineData("4")]
    [InlineData("a/b")]
    [InlineData("")]
    public void TryParse_Invalid(string text) => Assert.False(TimeSignature.TryParse(text, out _));

    [Fact]
    public void Default_IsFourFour() => Assert.Equal("4/4", TimeSignature.DEFAULT.ToString());

    [Fact]
    public void Ctor_RejectsBadUnit() => Assert.Throws<ArgumentOutOfRangeException>(() => new TimeSignature(4, 5));
}
