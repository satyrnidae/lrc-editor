// Estimates the tempo and the beat phase of a song from a spectral-flux onset envelope. A song with tempo changes gets
// one section per tempo from TempoSectionFinder.
using NAudio.Dsp;
using NAudio.Wave;

namespace LrcEditor.Core;

public static class BeatDetector
{
    private const int FFT_ORDER = 10;
    private const int FRAME_SIZE = 1 << FFT_ORDER;
    internal const double MIN_BPM = 60;
    internal const double MAX_BPM = 200;
    // Tempos from 100 to 180 BPM get full weight. Outside, the weight falls as a Gaussian of the distance in octaves
    // from the range.
    private const double PREFERRED_LOW_BPM = 100;
    private const double PREFERRED_HIGH_BPM = 180;
    private const double PRIOR_SIGMA_OCTAVES = 0.5;

    // A tempo below the preferred range doubles if the onsets at half the beat length correlate at least this much,
    // relative to the onsets one beat apart. Hits between the beats then make the faster pulse the beat.
    private const double HALF_BEAT_RATIO = 0.5;

    // A tempo halves if the onsets one beat apart correlate less than this, relative to the onsets two beats apart.
    // Real songs stayed above 0.5, and a drum loop with a loud backbeat above 0.33.
    private const double FAINT_BEAT_RATIO = 0.32;
    private const double MIN_SECONDS = 5;
    private const double SILENCE_FLUX = 1e-4;
    private const double MIN_RMS = 1e-3;
    private const int PHASE_STEPS = 100;
    private static readonly (int Beats, double Weight)[] BEAT_WEIGHTS = [(1, 2), (2, 1), (4, 2)];
    private const double LAG_STEP = 0.25;
    private const double FINE_BPM_GAIN = 1.1;

    /// <summary>
    /// Sources above this rate are averaged down by an integer factor, so the hop stays below a frame.
    /// </summary>
    private const int MAX_ANALYSIS_RATE = 48000;

    /// <summary>
    /// Returns one section, or more if the tempo changes. Beat 1 of a section is its first beat.
    /// Returns null for less than 5 s of audio, for audio below -60 dBFS RMS, or for a near-silent onset envelope.
    /// Samples that are not finite count as 0.
    /// </summary>
    public static TempoMap? Detect(ISampleProvider source, long totalFrames, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var rate = source.WaveFormat.SampleRate;
        if (totalFrames < MIN_SECONDS * rate) return null;

        var decimation = Math.Max(1, rate / MAX_ANALYSIS_RATE);
        var analysisRate = (double)rate / decimation;
        var hop = Math.Max(1, (int)Math.Round(analysisRate / 100.0));
        var (flux, frames, rms) = OnsetFlux(source, totalFrames, hop, decimation, ct);
        if (frames < MIN_SECONDS * rate || rms < MIN_RMS) return null;
        if (flux.Length == 0) return null;
        var meanFlux = flux.Average();
        if (!double.IsFinite(meanFlux) || meanFlux < SILENCE_FLUX) return null;
        var env = Detrend(flux, 50);

        var framesPerSecond = analysisRate / hop;
        var coarseBpm = CoarseTempo(env, framesPerSecond, ct);
        if (coarseBpm is not { } coarse || !double.IsFinite(coarse)) return null;

        // Frame t covers samples [t * hop, t * hop + FrameSize). An onset shows up about half a frame before
        // the frame center, so frame time plus half a frame approximates the onset time.
        var frameToMsOffset = FRAME_SIZE / 2.0 / analysisRate * 1000;
        if (TempoSectionFinder.Find(env, framesPerSecond, ct) is { } found)
            return new TempoMap(found.Select(s => ToSection(s.Bpm, s.Beat / framesPerSecond * 1000 + frameToMsOffset)));

        var (bpm, offsetFrames, score) = RefineTempoAndPhase(env, framesPerSecond, coarse, 0.02, 0.1, ct);
        // Most songs have a round BPM. A finer BPM counts only if it fits clearly better, as in a pitched DJ track.
        var fine = RefineTempoAndPhase(env, framesPerSecond, bpm, 0.1 / bpm, 0.01, ct);
        if (fine.Score > score * FINE_BPM_GAIN) (bpm, offsetFrames) = (fine.Bpm, fine.OffsetFrames);
        var beatMs = 60000 / bpm;
        var offsetMs = offsetFrames / framesPerSecond * 1000 + frameToMsOffset;
        offsetMs = (offsetMs % beatMs + beatMs) % beatMs;
        return new TempoMap(bpm, offsetMs);
    }

    /// <summary>A section that starts on its first beat. The map moves the start of the first section to 0.</summary>
    private static TempoSection ToSection(double bpm, double beatMs) => new(BeatGrid.Round(beatMs), bpm, beatMs);

