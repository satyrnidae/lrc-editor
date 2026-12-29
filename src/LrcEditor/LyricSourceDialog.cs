// Find lyrics online: a modal list of the sources for the artist, title and length. The first row holds the song
// tag values. The other rows hold the MusicBrainz recordings, best match first. The chosen row sets the query for
// the lyric source. If the MusicBrainz search failed, the window shows the error above the song tags.
using LrcEditor.Core;

namespace LrcEditor;

public sealed class LyricSourceDialog : Form
{
    private readonly ListView _list = new();
    private readonly Button _ok = new();
    private readonly ComboBox _provider = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 200 };

    /// <summary>
    /// tags is the song tag query. recordings are the MusicBrainz matches, best match first. Musixmatch is offered only
    /// when musixmatchAvailable is true, so a missing key cannot be chosen. The dropdown starts on preferred, or on
    /// LRCLIB when preferred is Musixmatch and Musixmatch is not offered. searchError is the reason why the MusicBrainz
    /// search failed, or null.
    /// </summary>
    public LyricSourceDialog(LyricsQuery tags, IReadOnlyList<MusicBrainzRecording> recordings,
        bool musixmatchAvailable, LyricProvider preferred, string? searchError = null)
    {
        SuspendLayout();
        Text = "Find lyrics online";
        StartPosition = FormStartPosition.CenterParent;
        ShowInTaskbar = false;
        MinimizeBox = false;
        // The sizes are for 96 DPI, and the form scales them.
        AutoScaleDimensions = new SizeF(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        Width = 620;
        Height = 380;
        MinimumSize = new Size(480, 260);

        _list.View = View.Details;
        _list.FullRowSelect = true;
        _list.MultiSelect = false;
        _list.HideSelection = false;
        _list.Dock = DockStyle.Fill;
        // The form does not scale the columns.
        _list.Columns.Add("Source", LogicalToDeviceUnits(110));
        _list.Columns.Add("Title", LogicalToDeviceUnits(200));
        _list.Columns.Add("Artist", LogicalToDeviceUnits(200));
        _list.Columns.Add("Length", LogicalToDeviceUnits(70));
        _list.Items.Add(Row("Song tags", tags));
        foreach (var recording in recordings)
            _list.Items.Add(Row("MusicBrainz",
                new LyricsQuery(recording.Artist, recording.Title, recording.LengthSeconds)));
        _list.SelectedIndices.Add(recordings.Count > 0 ? 1 : 0);
        if (musixmatchAvailable) _provider.Items.Add(new ProviderItem(LyricProvider.Musixmatch, "Musixmatch"));
        _provider.Items.Add(new ProviderItem(LyricProvider.Lrclib, "LRCLIB"));
        var start = _provider.Items.Cast<ProviderItem>().FirstOrDefault(i => i.Provider == preferred);
        _provider.SelectedItem = start
            ?? _provider.Items.Cast<ProviderItem>().First(i => i.Provider == LyricProvider.Lrclib);
        var providerLabel = new Label { Text = "Lyrics from:", AutoSize = true, Margin = new Padding(0, 6, 0, 0) };
        _list.SelectedIndexChanged += (_, _) => _ok.Enabled = _list.SelectedItems.Count > 0;
        _list.DoubleClick += (_, _) => Accept();

        _ok.Text = "Use source";
        _ok.AutoSize = true;
        _ok.Click += (_, _) => Accept();
        var ok = _ok;
        var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, AutoSize = true };
        var buttons = new FlowLayoutPanel
        {
            Dock = DockStyle.Bottom,
            FlowDirection = FlowDirection.RightToLeft,
            AutoSize = true,
            Padding = new Padding(6),
        };
        buttons.Controls.AddRange([cancel, ok]);
        var choice = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, Padding = new Padding(6) };
        choice.Controls.AddRange([providerLabel, _provider]);

        Controls.Add(_list);
        Controls.Add(choice);
        Controls.Add(buttons);
        if (searchError is not null)
        {
            Controls.Add(new Label
            {
                Text = "MusicBrainz search failed. You can still look up the lyrics with the song tags."
                       + Environment.NewLine + searchError,
                Dock = DockStyle.Top,
                Height = 60,
                Padding = new Padding(6),
                AutoEllipsis = true,
                BackColor = SystemColors.Info,
                ForeColor = SystemColors.InfoText,
            });
        }
        AcceptButton = ok;
        CancelButton = cancel;
        ResumeLayout(true);
    }

    /// <summary>The artist, title and length of the chosen source, or null if the window was canceled.</summary>
    public LyricsQuery? Chosen { get; private set; }

    /// <summary>The provider that the user chose for the lyrics text.</summary>
    public LyricProvider Provider => ((ProviderItem)_provider.SelectedItem!).Provider;

    private sealed record ProviderItem(LyricProvider Provider, string Name)
    {
        public override string ToString() => Name;
    }

    private static ListViewItem Row(string source, LyricsQuery query)
    {
        var length = query.DurationSeconds is { } s ? $"{s / 60}:{s % 60:00}" : "";
        return new ListViewItem(new[] { source, query.Title, query.Artist, length }) { Tag = query };
    }

    private void Accept()
    {
        if (_list.SelectedItems.Count == 0) return;
        Chosen = (LyricsQuery)_list.SelectedItems[0].Tag!;
        DialogResult = DialogResult.OK;
    }
}
