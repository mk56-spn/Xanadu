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
    /// Reads a structured buffer's element layout from the <c>resultType</c> node of Slang's reflection JSON.
    /// Returns null when the type has no known size.
    /// </summary>
    internal static BufferLayout? FromReflection(JsonElement resultType, int stride)
    {
        if (stride <= 0)
            return null;
        var fields = new List<BufferField>();
        Collect(resultType, "", 0, fields, depth: 0);
        return new BufferLayout(stride, [.. fields]);
    }

    private static void Collect(JsonElement type, string prefix, int baseOffset, List<BufferField> fields, int depth)
    {
        if (depth > 5)
            return;
        string kind = type.TryGetProperty("kind", out JsonElement k) ? k.GetString() ?? "" : "";
        switch (kind)
        {
            case "scalar":
            {
                fields.Add(new BufferField(prefix, baseOffset, Scalar(type), 1));
                return;
            }
            case "vector":
            {
                int count = type.TryGetProperty("elementCount", out JsonElement c) ? c.GetInt32() : 1;
                ScalarKind scalar = type.TryGetProperty("elementType", out JsonElement elem) ? Scalar(elem) : ScalarKind.Float;
                fields.Add(new BufferField(prefix, baseOffset, scalar, Math.Clamp(count, 1, 4)));
                return;
            }
            case "matrix":
            {
                int rows = type.TryGetProperty("rowCount", out JsonElement r) ? r.GetInt32() : 1;
                int cols = type.TryGetProperty("columnCount", out JsonElement c) ? c.GetInt32() : 1;
                ScalarKind scalar = type.TryGetProperty("elementType", out JsonElement elem) ? Scalar(elem) : ScalarKind.Float;
                int rowStride = type.TryGetProperty("elementStride", out JsonElement rs) ? rs.GetInt32() : cols * 4;
                for (int row = 0; row < rows; row++)
                    fields.Add(new BufferField(string.IsNullOrEmpty(prefix) ? $"r{row}" : $"{prefix}[{row}]",
                        baseOffset + row * rowStride, scalar, Math.Clamp(cols, 1, 4)));
                return;
            }
            case "array":
            {
                int count = type.TryGetProperty("elementCount", out JsonElement c) ? c.GetInt32() : 0;
                int elemStride = type.TryGetProperty("uniformStride", out JsonElement us) ? us.GetInt32()
                    : type.TryGetProperty("elementStride", out JsonElement es) ? es.GetInt32()
                    : 0;
                if (count <= 0 || !type.TryGetProperty("elementType", out JsonElement elem))
                    return;
                if (elemStride <= 0)
                    elemStride = ElementSize(elem);
                if (elemStride <= 0)
                    return;
                int shown = Math.Min(count, MaxArrayColumns);
                for (int i = 0; i < shown; i++)
                    Collect(elem, $"{prefix}[{i}]", baseOffset + i * elemStride, fields, depth + 1);
                return;
            }
            case "struct":
            {
                if (!type.TryGetProperty("fields", out JsonElement members))
                    return;
                foreach (JsonElement member in members.EnumerateArray())
                {
                    string name = member.TryGetProperty("name", out JsonElement n) ? n.GetString() ?? "" : "";
                    if (name.StartsWith("pad", StringComparison.Ordinal))
                        continue;
                    int offset = member.TryGetProperty("binding", out JsonElement b) && b.TryGetProperty("offset", out JsonElement o)
                        ? o.GetInt32() : 0;
                    if (!member.TryGetProperty("type", out JsonElement memberType))
                        continue;
                    string full = string.IsNullOrEmpty(prefix) ? name : $"{prefix}.{name}";
                    Collect(memberType, full, baseOffset + offset, fields, depth + 1);
                }
                return;
            }
        }
    }

    private static int ElementSize(JsonElement elem)
    {
        if (elem.TryGetProperty("sizes", out JsonElement sizes))
        {
            int max = 0;
            foreach (JsonElement s in sizes.EnumerateArray())
                max = Math.Max(max, s.GetProperty("value").GetInt32());
            if (max > 0)
                return max;
        }
        string kind = elem.TryGetProperty("kind", out JsonElement k) ? k.GetString() ?? "" : "";
        return kind switch
        {
            "scalar" => 4,
            "vector" when elem.TryGetProperty("elementCount", out JsonElement c) => c.GetInt32() * 4,
            _ => 0,
        };
    }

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
