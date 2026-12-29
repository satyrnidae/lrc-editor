// Splits a song into sections with a fixed tempo. It follows the beats with a local tempo, cuts the beats into straight
// runs, and joins neighbor runs again if one tempo fits both nearly as well.
namespace LrcEditor.Core;

internal static class TempoSectionFinder
{
    // The local tempo comes from windows of this length, one per second.
    private const double WINDOW_SECONDS = 8;
    private const int TEMPO_STEPS = 121;

    // The cost of a jump to any tempo, and of a move by one tempo step, between two windows.
    private const double JUMP_COST = 0.6;
    private const double SLIDE_COST = 0.05;
    private const int MAX_SLIDE = 2;

    // Ellis (2007): the cost of a beat interval that differs from the local tempo, per squared log ratio.
    private const double INTERVAL_COST = 200;
    private const double MIN_INTERVAL_RATIO = 0.6;
    private const double MAX_INTERVAL_RATIO = 1.6;

    // The cost of one more run, as a sum of squared beat errors in ms.
    private const double RUN_COST = 20000;
    private const int MIN_RUN_BEATS = 4;
    private const int MAX_RUN_BEATS = 1500;

    private const double MIN_SECTION_SECONDS = 5;

    /// <summary>
    /// Two sections stay apart only if their beats hit onsets this many times stronger than the beats of one tempo
    /// over both. Steady songs reached 1.09 and real tempo changes started at 1.7 in the tests.
    /// </summary>
    private const double MIN_GAIN = 1.3;

    // Two sections with the same tempo, half a beat apart, are one tempo with a part that stresses the off-beats.
    private const double SAME_BPM = 0.2;
    private const double HALF_BEAT_TOLERANCE = 0.03;

    /// <summary>A fitted section in frames. Phase is a beat. Strength is the mean onset on the beats.</summary>
    private sealed record Fit(double Start, double End, double Bpm, double Phase, double Strength)
    {
        public double Length => End - Start;
    }

    /// <summary>
    /// Returns the sections as start frame, BPM and the frame of the first beat, or null if one tempo is enough.
    /// </summary>
    public static IReadOnlyList<(double Start, double Bpm, double Beat)>? Find(double[] onsets, double framesPerSecond,
        CancellationToken ct)
    {
        var env = Normalize(onsets, framesPerSecond);
        var tempos = LocalTempos(env, framesPerSecond, ct);
        var beats = TrackBeats(env, tempos, framesPerSecond, ct);
        var runs = Runs(beats, 1000 / framesPerSecond, ct);
        if (runs.Count < 2) return null;

        List<Fit> fits = [];
        var start = 0.0;
        for (var i = 0; i < runs.Count; i++)
        {
            // A run that is too short for a tempo of its own joins the next one, or the last fit at the song end.
            var end = i + 1 < runs.Count ? beats[runs[i + 1].First] : env.Length;
            if (end - start < MIN_SECTION_SECONDS * framesPerSecond)
            {
                if (i + 1 == runs.Count && fits.Count > 0) fits[^1] = fits[^1] with { End = end };
                continue;
            }
            fits.Add(FitRun(env, framesPerSecond, start, end, 60 * framesPerSecond / runs[i].Period, ct));
            start = end;
        }
        Join(fits, env, framesPerSecond, ct);
        if (fits.Count < 2) return null;
        return [.. fits.Select(f => (f.Start, f.Bpm, Beat: FirstBeat(f, framesPerSecond)))];
    }

