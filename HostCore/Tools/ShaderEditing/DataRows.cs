using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using Xanadu.Slang;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>
/// Rows read back from the GPU (<see cref="BufferLayout"/>) as the DATA table takes them (<see cref="IdeDataPage"/>): a
/// first column for the row's number (a component's rows have their entity there already), then a column a field, and
/// the rows whose bytes differ from another reading lit.
/// </summary>
internal static class DataRows
{
    /// <summary>The most rows a page holds: some past those in sight each way, and more while they are plotted.</summary>
    private const int Near = 512, Plotted = 4096;

    /// <summary>Pixels a lane of a column takes, and a letter of its name.</summary>
    private const float LaneWidth = 76, LetterWidth = 8, Padding = 20;

    /// <summary>
    /// The page around row <paramref name="top"/> of <paramref name="bytes"/>, whole rows from row <paramref name="first"/>
    /// of <paramref name="total"/>, those that differ from the same row in <paramref name="before"/> lit.
    /// </summary>
    public static IdeDataPage Page(BufferLayout layout, ReadOnlySpan<byte> bytes, long first, long total, long top, bool plot, bool entities,
        ReadOnlySpan<byte> before, long beforeFirst)
    {
        int number = entities ? 0 : 1, words = layout.Stride / 4, stride = words + number;
        int held = (int)Math.Min(bytes.Length / layout.Stride, Math.Max(0, total - first));
        int most = Math.Min(plot ? Plotted : Near, IdeDataLink.MostWords / stride);
        int from = (int)Math.Clamp(top - first - most / 4, 0, Math.Max(0, held - most));
        int rows = Math.Min(most, held - from);
        var into = new uint[rows * stride];
        var lit = new uint[(rows + 31) / 32];
        ReadOnlySpan<uint> source = MemoryMarshal.Cast<byte, uint>(bytes);
        ReadOnlySpan<uint> was = MemoryMarshal.Cast<byte, uint>(before);
        for (int r = 0; r < rows; r++)
        {
            ReadOnlySpan<uint> row = source.Slice((from + r) * words, words);
            if (number > 0)
                into[r * stride] = (uint)(first + from + r);
            row.CopyTo(into.AsSpan(r * stride + number));
            long at = (first + from + r - beforeFirst) * words;
            if (at >= 0 && at + words <= was.Length && !row.SequenceEqual(was.Slice((int)at, words)))
                lit[r >> 5] |= 1u << (r & 31);
        }
        return new IdeDataPage(Columns(layout, entities), stride, into, lit, first + from, total);
    }

    private static IdeTableColumn[] Columns(BufferLayout layout, bool entities)
    {
        int number = entities ? 0 : 1;
        var columns = new IdeTableColumn[Math.Min(layout.Fields.Length + number, IdeTableColumn.Most)];
        if (number > 0)
            columns[0] = new IdeTableColumn { Name = IdeGameRow.Words.Of("#"), Lanes = 1, Width = LaneWidth };
        for (int c = number; c < columns.Length; c++)
        {
            BufferField field = layout.Fields[c - number];
            string name = field.Name.Length > 0 ? field.Name : "value";
            columns[c] = new IdeTableColumn
            {
                Name = IdeGameRow.Words.Of(name),
                Kind = entities && c == 0 ? IdeTableColumn.Entity : KindOf(field.Kind),
                Lanes = (uint)field.Columns,
                Word = (uint)(field.Offset / 4 + number),
                Width = Padding + Math.Max(LaneWidth * field.Columns, LetterWidth * name.Length),
            };
        }
        return columns;
    }

    private static uint KindOf(ScalarKind kind) => kind switch
    {
        ScalarKind.Uint => IdeTableColumn.Uint,
        ScalarKind.Int => IdeTableColumn.Int,
        ScalarKind.Bool => IdeTableColumn.Bool,
        _ => IdeTableColumn.Float,
    };

    /// <summary>The first row of <paramref name="bytes"/> in one line, up to four fields: the code's inline value.</summary>
    public static string? Summarize(ReadOnlySpan<byte> bytes, BufferLayout layout)
    {
        if (bytes.Length < layout.Stride)
            return null;
        var line = new StringBuilder();
        foreach (BufferField field in layout.Fields.AsSpan(0, Math.Min(layout.Fields.Length, 4)))
        {
            if (line.Length > 0) line.Append("  ");
            if (field.Name.Length > 0) line.Append(field.Name).Append('=');
            if (field.Columns > 1) line.Append('(');
            for (int lane = 0; lane < field.Columns; lane++)
                line.Append(lane > 0 ? ", " : "").Append(Scalar(bytes.Slice(field.Offset + lane * 4, 4), field.Kind));
            if (field.Columns > 1) line.Append(')');
        }
        return line.ToString();
    }

    private static string Scalar(ReadOnlySpan<byte> bytes, ScalarKind kind) => kind switch
    {
        ScalarKind.Uint => MemoryMarshal.Read<uint>(bytes).ToString(CultureInfo.InvariantCulture),
        ScalarKind.Int => MemoryMarshal.Read<int>(bytes).ToString(CultureInfo.InvariantCulture),
        ScalarKind.Bool => MemoryMarshal.Read<uint>(bytes) != 0 ? "true" : "false",
        _ => MemoryMarshal.Read<float>(bytes).ToString("0.###", CultureInfo.InvariantCulture),
    };
}
