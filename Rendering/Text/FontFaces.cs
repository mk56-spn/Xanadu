using System.Collections.Generic;
using System.IO;
using FreeTypeSharp;
using Xanadu.Core.Storage;
using static FreeTypeSharp.FT;

namespace Xanadu.Rendering.Text;

/// <summary>
/// Our font files as faces to draw with, on a FreeType of their own: FreeType's and HarfBuzz's objects are for one thread
/// at a time, so each thread that draws glyphs makes its own set (a few milliseconds).
/// </summary>
internal sealed unsafe class FontFaces : IDisposable
{
    /// <summary>The bytes of the two files everything is set in, read once.</summary>
    public static readonly Lazy<byte[]> Sans = new(() => File.ReadAllBytes(GamePaths.Full("Assets/Fonts/SourceSans3-Variable.ttf")));
    public static readonly Lazy<byte[]> Mono = new(() => File.ReadAllBytes(GamePaths.Full("Assets/Fonts/JetBrainsMono-Regular.ttf")));

    /// <summary>Tried in order for characters the main faces lack: symbols, then emoji (drawn in one colour), then a system CJK font (<see cref="SystemCjkPaths"/>), then JetBrains Mono.</summary>
    private static readonly string[] FallbackPaths =
    [
        "Assets/Fonts/NotoSansSymbols2-Regular.ttf",
        "Assets/Fonts/NotoSansSymbols-Variable.ttf",
        "Assets/Fonts/NotoEmoji-Regular.ttf",
    ];

    /// <summary>
    /// A system CJK font, tried after the bundled fallbacks: the first of these
    /// that exists (Linux, then Windows). None is bundled yet, so a machine with
    /// none of them draws CJK as missing boxes. For a .ttc the first face is used.
    /// </summary>
    private static readonly string[] SystemCjkPaths =
    [
        "/usr/share/fonts/google-noto-sans-cjk-fonts/NotoSansCJK-Regular.ttc",
        "/usr/share/fonts/opentype/noto/NotoSansCJK-Regular.ttc",
        "/usr/share/fonts/noto-cjk/NotoSansCJK-Regular.ttc",
        "/usr/share/fonts/google-droid-sans-fonts/DroidSansFallbackFull.ttf",
        "/usr/share/fonts/truetype/droid/DroidSansFallbackFull.ttf",
        @"C:\Windows\Fonts\YuGothR.ttc",
        @"C:\Windows\Fonts\msgothic.ttc",
    ];

    private readonly FT_LibraryRec_* _library;
    private readonly FontFace[] _primary;
    private readonly List<Lazy<FontFace>> _fallbacks = [];

    public FontFace this[FontKind kind] => _primary[(int)kind];

    public FontFaces()
    {
        FT_LibraryRec_* library;
        if (FT_Init_FreeType(&library) != 0)
            throw new InvalidOperationException("FreeType did not start.");
        _library = library;
        _primary =
        [
            new(library, Sans.Value, 0, "Source Sans 3", weight: 400),
            new(library, Sans.Value, 1, "Source Sans 3 Bold", weight: 700),
            new(library, Mono.Value, 2, "JetBrains Mono"),
            new(library, Sans.Value, 3, "Source Sans 3 Light", weight: 300),
            new(library, Sans.Value, 4, "Source Sans 3 Semibold", weight: 600),
        ];
        foreach (string path in FallbackPaths)
            Fallback(GamePaths.Full(path), weight: 400);
        if (Array.Find(SystemCjkPaths, File.Exists) is { } cjk)
            Fallback(cjk, weight: null);

        // Mono last: it has the box-drawing lines (┃ └) the others lack.
        Lazy<FontFace>[] chain = [.. _fallbacks, new Lazy<FontFace>(() => _primary[(int)FontKind.Mono])];
        foreach (FontFace face in _primary)
            face.Fallbacks = chain;
    }

    private void Fallback(string path, float? weight)
    {
        int id = _primary.Length + _fallbacks.Count;
        _fallbacks.Add(new Lazy<FontFace>(() => new FontFace(_library, File.ReadAllBytes(path), id, Path.GetFileNameWithoutExtension(path), weight)));
    }

    public void Dispose()
    {
        foreach (FontFace face in _primary)
            face.Dispose();
        foreach (Lazy<FontFace> fallback in _fallbacks)
            if (fallback.IsValueCreated)
                fallback.Value.Dispose();
        FT_Done_FreeType(_library);
    }
}
