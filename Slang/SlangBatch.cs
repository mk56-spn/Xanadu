using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.Json;

namespace Xanadu.Slang;

/// <summary>
/// Multi-entry Slang compilation: compiles several entry points from one shared module in a single
/// <see cref="SlangNative.CompileEntries"/> request, checking and updating <see cref="SlangCache"/> per entry.
/// </summary>
internal static class SlangBatch
{
    public static CompiledShader[] Compile(
        string sharedBody,
        (string Entry, string Stage, string Suffix)[] entries,
        int samplerSpace, int uniformSpace, string[] defines, bool bindGlobals,
        string reflectionFolder, Func<string[], string?> moduleFolder, string? libraryPath, Action<long> addSlangTicks,
        bool wrapSingle = true, bool needReflection = true, string? optimisation = null, string? sharedKey = null)
    {
        optimisation ??= SlangCache.Optimisation;
        if (entries.Length == 0)
            return [];
        if (entries.Length == 1 && wrapSingle && needReflection && optimisation == SlangCache.Optimisation)
            return [SlangShaders.CompileWrapped(sharedBody + "\n" + entries[0].Suffix, entries[0].Entry, entries[0].Stage, samplerSpace, uniformSpace, defines, bindGlobals)];

        // The caller may key the shared part itself (a Spine unit's batch: its modules' keys, not their text).
        string sharedHash = sharedKey ?? SlangCache.HashText(sharedBody);
        var results = new CompiledShader[entries.Length];
        var cachedPaths = new string?[entries.Length];
        var uncached = new List<int>();
        for (int i = 0; i < entries.Length; i++)
        {
            string entryKeySource = $"{sharedHash}\n{entries[i].Suffix}";
            if (needReflection)
            {
                string? cached = SlangCache.Path(entryKeySource, entries[i].Entry, entries[i].Stage, samplerSpace, uniformSpace, bindGlobals, defines, optimisation);
                cachedPaths[i] = cached;
                if (SlangCache.Load(cached, samplerSpace, uniformSpace) is { } known)
                    results[i] = known;
                else
                    uncached.Add(i);
            }
            else
            {
                string? cached = SlangCache.PlainPath(entryKeySource, $"{entries[i].Entry}|{entries[i].Stage}|{string.Join(';', defines)}", optimisation);
                cachedPaths[i] = cached;
                if (SlangCache.LoadPlain(cached) is { } spirv)
                    results[i] = new CompiledShader(spirv, [], 0, [], 0);
                else
                    uncached.Add(i);
            }
        }

        Xanadu.Slang.Spine.SpineProbe.Note($"batch {sharedHash[..6]}: {entries.Length} entries, {uncached.Count} to compile ({string.Join(",", System.Linq.Enumerable.Select(System.Linq.Enumerable.Take(uncached, 3), i => entries[i].Entry))}{(uncached.Count > 3 ? ",…" : "")})");
        if (uncached.Count == 0)
            return results;
        long probeStart = System.Diagnostics.Stopwatch.GetTimestamp();
        try {

        // Large reflection-free batches (e.g. Spine compute stages with 20-60+ systems) fan out SPIR-V codegen across sessions.
        const int shardThreshold = 12;
        if (!needReflection && uncached.Count > shardThreshold && SlangNative.MostSessions > 1)
        {
            int shards = Math.Min(SlangNative.MostSessions, (uncached.Count + 9) / 10);
            int chunkSize = (uncached.Count + shards - 1) / shards;
            try
            {
                System.Threading.Tasks.Parallel.For(0, shards, shard =>
                {
                    int start = shard * chunkSize;
                    int count = Math.Min(chunkSize, uncached.Count - start);
                    if (count > 0)
                        CompileChunk(sharedBody, entries, uncached.GetRange(start, count), cachedPaths, results,
                            samplerSpace, uniformSpace, defines, bindGlobals, moduleFolder, libraryPath, addSlangTicks, needReflection: false, optimisation);
                });
            }
            catch (AggregateException ae)
            {
                System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(ae.Flatten().InnerExceptions[0]);
            }
            return results;
        }

        CompileChunk(sharedBody, entries, uncached, cachedPaths, results,
            samplerSpace, uniformSpace, defines, bindGlobals, moduleFolder, libraryPath, addSlangTicks, needReflection, optimisation);
        return results;
        } finally { Xanadu.Slang.Spine.SpineProbe.Note($"batch {sharedHash[..6]} compiled {uncached.Count} in {System.Diagnostics.Stopwatch.GetElapsedTime(probeStart).TotalMilliseconds:F0} ms"); }
    }

