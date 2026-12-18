using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using XSlang;
using XSlang.Compiler;

namespace Xanadu.Slang.Spine;

/// <summary>
/// Unified Spine compiler backend:
/// <see cref="SpineIr"/> -&gt; <see cref="SpineSlangCodegen"/> -&gt; <see cref="SlangBatch"/> (via SlangNative + SlangCache)
/// -&gt; SPIR-V patching, access inspection and layout reflection -&gt; <see cref="SpineOrder"/> -&gt; <see cref="SpinePlan"/>.
/// </summary>
public static class SpineBackend
{
    /// <summary>Where pure Slang <c>import</c>s resolve (the shader library); null compiles without one.</summary>
    public static string? LibraryPath { get; set; }

    /// <summary>The files as a plan; with <paramref name="guardLoops"/> (the IDE's builds), every loop guarded (<see cref="SpineLoopHits"/>) and the pick in (<see cref="SpinePick"/>).</summary>
    /// <param name="fuse">Runs of small steps recorded as one dispatch each (<see cref="SpineFusedCodegen"/>); off for the
    /// IDE's builds, which time and step each system on its own.</param>
    public static SpinePlan Compile(IEnumerable<(string Label, string Text)> files, SpineInstrumentation? instrumentation = null, bool guardLoops = false,
        bool fuse = false, IReadOnlyList<PackageManifest>? packages = null)
    {
        List<(string Label, string Text)> input = [.. files];
        string? planCache = instrumentation is null && !AutoLaps.On ? SpinePlanCache.KeyPath(input, LibraryPath, guardLoops, fuse, packages) : null;
        if (SpinePlanCache.TryLoad(planCache) is { } cached)
            return cached;

        CompileResult front = SpineCompiler.CompileFrontEnd([SpineCpuComponents.Source, .. input], guardLoops, packages);
        if (!front.Success)
            throw front.Problems[0];
        SpineIr raw = front.Ir!;
        try
        {
            // The IDE's builds pick and inspect too (SpinePick).
            SpinePlan plan = Compile(guardLoops ? SpineEdits.Prepare(SpinePick.Prepare(raw)) : raw, instrumentation, fuse);
            SpinePlanCache.Store(planCache, plan);
            return plan;
        }
        catch (Exception e) when (raw.Names.Count > 0)
        {
            throw Demangled(e, raw.Names);
        }
    }

    /// <summary><paramref name="e"/> with package-mangled names in its message turned back into the author's names.</summary>
    private static Exception Demangled(Exception e, IReadOnlyDictionary<string, XSlang.PackageNameRef> names)
    {
        string before = e.Message;
        string after = PackageRewrite.Demangle(before, names);
        if (after == before)
            return e;
        return e switch
        {
            XsError error => new XsError(error.Label, error.Line, PackageRewrite.Demangle(error.Problem, names)),
            InvalidOperationException => new InvalidOperationException(after, e),
            _ => new Exception(after, e),
        };
    }

