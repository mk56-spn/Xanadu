using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Xanadu.Core.Rendering;

namespace Xanadu.Slang;

/// <summary>
/// A list a graph declares: <c>[Size(n)] List&lt;T&gt; name;</c>, kept on the GPU from frame to frame, or <c>[Host]</c> before it: the same, filled by the host from the material's buffer of that name
/// (<c>CanvasMaterial.Lists</c>) whenever that changes, for the passes to read.
/// </summary>
/// <param name="Count">Elements, from the size expression; 0 for a list the host sizes at run time (<see cref="HostSized"/>).</param>
/// <param name="Start">Where its declaration starts in the body (the attribute), for the rewrite.</param>
/// <param name="End">Just past its <c>;</c>.</param>
/// <param name="Host">Marked <c>[Host]</c>: the host writes it.</param>
/// <param name="Cached">Marked <c>[Cached]</c> before it: the passes writing it run only when it goes stale (just made, or
/// the material's values moved), so a mesh built from values is built once, not every frame.</param>
/// <param name="Bundle">The <see cref="BuildBundle"/> it is a part of, by name; null for a list of its own.</param>
/// <param name="Shared">Marked <c>[Shared]</c>: the frame's one list of this name and type, whatever material declares it.</param>
/// <param name="Stored">A <c>Stored&lt;T&gt; name;</c>: one T, kept like a list of one, used by its plain name (<c>book.written</c>).</param>
/// <param name="Source">For a <c>[History(list)] List&lt;T&gt; name;</c>, the list (its place) it is last frame's of; -1 otherwise.
/// The runner swaps the two once a frame, before the graph's first node, so the source starts with what it held two frames ago.</param>
/// <param name="Reported">Marked <c>[Reported]</c>: the host reads it back each frame, a few frames late, into the material's
/// <c>Reports</c> (no wait on the GPU): a count the CPU sizes something by, never data it draws from.</param>
public sealed record BuildBuffer(string Name, string Type, long Count, bool Coherent, int Start, int End, bool Host = false, bool Cached = false,
    string? Bundle = null, bool Shared = false, bool Stored = false, int Source = -1, bool Reported = false)
{
    /// <summary>Declared with no <c>[Size]</c>: the host sets its length at run time (<c>CanvasMaterial.SizeBuffer</c>); its compiled bytes are one element's.</summary>
    public bool HostSized => Count == 0;
}

