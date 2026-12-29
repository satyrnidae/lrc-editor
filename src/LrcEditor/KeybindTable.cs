// The table of the Keybinds tab: action, key, context and a reset button. A double-click on a row records a new key.
// While it records, the table takes every key press of the app, so that Esc, Enter, Tab and Alt+F4 can be keys too.
using LrcEditor.Core;

namespace LrcEditor;

public sealed class KeybindTable : DataGridView, IMessageFilter
{
    private const int KEY_COLUMN = 1;
    private const int CONTEXT_COLUMN = 2;
    private const int RESET_COLUMN = 3;
    private const int WM_KEY_DOWN = 0x0100;
    private const int WM_KEY_UP = 0x0101;
    private const int WM_CHAR = 0x0102;
    private const int WM_SYS_KEY_DOWN = 0x0104;
    private const int WM_SYS_KEY_UP = 0x0105;
    private const int WM_SYS_CHAR = 0x0106;
    private const int WM_LEFT_DOWN = 0x0201;
    private const int WM_RIGHT_DOWN = 0x0204;
    private const int WM_MIDDLE_DOWN = 0x0207;
    private const int WM_FRAME_LEFT_DOWN = 0x00A1;
    private const string PROMPT = "Press keys...";

    private readonly Keybinds _binds;
    private readonly ContextMenuStrip _menu = new();
    private KeyRecorder? _recorder;
    private int _recordingRow = -1;
    private Form? _form;

    /// <summary>Shows and edits the given keys. The caller keeps a copy if the user can cancel.</summary>
    public KeybindTable(Keybinds binds)
    {
        _binds = binds;
        Dock = DockStyle.Fill;
        ReadOnly = true;
        AllowUserToAddRows = false;
        AllowUserToDeleteRows = false;
        AllowUserToResizeRows = false;
        RowHeadersWidth = 24;
        MultiSelect = false;
        SelectionMode = DataGridViewSelectionMode.FullRowSelect;
        BackgroundColor = SystemColors.Window;
        BorderStyle = BorderStyle.None;
        AppColors.ApplyTo(this);
        Columns.Add(TextColumn("Action", 40));
        Columns.Add(TextColumn("Keybind", 22));
        Columns.Add(TextColumn("Context", 38));
        Columns.Add(new DataGridViewButtonColumn
        {
            HeaderText = "", Width = 60, Resizable = DataGridViewTriState.False,
            SortMode = DataGridViewColumnSortMode.NotSortable,
        });
        foreach (var action in KeyAction.All) Rows.Add(action.Name, "", "", "Reset");
        for (var row = 0; row < RowCount; row++) ShowRow(row);

        CellDoubleClick += (_, e) =>
        {
            if (e.RowIndex >= 0 && e.ColumnIndex != RESET_COLUMN) StartRecording(e.RowIndex);
        };
        CellContentClick += (_, e) =>
        {
            if (e.RowIndex >= 0 && e.ColumnIndex == RESET_COLUMN) ResetKey(e.RowIndex);
        };
        BuildMenu();
    }

    /// <summary>Raised after the user changes one or more keys.</summary>
    public event EventHandler? KeysChanged;

    /// <summary>True while the table waits for a key.</summary>
    public bool IsRecording => _recorder is not null;

    private static DataGridViewTextBoxColumn TextColumn(string title, float weight) => new()
    {
        HeaderText = title, AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill, FillWeight = weight,
        SortMode = DataGridViewColumnSortMode.NotSortable,
    };

    private void BuildMenu()
    {
        var set = new ToolStripMenuItem("&Set keybind", null, (_, _) => StartRecording(SelectedRow));
        var reset = new ToolStripMenuItem("&Reset keybind", null, (_, _) => ResetKey(SelectedRow));
        var unbind = new ToolStripMenuItem("&Unbind", null, (_, _) => ApplyKey(SelectedRow, null));
        _menu.Items.AddRange([set, reset, unbind]);
        _menu.Opening += (_, e) =>
        {
            if (SelectedRow < 0)
            {
                e.Cancel = true;
                return;
            }
            var action = KeyAction.All[SelectedRow];
            reset.Enabled = !_binds.IsDefault(action);
            unbind.Enabled = _binds[action.Id] is not null;
        };
        ContextMenuStrip = _menu;
        // The menu acts on the row under the pointer.
        CellMouseDown += (_, e) =>
        {
            if (e.Button == MouseButtons.Right && e.RowIndex >= 0) CurrentCell = Rows[e.RowIndex].Cells[0];
        };
    }

