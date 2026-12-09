using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using XSlang;
using XSlang.Compiler;

namespace Xanadu.Slang.Spine;

/// <summary>
/// Resolves <c>use &lt;module&gt;;</c> live-library imports transitively from search directories
/// (e.g. <c>Assets/Shaders/Spine</c>) and compiles the full module closure into a <see cref="SpinePlan"/>.
/// </summary>
public static class SpineModules
{
    public static SpinePlan CompileWithImports(
        IEnumerable<(string Label, string Text)> entryFiles,
        params string[] searchDirectories) =>
        CompileWithImports(entryFiles, searchDirectories, instrumentation: null);

    public static SpinePlan CompileWithImports(
        IEnumerable<(string Label, string Text)> entryFiles,
        string[] searchDirectories,
        SpineInstrumentation? instrumentation)
    {
        List<(string Label, string Text)> resolved = ResolveImports(entryFiles, searchDirectories);
        return SpineBackend.Compile(resolved, instrumentation);
    }

    public static List<(string Label, string Text)> ResolveImports(
        IEnumerable<(string Label, string Text)> entryFiles,
        params string[] searchDirectories)
    {
        var entries = entryFiles.ToList();
        // The entries' own modules count as loaded: one an entry uses is the entry's text (an edit), not the disk's.
        var loadedModules = new HashSet<string>(
            entries.SelectMany(entry => Parser.ParseFile(entry.Label, entry.Text).Items.OfType<ModuleItem>()).Select(m => m.Name),
            StringComparer.Ordinal);
        var orderedImports = new List<(string Label, string Text)>();
        var queue = new Queue<(string Label, string Text)>(entries);

        while (queue.Count > 0)
        {
            (string label, string text) = queue.Dequeue();
            XsFile parsed = Parser.ParseFile(label, text);
            foreach (ImportItem imp in parsed.Items.OfType<ImportItem>())
            {
                if (!loadedModules.Add(imp.Module))
                    continue;
                string? path = FindModuleFile(imp.Module, searchDirectories);
                if (path is null)
                    throw new FileNotFoundException($"XSlang module '{imp.Module}' not found in search directories.", imp.Module);
                string modText = File.ReadAllText(path);
                var modFile = (Path.GetFileName(path), modText);
                orderedImports.Add(modFile);
                queue.Enqueue(modFile);
            }
        }

        // Imported modules come first so their components/helpers are visible to consumers.
        orderedImports.AddRange(entries);
        return orderedImports;
    }

    /// <summary>
    /// The files module file <paramref name="entryPath"/> is made of: itself, then every module it <c>use</c>s, theirs
    /// too, each once, as found in <paramref name="searchDirectories"/>. A use not found is left out (the compile says so).
    /// </summary>
    public static List<string> Closure(string entryPath, params string[] searchDirectories)
    {
        var files = new List<string> { Path.GetFullPath(entryPath) };
        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < files.Count; i++)
        {
            XsFile parsed = Parser.ParseFile(Path.GetFileName(files[i]), File.ReadAllText(files[i]));
            foreach (ImportItem imp in parsed.Items.OfType<ImportItem>())
            {
                if (!seen.Add(imp.Module) || FindModuleFile(imp.Module, searchDirectories) is not { } path)
                    continue;
                string full = Path.GetFullPath(path);
                if (!files.Contains(full))
                    files.Add(full);
            }
        }

        return files;
    }

    private static string? FindModuleFile(string moduleName, string[] searchDirectories)
    {
        string rel = moduleName.Replace('.', Path.DirectorySeparatorChar);
        string? fragRel = moduleName.EndsWith(".frag", StringComparison.Ordinal)
            ? moduleName[..^5].Replace('.', Path.DirectorySeparatorChar)
            : null;
        foreach (string dir in searchDirectories)
        {
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir))
                continue;
            string[] candidates =
            [
                Path.Combine(dir, rel + ".xs"),
                Path.Combine(dir, "Systems", rel + ".xs"),
                Path.Combine(dir, "Fragments", rel + ".xs"),
                Path.Combine(dir, "Fragments", rel + ".frag.xs"),
                ..(fragRel is not null ? [Path.Combine(dir, "Fragments", fragRel + ".frag.xs")] : Array.Empty<string>()),
                Path.Combine(dir, rel, "mod.xs"),
            ];
            foreach (string path in candidates)
            {
                if (File.Exists(path))
                    return path;
            }
        }
        return null;
    }
}