    /// <summary>
    /// Divides by the local RMS, so that a quiet part counts as much as a loud one. The floor keeps silence quiet.
    /// </summary>
    private static double[] Normalize(double[] env, double framesPerSecond)
    {
        var half = (int)(WINDOW_SECONDS * framesPerSecond / 2);
        var sums = new double[env.Length + 1];
        for (var i = 0; i < env.Length; i++) sums[i + 1] = sums[i] + env[i] * env[i];
        var floor = 0.1 * Math.Sqrt(sums[^1] / env.Length) + 1e-9;
        var result = new double[env.Length];
        for (var i = 0; i < env.Length; i++)
        {
            int from = Math.Max(0, i - half), to = Math.Min(env.Length, i + half);
            result[i] = env[i] / Math.Max(floor, Math.Sqrt((sums[to] - sums[from]) / (to - from)));
        }
        return result;
    }

    /// <summary>
    /// One BPM per second. Each window scores each tempo by the autocorrelation at 1, 2 and 4 beats. A best path
    /// through the windows (Viterbi) then prefers a steady tempo.
    /// </summary>
    private static double[] LocalTempos(double[] env, double framesPerSecond, CancellationToken ct)
    {
        var bpms = new double[TEMPO_STEPS];
        for (var s = 0; s < TEMPO_STEPS; s++)
            bpms[s] = BeatDetector.MIN_BPM
                * Math.Pow(BeatDetector.MAX_BPM / BeatDetector.MIN_BPM, s / (TEMPO_STEPS - 1.0));
        var half = (int)(WINDOW_SECONDS * framesPerSecond / 2);
        var windows = Math.Max(1, (int)(env.Length / framesPerSecond));
        var minLag = (int)(framesPerSecond * 60 / BeatDetector.MAX_BPM);
        var lags = (int)(framesPerSecond * 60 / BeatDetector.MIN_BPM * 4) + 2;
        var correlation = new double[lags];
        var total = new double[TEMPO_STEPS];
        var cameFrom = new int[windows, TEMPO_STEPS];
        for (var t = 0; t < windows; t++)
        {
            ct.ThrowIfCancellationRequested();
            var center = (int)((t + 0.5) * framesPerSecond);
            int from = Math.Max(0, center - half), to = Math.Min(env.Length, center + half);
            Correlate(env.AsSpan(from, to - from), minLag, correlation);
            var next = new double[TEMPO_STEPS];
            var best = 0;
            for (var s = 1; s < TEMPO_STEPS; s++)
                if (total[s] > total[best]) best = s;
            for (var s = 0; s < TEMPO_STEPS; s++)
            {
                var score = total[best] - JUMP_COST;
                var source = best;
                for (var p = Math.Max(0, s - MAX_SLIDE); p <= Math.Min(TEMPO_STEPS - 1, s + MAX_SLIDE); p++)
                {
                    var moved = total[p] - SLIDE_COST * Math.Abs(p - s);
                    if (moved <= score) continue;
                    score = moved;
                    source = p;
                }
                next[s] = score + BeatDetector.BeatScore(correlation, framesPerSecond * 60 / bpms[s])
                    * BeatDetector.TempoWeight(bpms[s]);
                cameFrom[t, s] = source;
            }
            total = next;
        }
        var state = Array.IndexOf(total, total.Max());
        var path = new double[windows];
        for (var t = windows - 1; t >= 0; t--)
        {
            path[t] = bpms[state];
            state = cameFrom[t, state];
        }
        return path;
    }

    /// <summary>Autocorrelation without the mean, relative to the energy. Lags over 3/4 of the window give 0.</summary>
    private static void Correlate(ReadOnlySpan<double> window, int minLag, double[] result)
    {
        Array.Clear(result);
        double sum = 0, energy = 1e-9;
        foreach (var v in window)
        {
            sum += v;
            energy += v * v;
        }
        var mean = sum / window.Length;
        for (var lag = minLag; lag < result.Length && lag < window.Length * 3 / 4; lag++)
        {
            double product = 0;
            for (var i = 0; i + lag < window.Length; i++) product += window[i] * window[i + lag];
            result[lag] = Math.Max(0, (product / (window.Length - lag) - mean * mean) / (energy / window.Length));
        }
    }

