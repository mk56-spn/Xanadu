using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace Xanadu.Slang;

/// <summary>
/// Batches a graph's passes and draws by stage so each stage parses and type-checks the stack's body once
/// (<see cref="SlangBatch.Compile"/>).
/// </summary>
public static partial class SlangShaders
{
    private static CompiledShader[] CompileWrappedBatch(
        string sharedBody, (string Entry, string Stage, string Suffix)[] entries,
        int samplerSpace, int uniformSpace, string[] defines, bool bindGlobals = true) =>
        SlangBatch.Compile(sharedBody, entries, samplerSpace, uniformSpace, defines, bindGlobals,
            ReflectionFolder, ModuleFolder, LibraryPath, ticks => _slangTicks += ticks);

    /// <summary>
    /// Compiles <c>shade</c> and every shaded <c>[Draw]</c> fragment stage of an image-free graph in a single Slang
    /// compile request, sharing one parse and type-check of the stack's body.
    /// </summary>
    private static (CompiledShader Fragment, int[] Buffers, bool Reached) CompileFragmentWithDraws(
        string name, string source, StackBuild build, int globalsAt, out Dictionary<int, CompiledShader> drawFragments)
    {
        string placed = build.Rewrite(source, 2, k => Unplaced + k, reach: 3, includeLayouts: true);
        (string imports, string code, string label) = Split(name, placed);
        string stripped = StripComments(source);
        string shared = $$"""
            import xanadu.stage;
            {{LibraryCallWrap.Imports(build.Passes.Where(p => p.Draw is not null))}}
            {{imports}}
            namespace effect0 {
            #line 1 "{{label}}"
            {{code}}
            #line 1 "{{label}} (wrapper)"
            }
            #line 1 "{{label}} (wrapper)"
            {{DrawWrap.DrawBoxStruct}}
            [[vk::binding({{DrawBoxSlot}}, 3)]] ConstantBuffer<XanaduDrawBox> xanaduDrawBox;
            struct XanaduDrawVaryings { ItemVaryings item; float3 world : TEXCOORD4; float3 normal : TEXCOORD5; nointerpolation uint triangle : TEXCOORD6; };
            """;
        string timeline = TimelineClock(placed, shading: true);
        var entries = new List<(string Entry, string Stage, string Suffix)>
        {
            ("xanaduFragment", "fragment", DrawWrap.ShadeEntry(name, placed, timeline + AutoLaps.Begin(name, "shade", placed))),
        };
        var drawPasses = new List<int>();
        for (int p = 0; p < build.Passes.Count; p++)
        {
            BuildPass pass = build.Passes[p];
            if (pass.Draw is not { Shade: { } shade, Outputs: var outputs })
                continue;
            string arguments = pass.Library is not null ? LibraryCallWrap.ShadeArgs(build, pass) : StackShadeArgs(name, source, stripped, pass, shade);
            int[] allTargets = [.. DrawTargets(build.Schedule, p)];
            bool exits = allTargets.Length > 0 && allTargets.All(target => target == BuildDraw.Frame);
            int idx = drawPasses.Count;
            drawPasses.Add(p);
            entries.Add(($"xanaduDrawFragment_{idx}", "fragment", DrawWrap.FragmentEntry($"xanaduDrawFragment_{idx}", $"XanaduDrawn_{idx}",
                placed, shade, arguments, outputs, pass.DepthField, pass.Blend, pass.Opaque, pass.OrderDepth, pass.Mesh is not null, exits, timeline + AutoLaps.Begin(name, shade, placed), pass)));
        }

        CompiledShader[] compiled = CompileWrappedBatch(shared, [.. entries], 2, 3, []);
        drawFragments = new Dictionary<int, CompiledShader>(drawPasses.Count);
        for (int i = 0; i < drawPasses.Count; i++)
            drawFragments[drawPasses[i]] = compiled[i + 1];

        CompiledShader fragment = SpirvBindings.FragmentGlobals(compiled[0], Globals.Count, globalsAt);
        (int[] used, _) = SpirvListAccess.Scan(fragment.Spirv, 3, build.Buffers.Count);
        return Reaches(used) ? (Reached(build, used, fragment, fragment), used, true) : (fragment, [], false);
    }

