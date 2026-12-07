using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Xanadu.Core.Rendering;

namespace Xanadu.Slang;

/// <summary>A graph's draw, compiled: its vertex stage (the grid, moved by its deform) and its fragment stage (its shade).</summary>
public sealed record CompiledDraw(CompiledShader Vertex, CompiledShader Fragment, int Across, int Down)
{
    /// <summary>The graph's images its shade reads (by their place), in the order they bind: read-only, after its samplers.</summary>
    public int[] Reads { get; init; } = [];

    /// <summary>The graph's images its shade reads through <c>sampled()</c>, bound as samplers in set 2 from <see cref="SamplerBase"/>.</summary>
    public int[] Sampled { get; init; } = [];

    /// <summary>What its vertex (or mesh) stage does with each of the vertex's <c>StackBuffers</c>, in the same order.</summary>
    public GraphAccess[] VertexAccess { get; init; } = [];

    /// <summary>What its fragment stage does with each of the fragment's <c>StackBuffers</c>, in the same order.</summary>
    public GraphAccess[] FragmentAccess { get; init; } = [];

    /// <summary>First fragment sampler binding in set 2 for <see cref="Sampled"/> (after item, screen, depth, and any custom samplers).</summary>
    public int SamplerBase { get; init; } = 3;

    /// <summary>Whether its shade reads <c>sampleScreen</c>.</summary>
    public bool ReadsScreen { get; init; }

    /// <summary>Whether its shade reads <c>sampleDepth</c>.</summary>
    public bool ReadsDepth { get; init; }

    /// <summary>A draw with a <c>blend:</c>: its triangles test the depth and never write it (glows).</summary>
    public bool Translucent { get; init; }

    /// <summary>
    /// Its <c>blend:</c>: how it goes onto its targets, over its material's blend when it is an exit; null for the
    /// material's (an exit) or none (an image draw overwrites).
    /// </summary>
    public BlendMode? Blend { get; init; }

    /// <summary>The uint buffer counting its copies on the GPU (its place in the graph's buffers), or -1: its call says how many.</summary>
    public int CopiesBuffer { get; init; } = -1;

    /// <summary>Marked <c>[Opaque]</c>: writes the depth, overwrites its target, never discards; drawable depth only.</summary>
    public bool Opaque { get; init; }

    /// <summary>Marked <c>[OrderDepth]</c>: its deform's depth is its z in the slice, 0..1, kept exactly.</summary>
    public bool OrderDepth { get; init; }

    /// <summary>Covers the box (<c>present</c>'s): the host hands it the item's box as its quad, so it covers the box's pixels.</summary>
    public bool CoversBox { get; init; }

    /// <summary>
    /// A mesh draw (<c>[MeshDraw]</c>): its "vertex" stage is a mesh shader, a workgroup a copy, which the device layer
    /// (HostCore/Native/device_layer.c) makes a mesh stage and whose draws it issues as mesh tasks.
    /// </summary>
    public bool Mesh { get; init; }

    /// <summary>A mesh draw with <c>task:</c>: its draws launch task workgroups, one for every 32 copies.</summary>
    public bool Task { get; init; }

    /// <summary>Hardware stencil test/write mode for this draw.</summary>
    public StencilMode Stencil { get; init; }

    /// <summary>Whether to clear the stencil plane to 0 at the start of this draw pass.</summary>
    public bool StencilClear { get; init; }

    /// <summary>The vertices it draws: two triangles a cell; for a mesh draw, its workgroups a copy (one).</summary>
    public uint Vertices => Mesh ? 1 : (uint)(Across * Down * 6);

    /// <summary>The workgroups a task draw of <paramref name="copies"/> copies launches: one for every 32.</summary>
    public static uint TaskGroups(uint copies) => (copies + MeshDrawWrap.TaskThreads - 1) / MeshDrawWrap.TaskThreads;
}