/// <summary>
/// A pass a BUILD brick declares: <c>[Pass(threads, over: n)]</c> (a thread per element of n, the
/// extra threads of the last group turned away) or <c>[Pass(threads, groups: g)]</c> (g whole
/// groups, every thread run: what code with barriers needs), on <c>void name(uint i, uint …)</c>.
/// A library's pass (<see cref="Library"/>) is one call's use of it: the brick buffers that call
/// lends it are <see cref="Bound"/>, so each distinct lending is a pass of its own.
/// </summary>
/// <param name="Parameters">The parameters after <c>i</c>: what a schedule's call passes.</param>
/// <param name="Start">Where its <c>[Pass]</c> attribute starts in the body; <paramref name="End"/> is just past it.
/// For a library's pass as called, both are where build() first calls it.</param>
public sealed record BuildPass(string Name, int Threads, BuildExpression? Over, BuildExpression? Groups, BuildParameter[] Parameters,
    int Start, int End)
{
    /// <summary>The number parameters after <c>i</c>, by name, in order: what the pass frame's arguments carry.</summary>
    public string[] Arguments { get; } = [.. Parameters.Where(parameter => parameter.IsNumber).Select(parameter => parameter.Name)];

    /// <summary>Which of <see cref="Arguments"/> are floats, carried as their bits.</summary>
    public bool[] Floats { get; } = [.. Parameters.Where(parameter => parameter.IsNumber).Select(parameter => parameter.Scalar == "float")];

    /// <summary>For a library pass taking blocks, the declared blocks its call lends, in order (<c>sparks</c>, <c>wind</c>).</summary>
    public BuildBundle[] Blocks { get; init; } = [];

    /// <summary>A draw's <c>copies:</c>, worked out when lowered; null for one copy, or when <see cref="CopiesBuffer"/> counts them.</summary>
    public BuildExpression? Copies { get; init; }

    /// <summary>A draw's <c>copies:</c> when it is a bare name, which may be a buffer's.</summary>
    public string? CopiesName { get; init; }

    /// <summary>A draw with a <c>blend:</c>: it tests the depth and never writes it, so what it blends shows through.</summary>
    public bool Translucent { get; init; }

    /// <summary>A draw's <c>blend:</c>; null when it has none.</summary>
    public BlendMode? Blend { get; init; }

    /// <summary>
    /// A draw marked <c>[Opaque]</c>: it writes the depth, overwrites its target and never discards, so nothing it covers
    /// costs a pixel after it (the canvas's pre-pass); it can be drawn depth only.
    /// </summary>
    public bool Opaque { get; init; }

    /// <summary>A draw marked <c>[OrderDepth]</c>: its deform's <c>depth</c> is its z in the slice, 0..1 nearer first, kept exactly.</summary>
    public bool OrderDepth { get; init; }

    /// <summary>A mesh draw marked <c>[OneSided]</c>: triangles facing away from the target are dropped.</summary>
    public bool OneSided { get; init; }

    /// <summary>A draw marked <c>[CoversBox]</c>: its grid covers the item's box on the target instead of its quad.</summary>
    public bool CoversBox { get; init; }

    /// <summary>Hardware stencil test/write mode (<c>[StencilVolume]</c>, <c>[StencilEqual]</c>, <c>[StencilNotEqual]</c>).</summary>
    public StencilMode Stencil { get; init; }

    /// <summary>Marked <c>[StencilClear]</c>: clears the depth-stencil target's stencil plane to 0 before drawing.</summary>
    public bool StencilClear { get; init; }

    /// <summary>A draw's shade field marked <c>: SV_Depth</c>, written as the pixel's depth; null when it writes the grid's.</summary>
    public string? DepthField { get; init; }

    /// <summary>The uint buffer whose first element counts a draw's copies on the GPU (its place in the buffers), or -1.</summary>
    public int CopiesBuffer { get; init; } = -1;

    /// <summary>A pass's <c>over:</c> or <c>groups:</c> when a bare name, which may be a buffer's or <c>[Copies]</c> block's.</summary>
    public string? OverName { get; init; }

    /// <inheritdoc cref="OverName"/>
    public string? GroupsName { get; init; }

    /// <summary>The uint buffer whose first element counts a pass's elements (<c>over:</c>) on the GPU, or -1.</summary>
    public int OverBuffer { get; init; } = -1;

    /// <summary>The uint buffer whose first element counts a pass's workgroups (<c>groups:</c>) on the GPU, or -1.</summary>
    public int GroupsBuffer { get; init; } = -1;

    /// <summary>Whether this pass is sized on the GPU and dispatched indirectly.</summary>
    public bool Indirect => OverBuffer >= 0 || GroupsBuffer >= 0;

    /// <summary>The library module it comes from; null for the brick's own.</summary>
    public StackLibrary? Library { get; init; }

    /// <summary>For a library's pass, the brick buffer (its place in <see cref="StackBuild.Buffers"/>) each buffer parameter gets, in order.</summary>
    public int[] Bound { get; init; } = [];

    /// <summary>
    /// A pixel pass (<c>[Pixels(w, h)]</c>): compute over the item's pixels on the target in tiles of w × h, called as
    /// <c>trace</c> is, with <c>ItemInput</c> and <c>Canvas</c>; null for a pass over elements or groups.
    /// </summary>
    public (int Width, int Height)? Pixels { get; init; }

    /// <summary>The image a pixel pass runs over (<c>over: name</c>), as written; null for the item's box.</summary>
    public string? PixelsOver { get; init; }

    /// <summary><see cref="PixelsOver"/>'s place in <see cref="StackBuild.Images"/>, or -1 for the item's box.</summary>
    public int OverImage { get; init; } = -1;

    /// <summary>The mip level a pixel pass writes when <c>over:</c> names a mipmapped image (0 by default).</summary>
    public int OverMip { get; init; }

    /// <summary>The array layer a pixel pass writes when <c>over:</c> names an <c>ImageArray</c> (0 by default).</summary>
    public int OverLayer { get; init; }

    /// <summary>
    /// A draw (<c>[Draw]</c>): its grid's cells, the function that shades it (null for a depth-only draw), and the targets
    /// that writes, from its return type; null for a compute pass.
    /// </summary>
    public (int Across, int Down, string? Shade, DrawOutput[] Outputs)? Draw { get; init; }

    /// <summary>
    /// A mesh draw (<c>[MeshDraw(corners, triangles, …)]</c>): the most each workgroup makes, and the function giving a
    /// workgroup its own counts (<c>counts:</c>, null for the most), and its task function (<c>task:</c>, null for none:
    /// a workgroup a copy); its <see cref="Draw"/> is 1 × 1.
    /// </summary>
    public (int Corners, int Triangles, string? Counts, string? Task)? Mesh { get; init; }

    /// <summary>A pixel pass's parameters as written, for its call.</summary>
    public string Signature { get; init; } = "";

    /// <summary>What build() calls it: <c>link</c>, or <c>bvh.link</c> for a library's.</summary>
    public string Called => Parameters.FirstOrDefault(parameter => !parameter.IsNumber)?.Block is not null ? $"{Blocks[0].Name}.{Name}"
        : Library is null ? Name : $"{Library.Name}.{Name}";
}

