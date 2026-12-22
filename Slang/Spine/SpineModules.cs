using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using XSlang;
using XSlang.Compiler;

namespace Xanadu.Slang.Spine;

/// <summary>
/// Resolves <c>use &lt;module&gt;;</c> (<c>using</c> in frame lists) live-library imports transitively from search directories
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
        SpineInstrumentation? instrumentation,
        bool guardLoops = false,
        bool fuse = false)
    {
        List<(string Label, string Text)> entries = [.. entryFiles];
        using var owned = SlangCache.Owned("spine@" + Named(entries[0]));
        (List<(string Label, string Text)> resolved, IReadOnlyList<PackageManifest> packages) = ResolveProgram(entries, searchDirectories);
        return SpineBackend.Compile(resolved, instrumentation, guardLoops, fuse, packages);
    }

    /// <summary>
    /// The frame-list world whose entry module is <paramref name="module"/> (Docs/xslang/frame-lists.md §6), with every module it
    /// uses, from <paramref name="root"/>.
    /// </summary>
    public static SpinePlan CompileFrames(string module, string root)
    {
        if (FindModuleFile(module, [root]) is not { } path)
            throw new FileNotFoundException($"XSlang module '{module}' not found in {root}.", module);
        (string Label, string Text) entry = (module.Replace('.', '/') + ".xs", File.ReadAllText(path));
        using var owned = SlangCache.Owned("spine@" + module);
        return SpineBackend.CompileFrames(ResolveImports([entry], root));
    }

    /// <summary>What a program goes by: its first file's module, or the one module a line of <c>use</c> runs, or the file's label.</summary>
    private static string Named((string Label, string Text) entry)
    {
        (List<string> modules, List<string> imports) = ScanHeader(entry.Text);
        return modules.FirstOrDefault() ?? (imports.Count == 1 ? imports[0] : entry.Label);
    }

    public static List<(string Label, string Text)> ResolveImports(
        IEnumerable<(string Label, string Text)> entryFiles,
        params string[] searchDirectories) => ResolveProgram(entryFiles, searchDirectories).Files;

    /// <summary>The resolved files (imports first, then the entries) and the package manifests found under the search folders.</summary>
    public static (List<(string Label, string Text)> Files, IReadOnlyList<PackageManifest> Packages) ResolveProgram(
        IEnumerable<(string Label, string Text)> entryFiles,
        params string[] searchDirectories)
    {
        var entries = entryFiles.ToList();
        var loadedModules = new HashSet<string>(StringComparer.Ordinal);
        foreach ((_, string text) in entries)
        {
            (List<string> mods, _) = ScanHeader(text);
            loadedModules.UnionWith(mods);
        }

        var orderedImports = new List<(string Label, string Text)>();
        var queue = new Queue<(string Label, string Text)>(entries);

        while (queue.Count > 0)
        {
            (_, string text) = queue.Dequeue();
            (_, List<string> imports) = ScanHeader(text);
            foreach (string imp in imports)
            {
                if (!loadedModules.Add(imp))
                    continue;
                string? path = FindModuleFile(imp, searchDirectories);
                if (path is null)
                    throw new FileNotFoundException($"XSlang module '{imp}' not found in search directories.", imp);
                string modText = File.ReadAllText(path);
                // Labelled by its path under the search directory, as the IDE labels a stack's files: its problems say which.
                var modFile = (imp.Replace('.', '/') + ".xs", modText);
                orderedImports.Add(modFile);
                queue.Enqueue(modFile);
            }
        }

        // Imported modules come first so their components/helpers are visible to consumers.
        orderedImports.AddRange(entries);
        return (orderedImports, SpinePackages.Load(searchDirectories));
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
            (_, List<string> imports) = ScanHeader(File.ReadAllText(files[i]));
            foreach (string imp in imports)
            {
                if (!seen.Add(imp) || FindModuleFile(imp, searchDirectories) is not { } path)
                    continue;
                string full = Path.GetFullPath(path);
                if (!files.Contains(full))
                    files.Add(full);
            }
        }

        return files;
    }

    /// <summary>Lightweight top-level scan for <c>module a.b;</c> and <c>use a.b;</c> or <c>using a.b;</c>, avoiding a full lex/parse pass.</summary>
    internal static (List<string> Modules, List<string> Imports) ScanHeader(string text)
    {
        List<string> modules = [], imports = [];
        foreach (HeaderName name in ScanNames(text))
            (name.Module ? modules : imports).Add(text.Substring(name.Start, name.Length));
        return (modules, imports);
    }

    /// <summary>Where a top-level <c>module</c> or <c>use</c> line's dotted name sits in its text.</summary>
    internal readonly record struct HeaderName(bool Module, int Start, int Length);

    /// <summary>Every top-level <c>module a.b;</c> and <c>use a.b [as c];</c> or <c>using a.b [as c];</c> name, where it is in <paramref name="text"/>.</summary>
    internal static List<HeaderName> ScanNames(string text)
    {
        List<HeaderName> names = [];
        int i = 0, n = text.Length, braceDepth = 0;
        while (i < n)
        {
            char c = text[i];
            if (char.IsWhiteSpace(c)) { i++; continue; }
            if (c == '/' && i + 1 < n && text[i + 1] == '/') { while (i < n && text[i] != '\n') i++; continue; }
            if (c == '/' && i + 1 < n && text[i + 1] == '*')
            {
                int close = text.IndexOf("*/", i + 2, StringComparison.Ordinal);
                i = close < 0 ? n : close + 2;
                continue;
            }
            if (c is '"' or '\'')
            {
                i++;
                while (i < n && text[i] != c)
                    i += text[i] == '\\' ? 2 : 1;
                i = Math.Min(n, i + 1);
                continue;
            }
            if (c == '{') { braceDepth++; i++; continue; }
            if (c == '}') { if (braceDepth > 0) braceDepth--; i++; continue; }

            if (braceDepth == 0 && (char.IsLetter(c) || c == '_'))
            {
                int start = i;
                while (i < n && (char.IsLetterOrDigit(text[i]) || text[i] == '_')) i++;
                ReadOnlySpan<char> word = text.AsSpan(start, i - start);
                if (word.SequenceEqual("module") || word.SequenceEqual("use") || word.SequenceEqual("using"))
                {
                    bool isMod = word.Length == 6;
                    if (ReadDottedName(text, ref i, out int at, allowAlias: !isMod) is { } dotted)
                        names.Add(new HeaderName(isMod, at, dotted.Length));
                }
                continue;
            }

            i++;
        }

        return names;
    }

    private static string? ReadDottedName(string text, ref int i, out int start, bool allowAlias = false)
    {
        int n = text.Length;
        while (i < n && char.IsWhiteSpace(text[i])) i++;
        start = i;
        if (i >= n || !(char.IsLetter(text[i]) || text[i] == '_'))
            return null;
        while (i < n && (char.IsLetterOrDigit(text[i]) || text[i] is '_' or '.')) i++;
        string name = text[start..i];
        while (i < n && char.IsWhiteSpace(text[i])) i++;
        if (allowAlias && i + 2 <= n && text.AsSpan(i).StartsWith("as") && (i + 2 == n || !char.IsLetterOrDigit(text[i + 2]) && text[i + 2] != '_'))
        {
            i += 2;
            while (i < n && char.IsWhiteSpace(text[i])) i++;
            if (i >= n || !(char.IsLetter(text[i]) || text[i] == '_'))
                return null;
            while (i < n && (char.IsLetterOrDigit(text[i]) || text[i] == '_')) i++;
            while (i < n && char.IsWhiteSpace(text[i])) i++;
        }
        if (i < n && text[i] == ';')
        {
            i++;
            return name;
        }
        return null;
    }

    /// <summary>A module's file: its name is its path under a search directory (<c>game.swarm.hud</c> is <c>game/swarm/hud.xs</c>).</summary>
    internal static string? FindModuleFile(string moduleName, string[] searchDirectories)
    {
        string rel = moduleName.Replace('.', Path.DirectorySeparatorChar) + ".xs";
        foreach (string dir in searchDirectories)
        {
            if (string.IsNullOrEmpty(dir))
                continue;
            string path = Path.Combine(dir, rel);
            if (File.Exists(path))
                return path;
        }
        return null;
    }
}