/// <summary>
/// A graph's draws (<c>[Draw(across, down, shade: fn)] ItemVertex name(ItemVertex v)</c>): a grid of triangles over the
/// item's quad, made from the vertex index (no vertex buffer), moved by <c>name</c> as a deform moves corners, coloured
/// by <c>fn</c> as shade colours pixels, into the images its call names, one for each output <c>fn</c> returns
/// (<see cref="DrawOutput"/>): its colour, or each field of a struct, such as xanadu.light's <c>IdTexels</c>. They test
/// and write the item's own draw depth, cleared before its first draw, so the nearest surface wins whatever the order.
/// The images are the item's box, so the box's corner reaches the fragment to put its position back on the target.
/// Bindings as a stack's deform and shade have them: vertex set 0 the depth sampler then the globals, set 1 the view at
/// 0, the values at 1 and the frame at 2; fragment set 2 the samplers then the globals, set 3 the frame at 0, the values
/// at 1 and the box at 2; the graph's buffers a stage reads after its globals. <c>copies:</c> draws the grid again per copy,
/// <c>copy</c> its number in both stages.
/// </summary>
public static partial class SlangShaders
{
    /// <summary>A draw fragment's uniform slot for the item's box corner on the target (set 3): its images are the box's size.</summary>
    public const int DrawBoxSlot = 2;

    private static void UnifyPickedDraws(string name, string source, StackBuild build, CompiledPass[] passes, HashSet<int> set)
    {
        int[] sharedReads = [.. set.SelectMany(p => passes[p].Drawn!.Reads).Distinct().Order()];
        int[] sharedSampled = [.. set.SelectMany(p => passes[p].Drawn!.Sampled).Distinct().Order()];
        if (sharedReads.Intersect(sharedSampled).FirstOrDefault(-1) is var conflict and >= 0)
            throw new InvalidOperationException($"{name}: GPU-picked draws touch {build.Images[conflict].Name} both as an image and through sampled(); a texture is one or the other within a pass.");
        bool vReach = set.Any(p => passes[p].Drawn!.Vertex.Reached), fReach = set.Any(p => passes[p].Drawn!.Fragment.Reached);
        foreach (int p in set)
        {
            CompiledDraw d = passes[p].Drawn!;
            if (!d.Reads.SequenceEqual(sharedReads) || !d.Sampled.SequenceEqual(sharedSampled) || d.Vertex.Reached != vReach || d.Fragment.Reached != fReach)
                passes[p] = CompileDraw(name, source, build, p, sharedReads, sharedSampled, vReach, fReach);
        }
    }

