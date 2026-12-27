// Adds a file to the Windows Recent list (Recent items in File Explorer and Quick access) through the shell.
using System.Runtime.InteropServices;

namespace LrcEditor;

internal static class ShellRecent
{
    private const uint SHARD_PATHW = 3;

    /// <summary>Adds the file to the Windows Recent list. The shell keeps no duplicate entries.</summary>
    public static void Add(string path) => SHAddToRecentDocs(SHARD_PATHW, Path.GetFullPath(path));

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern void SHAddToRecentDocs(uint flags, string path);
}
