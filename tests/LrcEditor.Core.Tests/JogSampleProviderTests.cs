// Tests for JogSampleProvider: one short sample for each playhead move, with fades and silence
// in between.

using NAudio.Wave;

namespace LrcEditor.Core.Tests;

public sealed class JogSampleProviderTests
{
    private const int RATE = 1000; // One frame is 1 ms.
    private const int LENGTH = JogSampleProvider.SAMPLE_MS;
    private const int FADE = JogSampleProvider.FADE_MS;

    /// <summary>A stereo song of 2 s. The level is 0.25 in the first second and 0.5 in the second one.</summary>
    private static RawSourceWaveStream Song()
    {
        var bytes = new byte[2 * RATE * 4];
        for (var i = 0; i < 2 * RATE * 2; i++)
            BitConverter.TryWriteBytes(bytes.AsSpan(i * 2), (short)(i < RATE * 2 ? 8192 : 16384));
        return new RawSourceWaveStream(new MemoryStream(bytes), new WaveFormat(RATE, 16, 2));
    }

    /// <summary>The left channel of the next frames.</summary>
    private static float[] Read(JogSampleProvider jog, int frames)
    {
        var buffer = new float[frames * 2];
        Array.Fill(buffer, 9f);
        Assert.Equal(buffer.Length, jog.Read(buffer));
        return [.. buffer.Where((_, i) => i % 2 == 0)];
    }

    [Fact]
    public void WithoutTarget_IsSilent() =>
        Assert.All(Read(new JogSampleProvider(Song()), 50), v => Assert.Equal(0, v));

    [Fact]
    public void Move_PlaysOneSampleThenSilence()
    {
        var jog = new JogSampleProvider(Song());
        jog.MoveTo(1500);
        var heard = Read(jog, LENGTH + 40);
        Assert.InRange(heard[0], 0, 0.1);
        Assert.All(heard[FADE..(LENGTH - FADE)], v => Assert.Equal(0.5, v, 3));
        Assert.InRange(heard[LENGTH - 1], 0, 0.1);
        Assert.All(heard[LENGTH..], v => Assert.Equal(0, v));
        Assert.All(Read(jog, 100), v => Assert.Equal(0, v));
    }

    [Theory]
    [InlineData(7)]
    [InlineData(300)]
    public void MoveDuringASample_CrossfadesWithoutAGap(int block)
    {
        var jog = new JogSampleProvider(Song());
        jog.MoveTo(100);
        var heard = Read(jog, 20).ToList();
        jog.MoveTo(300);
        while (heard.Count < 2 * LENGTH - 2 * FADE) heard.AddRange(Read(jog, block));
        // Equal levels stay equal through the crossfade.
        Assert.All(heard.Take(2 * LENGTH - 2 * FADE).Skip(FADE), v => Assert.Equal(0.25, v, 3));
    }

    [Fact]
    public void MovesDuringASample_PlayOnlyTheLastPoint()
    {
        var jog = new JogSampleProvider(Song());
        jog.MoveTo(100);
        Read(jog, 20);
        jog.MoveTo(300);
        jog.MoveTo(1500);
        var heard = Read(jog, 300);
        Assert.Equal(0.5, heard[LENGTH - FADE - 20 + 30], 3);
        Assert.All(heard[(2 * LENGTH)..], v => Assert.Equal(0, v));
    }

    [Fact]
    public void AtSongEnd_FillsWithSilence()
    {
        var jog = new JogSampleProvider(Song());
        jog.MoveTo(2000);
        Assert.All(Read(jog, 200), v => Assert.Equal(0, v));
    }

    [Fact]
    public void AfterEnd_DoesNotMoveTheStream()
    {
        var song = Song();
        var jog = new JogSampleProvider(song);
        jog.End();
        jog.MoveTo(1500);
        Assert.All(Read(jog, 50), v => Assert.Equal(0, v));
        Assert.Equal(0, song.Position);
    }
}
