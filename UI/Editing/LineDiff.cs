using System.Collections.Generic;

namespace Xanadu.Ui.Editing;

/// <summary>What happened to a line between two texts.</summary>
public enum LineChange
{
    /// <summary>Only in the old text.</summary>
    Removed,

    /// <summary>Only in the new text.</summary>
    Added,

    /// <summary>In both, but written differently: a removed line paired with an added one at the same place.</summary>
    Changed,
}

/// <summary>
/// Which lines differ between an old and a new text, by the longest run of lines the two share in order (a plain
/// LCS). A removed line followed by an added one at the same place reads as one changed line, on both sides. Lines
/// the two share are left out: <see cref="Old"/> and <see cref="New"/> hold only the lines that differ, by index.
/// </summary>
public sealed class LineDiff
{
    /// <summary>The old text's lines that are gone or changed.</summary>
    public IReadOnlyDictionary<int, LineChange> Old => _old;

    /// <summary>The new text's lines that are new or changed.</summary>
    public IReadOnlyDictionary<int, LineChange> New => _new;

    private readonly Dictionary<int, LineChange> _old = [];
    private readonly Dictionary<int, LineChange> _new = [];

    public int Added { get; private set; }
    public int Removed { get; private set; }

    public static LineDiff Of(IReadOnlyList<string> old, IReadOnlyList<string> now)
    {
        var diff = new LineDiff();
        // Lines the two start and end with alike are left out of the table.
        int head = 0;
        while (head < old.Count && head < now.Count && old[head] == now[head])
            head++;
        int tail = 0;
        while (tail < old.Count - head && tail < now.Count - head && old[old.Count - 1 - tail] == now[now.Count - 1 - tail])
            tail++;
        int n = old.Count - head - tail, m = now.Count - head - tail;

        // shared[i, j]: the longest run shared by old[head + i..] and now[head + j..].
        var shared = new int[n + 1, m + 1];
        for (int i = n - 1; i >= 0; i--)
        {
            for (int j = m - 1; j >= 0; j--)
                shared[i, j] = old[head + i] == now[head + j] ? shared[i + 1, j + 1] + 1 : Math.Max(shared[i + 1, j], shared[i, j + 1]);
        }

        var gone = new List<int>();
        var came = new List<int>();
        for (int i = 0, j = 0; i < n || j < m;)
        {
            if (i < n && j < m && old[head + i] == now[head + j])
            {
                diff.Pair(gone, came);
                i++;
                j++;
            }
            else if (j >= m || (i < n && shared[i + 1, j] >= shared[i, j + 1]))
                gone.Add(head + i++);
            else
                came.Add(head + j++);
        }

        diff.Pair(gone, came);
        return diff;
    }

    /// <summary>A stretch of removed and added lines between shared ones: as many as pair up are changed, the rest removed or added.</summary>
    private void Pair(List<int> gone, List<int> came)
    {
        int pairs = Math.Min(gone.Count, came.Count);
        for (int k = 0; k < gone.Count; k++)
            _old[gone[k]] = k < pairs ? LineChange.Changed : LineChange.Removed;
        for (int k = 0; k < came.Count; k++)
            _new[came[k]] = k < pairs ? LineChange.Changed : LineChange.Added;
        Removed += gone.Count;
        Added += came.Count;
        gone.Clear();
        came.Clear();
    }
}