    private static CompiledPass[] CompileAllPasses(string name, string source, StackBuild build,
        Dictionary<int, CompiledShader>? precompiledDrawFragments = null)
    {
        var passes = new CompiledPass[build.Passes.Count];
        var computeIndices = new List<int>();
        var pixelIndices = new List<int>();
        var drawIndices = new List<int>();
        for (int p = 0; p < build.Passes.Count; p++)
        {
            BuildPass pass = build.Passes[p];
            if (pass.Pixels is not null)
                pixelIndices.Add(p);
            else if (pass.Draw is not null)
                drawIndices.Add(p);
            else
                computeIndices.Add(p);
        }

        RunParallel([
            () => { if (computeIndices.Count == 1) passes[computeIndices[0]] = CompilePass(name, source, build, computeIndices[0]); else if (computeIndices.Count > 1) CompileComputeBatch(name, source, build, computeIndices, passes); },
            () => { if (pixelIndices.Count == 1) passes[pixelIndices[0]] = CompilePixels(name, source, build, pixelIndices[0]); else if (pixelIndices.Count > 1) CompilePixelsBatch(name, source, build, pixelIndices, passes); },
            () => { if (drawIndices.Count == 1) passes[drawIndices[0]] = CompileDraw(name, source, build, drawIndices[0], precompiledFragment: precompiledDrawFragments?.GetValueOrDefault(drawIndices[0])); else if (drawIndices.Count > 1) CompileDrawsBatch(name, source, build, drawIndices, passes, precompiledDrawFragments); },
        ]);
        return passes;
    }

    private static void RunParallel(Action[] actions)
    {
        try { System.Threading.Tasks.Parallel.Invoke(actions); }
        catch (AggregateException ae) { System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(ae.Flatten().InnerExceptions[0]); }
    }

    private static void CompileComputeBatch(string name, string source, StackBuild build, List<int> indices, CompiledPass[] output)
    {
        string placed = build.Rewrite(source, 1, k => Unplaced + k, k => k, reach: 2);
        (string imports, string code, string label) = Split(name, placed);
        string shared = $$"""
            import xanadu.stage;
            {{LibraryCallWrap.Imports(indices.Select(p => build.Passes[p]))}}
            {{imports}}
            namespace effect0 {
            #line 1 "{{label}}"
            {{code}}
            #line 1 "{{label}} (wrapper)"
            }
            #line 1 "{{label}} (wrapper)"
            struct XanaduPassFrame { float dt; float time; uint over; float beat; uint4 args[4]; };
            [[vk::binding(0, 2)]] ConstantBuffer<XanaduPassFrame> xanaduPassFrame;
            """;

        string timeline = TimelineClock(placed, shading: false);
        var entries = new (string Entry, string Stage, string Suffix)[indices.Count];
        for (int i = 0; i < indices.Count; i++)
            entries[i] = ($"xanaduPass_{i}", "compute", DrawWrap.PassEntry($"xanaduPass_{i}", build, build.Passes[indices[i]], timeline, AutoLaps.Begin(name, build.Passes[indices[i]].Name, placed)));

        CompiledShader[] initial = CompileWrappedBatch(shared, entries, 0, 2, []);
        int images = build.Images.Count, buffers = build.Buffers.Count;

        for (int i = 0; i < indices.Count; i++)
        {
            int p = indices[i];
            BuildPass pass = build.Passes[p];
            CompiledShader shader = initial[i];
            HashSet<(uint Set, uint Binding)> bound = SpirvScan.BoundSet(shader.Spirv);
            int[] usedImages = [.. Enumerable.Range(0, images).Where(k => bound.Contains((1u, (uint)k)))];
            foreach (int k in usedImages)
                if (build.Images[k].Depth)
                    throw new InvalidOperationException(
                        $"{name}: {build.Images[k].Name} is a [Depth] image; draw into it and read it through sampled({build.Images[k].Name}, ...).");
            if (usedImages.Length > MaxStageBuffers)
                throw new InvalidOperationException($"{name}: a pass touches {usedImages.Length} images; SDL_GPU binds {MaxStageBuffers} a pass.");
            (int[] used, GraphAccess[] seen) = SpirvListAccess.Scan(shader.Spirv, 2, buffers);
            if (bound.Contains((2u, 2u)))
                throw new InvalidOperationException($"{Where(name, source, pass.Start)}: error: a compute system can't read the canvas (sampleDepth): it runs once for the material; a pixel system can.");

            shader = SpirvBindings.ComputeStage(shader, build, Globals.Count, usedImages, [], -1);
            bool reached = Reaches(used, shader.Spirv, 2);
            if (reached)
                shader = Reached(build, used, shader, shader);

            CheckDeclared(name, shader, 0, 0);
            foreach (int image in usedImages)
                if (!build.Images[image].Size.Fixed && !build.Images[image].Screen)
                    throw new InvalidOperationException(
                        $"{Where(name, source, pass.Start)}: error: {pass.Name} runs once for the material, and {build.Images[image].Name} is sized by each item's box; give it a fixed size (image T name[w, h]) to make it the material's, or touch it from a pixel system or a draw.");

            output[p] = new CompiledPass(Named(build, p),
                new CompiledShader(shader.Spirv, shader.Samplers, shader.UniformBuffers, shader.Params, shader.ParamsSize,
                    storageBuffers: Globals.Count) { Reached = reached },
                used, pass.Threads, seen)
            {
                Images = usedImages, ImageAccess = ImageAccess(shader, usedImages),
                OverBuffer = pass.OverBuffer, GroupsBuffer = pass.GroupsBuffer,
            };
        }
    }

