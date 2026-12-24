using System.Linq;
using System.Collections.Generic;
using System.Text;
using XSlang.Compiler;

namespace Xanadu.Slang.Spine;

/// <summary>
/// Emits the shared Slang GPU ABI header for one <see cref="SpinePlan"/>:
/// - the plan's pure Slang imports, hoisted;
/// - bindless set 4 and the global BDA table (<see cref="ListReach"/>), with the fixed slots of <see cref="SpinePlan"/>;
/// - the world meta (link columns, surface tables, mesh entity lists) sized by the plan's entity count;
/// - a presence bitset per kind (component or tag), set and cleared atomically;
/// - the scalar block, inbox counts, the args table, the 1-frame bump arena;
/// - every component, inbox, outbox and system-local list by its BDA slot, and a layout probe per type so reflection
///   gives each row's real stride.
/// </summary>
internal static class SpineAbi
{
    /// <summary>The first line of every entry that runs authored code: sets the library's clock when the plan has one.</summary>
    public const string Enter = "    _spineEnter();";

    /// <summary>
    /// The runtime module's text (Docs/xslang/spine.md §9.6): everything of the ABI that names nothing the program
    /// declares, its world's sizes left to the link module (<see cref="SpineLink"/>), so one build serves every plan.
    /// </summary>
    /// <param name="ambient">Whether the plan's imports reach <see cref="SpineLibrary.Ambient"/>: then <c>time</c> and
    /// <c>dt</c> are its statics, set by <c>_spineEnter</c>, and fragments get <c>itemInput(px, …)</c>.</param>
    public static string Runtime(SpineWorldLayout layout, int bdaSlots, SpineLink link, bool ambient = false)
    {
        var sb = new StringBuilder(16384);
        if (ambient)
            sb.AppendLine($"import {SpineLibrary.Ambient};");
        sb.AppendLine();

        sb.AppendLine("struct Entity { uint id; uint gen; };");
        sb.AppendLine("bool operator==(Entity a, Entity b) { return a.id == b.id && a.gen == b.gen; }");
        sb.AppendLine("bool operator!=(Entity a, Entity b) { return a.id != b.id || a.gen != b.gen; }");
        sb.AppendLine("static const Entity ENTITY_NONE = { 0xFFFFFFFFu, 0u };");
        sb.AppendLine("static const Entity FinalFrame = { 0u, 0u };");
        sb.AppendLine();

        // Bindless descriptor set 4 (matches HostCore/Native/device_layer.c)
        sb.AppendLine("[[vk::binding(0, 4)]] Texture2D xanaduBindless2D[];");
        sb.AppendLine("[[vk::binding(1, 4)]] SamplerState xanaduBindlessSamplers[8];");
        sb.AppendLine("[[vk::binding(2, 4)]] RWTexture2D<float4> xanaduBindlessStorage[];");
        sb.AppendLine("[[vk::binding(3, 4)]] Texture2DArray xanaduBindless2DArray[];");
        sb.AppendLine(SpineBackdropCodegen.Header());

        // The addresses' block, made as long as the plan's slots need once compiled (ListReach.Block, SpirvBlockLength).
        link.ListLines = ListReach.BlockBytes(bdaSlots) / 16;
        sb.AppendLine($"struct XanaduLists {{ uint4 at[{SpineLink.MostListLines}]; }}; [[vk::binding({ListReach.Slot}, 3)]] ConstantBuffer<XanaduLists> xanaduLists;");
        sb.AppendLine("struct SpineFrameData { float time; float dt; uint frameIndex; uint cpuEnd; float2 screenSize; uint round; uint backdropBindless; uint target; uint epoch; uint step; float beat; uint2 upload; uint draws; uint meshlets; uint ids; uint archs; uint commands; uint valueBytes; uint fold; uint changes; uint poolBytes; uint query; uint ticks; uint frameTicks; uint phase; float stepLength; uint frame; uint pad0; };");
        sb.AppendLine("[[vk::binding(0, 3)]] ConstantBuffer<SpineFrameData> _spineFrame;");
        sb.AppendLine("// The round, step and query running: the frame's, set by _spineEnter, or a fused run's own (SpineFusedCodegen).");
        sb.AppendLine("static uint _spineRound = 0u;");
        sb.AppendLine("static uint _spineStep = 0u;");
        sb.AppendLine("static uint _spineQueryAt = 0u;");
        // In a step the time is the game's, wherever the frame stands (SpineStepCode).
        sb.AppendLine($"bool _spineInStep() {{ return _spineFrame.phase - 1u < {SpineStepCode.AfterSteps - 1u}u; }}");
        const string clock = "_spineInStep() ? _spineWorld()->stepTime : _spineFrame.time", length = "_spineInStep() ? _spineFrame.stepLength : _spineFrame.dt";
        if (ambient)
        {
            sb.AppendLine($"void _spineEnter() {{ time = {clock}; dt = {length}; beat = _spineFrame.beat; _spineRound = _spineFrame.round; _spineStep = _spineFrame.step; _spineQueryAt = _spineFrame.query; }}");
        }
        else
        {
            sb.AppendLine($"property float time {{ get {{ return {clock}; }} }}");
            sb.AppendLine($"property float dt {{ get {{ return {length}; }} }}");
            sb.AppendLine("property float beat { get { return _spineFrame.beat; } }");
            sb.AppendLine("void _spineEnter() { _spineRound = _spineFrame.round; _spineStep = _spineFrame.step; _spineQueryAt = _spineFrame.query; }");
        }
        sb.AppendLine("property float gameTime { get { return _spineInStep() || _spineFrame.stepLength > 0.0 ? (_spineInStep() ? _spineWorld()->stepTime : _spineWorld()->shownTime) : _spineFrame.time; } }");
        sb.AppendLine("property uint frameIndex { get { return _spineFrame.frameIndex; } }");
        sb.AppendLine("property float2 screenSize { get { return _spineFrame.screenSize; } }");
        sb.AppendLine("// The surface the pass being drawn draws into (0: FinalFrame); a pool's surfaces are pool.slot(i).id.");
        sb.AppendLine("property uint passSurface { get { return _spineFrame.target; } }");
        sb.AppendLine();

        // The meta block: error words (SpineWorldCap) and the world's counters first, read back every frame.
        sb.AppendLine("struct SpineWorldMeta {");
        sb.AppendLine($"    uint errors[{SpineWorldLayout.ErrorWords}];");
        sb.AppendLine("    uint sequenceId; uint freeTop; uint archCount; uint cmdCount;");
        sb.AppendLine("    uint valueCursor; uint changeCount; uint missCount; uint touchedTargets;");
        sb.AppendLine("    uint playbackDeletes; uint holeTotal; uint poolCursor; uint backdropSampledIdx;");
        sb.AppendLine("    uint live; uint backdropCut; uint cmdPeak; uint valuePeak;");
        sb.AppendLine("    uint playbackPending; uint playbackStep; uint playbackRound; uint held;");
        sb.AppendLine("    uint drawPeak; uint meshletPeak; uint playbackPhase; float stepTime;");
        sb.AppendLine("    uint stepAt; float stepSpeed; uint spawnEnd; uint spawned; uint freeBase; uint freed; uint heldFrame; uint stepsInFrame;");
        sb.AppendLine("    float shownTime; uint pad0; uint pad1; uint pad2;");
        sb.AppendLine($"    uint surfaceSampled[{SpinePlan.MaxSurfaces}]; uint surfaceStorage[{SpinePlan.MaxSurfaces}];");
        sb.AppendLine($"    uint changeRuns; uint changePad[3]; uint noteWritten[{SpineRowNotes.Most}]; uint watcherRan[{SpineRowNotes.MostWatchers}]; uint watcherBefore[{SpineRowNotes.MostWatchers}];");
        sb.AppendLine("};");
        sb.AppendLine("struct SpineFrameArena { uint cursor; uint capacity; uint64_t dataBaseAddr; };");
        sb.AppendLine("struct FrameSlice<T> { uint64_t baseAddr; uint count; __subscript(uint i) -> T { get { return ((T*)baseAddr)[i]; } set { ((T*)baseAddr)[i] = newValue; } } };");
        sb.AppendLine();

        sb.AppendLine($"SpineWorldMeta* _spineWorld() {{ {SlotAddr(SpinePlan.WorldMetaSlot)} return (SpineWorldMeta*)_a; }}");
        sb.AppendLine($"SpineFrameArena* _spineArena() {{ {SlotAddr(SpinePlan.FrameArenaSlot)} return (SpineFrameArena*)_a; }}");
        sb.AppendLine($"uint2* _spineMeshlets() {{ {SlotAddr(SpinePlan.MeshletsSlot)} return (uint2*)_a; }}");
        sb.AppendLine($"uint* _spineCounts() {{ {SlotAddr(SpinePlan.CountsSlot)} return (uint*)_a; }}");
        sb.AppendLine($"uint4* _spineArgs() {{ {SlotAddr(SpinePlan.ArgsSlot)} return (uint4*)_a; }}");
        sb.AppendLine($"uint64_t _spineScalarsAt() {{ {SlotAddr(SpinePlan.ScalarsSlot)} return _a; }}");
        sb.AppendLine();

        sb.AppendLine("FrameSlice<T> _spineArenaAlloc<T>(uint count) {");
        sb.AppendLine($"    uint bytes = (count * {SizeOf("T")} + 15u) & ~15u;");
        sb.AppendLine("    uint off; InterlockedAdd(_spineArena()->cursor, bytes, off);");
        sb.AppendLine("    FrameSlice<T> s; s.baseAddr = _spineArena()->dataBaseAddr + uint64_t(off); s.count = count; return s;");
        sb.AppendLine("}");
        sb.AppendLine();
        sb.Append(SpineWorldAbi.Header(layout, link));
        sb.AppendLine();

        AppendSampling(sb);

        sb.AppendLine("struct SpineFragmentInput { float2 screenUv; float2 uv; float2 local; float2 rectSize; float3 worldPos; float3 normal; uint entityId; uint primId; bool frontFacing; };");
        sb.AppendLine("struct SpinePixelInput { uint2 at; float4 value; };");
        // A frame list's string literal, a code point a character (XSlang/Frames/FrameStrings.cs).
        sb.AppendLine("struct Characters { uint count; uint points[64]; };");
        if (ambient)
            sb.AppendLine("ItemInput itemInput(SpineFragmentInput px, float4 colour = float4(1.0), float units = 1.0) { " +
                "return enterPixel(px.uv, px.local, px.rectSize, px.screenUv * screenSize, px.screenUv, colour, units); }");
        sb.AppendLine(SpineRuntimeCodegen.Shared());
        sb.AppendLine(SpineEvents.KeyHeader);
        sb.AppendLine(SpineIndexHeader.Shared);
        return link.Declared(SpineLink.Runtime) + sb;
    }

