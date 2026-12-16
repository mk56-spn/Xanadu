using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace Xanadu.Ui.Systems.Debug;

/// <summary>One GPU archetype's row in the F3 GPU tab table.</summary>
internal sealed class GpuArchetypeRow(GpuArchetypeInfo info)
{
    public int Index { get; } = info.Index;
    public string Components { get; } = info.Components;
    public string ComponentsDetailed { get; } = info.ComponentsDetailed;
    public string Tags { get; } = info.Tags;
    public int RowBytes { get; internal set; } = info.RowBytes;
    public uint BlockOffset { get; internal set; } = info.BlockOffset;
    public int Count { get; internal set; } = info.Count;
    public int Capacity { get; internal set; } = info.Capacity;
    public int Delta { get; internal set; }
    public int Growth { get; internal set; }
    internal int Sampled = info.Count;

    public float Used => Capacity > 0 ? (float)Count / Capacity : 0f;
    public long ReservedBytes => (long)RowBytes * Capacity;
}

/// <summary>
/// Tracks GPU ECS archetypes across async readbacks: live counts, 0.5 s deltas and sustained growth,
/// sorting (count / capacity / creation), paging, selection, and plain-text dump.
/// </summary>
internal sealed class GpuArchetypeTable
{
    public const int PageSize = 20;
    private const long SampleMs = 500;

    private readonly List<GpuArchetypeRow> _rows = [];
    private readonly List<GpuArchetypeRow> _view = [];
    private readonly Dictionary<int, GpuArchetypeRow> _byIndex = [];
    private GpuArchetypeRow? _selected;
    private long _nextSampleMs;
    private int _active;
    private int _page;

    public ArchetypeSortOrder Sort { get; private set; } = ArchetypeSortOrder.Count;
    public IReadOnlyList<GpuArchetypeRow> Rows => _view;
    public int Count => _rows.Count;
    public int ActiveCount => _active;
    public int InactiveCount => _rows.Count - _active;
    public int Page => _page;
    public int PageCount => Math.Max(1, (_view.Count + PageSize - 1) / PageSize);
    public GpuArchetypeRow? Selected => _selected;

    public void Refresh(IReadOnlyList<GpuArchetypeInfo> source, long nowMs)
    {
        bool added = false;
        for (int i = 0; i < source.Count; i++)
        {
            GpuArchetypeInfo info = source[i];
            if (!_byIndex.TryGetValue(info.Index, out GpuArchetypeRow? row))
            {
                row = new GpuArchetypeRow(info);
                _byIndex.Add(info.Index, row);
                _rows.Add(row);
                added = true;
            }

            row.Count = info.Count;
            row.Capacity = info.Capacity;
            row.RowBytes = info.RowBytes;
            row.BlockOffset = info.BlockOffset;
        }

        bool sampled = nowMs >= _nextSampleMs;
        if (sampled)
        {
            foreach (GpuArchetypeRow row in _rows)
            {
                row.Delta = row.Count - row.Sampled;
                row.Sampled = row.Count;
                row.Growth = row.Delta > 0 ? row.Growth + 1 : 0;
            }
            _nextSampleMs = nowMs + SampleMs;
        }

        _active = 0;
        foreach (GpuArchetypeRow row in _rows)
        {
            if (row.Count > 0)
                _active++;
        }

        if (added || sampled || _view.Count != _rows.Count)
            SortView();

        ClampPage();
    }

    public void Clear()
    {
        _rows.Clear();
        _view.Clear();
        _byIndex.Clear();
        _selected = null;
        _active = 0;
        _page = 0;
    }

    public void MovePage(int delta) =>
        _page = Math.Clamp(_page + delta, 0, PageCount - 1);

    public void MoveSelection(int delta)
    {
        if (_view.Count == 0)
        {
            _selected = null;
            return;
        }

        int from = _selected is null
            ? (delta >= 0 ? 0 : _view.Count - 1)
            : _view.IndexOf(_selected) + delta;
        int next = Math.Clamp(from, 0, _view.Count - 1);
        _selected = _view[next];
        _page = next / PageSize;
    }

    public void CycleSort()
    {
        Sort = Sort switch
        {
            ArchetypeSortOrder.Count => ArchetypeSortOrder.Capacity,
            ArchetypeSortOrder.Capacity => ArchetypeSortOrder.Creation,
            _ => ArchetypeSortOrder.Count,
        };
        SortView();
        ClampPage();
    }

    public void Dump(string path)
    {
        var text = new StringBuilder();
        text.AppendLine($"# Xanadu GPU ECS archetypes: {Count} total, {ActiveCount} active, {InactiveCount} inactive");
        text.AppendLine("#  #\tn\tcap\tuse\tbytes/entity\tKB reserved\tactive\tcomponents\ttags");
        foreach (GpuArchetypeRow row in _rows)
        {
            text.Append(row.Index).Append('\t');
            text.Append(row.Count).Append('\t');
            text.Append(row.Capacity).Append('\t');
            text.Append((row.Used * 100f).ToString("0", CultureInfo.InvariantCulture)).Append('%').Append('\t');
            text.Append(row.RowBytes).Append('\t');
            text.Append((row.ReservedBytes / 1024f).ToString("0.0", CultureInfo.InvariantCulture)).Append('\t');
            text.Append(row.Count > 0 ? "yes" : "no").Append('\t');
            text.Append(row.Components).Append('\t');
            text.AppendLine(row.Tags);
        }
        File.WriteAllText(path, text.ToString());
    }

    private void ClampPage() => _page = Math.Clamp(_page, 0, PageCount - 1);

    private void SortView()
    {
        _view.Clear();
        _view.AddRange(_rows);
        if (Sort == ArchetypeSortOrder.Creation)
            return;
        _view.Sort(Sort == ArchetypeSortOrder.Count ? ByCount : ByCapacity);
    }

    private static int ByCount(GpuArchetypeRow left, GpuArchetypeRow right)
    {
        int order = right.Count.CompareTo(left.Count);
        return order != 0 ? order : left.Index.CompareTo(right.Index);
    }

    private static int ByCapacity(GpuArchetypeRow left, GpuArchetypeRow right)
    {
        int order = right.ReservedBytes.CompareTo(left.ReservedBytes);
        return order != 0 ? order : left.Index.CompareTo(right.Index);
    }
}
