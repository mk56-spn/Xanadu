using System.Collections.Generic;
using Friflo.Engine.ECS;
using Xanadu.Core.Theme;
using Xanadu.Slang;
using Xanadu.Ui.Ecs.Ui;
using Xanadu.Ui.Systems.Canvas;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>Commands of the DATA buffer table toolbar.</summary>
internal enum TableCommand { Start, PrevPage, NextPage, End, ToggleHex, TogglePlot, NextField, ToggleBefore }

/// <summary>
/// Virtual-row table for a watched <c>List&lt;T&gt;</c> or <c>Stored&lt;T&gt;</c>: reads the bytes from
/// <see cref="CanvasMaterial.Reports"/> using Slang's reflected <see cref="BufferLayout"/>, fills a pooled
/// list (<see cref="UiList"/>: as many rows as fit, moved by the wheel, a page at a time or to either end), highlights rows whose bytes changed, and moves the GPU copy window
/// without recompiling. With the frame stopped after a node (run to pass), "changed" is against the watch's before copy,
/// made just before that node, and BEFORE shows that copy: the rows the node touched, before and after it.
/// </summary>
internal sealed class DataTableView : IDisposable
{
    private const float RowHeight = 18, RowGap = 2;

    private readonly UiNode _root, _headerRow, _message, _rangeText, _hexButton, _plotButton, _fieldButton, _beforeButton, _list;
    private readonly DataCells _header;
    private readonly List<DataCells> _rows = [];
    private float[] _widths = [];
    private readonly IDisposable _presses;

    private string? _resource;
    /// <summary>The first row shown when <see cref="_previous"/> was: rows scrolled to haven't changed.</summary>
    private int _previousFirst;
    private int _page = 1;
    private bool _hex;
    private bool _plot;
    private bool _showBefore;
    private int _plotField;
    private byte[]? _previous;
    private int _headerKey;

    public bool PlotMode => _plot;
    public int PlotFieldIndex => _plotField;

    public DataTableView(EntityStore entities, UiNode parent)
    {
        _root = parent.Column().Grow().Gap(UiMetrics.Space.Xs).Cross(StackCrossAlignment.Stretch);
        UiNode bar = _root.Row().Height(PlanRows.RowHeight).Gap(UiMetrics.Space.Xs).Cross(StackCrossAlignment.Center).Stretch();
        bar.Button("START", UiType.Small).Height(PlanRows.RowHeight).Quiet().Tooltip("The first rows").With(UiCommand.Of(TableCommand.Start));
        bar.Button("◀", UiType.Small).Height(PlanRows.RowHeight).Quiet().Tooltip("The page before (the wheel moves by rows)").With(UiCommand.Of(TableCommand.PrevPage));
        bar.Button("▶", UiType.Small).Height(PlanRows.RowHeight).Quiet().Tooltip("The next page (the wheel moves by rows)").With(UiCommand.Of(TableCommand.NextPage));
        bar.Button("END", UiType.Small).Height(PlanRows.RowHeight).Quiet().Tooltip("The last rows").With(UiCommand.Of(TableCommand.End));
        _rangeText = bar.Text("rows 0..0", UiType.Small).DimText().Grow();
        _beforeButton = bar.Button("BEFORE", UiType.Small).Height(PlanRows.RowHeight).Quiet()
            .Tooltip("Show the rows as they were just before the node the frame stopped at; lit rows are the ones it changed")
            .With(UiCommand.Of(TableCommand.ToggleBefore)).Hidden();
        _hexButton = bar.Button("HEX", UiType.Small).Height(PlanRows.RowHeight).Quiet().Tooltip("Show uint fields in hexadecimal").With(UiCommand.Of(TableCommand.ToggleHex));
        _fieldButton = bar.Button("FIELD", UiType.Small).Height(PlanRows.RowHeight).Quiet().Tooltip("Cycle plotted numeric field").With(UiCommand.Of(TableCommand.NextField)).Hidden();
        _plotButton = bar.Button("PLOT", UiType.Small).Height(PlanRows.RowHeight).Quiet().Tooltip("Toggle numeric plot view").With(UiCommand.Of(TableCommand.TogglePlot));

        _message = _root.Text("", UiType.Small).AccentText().Hidden();
        _headerRow = _root.Row().Height(RowHeight).Gap(RowGap).Clip();
        _header = new DataCells(_headerRow);
        _list = _root.List(RowHeight, RowGap, row => _rows.Add(new DataCells(row))).Grow().Stretch().Input(); // Its own input, or the pane beneath keeps the wheel.
        _plotView = new DataPlotView(_root);

        _presses = UiCommandEvents.OnPressed<TableCommand>(entities, (cmd, _, _) => Handle(cmd));
    }