    private static CompiledPass CompileDraw(string name, string source, StackBuild build, int p,
        int[]? forcedReads = null, int[]? forcedSampled = null, bool forceVertexReach = false, bool forceFragmentReach = false,
        CompiledShader? precompiledVertex = null, CompiledShader? precompiledFragment = null)
    {
        BuildPass pass = build.Passes[p];
        (int across, int down, string? shade, DrawOutput[] outputs) = pass.Draw!.Value;
        string code = StripComments(source);
        Match shadeAt = shade is null ? Match.Empty : Regex.Match(code, $@"\b\w+\s+{Regex.Escape(shade)}\s*\(([^)]*)\)");
        string arguments = "";
        if (shade is not null)
        {
            if (!shadeAt.Success)
                throw new InvalidOperationException($"{Where(name, source, pass.Start)}: error: {pass.Name} is shaded by {shade}, so declare float4 {shade}(ItemInput i).");
            arguments = DrawWrap.ShadeArgs(shadeAt.Groups[1].Value, pass.Parameters, out string problem);
            if (problem.Length > 0)
                throw new InvalidOperationException($"{Where(name, source, shadeAt.Index)}: error: {problem.Replace("shade", shade)}");
        }
        // Only what lands on the frame goes through the IDE's camera; draws into images keep their pixels.
        int[] allTargets = [.. DrawTargets(build.Schedule, p)];
        bool exits = allTargets.Length > 0 && allTargets.All(target => target == BuildDraw.Frame);

        // The vertex stage: the graph's buffers it reads are reached through pointers (set 1 uniform 3).
        CompiledShader Vertex(string placed, string[]? more = null) => CompileWrapped(pass.Mesh is { } mesh
                ? MeshDrawWrap.Wrap(name, placed, pass.Name, mesh, pass.OrderDepth, pass.OneSided, exits, pass.Parameters)
                : WrapDrawVertex(name, placed, pass.Name, across, down, pass.OrderDepth, exits, pass.Parameters),
            pass.Mesh is null ? "xanaduDrawVertex" : MeshDrawWrap.Entry, pass.Mesh is null ? "vertex" : "mesh", 0, 1,
            more ?? [], task: pass.Mesh?.Task is null ? null : MeshDrawWrap.TaskEntry);
        CompiledShader vertex = precompiledVertex ?? Vertex(build.Rewrite(source, 0, k => Unplaced + k, reach: 1));
        vertex = SpirvBindings.VertexStage(vertex, Globals.Count, allowDepth: false);
        CheckNoImages(name, pass.Name, build, vertex, 0);
        (int[] vertexBuffers, GraphAccess[] vertexAccess) = SpirvListAccess.Scan(vertex.Spirv, 1, build.Buffers.Count);
        bool vertexReached = forceVertexReach || Reaches(vertexBuffers, vertex.Spirv, 1);
        if (vertexReached)
            vertex = Reached(build, vertexBuffers, vertex, vertex);
        CheckStageBuffers(name, pass.Name, Globals.Count, build, vertexBuffers);
        int vertexGlobals = CheckDeclared(name, vertex, 0, 1);
        if (SpirvScan.BindsSet(vertex.Spirv, 2) || SpirvScan.BindsSet(vertex.Spirv, 3) || SpirvScan.Binds(vertex.Spirv, 0, 0))
            throw new InvalidOperationException($"{Where(name, source, pass.Start)}: error: a draw's {pass.Name} can't read textures or the depth.");

        CompiledShader fragment;
        int[] reads = [], sampled = [], fragmentBuffers = [];
        GraphAccess[] fragmentAccess = [];
        bool fragmentReached = false, readsScreen = false, readsDepth = false;
        int fragmentGlobals = 0, samplerBase = 3;
        if (shade is null)
        {
            fragment = CompileWrapped("[shader(\"fragment\")]\nvoid xanaduDrawFragment() {}", "xanaduDrawFragment", "fragment", 2, 3, []);
        }
        else
        {
            // The fragment stage: the images the shade reads (storage or sampled()), found with everything out of sight,
            // then placed in set 2 in SPIR-V: sampled() images after own samplers, read-only storage textures after those, then globals.
            samplerBase = StorageBinding(source);
            CompiledShader Fragment(string placed, string[]? more = null) => CompileWrapped(WrapDrawFragment(name, placed, shade, arguments, outputs, pass.DepthField, pass.Blend, pass.Opaque, pass.OrderDepth, pass.Mesh is not null, exits),
                "xanaduDrawFragment", "fragment", 2, 3, more ?? []);
            string scanBody = build.Rewrite(source, 1, k => Unplaced + k, sampled: k => StackBuild.UnplacedSampler + k, reach: 3, samplerSet: 2);
            fragment = precompiledFragment ?? Fragment(scanBody);
            reads = forcedReads ?? [.. Enumerable.Range(0, build.Images.Count).Where(k => SpirvScan.Binds(fragment.Spirv, 1, StackBuild.UnplacedImage + k))];
            sampled = forcedSampled ?? [.. Enumerable.Range(0, build.Images.Count).Where(k => SpirvScan.Binds(fragment.Spirv, 2, StackBuild.UnplacedSampler + k))];
            foreach (int k in reads)
                if (build.Images[k].Depth)
                    throw new InvalidOperationException(
                        $"{Where(name, source, shadeAt.Index)}: error: {build.Images[k].Name} is a [Depth] image; draw into it and read it through sampled({build.Images[k].Name}, ...).");
            foreach (int k in sampled.Intersect(reads))
                throw new InvalidOperationException(
                    $"{Where(name, source, shadeAt.Index)}: error: {shade} reads {build.Images[k].Name} through sampled() and touches it as an image too; a texture is one or the other within a pass.");
            (fragmentBuffers, fragmentAccess) = SpirvListAccess.Scan(fragment.Spirv, 3, build.Buffers.Count);
            fragmentReached = forceFragmentReach || Reaches(fragmentBuffers, fragment.Spirv, 3);
            int storageBase = samplerBase + sampled.Length;
            fragment = SpirvBindings.DrawFragmentStage(fragment, build, Globals.Count, samplerBase, reads, sampled);
            if (reads.Length > 0 || sampled.Length > 0)
            {
                if (SpirvImages.Writes(fragment.Spirv))
                    throw new InvalidOperationException($"{Where(name, source, shadeAt.Index)}: error: a draw's {shade} reads images but can't write them; return what it makes as an output.");
                foreach (int target in allTargets)
                    if (reads.Contains(target) || sampled.Contains(target))
                        throw new InvalidOperationException(
                            $"{Where(name, source, shadeAt.Index)}: error: {pass.Name} draws into {build.Images[target].Name}, so its {shade} can't read it too.");
            }
            if (fragmentReached)
                fragment = Reached(build, fragmentBuffers, fragment, fragment);

            CheckStageBuffers(name, shade, Globals.Count, build, fragmentBuffers);
            fragmentGlobals = CheckDeclared(name, fragment, 2, storageBase + reads.Length);
            readsScreen = SpirvScan.Binds(fragment.Spirv, 2, 1);
            readsDepth = SpirvScan.Binds(fragment.Spirv, 2, FragmentDepth);
        }

        var drawn = new CompiledDraw(
            new CompiledShader(vertex.Spirv, vertex.Samplers, vertex.UniformBuffers, vertex.Params, vertex.ParamsSize,
                vertexGlobals) { StackBuffers = vertexBuffers, Reached = vertexReached },
            new CompiledShader(fragment.Spirv, fragment.Samplers, fragment.UniformBuffers, fragment.Params, fragment.ParamsSize,
                fragmentGlobals) { StackBuffers = fragmentBuffers, Reached = fragmentReached },
            across, down) { Reads = reads, Sampled = sampled, VertexAccess = vertexAccess, FragmentAccess = fragmentAccess, SamplerBase = samplerBase, ReadsScreen = readsScreen, ReadsDepth = readsDepth,
            CopiesBuffer = pass.CopiesBuffer, Translucent = pass.Translucent, Blend = pass.Blend, CoversBox = pass.CoversBox,
            Opaque = pass.Opaque, OrderDepth = pass.OrderDepth, Mesh = pass.Mesh is not null, Task = pass.Mesh?.Task is not null,
            Stencil = pass.Stencil, StencilClear = pass.StencilClear };
        return new CompiledPass(Named(build, p), drawn.Fragment, [], 1, []) { Drawn = drawn, Sampled = sampled, ReadsScreen = readsScreen, ReadsDepth = readsDepth };
    }

