using System.Collections.Generic;
using System.IO;
using System.Text;
using Xanadu.Core.Maths;

namespace Xanadu.Serialisation.Settings;

/// <summary>A tool look as saved: the interface and code presets by name, and each colour set over them by its slot's name.</summary>
public sealed record LookFile(string Interface, string Code, IReadOnlyList<(string Slot, Color Colour)> Custom);

/// <summary>
/// The .xlk format, a person's look for the tools: little-endian binary, <c>"XLK"</c>, a major and a minor version
/// byte, the interface preset's name, the code preset's name, a count, then (slot name, red, green, blue, alpha as
/// float32) per colour set by hand. Names, not indices, so a preset or slot added later never shifts the rest.
/// </summary>
public static class LookBinary
{
    private const byte MajorVersion = 1;
    private const byte MinorVersion = 0;
    private const int MaxCustom = 4096;
    private static readonly byte[] Magic = "XLK"u8.ToArray();

    public static byte[] Write(LookFile look)
    {
        using var stream = new MemoryStream();
        using (var writer = new BinaryWriter(stream, Encoding.UTF8, leaveOpen: true))
        {
            writer.Write(Magic);
            writer.Write(MajorVersion);
            writer.Write(MinorVersion);
            writer.Write(look.Interface);
            writer.Write(look.Code);
            writer.Write(look.Custom.Count);
            foreach ((string slot, Color colour) in look.Custom)
            {
                writer.Write(slot);
                writer.Write(colour.R);
                writer.Write(colour.G);
                writer.Write(colour.B);
                writer.Write(colour.A);
            }
        }

        return stream.ToArray();
    }

    /// <summary>The look in <paramref name="bytes"/>; throws <see cref="FormatException"/> on anything that isn't one.</summary>
    public static LookFile Read(byte[] bytes)
    {
        try
        {
            using var reader = new BinaryReader(new MemoryStream(bytes), Encoding.UTF8);
            if (!reader.ReadBytes(Magic.Length).AsSpan().SequenceEqual(Magic))
                throw new FormatException("not an XLK look");
            byte major = reader.ReadByte();
            if (major != MajorVersion)
                throw new FormatException($"XLK version {major} is not {MajorVersion}");
            reader.ReadByte();

            string ui = reader.ReadString();
            string code = reader.ReadString();
            int count = reader.ReadInt32();
            if (count is < 0 or > MaxCustom)
                throw new FormatException($"XLK has {count} colours");
            var custom = new List<(string, Color)>(count);
            for (int i = 0; i < count; i++)
                custom.Add((reader.ReadString(), new Color(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle())));
            return new LookFile(ui, code, custom);
        }
        catch (EndOfStreamException exception)
        {
            throw new FormatException("XLK ends early", exception);
        }
    }
}
