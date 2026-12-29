// The transport of the Set word timings window. It plays the same song as the main window, but Start, End and Stop
// stay at the line. The Vocals, volume and speed controls show and change the state of the main window.
using LrcEditor.Core;

namespace LrcEditor;

/// <summary>What the Set word timings window uses from the main window.</summary>
public sealed record WordTimingHost(PlaybackController Playback, Func<PeakData?> Peaks, Keybinds Keys,
    Func<TempoMap?> Grid, Func<double> Division, Func<double> BarBeats, ToolSlider Volume, ToolSlider Speed,
    ToolStripButton Vocals, GridTools Tools);

public sealed class WordTransport : ToolStrip
{
    private const int VOLUME_STEP = 5;

    private readonly WordTimingHost _host;
    private readonly PlaybackController _playback;
    private readonly GridStepper _stepper = new();
    private readonly ToolStripButton _play = new("Play") { AutoSize = false };
    private readonly ToolStripButton _vocals = new("Vocals");
    private readonly List<ToolStripItem> _stepButtons = [];
    private readonly ToolSlider _volume;
    private readonly ToolSlider _speed;
    private readonly ToolStripLabel _speedLabel = new() { AutoSize = false };
    private readonly ToolStripLabel _time = new() { Font = new Font(FontFamily.GenericMonospace, 10f) };
    private readonly Dictionary<string, Action> _commands = [];

    /// <summary>
    /// lineMs gives the start of the line. endMs is the start of the next line, or the end of the song.
    /// </summary>
    public WordTransport(WordTimingHost host, Func<long> lineMs, long endMs)
    {
        _host = host;
        _playback = host.Playback;
        GripStyle = ToolStripGripStyle.Hidden;
        ShowItemToolTips = false;
        // The form scales the sliders of the toolbar, but not these two items.
        _play.Width = LogicalToDeviceUnits(50);
        _speedLabel.Width = LogicalToDeviceUnits(40);
        Padding = new Padding(4, 2, 4, 2);
        _volume = new ToolSlider
        {
            Minimum = host.Volume.Minimum, Maximum = host.Volume.Maximum, Value = host.Volume.Value, Height = 22,
            RoundThumb = true, ValueText = host.Volume.ValueText, FillColor = host.Volume.FillColor,
        };
        _speed = new ToolSlider
        {
            Minimum = host.Speed.Minimum, Maximum = host.Speed.Maximum, Value = host.Speed.Value, Height = 22,
            ShowStops = true,
        };

        _vocals.Click += (_, _) => host.Vocals.PerformClick();
        Items.Add(_vocals);
        Items.Add(new ToolStripSeparator());
        Add("playback.goToStart", "|<", () => MoveTo(lineMs()));
        AddStep("Bar", "< Bar", false, host.BarBeats, "back");
        AddStep("16", "< 1/16", false, () => 0.25, "back");
        AddStep("8", "< 1/8", false, () => 0.5, "back");
        AddStep("4", "< 1/4", false, () => 1, "back");
        Items.Add(new ToolStripSeparator());
        _play.Click += (_, _) => TogglePlay();
        Items.Add(_play);
        _commands["playback.playPause"] = TogglePlay;
        Add("playback.stop", "Stop", () =>
        {
            _playback.Pause();
            MoveTo(lineMs());
        });
        Items.Add(new ToolStripSeparator());
        AddStep("4", "1/4 >", true, () => 1, "forward");
        AddStep("8", "1/8 >", true, () => 0.5, "forward");
        AddStep("16", "1/16 >", true, () => 0.25, "forward");
        AddStep("Bar", "Bar >", true, host.BarBeats, "forward");
        Add("playback.goToEnd", ">|", () => MoveTo(endMs));
        // The smallest steps have a key but no button, as in the main window.
        foreach (var forward in new[] { false, true })
        {
            _commands[forward ? "playback.forward32" : "playback.back32"] = () => Step(forward, 0.125);
            _commands[forward ? "playback.forward64" : "playback.back64"] = () => Step(forward, 0.0625);
        }
        Items.Add(new ToolStripSeparator());
        Items.Add(_time);
        Items.Add(new ToolStripSeparator());
        Items.Add(new ToolStripLabel("Vol"));
        _volume.ValueChanged += (_, _) => host.Volume.Value = _volume.Value;
        Items.Add(new ToolStripControlHost(_volume) { AutoSize = false, Width = 90 });
        Items.Add(new ToolStripLabel("Speed"));
        _speed.ValueChanged += (_, _) =>
        {
            host.Speed.Value = _speed.Value;
            // The main window goes back to the old speed if the new one cannot play.
            _speed.Value = host.Speed.Value;
        };
        Items.Add(new ToolStripControlHost(_speed) { AutoSize = false, Width = 70 });
        Items.Add(_speedLabel);
        _commands["view.vocals"] = host.Vocals.PerformClick;
        _commands["toolbar.volumeUp"] = () => _volume.Value += VOLUME_STEP;
        _commands["toolbar.volumeDown"] = () => _volume.Value -= VOLUME_STEP;
        _commands["toolbar.speedUp"] = () => _speed.Value++;
        _commands["toolbar.speedDown"] = () => _speed.Value--;
        ShowState();
    }

    /// <summary>The commands by the action id of the main window. The same keys run them.</summary>
    public IReadOnlyDictionary<string, Action> Commands => _commands;

    /// <summary>The playhead moved to a time by a transport control.</summary>
    public event Action<long>? Moved;

    public void TogglePlay()
    {
        if (_playback.IsPlaying) _playback.Pause();
        else _playback.Play();
        ShowState();
    }

    /// <summary>Shows the state of the playback and of the main window. The timer of the window calls it.</summary>
    public void ShowState()
    {
        SetText(_play, _playback.IsPlaying ? "Pause" : "Play");
        SetText(_time, TimeFormat.FormatExact(_playback.PositionMs));
        SetText(_speedLabel, PlaybackSpeed.Label(PlaybackSpeed.Steps[_speed.Value]));
        _vocals.Checked = _host.Vocals.Checked;
        _vocals.Enabled = _host.Vocals.Enabled;
        // The first beat grid can come while the window is open.
        var hasGrid = _host.Grid() is not null;
        foreach (var button in _stepButtons) button.Enabled = hasGrid;
    }

    private static void SetText(ToolStripItem item, string text)
    {
        if (item.Text != text) item.Text = text;
    }

    private void Add(string id, string text, Action run)
    {
        _commands[id] = run;
        Items.Add(new ToolStripButton(text, null, (_, _) => run()));
    }

    private void AddStep(string size, string text, bool forward, Func<double> beats, string idPrefix)
    {
        Add($"playback.{idPrefix}{size}", text, () => Step(forward, beats()));
        _stepButtons.Add(Items[^1]);
    }

    private void Step(bool forward, double beats)
    {
        if (_host.Grid() is { } grid
            && _stepper.Step(_playback.PositionMs, grid, beats, forward, _playback.DurationMs) is { } ms) MoveTo(ms, true);
    }

    private void MoveTo(long ms, bool isStep = false)
    {
        if (isStep) _playback.Step(ms);
        else _playback.Seek(ms);
        ShowState();
        Moved?.Invoke(ms);
    }
}
