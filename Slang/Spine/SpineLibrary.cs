using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace Xanadu.Slang.Spine;

/// <summary>
/// The pure Slang library modules a plan imports (<c>import xanadu.math;</c>), prepared for Slang
/// (Docs/xslang/spine.md §8): every module the imports reach, its arrow bodies lowered (<see cref="SlangArrows"/>),
/// precompiled to <c>.slang-module</c> files into a folder named by their content for <c>-I</c>. Modules shaped for
/// the old stack paradigm (<see cref="Refused"/>) are not imported: the Spine has its own world, scalars and bindings.
/// </summary>
internal static class SpineLibrary
{
    private static readonly ConcurrentDictionary<string, Lazy<Prepared>> PreparedCache = new(StringComparer.Ordinal);
    private static readonly string CompilerVersion =
        typeof(Slangc.NET.SlangCompiler).Assembly.GetName().Version?.ToString() ?? "";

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
            string text = SlangModules.AsGetters(SlangArrows.Lowered(File.ReadAllText(file)));
            sources[module] = text;
            foreach (string next in ImportsOf(text))
                queue.Enqueue((next, module));
        }

        var hash = new StringBuilder();
        hash.Append(CompilerVersion).Append('\n');
        foreach ((string module, string text) in sources)
            hash.Append(module).Append('\n').Append(text).Append('\n');
        string key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(hash.ToString())))[..20];
        string cacheHome = Environment.GetEnvironmentVariable("XDG_CACHE_HOME") is { Length: > 0 } xdg
            ? xdg
            : OperatingSystem.IsWindows()
                ? Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)
                : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".cache");
        string root = Path.Combine(cacheHome, "xanadu", "spine-library");
        string folder = Path.Combine(root, key);
        return PreparedCache.GetOrAdd(folder, _ => new Lazy<Prepared>(() => BuildFolder(root, folder, sources))).Value;
    }

    private static Prepared BuildFolder(string root, string folder, SortedDictionary<string, string> sources)
    {
        if (Directory.Exists(folder))
            return new Prepared(folder, [.. sources.Keys]);

        string store = Path.Combine(root, "store");
        string staging = folder + "." + Guid.NewGuid().ToString("N")[..8];
        try
        {
            foreach ((string module, string text) in sources)
            {
                string path = Path.Combine(staging, module.Replace('.', Path.DirectorySeparatorChar) + ".slang");
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllText(path, text);
            }

            PrecompileWaves(staging, store, sources);

            try
            {
                Directory.Move(staging, folder);
            }
            catch (IOException) when (Directory.Exists(folder))
            {
                Directory.Delete(staging, recursive: true); // another compile wrote the same content first
            }

            return new Prepared(folder, [.. sources.Keys]);
        }
        finally
        {
            try
            {
                if (Directory.Exists(staging))
                    Directory.Delete(staging, recursive: true);
            }
            catch (IOException)
            {
            }
        }
    }

    private static void PrecompileWaves(string staging, string store, SortedDictionary<string, string> sources)
    {
        var depth = new Dictionary<string, int>(StringComparer.Ordinal);
        var visiting = new HashSet<string>(StringComparer.Ordinal);
        int Level(string name)
        {
            if (depth.TryGetValue(name, out int known))
                return known;
            if (!visiting.Add(name))
                return 0;
            int level = 0;
            foreach (string imp in ImportsOf(sources[name]))
                if (sources.ContainsKey(imp))
                    level = Math.Max(level, Level(imp) + 1);
            visiting.Remove(name);
            return depth[name] = level;
        }

        foreach (string name in sources.Keys)
            Level(name);

        var keys = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var wave in depth.GroupBy(p => p.Value).OrderBy(g => g.Key))
        {
            var toBuild = new List<(string Name, string Source, string Target, string Stored)>();
            foreach (string name in wave.Select(p => p.Key).Order(StringComparer.Ordinal))
            {
                string source = Path.Combine(staging, name.Replace('.', Path.DirectorySeparatorChar) + ".slang");
                string target = Path.ChangeExtension(source, ".slang-module");
                string depKeys = string.Join('\n', ImportsOf(sources[name]).Where(sources.ContainsKey).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).Select(i => keys.GetValueOrDefault(i, "")));
                string modKey = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{CompilerVersion}\n{name}\n{depKeys}\n{sources[name]}")))[..24];
                keys[name] = modKey;
                string stored = Path.Combine(store, $"{name}-{modKey}.slang-module");
                if (File.Exists(stored))
                {
                    File.Copy(stored, target, overwrite: true);
                    continue;
                }
                toBuild.Add((name, source, target, stored));
            }

            if (toBuild.Count == 0)
                continue;
            System.Threading.Tasks.Parallel.ForEach(toBuild, item =>
            {
                if (SlangNative.BuildModule([item.Source, "-I", staging], out _) is not { } module)
                    return;
                File.WriteAllBytes(item.Target, module);
                Directory.CreateDirectory(store);
                string writing = item.Stored + "." + Guid.NewGuid().ToString("N")[..8];
                File.WriteAllBytes(writing, module);
                File.Move(writing, item.Stored, overwrite: true);
            });
        }
    }

    /// <summary>The modules a library module imports, by their dotted names.</summary>
    private static List<string> ImportsOf(string text)
    {
        var imports = new List<string>();
        foreach (ReadOnlySpan<char> rawLine in text.AsSpan().EnumerateLines())
        {
            ReadOnlySpan<char> t = rawLine.Trim();
            if (t.StartsWith("__exported ", StringComparison.Ordinal))
                t = t["__exported ".Length..].TrimStart();
            if (t.StartsWith("import ", StringComparison.Ordinal) && t.EndsWith(";"))
                imports.Add(t[7..^1].Trim().ToString());
        }
        return imports;
    }
}
