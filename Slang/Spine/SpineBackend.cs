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
/// -&gt; SPIR-V patching &amp; access inspection -&gt; <see cref="SpineOrder"/> -&gt; <see cref="SpinePlan"/>.
/// </summary>
public static class SpineBackend
{
    public static SpinePlan Compile(IEnumerable<(string Label, string Text)> files)
    {
        CompileResult front = SpineCompiler.CompileFrontEnd(files);
        if (!front.Success)
            throw front.Problems[0];
        return Compile(front.Ir!);
    }

    public static SpinePlan Compile(SpineIr ir)
    {
        SpineSlangCodegen.EmittedModule emitted = SpineSlangCodegen.EmitAll(ir);
        string reflectionFolder = Path.Combine(Path.GetTempPath(), "xanadu-spine-reflect");

        CompiledShader[] computeSpirv = CompileStage(emitted.SharedHeader, emitted.ComputeEntries, samplerSpace: 0, uniformSpace: 3, reflectionFolder);
        CompiledShader[] meshSpirv = CompileStage(emitted.SharedHeader, emitted.MeshEntries, samplerSpace: 0, uniformSpace: 3, reflectionFolder);
        CompiledShader[] fragSpirv = CompileStage(emitted.SharedHeader, emitted.FragmentEntries, samplerSpace: 2, uniformSpace: 3, reflectionFolder);

        // Build Doll 1 steps + inspect SPIR-V BDA slot reads/writes directly (no re-lowering!)
        List<Doll1Step> rawDoll1 = [];
        List<IReadOnlyList<string>> afterLists = [];
        for (int i = 0; i < ir.Doll1Systems.Count; i++)
        {
            SpineDoll1System sys = ir.Doll1Systems[i];
            CompiledShader patched = PatchSpirv(computeSpirv[i], targetUniformSet: 2);
            (int[] used, GraphAccess[] access) = SpirvListAccess.Scan(patched.Spirv, uniformSet: 2, bufferCount: emitted.BdaSlotCount);

            List<int> reads = [], writes = [];
            for (int k = 0; k < used.Length; k++)
            {
                if (access[k] is GraphAccess.Read or GraphAccess.ReadWrite)
                    reads.Add(used[k]);
                if (access[k] is GraphAccess.Write or GraphAccess.ReadWrite)
                    writes.Add(used[k]);
            }

            (Doll1DispatchKind kind, int gx, int gy, string? countExpr, string? groupCountExpr, string? pixelTarget) = DescribeDispatch(sys);
            rawDoll1.Add(new Doll1Step(
                sys.Name, patched, kind, gx, gy, countExpr, groupCountExpr, pixelTarget,
                sys.Repeat, sys.When, sys.LaunchedBy, [.. reads], [.. writes],
                WritesOnlyCached: false, CachedGroupId: -1));
            afterLists.Add(sys.After);
        }

        Doll1Step[] orderedDoll1 = SpineOrder.Sort(rawDoll1, afterLists);
        IReadOnlyList<SpineCacheGroup> cacheGroups = SpineOrder.BuildCacheGroups(orderedDoll1);

        List<GeometryShaderEntry> geomEntries = [];
        for (int i = 0; i < ir.GeometrySystems.Count; i++)
        {
            SpineGeometrySystem sys = ir.GeometrySystems[i];
            int maxV = int.TryParse(sys.Meshlet.Corners?.Trim(), out int v) ? v : 64;
            int maxT = int.TryParse(sys.Meshlet.Triangles?.Trim(), out int t) ? t : 96;
            string? comp = sys.Meshlet.Columns?.FirstOrDefault()?.Type;
            geomEntries.Add(new GeometryShaderEntry(i, sys.Name, PatchSpirv(meshSpirv[i], targetUniformSet: 1), comp, sys.Meshlet.Emits, maxV, maxT));
        }

        List<FragmentShaderEntry> fragEntries = [];
        for (int i = 0; i < ir.FragmentSystems.Count; i++)
        {
            SpineFragmentSystem sys = ir.FragmentSystems[i];
            string? primaryComp = sys.Domain.Columns.FirstOrDefault()?.Type;
            fragEntries.Add(new FragmentShaderEntry(
                i, sys.Name, PatchSpirv(fragSpirv[i], targetUniformSet: 3), primaryComp,
                sys.ReadsBackdrop, sys.Opaque, sys.OrderDepth, sys.Stencil, sys.Merges));
        }

        return new SpinePlan(
            emitted.BdaSlotCount,
            ir.FrameArenaBytes,
            emitted.Components,
            emitted.Tags,
            emitted.Inboxes,
            emitted.Outboxes,
            ir.SurfacePools,
            ir.BufferPools,
            orderedDoll1,
            new ShaderRegistry(geomEntries, fragEntries),
            cacheGroups);
    }

    private static CompiledShader[] CompileStage(
        string sharedHeader,
        IReadOnlyList<SpineSlangCodegen.EmittedEntry> entries,
        int samplerSpace,
        int uniformSpace,
        string reflectionFolder)
    {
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
            moduleFolder: _ => null,
            libraryPath: null,
            addSlangTicks: _ => { });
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

    private static (Doll1DispatchKind Kind, int Gx, int Gy, string? Count, string? GroupCount, string? PixelTarget) DescribeDispatch(SpineDoll1System sys) =>
        sys.LaunchedBy is not null
            ? (Doll1DispatchKind.Indirect, 64, 1, null, null, null)
            : sys.Domain switch
            {
                OnceDomain => (Doll1DispatchKind.Once, 1, 1, "1", null, null),
                EntityDomain => (Doll1DispatchKind.Entities, 64, 1, null, null, null),
                PixelDomain px => (Doll1DispatchKind.Pixels, 8, 8, null, null, px.Image),
                GroupsDomain g => (Doll1DispatchKind.Groups, int.TryParse(g.GroupSize.Trim(), out int s) ? Math.Clamp(s, 1, 1024) : 64, 1, null, g.Count, null),
                IndexDomain idx => (Doll1DispatchKind.Index, 64, 1, idx.Count, null, null),
                _ => (Doll1DispatchKind.Index, 64, 1, "1", null, null),
            };
}
