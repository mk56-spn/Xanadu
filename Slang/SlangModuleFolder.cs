using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace Xanadu.Slang;

/// <summary>
/// The library prepared for one set of defines: every module's source (<see cref="SlangModules.Prepared"/>) in a folder,
/// and beside it the module built, made when a compile first imports it (<see cref="Need"/>), after what it imports itself.
/// Slang takes a built module over its source, so a compile that finds one unbuilt says the same, only later. Built
/// modules are kept in a store between libraries: an edit builds the module and what imports it, no more.
/// </summary>
internal sealed class SlangModuleFolder
{
    private const string DefinesFile = ".defines", StoredFile = ".stored";

    private readonly string _folder, _salt;
    private readonly string? _store;
    private readonly string[] _defines;
    private readonly ConcurrentDictionary<string, string?> _texts = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, string> _keys = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, Lazy<Task>> _built = new(StringComparer.Ordinal);
    private string? _problem;

    private SlangModuleFolder(string folder, string[] defines, string? store, string salt) =>
        (_folder, _defines, _store, _salt) = (folder, [.. defines.Order(StringComparer.Ordinal)], store, salt);

    public string Folder => _folder;

    /// <summary>Why a module was refused, the first there was; null while every one asked for has been built.</summary>
    public string? Problem => Volatile.Read(ref _problem);

