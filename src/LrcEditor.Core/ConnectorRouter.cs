// Routes the lines from the words to their times in the Set word timings window. A line goes down, then sideways in
// its lane, then down again. The lanes are chosen so that no two lines cross or touch.
namespace LrcEditor.Core;

public static class ConnectorRouter
{
    /// <summary>
    /// The lane of each line, 0 at the top. from and to are the pixel columns of the upper and the lower end. Both
    /// ascend from line to line. Two lines share a lane only if at least gap pixels are between them.
    /// </summary>
    public static int[] Lanes(IReadOnlyList<(int From, int To)> lines, int gap)
    {
        var lanes = new int[lines.Count];
        // Lines that go to the right: a later line that starts above this one must turn first, so it is higher.
        for (var i = lines.Count - 1; i >= 0; i--)
        {
            if (lines[i].To <= lines[i].From) continue;
            for (var j = i + 1; j < lines.Count && lines[j].From <= lines[i].To + gap; j++)
                if (lines[j].To > lines[j].From) lanes[i] = Math.Max(lanes[i], lanes[j] + 1);
        }
        // Lines that go to the left are the mirror image.
        for (var i = 0; i < lines.Count; i++)
        {
            if (lines[i].To >= lines[i].From) continue;
            for (var j = i - 1; j >= 0 && lines[j].From >= lines[i].To - gap; j--)
                if (lines[j].To < lines[j].From) lanes[i] = Math.Max(lanes[i], lanes[j] + 1);
        }
        return lanes;
    }
}