    /// <summary>A top-level <c>const</c> or <c>public const</c> as Slang wants it, <c>static const</c>.</summary>
    internal static string Static(string text)
    {
        string t = text.TrimStart();
        string pad = text[..(text.Length - t.Length)];
        if (t.StartsWith("const ", StringComparison.Ordinal))
            return pad + "static " + t;
        if (t.StartsWith("public const ", StringComparison.Ordinal))
            return pad + "static " + t["public ".Length..];
        return text;
    }

    /// <summary>
    /// <paramref name="text"/> with the top-level <c>public</c> modifiers blanked: XSlang's <c>public</c> is package
    /// visibility, which the front end has checked; the emitted modules all see each other's declarations (a Slang
    /// module that marks anything makes the rest of it internal).
    /// </summary>
    internal static string WithoutPublic(string text)
    {
        List<XSlang.Token> tokens = XSlang.Lexer.Read(text, "<helper>");
        char[] chars = text.ToCharArray();
        int depth = 0;
        foreach (XSlang.Token token in tokens)
        {
            if (token.Is("{") || token.Is("[") || token.Is("("))
                depth++;
            else if (token.Is("}") || token.Is("]") || token.Is(")"))
                depth = Math.Max(0, depth - 1);
            else if (depth == 0 && token.Is("public"))
                for (int i = token.Start; i < token.End; i++) chars[i] = ' ';
        }
        return new string(chars);
    }