    /// <summary>
    /// Reads the source once and computes the spectral flux of the mono mix frame by frame. Only one frame of
    /// samples is held in memory. Each <paramref name="decimation"/> mono samples are averaged into one analysis
    /// sample. Returns the flux, the number of source frames read and the RMS level.
    /// </summary>
    private static (double[] Flux, long Frames, double Rms) OnsetFlux(ISampleProvider source, long totalFrames,
        int hop, int decimation, CancellationToken ct)
    {
        var channels = source.WaveFormat.Channels;
        var window = new double[FRAME_SIZE];
        for (var i = 0; i < FRAME_SIZE; i++) window[i] = 0.5 - 0.5 * Math.Cos(2 * Math.PI * i / (FRAME_SIZE - 1));
        var bins = FRAME_SIZE / 2;
        var prev = new double[bins];
        var cur = new double[bins];
        var fft = new Complex[FRAME_SIZE];
        var frame = new float[FRAME_SIZE];
        var filled = 0;
        var flux = new List<double>((int)Math.Min(int.MaxValue, totalFrames / decimation / hop + 1));
        float decimationSum = 0;
        var decimationCount = 0;
        var buffer = new float[4096 * channels];
        long frames = 0;
        double sumSquares = 0;
        var sampleInFrame = 0;
        float acc = 0;
        int read;
        while (frames < totalFrames && (read = source.Read(buffer)) > 0)
        {
            ct.ThrowIfCancellationRequested();
            for (var i = 0; i < read && frames < totalFrames; i++)
            {
                var v = buffer[i];
                acc += float.IsFinite(v) ? v : 0;
                if (++sampleInFrame < channels) continue;
                var mono = acc / channels;
                acc = 0;
                sampleInFrame = 0;
                frames++;
                sumSquares += mono * mono;
                decimationSum += mono;
                if (++decimationCount < decimation) continue;
                frame[filled++] = decimationSum / decimation;
                decimationSum = 0;
                decimationCount = 0;
                if (filled < FRAME_SIZE) continue;

                for (var k = 0; k < FRAME_SIZE; k++)
                {
                    fft[k].X = (float)(frame[k] * window[k]);
                    fft[k].Y = 0;
                }
                FastFourierTransform.FFT(true, FFT_ORDER, fft);
                double sum = 0;
                for (var k = 0; k < bins; k++)
                {
                    var mag = Math.Sqrt(fft[k].X * fft[k].X + fft[k].Y * fft[k].Y);
                    cur[k] = Math.Log(1 + 1000 * mag);
                    if (flux.Count > 0) sum += Math.Max(0, cur[k] - prev[k]);
                }
                flux.Add(sum);
                (prev, cur) = (cur, prev);

                // Keep the last FrameSize - hop samples for the next frame.
                Array.Copy(frame, hop, frame, 0, FRAME_SIZE - hop);
                filled = FRAME_SIZE - hop;
            }
        }
        var rms = frames == 0 ? 0 : Math.Sqrt(sumSquares / frames);
        return ([.. flux], frames, rms);
    }

    /// <summary>Subtracts a centered moving average and clamps negatives to 0.</summary>
    private static double[] Detrend(double[] flux, int window)
    {
        var prefix = new double[flux.Length + 1];
        for (var i = 0; i < flux.Length; i++) prefix[i + 1] = prefix[i] + flux[i];
        var env = new double[flux.Length];
        for (var i = 0; i < flux.Length; i++)
        {
            var lo = Math.Max(0, i - window / 2);
            var hi = Math.Min(flux.Length, i + window / 2 + 1);
            env[i] = Math.Max(0, flux[i] - (prefix[hi] - prefix[lo]) / (hi - lo));
        }
        return env;
    }