/// <summary>
/// A stack's BUILD brick (<see cref="StackRole.Graph"/>), read: the buffers it keeps, the
/// passes it declares and the <c>build()</c> schedule that orders them. The schedule never
/// runs on the GPU: the CPU walks it every frame (its loops and ifs over constants, uniforms
/// and loop variables) and each call becomes a compute pass of its own, since SDL_GPU orders
/// storage writes between passes. The wrapper places every buffer (<see cref="Rewrite"/>):
/// authors never write a binding. <c>build()</c> may also call a library's passes and
/// schedules (<see cref="StackLibrary"/>), lending them the brick's buffers by name.
/// </summary>
public sealed partial class StackBuild
{
    /// <summary>The lists the host fills: words, typeset text, design spaces (<see cref="HostLiterals"/>).</summary>
    public HostList[] Filled { get; set; } = [];

    /// <summary>The most passes one frame's schedule may run.</summary>
    public const int MaxCalls = 1024;

    /// <summary>Where a stage that doesn't touch the images puts them: past anything bound.</summary>
    public const int UnplacedImage = 96;

    /// <summary>Where a sampled image's sampler goes in set 0 before a pixel pass places it: past anything bound.</summary>
    public const int UnplacedSampler = 160;

    /// <summary>
    /// Where the sampler stands that <c>sampled(image)</c> hands out when it can't name one: outside a <c>[Pixels]</c> pass,
    /// or on an image that isn't one of the graph's own. A stage that reaches it is refused (<see cref="Unsampled"/>).
    /// Reflection lists no sampler from here up (this, and the unplaced ones past it): declared in every stage, they
    /// would otherwise count towards the samplers a pipeline is made with.
    /// </summary>
    public const int NoSampler = UnplacedSampler - 1;

    /// <summary>Why a stage can't run: it reads a <c>sampled(image)</c> handle where no sampler stands behind it.</summary>
    public const string Unsampled =
        "sampled(image) hands out the image's sampler only in a [Pixels] or [Draw] pass, naming one of the graph's float4 or [Depth] images (sampled(glow)); "
        + "pass what it returns to helpers. Elsewhere read with sampled(image, at, size).";

    /// <summary>Whether image <paramref name="k"/> can be read through a sampler: a float/float2/float4 or <c>[Depth]</c>/<c>[DepthStencil]</c> image of its own, not packed with others.</summary>
    public bool Sampleable(int k) => (Images[k].Type is "float4" or "float2" or "float" || Images[k].Depth) && !Packs.Any(pack => pack.Texture == k);

    /// <summary>The name of image <paramref name="k"/>'s sampler in a pixel pass's code.</summary>
    private string SamplerOf(int k) => $"xanaduSampled_{Images[k].Name}";

    [GeneratedRegex(@"\bsampled\s*\(\s*(?<name>\w+)\s*(?<end>[,)])")]
    private static partial Regex SampledCall();

    /// <summary>
    /// The most values a call carries: a pass's uints after <c>i</c>, a draw's targets (its outputs, packed past
    /// <see cref="DrawOutput.Most"/> into shared targets' channels).
    /// </summary>
    public const int MaxArguments = 16;

    private const int MaxIterations = 1 << 16;

    private readonly string _code;
    private readonly BuildConstants _constants;
    private readonly (int Start, int End) _schedule;
    private readonly List<BuildPass> _passes;

