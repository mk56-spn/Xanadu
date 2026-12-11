using System.Buffers.Binary;
using System.Text;
using Xanadu.Slang;

namespace Xanadu.Serialisation.Shaders;

/// <summary>
/// A shader data file (<c>.xsd</c>): <c>XSD1</c>, the row stride and row count (u32 each, little end first), the row
/// type's name (u16 length, UTF-8), then the rows as the GPU lays them out.
/// </summary>
public static class ShaderDataBinary
{
    private static readonly byte[] Magic = "XSD1"u8.ToArray();

    public static byte[] Write(ShaderDataRows rows)
    {
        byte[] type = Encoding.UTF8.GetBytes(rows.Type);
        if (type.Length > ushort.MaxValue)
            throw new ShaderDataFormatException($"row type name is {type.Length} bytes long");
        int rowCount = rows.Rows;
        int body = rowCount * rows.Stride;
        byte[] bytes = new byte[Magic.Length + 4 + 4 + 2 + type.Length + body];
        Span<byte> at = bytes;
        Magic.CopyTo(at);
        at = at[Magic.Length..];
        BinaryPrimitives.WriteUInt32LittleEndian(at, (uint)rows.Stride);
        BinaryPrimitives.WriteUInt32LittleEndian(at[4..], (uint)rowCount);
        BinaryPrimitives.WriteUInt16LittleEndian(at[8..], (ushort)type.Length);
        type.CopyTo(at[10..]);
        rows.Bytes.AsSpan(0, body).CopyTo(at[(10 + type.Length)..]);
        return bytes;
    }

    public static ShaderDataRows Read(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length < Magic.Length + 10 || !bytes[..Magic.Length].SequenceEqual(Magic))
            throw new ShaderDataFormatException("not a shader data file (no XSD1 at its start)");
        ReadOnlySpan<byte> at = bytes[Magic.Length..];
        uint stride = BinaryPrimitives.ReadUInt32LittleEndian(at);
        uint rows = BinaryPrimitives.ReadUInt32LittleEndian(at[4..]);
        int typeLength = BinaryPrimitives.ReadUInt16LittleEndian(at[8..]);
        at = at[10..];
        if (stride == 0 || at.Length < typeLength || (ulong)(at.Length - typeLength) != (ulong)stride * rows)
            throw new ShaderDataFormatException($"says {rows} rows of {stride} bytes, but holds {Math.Max(0, at.Length - typeLength)} bytes of rows");
        string type = Encoding.UTF8.GetString(at[..typeLength]);
        return new ShaderDataRows(type, (int)stride, at[typeLength..].ToArray());
    }
}

/// <summary>A shader data file that can't be read.</summary>
public sealed class ShaderDataFormatException(string message) : Exception(message);
