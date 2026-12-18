using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;

namespace Xanadu.Slang;

/// <summary>
/// Compiles kept on disk under <see cref="SlangShaders.CacheFolder"/>, each by a hash of the Slang version, the library, the
/// flags it was compiled with and its source, so editing any of them compiles it again. An entry is one file: its SPIR-V,
/// then the part of its reflection the host reads (the parameters), so a hit is one read and a small parse.
/// </summary>
/// <remarks>
/// Entries sit in a folder per effect (<see cref="Owned"/>): each compile of it lists the entries it used, and when one
/// finishes the folder keeps what the last <see cref="KeptVersions"/> compiles used and deletes the rest, so an edited
/// stack's old stages go as its new ones come and the cache stays the size of what is in use.
/// </remarks>
internal static class SlangCache
{
    /// <summary>Compiles of one effect whose entries are kept: the shipped stack, the editor's variants and recent edits. Set to <see cref="int.MaxValue"/> to keep every entry without tidying (e.g. test caches sharing names like "test" or "xs").</summary>
    internal static int KeptVersions = 8;

    private const string Entry = ".bin", Plain = ".spv", Manifest = ".keys", Loose = "_loose";

    internal sealed class Owner(string folder)
    {
        public string Folder { get; } = folder;
        public HashSet<string> Keys { get; } = [];
        public bool Dirty;
    }

    private static readonly AsyncLocal<Owner?> Current = new();
    private static readonly Dictionary<string, int> Running = [];
    private static string? _libraryHash;

    /// <summary>One hash over every module in the library, so editing one invalidates everything that may import it.</summary>
    public static string LibraryHash => _libraryHash ??= HashLibrary();

    /// <summary>Takes the library's hash again on next use: a library file changed.</summary>
    public static void Forget() => _libraryHash = null;

    /// <summary>
    /// Files what is compiled until the returned scope ends (on this thread and the tasks it starts) under
    /// <paramref name="effect"/>, and tidies its folder after; inside another effect's scope it changes nothing.
    /// </summary>
    public static Scope Owned(string effect)
    {
        if (Current.Value is not null || SlangShaders.CacheFolder is not { } root)
            return default;
        var owner = new Owner(System.IO.Path.Combine(root, Safe(effect)));
        lock (Running)
            Running[owner.Folder] = Running.GetValueOrDefault(owner.Folder) + 1;
        Current.Value = owner;
        return new Scope(owner);
    }

    /// <summary>Where one compile is kept; null without a cache folder.</summary>
    public static string? Path(string source, string entry, string stage, int samplerSpace, int uniformSpace, bool bindGlobals, string[] defines, string? optimisation = null) =>
        File(Key(source, $"{entry}|{stage}|{samplerSpace}|{uniformSpace}|{bindGlobals}|{string.Join(';', defines)}", optimisation ?? Optimisation), Entry);

    /// <summary>Where a module entry's bare SPIR-V is kept (<see cref="SlangShaders.Compile"/>); null without a cache folder.</summary>
    public static string? PlainPath(string source, string flags, string? optimisation = null) => File(Key(source, $"plain|{flags}", optimisation ?? Optimisation), Plain);

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, Lazy<CompiledShader>> InFlight = new(StringComparer.Ordinal);

    /// <summary>Loads from cache or compiles once per cache path when parallel callers miss the same entry simultaneously.</summary>
    public static CompiledShader GetOrCompile(string? cached, int samplerSpace, int uniformSpace, Func<(CompiledShader Compiled, JsonElement Reflection)> compile)
    {
        if (Load(cached, samplerSpace, uniformSpace) is { } known)
            return known;
        if (cached is null)
            return compile().Compiled;

        var ours = new Lazy<CompiledShader>(() =>
        {
            if (Load(cached, samplerSpace, uniformSpace) is { } hit)
                return hit;
            (CompiledShader compiled, JsonElement reflection) = compile();
            Store(cached, compiled, reflection);
            return compiled;
        });
        Lazy<CompiledShader> active = InFlight.GetOrAdd(cached, ours);
        try
        {
            return active.Value;
        }
        finally
        {
            if (ReferenceEquals(active, ours))
                InFlight.TryRemove(new KeyValuePair<string, Lazy<CompiledShader>>(cached, ours));
        }
    }