    private static SpinePlan Compile(SpineIr ir, SpineInstrumentation? instrumentation, bool fuse)
    {
        ir = SpineLinks.Declare(ir);
        SpineValidation.Check(ir);
        ir = SpineScene.Prepare(ir);
        ir = SpineIndex.Prepare(SpineRelations.IndexLinks(SpineEvents.Prepare(SpineBoundsHits.Prepare(SpineAssertHits.Prepare(SpineLoopHits.Prepare(SpineLaps.Prepare(SpineInstrumentation.Prepare(ir, instrumentation))))))));
        SpineLibrary.Prepared prepared = SpineLibrary.Prepare(LibraryPath, ir.SlangImports);
        string? library = prepared.Folder;
        SpineSlangCodegen.EmittedModule emitted = SpineSlangCodegen.EmitAll(ir, instrumentation, prepared.HasAmbient);
        string reflectionFolder = Path.Combine(Path.GetTempPath(), "xanadu-spine-reflect");

        int layoutIndex = -1;
        for (int i = 0; i < emitted.ComputeEntries.Count; i++)
            if (emitted.ComputeEntries[i].EntryPoint == SpineSlangCodegen.LayoutEntry) { layoutIndex = i; break; }
        SpineSlangCodegen.EmittedEntry layoutEntry = emitted.ComputeEntries[layoutIndex];
        List<SpineSlangCodegen.EmittedEntry> nonLayoutCompute = new(emitted.ComputeEntries.Count - 1);
        for (int i = 0; i < emitted.ComputeEntries.Count; i++)
            if (i != layoutIndex) nonLayoutCompute.Add(emitted.ComputeEntries[i]);

        CompiledShader[] layoutSpirv = [], computeSpirv = [], meshSpirv = [], fragSpirv = [], vertSpirv = [];
        try
        {
            System.Threading.Tasks.Parallel.Invoke(
                () => layoutSpirv = CompileStage(emitted.SharedHeader, [layoutEntry], samplerSpace: 0, uniformSpace: 3, reflectionFolder, library, needReflection: true, optimisation: "-O0"),
                () => computeSpirv = CompileStage(emitted.SharedHeader, nonLayoutCompute, samplerSpace: 0, uniformSpace: 3, reflectionFolder, library, needReflection: false),
                () => meshSpirv = CompileStage(emitted.SharedHeader, emitted.MeshEntries, samplerSpace: 0, uniformSpace: 3, reflectionFolder, library, needReflection: false),
                () => fragSpirv = CompileStage(emitted.SharedHeader, emitted.FragmentEntries, samplerSpace: 2, uniformSpace: 3, reflectionFolder, library, needReflection: false),
                () => vertSpirv = CompileStage(emitted.SharedHeader, emitted.VertexEntries, samplerSpace: 0, uniformSpace: 3, reflectionFolder, library, needReflection: false));
        }
        catch (AggregateException ae)
        {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(ae.Flatten().InnerExceptions[0]);
        }

        var patchedCompute = new CompiledShader[nonLayoutCompute.Count];
        System.Threading.Tasks.Parallel.For(0, nonLayoutCompute.Count, i =>
            patchedCompute[i] = PatchSpirv(computeSpirv[i], targetUniformSet: 2));
        var byEntry = new Dictionary<string, CompiledShader>(nonLayoutCompute.Count + 1, StringComparer.Ordinal);
        for (int i = 0; i < nonLayoutCompute.Count; i++)
            byEntry[nonLayoutCompute[i].EntryPoint] = patchedCompute[i];

        CompiledShader layout = layoutSpirv[0];
        SpineLayouts strides = SpineLayouts.Read(layout, emitted.Slots, ir.Uniforms);

        // What the IDE's builds watch is counted with atomics in any order: it orders nothing.
        HashSet<int> watched = [.. emitted.Slots.Outboxes
            .Where(o => o.Name is SpineLoopHits.Outbox or SpineAssertHits.Outbox or SpineBoundsHits.Outbox)
            .Select(o => o.BdaSlot)];
        var steps = new Doll1Step[ir.Doll1Systems.Count];
        var afterLists = new IReadOnlyList<string>[ir.Doll1Systems.Count];
        System.Threading.Tasks.Parallel.For(0, ir.Doll1Systems.Count, i =>
        {
            SpineDoll1System sys = ir.Doll1Systems[i];
            SpineDispatch dispatch = emitted.Dispatches[i];
            CompiledShader main = byEntry[SpineSlangCodegen.MainEntry(sys.Name)];
            CompiledShader? args = dispatch.ArgsSuffix is null ? null : byEntry[SpineSlangCodegen.ArgsEntry(sys.Name)];
            (int[] used, GraphAccess[] access) = SpirvListAccess.Scan(main.Spirv, uniformSet: 2, bufferCount: emitted.Slots.BdaSlotCount);

            List<int> reads = [], writes = [];
            for (int k = 0; k < used.Length; k++)
            {
                if (watched.Contains(used[k]))
                    continue;
                if (access[k] is GraphAccess.Read or GraphAccess.ReadWrite)
                    reads.Add(used[k]);
                if (access[k] is GraphAccess.Write or GraphAccess.ReadWrite)
                    writes.Add(used[k]);
            }

            steps[i] = new Doll1Step(sys.Name, dispatch.Index, main, args, dispatch.GroupSizeX, dispatch.GroupSizeY, dispatch.Rounds,
                dispatch.DirectX, dispatch.DirectY, [.. reads], [.. writes],
                SpineAccess.From(used, access, main.Spirv, emitted.Slots.BdaSlotCount, watched),
                args is null ? null : SpineAccess.Of(args.Spirv, emitted.Slots.BdaSlotCount, watched), dispatch.Batched, dispatch.Fusable, dispatch.Prewritten);
            afterLists[i] = sys.After;
        });

        List<GeometryShaderEntry> geomEntries = [];
        IReadOnlyList<SpineMeshPair> meshPairs = SpinePairs.Mesh(ir);
        for (int i = 0; i < meshPairs.Count; i++)
        {
            SpineGeometrySystem sys = ir.GeometrySystems[meshPairs[i].Geometry];
            int maxV = int.TryParse(sys.Meshlet.Corners?.Trim(), out int v) ? v : 64;
            int maxT = int.TryParse(sys.Meshlet.Triangles?.Trim(), out int t) ? t : 96;
            geomEntries.Add(new GeometryShaderEntry(i, sys.Name, PatchSpirv(meshSpirv[i], targetUniformSet: 1), meshPairs[i].Fragment, sys.Meshlet.Emits, maxV, maxT));
        }

        List<FragmentShaderEntry> fragEntries = [];
        for (int i = 0; i < ir.FragmentSystems.Count; i++)
        {
            SpineFragmentSystem sys = ir.FragmentSystems[i];
            fragEntries.Add(new FragmentShaderEntry(
                i, sys.Name, PatchSpirv(fragSpirv[i], targetUniformSet: 3), sys.Domain.Columns.FirstOrDefault()?.Type,
                sys.Domain.Columns.Count == 0 ? sys.Domain.With.FirstOrDefault() : null, sys.ReadsBackdrop, sys.Opaque, sys.OrderDepth, sys.Stencil, sys.Merges));
        }

        List<CornerShaderEntry> cornerEntries = [];
        for (int i = 0; i < ir.CornerSystems.Count; i++)
            cornerEntries.Add(new CornerShaderEntry(i + 1, ir.CornerSystems[i].Name, PatchSpirv(vertSpirv[i + 1], targetUniformSet: 1)));

        foreach (SpineComponentSlot c in strides.Components)
            if (c.Stride % 4 != 0)
                throw new XsError("spine", 0, $"component {c.Name} is {c.Stride} bytes; world columns are copied a word at a time, so a component's size must be a multiple of 4");

        Doll1Step[] sorted = SpineOrder.Sort(steps, afterLists, SpineEvents.Edges(ir));
        SpineDisplay display = SpineDisplay.Of(ir);
        var runtime = new SpineRuntimeShaders(
            byEntry[SpineSlangCodegen.InitEntry],
            byEntry[SpineCarryCodegen.Entry],
            byEntry[SpineSlangCodegen.PrepArgsEntry],
            byEntry[SpineSlangCodegen.PrepEntry],
            byEntry[SpineSlangCodegen.SortEntry],
            PatchSpirv(vertSpirv[0], targetUniformSet: 1),
            byEntry[SpineSlangCodegen.ArgsAllEntry],
            emitted.Dispatches.Count(d => d.Batched),
            emitted.Dispatches.Count(d => d.Framed),
            byEntry[SpineBackdropCodegen.FirstEntry],
            byEntry[SpineBackdropCodegen.DownEntry],
            byEntry[SpineUploadCodegen.Entry]);

        SpineDisplay shown = display;
        SpinePlan plan = new SpinePlan(
            emitted.Slots.BdaSlotCount,
            ir.FrameArenaBytes,
            ir.WorldEntities,
            ir.CpuEntities,
            emitted.World,
            shown.Components(strides.Components),
            shown.Tags(emitted.Slots.Tags),
            shown.Inboxes(strides.Inboxes),
            shown.Outboxes(strides.Outboxes),
            shown.Lists(strides.Lists),
            shown.Events(strides.Events),
            shown.Indexes(emitted.Slots.Indexes),
            shown.Scalars(strides.Scalars),
            strides.ScalarBytes,
            shown.SurfacePools(ir.SurfacePools),
            shown.Buffers(strides.Buffers),
            shown.Steps(sorted),
            shown.Shaders(new ShaderRegistry(geomEntries, cornerEntries, fragEntries, SpinePairs.Of(ir))),
            runtime,
            byEntry[SpinePlaybackCodegen.Entry])
        {
            LoopSites = ir.LoopSites,
            AssertSites = ir.AssertSites,
            BoundsSites = ir.BoundsSites,
            Sounds = ir.Sounds,
            Uses = shown.Uses(SpineUses.Of(ir)),
            Relations = shown.Relations(strides.Relations),
            Fused = fuse ? Fuse(sorted, emitted, reflectionFolder, library) : [],
            Saved = SpineScene.Layout(ir, emitted.Slots with { Components = strides.Components, Relations = strides.Relations }, display.Exact),
            Modules = ir.Modules,
            SceneFiles = ir.Scenes,
            SceneScratchSlot = emitted.Slots.SceneScratchSlot,
        };
        return plan;
    }