    private static void CompileChunk(
        string sharedBody,
        (string Entry, string Stage, string Suffix)[] entries,
        List<int> uncached,
        string?[] cachedPaths,
        CompiledShader[] results,
        int samplerSpace, int uniformSpace, string[] defines, bool bindGlobals,
        Func<string[], string?> moduleFolder, string? libraryPath, Action<long> addSlangTicks,
        bool needReflection, string optimisation)
    {
        var combined = new StringBuilder(sharedBody.Length + uncached.Count * 512);
        combined.AppendLine(sharedBody);
        foreach (int i in uncached)
            combined.AppendLine(entries[i].Suffix);

        List<string> args = ["-target", "spirv", optimisation];
        foreach (int i in uncached)
        {
            args.Add("-entry");
            args.Add(entries[i].Entry);
            args.Add("-stage");
            args.Add(entries[i].Stage);
        }

        if (moduleFolder(defines) is { } modules)
        {
            args.Add("-I");
            args.Add(modules);
        }

        if (libraryPath is { } library)
        {
            args.Add("-I");
            args.Add(library);
        }

        foreach (string define in defines)
        {
            args.Add("-D");
            args.Add(define);
        }

        if (bindGlobals)
            args.AddRange(["-fvk-bind-globals", "1", uniformSpace.ToString()]);

        long start = System.Diagnostics.Stopwatch.GetTimestamp();
        byte[][] spirvs;
        byte[]? reflectionJson;
        try
        {
            spirvs = SlangNative.CompileEntries(args, uncached.Count, combined.ToString(), "batch.slang", needReflection, out reflectionJson);
        }
        finally
        {
            addSlangTicks(System.Diagnostics.Stopwatch.GetTimestamp() - start);
        }

        if (needReflection)
        {
            using var reflection = JsonDocument.Parse(reflectionJson!);
            CompiledShader template = SlangShaders.Reflect([], reflection.RootElement, samplerSpace, uniformSpace);
            byte[] encoded = SlangCache.EncodeReflection(reflection.RootElement);
            for (int u = 0; u < uncached.Count; u++)
            {
                int i = uncached[u];
                byte[] spirv = spirvs[u];
                if (SpirvScan.Binds(spirv, 0, StackBuild.NoSampler) || SpirvScan.Binds(spirv, samplerSpace, StackBuild.NoSampler))
                    throw new InvalidOperationException($"error: {StackBuild.Unsampled}");
                CompiledShader compiled = SpirvBindings.With(template, spirv);
                SlangCache.StoreEncoded(cachedPaths[i], spirv, encoded);
                results[i] = compiled;
            }
        }
        else
        {
            for (int u = 0; u < uncached.Count; u++)
            {
                int i = uncached[u];
                byte[] spirv = spirvs[u];
                if (SpirvScan.Binds(spirv, 0, StackBuild.NoSampler) || SpirvScan.Binds(spirv, samplerSpace, StackBuild.NoSampler))
                    throw new InvalidOperationException($"error: {StackBuild.Unsampled}");
                SlangCache.StorePlain(cachedPaths[i], spirv);
                results[i] = new CompiledShader(spirv, [], 0, [], 0);
            }
        }
    }
}
