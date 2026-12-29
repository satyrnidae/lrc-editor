// Adds metronome clicks to an audio buffer, on the beats of a beat grid. A bar start gets a higher, louder click.
namespace LrcEditor.Core;

public static class MetronomeClicks
{
    private const double CLICK_MS = 30;
    private const double DECAY_MS = 8;
    private const double BAR_HZ = 1500;
    private const double BEAT_HZ = 1000;
    private const float BAR_LEVEL = 0.6f;
    private const float BEAT_LEVEL = 0.35f;

    /// <summary>The metronome volume in percent at which the clicks have their normal level.</summary>
    public const int NORMAL_VOLUME = 50;

    /// <summary>The factor for the click level. 0 % is silent, 50 % is 1, and 100 % is 2.</summary>
    public static float Gain(int percent) => Math.Clamp(percent, 0, 100) / (float)NORMAL_VOLUME;

    /// <summary>
    /// Adds clicks to interleaved samples that start at startMs in the song. Each click sample depends only on its
    /// frame number from the beat, so that a run of buffers sounds the same as one large buffer. Results are clamped
    /// to [-1, 1]. Speed is song seconds per buffer second, for a buffer after the tempo stage. A beat goes to the
    /// output frame of its song time, and the click keeps its sound and length at every speed.
    /// Gain multiplies the click level and does not change the samples of the song.
    /// </summary>
    public static void Mix(Span<float> buffer, int channels, int rate, double startMs, IBeatGrid grid,
        double speed = 1, float gain = 1)
    {
        var frames = buffer.Length / channels;
        // Frames count output time: one output frame holds speed / rate song seconds.
        var framesPerSongMs = rate / 1000.0 / speed;
        var startFrame = (long)Math.Round(startMs * framesPerSongMs);
        var clickFrames = (int)(CLICK_MS * rate / 1000);
        var endMs = startMs + frames / framesPerSongMs;
        foreach (var (beatMs, isBar) in grid.BeatsBetween(startMs - CLICK_MS * speed, endMs))
        {
            var beatFrame = (long)Math.Round(beatMs * framesPerSongMs);
            var hz = isBar ? BAR_HZ : BEAT_HZ;
            var level = gain * (isBar ? BAR_LEVEL : BEAT_LEVEL);
            var from = Math.Max(0, beatFrame - startFrame);
            var to = Math.Min(frames, beatFrame - startFrame + clickFrames);
            for (var i = from; i < to; i++)
            {
                var k = startFrame + i - beatFrame;
                var value = (float)(level * Math.Sin(2 * Math.PI * hz * k / rate)
                    * Math.Exp(-k * 1000.0 / rate / DECAY_MS));
                for (var c = 0; c < channels; c++)
                {
                    ref var sample = ref buffer[(int)i * channels + c];
                    sample = Math.Clamp(sample + value, -1f, 1f);
                }
            }
        }
    }
}
