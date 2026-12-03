using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;

namespace Xanadu.Slang;

/// <summary>
/// The shader library precompiled to <c>.slang-module</c> files, so a compile
/// loads the library ready-checked instead of parsing and checking every module
/// again: most of a fresh compile's time went there. Built once per library
/// version and set of defines into the shader cache, then put first on the
/// include path; Slang takes a <c>.slang-module</c> over the source beside it.
/// <para>
/// Each built module is also kept in a store by what it was built from (its text, what it
/// imports, and the defines when its text reads one), and a build takes from there what it
/// can. So an edit builds only the edited module and those that import it, and another set
/// of defines (the chart's binding moves with an effect's textures) only <c>xanadu.stage</c>,
/// which reads them: the modules that import it are the same bytes either way.
/// </para>
/// </summary>
/// <remarks>
/// Slang never asks whether a module is stale, so the folder is named by a hash of
/// every library file (and the defines baked into <c>xanadu.stage</c>): any edit
/// builds a fresh set. Anything that fails leaves the caller on the plain source.
/// <para>
/// Slang (2026.21–22) can't read back a stored vector or matrix made from several
/// numbers (<c>static const float4 gold = float4(1, 0.84, 0, 1)</c>): an importer
/// that uses one dies with "Generic type/value shouldn't be handled here!". So the
/// copy built from has each such constant as a getter, on the same line so
/// diagnostics keep their places; the library itself stays as written. A mutable
/// global made that way still fails, so the library doesn't declare any.
/// </para>
/// </remarks>
public static partial class SlangModules
{
    [GeneratedRegex(@"public\s+static\s+const\s+((?:colour|(?:float|int|uint|half|bool)[234](?:x[234])?))\s+(\w+)\s*=\s*([^;]+);")]
    private static partial Regex VectorConstant();

    [GeneratedRegex(@"^\s*(?:__exported\s+)?import\s+([\w.]+)\s*;", RegexOptions.Multiline)]
    private static partial Regex Import();

    /// <summary>A stored vector constant as a getter, in the same place on the same lines.</summary>
    public static string AsGetters(string source) =>
        VectorConstant().Replace(source, match =>
            $"public property {match.Groups[1].Value} {match.Groups[2].Value} {{ get {{ return {match.Groups[3].Value}; }} }}");

    /// <summary>
    /// A global's declaration: <c>[Global] public StructuredBuffer&lt;T&gt; name;</c>
    /// (Docs/shader-pipeline.md §0). Its binding is the API's to give.
    /// </summary>
    [GeneratedRegex(@"\[Global\](\s*public\s+StructuredBuffer\s*<[^>]+>\s+(\w+)\s*;)")]
    public static partial Regex GlobalDeclaration();

    /// <summary>The define holding where global <paramref name="name"/> binds, for the stage being compiled.</summary>
    public static string GlobalBindingDefine(string name) => "XANADU_GLOBAL_" + name;

    /// <summary>The define holding the descriptor set the globals bind in.</summary>
    public const string GlobalSetDefine = "XANADU_GLOBAL_SET";

    /// <summary>Each <c>[Global]</c> marker as its canonical binding in set 0 (<see cref="SpirvBindings.GlobalBase"/>), on the same line.</summary>
    public static string WithGlobalBindings(string source, IReadOnlyDictionary<string, int> globals) =>
        GlobalDeclaration().Replace(source, match =>
            $"[[vk::binding({SpirvBindings.GlobalBase + globals[match.Groups[2].Value]}, 0)]]{match.Groups[1].Value}");

    /// <summary>A library module as it is compiled: vector constants as getters, globals bound, BUILD passes' markers and schedules blanked.</summary>
    public static string Prepared(string source, IReadOnlyDictionary<string, int> globals) =>
        WithGlobalBindings(AsGetters(StackLibrary.Prepared(SlangArrows.Lowered(source))), globals);