    private static void CompilePixelsBatch(string name, string source, StackBuild build, List<int> indices, CompiledPass[] output)
    {
        Func<int, int> unplacedSamplers = k => StackBuild.UnplacedSampler + k;
        string placed = build.Rewrite(source, 1, k => Unplaced + k, k => k, sampled: unplacedSamplers, reach: 2);
        (string imports, string code, string label) = Split(name, placed);
        string shared = $$"""
            import xanadu.stage;
            {{LibraryCallWrap.Imports(indices.Select(p => build.Passes[p]))}}
            {{imports}}
            namespace effect0 {
            #line 1 "{{label}}"
            {{code}}
            #line 1 "{{label}} (wrapper)"
            }
            #line 1 "{{label}} (wrapper)"
            struct XanaduTraceQuad { float2 corner; float2 xAxis; float2 yAxis; int2 origin; uint2 size; float dt; float pad; float2 stretch; float2 pad2; };
            [[vk::binding(2, 2)]] ConstantBuffer<XanaduTraceQuad> xanaduTraceQuad;
            """;

        string timeline = TimelineClock(placed, shading: true);
        var entries = new (string Entry, string Stage, string Suffix)[indices.Count];
        var passArgs = new string[indices.Count];
        for (int i = 0; i < indices.Count; i++)
        {
            BuildPass pass = build.Passes[indices[i]];
            (int width, int height) = pass.Pixels!.Value;
            passArgs[i] = ShadeSignature.Arguments("float4 shade(" + pass.Signature + ")", out string problem)
                          ?? throw new InvalidOperationException($"{Where(name, source, pass.Start)}: error: {problem.Replace("shade", pass.Name)}");
            string fullArgs = pass.Library is null ? passArgs[i] : passArgs[i] + LibraryCallWrap.Args(build, pass, null);
            string called = LibraryCallWrap.Target(pass, pass.Name);
            string entry = $"xanaduPixels_{i}";
            entries[i] = (entry, "compute", $$"""
                [shader("compute")]
                [numthreads({{width}}, {{height}}, 1)]
                void {{entry}}(uint3 id : SV_DispatchThreadID, uint3 tile : SV_GroupID, uint3 local : SV_GroupThreadID)
                {
                    {{Clocks("frame.time", "frame.beat", "xanaduTraceQuad.dt")}}
                    group.thread = local.xy;
                    group.place = tile.xy;
                    group.index = local.y * {{width}} + local.x;
                    group.threads = {{width * height}};
                    float2 stretch = xanaduTraceQuad.stretch;
                    group.low = float2(xanaduTraceQuad.origin) + float2(tile.xy * uint2({{width}}, {{height}})) * stretch;
                    group.high = group.low + float2({{width}}, {{height}}) * stretch;
                    group.pixel = id.xy;
                    boxSize = float2(xanaduTraceQuad.size);
                    ItemInput i = tracedInput(float2(xanaduTraceQuad.origin) + (float2(id.xy) + 0.5) * stretch,
                        xanaduTraceQuad.corner, xanaduTraceQuad.xAxis, xanaduTraceQuad.yAxis);
                    {{timeline}}
                    {{AutoLaps.Begin(name, pass.Name, placed)}}
                    {{called}}({{fullArgs}});
                }
                """);
        }

        CompiledShader[] initial = CompileWrappedBatch(shared, entries, 0, 2, []);
        int images = build.Images.Count, buffers = build.Buffers.Count;

        for (int i = 0; i < indices.Count; i++)
        {
            int p = indices[i];
            BuildPass pass = build.Passes[p];
            (int width, int height) = pass.Pixels!.Value;
            CompiledShader shader = initial[i];
            HashSet<(uint Set, uint Binding)> bound = SpirvScan.BoundSet(shader.Spirv);
            int[] usedImages = [.. Enumerable.Range(0, images).Where(k => bound.Contains((1u, (uint)k)))];
            foreach (int k in usedImages)
                if (build.Images[k].Depth)
                    throw new InvalidOperationException(
                        $"{name}: {build.Images[k].Name} is a [Depth] image; draw into it and read it through sampled({build.Images[k].Name}, ...).");
            (int[] used, GraphAccess[] seen) = SpirvListAccess.Scan(shader.Spirv, 2, buffers);
            int[] sampled = [.. Enumerable.Range(0, images).Where(k => bound.Contains((0u, (uint)(StackBuild.UnplacedSampler + k))))];
            foreach (int k in sampled.Intersect(usedImages))
                throw new InvalidOperationException(
                    $"{name}: a pass reads {build.Images[k].Name} through sampled() and touches it as an image too; a texture is one or the other within a pass.");
            if (usedImages.Length > MaxStageBuffers)
                throw new InvalidOperationException($"{name}: a pass touches {usedImages.Length} images; SDL_GPU binds {MaxStageBuffers} a pass.");

            shader = SpirvBindings.ComputeStage(shader, build, Globals.Count, usedImages, sampled, PixelSamplers);
            bool reached = Reaches(used, shader.Spirv, 2);
            if (reached)
                shader = Reached(build, used, shader, shader);

            CheckDeclared(name, shader, 0, PixelSamplers + sampled.Length);
            var wrapped = new CompiledShader(shader.Spirv, shader.Samplers, shader.UniformBuffers, shader.Params, shader.ParamsSize,
                storageBuffers: Globals.Count) { Reached = reached };
            output[p] = new CompiledPass(Named(build, p), wrapped, used, pass.Threads, seen)
            {
                Images = usedImages, ImageAccess = ImageAccess(shader, usedImages), Sampled = sampled, Tile = (width, height),
                OverImage = pass.OverImage, OverMip = pass.OverMip, OverLayer = pass.OverLayer,
                ReadsDepth = SpirvScan.Binds(shader.Spirv, 0, 0), ReadsScreen = SpirvScan.Binds(shader.Spirv, 0, 1),
            };
        }
    }