    private static string? File(string key, string extension)
    {
        if (SlangShaders.CacheFolder is not { } root)
            return null;
        if (KeptVersions == int.MaxValue)
            return System.IO.Path.Combine(root, "_flat", key + extension);
        Owner? owner = Current.Value;
        if (owner is null)
        {
            string loose = System.IO.Path.Combine(root, Loose);
            if (Interlocked.Exchange(ref _looseTidied, 1) == 0)
                System.Threading.Tasks.Task.Run(() => TidyLoose(loose));
            return System.IO.Path.Combine(loose, key + extension);
        }
        lock (owner.Keys)
            owner.Keys.Add(key);
        return System.IO.Path.Combine(owner.Folder, key + extension);
    }

    private static int _looseTidied;

    /// <summary>Days a compile that belongs to no effect is kept: nothing lists what still uses one, so an old one is made again.</summary>
    private const int LooseDays = 14;

    private static void TidyLoose(string folder)
    {
        try
        {
            if (!Directory.Exists(folder))
                return;
            DateTime old = DateTime.UtcNow.AddDays(-LooseDays);
            foreach (FileInfo file in new DirectoryInfo(folder).EnumerateFiles())
                if (file.LastWriteTimeUtc < old)
                    file.Delete();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Another process tidying it too.
        }
    }

    public static CompiledShader? Load(string? cached, int samplerSpace, int uniformSpace)
    {
        if (cached is null)
            return null;
        using var _ = Xanadu.Core.Diagnostics.LaunchTrace.Span("c#: slang cache hit (read + reflect)");
        byte[] bytes;
        try
        {
            bytes = System.IO.File.ReadAllBytes(cached);
        }
        catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
        {
            return null;
        }
        int length = BitConverter.ToInt32(bytes, 0);
        using var stored = JsonDocument.Parse(bytes.AsMemory(4 + length));
        return SlangShaders.Reflect(bytes[4..(4 + length)], stored.RootElement, samplerSpace, uniformSpace);
    }