    /// <summary>The plan's fused runs, compiled once the steps are in order.</summary>
    private static List<SpineFusedRun> Fuse(Doll1Step[] steps, SpineSlangCodegen.EmittedModule emitted, string reflectionFolder, string? library)
    {
        List<(int Start, int Count)> runs = SpineFusedCodegen.Runs(steps);
        bool batched = emitted.Dispatches.Any(d => d.Batched);
        if (runs.Count == 0)
            return [];
        List<int[]> ahead = SpineFusedCodegen.Ahead(steps, runs);
        string prelude = SpineFusedCodegen.Prelude(steps, runs, ahead, emitted.Dispatches, emitted.Fuse, batched);
        List<SpineSlangCodegen.EmittedEntry> entries = [.. runs.Select((r, k) => new SpineSlangCodegen.EmittedEntry(SpineFusedCodegen.Entry(k), "compute",
            (k == 0 ? prelude : "") + SpineFusedCodegen.Source(k, steps, r.Start, r.Count, ahead[k], emitted.Dispatches), SpineFusedCodegen.Entry(k), -1))];
        CompiledShader[] compiled = CompileStage(emitted.SharedHeader, entries, samplerSpace: 0, uniformSpace: 3, reflectionFolder, library, needReflection: false);
        return [.. runs.Select((r, k) => new SpineFusedRun(r.Start, r.Count, PatchSpirv(compiled[k], targetUniformSet: 2), ahead[k]))];
    }

