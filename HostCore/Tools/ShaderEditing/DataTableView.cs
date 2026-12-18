using System.Collections.Generic;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using Friflo.Engine.ECS;
using Xanadu.Core.Theme;
using Xanadu.Slang;
using Xanadu.Ui.Ecs.Ui;
using Xanadu.Ui.Systems.Canvas;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>Commands of the DATA buffer table toolbar.</summary>
internal enum TableCommand { PrevPage, NextPage, ToggleHex, TogglePlot, NextField, ToggleBefore }

/// <summary>
/// Virtual-row table for a watched <c>List&lt;T&gt;</c> or <c>Stored&lt;T&gt;</c>: reads the bytes from
/// <see cref="CanvasMaterial.Reports"/> using Slang's reflected <see cref="BufferLayout"/>, recycles a fixed pool of
/// visible UI rows (no per-frame entity churn), highlights rows whose bytes changed, and moves the GPU copy window
/// without recompiling. With the frame stopped after a node (run to pass), "changed" is against the watch's before copy,
/// made just before that node, and BEFORE shows that copy: the rows the node touched, before and after it.
/// </summary>
internal sealed class DataTableView : IDisposable
{
    private const int VisibleRows = 10;
    private const int MaxCols = 8;

    private readonly UiNode _root, _header, _rangeText, _hexButton, _plotButton, _fieldButton, _beforeButton, _rowsBox;
    private readonly UiNode[] _rowLabels = new UiNode[VisibleRows];
    private readonly IDisposable _presses;

    private string? _resource;
    private int _firstRow;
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
        bar.Button("◀", UiType.Small).Height(PlanRows.RowHeight).Quiet().Tooltip("Previous rows").With(UiCommand.Of(TableCommand.PrevPage));
        bar.Button("▶", UiType.Small).Height(PlanRows.RowHeight).Quiet().Tooltip("Next rows").With(UiCommand.Of(TableCommand.NextPage));
        _rangeText = bar.Text("rows 0..0", UiType.Small).DimText().Grow();
        _beforeButton = bar.Button("BEFORE", UiType.Small).Height(PlanRows.RowHeight).Quiet()
            .Tooltip("Show the rows as they were just before the node the frame stopped at; lit rows are the ones it changed")
            .With(UiCommand.Of(TableCommand.ToggleBefore)).Hidden();
        _hexButton = bar.Button("HEX", UiType.Small).Height(PlanRows.RowHeight).Quiet().Tooltip("Show uint fields in hexadecimal").With(UiCommand.Of(TableCommand.ToggleHex));
        _fieldButton = bar.Button("FIELD", UiType.Small).Height(PlanRows.RowHeight).Quiet().Tooltip("Cycle plotted numeric field").With(UiCommand.Of(TableCommand.NextField)).Hidden();
        _plotButton = bar.Button("PLOT", UiType.Small).Height(PlanRows.RowHeight).Quiet().Tooltip("Toggle numeric plot view").With(UiCommand.Of(TableCommand.TogglePlot));

        _header = _root.Text("", UiType.Small).AccentText();
        _rowsBox = _root.Column().Grow().Gap(2).Cross(StackCrossAlignment.Stretch);
        for (int r = 0; r < VisibleRows; r++)
            _rowLabels[r] = _rowsBox.Text("", UiType.Small).DimText();
        _plotView = new DataPlotView(_root);