    private int SelectedRow => CurrentCell?.RowIndex ?? -1;

    private void ShowRow(int row)
    {
        var action = KeyAction.All[row];
        var chord = _binds[action.Id];
        Rows[row].Cells[KEY_COLUMN].Value = chord?.ToString() ?? "";
        Rows[row].Cells[CONTEXT_COLUMN].Value = action.Context(chord);
    }

    // ---- Recording ----

    private void StartRecording(int row)
    {
        if (row < 0) return;
        StopRecording();
        CurrentCell = Rows[row].Cells[0];
        _recordingRow = row;
        _recorder = new KeyRecorder();
        Rows[row].Cells[KEY_COLUMN].Value = PROMPT;
        Application.AddMessageFilter(this);
        _form = FindForm();
        if (_form is not null) _form.Deactivate += OnFormDeactivate;
    }

    /// <summary>Ends the recording and shows the stored key again.</summary>
    private void StopRecording()
    {
        if (_recorder is null) return;
        _recorder = null;
        Application.RemoveMessageFilter(this);
        if (_form is not null) _form.Deactivate -= OnFormDeactivate;
        _form = null;
        ShowRow(_recordingRow);
    }

    private void OnFormDeactivate(object? sender, EventArgs e) => StopRecording();

    /// <summary>Takes the keys while the table records. A mouse click cancels the recording.</summary>
    public bool PreFilterMessage(ref Message m)
    {
        if (_recorder is not { } recorder) return false;
        var key = (int)(m.WParam.ToInt64() & 0xFFFF);
        switch (m.Msg)
        {
            case WM_KEY_DOWN or WM_SYS_KEY_DOWN:
                recorder.Down(key);
                Rows[_recordingRow].Cells[KEY_COLUMN].Value = recorder.Text.Length > 0 ? recorder.Text : PROMPT;
                return true;
            case WM_KEY_UP or WM_SYS_KEY_UP:
                if (recorder.Up(key) is { } chord)
                {
                    var row = _recordingRow;
                    StopRecording();
                    // The question about a used key must not open inside the message filter.
                    BeginInvoke(() => ApplyKey(row, chord));
                }
                else if (recorder.Text.Length == 0)
                {
                    Rows[_recordingRow].Cells[KEY_COLUMN].Value = PROMPT;
                }
                return true;
            case WM_CHAR or WM_SYS_CHAR:
                return true;
            case WM_LEFT_DOWN or WM_RIGHT_DOWN or WM_MIDDLE_DOWN or WM_FRAME_LEFT_DOWN:
                StopRecording();
                return false;
            default:
                return false;
        }
    }

    // ---- Changes ----

    /// <summary>Gives every row its default key.</summary>
    public void ResetAll()
    {
        StopRecording();
        _binds.ResetAll();
        ShowChanges();
    }

    private void ResetKey(int row)
    {
        if (row >= 0) ApplyKey(row, KeyAction.All[row].Default);
    }

    /// <summary>Sets or clears a key. If another action of the same area has the key, a warning
    /// comes first.</summary>
    private void ApplyKey(int row, KeyChord? chord)
    {
        if (row < 0) return;
        var action = KeyAction.All[row];
        if (Equals(chord, _binds[action.Id])) return;
        if (chord is not null && _binds.Owner(chord, action.Id) is { } owner)
        {
            var answer = MessageBox.Show(FindForm(),
                $"{chord} is already the key of \"{owner.Name}\".\n\nIf \"{action.Name}\" gets this key, " +
                $"\"{owner.Name}\" is unbound and has no key.\n\nRebind {chord}?", "Keybind conflict",
                MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
            if (answer != DialogResult.Yes) return;
        }
        _binds.Set(action.Id, chord);
        ShowChanges();
    }

    private void ShowChanges()
    {
        for (var i = 0; i < RowCount; i++) ShowRow(i);
        KeysChanged?.Invoke(this, EventArgs.Empty);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            Application.RemoveMessageFilter(this);
            _menu.Dispose();
        }
        base.Dispose(disposing);
    }
}
