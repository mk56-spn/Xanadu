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
        Func<string[], string, string?> moduleFolder, string? libraryPath, Action<long> addSlangTicks)
    {
        if (entries.Length == 0)
            return [];
        if (entries.Length == 1)
            return [SlangShaders.CompileWrapped(sharedBody + "\n" + entries[0].Suffix, entries[0].Entry, entries[0].Stage, samplerSpace, uniformSpace, defines, bindGlobals)];

        string sharedHash = SlangCache.HashText(sharedBody);
        var results = new CompiledShader[entries.Length];
        var cachedPaths = new string?[entries.Length];
        var uncached = new List<int>();
        for (int i = 0; i < entries.Length; i++)
        {
            string entryKeySource = $"{sharedHash}\n{entries[i].Suffix}";
            string? cached = SlangCache.Path(entryKeySource, entries[i].Entry, entries[i].Stage, samplerSpace, uniformSpace, bindGlobals, defines);
            cachedPaths[i] = cached;
            if (SlangCache.Load(cached, samplerSpace, uniformSpace) is { } known)
                results[i] = known;
            else
                uncached.Add(i);
        }

        if (uncached.Count == 0)
            return results;

        var combined = new StringBuilder(sharedBody.Length + uncached.Count * 512);
        combined.AppendLine(sharedBody);
        foreach (int i in uncached)
            combined.AppendLine(entries[i].Suffix);

        List<string> args = ["-target", "spirv", SlangCache.Optimisation];
        foreach (int i in uncached)
        {
            args.Add("-entry");
            args.Add(entries[i].Entry);
            args.Add("-stage");
            args.Add(entries[i].Stage);
        }

        if (moduleFolder(defines, sharedBody) is { } modules)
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
            spirvs = SlangNative.CompileEntries(args, uncached.Count, combined.ToString(), "batch.slang", wantReflection: true, out reflectionJson);
        }
        finally
        {
            addSlangTicks(System.Diagnostics.Stopwatch.GetTimestamp() - start);
        }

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
        return results;
    }
}