    /// <summary>The library under <paramref name="library"/> in <paramref name="folder"/>, prepared now unless it is there; null when the disk refuses, with the reason.</summary>
    /// <param name="store">Where built modules are kept and taken from between libraries; null keeps none.</param>
    /// <param name="salt">What else a stored module depends on: the compiler's version.</param>
    public static SlangModuleFolder? Open(string library, string folder, string[] defines, out string? problem, string? store = null, string salt = "")
    {
        problem = null;
        var opened = new SlangModuleFolder(folder, defines, store, salt);
        if (Directory.Exists(folder))
            return opened;
        using var _ = Core.Diagnostics.LaunchTrace.Span("prepare shader library modules");
        string staging = $"{folder}.{Guid.NewGuid():N}.building";
        try
        {
            opened.Prepare(library, staging);
            return opened;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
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

    private void Prepare(string library, string staging)
    {
        string[] files = [.. Directory.EnumerateFiles(library, "*.slang", SearchOption.AllDirectories).Order(StringComparer.Ordinal)];
        string[] sources = [.. files.Select(File.ReadAllText)];
        var globals = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (string source in sources)
        {
            string stripped = Regex.Replace(Regex.Replace(source, @"/\*.*?\*/", " ", RegexOptions.Singleline), @"//[^\n]*", "");
            foreach (Match match in SlangModules.GlobalDeclaration().Matches(stripped))
                globals.TryAdd(match.Groups[2].Value, globals.Count);
        }

        string[] names = new string[files.Length];
        Parallel.For(0, files.Length, i =>
        {
            string relative = Path.GetRelativePath(library, files[i]);
            string copy = Path.Combine(staging, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
            string text = SlangModules.Prepared(sources[i], globals);
            File.WriteAllText(copy, text);
            _texts[names[i] = Path.ChangeExtension(relative, null).Replace(Path.DirectorySeparatorChar, '.')] = text;
        });
        File.WriteAllText(Path.Combine(staging, DefinesFile), string.Join(';', _defines));
        File.WriteAllLines(Path.Combine(staging, StoredFile), names.Select(Stored));
        if (Directory.Exists(_folder))
            return; // Another launch had it ready first.
        Directory.Move(staging, _folder);
        Tidy();
    }

    /// <summary>Builds the modules <paramref name="source"/> imports, and theirs, and waits for them.</summary>
    public void Need(string source)
    {
        Task[] imports = [.. SlangModules.Imports(source).Where(name => Text(name) is not null).Select(Built)];
        Task.WaitAll(imports);
    }

    private Task Built(string name) => _built.GetOrAdd(name, _ => new Lazy<Task>(() => Task.Run(() => Build(name)))).Value;

    private async Task Build(string name)
    {
        string target = Source(name) + "-module";
        if (File.Exists(target))
            return;
        await Task.WhenAll(Imports(name).Select(Built)).ConfigureAwait(false);
        try
        {
            string? stored = _store is null ? null : Path.Combine(_store, Stored(name));
            if (stored is not null && File.Exists(stored))
            {
                Place(target, File.ReadAllBytes(stored));
                return;
            }

            // The sources stay after a refusal: a compile reads them, and reports the error as it would the library's.
            if (Problem is not null)
                return;
            List<string> args = [Source(name), "-I", _folder, .. _defines.SelectMany(define => new[] { "-D", define })];
            if (SlangNative.BuildModule(args, out string diagnostics) is not { } module)
            {
                Interlocked.CompareExchange(ref _problem, $"{name}: {SlangModules.FirstError(diagnostics)}", null);
                return;
            }

            Place(target, module);
            if (stored is not null)
            {
                Directory.CreateDirectory(_store!);
                Place(stored, module);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or DllNotFoundException or EntryPointNotFoundException)
        {
            Interlocked.CompareExchange(ref _problem, $"{name}: {exception.Message}", null);
        }
    }

    /// <summary>Written whole under another name first: a compile, or another launch, may be reading it.</summary>
    private static void Place(string path, byte[] module)
    {
        string writing = $"{path}.{Guid.NewGuid():N}";
        File.WriteAllBytes(writing, module);
        File.Move(writing, path, overwrite: true);
    }

    private string Source(string name) => Path.Combine(_folder, name.Replace('.', Path.DirectorySeparatorChar) + ".slang");

    /// <summary>A module's prepared source; null for a name that isn't the library's.</summary>
    private string? Text(string name) => _texts.GetOrAdd(name, _ => File.Exists(Source(name)) ? File.ReadAllText(Source(name)) : null);

    private IEnumerable<string> Imports(string name) => SlangModules.Imports(Text(name)!).Where(import => Text(import) is not null);

    private string Stored(string name) => $"{name}-{Key(name)}.slang-module";

    /// <summary>
    /// What a module means: its text, everything it imports by their own keys, and the defines it names. Others (another
    /// module's bindings, list pointers for one that doesn't import store) leave the stored module as it is.
    /// </summary>
    private string Key(string name) => _keys.GetOrAdd(name, _ =>
    {
        string text = Text(name)!;
        string key = Hash($"{_salt}\n{name}\n{string.Join('\n', Imports(name).Select(Key))}\n{text}");
        string[] relevant = [.. _defines.Where(define => text.Contains(define.Split('=')[0], StringComparison.Ordinal))];
        return relevant.Length > 0 ? Hash($"{key}\n{string.Join(';', relevant)}") : key;
    });

    /// <summary>
    /// Once a library is prepared for a set of defines, the older ones for the same set (the library before an edit) are
    /// deleted, then every stored module none left names.
    /// </summary>
    private void Tidy()
    {
        try
        {
            var used = new HashSet<string>(StringComparer.Ordinal);
            string defines = string.Join(';', _defines);
            foreach (string other in Directory.EnumerateDirectories(Path.GetDirectoryName(_folder)!))
            {
                if (_store is not null && Path.GetFullPath(other) == Path.GetFullPath(_store) || other.EndsWith(".building", StringComparison.Ordinal))
                    continue;
                string definesFile = Path.Combine(other, DefinesFile);
                if (other != _folder && (!File.Exists(definesFile) || File.ReadAllText(definesFile) == defines))
                {
                    Directory.Delete(other, recursive: true);
                    continue;
                }

                if (File.Exists(Path.Combine(other, StoredFile)))
                    used.UnionWith(File.ReadAllLines(Path.Combine(other, StoredFile)));
            }

            if (_store is not null && Directory.Exists(_store))
                foreach (string stored in Directory.EnumerateFiles(_store))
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
}