    public void Show(bool visible) => _root.Hidden(!visible);

    /// <summary>The plot shown in place of the rows in PLOT mode.</summary>
    private readonly DataPlotView _plotView;

    private UiList View => _list.Entity.GetComponent<UiList>();

    /// <summary>The row at the top, the list standing for <paramref name="total"/> of them.</summary>
    private int Top(long total)
    {
        int count = (int)Math.Min(total, int.MaxValue);
        if (View.Count != count)
            UiLists.SetCount(_list.Entity, count, keepPlace: true);
        if (View.Fits > 0)
            _page = View.Fits;
        return View.First;
    }

    private void Follow(string name)
    {
        if (_resource == name)
            return;
        _resource = name;
        UiLists.MoveTo(_list.Entity, 0);
        _previous = null;
        _headerKey = 0;
        _plotField = 0;
    }

    private void Waiting(string header, string range)
    {
        _message.SetText(header);
        _message.Hidden(header.Length == 0);
        _headerRow.Hidden(header.Length > 0 || _plot);
        _rangeText.SetText(range);
        _beforeButton.Hidden(true);
        ClearRows();
        _plotView.Show(false);
    }

    private void Header(BufferLayout layout)
    {
        int key = HashCode.Combine(_resource, layout.Stride, layout.Fields.Length);
        if (key == _headerKey)
            return;
        _headerKey = key;
        _widths = DataCells.Widths(layout);
        _header.Header(layout, _widths);
    }

    /// <summary>
    /// Shows a running Spine world's list, pool, component or tag <paramref name="name"/> (Docs/engine.md §4): the rows the
    /// table is at, cut from what <paramref name="data"/> read back.
    /// </summary>
    public void UpdateSpine(string name, SpineDataRead data)
    {
        Follow(name);
        if (data.Slot is not { } slot)
        {
            Waiting($"{name}: not in the running world", "DATA reads a Spine world's lists, pools, components and tags");
            return;
        }
        string what = slot.Kind is null ? "rows" : "entities";
        // Until the world has counted a component's entities the table keeps its place.
        int first = data.Rows is { } known ? Top(known) : View.First;
        int wanted = Math.Max(_page, _plot ? WatchNodes.WindowRows : 0);
        data.Look(first, wanted);
        Header(slot.Layout);
        int stride = slot.Layout.Stride;
        int size = slot.Kind is null ? stride : slot.Stride;
        string each = size > 0 ? $" · {size:N0} B each" : "";
        if (data.Name != name || data.Bytes is not { } sent || data.Rows is not { } total)
        {
            Waiting("", $"{slot.Type}{(data.Rows is { } all ? $" · {all:N0} {what}" : "")}{each} · waiting for the world…");
            return;
        }
        // A window that doesn't reach the rows just scrolled to is on its way: they stay blank till it comes.
        long at = first - data.First;
        int rows = at < 0 ? 0 : (int)Math.Clamp(sent.Length / stride - at, 0, Math.Min(wanted, total - first));
        byte[] window = rows == 0 ? [] : sent.AsSpan((int)at * stride, rows * stride).ToArray();
        string when = data.Frame is { } frame ? $"frame {frame:N0} (held)" : "live";
        Draw(window, rows, first, slot.Layout, null, $"{slot.Type} · {Span(what, first, rows, total)}{each} · {when}");
    }

    /// <summary>Updates the table (and sets the GPU watch window uniform) for <paramref name="name"/>.</summary>
    public void Update(string name, CanvasMaterial? material, CompiledShader? compiled)
    {
        Follow(name);

        BuildBuffer? decl = compiled?.Build?.Shape.Buffers is { } bufs
            ? System.Linq.Enumerable.FirstOrDefault(bufs, b => b.Name == name)
            : null;
        bool stored = decl?.Stored == true;
        long total = stored ? 1 : decl is { HostSized: true } ? (material?.Lists.LengthOf(name) ?? 0) : (decl?.Count ?? 0);
        int first = Top(total);

        if (material is not null && !stored)
            material.Set(WatchNodes.BufPrefix + name, new Vector4(first, Math.Min(WatchNodes.WindowRows, total - first), 0, 0));

        BufferLayout? layout = compiled is not null && compiled.BufferLayouts.TryGetValue(name, out BufferLayout? l) ? l : null;
        if (layout is null)
        {
            Waiting($"{name}: waiting for compile…", "");
            return;
        }
        Header(layout);

        string outName = WatchNodes.OutPrefix + name;
        if (material is null || !material.Reports.TryGetBytes(outName, out byte[] bytes) || bytes.Length < layout.Stride)
        {
            Waiting("", stored ? "stored · waiting for GPU…" : $"{total:N0} rows · waiting…");
            return;
        }

        int rows = Math.Min(bytes.Length / layout.Stride, stored ? 1 : (int)Math.Max(0, total - first));
        // Stopped after a node: compared with the copy made just before it, not with last frame.
        byte[]? before = material.Cut is not null && material.Reports.TryGetBytes(WatchNodes.BeforePrefix + name, out byte[] b)
            && b.Length == bytes.Length ? b : null;
        Draw(bytes, rows, first, layout, before, stored ? $"stored · {layout.Stride} B" : $"{Span("rows", first, rows, total)} · {layout.Stride} B each");
    }

