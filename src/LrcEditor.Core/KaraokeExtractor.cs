// Removes center-mixed sound (usually the vocals) from a song and keeps the rest, as 44.1 kHz stereo. Per frequency bin
// the center magnitude is |mid| - |side|, as in VocalExtractor. The center sound is then subtracted from both channels,
// so that sound at the sides and low bass stay as they are.
using NAudio.Dsp;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace LrcEditor.Core;

/// <summary>The song has no stereo sound, so nothing would stay without the center.</summary>
public sealed class NoStereoException() : Exception(
    "The song has the same sound in both channels, so the vocals cannot be removed.");

public static class KaraokeExtractor
{
    public const int OUTPUT_RATE = 44100;

    private const int FRAME_SIZE = 4096;
    private const int FFT_ORDER = 12;
    private const int HOP = FRAME_SIZE / 4;
    private const int BLOCK_FRAMES = 4096;

    /// <summary>Vocals have no sound below this frequency. Bass and kick drum are often in the center.</summary>
    private const double LOWEST_VOCAL_HZ = 120;

    /// <summary>Sum of the squared periodic Hann window over the frames that overlap one sample at hop N / 4.</summary>
    private const double WINDOW_SQUARE_SUM = 1.5;

    /// <summary>The smallest energy of the side relative to the mid that counts as stereo (-60 dB).</summary>
    private const double MIN_SIDE_SHARE = 1e-6;

    /// <summary>
    /// Reads the whole source once. <paramref name="totalSourceFrames"/>, if known, drives the progress reports.
    /// </summary>
    /// <exception cref="NoStereoException">The source is mono, or both channels are the same.</exception>
    public static PcmMemoryStream Extract(ISampleProvider source, IProgress<double>? progress, CancellationToken ct,
        long totalSourceFrames = 0)
    {
        ct.ThrowIfCancellationRequested();
        var rate = source.WaveFormat.SampleRate;
        if (source.WaveFormat.Channels < 2) throw new NoStereoException();
        var resampled = rate == OUTPUT_RATE ? source : new WdlResamplingSampleProvider(source, OUTPUT_RATE);
        var expected = totalSourceFrames * OUTPUT_RATE / Math.Max(1, rate);
        var remover = new CenterRemover(resampled, f =>
        {
            ct.ThrowIfCancellationRequested();
            if (expected > 0) progress?.Report(Math.Min(0.99, (double)f / expected));
        });
        var recorder = new PcmRecorder(remover);
        var buffer = new float[HOP * 2];
        while (recorder.Read(buffer) > 0)
        {
        }
        if (remover.SideEnergy <= remover.MidEnergy * MIN_SIDE_SHARE) throw new NoStereoException();
        progress?.Report(1);
        return recorder.ToStream();
    }

    /// <summary>
    /// A streaming STFT with overlap-add. One frame of silence goes in front of the source and after it, and the output
    /// has exactly the frames of the source. Each read gives at most one hop.
    /// </summary>
    private sealed class CenterRemover : ISampleProvider
    {
        private readonly ISampleProvider _source;
        private readonly Action<long> _onRead;
        private readonly int _channels;
        private readonly float[] _block;
        private readonly double[] _window = new double[FRAME_SIZE];
        private readonly float[] _left = new float[FRAME_SIZE];
        private readonly float[] _right = new float[FRAME_SIZE];
        private readonly double[] _center = new double[FRAME_SIZE];
        private readonly Complex[] _bins = new Complex[FRAME_SIZE];
        private readonly int _lowBins = (int)Math.Ceiling(LOWEST_VOCAL_HZ * FRAME_SIZE / OUTPUT_RATE);
        private int _blockAt;
        private int _blockEnd;
        private bool _ended;
        private long _framesIn;
        private long _framesOut;
        private int _filled = FRAME_SIZE;
        private int _toSkip = FRAME_SIZE;

        public CenterRemover(ISampleProvider source, Action<long> onRead)
        {
            _source = source;
            _onRead = onRead;
            _channels = source.WaveFormat.Channels;
            _block = new float[BLOCK_FRAMES * _channels];
            for (var i = 0; i < FRAME_SIZE; i++) _window[i] = 0.5 - 0.5 * Math.Cos(2 * Math.PI * i / FRAME_SIZE);
        }