    /// <summary>
    /// Beat times in frames, by dynamic programming (Ellis 2007). The best chain takes strong onsets at intervals
    /// close to the local tempo.
    /// </summary>
    private static List<double> TrackBeats(double[] env, double[] tempos, double framesPerSecond, CancellationToken ct)
    {
        var score = new double[env.Length];
        var previous = new int[env.Length];
        for (var t = 0; t < env.Length; t++)
        {
            if (t % 1000 == 0) ct.ThrowIfCancellationRequested();
            var period = framesPerSecond * 60 / tempos[Math.Min(tempos.Length - 1, (int)(t / framesPerSecond))];
            double best = 0;
            var from = -1;
            for (var gap = (int)(period * MIN_INTERVAL_RATIO); gap <= period * MAX_INTERVAL_RATIO && gap <= t; gap++)
            {
                var ratio = Math.Log(gap / period);
                var value = score[t - gap] - INTERVAL_COST * ratio * ratio;
                if (value <= best) continue;
                best = value;
                from = t - gap;
            }
            score[t] = env[t] + best;
            previous[t] = from;
        }
        var last = env.Length - 1;
        for (var t = Math.Max(0, env.Length - (int)(framesPerSecond * 60 / BeatDetector.MIN_BPM)); t < env.Length; t++)
            if (score[t] > score[last]) last = t;
        List<double> beats = [];
        for (var t = last; t >= 0; t = previous[t]) beats.Add(t + PeakShift(env, t));
        beats.Reverse();
        return beats;
    }

    /// <summary>The distance from a frame to the top of its onset peak, or 0 if the frame is not a peak.</summary>
    private static double PeakShift(double[] env, int t)
    {
        if (t == 0 || t + 1 >= env.Length || env[t] < env[t - 1] || env[t] < env[t + 1]) return 0;
        var bend = env[t - 1] - 2 * env[t] + env[t + 1];
        return bend < 0 ? 0.5 * (env[t - 1] - env[t + 1]) / bend : 0;
    }

    /// <summary>
    /// The cheapest cut of the beats into runs with a fixed interval. The cost is the squared error of a line fit plus
    /// RUN_COST per run. Returns the first beat index and the beat interval in frames of each run.
    /// </summary>
    private static List<(int First, double Period)> Runs(List<double> beats, double msPerFrame, CancellationToken ct)
    {
        var cost = new double[beats.Count + 1];
        var from = new int[beats.Count + 1];
        var period = new double[beats.Count + 1];
        for (var end = 1; end <= beats.Count; end++)
        {
            if (end % 100 == 0) ct.ThrowIfCancellationRequested();
            cost[end] = double.PositiveInfinity;
            double sx = 0, sy = 0, sxx = 0, sxy = 0, syy = 0;
            for (var first = end - 1; first >= Math.Max(0, end - MAX_RUN_BEATS); first--)
            {
                double x = first - end, y = beats[first] - beats[end - 1];
                sx += x;
                sy += y;
                sxx += x * x;
                sxy += x * y;
                syy += y * y;
                var n = end - first;
                // The first beats of a song may form a shorter run, so that each end has at least one cut.
                if (n < MIN_RUN_BEATS && end >= MIN_RUN_BEATS) continue;
                var spread = sxx - sx * sx / n;
                var slope = n < 2 ? 0 : (sxy - sx * sy / n) / spread;
                var error = n < 3 ? 0 : Math.Max(0, syy - sy * sy / n - slope * slope * spread);
                var total = cost[first] + error * msPerFrame * msPerFrame + RUN_COST;
                if (total >= cost[end]) continue;
                cost[end] = total;
                from[end] = first;
                period[end] = slope;
            }
        }
        List<(int, double)> runs = [];
        for (var end = beats.Count; end > 0; end = from[end]) runs.Add((from[end], period[end]));
        runs.Reverse();
        return runs;
    }

