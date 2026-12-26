// Runs Whisper on extracted vocals with the lyrics as the prompt, and returns the heard words with DTW times.
using Whisper.net;

namespace LrcEditor.Core;

/// <summary>Gives heard words with start times. Implementations never supply lyric text.</summary>
public interface IWordRecognizer
{
    Task<IReadOnlyList<TimedWord>> RecognizeAsync(float[] samples16k, string prompt, IProgress<double>? progress,
        CancellationToken ct);
}

public sealed class WhisperRecognizer(string modelPath) : IWordRecognizer
{
    // Segments that Whisper rates as more likely silence than speech are skipped (whisper.cpp default 0.6). It is set
    // here so that the value against invented text over instrumental parts is explicit and easy to tune.
    private const float NoSpeechThreshold = 0.6f;

    public async Task<IReadOnlyList<TimedWord>> RecognizeAsync(float[] samples16k, string prompt,
        IProgress<double>? progress, CancellationToken ct)
    {
        using var factory = WhisperFactory.FromPath(modelPath, new WhisperFactoryOptions
        {
            UseDtwTimeStamps = true,
            HeadsPreset = WhisperAlignmentHeadsPreset.Small,
        });
        await using var processor = factory.CreateBuilder()
            .WithLanguage("auto")
            .WithTokenTimestamps()
            .WithPrompt(prompt)
            .WithCarryInitialPrompt(true)
            .WithNoContext()
            .WithTemperature(0f)
            .WithNoSpeechThreshold(NoSpeechThreshold)
            .WithProgressHandler(p => progress?.Report(p / 100.0))
            .Build();
        var tokens = new List<(string, long)>();
        await foreach (var segment in processor.ProcessAsync(samples16k, ct))
        {
            foreach (var token in segment.Tokens)
                tokens.Add((token.Text ?? "", token.DtwTimestamp >= 0 ? token.DtwTimestamp : token.Start));
        }
        return WhisperWords.Join(tokens);
    }
}