    private static CompiledShader[] CompileStage(
        string sharedHeader,
        IReadOnlyList<SpineSlangCodegen.EmittedEntry> entries,
        int samplerSpace,
        int uniformSpace,
        string reflectionFolder,
        string? library,
        bool needReflection = true,
        string? optimisation = null)
    {
        optimisation ??= SlangCache.Optimisation;
        if (entries.Count == 0)
            return [];

        var batchEntries = entries.Select(e => (e.EntryPoint, e.Stage, e.Suffix)).ToArray();
        return SlangBatch.Compile(
            sharedHeader,
            batchEntries,
            samplerSpace,
            uniformSpace,
            defines: [],
            bindGlobals: false,
            reflectionFolder,
            moduleFolder: _ => library,
            libraryPath: library,
            addSlangTicks: _ => { },
            wrapSingle: false,
            needReflection: needReflection,
            optimisation: optimisation);
    }

    private static CompiledShader PatchSpirv(CompiledShader shader, int targetUniformSet)
    {
        byte[] code = shader.Spirv;
        if (targetUniformSet != 3)
        {
            var remap = new Dictionary<(int, int), (int, int)>
            {
                [(3, 0)] = (targetUniformSet, 0),
                [(3, ListReach.Slot)] = (targetUniformSet, ListReach.Slot),
            };
            code = SpirvBindings.Remap(code, remap);
        }
        byte[] aligned = SpirvAlignment.Pointers(code);
        byte[] coherent = SpirvCoherence.Pointers(aligned);
        return ReferenceEquals(coherent, shader.Spirv) ? shader : SpirvBindings.With(shader, coherent);
    }
}