        _presses = UiCommandEvents.OnPressed<TableCommand>(entities, (cmd, _, _) => Handle(cmd));
    }

    public void Show(bool visible) => _root.Hidden(!visible);

    /// <summary>The plot shown in place of the rows in PLOT mode.</summary>
    private readonly DataPlotView _plotView;

    private void Follow(string name)
    {
        if (_resource == name)
            return;
        _resource = name;
        _firstRow = 0;
        _previous = null;
        _headerKey = 0;
        _plotField = 0;
    }

    private void Waiting(string header, string range)
    {
        if (header.Length > 0)
        {
            _header.SetText(header);
            _headerKey = 0;
        }
        _rangeText.SetText(range);
        _beforeButton.Hidden(true);
        ClearRows();
        _plotView.Show(false);
    }

    private void Header(BufferLayout layout)
    {
        int key = HashCode.Combine(_resource, layout.Stride, layout.Fields.Length, _hex);
        if (key == _headerKey)
            return;
        _headerKey = key;
        _header.SetText(FormatHeader(layout));
    }

    /// <summary>
    /// Shows a running Spine world's list or pool <paramref name="name"/> (Docs/engine.md §4): the rows
    /// <paramref name="data"/> read back whole, the window the page buttons are at cut from them.
    /// </summary>
    public void UpdateSpine(string name, SpineDataRead data)
    {
        Follow(name);
        if (data.Slot is not { } slot)
        {
            Waiting($"{name}: not a list or pool of the running world", "DATA reads a Spine world's lists and pools; INSPECT shows an entity's components");
            return;
        }
        long total = slot.Rows;
        _firstRow = (int)Math.Clamp(_firstRow, 0, Math.Max(0, total - VisibleRows));
        Header(slot.Layout);
        int stride = slot.Layout.Stride;
        if (data.Name != name || data.Bytes is not { } whole)
        {
            Waiting("", $"{slot.Type} · {total:N0} rows of {stride} B · waiting for the world…");
            return;
        }
        int at = _firstRow * stride;
        int rows = (int)Math.Clamp((whole.Length - at) / stride, 0, Math.Min(WatchNodes.WindowRows, total - _firstRow));
        byte[] window = whole.AsSpan(Math.Min(at, whole.Length), rows * stride).ToArray();
        string when = data.Frame is { } frame ? $"frame {frame:N0} (held)" : "live";
        Draw(window, rows, slot.Layout, null, $"{slot.Type} · rows {_firstRow}..{_firstRow + Math.Max(0, rows - 1)} of {total:N0} · {stride} B a row · {when}");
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
        int maxFirst = (int)Math.Max(0, total - WatchNodes.WindowRows);
        _firstRow = Math.Clamp(_firstRow, 0, maxFirst);

        if (material is not null && !stored)
            material.Set(WatchNodes.BufPrefix + name, new Vector4(_firstRow, WatchNodes.WindowRows, 0, 0));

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
            Waiting("", stored ? "stored · waiting for GPU…" : $"rows {_firstRow}..{_firstRow + VisibleRows - 1} of {total:N0} · waiting…");
            return;
        }

        int rows = Math.Min(bytes.Length / layout.Stride, stored ? 1 : (int)Math.Max(0, total - _firstRow));
        // Stopped after a node: compared with the copy made just before it, not with last frame.
        byte[]? before = material.Cut is not null && material.Reports.TryGetBytes(WatchNodes.BeforePrefix + name, out byte[] b)
            && b.Length == bytes.Length ? b : null;
        Draw(bytes, rows, layout, before, stored ? $"stored · {layout.Stride} B" : $"rows {_firstRow}..{_firstRow + Math.Max(0, rows - 1)} of {total:N0} · {layout.Stride} B/row");
    }

    /// <summary>
    /// Shows <paramref name="rows"/> rows of <paramref name="bytes"/> (the window from the first row shown), lighting the
    /// ones that changed since the last call, or against <paramref name="before"/> when the frame stopped after a node.
    /// </summary>
    private void Draw(byte[] bytes, int rows, BufferLayout layout, byte[]? before, string range)
    {
        _beforeButton.Hidden(before is null);
        _beforeButton.Chosen(_showBefore && before is not null);
        string side = before is null ? "" : _showBefore ? " · before the node" : " · after the node";
        _rangeText.SetText(range + side);
        byte[]? against = before is null ? _previous : _showBefore ? bytes : before;
        if (before is not null && _showBefore)
            bytes = before;

        _fieldButton.Hidden(!_plot || layout.Fields.Length <= 1);
        _rowsBox.Hidden(_plot);
        _header.Hidden(_plot);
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
        for (int r = 0; r < VisibleRows; r++)
        {
            if (r >= rows)
            {
                _rowLabels[r].SetText("");
                continue;
            }
            int offset = r * layout.Stride;
            ReadOnlySpan<byte> slice = bytes.AsSpan(offset, layout.Stride);
            bool changed = against is not null && offset + layout.Stride <= against.Length
                && !slice.SequenceEqual(against.AsSpan(offset, layout.Stride));
            _rowLabels[r].SetText(FormatRow(_firstRow + r, slice, layout, _hex));
            if (changed)
                _rowLabels[r].AccentText();
            else
                _rowLabels[r].DimText();
        }

        if (_previous is null || _previous.Length != bytes.Length)
            _previous = new byte[bytes.Length];
        bytes.CopyTo(_previous, 0);
    }

    /// <summary>A compact one-line live summary of a watched buffer's first element (for inline editor values).</summary>
    public static string? Summarize(string name, CanvasMaterial? material, CompiledShader? compiled)
    {
        if (material is null || compiled is null || !compiled.BufferLayouts.TryGetValue(name, out BufferLayout? layout))
            return null;
        if (!material.Reports.TryGet(WatchNodes.OutPrefix + name, out ReadOnlySpan<byte> bytes) || bytes.Length < layout.Stride)
            return null;
        return Summarize(bytes, layout);
    }

    /// <summary>The first row of <paramref name="bytes"/> in one line: up to four fields.</summary>
    public static string? Summarize(ReadOnlySpan<byte> bytes, BufferLayout layout)
    {
        if (bytes.Length < layout.Stride)
            return null;
        var sb = new StringBuilder();
        int shown = Math.Min(layout.Fields.Length, 4);
        for (int k = 0; k < shown; k++)
        {
            if (k > 0) sb.Append("  ");
            BufferField f = layout.Fields[k];
            if (f.Name.Length > 0) sb.Append(f.Name).Append('=');
            sb.Append(FormatField(bytes[..layout.Stride], f, hex: false));
        }
        return sb.ToString();
    }

    private void Handle(TableCommand command)
    {
        switch (command)
        {
            case TableCommand.PrevPage: _firstRow = Math.Max(0, _firstRow - VisibleRows); break;
            case TableCommand.NextPage: _firstRow += VisibleRows; break;
            case TableCommand.ToggleHex: _hex = !_hex; _hexButton.Chosen(_hex); break;
            case TableCommand.TogglePlot: _plot = !_plot; _plotButton.Chosen(_plot); break;
            case TableCommand.NextField: _plotField++; break;
            case TableCommand.ToggleBefore: _showBefore = !_showBefore; break;
        }
    }

    private void ClearRows()
    {
        for (int r = 0; r < VisibleRows; r++)
            _rowLabels[r].SetText("");
    }

    private static string FormatHeader(BufferLayout layout)
    {
        var sb = new StringBuilder("   #  │ ");
        int cols = Math.Min(layout.Fields.Length, MaxCols);
        for (int k = 0; k < cols; k++)
        {
            if (k > 0) sb.Append(" │ ");
            string name = layout.Fields[k].Name;
            sb.Append((string.IsNullOrEmpty(name) ? "value" : name).PadRight(14));
        }
        return sb.ToString();
    }

    private static string FormatRow(int index, ReadOnlySpan<byte> row, BufferLayout layout, bool hex)
    {
        var sb = new StringBuilder(index.ToString(CultureInfo.InvariantCulture).PadLeft(5));
        sb.Append(" │ ");
        int cols = Math.Min(layout.Fields.Length, MaxCols);
        for (int k = 0; k < cols; k++)
        {
            if (k > 0) sb.Append(" │ ");
            sb.Append(FormatField(row, layout.Fields[k], hex).PadRight(14));
        }
        return sb.ToString();
    }

    internal static string FormatField(ReadOnlySpan<byte> row, BufferField field, bool hex)
    {
        if (field.Offset + field.Bytes > row.Length)
            return "?";
        if (field.Columns == 1)
            return FormatScalar(row.Slice(field.Offset, 4), field.Kind, hex);
        var sb = new StringBuilder("(");
        for (int c = 0; c < field.Columns; c++)
        {
            if (c > 0) sb.Append(", ");
            sb.Append(FormatScalar(row.Slice(field.Offset + c * 4, 4), field.Kind, hex));
        }
        return sb.Append(')').ToString();
    }

    private static string FormatScalar(ReadOnlySpan<byte> bytes, ScalarKind kind, bool hex) => kind switch
    {
        ScalarKind.Uint => hex
            ? $"0x{MemoryMarshal.Read<uint>(bytes):X}"
            : MemoryMarshal.Read<uint>(bytes).ToString(CultureInfo.InvariantCulture),
        ScalarKind.Int => MemoryMarshal.Read<int>(bytes).ToString(CultureInfo.InvariantCulture),
        ScalarKind.Bool => MemoryMarshal.Read<uint>(bytes) != 0 ? "true" : "false",
        _ => MemoryMarshal.Read<float>(bytes).ToString("0.###", CultureInfo.InvariantCulture),
    };

    public void Dispose() => _presses.Dispose();
}
