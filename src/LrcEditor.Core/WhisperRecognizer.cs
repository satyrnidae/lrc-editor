// Runs Whisper on extracted vocals with the lyrics as the prompt, and returns the heard words with DTW times.
using System.Runtime.CompilerServices;
using Whisper.net;

namespace LrcEditor.Core;

/// <summary>Gives heard words with start times. Implementations never supply lyric text.</summary>
public interface IWordRecognizer
{
    /// <summary>
    /// Hears words in 16 kHz mono samples. The language is a Whisper code or "auto". If overlap is true, the audio
    /// windows overlap by half, which costs twice the time.
    /// </summary>
    Task<IReadOnlyList<TimedWord>> RecognizeAsync(float[] samples16K, string prompt, string language, bool overlap,
        IProgress<double>? progress, CancellationToken ct);
}

/// <summary>
/// Reads a Whisper model. <paramref name="heads"/> must match the model size, for the word times (DTW).
/// </summary>
public sealed class WhisperRecognizer(string modelPath,
    WhisperAlignmentHeadsPreset heads = WhisperAlignmentHeadsPreset.Small) : IWordRecognizer
{
    // Segments that Whisper rates as more likely silence than speech are skipped (whisper.cpp default 0.6). It is set
    // here so that the value against invented text over instrumental parts is explicit and easy to tune.
    private const float NO_SPEECH_THRESHOLD = 0.6f;

    // Whisper reads short windows. On a whole song it often stops after the first lines of a long instrumental part,
    // and a window that it cannot read only loses that window. The window length was tuned on a hard song.
    private const int WINDOW_SAMPLES = 10 * VocalExtractor.OUTPUT_RATE;
    private const int OVERLAP_HOP_SAMPLES = WINDOW_SAMPLES / 2;

    public async Task<IReadOnlyList<TimedWord>> RecognizeAsync(float[] samples16K, string prompt, string language,
        bool overlap, IProgress<double>? progress, CancellationToken ct)
    {
        var windows = RecognitionWindows.Plan(samples16K.Length, WINDOW_SAMPLES,
            overlap ? OVERLAP_HOP_SAMPLES : WINDOW_SAMPLES);
        using var factory = WhisperFactory.FromPath(modelPath, new WhisperFactoryOptions
        {
            UseDtwTimeStamps = true,
            HeadsPreset = heads,
        });
        // The progress handler reads the count of finished windows, which the loop below raises.
        var done = new StrongBox<int>(0);
        await using var processor = factory.CreateBuilder()
            .WithLanguage(language)
            .WithTokenTimestamps()
            .WithPrompt(prompt)
            .WithCarryInitialPrompt()
            .WithNoContext()
            .WithTemperature(0f)
            .WithNoSpeechThreshold(NO_SPEECH_THRESHOLD)
            .WithProgressHandler(p => progress?.Report((done.Value + p / 100.0) / windows.Count))
            .Build();
        // Whisper reads the language of each window again if it is "auto", and short windows get wrong guesses. The
        // loudest window is the most likely to hold singing, so one guess there sets the language for all windows.
        if (language == "auto" && RecognitionWindows.Loudest(samples16K, windows) is { } loudest)
        {
            var guess = processor.DetectLanguage([.. samples16K.AsSpan(loudest.From, loudest.Length)]);
            if (!string.IsNullOrEmpty(guess)) processor.ChangeLanguage(guess);
        }
        var tokens = new List<HeardToken>();
        foreach (var window in windows)
        {
            var windowTokens = new List<HeardToken>();
            await foreach (var segment in processor.ProcessAsync([.. samples16K.AsSpan(window.From, window.Length)], ct))
            {
                var first = true;
                foreach (var token in segment.Tokens)
                {
                    windowTokens.Add(new HeardToken(token.Text ?? "",
                        token.DtwTimestamp >= 0 ? token.DtwTimestamp : token.Start, token.Probability, first));
                    first = false;
                }
            }
            tokens.AddRange(RecognitionWindows.Place(window, windowTokens));
            done.Value++;
            progress?.Report((double)done.Value / windows.Count);
        }
        return WhisperWords.Join(tokens);
    }
}
