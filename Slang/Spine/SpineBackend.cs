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

    /// <summary>
    /// Given each program a world will run, by name, as soon as it is compiled, while the rest of its plan still is: the
    /// host has the driver start on it. Any thread calls it, many at once.
    /// </summary>
    public static Action<string, CompiledShader>? Ahead { get; set; }

    /// <summary>Called as a plan that isn't kept starts to compile: the driver will have programs to build. On any thread.</summary>
    public static Action? Compiling { get; set; }

    /// <summary>The files as a plan; with <paramref name="guardLoops"/> (the IDE's builds), every loop guarded (<see cref="SpineLoopHits"/>), the pick in (<see cref="SpinePick"/>), the world listed for the WORLD tree (<see cref="SpineWorldList"/>) a kind's entities for DATA (<see cref="SpineKindRows"/>) and a value watched for FIND and HISTORY (<see cref="SpineWatch"/>).</summary>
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
            SpinePlan plan = Compile(guardLoops ? Inspected(raw) : raw, SpineUnits.Of(input, packages), instrumentation, fuse);
            SpinePlanCache.Store(planCache, plan);
            return plan;
        }
        catch (Exception e) when (raw.Names.Count > 0)
        {
            throw Demangled(e, raw.Names);
        }
    }

    /// <summary>
    /// A program in the frame-list syntax (Docs/xslang/frame-lists.md) as a plan: read, checked and flattened by
    /// <see cref="XSlang.Frames.FrameCompiler"/>, the engine's own files still in the old syntax beside it. With
    /// <paramref name="watch"/> (the IDE's builds), its loops, asserts and indexes are watched
    /// (<see cref="SpineBoundsHits"/>), and it takes picks, edits, and asks for the WORLD tree and DATA.
    /// </summary>
    public static SpinePlan CompileFrames(IEnumerable<(string Label, string Text)> files, SpineInstrumentation? instrumentation = null, bool fuse = false,
        bool watch = false)
    {
        List<(string Label, string Text)> input = [.. files];
        string? planCache = instrumentation is null && !AutoLaps.On ? SpinePlanCache.KeyPath(input, LibraryPath, watch, fuse, frames: true) : null;
        return SpinePlansMade.Get(planCache, () => FramesPlan(input, planCache, instrumentation, fuse, watch));
    }

    private static SpinePlan FramesPlan(List<(string Label, string Text)> input, string? planCache, SpineInstrumentation? instrumentation, bool fuse, bool watch)
    {
        if (SpinePlanCache.TryLoad(planCache) is { } cached)
            return cached;
        Compiling?.Invoke();

        CompileResult front = XSlang.Frames.FrameCompiler.CompileFrontEnd(input, [SpineCpuComponents.Source], watch);
        if (!front.Success)
            throw front.Problems[0];
        try
        {
            SpinePlan plan = Compile(watch ? Inspected(front.Ir!) : front.Ir!, SpineUnits.Of(input, null), instrumentation, fuse) with { Warnings = front.Warnings };
            SpinePlanCache.Store(planCache, plan);
            return plan;
        }
        catch (Exception e) when (front.Ir!.Names.Count > 0)
        {
            throw Demangled(e, front.Ir.Names);
        }
    }

    /// <summary>The IDE's builds pick and inspect too (SpinePick), count what a frame did for TIMELINE (SpineTimeline), list the world for its WORLD tree (SpineWorldList) and a kind's entities for DATA (SpineKindRows), watch a value for FIND and HISTORY (SpineWatch), and take edits.</summary>
    private static SpineIr Inspected(SpineIr ir) => SpineEdits.Prepare(SpineWatch.Prepare(SpineKindRows.Prepare(SpineWorldList.Prepare(SpineTimeline.Prepare(SpinePick.Prepare(ir))))));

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

    private static SpinePlan Compile(SpineIr ir, SpineUnits units, SpineInstrumentation? instrumentation, bool fuse)
    {
        // First of all: a pool's surface ids follow from the counts of the pools before it, in the code as in the plan.
        ir = SpineLinks.Declare(ir with { SurfacePools = ResolveSurfacePools(ir) });
        SpineValidation.Check(ir);
        ir = SpineScene.Prepare(ir);
        ir = SpineIndex.Prepare(SpineRelations.IndexLinks(SpineEvents.Prepare(SpineBoundsHits.Prepare(SpineAssertHits.Prepare(SpineLoopHits.Prepare(SpineLaps.Prepare(SpineInstrumentation.Prepare(ir, instrumentation))))))));
        SpineLibrary.Prepared prepared = SpineLibrary.Prepare(LibraryPath, ir.SlangImports);
        // Numbers go out unit by unit (Docs/xslang/spine.md §9.6), so the plan's declarations are put in unit order first.
        var owners = new SpineOwners(ir, units);
        ir = SpineUnitNumbers.Order(ir, owners);
        SpineSlangCodegen.EmittedModule emitted = SpineSlangCodegen.EmitAll(ir, owners, instrumentation, prepared.HasAmbient);
        var batches = new SpineBatches(emitted, ir.SlangImports, prepared);

        List<SpineSlangCodegen.EmittedEntry> layoutEntry = [.. emitted.ComputeEntries.Where(e => e.EntryPoint == SpineSlangCodegen.LayoutEntry)];
        List<SpineSlangCodegen.EmittedEntry> nonLayoutCompute = [.. emitted.ComputeEntries.Where(e => e.EntryPoint != SpineSlangCodegen.LayoutEntry)];
        // A system called many times gives the same code each time but for its name: it compiles once.
        List<int> own = [];
        int[] firstLike = SpineSameCode.FirstLike(nonLayoutCompute, own);
        HashSet<string> run = Run(ir, emitted, fuse);
        CompiledShader[][] compiled = batches.Compile(
            new SpineBatches.Job(layoutEntry, Optimisation: "-O0"),
            new SpineBatches.Job([.. own.Select(i => nonLayoutCompute[i])], (entry, shader) =>
            {
                CompiledShader patched = PatchSpirv(shader, targetUniformSet: 2);
                if (run.Contains(entry.EntryPoint))
                    Ahead?.Invoke(entry.EntryPoint, patched);
                return patched;
            }),
            new SpineBatches.Job(emitted.MeshEntries, (_, shader) => PatchSpirv(shader, targetUniformSet: 1)),
            new SpineBatches.Job(emitted.FragmentEntries, (_, shader) => PatchSpirv(shader, targetUniformSet: 3)),
            new SpineBatches.Job(emitted.VertexEntries, (_, shader) => PatchSpirv(shader, targetUniformSet: 1)));
        CompiledShader[] layoutSpirv = compiled[0], computeSpirv = compiled[1], meshSpirv = compiled[2], fragSpirv = compiled[3], vertSpirv = compiled[4];

        var byEntry = new Dictionary<string, CompiledShader>(nonLayoutCompute.Count + 1, StringComparer.Ordinal);
        for (int i = 0; i < nonLayoutCompute.Count; i++)
            byEntry[nonLayoutCompute[i].EntryPoint] = computeSpirv[firstLike[i]];

        CompiledShader layout = layoutSpirv[0];
        SpineLayouts strides = SpineLayouts.Read(layout, emitted.Slots, SpineUnitNumbers.Scalars(ir.Uniforms));

        // What the IDE's builds watch is counted with atomics in any order: it orders nothing.
        HashSet<int> watched = [.. emitted.Slots.Outboxes
            .Where(o => o.Name is SpineLoopHits.Outbox or SpineAssertHits.Outbox or SpineBoundsHits.Outbox)
            .Select(o => o.BdaSlot)];
        var steps = new Doll1Step[ir.Doll1Systems.Count];
        string[][] around = SpineStepCode.Around(ir);
        var afterLists = new IReadOnlyList<string>[ir.Doll1Systems.Count];
        System.Threading.Tasks.Parallel.For(0, ir.Doll1Systems.Count, i =>
        {
            SpineDoll1System sys = ir.Doll1Systems[i];
            SpineDispatch dispatch = emitted.Dispatches[i];
            CompiledShader main = byEntry[SpineSlangCodegen.MainEntry(sys.Name)];
            // What a step leaves is what the next starts from, so it may not depend on how the driver compiled it.
            if (sys.InStep || sys.Start is not null)
                main = SpirvBindings.With(main, SpirvExact.Rounding(main.Spirv));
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
                args is null ? null : SpineAccess.Of(args.Spirv, emitted.Slots.BdaSlotCount, watched), dispatch.Batched, dispatch.Fusable && sys.Start is null && !sys.InStep && sys.Watcher is null, dispatch.Prewritten, sys.Start, sys.Path) { FirstRound = sys.FirstRound, Query = dispatch.Query, InStep = sys.InStep };
            afterLists[i] = [.. sys.After, .. around[i]];
        });

        List<GeometryShaderEntry> geomEntries = [];
        IReadOnlyList<SpineMeshPair> meshPairs = SpinePairs.Mesh(ir);
        var meshConstants = new SpineConstants(ir.Helpers);
        for (int i = 0; i < meshPairs.Count; i++)
        {
            SpineGeometrySystem sys = ir.GeometrySystems[meshPairs[i].Geometry];
            int maxV = SpineDrawCodegen.MeshletCap(sys, sys.Meshlet.Corners, "corners", 64, 3, 256, meshConstants);
            int maxT = SpineDrawCodegen.MeshletCap(sys, sys.Meshlet.Triangles, "triangles", 96, 1, 256, meshConstants);
            geomEntries.Add(new GeometryShaderEntry(i, sys.Name, meshSpirv[i], meshPairs[i].Fragment, sys.Meshlet.Emits, maxV, maxT));
        }

        List<FragmentShaderEntry> fragEntries = [];
        for (int i = 0; i < ir.FragmentSystems.Count; i++)
        {
            SpineFragmentSystem sys = ir.FragmentSystems[i];
            fragEntries.Add(new FragmentShaderEntry(
                i, sys.Name, fragSpirv[i], sys.Domain.Columns.FirstOrDefault()?.Type,
                sys.Domain.Columns.Count == 0 ? sys.Domain.With.FirstOrDefault() : null, sys.ReadsBackdrop, sys.Opaque, sys.OrderDepth, sys.Stencil, sys.Merges));
        }

        List<CornerShaderEntry> cornerEntries = [];
        for (int i = 0; i < ir.CornerSystems.Count; i++)
            cornerEntries.Add(new CornerShaderEntry(i + 1, ir.CornerSystems[i].Name, vertSpirv[i + 1]));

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
            vertSpirv[0],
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
            Prefabs = shown.Prefabs(emitted.Slots.Prefabs),
            LoopSites = ir.LoopSites,
            AssertSites = ir.AssertSites,
            BoundsSites = ir.BoundsSites,
            Sounds = ir.Sounds,
            Uses = shown.Uses(SpineUses.Of(ir)),
            Relations = shown.Relations(strides.Relations),
            Fused = fuse ? Fuse(sorted, emitted, batches) : [],
            Saved = SpineScene.Layout(ir, emitted.Slots with { Components = strides.Components, Relations = strides.Relations }, display.Exact),
            Modules = ir.Modules,
            SceneFiles = ir.Scenes,
            StepRate = ir.StepRate,
            SceneScratchSlot = emitted.Slots.SceneScratchSlot,
        };
        return plan;
    }

    /// <summary>The plan's fused runs, compiled once the steps are in order.</summary>
    private static List<SpineFusedRun> Fuse(Doll1Step[] steps, SpineSlangCodegen.EmittedModule emitted, SpineBatches batches)
    {
        List<(int Start, int Count)> runs = SpineFusedCodegen.Runs(steps);
        bool batched = emitted.Dispatches.Any(d => d.Batched);
        if (runs.Count == 0)
            return [];
        List<int[]> ahead = SpineFusedCodegen.Ahead(steps, runs);
        string prelude = SpineFusedCodegen.Prelude(steps, runs, ahead, emitted.Dispatches, emitted.Fuse, batched);
        List<SpineSlangCodegen.EmittedEntry> entries = [.. runs.Select((r, k) => new SpineSlangCodegen.EmittedEntry(SpineFusedCodegen.Entry(k), "compute",
            SpineFusedCodegen.Source(k, steps, r.Start, r.Count, ahead[k], emitted.Dispatches), SpineFusedCodegen.Entry(k), -1))];
        CompiledShader[] compiled = batches.CompileWith(prelude, new SpineBatches.Job(entries, (_, shader) => PatchSpirv(shader, targetUniformSet: 2)));
        return [.. runs.Select((r, k) => new SpineFusedRun(r.Start, r.Count, compiled[k], ahead[k]))];
    }

    /// <summary>
    /// The compute entries every world of the plan is sure to run (<see cref="Ahead"/>). Which steps a fused plan runs on
    /// their own is known only once all are compiled.
    /// </summary>
    private static HashSet<string> Run(SpineIr ir, SpineSlangCodegen.EmittedModule emitted, bool fuse)
    {
        HashSet<string> run = [SpineSlangCodegen.InitEntry, SpineSlangCodegen.ArgsAllEntry, SpineUploadCodegen.Entry, SpinePlaybackCodegen.Entry];
        if (ir.FragmentSystems.Count > 0)
            run.UnionWith([SpineSlangCodegen.PrepArgsEntry, SpineSlangCodegen.PrepEntry, SpineSlangCodegen.SortEntry, SpineBackdropCodegen.FirstEntry, SpineBackdropCodegen.DownEntry]);
        for (int i = 0; i < ir.Doll1Systems.Count && !fuse; i++)
        {
            string name = ir.Doll1Systems[i].Name;
            if (SpineWorldList.IsStep(name) || SpineWatch.IsStep(name) || name == SpineEdits.Step)
                continue;
            run.Add(SpineSlangCodegen.MainEntry(name));
            if (emitted.Dispatches[i].ArgsSuffix is not null)
                run.Add(SpineSlangCodegen.ArgsEntry(name));
        }
        return run;
    }

    private static IReadOnlyList<SpineSurfacePool> ResolveSurfacePools(SpineIr ir)
    {
        if (!ir.SurfacePools.Any(p => p.WidthExpr is not null || p.HeightExpr is not null || p.CountExpr is not null || p.MipsExpr is not null))
            return ir.SurfacePools;
        var constants = new SpineConstants(ir.Helpers);
        List<SpineSurfacePool> resolved = new(ir.SurfacePools.Count);
        foreach (SpineSurfacePool pool in ir.SurfacePools)
        {
            if (pool.WidthExpr is null && pool.HeightExpr is null && pool.CountExpr is null && pool.MipsExpr is null)
            {
                resolved.Add(pool);
                continue;
            }
            long w = pool.WidthExpr is null ? pool.Width : constants.Evaluate(pool.WidthExpr)
                ?? throw new XsError(pool.SourceLabel, pool.Line, $"pool Surface {pool.Name}: width '{pool.WidthExpr}' isn't a whole-number constant");
            long h = pool.HeightExpr is null ? pool.Height : constants.Evaluate(pool.HeightExpr)
                ?? throw new XsError(pool.SourceLabel, pool.Line, $"pool Surface {pool.Name}: height '{pool.HeightExpr}' isn't a whole-number constant");
            long count = pool.CountExpr is null ? pool.Count : constants.Evaluate(pool.CountExpr)
                ?? throw new XsError(pool.SourceLabel, pool.Line, $"pool Surface {pool.Name}: count '{pool.CountExpr}' isn't a whole-number constant");
            long mips = pool.MipsExpr is null ? pool.Mips : constants.Evaluate(pool.MipsExpr)
                ?? throw new XsError(pool.SourceLabel, pool.Line, $"pool Surface {pool.Name}: mips '{pool.MipsExpr}' isn't a whole-number constant");
            if (!pool.ScreenSized && (w < 1 || h < 1))
                throw new XsError(pool.SourceLabel, pool.Line, $"pool Surface {pool.Name}: size ({w}, {h}) must be at least 1");
            if (count < 1)
                throw new XsError(pool.SourceLabel, pool.Line, $"pool Surface {pool.Name}: count must be at least 1, not {count}");
            if (mips < 1)
                throw new XsError(pool.SourceLabel, pool.Line, $"pool Surface {pool.Name}: mips must be at least 1, not {mips}");
            resolved.Add(pool with { Width = (int)w, Height = (int)h, Count = (int)count, Mips = (int)mips, WidthExpr = null, HeightExpr = null, CountExpr = null, MipsExpr = null });
        }
        return resolved;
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
        if (targetUniformSet == 2) // Compute only: the driver builds those before a world shows, and they hold the long programs.
            code = SpirvLoopCounts.Hide(code, set: 2, binding: 0, member: "step");
        byte[] aligned = SpirvAlignment.Pointers(code);
        byte[] coherent = SpirvCoherence.Pointers(aligned);
        return ReferenceEquals(coherent, shader.Spirv) ? shader : SpirvBindings.With(shader, coherent);
    }
}