    /// <summary>
    /// Fits a run near its tracked tempo. The song-wide tempo rule decides between a tempo and its half or double, so
    /// that a section reads the same as it would alone. If the two tempos have another ratio, the one whose beats hit
    /// stronger onsets counts.
    /// </summary>
    private static Fit FitRun(double[] env, double framesPerSecond, double start, double end, double trackedBpm,
        CancellationToken ct)
    {
        var slice = Slice(env, start, end);
        var coarse = BeatDetector.CoarseTempo(slice, framesPerSecond, ct) ?? trackedBpm;
        var octave = Math.Pow(2, Math.Round(Math.Log2(coarse / trackedBpm)));
        if (Math.Abs(Math.Log2(coarse / (trackedBpm * octave))) < 0.05)
            return FitNear(env, framesPerSecond, start, end, trackedBpm * octave, ct);
        var refined = BeatDetector.RefineTempoAndPhase(slice, framesPerSecond, coarse, 0.02, 0.1, ct).Bpm;
        var tracked = FitNear(env, framesPerSecond, start, end, trackedBpm, ct);
        var ruled = FitNear(env, framesPerSecond, start, end, refined, ct);
        return tracked.Strength > ruled.Strength ? tracked : ruled;
    }

    private static Fit FitNear(double[] env, double framesPerSecond, double start, double end, double bpm,
        CancellationToken ct)
    {
        var slice = Slice(env, start, end);
        var (best, phase, strength) =
            BeatDetector.RefineTempoAndPhase(slice, framesPerSecond, bpm, 0.1 / bpm, 0.01, ct);
        return new Fit(start, end, best, (int)start + phase, strength);
    }

    /// <summary>Joins the pair with the smallest gain until each pair reaches MIN_GAIN.</summary>
    private static void Join(List<Fit> fits, double[] env, double framesPerSecond, CancellationToken ct)
    {
        List<(Fit Joined, double Gain)> pairs = [];
        for (var i = 0; i + 1 < fits.Count; i++) pairs.Add(Pair(i));
        while (pairs.Count > 0)
        {
            var best = 0;
            for (var i = 1; i < pairs.Count; i++)
                if (pairs[i].Gain < pairs[best].Gain) best = i;
            if (pairs[best].Gain >= MIN_GAIN) return;
            fits[best] = pairs[best].Joined;
            fits.RemoveAt(best + 1);
            pairs.RemoveAt(best);
            if (best < pairs.Count) pairs[best] = Pair(best);
            if (best > 0) pairs[best - 1] = Pair(best - 1);
        }
        return;

        (Fit, double) Pair(int i)
        {
            Fit a = fits[i], b = fits[i + 1];
            var beats = (b.Phase - a.Phase) * a.Bpm / (60 * framesPerSecond);
            var offBeat = Math.Abs(a.Bpm - b.Bpm) < SAME_BPM
                && Math.Abs(Math.Abs(beats - Math.Round(beats)) - 0.5) < HALF_BEAT_TOLERANCE;
            var mean = (a.Bpm * a.Length + b.Bpm * b.Length) / (a.Length + b.Length);
            var joined = new[] { a.Bpm, b.Bpm, mean }
                .Select(bpm => FitNear(env, framesPerSecond, a.Start, b.End, bpm, ct)).MaxBy(f => f.Strength)!;
            var apart = (a.Strength * a.Length + b.Strength * b.Length) / (a.Length + b.Length);
            return (joined, offBeat ? 0 : apart / Math.Max(1e-9, joined.Strength));
        }
    }

    /// <summary>The beat closest to the section start.</summary>
    private static double FirstBeat(Fit fit, double framesPerSecond)
    {
        var beat = framesPerSecond * 60 / fit.Bpm;
        return fit.Phase + Math.Round((fit.Start - fit.Phase) / beat) * beat;
    }

    private static double[] Slice(double[] env, double start, double end) =>
        env[(int)start..Math.Min(env.Length, (int)end)];
}
