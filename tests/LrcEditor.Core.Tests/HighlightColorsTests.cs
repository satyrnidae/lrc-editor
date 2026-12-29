// Tests for HighlightColors: blends of the system highlight color for the editor highlights.
using System.Drawing;

namespace LrcEditor.Core.Tests;

public sealed class HighlightColorsTests
{
    private static readonly Color BLUE = Color.FromArgb(0, 120, 215);

    [Fact]
    public void Mix_Ends_GiveInputs()
    {
        Assert.Equal(Color.White.ToArgb(), HighlightColors.Mix(Color.White, BLUE, 0).ToArgb());
        Assert.Equal(BLUE.ToArgb(), HighlightColors.Mix(Color.White, BLUE, 1).ToArgb());
    }

    [Fact]
    public void Mix_Half_AveragesChannels() =>
        Assert.Equal(Color.FromArgb(128, 188, 235).ToArgb(), HighlightColors.Mix(Color.White, BLUE, 0.5).ToArgb());

    [Fact]
    public void CurrentLine_IsLightTintOfHighlightOnWindow()
    {
        var tint = HighlightColors.CurrentLine(Color.White, BLUE);
        Assert.True(tint.GetBrightness() > BLUE.GetBrightness());
        Assert.True(tint.B > tint.R, "The tint keeps the hue of the highlight color.");
    }

    [Theory]
    [InlineData("#000080", "White")]
    [InlineData("#0078D7", "White")]
    [InlineData("#FFFF00", "Black")]
    [InlineData("#FF8C00", "Black")]
    [InlineData("#FFFFFF", "Black")]
    [InlineData("#000000", "White")]
    public void TextOn_IsReadable(string background, string text) =>
        Assert.Equal(text, HighlightColors.TextOn(ColorTranslator.FromHtml(background)).Name);

    [Fact]
    public void Locked_IsDarkerThanHighlight() =>
        Assert.Equal(Color.FromArgb(0, 60, 108).ToArgb(),
            HighlightColors.Locked(Color.FromArgb(0, 120, 215)).ToArgb());

    [Fact]
    public void Played_IsBrighterThanHighlight() =>
        Assert.True(HighlightColors.Played(BLUE).GetBrightness() > BLUE.GetBrightness());
}