    /// <summary>
    /// Builds every module under <paramref name="library"/> into <paramref name="folder"/>, each
    /// after the ones it imports, beside its prepared source (<see cref="Prepared"/>). When Slang
    /// refuses one, the reason, and the folder holds the sources from there on; null only when
    /// the disk refuses.
    /// </summary>
    /// <param name="store">Where built modules are kept and taken from between builds; null builds every one.</param>
    /// <param name="salt">What else a stored module depends on: the compiler's version.</param>
    public static string? Build(string library, string folder, string[] defines, out string? problem, string? store = null, string salt = "")
    {
        using var _ = Xanadu.Core.Diagnostics.LaunchTrace.Span("precompile shader library modules");
        problem = null;
        string staging = folder + ".building";
        try
        {
            if (Directory.Exists(staging))
                Directory.Delete(staging, recursive: true);
            string[] files = [.. Directory.EnumerateFiles(library, "*.slang", SearchOption.AllDirectories).Order(StringComparer.Ordinal)];
            var globalIndices = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (string file in files)
            {
                string stripped = Regex.Replace(Regex.Replace(File.ReadAllText(file), @"/\*.*?\*/", " ", RegexOptions.Singleline), @"//[^\n]*", "");
                foreach (Match match in GlobalDeclaration().Matches(stripped))
                    globalIndices.TryAdd(match.Groups[2].Value, globalIndices.Count);
            }

            var modules = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (string file in files)
            {
                string relative = Path.GetRelativePath(library, file);
                string name = Path.ChangeExtension(relative, null).Replace(Path.DirectorySeparatorChar, '.');
                string text = Prepared(File.ReadAllText(file), globalIndices);
                string copy = Path.Combine(staging, relative);
                Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
                File.WriteAllText(copy, text);
                modules[name] = text;
            }

            string[] sorted = [.. defines.Order(StringComparer.Ordinal)];
            var keys = new Dictionary<string, string>(StringComparer.Ordinal);
            var kept = new List<string>();
            foreach (List<string> wave in Waves(modules))
            {
                var toBuild = new List<(string Name, string Source, string Target, string? Stored)>();
                foreach (string name in wave)
                {
                    string source = Path.Combine(staging, name.Replace('.', Path.DirectorySeparatorChar) + ".slang");
                    string target = Path.ChangeExtension(source, ".slang-module");
                    // What the module means: its text and everything it imports, by their own keys.
                    string text = modules[name];
                    keys[name] = Hash($"{salt}\n{name}\n{string.Join('\n', Imports(modules, name).Select(import => keys.GetValueOrDefault(import, "")))}\n{text}");
                    // Only the defines this module actually names affect its bytes: unrelated defines (another module's
                    // global bindings, or list pointers for modules that don't import store) keep the same stored module.
                    string[] relevant = [.. sorted.Where(define => text.Contains(define.Split('=')[0], StringComparison.Ordinal))];
                    string built = relevant.Length > 0 ? Hash($"{keys[name]}\n{string.Join(';', relevant)}") : keys[name];
                    keys[name] = built;
                    string? stored = store is null ? null : Path.Combine(store, $"{name}-{built}.slang-module");
                    if (stored is not null)
                        kept.Add(Path.GetFileName(stored));
                    if (stored is not null && File.Exists(stored))
                    {
                        File.Copy(stored, target, overwrite: true);
                        continue;
                    }

                    toBuild.Add((name, source, target, stored));
                }

                if (toBuild.Count == 0)
                    continue;
                string? waveProblem = null;
                System.Threading.Tasks.Parallel.ForEach(toBuild, item =>
                {
                    if (Volatile.Read(ref waveProblem) is not null)
                        return;
                    var args = new List<string> { item.Source, "-I", staging };
                    foreach (string define in defines)
                    {
                        args.Add("-D");
                        args.Add(define);
                    }

                    if (SlangNative.BuildModule(args, out string diagnostics) is not { } module)
                    {
                        Interlocked.CompareExchange(ref waveProblem, $"{item.Name}: {FirstError(diagnostics)}", null);
                        return;
                    }

                    File.WriteAllBytes(item.Target, module);
                    if (item.Stored is not null)
                    {
                        // Written whole under another name first: two launches may build the same module at once.
                        Directory.CreateDirectory(store!);
                        string writing = item.Stored + "." + Guid.NewGuid().ToString("N");
                        File.WriteAllBytes(writing, module);
                        File.Move(writing, item.Stored, overwrite: true);
                    }
                });
                if (waveProblem is not null)
                {
                    // The prepared sources stay: a compile reads them (and reports the error) as it would the library's.
                    problem = waveProblem;
                    break;
                }
            }

            if (Directory.Exists(folder))
                Directory.Delete(folder, recursive: true);
            File.WriteAllText(Path.Combine(staging, DefinesFile), string.Join(';', sorted));
            File.WriteAllLines(Path.Combine(staging, StoredFile), kept);
            Directory.Move(staging, folder);
            Tidy(folder, string.Join(';', sorted), store);
            return folder;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or DllNotFoundException or EntryPointNotFoundException)
        {
            problem = exception.Message;
            return null;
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

    private const string DefinesFile = ".defines", StoredFile = ".stored";

    /// <summary>
    /// Once a library is built for a set of defines, the older builds for the same set (the library before an edit) are
    /// deleted, then every stored module no build left uses.
    /// </summary>
    private static void Tidy(string folder, string defines, string? store)
    {
        try
        {
            var used = new HashSet<string>(StringComparer.Ordinal);
            foreach (string other in Directory.EnumerateDirectories(Path.GetDirectoryName(folder)!))
            {
                if (store is not null && Path.GetFullPath(other) == Path.GetFullPath(store) || other.EndsWith(".building", StringComparison.Ordinal))
                    continue;
                string definesFile = Path.Combine(other, DefinesFile);
                bool older = other != folder && (!File.Exists(definesFile) || File.ReadAllText(definesFile) == defines);
                if (older)
                {
                    Directory.Delete(other, recursive: true);
                    continue;
                }
                if (File.Exists(Path.Combine(other, StoredFile)))
                    used.UnionWith(File.ReadAllLines(Path.Combine(other, StoredFile)));
            }
            if (store is not null && Directory.Exists(store))
                foreach (string stored in Directory.EnumerateFiles(store))
                    if (!used.Contains(Path.GetFileName(stored)))
                        File.Delete(stored);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Another launch tidying, or still reading one: what is left goes next time.
        }
    }

    private static string Hash(string text) =>
        Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(text)))[..24];

    /// <summary>The library modules one imports, in name order.</summary>
    private static IEnumerable<string> Imports(Dictionary<string, string> modules, string name) =>
        Import().Matches(modules[name]).Select(import => import.Groups[1].Value)
            .Where(modules.ContainsKey).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal);

    /// <summary>The modules grouped into dependency waves: every module in a wave imports only modules from earlier waves.</summary>
    private static List<List<string>> Waves(Dictionary<string, string> modules)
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
            foreach (string import in Imports(modules, name))
                level = Math.Max(level, Level(import) + 1);
            visiting.Remove(name);
            return depth[name] = level;
        }

        foreach (string name in modules.Keys.Order(StringComparer.Ordinal))
            Level(name);
        return [.. depth.GroupBy(pair => pair.Value).OrderBy(group => group.Key).Select(group => group.Select(pair => pair.Key).Order(StringComparer.Ordinal).ToList())];
    }

    private static string FirstError(string diagnostics)
    {
        string[] lines = diagnostics.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return lines.FirstOrDefault(line => line.Contains("error", StringComparison.Ordinal)) ?? lines.FirstOrDefault() ?? "Slang refused it";
    }
}
