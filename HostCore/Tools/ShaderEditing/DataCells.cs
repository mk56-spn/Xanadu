using System.Collections.Generic;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using Xanadu.Core.Theme;
using Xanadu.Slang;
using Xanadu.Ui.Ecs.Ui;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>
/// One line of the DATA table, the header or a row: its number, then a cell a column, each as wide as its column's
/// values run (<see cref="Widths"/>) so the columns line up in the sans face.
/// </summary>
internal sealed class DataCells
{
    public const int MaxCols = 8;
    private const float NumberWidth = 56, LetterWidth = 9;

    private readonly UiNode[] _cells = new UiNode[MaxCols + 1];
    private float[]? _widths;

    public DataCells(UiNode row)
    {
        for (int c = 0; c < _cells.Length; c++)
            _cells[c] = row.Text("", UiType.Small).DimText().Width(NumberWidth);
    }

    /// <summary>Each column's width: its values' (by how many lanes they have), or its name's when that is longer.</summary>
    public static float[] Widths(BufferLayout layout)
    {
        var widths = new float[Math.Min(layout.Fields.Length, MaxCols)];
        for (int k = 0; k < widths.Length; k++)
            widths[k] = Math.Max(48 + 44 * layout.Fields[k].Columns, Title(layout.Fields[k]).Length * LetterWidth + UiMetrics.Space.Md);
        return widths;
    }

    public void Header(BufferLayout layout, float[] widths)
    {
        Fit(widths);
        _cells[0].SetText("#").AccentText();
        for (int k = 0; k < MaxCols; k++)
            _cells[k + 1].SetText(k < widths.Length ? Title(layout.Fields[k]) : "").AccentText();
    }

    public void Row(int index, ReadOnlySpan<byte> row, BufferLayout layout, float[] widths, bool hex, bool changed)
    {
        Fit(widths);
        _cells[0].SetText(index.ToString(CultureInfo.InvariantCulture));
        for (int k = 0; k < MaxCols; k++)
            _cells[k + 1].SetText(k < widths.Length ? Field(row, layout.Fields[k], hex) : "");
        foreach (UiNode cell in _cells)
            _ = changed ? cell.AccentText() : cell.DimText();
    }

    public void Clear()
    {
        foreach (UiNode cell in _cells)
            cell.SetText("");
    }

    private void Fit(float[] widths)
    {
        if (ReferenceEquals(_widths, widths))
            return;
        _widths = widths;
        for (int k = 0; k < MaxCols; k++)
            _cells[k + 1].Width(k < widths.Length ? widths[k] : 0);
    }

    private static string Title(BufferField field) => field.Name.Length > 0 ? field.Name : "value";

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
            sb.Append(Field(bytes[..layout.Stride], f, hex: false));
        }
        return sb.ToString();
    }

    private static string Field(ReadOnlySpan<byte> row, BufferField field, bool hex)
    {
        if (field.Offset + field.Bytes > row.Length)
            return "?";
        if (field.Columns == 1)
            return Scalar(row.Slice(field.Offset, 4), field.Kind, hex);
        var sb = new StringBuilder("(");
        for (int c = 0; c < field.Columns; c++)
        {
            if (c > 0) sb.Append(", ");
            sb.Append(Scalar(row.Slice(field.Offset + c * 4, 4), field.Kind, hex));
        }
        return sb.Append(')').ToString();
    }

    private static string Scalar(ReadOnlySpan<byte> bytes, ScalarKind kind, bool hex) => kind switch
    {
        ScalarKind.Uint => hex
            ? $"0x{MemoryMarshal.Read<uint>(bytes):X}"
            : MemoryMarshal.Read<uint>(bytes).ToString(CultureInfo.InvariantCulture),
        ScalarKind.Int => MemoryMarshal.Read<int>(bytes).ToString(CultureInfo.InvariantCulture),
        ScalarKind.Bool => MemoryMarshal.Read<uint>(bytes) != 0 ? "true" : "false",
        _ => MemoryMarshal.Read<float>(bytes).ToString("0.###", CultureInfo.InvariantCulture),
    };
}
