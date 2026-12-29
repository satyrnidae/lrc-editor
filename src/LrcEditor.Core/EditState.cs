// One undo state: the lines and tags of the document, and the beat grid.
namespace LrcEditor.Core;

/// <summary>Everything that undo and redo bring back. Grid is null while the song has no beat grid.</summary>
public sealed record EditState(DocumentSnapshot Document, TempoMap? Grid)
{
    /// <summary>
    /// The text of the line, if the Set word timings window made the step to this state. Undo then asks first, because
    /// the step takes back all changes of that window. It does not count in SameAs.
    /// </summary>
    public string? WordTimingsOf { get; init; }

    /// <summary>True if both have equal lines, tags and tempo sections.</summary>
    public bool SameAs(EditState other) => Document.SameAs(other.Document) && SameGridAs(other.Grid);

    /// <summary>
    /// Compares the tempo sections. The beats per bar come from the time signature, which undo does not change, so
    /// they do not count.
    /// </summary>
    public bool SameGridAs(TempoMap? grid) =>
        Grid is null || grid is null ? Grid == grid : Grid.Sections.SequenceEqual(grid.Sections);
}