    public IReadOnlyList<BuildBuffer> Buffers { get; }

    /// <summary>The declarations that keep several of <see cref="Buffers"/> under one name, in order.</summary>
    public IReadOnlyList<BuildBundle> Bundles { get; }

    /// <summary>Some buffer is <c>[Cached]</c>: the runner asks once a frame whether they need filling.</summary>
    public bool CachesBuffers { get; }

    /// <summary>
    /// Its images as the runner makes them, in order: each declared image, but images a draw packs into one texture's
    /// channels (<see cref="ImagePacking"/>) are that texture, once, at the first one's place.
    /// </summary>
    public IReadOnlyList<BuildImage> Images { get; }

    /// <summary>The textures packing several images, by their place in <see cref="Images"/>; none for most graphs.</summary>
    public IReadOnlyList<ImagePack> Packs { get; }


    /// <summary>The brick's passes, then each library pass as build() lends it buffers, in the order first called.</summary>
    public IReadOnlyList<BuildPass> Passes => _passes;

    public IReadOnlyList<BuildStep> Schedule { get; }

    private StackBuild(string code, (int, int) schedule, BuildParts? given = null)
    {
        _code = code;
        _constants = new BuildConstants(code);
        _schedule = schedule;
        (List<BuildBuffer> buffers, List<BuildImage> images, List<BuildBundle> bundles) = given is null ? BuildDeclarations.Read(code, Constant) : (given.Buffers, given.Images, given.Bundles);
        if (buffers.Count > ListReach.MaxLists)
            throw new BuildProblem(buffers[ListReach.MaxLists].Start,
                $"{buffers[ListReach.MaxLists].Name} is list {ListReach.MaxLists + 1}: a stack keeps at most {ListReach.MaxLists} (ListReach.MaxLists), counting the world's columns, stamps and queries.");
        Buffers = buffers;
        Bundles = bundles;
        CachesBuffers = buffers.Exists(buffer => buffer.Cached);
        Images = images;
        _passes = given?.Passes ?? BuildPasses.Read(code, Constant, library: false);
        for (int p = 0; p < _passes.Count; p++)
        {
            if (BuildPasses.CountBuffer(_passes[p], _passes[p].CopiesName, "takes copies from", bundles, buffers) is var copiesBuf and >= 0)
                _passes[p] = _passes[p] with { Copies = null, CopiesBuffer = copiesBuf };
            if (BuildPasses.CountBuffer(_passes[p], _passes[p].OverName, "runs over", bundles, buffers) is var overBuf and >= 0)
                _passes[p] = _passes[p] with { Over = null, OverBuffer = overBuf };
            if (BuildPasses.CountBuffer(_passes[p], _passes[p].GroupsName, "runs groups from", bundles, buffers) is var groupsBuf and >= 0)
                _passes[p] = _passes[p] with { Groups = null, GroupsBuffer = groupsBuf };
            if (_passes[p].Mesh is { Counts: { } paged } mesh && bundles.Find(bundle => bundle.Name == paged) is { } pages)
                _passes[p] = _passes[p] with { Mesh = mesh with { Counts = paged + ".counts" } };
            if (_passes[p] is { CopiesBuffer: >= 0, Mesh.Task: not null })
                throw new BuildProblem(_passes[p].Start, $"{_passes[p].Name} has a task, so its copies are the most it weighs: a number, not a count on the GPU (its task drops the rest).");
            if (_passes[p].PixelsOver is { } over)
            {
                int image = Images.ToList().FindIndex(declared => declared.Name == over);
                if (image < 0)
                    throw new BuildProblem(_passes[p].Start, $"{_passes[p].Name} runs over {over}, which isn't an Image this graph declares.");
                if (Images[image] is { Screen: true, Size.Fixed: false })
                    throw new BuildProblem(_passes[p].Start,
                        $"{_passes[p].Name} runs over {over}, which is [{(Images[image].View ? "View" : "Shared")}] and the screen's size; run it over the box and write {over}[uint2(i.pixel)], or give {over} a fixed size.");
                _passes[p] = _passes[p] with { OverImage = image };
            }
        }

        List<BuildStep> steps = given is null ? ReadSchedule() : BuildBlockCall.Resolved(given.Steps, bundles, _passes, buffers, Inline);
        (List<BuildImage> physical, List<BuildStep> renamed, _passes, List<ImagePack> packs) =
            ImagePacking.Apply(code, [.. Images], _passes, steps, schedule);
        Images = physical;
        Schedule = renamed;
        Packs = packs;
    }

