using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

namespace Xanadu.Slang.Spine;

/// <summary>
/// A plan's Slang modules (Docs/xslang/spine.md §9.6), each precompiled once into a store by its content: the runtime,
/// every unit (<see cref="SpineUnits"/>), the tools and the link. A module's name carries its key (a hash of its text,
/// which imports its dependencies by their own keyed names, and the library's), so an edit makes new modules for its
/// unit and the units that use it, and every other module, and every entry compiled against it, is found again.
/// </summary>
internal sealed class SpineUnitModules
{
    private static readonly string CompilerVersion =
        typeof(Slangc.NET.SlangCompiler).Assembly.GetName().Version?.ToString() ?? "";

    private static readonly ConcurrentDictionary<string, Lazy<bool>> Building = new(StringComparer.Ordinal);
    private static int _tidied;

    /// <summary>The modules' names, in the order they are built: each after every module it imports.</summary>
    private readonly List<(string Name, string Text, int Level)> _modules = [];

    public SpineUnitModules(string libraryKey) => LibraryKey = libraryKey;

    /// <summary>The library's folder name, a hash of every library module the plan reaches (<see cref="SpineLibrary"/>).</summary>
    public string LibraryKey { get; }

    /// <summary>Adds a module, named <paramref name="prefix"/> and its key, built after the <paramref name="level"/>-1 ones it imports.</summary>
    public string Add(string prefix, string text, int level)
    {
        string key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{CompilerVersion}\n{LibraryKey}\n{text}")))[..20].ToLowerInvariant();
        string name = $"{prefix}_{key}";
        if (!_modules.Any(m => m.Name == name))
            _modules.Add((name, text, level));
        return name;
    }

    /// <summary>Where the modules are kept: beside the shader cache, else in the temp folder.</summary>
    public static string Store => SlangShaders.CacheFolder is { } root
        ? Path.Combine(root, "_spine_units")
        : Path.Combine(Path.GetTempPath(), "xanadu-spine-units");

    /// <summary>Builds every module the store doesn't hold yet, a level at a time, the modules of one level at once.</summary>
    public void Build(string? library)
    {
        string store = Store;
        Directory.CreateDirectory(store);
        if (Interlocked.Exchange(ref _tidied, 1) == 0)
            System.Threading.Tasks.Task.Run(() => Tidy(store));
        foreach (IGrouping<int, (string Name, string Text, int Level)> level in _modules.GroupBy(m => m.Level).OrderBy(g => g.Key))
        {
            var items = level.ToList();
            string? problem = null;
            System.Threading.Tasks.Parallel.ForEach(items, m =>
            {
                try
                {
                    // By where it goes: a process may compile into more than one store (the tests do).
                    Building.GetOrAdd(Path.Combine(store, m.Name), _ => new Lazy<bool>(() => BuildOne(store, library, m.Name, m.Text))).Value.ToString();
                }
                catch (Exception e)
                {
                    Building.TryRemove(Path.Combine(store, m.Name), out _);
                    Interlocked.CompareExchange(ref problem, e.Message, null);
                }
            });
            if (problem is not null)
                throw new Exception(problem);
        }
    }

    private static bool BuildOne(string store, string? library, string name, string text)
    {
        string target = Path.Combine(store, name + ".slang-module");
        long probe = System.Diagnostics.Stopwatch.GetTimestamp();
        try {
        if (File.Exists(target))
        {
            try { File.SetLastWriteTimeUtc(target, DateTime.UtcNow); }
            catch (IOException) { }
            return true;
        }

        // The source is named as the module (Slang names a module by its file), in a folder of its own.
        string staging = Path.Combine(store, ".staging-" + Guid.NewGuid().ToString("N")[..12]);
        Directory.CreateDirectory(staging);
        try
        {
            string source = Path.Combine(staging, name + ".slang");
            File.WriteAllText(source, text);
            List<string> args = [source, "-I", store];
            if (library is not null)
                args.AddRange(["-I", library]);
            if (SlangNative.BuildModule(args, out string diagnostics) is not { } module)
                throw new Exception(diagnostics is { Length: > 0 } ? diagnostics : $"Slang refused module {name}");
            // Written whole under another name first: two launches may build the same module at once.
            string writing = target + "." + Guid.NewGuid().ToString("N")[..8];
            File.WriteAllBytes(writing, module);
            File.Move(writing, target, overwrite: true);
            return true;
        }
        finally
        {
            try { Directory.Delete(staging, recursive: true); }
            catch (IOException) { }
        }
        } finally { SpineProbe.Note($"module {name}: {System.Diagnostics.Stopwatch.GetElapsedTime(probe).TotalMilliseconds:F0} ms"); }
    }

    /// <summary>Deletes the modules no compile has used for a week, and staging folders a crash left.</summary>
    private static void Tidy(string store)
    {
        try
        {
            DateTime old = DateTime.UtcNow.AddDays(-7);
            foreach (FileInfo file in new DirectoryInfo(store).EnumerateFiles("*.slang-module"))
                if (file.LastWriteTimeUtc < old)
                    file.Delete();
            foreach (DirectoryInfo dir in new DirectoryInfo(store).EnumerateDirectories(".staging-*"))
                if (dir.LastWriteTimeUtc < DateTime.UtcNow.AddHours(-1))
                    dir.Delete(recursive: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
    }
}
