// Tests for LyricLanguage: the Whisper language code guessed from the lyric text.
namespace LrcEditor.Core.Tests;

public sealed class LyricLanguageTests
{
    [Fact]
    public void Guess_EnglishLyrics_ReturnsEn() =>
        Assert.Equal("en", LyricLanguage.Guess(["running down, running down", "like a river over me", "in starlight",
            "it surrounds, it surrounds", "even what we can't see"]));

    [Fact]
    public void Guess_SpanishLyrics_ReturnsEs() =>
        Assert.Equal("es", LyricLanguage.Guess(["yo no sé lo que tengo", "pero quiero estar contigo",
            "la noche es para los dos"]));

    [Fact]
    public void Guess_GermanLyrics_ReturnsDe() =>
        Assert.Equal("de", LyricLanguage.Guess(["ich weiß nicht, was soll es bedeuten", "dass ich so traurig bin",
            "und die Nacht ist kalt"]));

    [Fact]
    public void Guess_FrenchLyrics_ReturnsFr() =>
        Assert.Equal("fr", LyricLanguage.Guess(["je ne regrette rien", "ni le bien qu'on m'a fait",
            "c'est payé, balayé, oublié"]));

    [Fact]
    public void Guess_Kana_ReturnsJa() => Assert.Equal("ja", LyricLanguage.Guess(["君の名前を呼んでいる", "夜空に"]));

    [Fact]
    public void Guess_Hangul_ReturnsKo() => Assert.Equal("ko", LyricLanguage.Guess(["사랑해 너를", "baby"]));

    [Fact]
    public void Guess_HanOnly_ReturnsZh() => Assert.Equal("zh", LyricLanguage.Guess(["我爱你", "月亮代表我的心"]));

    [Fact]
    public void Guess_NoKnownWords_ReturnsAuto() =>
        Assert.Equal("auto", LyricLanguage.Guess(["lorem ipsum dolor", "sit amet consectetur"]));

    [Fact]
    public void Guess_NoLines_ReturnsAuto() => Assert.Equal("auto", LyricLanguage.Guess([]));
}
