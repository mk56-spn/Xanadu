using System.Collections.Generic;

namespace Xanadu.Ui.Systems.Canvas;

/// <summary>A column of a resident tree's rows, whatever its type: grown with the rows, reset when a row is given out, sent once a frame.</summary>
public interface IResidentColumn
{
    string Name { get; }

    /// <summary>Hears of every row set, besides the column's own send: a second tree kept from the same values.</summary>
    IResidentRowWatch? Watch { get; set; }

    void Grow(int size);

    /// <summary>The row as a new one starts: the column's rest value.</summary>
    void Reset(int row);

    /// <summary>The changed rows into the list from <paramref name="first"/>, in runs; every row up to <paramref name="rows"/> when <paramref name="whole"/>.</summary>
    void Send(HostLists lists, uint first, int rows, bool whole);
}

/// <summary>Told of each row a watched column sets (<see cref="IResidentColumn.Watch"/>), so it sends that row again.</summary>
public interface IResidentRowWatch
{
    void Touched(int row);
}

/// <summary>
/// One component column of a resident tree's rows (Docs/render-graph.md "UI layout and hits on the GPU"): its value
/// per row, kept on the CPU too, and the rows that changed since the GPU last heard, sent as runs of neighbours into
/// the canvas stack's list of the same name. A new row starts at <paramref name="rest"/>.
/// </summary>
public sealed class ResidentColumn<T>(string name, T rest = default) : IResidentColumn where T : unmanaged
{
    private T[] _values = [];
    private bool[] _marked = [];
    private readonly List<int> _changed = [];

    public string Name => name;

    public T Rest => rest;

    public T this[int row] => _values[row];

    public IResidentRowWatch? Watch { get; set; }

    public void Set(int row, in T value)
    {
        _values[row] = value;
        Watch?.Touched(row);
        if (_marked[row])
            return;
        _marked[row] = true;
        _changed.Add(row);
    }

    public void Reset(int row) => Set(row, rest);

    public void Grow(int size)
    {
        if (_values.Length >= size)
            return;
        int old = _values.Length;
        Array.Resize(ref _values, Math.Max(size, old * 2));
        Array.Resize(ref _marked, _values.Length);
        _values.AsSpan(old).Fill(rest);
    }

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
