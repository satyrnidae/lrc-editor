// One timed lyric line. Words holds the optional times of its words and its optional end time.
namespace LrcEditor.Core;

public sealed record LyricLine(long TimeMs, string Text, WordTimes? Words = null);