    /// <summary>Every image a call of draw <paramref name="pass"/> draws into, wherever the schedule calls it.</summary>
    private static IEnumerable<int> DrawTargets(IEnumerable<BuildStep> steps, int pass)
    {
        foreach (BuildStep step in steps)
        {
            IEnumerable<int> found = step switch
            {
                BuildDraw draw when draw.Pass == pass => draw.Depth >= 0 ? [.. draw.Targets, draw.Depth] : draw.Targets,
                BuildPicked picked when picked.IsDraw && picked.Passes.Contains(pass) => picked.Depth >= 0 ? [.. picked.Targets!, picked.Depth] : picked.Targets!,
                BuildBranch branch => DrawTargets(branch.Yes, pass).Concat(DrawTargets(branch.No, pass)),
                BuildLoop loop => DrawTargets(loop.Body, pass),
                _ => [],
            };
            foreach (int target in found)
                yield return target;
        }
    }

    /// <summary>Output <paramref name="k"/>'s channels in its target: none when it has the target alone, else <c>.yz</c> and so on.</summary>
    private static string Channels(DrawLayout layout, int k, DrawOutput output) =>
        layout.In(layout.Slots[k].Target).Count() == 1 ? "" : "." + DrawLayout.Swizzle(layout.Slots[k].Channel, output.Texel.Channels);