    /// <summary>The body's BUILD brick read, or null when it has no <c>build()</c>; throws <see cref="BuildProblem"/> when it is written wrong.</summary>
    public static StackBuild? Of(string source)
    {
        string code = BuildText.Blank(source);
        Match entry = BuildEntry().Match(code);
        if (!entry.Success)
        {
            Match stray = Regex.Match(code, @"\[\s*(?:Pass\s*\(|Pixels\s*[(\]]|(?:Mesh)?Draw\s*[(\]])");
            if (stray.Success || BuildDeclarations.Any(code))
                throw new BuildProblem(stray.Success ? stray.Index : 0, "Lists, Counters, Images, [Pass], [Pixels] and [Draw] belong to a graph: declare a void graph() that runs them, in any of the stack's files.");
            return null;
        }

        int open = code.IndexOf('{', entry.Index + entry.Length);
        int close = BuildText.Matching(code, open);
        if (open < 0 || close < 0)
            throw new BuildProblem(entry.Index, "graph() needs a body in braces.");
        return new StackBuild(code, (entry.Index, close + 1));
    }

    /// <summary>A plan whose parts a front end made (XSlang, <see cref="XsBuild"/>), over its lowered body: nothing read from text.</summary>
    public static StackBuild From(string code, BuildParts parts) => new(code, (0, 0), parts);

    /// <summary>The schedule: <c>graph()</c>, or <c>build()</c> as stacks first named it.</summary>
    [GeneratedRegex(@"\bvoid\s+(?:graph|build)\s*\(\s*\)")]
    private static partial Regex BuildEntry();

    /// <summary>A <c>static const</c> of the body, worked out; null when there is none by that name or it can't be.</summary>
    public BuildValue? Constant(string name) => _constants.Of(name);

    // ---- the body as each stage compiles it --------------------------------------------

