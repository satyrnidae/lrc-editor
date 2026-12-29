// The top toolbar of the Set word timings window: the snapping, grid, tempo, time signature and metronome controls of
// the main toolbar. Each control shows and changes the state of the same control in the main window.
namespace LrcEditor;

/// <summary>The controls of the main toolbar that the Set word timings window repeats.</summary>
public sealed record GridTools(ToolStripButton Snap, ToolStripComboBox Division, NumericUpDown Bpm, ToolStripButton Tap,
    ToolStripButton Detect, NumericUpDown Beats, NumericUpDown Unit, ToolStripButton BeatHere,
    ToolStripButton Metronome, ToolSlider MetronomeVolume);

public sealed class WordToolbar : ToolStrip
{
    private const int VOLUME_STEP = 5;
    private const int BPM_WIDTH = 65;
    private const int BEATS_WIDTH = 48;
    private const int UNIT_WIDTH = 40;
    private const int DIVISION_WIDTH = 80;
    private const int SLIDER_WIDTH = 80;

    /// <summary>The key actions of the grid sizes, in the order of the list.</summary>
    private static readonly string[] DIVISION_ACTIONS =
        ["gridAuto", "grid4", "grid8", "grid16", "grid32", "grid64", "grid128"];

    private readonly ToolStripComboBox _division = new() { AutoSize = false, Width = DIVISION_WIDTH };
    private readonly NumericUpDown _bpm;
    private readonly Dictionary<string, Action> _commands = [];

    /// <summary>Each action copies the state of one main window control to its control here.</summary>
    private readonly List<Action> _updates = [];

    // True while a control takes the state of the main window. The change then does not go back.
    private bool _updating;

    public WordToolbar(GridTools main)
    {
        GripStyle = ToolStripGripStyle.Hidden;
        ShowItemToolTips = false;
        Padding = new Padding(4, 2, 4, 2);

        AddButton("toolbar.snapping", main.Snap);
        Items.Add(new ToolStripLabel("Grid"));
        AddDivision(main.Division);
        Items.Add(new ToolStripSeparator());
        Items.Add(new ToolStripLabel("BPM"));
        _bpm = AddField("toolbar.bpm", main.Bpm, BPM_WIDTH);
        AddButton("toolbar.tap", main.Tap);
        AddButton("toolbar.detect", main.Detect);
        Items.Add(new ToolStripSeparator());
        Items.Add(new ToolStripLabel("Time"));
        AddField("toolbar.beatsPerBar", main.Beats, BEATS_WIDTH);
        Items.Add(new ToolStripLabel("/") { Margin = Padding.Empty });
        AddField("toolbar.beatUnit", main.Unit, UNIT_WIDTH);
        AddButton("toolbar.beatOneHere", main.BeatHere);
        Items.Add(new ToolStripSeparator());
        AddButton("toolbar.metronome", main.Metronome);
        AddMetronomeVolume(main.MetronomeVolume);
        ShowState();
    }

    /// <summary>The commands by the action id of the main window. The same keys run them.</summary>
    public IReadOnlyDictionary<string, Action> Commands => _commands;

    /// <summary>True while the BPM field has the focus. The field then keeps its tempo section.</summary>
    public bool EditsTempo => _bpm.ContainsFocus;

    /// <summary>True while a number field or the grid list has the focus.</summary>
    public bool FieldFocused => ContainsFocus;

    /// <summary>True while the grid list is open. It then uses the Enter key itself.</summary>
    public bool ListOpen => _division.DroppedDown;

    /// <summary>Shows the state of the main window. The timer of the window calls it.</summary>
    public void ShowState()
    {
        _updating = true;
        try
        {
            foreach (var update in _updates) update();
        }
        finally
        {
            _updating = false;
        }
    }

    private void AddButton(string id, ToolStripButton main)
    {
        var button = new ToolStripButton(main.Text);
        button.Click += (_, _) => Press();
        Items.Add(button);
        _commands[id] = Press;
        _updates.Add(() =>
        {
            button.Checked = main.Checked;
            button.Enabled = main.Enabled;
        });

        void Press()
        {
            main.PerformClick();
            ShowState();
        }
    }

    private void AddDivision(ToolStripComboBox main)
    {
        _division.DropDownStyle = ComboBoxStyle.DropDownList;
        _division.Items.AddRange([.. main.Items.Cast<object>()]);
        _division.SelectedIndexChanged += (_, _) =>
        {
            if (!_updating) main.SelectedIndex = _division.SelectedIndex;
        };
        Items.Add(_division);
        // The arrow keys move the selection in the open list before the main window takes it.
        _updates.Add(() =>
        {
            if (!_division.DroppedDown && _division.SelectedIndex != main.SelectedIndex)
                _division.SelectedIndex = main.SelectedIndex;
        });
        for (var i = 0; i < DIVISION_ACTIONS.Length; i++)
        {
            var index = i;
            _commands[$"toolbar.{DIVISION_ACTIONS[i]}"] = () => _division.SelectedIndex = index;
        }
    }

    private StrictNumericUpDown AddField(string id, NumericUpDown main, int width)
    {
        var field = new StrictNumericUpDown
        {
            Minimum = main.Minimum, Maximum = main.Maximum, DecimalPlaces = main.DecimalPlaces,
            Increment = main.Increment, Value = main.Value, Width = width,
        };
        var shown = main.Value;
        field.ValueChanged += (_, _) =>
        {
            if (_updating) return;
            main.Value = field.Value;
            shown = main.Value;
        };
        Items.Add(new ToolStripControlHost(field) { AutoSize = false, Width = width });
        _updates.Add(() =>
        {
            field.Enabled = main.Enabled;
            // A read of field.Value ends the typing of the user, so the last shown value tells if there is a change.
            if (shown == main.Value) return;
            shown = main.Value;
            field.Value = shown;
        });
        _commands[id] = () =>
        {
            if (!field.Enabled) return;
            field.Focus();
            field.Select(0, field.Text.Length);
        };
        return field;
    }

    private void AddMetronomeVolume(ToolSlider main)
    {
        var slider = new ToolSlider
        {
            Minimum = main.Minimum, Maximum = main.Maximum, Value = main.Value, Height = 22, RoundThumb = true,
            ValueText = main.ValueText, FillColor = main.FillColor,
        };
        slider.ValueChanged += (_, _) => main.Value = slider.Value;
        Items.Add(new ToolStripControlHost(slider) { AutoSize = false, Width = SLIDER_WIDTH });
        _commands["toolbar.metronomeUp"] = () => slider.Value += VOLUME_STEP;
        _commands["toolbar.metronomeDown"] = () => slider.Value -= VOLUME_STEP;
    }
}