        public WaveFormat WaveFormat { get; } = WaveFormat.CreateIeeeFloatWaveFormat(OUTPUT_RATE, 2);

        public double MidEnergy { get; private set; }

        public double SideEnergy { get; private set; }

        public int Read(Span<float> buffer)
        {
            while (true)
            {
                while (_filled < FRAME_SIZE)
                {
                    (_left[_filled], _right[_filled]) = Next();
                    _filled++;
                }
                if (_ended && _framesOut >= _framesIn) return 0;
                ProcessFrame();
                // No later frame overlaps the first hop, so its center sound is final.
                var written = 0;
                if (_toSkip > 0)
                {
                    _toSkip -= HOP;
                }
                else
                {
                    var frames = _ended ? (int)Math.Min(HOP, _framesIn - _framesOut) : HOP;
                    for (var i = 0; i < frames; i++)
                    {
                        var center = (float)(_center[i] / WINDOW_SQUARE_SUM);
                        buffer[written++] = _left[i] - center;
                        buffer[written++] = _right[i] - center;
                    }
                    _framesOut += frames;
                }
                Array.Copy(_left, HOP, _left, 0, FRAME_SIZE - HOP);
                Array.Copy(_right, HOP, _right, 0, FRAME_SIZE - HOP);
                Array.Copy(_center, HOP, _center, 0, FRAME_SIZE - HOP);
                Array.Clear(_center, FRAME_SIZE - HOP, HOP);
                _filled = FRAME_SIZE - HOP;
                if (written > 0) return written;
            }
        }

        /// <summary>The next frame of the source, or silence after its end.</summary>
        private (float Left, float Right) Next()
        {
            if (_blockAt >= _blockEnd && !_ended)
            {
                _blockAt = 0;
                _blockEnd = _source.Read(_block) / _channels;
                _ended = _blockEnd == 0;
                _framesIn += _blockEnd;
                _onRead(_framesIn);
            }
            if (_ended) return (0, 0);
            var at = _blockAt++ * _channels;
            var (left, right) = (Finite(_block[at]), Finite(_block[at + 1]));
            var (mid, side) = ((left + right) / 2, (left - right) / 2);
            MidEnergy += mid * mid;
            SideEnergy += side * side;
            return (left, right);
        }

        private static float Finite(float v) => float.IsFinite(v) ? v : 0;

        /// <summary>
        /// Adds the center sound of the frame to _center. Mid goes in as the real part and side as the imaginary part, so
        /// that one transform gives both.
        /// </summary>
        private void ProcessFrame()
        {
            for (var i = 0; i < FRAME_SIZE; i++)
            {
                _bins[i].X = (float)((_left[i] + _right[i]) / 2 * _window[i]);
                _bins[i].Y = (float)((_left[i] - _right[i]) / 2 * _window[i]);
            }
            FastFourierTransform.FFT(true, FFT_ORDER, _bins);
            _bins[0] = default;
            for (var k = 1; k <= FRAME_SIZE / 2; k++)
            {
                var (a, b) = (_bins[k], _bins[FRAME_SIZE - k]);
                var (midX, midY) = ((a.X + b.X) / 2.0, (a.Y - b.Y) / 2.0);
                var (sideX, sideY) = ((a.Y + b.Y) / 2.0, (b.X - a.X) / 2.0);
                var mid = Math.Sqrt(midX * midX + midY * midY);
                var side = Math.Sqrt(sideX * sideX + sideY * sideY);
                var gain = k < _lowBins || mid <= side ? 0 : (mid - side) / mid;
                _bins[k].X = _bins[FRAME_SIZE - k].X = (float)(midX * gain);
                _bins[k].Y = (float)(midY * gain);
                _bins[FRAME_SIZE - k].Y = k == FRAME_SIZE / 2 ? 0 : -_bins[k].Y;
            }
            FastFourierTransform.FFT(false, FFT_ORDER, _bins);
            for (var i = 0; i < FRAME_SIZE; i++) _center[i] += _bins[i].X * _window[i];
        }
    }
}