    /// <summary>
    /// The body with every buffer declared at the binding <paramref name="binding"/> gives it (by its
    /// place in <see cref="Buffers"/>) in descriptor set <paramref name="set"/>, and the <c>[Pass]</c>
    /// attributes and <c>build()</c> blanked: Slang never sees the schedule. Lines stay where they were.
    /// <c>globallycoherent</c> is left off, so a buffer can be lent to a library's function (Slang
    /// takes no coherent parameter); the compile marks the binding coherent after (<see cref="SpirvCoherence"/>).
    /// </summary>
    /// <remarks>
    /// Images go at <paramref name="image"/>'s binding in the same set (or <paramref name="imageSet"/>), or past anything
    /// bound when it is null.
    /// </remarks>
    /// <param name="sampled">
    /// For a <c>[Pixels]</c> pass: where each float4 image's sampler goes in set 0, and every <c>sampled(name, …)</c>
    /// call reads it there. Without it the calls are the library's <c>sampled</c>, which filters by hand.
    /// </param>
    /// <param name="reach">The stage's uniform set, to declare every list as a pointer read from there (<see cref="ListReach"/>) instead of at a binding.</param>
    public string Rewrite(string source, int set, Func<int, int> binding, Func<int, int>? image = null, int? imageSet = null,
        Func<int, int>? sampled = null, int? reach = null, int samplerSet = 0, bool includeLayouts = false)
    {
        var spans = new List<(int Start, int End, string Text)>();
        string Declared(int k) => reach is { } uniforms
            ? (k == 0 ? ListReach.Block(Buffers.Count + Images.Count, uniforms) : "") + ListReach.Declared(Buffers[k].Type, Buffers[k].Name, k)
              + (includeLayouts ? $" namespace xanaduLayout {{ [[vk::binding({binding(k)}, {set})]] RWStructuredBuffer<{Buffers[k].Type}, ScalarDataLayout> {Buffers[k].Name}; }}" : "")
            : $"[[vk::binding({binding(k)}, {set})]] RWStructuredBuffer<{Buffers[k].Type}, ScalarDataLayout> {Buffers[k].Name};";
        for (int k = 0; k < Buffers.Count; k++)
            if (Buffers[k].Bundle is null)
                spans.Add((Buffers[k].Start, Buffers[k].End, Declared(k)));
        foreach (BuildBundle bundle in Bundles)
            spans.Add((bundle.Start, bundle.End, bundle.Rewritten(Buffers, Declared)));

        for (int k = 0; k < Images.Count; k++)
        {
            BuildImage declared = Images[k];
            int at = image?.Invoke(k) ?? UnplacedImage + k;
            string bound = $"[[vk::binding({at}, {imageSet ?? set})]]";
            if (Packs.FirstOrDefault(pack => pack.Texture == k) is { } pack)
            {
                // The texture at its first member's place, and each member as a struct picking its channels out.
                int first = pack.Members.Min(member => member.Image.Start);
                foreach (PackedImage member in pack.Members)
                    spans.Add((member.Image.Start, member.Image.End,
                        ImagePacking.Declared(pack, declared, member, member.Image.Start == first, bound)));
                continue;
            }

            string rwType = declared.Kind == ImageKind.Texture3D ? "RWTexture3D" : declared.Kind == ImageKind.Texture2DArray ? "RWTexture2DArray" : "RWTexture2D";
            string samplerType = declared.Kind == ImageKind.Texture3D ? "Sampler3D" : declared.Kind == ImageKind.Texture2DArray ? "Sampler2DArray" : "Sampler2D";
            string companion = sampled is not null && Sampleable(k)
                ? $" [[vk::binding({sampled(k)}, {samplerSet})]] {samplerType}<float4> {SamplerOf(k)};"
                : "";
            // The first image brings sampled(image)'s stand-in: a handle on no sampler, refused wherever it is reached.
            string standIn = k > 0 ? ""
                : $" [[vk::binding({NoSampler}, {samplerSet})]] Sampler2D<float4> xanaduNoSampler; Sampled sampled(Image<float4> image) {{ return xanaduHandle(xanaduNoSampler); }} Sampled sampled(Image<float2> image) {{ return xanaduHandle(xanaduNoSampler); }} Sampled sampled(Image<float> image) {{ return xanaduHandle(xanaduNoSampler); }}";
            string reachBlock = k == 0 && Buffers.Count == 0 && reach is { } reachSet ? ListReach.Block(Images.Count, reachSet) : "";
            string imageFormat = declared.Depth ? "r32f" : declared.Format;
            spans.Add((declared.Start, declared.End,
                $"{reachBlock}{bound} [[vk::image_format(\"{imageFormat}\")]] {rwType}<{declared.Type}> {declared.Name};{companion}{standIn}"));
        }

        foreach (BuildPass pass in _passes.Where(pass => pass.Library is null))
            spans.Add((pass.Start, pass.End, ""));
        spans.Add((_schedule.Start, _schedule.End, ""));
        // A Stored value is its buffer's one element wherever the code names it: book.written is book[0].written.
        string blank = BuildText.Blank(source);
        foreach (BuildBuffer stored in Buffers.Where(buffer => buffer.Stored))
            foreach (Match use in Regex.Matches(blank, $@"(?<![\w.:]){stored.Name}\b(?!\s*::)"))
                if (!spans.Exists(span => use.Index < span.End && span.Start < use.Index + use.Length))
                    spans.Add((use.Index, use.Index + use.Length, $"{stored.Name}[0]"));
        foreach (BuildImage declared in Images)
            foreach (Match use in Regex.Matches(blank, $@"(?<![\w.:]){declared.Name}\.size\b"))
                if (!spans.Exists(span => use.Index < span.End && span.Start < use.Index + use.Length))
                    spans.Add((use.Index, use.Index + use.Length, declared.SizeExpression()));
        if (sampled is not null)
            foreach (Match call in SampledCall().Matches(source))
                if (Images.ToList().FindIndex(declared => declared.Name == call.Groups["name"].Value) is var k and >= 0 && Sampleable(k)
                    && !spans.Exists(span => call.Index < span.End && span.Start < call.Index + call.Length))
                    spans.Add((call.Index, call.Index + call.Length, call.Groups["end"].Value == ","
                        ? $"xanaduSampled({SamplerOf(k)},"
                        : $"xanaduHandle({SamplerOf(k)})"));
        if (reach is not null)
            ListReach.AddImageHandles(blank, Images, Buffers.Count, spans);
        return BuildText.Replaced(source, spans);
    }
}
