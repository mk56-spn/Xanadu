using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace Xanadu.Slang.Spine;

/// <summary>
/// The pure Slang library modules a plan imports (<c>import xanadu.math;</c>), prepared for Slang
/// (Docs/xslang/spine.md §8): every module the imports reach, its arrow bodies lowered (<see cref="SlangArrows"/>),
/// written into a folder named by their content for <c>-I</c>. Modules shaped for the old stack paradigm
/// (<see cref="Refused"/>) are not imported: the Spine has its own world, scalars and bindings.
/// </summary>
internal static class SpineLibrary
{
    /// <summary>Modules the Spine never imports, and why.</summary>
    private static readonly Dictionary<string, string> Refused = new(StringComparer.Ordinal)
    {
        ["xanadu.stage"] = "declares the old stage's bindings and globals (time, frame, itemTexture)",
        ["xanadu.store"] = "is the old stack's lists, resources and blocks",
        ["xanadu.sort"] = "is old-stack passes ([Pass]); a Spine system sorts in its own body",
        ["xanadu.bvh"] = "is old-stack passes ([Pass]) over a block; a Spine system builds its own",
        ["xanadu.text"] = "reads the old host's [Global] font buffers; Spine text is the canvas's glyph pages",
    };

    /// <summary>
    /// The binding-free module holding the pixel and the clock (<c>time</c>, <c>dt</c>, <c>shading</c>): a plan whose
    /// imports reach it reads the clock through it, so the ABI sets it on entry instead of declaring its own.
    /// </summary>
    public const string Ambient = "xanadu.pixel";

    /// <summary>The library a plan's imports reach: the folder to pass Slang with <c>-I</c> (null when it imports
    /// nothing) and the modules in it.</summary>
    public readonly record struct Prepared(string? Folder, IReadOnlyCollection<string> Modules)
    {
        public bool HasAmbient => Modules.Contains(Ambient);
    }

    public static Prepared Prepare(string? libraryPath, IReadOnlyList<string> imports)
    {
        if (imports.Count == 0)
            return new Prepared(null, []);
        if (libraryPath is null || !Directory.Exists(libraryPath))
            throw new InvalidOperationException($"Spine: import {imports[0]} needs the shader library (SpineBackend.LibraryPath)");

        var sources = new SortedDictionary<string, string>(StringComparer.Ordinal);
        var queue = new Queue<(string Module, string By)>(imports.Select(i => (i, "the plan")));
        while (queue.Count > 0)
        {
            (string module, string by) = queue.Dequeue();
            if (sources.ContainsKey(module))
                continue;
            if (Refused.TryGetValue(module, out string? why))
                throw new InvalidOperationException($"Spine: {by} imports {module}, which {why}; split the pure functions it needs into a module of their own");
            string file = Path.Combine(libraryPath, module.Replace('.', Path.DirectorySeparatorChar) + ".slang");
            if (!File.Exists(file))
                throw new InvalidOperationException($"Spine: {by} imports {module}, which isn't in the shader library ({file})");
            string text = SlangArrows.Lowered(File.ReadAllText(file));
            sources[module] = text;
            foreach (string next in ImportsOf(text))
                queue.Enqueue((next, module));
        }

        var hash = new StringBuilder();
        foreach ((string module, string text) in sources)
            hash.Append(module).Append('\n').Append(text).Append('\n');
        string key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(hash.ToString())))[..20];
        string folder = Path.Combine(Path.GetTempPath(), "xanadu-spine-library", key);
        if (Directory.Exists(folder))
            return new Prepared(folder, sources.Keys);

        string staging = folder + "." + Guid.NewGuid().ToString("N")[..8];
        foreach ((string module, string text) in sources)
        {
            string path = Path.Combine(staging, module.Replace('.', Path.DirectorySeparatorChar) + ".slang");
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, text);
        }

        try
        {
            Directory.Move(staging, folder);
        }
        catch (IOException) when (Directory.Exists(folder))
        {
            Directory.Delete(staging, recursive: true); // another compile wrote the same content first
        }

        return new Prepared(folder, sources.Keys);
    }

    /// <summary>The modules a library module imports, by their dotted names.</summary>
    private static IEnumerable<string> ImportsOf(string text)
    {
        foreach (string line in text.Split('\n'))
        {
            string t = line.Trim();
            if (t.StartsWith("__exported ", StringComparison.Ordinal))
                t = t["__exported ".Length..].TrimStart();
            if (t.StartsWith("import ", StringComparison.Ordinal) && t.EndsWith(';'))
                yield return t[7..^1].Trim();
        }
    }
}
