// Guesses the language of lyric text, so that Whisper does not guess it from the audio. Audio detection reads only the
// start of the song, and a song with a long instrumental start can get a wrong language there.
namespace LrcEditor.Core;

public static class LyricLanguage
{
    private const string AUTO = "auto";

    /// <summary>Common short words per language, after <see cref="WordAligner.Words"/> folding.</summary>
    private static readonly (string Code, HashSet<string> Words)[] COMMON_WORDS =
    [
        ("en", ["the", "and", "you", "i", "to", "my", "me", "it", "in", "of", "is", "that", "we", "your", "for", "on",
            "with", "this", "be", "are", "was", "what", "all", "not", "but", "like", "over", "can", "cant", "dont",
            "im", "its", "so", "love"]),
        ("es", ["el", "los", "las", "y", "yo", "mi", "pero", "como", "para", "por", "con", "una", "del", "lo", "que",
            "mas", "sin", "quiero", "tengo", "eres", "soy", "esta", "se"]),
        ("fr", ["je", "le", "les", "et", "est", "des", "pas", "qui", "dans", "pour", "mon", "ma", "moi", "toi", "avec",
            "sur", "cest", "nous", "vous", "rien", "ne", "une", "quon", "mais"]),
        ("de", ["der", "die", "das", "und", "ich", "du", "nicht", "ist", "ein", "eine", "mit", "mich", "dich", "mein",
            "wir", "auf", "zu", "den", "dem", "im", "was", "bin", "nacht", "so"]),
        ("it", ["il", "che", "di", "non", "sono", "ma", "io", "nel", "come", "piu", "della", "questo", "cosa",
            "perche", "anche", "gli", "ti", "mi"]),
        ("pt", ["nao", "voce", "eu", "um", "uma", "meu", "minha", "com", "do", "da", "em", "mas", "para", "coracao",
            "sem", "tudo"]),
    ];

    /// <summary>
    /// Returns a Whisper language code, or <see cref="AUTO"/> if the text gives no clear answer. Kana gives "ja",
    /// Hangul gives "ko", and other CJK ideographs give "zh". Otherwise the language with the most common words wins.
    /// It needs at least 2 common words and 10 % of all words, and a tie gives <see cref="AUTO"/>.
    /// </summary>
    public static string Guess(IReadOnlyList<string> lines)
    {
        var text = string.Concat(lines);
        if (text.Any(c => c is >= '\u3040' and <= '\u30FF')) return "ja";
        if (text.Any(c => c is >= '\uAC00' and <= '\uD7AF' or >= '\u1100' and <= '\u11FF')) return "ko";
        if (text.Any(WordAligner.IsCjk)) return "zh";

        var words = lines.SelectMany(WordAligner.Words).ToList();
        var counts = COMMON_WORDS.Select(l => (l.Code, Hits: words.Count(l.Words.Contains)))
            .OrderByDescending(c => c.Hits).ToList();
        var best = counts[0];
        if (best.Hits < Math.Max(2, words.Count * 0.1) || best.Hits == counts[1].Hits) return AUTO;
        return best.Code;
    }
}