    /// <summary>Whether a helper declares a type or constant (as opposed to a function), by its first words.</summary>
    internal static bool IsType(string text)
    {
        foreach (string line in text.Split('\n'))
        {
            string t = line.Trim();
            if (t.Length == 0 || t.StartsWith("//", StringComparison.Ordinal) || t.StartsWith('['))
                continue;
            foreach (string word in t.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                if (word is "public" or "static" or "internal")
                    continue;
                return word is "struct" or "const" or "typealias" or "typedef" or "enum" or "interface" or "#define";
            }
        }

        return false;
    }

    /// <summary>Every probed row type: its wrapper's name and the type it wraps.</summary>
    public static IEnumerable<(string Probe, string Type)> ProbedTypes(SpineSlots slots)
    {
        foreach (SpineComponentSlot c in slots.Components)
            yield return (Probe("c", c.Name), c.Name);
        foreach (SpineInboxSlot i in slots.Inboxes)
            yield return (Probe("i", i.Name), i.Type);
        foreach (SpineOutboxSlot o in slots.Outboxes)
            yield return (Probe("o", o.Name), o.Type);
        foreach (SpineListSlot l in slots.Lists)
            yield return (Probe("l", l.Name), l.Type);
        foreach (SpineBufferSlot b in slots.Buffers)
            yield return (Probe("b", b.Name), b.Type);
        foreach (SpineEventSlot e in slots.Events)
            yield return (Probe("e", e.RowType), e.RowType);
        foreach (SpineRelationSlot r in slots.Relations)
            yield return (Probe("r", r.Name), SpineRelations.Row(r.Name));
    }