    /// <summary>The grid's corners, from the vertex index, each moved by the draw's deform and put in the graph's depth.</summary>
    private static string WrapDrawVertex(string name, string source, string deform, int across, int down, bool orderDepth, bool exits, BuildParameter[]? parameters = null)
    {
        // The deform's depth as the canvas squashes it (pixels into the screen), or as it is (its place in the order).
        string z = orderDepth ? "d.depth" : "(0.5 + 0.5 * d.depth / (abs(d.depth) + 1024.0))";
        string drawArgs = DrawWrap.ScalarArgs(parameters ?? [], "xanaduDrawQuad");
        (string imports, string code, string label) = Split(name, source);
        return $$"""
            import xanadu.stage;
            {{imports}}
            namespace effect0 {
            #line 1 "{{label}}"
            {{code}}
            #line 1 "{{label}} (wrapper)"
            }
            #line 1 "{{label}} (wrapper)"
            // The item's quad on the target: its corner and sides; the slice of depth it lands in, 0..1 for
            // the item's own draw depth, the item's slice of the canvas depth for a draw onto the frame; and the first
            // copy drawn, a call drawing a range of its copies.
            {{DrawWrap.DrawQuadStruct}}
            [[vk::binding(0, 1)]] ConstantBuffer<XanaduDrawQuad> xanaduDrawQuad;
            // What a draw hands its shade beyond an item's: the 3D point and facing its deform set.
            struct XanaduDrawVaryings { ItemVaryings item; float3 world : TEXCOORD4; float3 normal : TEXCOORD5; nointerpolation uint triangle : TEXCOORD6; };
            [shader("vertex")]
            XanaduDrawVaryings xanaduDrawVertex(uint index : SV_VertexID, uint instance : SV_InstanceID)
            {
                vertexClock();
                {{PreviewCamera.Set(source, exits)}}
                // Copies come as instances or, drawn flat, one after another in the vertex index.
                copy = xanaduDrawQuad.firstCopy + instance + index / {{across * down * 6}};
                index %= {{across * down * 6}};
                {{TimelineClock(source, shading: false)}}
                {{AutoLaps.Begin(name, deform + " corners", source)}}
                uint cell = index / 6, k = index % 6;
                float2 corner = float2((0x1A >> k) & 1, (0x34 >> k) & 1);
                float2 uv = (float2(cell % {{across}}, cell / {{across}}) + corner) / float2({{across}}, {{down}});
                XanaduDrawQuad q = xanaduDrawQuad;
                float2 position = q.corner + uv.x * q.xAxis + uv.y * q.yAxis;
                float2 size = float2(length(q.xAxis), length(q.yAxis));
                boxSize = size;
                ItemVertex v = { position, uv, float4(1.0), uv * size, canvasFrom(q.xAxis, q.yAxis, q.corner, uv), index, 0.0, float3(0.0), float3(0.0) };
                ItemVertex d = effect0::{{deform}}(v{{drawArgs}});
                ItemVaryings o = varyings(d);
                // The deform's depth in 0..1, nearer smaller (tested less-or-equal), then into the slice.
                o.position.z = q.slice.x + q.slice.y * {{z}};
                o.rest = position;
                o.instance = copy;
                XanaduDrawVaryings drawn = { o, d.world, d.normal, index / 3 };
                return drawn;
            }
            """;
    }