    /// <summary>Which rows are in sight, of how many.</summary>
    private string Span(string what, int first, int rows, long total)
    {
        int shown = Math.Min(rows, _plot ? WatchNodes.WindowRows : _page);
        return shown == 0 ? $"{total:N0} {what}" : $"{what} {first:N0}..{first + shown - 1:N0} of {total:N0}";
    }

    /// <summary>
    /// Shows <paramref name="rows"/> rows of <paramref name="bytes"/> (the window from row <paramref name="first"/>, the top one), lighting the
    /// ones that changed since the last call, or against <paramref name="before"/> when the frame stopped after a node.
    /// </summary>
    private void Draw(byte[] bytes, int rows, int first, BufferLayout layout, byte[]? before, string range)
    {
        _beforeButton.Hidden(before is null);
        _beforeButton.QuietChosen(_showBefore && before is not null);
        string side = before is null ? "" : _showBefore ? " · before the node" : " · after the node";
        _rangeText.SetText(range + side);
        byte[]? against = before is null ? (_previousFirst == first ? _previous : null) : _showBefore ? bytes : before;
        if (before is not null && _showBefore)
            bytes = before;

        _fieldButton.Hidden(!_plot || layout.Fields.Length <= 1);
        _list.Hidden(_plot);
        _headerRow.Hidden(_plot);
        _message.Hidden(true);
        if (_plot)
        {
            int fi = layout.Fields.Length == 0 ? 0 : _plotField % layout.Fields.Length;
            BufferField? field = layout.Fields.Length > 0 ? layout.Fields[fi] : null;
            _fieldButton.SetText(field is { Name.Length: > 0 } ? field.Name : "value");
            _plotView.Show(true);
            _plotView.Update(bytes, rows, layout, fi);
            return;
        }

        _plotView.Show(false);
        for (int r = 0; r < Math.Min(_page, _rows.Count); r++)
        {
            if (r >= rows)
            {
                _rows[r].Clear();
                continue;
            }
            int offset = r * layout.Stride;
            ReadOnlySpan<byte> slice = bytes.AsSpan(offset, layout.Stride);
            bool changed = against is not null && offset + layout.Stride <= against.Length
                && !slice.SequenceEqual(against.AsSpan(offset, layout.Stride));
            _rows[r].Row(first + r, slice, layout, _widths, _hex, changed);
        }

        if (_previous is null || _previous.Length != bytes.Length)
            _previous = new byte[bytes.Length];
        bytes.CopyTo(_previous, 0);
        _previousFirst = first;
    }

    /// <summary>A compact one-line live summary of a watched buffer's first element (for inline editor values).</summary>
    public static string? Summarize(string name, CanvasMaterial? material, CompiledShader? compiled)
    {
        if (material is null || compiled is null || !compiled.BufferLayouts.TryGetValue(name, out BufferLayout? layout))
            return null;
        if (!material.Reports.TryGet(WatchNodes.OutPrefix + name, out ReadOnlySpan<byte> bytes) || bytes.Length < layout.Stride)
            return null;
        return DataCells.Summarize(bytes, layout);
    }

    private void Handle(TableCommand command)
    {
        switch (command)
        {
            case TableCommand.Start: UiLists.MoveTo(_list.Entity, 0); break;
            case TableCommand.PrevPage: UiLists.MoveTo(_list.Entity, View.First - _page); break;
            case TableCommand.NextPage: UiLists.MoveTo(_list.Entity, View.First + _page); break;
            case TableCommand.End: UiLists.MoveTo(_list.Entity, View.Count - _page); break;
            case TableCommand.ToggleHex: _hex = !_hex; _hexButton.QuietChosen(_hex); break;
            case TableCommand.TogglePlot: _plot = !_plot; _plotButton.QuietChosen(_plot); break;
            case TableCommand.NextField: _plotField++; break;
            case TableCommand.ToggleBefore: _showBefore = !_showBefore; break;
        }
    }

    private void ClearRows()
    {
        foreach (DataCells row in _rows)
            row.Clear();
    }

    public void Dispose() => _presses.Dispose();
}