    /// <summary>
    /// A layout probe's name, as reflection reports it before a suffix of Slang's (<c>_natural</c>). It says how long the
    /// name in it is, so none starts with another: <c>Map</c>'s row would else be found as big as <c>Maps</c>'s.
    /// </summary>
    public static string Probe(string kind, string name) => $"_SpineProbe_{kind}{name.Length}_{name}";

    /// <summary>The surface ids pool <paramref name="name"/> holds: the first and how many; null when there is none.</summary>
    internal static (uint First, uint Count)? PoolRange(SpineIr ir, string name)
    {
        uint next = 1u;
        foreach (SpineSurfacePool sp in ir.SurfacePools)
        {
            uint count = (uint)Math.Max(1, sp.Count);
            if (sp.Name == name)
                return (next, count);
            next += count;
        }
        return null;
    }

    private static void AppendSampling(StringBuilder sb)
    {
        sb.AppendLine("struct SpineBackdrop {");
        sb.AppendLine("    float4 sampleLod(float2 uv, float lod) {");
        sb.AppendLine("        uint idx = _spineFrame.backdropBindless != 0u ? _spineFrame.backdropBindless : _spineWorld()->backdropSampledIdx;");
        sb.AppendLine("        if (idx == 0u) return float4(0.0, 0.0, 0.0, 1.0);");
        sb.AppendLine("        return xanaduBindless2D[NonUniformResourceIndex(idx)].SampleLevel(xanaduBindlessSamplers[0], uv, lod);");
        sb.AppendLine("    }");
        sb.AppendLine("};");
        sb.AppendLine("static const SpineBackdrop backdrop = {};");
        sb.AppendLine("float4 sampleSurfaceLod(Entity surf, float2 uv, float lod) {");
        sb.AppendLine($"    uint idx = _spineWorld()->surfaceSampled[surf.id & {SpinePlan.MaxSurfaces - 1}u];");
        sb.AppendLine("    if (idx == 0u) return float4(0.0, 0.0, 0.0, 0.0);");
        sb.AppendLine("    return xanaduBindless2D[NonUniformResourceIndex(idx)].SampleLevel(xanaduBindlessSamplers[0], uv, lod);");
        sb.AppendLine("}");
        sb.AppendLine("float4 sampleSurface(Entity surf, float2 uv) { return sampleSurfaceLod(surf, uv, 0.0); }");
        sb.AppendLine("void storeSurface(Entity surf, uint2 pixel, float4 val) {");
        sb.AppendLine($"    uint idx = _spineWorld()->surfaceStorage[surf.id & {SpinePlan.MaxSurfaces - 1}u];");
        sb.AppendLine("    if (idx != 0u) xanaduBindlessStorage[NonUniformResourceIndex(idx)][pixel] = val;");
        sb.AppendLine("}");
        sb.AppendLine("float4 sampleTextureLod(uint idx, float2 uv, float lod, uint samplerIdx = 0u) {");
        sb.AppendLine("    if (idx == 0u) return float4(0.0, 0.0, 0.0, 0.0);");
        sb.AppendLine("    return xanaduBindless2D[NonUniformResourceIndex(idx)].SampleLevel(xanaduBindlessSamplers[samplerIdx & 7u], uv, lod);");
        sb.AppendLine("}");
        sb.AppendLine("float4 sampleTexture(uint idx, float2 uv, uint samplerIdx = 0u) { return sampleTextureLod(idx, uv, 0.0, samplerIdx); }");
        sb.AppendLine("float4 loadTexture(uint idx, int2 texel, int mip = 0) {");
        sb.AppendLine("    if (idx == 0u) return float4(0.0, 0.0, 0.0, 0.0);");
        sb.AppendLine("    return xanaduBindless2D[NonUniformResourceIndex(idx)].Load(int3(texel, mip));");
        sb.AppendLine("}");
        sb.AppendLine("float4 sampleTextureArrayLod(uint idx, float2 uv, uint layer, float lod, uint samplerIdx = 0u) {");
        sb.AppendLine("    if (idx == 0u) return float4(0.0, 0.0, 0.0, 0.0);");
        sb.AppendLine("    return xanaduBindless2DArray[NonUniformResourceIndex(idx)].SampleLevel(xanaduBindlessSamplers[samplerIdx & 7u], float3(uv, float(layer)), lod);");
        sb.AppendLine("}");
        sb.AppendLine("float4 sampleTextureArray(uint idx, float2 uv, uint layer, uint samplerIdx = 0u) { return sampleTextureArrayLod(idx, uv, layer, 0.0, samplerIdx); }");
        sb.AppendLine();

    }