    /// <summary>
    /// The draw's shade, one target an output (<see cref="DrawOutput"/>): its colour, discarded where it adds nothing (the
    /// alpha 0, or every channel 0 when it is premultiplied, where a 0 alpha is light added), or
    /// each field of the struct it returns, in order. The input's depth is the pixel's, pixels into the screen; a
    /// <paramref name="depth"/> field puts its own back into the slice as the vertex stage puts a corner's.
    /// </summary>
    private static string WrapDrawFragment(string name, string source, string shade, string arguments, DrawOutput[] outputs, string? depth,
        BlendMode? blend, bool opaque, bool orderDepth, bool mesh, bool exits)
    {
        // Pixels into the screen from z (out of the slice, then z = 0.5 + 0.5 d / (|d| + 1024) undone), or z in the slice as it is.
        string unsquash = orderDepth ? "i.depth = r * 0.5 + 0.5;" : "i.depth = r * 1024.0 / max(1.0 - abs(r), 1e-6);";
        string empty = blend == BlendMode.Premultiplied ? "all(shown == 0.0)" : "shown.a <= 0.0";
        (string imports, string code, string label) = Split(name, source);
        DrawLayout layout = DrawLayout.Of(outputs);
        bool voidReturn = outputs.Length == 0 && depth is null;
        string fields = string.Join(" ", layout.Targets.Select((type, t) => $"{type} o{t} : SV_Target{t};"))
                        + (depth is null ? "" : " float xanaduDepth : SV_Depth;");
        string written = voidReturn
            ? "effect0::SHADE(ARGUMENTS);"
            : layout.Packs
            // Packed: each target starts at zero and each output fills its channels.
            ? "let made = effect0::SHADE(ARGUMENTS);\n"
              + string.Join("\n", layout.Targets.Select((type, t) => $"    o.o{t} = ({type})0;"))
              + "\n" + string.Join("\n", outputs.Select((output, k) =>
                  $"    o.o{layout.Slots[k].Target}{Channels(layout, k, output)} = made.{output.Field};"))
              + (depth is null ? "" : $"\n    o.xanaduDepth = xanaduDrawBox.slice.x + xanaduDrawBox.slice.y * (0.5 + 0.5 * made.{depth} / (abs(made.{depth}) + 1024.0));")
            : outputs[0] is { Field: null, Type: not "float4" }
            ? "o.o0 = effect0::SHADE(ARGUMENTS);"
            : outputs[0].Field is null && opaque
            ? "o.o0 = effect0::SHADE(ARGUMENTS);"
            : outputs[0].Field is null
            ? """
              float4 shown = effect0::SHADE(ARGUMENTS);
                  if (EMPTY)
                      discard;
                  o.o0 = shown;
              """
            : "let made = effect0::SHADE(ARGUMENTS);\n" + string.Join("\n", outputs.Select((output, k) => $"    o.o{k} = made.{output.Field};"))
              + (depth is null ? "" : $"\n    o.xanaduDepth = xanaduDrawBox.slice.x + xanaduDrawBox.slice.y * (0.5 + 0.5 * made.{depth} / (abs(made.{depth}) + 1024.0));");
        written = written.Replace("SHADE", shade).Replace("ARGUMENTS", arguments).Replace("EMPTY", empty);
        string returnStruct = voidReturn ? "" : $"struct XanaduDrawn {{ {fields} }};";
        string returnType = voidReturn ? "void" : "XanaduDrawn";
        string bodyTail = voidReturn ? written : $"XanaduDrawn o;\n    {written}\n    return o;";
        return $$"""
            import xanadu.stage;
            {{imports}}
            namespace effect0 {
            #line 1 "{{label}}"
            {{code}}
            #line 1 "{{label}} (wrapper)"
            }
            #line 1 "{{label}} (wrapper)"
            // Where the fragment is: a draw into images renders them the box's size, so its position is the box's
            // and `shift` (the box's corner) puts it back on the target; a draw onto the frame isn't shifted.
            // `origin` is the box's corner, for the texel in the item's images; `corner` and the axes the item's
            // quad at rest, so `i.rest` is the item's whatever uv the triangles carry (a mesh's own).
            {{DrawWrap.DrawBoxStruct}}
            [[vk::binding({{DrawBoxSlot}}, 3)]] ConstantBuffer<XanaduDrawBox> xanaduDrawBox;
            {{returnStruct}}
            struct XanaduDrawVaryings { ItemVaryings item; float3 world : TEXCOORD4; float3 normal : TEXCOORD5; nointerpolation uint triangle : TEXCOORD6; };
            [shader("fragment")]
            {{returnType}} xanaduDrawFragment(XanaduDrawVaryings drawn, bool front : SV_IsFrontFace{{(mesh ? ", uint primitive : SV_PrimitiveID" : "")}})
            {
                {{PreviewCamera.Set(source, exits)}}
                ItemVaryings v = drawn.item;
                copy = v.instance;
                // A mesh draw's corners are shared, so its triangle comes per triangle (the mesh stage writes it).
                drawnTriangle = {{(mesh ? "primitive" : "drawn.triangle")}};
                frontFacing = !front;   // the grid winds clockwise on a y-down target, which the default front face calls back
                v.position.xy += xanaduDrawBox.shift;
                // The texel under the pixel in the item's images, as a pixel pass has it.
                group.pixel = uint2(max(unviewed(v.position.xy) - xanaduDrawBox.origin, 0.0));
                boxSize = float2(length(xanaduDrawBox.xAxis), length(xanaduDrawBox.yAxis));
                ItemInput i = input(v);
                float r = (v.position.z - xanaduDrawBox.slice.x) / max(xanaduDrawBox.slice.y, 1e-9) * 2.0 - 1.0;
                {{unsquash}}
                Canvas quad = canvasFrom(xanaduDrawBox.xAxis, xanaduDrawBox.yAxis, xanaduDrawBox.corner, float2(0.0));
                i.rest = canvasFrom(quad.xAxis, quad.yAxis, quad.corner, quad.uvAt(i.pixel));
                i.world = drawn.world;
                i.normal = drawn.normal;
                shading = i;
                {{TimelineClock(source, shading: true)}}
                {{AutoLaps.Begin(name, shade, source)}}
                {{bodyTail}}
            }
            """;
    }
}
