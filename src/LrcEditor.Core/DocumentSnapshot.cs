// A frozen copy of the lines and tags of a LyricDocument, for undo and redo.
namespace LrcEditor.Core;

/// <summary>The lines in time order and the tags. Later edits of the document do not change it.</summary>
public sealed class DocumentSnapshot
{
    internal DocumentSnapshot(IEnumerable<LyricLine> lines, IEnumerable<KeyValuePair<string, string>> tags)
    {
        Lines = [.. lines];
        Tags = new Dictionary<string, string>(tags, StringComparer.OrdinalIgnoreCase);
    }

    public IReadOnlyList<LyricLine> Lines { get; }

    public IReadOnlyDictionary<string, string> Tags { get; }

    /// <summary>True if both have equal lines in the same order and equal tags. Tag keys ignore case.</summary>
    public bool SameAs(DocumentSnapshot other) =>
        Lines.SequenceEqual(other.Lines) && Tags.Count == other.Tags.Count
        && Tags.All(t => other.Tags.TryGetValue(t.Key, out var value) && value == t.Value);
}
