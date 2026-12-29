// Pans a waveform while a jog holds the pointer past its left or right side. The mouse sends no events while the
// pointer rests, so a timer moves the view.
using System.Diagnostics;
using LrcEditor.Core;

namespace LrcEditor;

/// <summary>pan gets the pointer column and the ms since the last pan.</summary>
public sealed class EdgePan : IDisposable
{
    private const int INTERVAL_MS = 30;

    private readonly System.Windows.Forms.Timer _timer = new() { Interval = INTERVAL_MS };
    private readonly Stopwatch _elapsed = new();
    private int _x;

    public EdgePan(Action<int, long> pan) => _timer.Tick += (_, _) =>
    {
        var ms = _elapsed.ElapsedMilliseconds;
        _elapsed.Restart();
        pan(_x, ms);
    };

    /// <summary>A jog moved the pointer. The pan runs only while the column is at a side or past it.</summary>
    public void Track(int x, int width)
    {
        _x = x;
        if (!WaveformView.IsAtEdge(x, width))
        {
            Stop();
        }
        else if (!_timer.Enabled)
        {
            _elapsed.Restart();
            _timer.Start();
        }
    }

    public void Stop() => _timer.Stop();

    public void Dispose() => _timer.Dispose();
}
