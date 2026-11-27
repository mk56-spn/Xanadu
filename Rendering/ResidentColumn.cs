using System.Collections.Generic;
using Xanadu.Ui.Systems.Canvas;

namespace Xanadu.Rendering;

/// <summary>
/// One component column of a resident tree's rows (Docs/render-graph.md "UI layout and hits on the GPU"): its value
/// per row, kept on the CPU too, and the rows that changed since the GPU last heard, sent as runs of neighbours into
/// the canvas stack's list of the same name.
/// </summary>
internal sealed class ResidentColumn<T>(string name) where T : unmanaged
{
    private T[] _values = [];
    private bool[] _marked = [];
    private readonly List<int> _changed = [];

    public string Name => name;

    public T this[int row] => _values[row];

    public void Set(int row, in T value)
    {
        _values[row] = value;
        if (_marked[row])
            return;
        _marked[row] = true;
        _changed.Add(row);
    }

    public void Grow(int size)
    {
        if (_values.Length >= size)
            return;
        Array.Resize(ref _values, size);
        Array.Resize(ref _marked, size);
    }

    /// <summary>The changed rows into the list from <paramref name="first"/>, in runs; every row up to <paramref name="rows"/> when <paramref name="whole"/>.</summary>
    public void Send(HostLists lists, uint first, int rows, bool whole)
    {
        if (whole)
        {
            lists.Write(name, (int)first, _values.AsSpan(0, rows));
            foreach (int row in _changed)
                _marked[row] = false;
            _changed.Clear();
            return;
        }

        _changed.Sort();
        int at = 0;
        while (at < _changed.Count)
        {
            int start = _changed[at], end = start;
            _marked[start] = false;
            while (++at < _changed.Count && _changed[at] == end + 1)
                _marked[++end] = false;
            lists.Write(name, (int)first + start, _values.AsSpan(start, end - start + 1));
        }

        _changed.Clear();
    }
}
