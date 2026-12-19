using System.Collections.Generic;
using System.Text.Json;

namespace Xanadu.Slang;

/// <summary>The scalar kind of a buffer field read from Slang's reflection JSON.</summary>
public enum ScalarKind { Float, Int, Uint, Bool }

/// <summary>
/// One leaf field of a structured buffer's element type, from Slang reflection: its display name (empty for a bare
/// scalar/vector buffer, <c>a.b</c> for nested structs, <c>arr[0]</c> for small arrays), its byte offset inside one
/// element, its scalar kind and its vector width (1..4).
/// </summary>
public sealed record BufferField(string Name, int Offset, ScalarKind Kind, int Columns)
{
    /// <summary>Bytes occupied by this field (4 bytes per 32-bit lane).</summary>
    public int Bytes => Columns * 4;
}

/// <summary>The reflected layout of one element of a <c>List&lt;T&gt;</c> or <c>Stored&lt;T&gt;</c> buffer.</summary>
public sealed record BufferLayout(int Stride, BufferField[] Fields)
{
    /// <summary>Maximum array elements expanded into individual columns.</summary>
    private const int MaxArrayColumns = 16;

    /// <summary>
    /// Reads a structured buffer's element layout from the <c>resultType</c> node of Slang's reflection JSON. Our lists are
    /// declared <c>ScalarDataLayout</c>, but the JSON gives std430's offsets (a <c>float3</c> on 16 bytes), so the offsets and
    /// the stride are worked out here from the types alone. Returns null when the type has no known size.
    /// </summary>
    internal static BufferLayout? FromReflection(JsonElement resultType)
    {
        var fields = new List<BufferField>();
        int stride = Collect(resultType, "", 0, fields, depth: 0).Bytes;
        return stride > 0 ? new BufferLayout(stride, [.. fields]) : null;
    }

    /// <summary>Adds the fields of <paramref name="type"/> at <paramref name="at"/> (none past a few levels deep, or of padding).</summary>
    private static (int Bytes, int Align) Collect(JsonElement type, string prefix, int at, List<BufferField>? fields, int depth)
    {
        if (depth > 5)
            fields = null;
        string kind = type.TryGetProperty("kind", out JsonElement k) ? k.GetString() ?? "" : "";
        switch (kind)
        {
            case "scalar":
                fields?.Add(new BufferField(prefix, at, Scalar(type), 1));
                return (ScalarBytes(type), ScalarBytes(type));
            case "vector":
            {
                int count = Count(type, "elementCount", 1);
                JsonElement lane = type.GetProperty("elementType");
                fields?.Add(new BufferField(prefix, at, Scalar(lane), Math.Clamp(count, 1, 4)));
                return (count * ScalarBytes(lane), ScalarBytes(lane));
            }
            case "matrix":
            {
                int rows = Count(type, "rowCount", 1), columns = Count(type, "columnCount", 1);
                JsonElement lane = type.GetProperty("elementType");
                int rowBytes = columns * ScalarBytes(lane);
                for (int row = 0; row < rows; row++)
                    fields?.Add(new BufferField(string.IsNullOrEmpty(prefix) ? $"r{row}" : $"{prefix}[{row}]",
                        at + row * rowBytes, Scalar(lane), Math.Clamp(columns, 1, 4)));
                return (rows * rowBytes, ScalarBytes(lane));
            }
            case "array":
            {
                int count = Count(type, "elementCount", 0);
                if (count <= 0 || !type.TryGetProperty("elementType", out JsonElement element))
                    return (0, 1);
                (int bytes, int align) = Collect(element, "", 0, null, depth + 1);
                for (int i = 0; fields is not null && i < Math.Min(count, MaxArrayColumns); i++)
                    Collect(element, $"{prefix}[{i}]", at + i * bytes, fields, depth + 1);
                return (count * bytes, align);
            }
            case "struct":
            {
                int end = 0, most = 1;
                if (!type.TryGetProperty("fields", out JsonElement members))
                    return (0, 1);
                foreach (JsonElement member in members.EnumerateArray())
                {
                    if (!member.TryGetProperty("type", out JsonElement held))
                        continue;
                    string name = member.TryGetProperty("name", out JsonElement n) ? n.GetString() ?? "" : "";
                    string full = string.IsNullOrEmpty(prefix) ? name : $"{prefix}.{name}";
                    int align = Collect(held, "", 0, null, depth + 1).Align;
                    end = Up(end, align);
                    bool padding = name.StartsWith("pad", StringComparison.Ordinal);
                    end += Collect(held, full, at + end, padding ? null : fields, depth + 1).Bytes;
                    most = Math.Max(most, align);
                }
                return (Up(end, most), most);
            }
            default: // a pointer and the like: no column, but its room
            {
                int bytes = 0;
                if (type.TryGetProperty("sizes", out JsonElement sizes))
                {
                    foreach (JsonElement size in sizes.EnumerateArray())
                        bytes = Math.Max(bytes, size.GetProperty("value").GetInt32());
                }
                return (bytes, Math.Clamp(bytes, 1, 8));
            }
        }
    }

    private static int Up(int at, int align) => (at + align - 1) / align * align;

    private static int Count(JsonElement type, string name, int otherwise) =>
        type.TryGetProperty(name, out JsonElement count) ? count.GetInt32() : otherwise;

    private static int ScalarBytes(JsonElement type) =>
        (type.TryGetProperty("scalarType", out JsonElement s) ? s.GetString() ?? "" : "") switch
        {
            "int8" or "uint8" => 1,
            "int16" or "uint16" or "float16" => 2,
            "int64" or "uint64" or "float64" => 8,
            _ => 4,
        };

    private static ScalarKind Scalar(JsonElement type)
    {
        string scalar = type.TryGetProperty("scalarType", out JsonElement s) ? s.GetString() ?? "" : "";
        return scalar switch
        {
            "int32" or "int16" or "int8" => ScalarKind.Int,
            "uint32" or "uint16" or "uint8" => ScalarKind.Uint,
            "bool" => ScalarKind.Bool,
            _ => ScalarKind.Float,
        };
    }
}