    /// <summary>Serialises the <c>parameters</c> reflection object once so a batch can reuse it across entries.</summary>
    public static byte[] EncodeReflection(JsonElement reflection)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject();
            writer.WritePropertyName("parameters");
            reflection.GetProperty("parameters").WriteTo(writer);
            writer.WriteEndObject();
        }
        return stream.ToArray();
    }

    /// <summary>Keeps a compile: its SPIR-V and its reflection's parameters (everything else Slang reflects goes unread).</summary>
    public static void Store(string? cached, CompiledShader compiled, JsonElement reflection)
    {
        if (cached is null)
            return;
        StoreEncoded(cached, compiled.Spirv, EncodeReflection(reflection));
    }

    /// <summary>Keeps a compile using pre-encoded reflection bytes (avoids re-serialising per entry in a batch).</summary>
    public static void StoreEncoded(string? cached, byte[] spirv, byte[] reflectionBytes)
    {
        if (cached is null)
            return;
        byte[] payload = new byte[4 + spirv.Length + reflectionBytes.Length];
        BitConverter.TryWriteBytes(payload, spirv.Length);
        Buffer.BlockCopy(spirv, 0, payload, 4, spirv.Length);
        Buffer.BlockCopy(reflectionBytes, 0, payload, 4 + spirv.Length, reflectionBytes.Length);
        if (Current.Value is { } owner)
            owner.Dirty = true;
        Write(cached, payload);
    }

    public static byte[]? LoadPlain(string? cached)
    {
        try
        {
            return cached is null ? null : System.IO.File.ReadAllBytes(cached);
        }
        catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
        {
            return null;
        }
    }

    public static void StorePlain(string? cached, byte[] spirv)
    {
        if (cached is null)
            return;
        if (Current.Value is { } owner)
            owner.Dirty = true;
        Write(cached, spirv);
    }

    private static void Write(string cached, byte[] bytes)
    {
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(cached)!);
        string temporary = $"{cached}.{Guid.NewGuid():N}.tmp";
        System.IO.File.WriteAllBytes(temporary, bytes);
        System.IO.File.Move(temporary, cached, overwrite: true);
    }

    /// <summary>
    /// Slang's optimisation level for every stage, part of every cache key. <c>-O0</c> compiles world 3x faster in Slang
    /// but on NVIDIA its pipelines build slower and its frame costs a third more on the GPU, so stages stay at <c>-O1</c>.
    /// </summary>
    internal static string Optimisation = "-O1";

    private static readonly string CompilerVersion =
        typeof(Slangc.NET.SlangCompiler).Assembly.GetName().Version?.ToString() ?? "";

    public static string HashText(string text) =>
        Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(text)))[..32];

    private const string FormatVersion = "v2";

    public static string Key(string source, string flags, string? optimisation = null)
    {
        byte[] hash = System.Security.Cryptography.SHA256.HashData(
            System.Text.Encoding.UTF8.GetBytes($"{FormatVersion}\n{CompilerVersion}\n{LibraryHash}\n{optimisation ?? Optimisation}\n{flags}\n{source}"));
        return Convert.ToHexString(hash)[..32];
    }

    /// <summary>Lists what one compile used, then, when no other compile of the effect is running, tidies its folder.</summary>
    private static void Finish(Owner owner)
    {
        Current.Value = null;
        bool last;
        lock (Running)
        {
            last = --Running[owner.Folder] == 0;
            if (last)
                Running.Remove(owner.Folder);
        }
        if (KeptVersions == int.MaxValue)
            return;
        string[] keys;
        lock (owner.Keys)
            keys = [.. owner.Keys.Order(StringComparer.Ordinal)];
        if (keys.Length == 0)
            return;
        try
        {
            Directory.CreateDirectory(owner.Folder);
            string list = string.Join('\n', keys);
            string manifest = System.IO.Path.Combine(owner.Folder, Key(list, "manifest") + Manifest);
            if (System.IO.File.Exists(manifest))
            {
                System.IO.File.SetLastWriteTimeUtc(manifest, DateTime.UtcNow);
                if (!owner.Dirty)
                    return;
            }
            else
                Write(manifest, System.Text.Encoding.UTF8.GetBytes(list));
            if (last)
            {
                string folder = owner.Folder;
                System.Threading.Tasks.Task.Run(() =>
                {
                    try { Tidy(folder); }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
                });
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Another process tidying the same folder: it keeps what it needs; this compile's entries are rebuilt if lost.
        }
    }

    /// <summary>Keeps the newest <see cref="KeptVersions"/> compiles' entries in an effect's folder and deletes the rest.</summary>
    private static void Tidy(string folder)
    {
        FileInfo[] manifests = [.. new DirectoryInfo(folder).EnumerateFiles("*" + Manifest).OrderByDescending(file => file.LastWriteTimeUtc)];
        var kept = new HashSet<string>(StringComparer.Ordinal);
        foreach (FileInfo manifest in manifests.Take(KeptVersions))
            kept.UnionWith(System.IO.File.ReadAllText(manifest.FullName).Split('\n'));
        foreach (FileInfo manifest in manifests.Skip(KeptVersions))
            manifest.Delete();
        foreach (FileInfo file in new DirectoryInfo(folder).EnumerateFiles())
            if (file.Extension is Entry or Plain && !kept.Contains(System.IO.Path.GetFileNameWithoutExtension(file.Name)))
                file.Delete();
    }

    /// <summary>An effect's name as a folder: its path with the separators kept readable.</summary>
    private static string Safe(string effect)
    {
        var text = new System.Text.StringBuilder(effect.Length);
        foreach (char c in effect)
            text.Append(char.IsLetterOrDigit(c) || c is '-' or '_' or '.' or '@' ? c : '_');
        return text.Length == 0 ? "_" : text.ToString();
    }

    private static string HashLibrary()
    {
        if (SlangShaders.LibraryPath is not { } library || !Directory.Exists(library))
            return "";

        var text = new System.Text.StringBuilder();
        foreach (string file in Directory.EnumerateFiles(library, "*.slang", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
            text.Append(System.IO.Path.GetRelativePath(library, file)).Append('\n').Append(System.IO.File.ReadAllText(file)).Append('\n');
        return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(text.ToString())));
    }

    /// <summary>An effect's compile, from <see cref="Owned"/> to its end.</summary>
    public readonly struct Scope : IDisposable
    {
        private readonly Owner? _owner;

        internal Scope(Owner owner) => _owner = owner;

        public void Dispose()
        {
            if (_owner is not null)
                Finish(_owner);
        }
    }
}

public static partial class SlangShaders
{
    /// <summary>How many recent compiles per effect folder <see cref="SlangCache"/> keeps before tidying older entries; <see cref="int.MaxValue"/> disables tidying.</summary>
    public static int CacheKeptVersions
    {
        get => SlangCache.KeptVersions;
        set => SlangCache.KeptVersions = value;
    }

    /// <summary>Slang optimisation flag (<c>-O1</c> by default; <c>-O0</c> compiles much faster for CPU-only tests).</summary>
    public static string Optimisation
    {
        get => SlangCache.Optimisation;
        set => SlangCache.Optimisation = value;
    }
}