    /// <summary>
    /// Autocorrelation at 1, 2 and 4 beats for the tempos from 60 to 200 BPM, weighted to favor 100-180 BPM. The longer
    /// lags reject a tempo of two thirds, which fits a backbeat only at 1 beat. A tempo below 100 BPM doubles if the
    /// onsets also fall on the half beats, as long as the double stays at or below 180 BPM.
    /// </summary>
    internal static double? CoarseTempo(double[] env, double framesPerSecond, CancellationToken ct)
    {
        var minLag = (int)Math.Floor(framesPerSecond * 60 / MAX_BPM);
        var maxLag = (int)Math.Ceiling(framesPerSecond * 60 / MIN_BPM);
        if (maxLag + 2 >= env.Length) return null;
        var raw = new double[Math.Min(maxLag * 4 + 4, env.Length * 3 / 4)];
        for (var lag = Math.Max(1, minLag / 2 - 1); lag < raw.Length; lag++)
        {
            ct.ThrowIfCancellationRequested();
            double sum = 0;
            for (var t = 0; t + lag < env.Length; t++) sum += env[t] * env[t + lag];
            raw[lag] = sum / (env.Length - lag);
        }
        // Without the mean, only the rhythm counts and not the level that all lags share.
        var mean = env.Average();
        double[] centered = [.. raw.Select(v => Math.Max(0, v - mean * mean))];
        double bestLag = 0, bestScore = 0;
        for (double lag = minLag; lag <= maxLag; lag += LAG_STEP)
        {
            var score = BeatScore(centered, lag) * TempoWeight(framesPerSecond * 60 / lag);
            if (score <= bestScore) continue;
            bestScore = score;
            bestLag = lag;
        }
        if (bestScore <= 0) return null;
        var coarse = framesPerSecond * 60 / bestLag;
        // A slow pulse without hits between its beats also scores at 2 and 4 beats of the double tempo. Weak onsets one
        // beat apart show that the slow pulse is the beat.
        if (coarse / 2 >= MIN_BPM && Peak(raw, bestLag) < FAINT_BEAT_RATIO * Peak(raw, bestLag * 2)) return coarse / 2;
        if (coarse >= PREFERRED_LOW_BPM || coarse * 2 > PREFERRED_HIGH_BPM) return coarse;

        return Peak(raw, bestLag / 2) >= HALF_BEAT_RATIO * Peak(raw, bestLag) ? coarse * 2 : coarse;
    }

    /// <summary>The best of the three values nearest to a lag. A beat can fall between two integer lags.</summary>
    private static double Peak(double[] correlation, double lag)
    {
        var i = Math.Clamp((int)Math.Round(lag), 1, correlation.Length - 2);
        return Math.Max(correlation[i - 1], Math.Max(correlation[i], correlation[i + 1]));
    }

    /// <summary>
    /// The weighted mean correlation at 1, 2 and 4 beats of the given length. Lags past the end do not count. The
    /// weights gave the known tempo, or its half or double, on 23 songs with a BPM in a project.
    /// </summary>
    internal static double BeatScore(double[] correlation, double lag)
    {
        double sum = 0, total = 0;
        foreach (var (beats, weight) in BEAT_WEIGHTS)
        {
            var at = lag * beats;
            var i = (int)at;
            if (i + 1 >= correlation.Length) break;
            sum += weight * (correlation[i] * (1 - (at - i)) + correlation[i + 1] * (at - i));
            total += weight;
        }
        return total == 0 ? 0 : sum / total;
    }

    /// <summary>1 from 100 to 180 BPM, else a Gaussian of the distance in octaves from the nearer end.</summary>
    internal static double TempoWeight(double bpm)
    {
        var octaves = bpm < PREFERRED_LOW_BPM ? Math.Log2(PREFERRED_LOW_BPM / bpm)
            : bpm > PREFERRED_HIGH_BPM ? Math.Log2(bpm / PREFERRED_HIGH_BPM)
            : 0;
        var z = octaves / PRIOR_SIGMA_OCTAVES;
        return Math.Exp(-0.5 * z * z);
    }

    /// <summary>
    /// Searches BPM within a relative range of the coarse value on exact multiples of the BPM step, 0.1 or 0.01, and
    /// the phase in 100 steps per beat. The score is the mean envelope value, linearly interpolated, at the beat
    /// positions. The phase is fitted to the BPM that is returned, so no later rounding moves the grid.
    /// </summary>
    internal static (double Bpm, double OffsetFrames, double Score) RefineTempoAndPhase(double[] env,
        double framesPerSecond, double coarseBpm, double range, double bpmStep, CancellationToken ct)
    {
        var bestScore = double.NegativeInfinity;
        var bestBpm = coarseBpm;
        double bestOffset = 0;
        var perBpm = (int)Math.Round(1 / bpmStep);
        var low = (int)Math.Ceiling(Math.Max(MIN_BPM, coarseBpm * (1 - range)) * perBpm);
        var high = (int)Math.Floor(Math.Min(MAX_BPM, coarseBpm * (1 + range)) * perBpm);
        for (var steps = low; steps <= high; steps++)
        {
            var bpm = steps / (double)perBpm;
            ct.ThrowIfCancellationRequested();
            var beatFrames = framesPerSecond * 60 / bpm;
            for (var p = 0; p < PHASE_STEPS; p++)
            {
                var offset = beatFrames * p / PHASE_STEPS;
                double sum = 0;
                var n = 0;
                for (var pos = offset; pos < env.Length - 1; pos += beatFrames, n++)
                {
                    var i = (int)pos;
                    var f = pos - i;
                    sum += env[i] * (1 - f) + env[i + 1] * f;
                }
                if (n == 0) continue;
                var score = sum / n;
                if (score > bestScore)
                {
                    bestScore = score;
                    bestBpm = bpm;
                    bestOffset = offset;
                }
            }
        }
        return (bestBpm, bestOffset, bestScore);
    }
}
