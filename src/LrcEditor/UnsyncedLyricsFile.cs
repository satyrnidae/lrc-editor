// Saves unsynced lyrics to a separate text file. The Unsynced lyrics window and File > Export unsynced lyrics
// share it. It never writes the song file, so the song and its tags never change.
using System.Text;

namespace LrcEditor;

internal static class UnsyncedLyricsFile
{
    /// <summary>
    /// Asks for a path and writes the text to a .txt file: CRLF line ends, UTF-8 without a byte order mark.
    /// suggestedPath gives the proposed folder and name. A path in protectedPaths is refused. Returns true if the
    /// file was written.
    /// </summary>
    public static bool Save(IWin32Window owner, string title, string text, string? suggestedPath,
        IReadOnlyCollection<string> protectedPaths)
    {
        using var dlg = new SaveFileDialog();
        dlg.Title = title;
        dlg.Filter = "Text files (*.txt)|*.txt";
        dlg.DefaultExt = "txt";
        if (suggestedPath is not null)
        {
            dlg.InitialDirectory = Path.GetDirectoryName(suggestedPath);
            dlg.FileName = Path.GetFileName(suggestedPath);
        }
        if (dlg.ShowDialog(owner) != DialogResult.OK) return false;
        // The file is always a .txt file. A name with another extension gets .txt added.
        var target = Path.GetFullPath(dlg.FileName);
        if (!string.Equals(Path.GetExtension(target), ".txt", StringComparison.OrdinalIgnoreCase)) target += ".txt";
        if (protectedPaths.Any(p => string.Equals(Path.GetFullPath(p), target, StringComparison.OrdinalIgnoreCase)))
        {
            MessageBox.Show(owner, "That is the song file. The lyrics are saved to a separate text file only.", title,
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return false;
        }
        // The dialog asked only about the name without the added .txt.
        if (target != Path.GetFullPath(dlg.FileName) && File.Exists(target) &&
            MessageBox.Show(owner, $"{Path.GetFileName(target)} already exists.\nDo you want to replace it?", title,
                MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return false;
        try
        {
            File.WriteAllText(target, text.ReplaceLineEndings("\r\n"), new UTF8Encoding(false));
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(owner, $"Cannot save the lyrics: {ex.Message}", title, MessageBoxButtons.OK,
                MessageBoxIcon.Error);
            return false;
        }
    }
}
