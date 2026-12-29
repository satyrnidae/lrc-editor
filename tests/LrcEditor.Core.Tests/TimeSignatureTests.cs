// Tests for TimeSignature: the allowed ranges of beats and note value, and the text form.
namespace LrcEditor.Core.Tests;

public sealed class TimeSignatureTests
{
    [Theory]
    [InlineData(1, 1, true)]
    [InlineData(100, 24, true)]
    [InlineData(7, 3, true)]
    [InlineData(6, 8, true)]
    [InlineData(0, 4, false)]
    [InlineData(101, 4, false)]
    [InlineData(4, 0, false)]
    [InlineData(4, 25, false)]
    [InlineData(4, 32, false)]
    public void IsValid_ChecksBothRanges(int beats, int unit, bool valid) =>
        Assert.Equal(valid, TimeSignature.IsValid(beats, unit));

    [Fact]
    public void Default_IsFourFour() => Assert.Equal("4/4", TimeSignature.DEFAULT.ToString());

    [Fact]
    public void Ctor_RejectsUnitOverMax() => Assert.Throws<ArgumentOutOfRangeException>(() => new TimeSignature(4, 25));

    [Fact]
    public void Ctor_RejectsBeatsOverMax() => Assert.Throws<ArgumentOutOfRangeException>(() => new TimeSignature(101, 4));
}