    private static void CompileDrawsBatch(string name, string source, StackBuild build, List<int> indices, CompiledPass[] output,
        Dictionary<int, CompiledShader>? precompiledDrawFragments = null)
    {
        string stripped = StripComments(source);
        var plainVertexIdx = new List<int>();
        var meshOnlyIdx = new List<int>();
        var shadedFragIdx = new List<int>();
        var shadeInfo = new Dictionary<int, (string Shade, string Args, bool Exits)>();

        foreach (int p in indices)
        {
            BuildPass pass = build.Passes[p];
            (_, _, string? shade, _) = pass.Draw!.Value;
            int[] allTargets = [.. DrawTargets(build.Schedule, p)];
            bool exits = allTargets.Length > 0 && allTargets.All(target => target == BuildDraw.Frame);
            string arguments = "";
            if (shade is not null)
            {
                arguments = pass.Library is not null ? LibraryCallWrap.ShadeArgs(build, pass) : StackShadeArgs(name, source, stripped, pass, shade);
                shadedFragIdx.Add(p);
            }
            shadeInfo[p] = (shade ?? "", arguments, exits);
            if (pass.Mesh is null) plainVertexIdx.Add(p);
            else if (pass.Mesh.Value.Task is null) meshOnlyIdx.Add(p);
        }

        var vertices = new System.Collections.Concurrent.ConcurrentDictionary<int, CompiledShader>();
        var fragments = precompiledDrawFragments is null
            ? new System.Collections.Concurrent.ConcurrentDictionary<int, CompiledShader>()
            : new System.Collections.Concurrent.ConcurrentDictionary<int, CompiledShader>(precompiledDrawFragments);

        RunParallel([
            () =>
            {
                if (plainVertexIdx.Count <= 1) return;
                string placedV = build.Rewrite(source, 0, k => Unplaced + k, reach: 1);
                (string imports, string code, string label) = Split(name, placedV);
                string sharedV = $$"""
                    import xanadu.stage;
                    {{LibraryCallWrap.Imports(plainVertexIdx.Select(p => build.Passes[p]))}}
                    {{imports}}
                    namespace effect0 {
                    #line 1 "{{label}}"
                    {{code}}
                    #line 1 "{{label}} (wrapper)"
                    }
                    #line 1 "{{label}} (wrapper)"
                    {{DrawWrap.DrawQuadStruct}}
                    [[vk::binding(0, 1)]] ConstantBuffer<XanaduDrawQuad> xanaduDrawQuad;
                    struct XanaduDrawVaryings { ItemVaryings item; float3 world : TEXCOORD4; float3 normal : TEXCOORD5; nointerpolation uint triangle : TEXCOORD6; };
                    """;
                string timeline = TimelineClock(placedV, shading: false);
                var entriesV = new (string Entry, string Stage, string Suffix)[plainVertexIdx.Count];
                for (int i = 0; i < plainVertexIdx.Count; i++)
                {
                    int p = plainVertexIdx[i];
                    BuildPass pass = build.Passes[p];
                    (int across, int down, _, _) = pass.Draw!.Value;
                    entriesV[i] = ($"xanaduDrawVertex_{i}", "vertex", DrawWrap.VertexEntry($"xanaduDrawVertex_{i}", placedV, pass.Name, across, down, pass.OrderDepth, shadeInfo[p].Exits, timeline + AutoLaps.Begin(name, pass.Name + " corners", placedV), pass.Parameters, build, pass));
                }
                CompiledShader[] compiledV = CompileWrappedBatch(sharedV, entriesV, 0, 1, []);
                for (int i = 0; i < plainVertexIdx.Count; i++) vertices[plainVertexIdx[i]] = compiledV[i];
            },
            () =>
            {
                if (meshOnlyIdx.Count <= 1) return;
                string placedM = build.Rewrite(source, 0, k => Unplaced + k, reach: 1);
                string sharedM = MeshDrawWrap.BatchHeader(name, placedM, LibraryCallWrap.Imports(meshOnlyIdx.Select(p => build.Passes[p])));
                string strippedM = BuildText.Blank(placedM), timeline = TimelineClock(placedM, shading: false);
                var entriesM = new (string Entry, string Stage, string Suffix)[meshOnlyIdx.Count];
                for (int i = 0; i < meshOnlyIdx.Count; i++)
                {
                    int p = meshOnlyIdx[i];
                    BuildPass pass = build.Passes[p];
                    entriesM[i] = ($"xanaduMeshDraw_{i}", "mesh", MeshDrawWrap.MeshEntry($"xanaduMeshDraw_{i}", i, placedM, strippedM, pass.Name, pass.Mesh!.Value, pass.OrderDepth, pass.OneSided, shadeInfo[p].Exits, timeline, pass.Parameters, build, pass));
                }
                CompiledShader[] compiledM = CompileWrappedBatch(sharedM, entriesM, 0, 1, []);
                for (int i = 0; i < meshOnlyIdx.Count; i++) vertices[meshOnlyIdx[i]] = compiledM[i];
            },
            () =>
            {
                if (precompiledDrawFragments is not null || shadedFragIdx.Count <= 1) return;
                string scanBody = build.Rewrite(source, 1, k => Unplaced + k, sampled: k => StackBuild.UnplacedSampler + k, reach: 3, samplerSet: 2);
                (string imports, string code, string label) = Split(name, scanBody);
                string sharedF = $$"""
                    import xanadu.stage;
                    {{LibraryCallWrap.Imports(shadedFragIdx.Select(p => build.Passes[p]))}}
                    {{imports}}
                    namespace effect0 {
                    #line 1 "{{label}}"
                    {{code}}
                    #line 1 "{{label}} (wrapper)"
                    }
                    #line 1 "{{label}} (wrapper)"
                    {{DrawWrap.DrawBoxStruct}}
                    [[vk::binding({{DrawBoxSlot}}, 3)]] ConstantBuffer<XanaduDrawBox> xanaduDrawBox;
                    struct XanaduDrawVaryings { ItemVaryings item; float3 world : TEXCOORD4; float3 normal : TEXCOORD5; nointerpolation uint triangle : TEXCOORD6; };
                    """;
                string timeline = TimelineClock(scanBody, shading: true);
                var entriesF = new (string Entry, string Stage, string Suffix)[shadedFragIdx.Count];
                for (int i = 0; i < shadedFragIdx.Count; i++)
                {
                    int p = shadedFragIdx[i];
                    BuildPass pass = build.Passes[p];
                    (_, _, _, DrawOutput[] outputs) = pass.Draw!.Value;
                    var info = shadeInfo[p];
                    entriesF[i] = ($"xanaduDrawFragment_{i}", "fragment", DrawWrap.FragmentEntry($"xanaduDrawFragment_{i}", $"XanaduDrawn_{i}", scanBody, info.Shade, info.Args, outputs, pass.DepthField, pass.Blend, pass.Opaque, pass.OrderDepth, pass.Mesh is not null, info.Exits, timeline + AutoLaps.Begin(name, info.Shade, scanBody), pass));
                }
                CompiledShader[] compiledF = CompileWrappedBatch(sharedF, entriesF, 2, 3, []);
                for (int i = 0; i < shadedFragIdx.Count; i++) fragments[shadedFragIdx[i]] = compiledF[i];
            },
        ]);

        try
        {
            System.Threading.Tasks.Parallel.ForEach(indices, p =>
                output[p] = CompileDraw(name, source, build, p,
                    precompiledVertex: vertices.GetValueOrDefault(p),
                    precompiledFragment: fragments.GetValueOrDefault(p)));
        }
        catch (AggregateException ae) { System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(ae.Flatten().InnerExceptions[0]); }
    }

    private static string StackShadeArgs(string name, string source, string stripped, BuildPass pass, string shade)
    {
        Match shadeAt = Regex.Match(stripped, $@"\b\w+\s+{Regex.Escape(shade)}\s*\(([^)]*)\)");
        if (!shadeAt.Success)
            throw new InvalidOperationException($"{Where(name, source, pass.Start)}: error: {pass.Name} is shaded by {shade}, so declare float4 {shade}(ItemInput i).");
        string arguments = DrawWrap.ShadeArgs(shadeAt.Groups[1].Value, pass.Parameters, out string problem);
        if (problem.Length > 0)
            throw new InvalidOperationException($"{Where(name, source, shadeAt.Index)}: error: {problem.Replace("shade", shade)}");
        return arguments;
    }
}