    /// <summary>
    /// The Slang for the bytes a pointer to <paramref name="type"/> steps by. <c>sizeof</c> isn't that: it counts a <c>bool</c> as
    /// one byte where the row keeps four, so a row of bools would overlap the next.
    /// </summary>
    public static string SizeOf(string type) => $"uint(uint64_t(({type}*)uint64_t(0) + 1))";

    /// <summary>A slot's address as <c>_a</c>, by a link constant's name (<see cref="SpineLink"/>), folded to constant indices so SPIR-V access scanning sees the exact slot.</summary>
    public static string SlotAt(string slot) =>
        $"uint64_t _a = bit_cast<uint64_t>(uint2(xanaduLists.at[{slot} >> 1u][({slot} & 1u) * 2u], xanaduLists.at[{slot} >> 1u][({slot} & 1u) * 2u + 1u]));";

    public static string SlotAddr(int slot) => $"uint64_t _a = {ListReach.At(slot)};";
}

/// <summary>
/// The slots codegen hands out before compiling (strides are still unknown: 0 until reflection reads them back).
/// </summary>
internal sealed record SpineSlots(
    IReadOnlyList<SpineComponentSlot> Components,
    IReadOnlyList<SpineTagBit> Tags,
    IReadOnlyList<SpineInboxSlot> Inboxes,
    IReadOnlyList<SpineOutboxSlot> Outboxes,
    IReadOnlyList<SpineListSlot> Lists,
    IReadOnlyList<SpineBufferSlot> Buffers,
    IReadOnlyList<SpineEventSlot> Events,
    IReadOnlyList<SpineRelationSlot> Relations,
    IReadOnlyList<SpineIndexSlot> Indexes,
    int BdaSlotCount)
{
    /// <summary>The prefabs and the singletons built as one, by number.</summary>
    public IReadOnlyList<SpinePrefabSlot> Prefabs { get; init; } = [];

    /// <summary>The names an entity is given bare, with no value: the tags' and the prefabs'.</summary>
    public HashSet<string> BareNames { get; init; } = [];

    /// <summary>The scene step's saved kinds and names when the plan has a <see cref="SpineScene.SceneComponent"/>; null otherwise.</summary>
    public SpineSceneCode? Scene { get; init; }

    /// <summary>The edit step's components, relations and layout when the plan has <see cref="SpineEdits"/> (the IDE's builds); null otherwise.</summary>
    internal SpineEditCode? Edit { get; init; }

    /// <summary>The BDA slot of the scene scratch buffer (host-sized from the scene), or -1 without a scene.</summary>
    public int SceneScratchSlot { get; init; } = -1;
}
