using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using Xanadu.Core.Diagnostics;
using Xanadu.Core.Storage;

namespace Xanadu.Rendering.Text;

/// <summary>
/// What shaders write text with, made from the font files alone and kept on disk: the canvas's distance fields and
/// kerning (<see cref="ShaderFont"/>) and the Spine's strip (<see cref="SpineFont"/>). It needs no window, so it starts with the
/// process (<see cref="Made"/>), on every core: each thread has faces of its own.
/// </summary>
internal sealed record FontTables(byte[] Field, uint[] Kerning, byte[] Strip)
{
    /// <summary>Goes up whenever any of it is made differently.</summary>
    private const int Version = 4;

    private const int KerningBytes = ShaderFont.KerningWords * sizeof(uint);

    private static readonly Lazy<Task<FontTables>> Making = new(() => Task.Run(Load));

    /// <summary>The tables, once they are read or made; asking starts it.</summary>
    public static Task<FontTables> Made => Making.Value;

    private static FontTables Load()
    {
        using LaunchTrace.Scope _ = LaunchTrace.Span("font tables");
        string path = CachePath();
        if (Read(path) is { } kept)
            return kept;
        FontTables made = Bake();
        Write(path, made);
        return made;
    }

    private static FontTables Bake()
    {
        var made = new FontTables(new byte[ShaderFont.FieldBytes], new uint[ShaderFont.KerningWords], new byte[SpineFont.Bytes]);
        float[] advances = new float[ShaderFont.Count];
        using (var faces = new FontFaces())
            ShaderFont.Advances(faces[FontKind.Regular], made.Kerning, advances);
        // A cell of the strip, or a character's kerning with every other, at a time.
        Parallel.For(0, SpineFont.Cells + ShaderFont.Count, () => new FontFaces(), (i, _, faces) =>
        {
            if (i < SpineFont.Cells)
                SpineFont.Bake(faces, i, made.Strip, made.Field);
            else
                ShaderFont.Kern(faces[FontKind.Regular], i - SpineFont.Cells, advances, made.Kerning);
            return faces;
        }, faces => faces.Dispose());
        return made;
    }

    private static string CachePath()
    {
        using IncrementalHash sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        sha.AppendData(Encoding.UTF8.GetBytes($"v{Version}|{ShaderFont.Shape}|"));
        sha.AppendData(FontFaces.Mono.Value);
        sha.AppendData(FontFaces.Sans.Value);
        return GamePaths.Full($"user://font_cache/fonts_{Convert.ToHexString(sha.GetHashAndReset())[..16].ToLowerInvariant()}.bin");
    }

    private static FontTables? Read(string path)
    {
        try
        {
            if (!File.Exists(path) || File.ReadAllBytes(path) is not { Length: ShaderFont.FieldBytes + KerningBytes + SpineFont.Bytes } kept)
                return null;
            return new FontTables(kept[..ShaderFont.FieldBytes], MemoryMarshal.Cast<byte, uint>(kept.AsSpan(ShaderFont.FieldBytes, KerningBytes)).ToArray(),
                kept[(ShaderFont.FieldBytes + KerningBytes)..]);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>Whole or not at all; without it the next launch makes them again.</summary>
    private static void Write(string path, FontTables made)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            string tmp = $"{path}.{Environment.ProcessId}.tmp";
            using (FileStream file = File.Create(tmp))
            {
                file.Write(made.Field);
                file.Write(MemoryMarshal.AsBytes(made.Kerning.AsSpan()));
                file.Write(made.Strip);
            }
            File.Move(tmp, path, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"font tables: {e.Message}");
        }
    }
}
