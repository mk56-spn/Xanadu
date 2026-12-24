using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using XSlang;
using XSlang.Compiler;

namespace Xanadu.Slang.Spine;

/// <summary>
/// A unit's Slang module (Docs/xslang/spine.md §9.6): what the unit declares (its helper types, components, tags,
/// events, relations, the change streams and indexes of its own kinds, its inboxes, outboxes, lists, pools and scalars,
/// with their accessors) and then its helper functions. Every plan-wide number is a link constant
/// (<see cref="SpineLink"/>), so the text holds nothing another unit decides. The base unit (<see cref="SpineUnits.Base"/>)
/// also has what the compiler adds every plan (the dynamic mesh's helpers, the material fallback, the IDE's watches).
/// </summary>
internal static partial class SpineUnitHeader
{
    /// <summary>
    /// A unit's text as its two modules': its declarations and accessors (with the helpers they need), which the plan's
    /// own passes import, and its other helpers, which only its systems and its dependants' do.
    /// </summary>
    public readonly record struct Text(string Declarations, string Functions);

    /// <summary>Emits every unit in reverse topological order so constants used by another unit's declarations stay in its Declarations module.</summary>
    public static List<Text> EmitAll(SpineIr ir, SpineSlots slots, SpineOwners owners, SpineLink link)
    {
        int count = owners.Units.Order.Count;
        var units = new Text[count];
        var extra = new StringBuilder?[count];
        for (int u = count - 1; u >= 0; u--)
        {
            Text text = Emit(u, ir, slots, owners, extra[u]?.ToString());
            foreach (int dep in owners.Units.Order[u].Closure)
                (extra[dep] ??= new StringBuilder()).AppendLine(text.Declarations);
            units[u] = text with { Declarations = link.Declared(u) + text.Declarations };
        }
        return [.. units];
    }

    public static Text Emit(int unit, SpineIr ir, SpineSlots slots, SpineOwners owners, string? crossUnitNeeds = null)
    {
        var sb = new StringBuilder(8192);
        bool Mine(string label) => owners.Of(label) == unit;

        foreach (SpineComponent comp in ir.Components)
            if (owners.Of(comp) == unit)
                sb.AppendLine(SpineLines.Mark(comp.SourceLabel, comp.BodyLine, $"struct {comp.Name} {{ {comp.BodyText} }};"));
        foreach (SpineEvent evt in ir.Events)
            if (Mine(evt.SourceLabel))
                sb.AppendLine(SpineLines.Mark(evt.SourceLabel, evt.BodyLine, $"struct {evt.Name} {{ {evt.BodyText} }};"));
        foreach (SpineRelation rel in ir.Relations)
            if (Mine(rel.SourceLabel))
                sb.Append(SpineRelations.Types(rel));
        List<SpineEventSlot> events = [.. slots.Events.Where(e => owners.Event(e, ir.Events) == unit)];
        foreach (SpineEventSlot evt in events)
            sb.AppendLine(SpineEvents.Struct(evt, slots));
        if (unit == 0 && ir.Components.Any(comp => comp.Name == DynamicMesh.Name))
            sb.AppendLine(DynamicMesh.Helpers);

        foreach (SpineUniform u in ir.Uniforms)
            if (Mine(u.SourceLabel))
                Scalar(sb, u);

        bool links = slots.Components.Any(c => c.Name == SpineLinks.Material) && slots.Components.Any(c => c.Name == SpineLinks.Theme);
        // An index's dirty mark first: its component's setter marks it.
        List<int> indexes = [.. Enumerable.Range(0, slots.Indexes.Count).Where(i => owners.Index(ir.Indexes[i]) == unit)];
        foreach (int i in indexes)
            SpineIndexHeader.Marks(sb, slots.Indexes[i]);
        foreach (SpineComponentSlot c in slots.Components)
            if (owners.Component(c.Name) == unit)
                SpineWorldAbi.Component(sb, c, slots.Indexes.FirstOrDefault(x => x.ComponentKind == c.Kind), links);
        foreach (string name in slots.Tags.Select(t => t.Name).Concat(slots.Prefabs.Select(p => p.Name)))
            if (owners.Tag(name) == unit)
                SpineWorldAbi.Tag(sb, name);
        foreach (SpineTagBit t in slots.Tags)
            if (t.CanSwitch && owners.Tag(t.Name) == unit)
                sb.Append(SpineRowNotes.Switches(t.Name));
        foreach (SpineRelationSlot rel in slots.Relations)
            if (owners.Relation(rel.Name) == unit)
                SpineRelations.Accessors(sb, rel);
        Channels(sb, unit, ir, slots, owners);
        foreach (SpineSurfacePool pool in ir.SurfacePools)
            if (owners.Of(pool.SourceLabel) == unit)
                SurfacePool(sb, pool.Name);
        foreach (SpineEventSlot evt in events)
            SpineEvents.Functions(sb, evt);
        foreach (int i in indexes)
            SpineIndexHeader.Emit(sb, slots.Indexes[i]);
        if (unit == 0)
        {
            if (links)
                sb.AppendLine(SpineRuntimeCodegen.Wears);
            sb.Append(SpineLoopHits.Header(ir) + SpineAssertHits.Header(ir) + SpineBoundsHits.Header(ir) + SpinePick.Here(slots) + SpineSceneHeader.RequestHelpers(slots));
        }

        // The unit's helpers: those the declarations need (types first: components may hold them) join them, the rest
        // make the functions module.
        var names = new SpineNames(slots, ir);
        List<SpineHelper> mine = [.. ir.Helpers.Where(h => Mine(h.SourceLabel))];
        List<(string? Name, string Text, bool IsType)> helpers = [.. mine.Select(h => SpineAbi.IsType(h.Text)
            ? (h.Name, Getters(SpineAbi.Static(SpineAbi.WithoutPublic(h.Text))), true)
            : (h.Name, SpineLookups.ShareFunction(h.Records
                ? SpineBodyLowerer.Lower(SpineAbi.WithoutPublic(h.Text), slots.Components, slots.BareNames, isFragment: false, names: names,
                    events: slots.Events, indexes: slots.Indexes, label: h.SourceLabel, startLine: h.Line)
                : SpineBodyLowerer.LowerAccessors(SpineAbi.WithoutPublic(h.Text), slots.Components, slots.BareNames, names, slots.Indexes, h.SourceLabel, h.Line), names.Writers), false))];
        string body = sb.ToString();
        // Domain counts, filters, `when` and `repeat` expressions and meshlet sizes are emitted into the plan's batched args
        // pass, so any helper or constant they name must live in Declarations, whichever unit's system names it (a game's
        // meshlet sized by engine.mesh's meshTilesOf).
        var planNeeds = new StringBuilder();
        foreach (SpineDoll1System sys in ir.Doll1Systems)
        {
            if (sys.When is { } w) planNeeds.Append(' ').Append(w);
            if (sys.Repeat is { } r) planNeeds.Append(' ').Append(r);
            if (sys.Domain is IndexDomain idx) planNeeds.Append(' ').Append(idx.Count);
            else if (sys.Domain is GroupsDomain g) planNeeds.Append(' ').Append(g.Count);
            else if (sys.Domain is EntityDomain { Where: { } wh })
            {
                if (wh.Value is { } k) planNeeds.Append(' ').Append(k);
                if (wh.Min is { } lo) planNeeds.Append(' ').Append(lo);
                if (wh.Max is { } hi) planNeeds.Append(' ').Append(hi);
            }
        }
        foreach (SpineGeometrySystem sys in ir.GeometrySystems)
        {
            if (sys.When is { } w) planNeeds.Append(' ').Append(w);
            if (sys.Meshlet.Parts is { } p) planNeeds.Append(' ').Append(p);
            if (sys.Meshlet.Counts is { } c) planNeeds.Append(' ').Append(c);
            if (sys.Meshlet.Corners is { } v) planNeeds.Append(' ').Append(v);
            if (sys.Meshlet.Triangles is { } t) planNeeds.Append(' ').Append(t);
        }
        // An event's sort step is the plan's, and ends with its unit's grouping.
        foreach (SpineEvent e in ir.Events)
            if (e.Group is { } group) planNeeds.Append(' ').Append(group);
        if (!string.IsNullOrEmpty(crossUnitNeeds))
            planNeeds.Append('\n').Append(crossUnitNeeds);
        bool[] needed = SpineHelperNeeds.Of(helpers, planNeeds.Length == 0 ? body : body + "\n" + planNeeds);
        var types = new StringBuilder();
        var declared = new StringBuilder();
        var functions = new StringBuilder(4096);
        for (int i = 0; i < mine.Count; i++)
            (needed[i] ? helpers[i].IsType ? types : declared : functions)
                .AppendLine(SpineLines.Mark(mine[i].SourceLabel, mine[i].Line, helpers[i].Text));
        return new Text(Visible(FieldDefaults(types.ToString() + body + declared)), Visible(functions.ToString()));
    }

    /// <summary>The tools' module: the IDE's instrumentation and the laps, which come and go without touching a unit.</summary>
    public static string Tools(SpineInstrumentation? instrumentation, SpineIr ir, SpineSlots slots, SpineOwners owners)
    {
        var sb = new StringBuilder();
        foreach ((SpineOutboxSlot ob, SpineOutbox decl) in slots.Outboxes.Zip(ir.Outboxes))
            if (owners.Outbox(decl) == SpineLink.Tools)
                Outbox(sb, ob);
        sb.Append(SpineInstrumentation.Header(instrumentation));
        sb.Append(SpineLaps.Header());
        return sb.ToString();
    }

    /// <summary>Every scalar at its offset in the scalar block: each 16-aligned, in the order given (<see cref="SpineLayouts"/>).</summary>
    public static IEnumerable<(SpineUniform Uniform, int Offset)> Scalars(IReadOnlyList<SpineUniform> uniforms)
    {
        int at = 0;
        foreach (SpineUniform u in uniforms)
        {
            yield return (u, at);
            at += (ScalarSize(u.Type) + 15) & ~15;
        }
    }

    /// <summary>A scalar's bytes, from its type: a whole or float number, vector or matrix of them.</summary>
    public static int ScalarSize(string type)
    {
        Match m = ScalarType().Match(type.Trim());
        if (!m.Success)
            throw new XSlang.XsError("spine", 0, $"uniform type {type} isn't a number, vector or matrix of float, int, uint or bool");
        int rows = m.Groups[2].Success ? int.Parse(m.Groups[2].Value) : 1;
        int columns = m.Groups[3].Success ? int.Parse(m.Groups[3].Value) : 1;
        return 4 * rows * columns;
    }

    [GeneratedRegex(@"^(float|int|uint|bool)([234])?(?:x([234]))?$")]
    private static partial Regex ScalarType();

    private static void Scalar(StringBuilder sb, SpineUniform u)
    {
        string at = $"_spineScalarAt_{u.Name}";
        sb.AppendLine($"{u.Type}* _spineScalarPtr_{u.Name}() {{ return ({u.Type}*)(_spineScalarsAt() + uint64_t({at})); }}");
        sb.AppendLine($"property {u.Type} {u.Name} {{ get {{ return *_spineScalarPtr_{u.Name}(); }} }}");
    }

    /// <summary>A unit's inboxes, outboxes, lists and buffer pools, each by its slot's link constant and its name.</summary>
    private static void Channels(StringBuilder sb, int unit, SpineIr ir, SpineSlots slots, SpineOwners owners)
    {
        foreach ((SpineInboxSlot ib, SpineInbox decl) in slots.Inboxes.Zip(ir.Inboxes))
        {
            if (owners.Of(decl.SourceLabel) != unit)
                continue;
            sb.AppendLine($"{ib.Type}* _spineInbox_{ib.Name}() {{ {SpineAbi.SlotAt(SpineLink.Slot("i", ib.Name))} return ({ib.Type}*)_a; }}");
            sb.AppendLine($"uint _spineCount_{ib.Name}() {{ return _spineCounts()[{SpineLink.Ordinal("i", ib.Name)}]; }}");
            sb.AppendLine($"property {ib.Type}* {ib.Name} {{ get {{ return _spineInbox_{ib.Name}(); }} }}");
        }
        foreach ((SpineOutboxSlot ob, SpineOutbox decl) in slots.Outboxes.Zip(ir.Outboxes))
            if (owners.Outbox(decl) == unit)
                Outbox(sb, ob);
        Dictionary<string, string> listOwners = ir.Lists.ToDictionary(l => l.Global, l => l.System, StringComparer.Ordinal);
        foreach (SpineListSlot l in slots.Lists)
            if (owners.System(listOwners[l.Name]) == unit)
                sb.AppendLine($"{l.Type}* _spineList_{l.Name}() {{ {SpineAbi.SlotAt(SpineLink.Slot("l", l.Name))} return ({l.Type}*)_a; }}");
        // A buffer pool by its name: a one-slot pool is a pointer property (with rows, count, slot() and ensure() lowered); multi-slot wraps it.
        foreach ((SpineBufferSlot b, SpineBufferPool decl) in slots.Buffers.Zip(ir.BufferPools))
        {
            if (owners.Of(decl.SourceLabel) != unit)
                continue;
            string count = SpineLink.Cap("bn", b.Name);
            string ordinal = SpineLink.Ordinal("b", b.Name), countIdx = SpineLink.Ordinal("bc", b.Name);
            sb.AppendLine($"{b.Type}* _spineBuffer_{b.Name}() {{ {SpineAbi.SlotAt(SpineLink.Slot("b", b.Name))} return ({b.Type}*)_a; }}");
            sb.AppendLine($"uint _spineBufferRows_{b.Name}() {{ return _spineCounts()[{countIdx}]; }}");
            sb.AppendLine($"void _spineBufferEnsure_{b.Name}(uint needed) {{ if (needed > _spineBufferRows_{b.Name}()) _spineFail(SPINE_ERR_BUFFERS, ({ordinal} << 16u) | min(needed, 0xFFFFu)); }}");
            // The rows there must be: without them the world is held and the step runs again once there are. More are asked for from three quarters on.
            sb.AppendLine($"bool _spineBufferReserve_{b.Name}(uint needed) {{ uint rows = _spineBufferRows_{b.Name}(); if (needed > rows) {{ _spineHold(SPINE_PB_AGAIN, SPINE_ERR_BUFFERS, ({ordinal} << 16u) | min(needed, 0xFFFFu)); return false; }} if (needed > rows / 4u * 3u) _spineBufferEnsure_{b.Name}(rows + 1u); return true; }}");
            if (b.IsList)
            {
                // An add there was no room for takes its length back: the pool grows, and a dropped row must not count then.
                string len = $"_spineBuffer_{b.CountBuffer}()";
                sb.AppendLine($"struct _SpineBuffer_{b.Name} {{");
                sb.AppendLine($"    property uint rows {{ get {{ return _spineBufferRows_{b.Name}(); }} }} property uint count {{ get {{ return min({len}[0], _spineBufferRows_{b.Name}()); }} }}");
                sb.AppendLine($"    property {b.Type}* data {{ get {{ return _spineBuffer_{b.Name}(); }} }}");
                sb.AppendLine($"    uint add({b.Type} item) {{ uint n; InterlockedAdd({len}[0], 1u, n); uint cap = _spineBufferRows_{b.Name}(); if (n < cap) {{ _spineBuffer_{b.Name}()[n] = item; return n; }} InterlockedMin({len}[0], cap); _spineBufferEnsure_{b.Name}(n + 1u); return cap; }}");
                sb.AppendLine($"    void clear() {{ {len}[0] = 0u; }} void setCount(uint n) {{ {len}[0] = min(n, _spineBufferRows_{b.Name}()); }}");
                if (b.Count > 1)
                {
                    sb.AppendLine($"    uint countOf(uint s) {{ return min({len}[s], _spineBufferRows_{b.Name}()); }} void clearSlot(uint s) {{ {len}[s] = 0u; }} void setCountOf(uint s, uint n) {{ {len}[s] = min(n, _spineBufferRows_{b.Name}()); }}");
                    sb.AppendLine($"    uint addTo(uint s, {b.Type} item) {{ uint n; InterlockedAdd({len}[s], 1u, n); uint cap = _spineBufferRows_{b.Name}(); if (n < cap) {{ (_spineBuffer_{b.Name}() + s * cap)[n] = item; return n; }} InterlockedMin({len}[s], cap); _spineBufferEnsure_{b.Name}(n + 1u); return cap; }}");
                }
                sb.AppendLine($"    void ensure(uint needed) {{ _spineBufferEnsure_{b.Name}(needed); }} bool reserve(uint needed) {{ return _spineBufferReserve_{b.Name}(needed); }}");
                sb.AppendLine($"    {b.Type}* slot(uint s) {{ return _spineBuffer_{b.Name}() + s * _spineBufferRows_{b.Name}(); }}");
                sb.AppendLine($"    __subscript(uint i) -> {b.Type} {{ get {{ return _spineBuffer_{b.Name}()[i]; }} [nonmutating] set {{ _spineBuffer_{b.Name}()[i] = newValue; }} }}");
                sb.AppendLine("};");
                sb.AppendLine($"static const _SpineBuffer_{b.Name} {b.Name} = {{}};");
            }
            else if (b.Count == 1)
            {
                sb.AppendLine($"property {b.Type}* {b.Name} {{ get {{ return _spineBuffer_{b.Name}(); }} }}");
            }
            else
            {
                sb.AppendLine($"struct _SpineBuffer_{b.Name} {{");
                sb.AppendLine($"    property uint rows {{ get {{ return _spineBufferRows_{b.Name}(); }} }} property uint count {{ get {{ return {count}; }} }}");
                sb.AppendLine($"    void ensure(uint needed) {{ _spineBufferEnsure_{b.Name}(needed); }} bool reserve(uint needed) {{ return _spineBufferReserve_{b.Name}(needed); }}");
                sb.AppendLine($"    {b.Type}* slot(uint s) {{ return _spineBuffer_{b.Name}() + s * _spineBufferRows_{b.Name}(); }}");
                sb.AppendLine($"    __subscript(uint i) -> {b.Type} {{ get {{ return _spineBuffer_{b.Name}()[i]; }} [nonmutating] set {{ _spineBuffer_{b.Name}()[i] = newValue; }} }}");
                sb.AppendLine("};");
                sb.AppendLine($"static const _SpineBuffer_{b.Name} {b.Name} = {{}};");
            }
        }
    }

    private static void Outbox(StringBuilder sb, SpineOutboxSlot ob)
    {
        sb.AppendLine($"{ob.Type}* _spineOutbox_{ob.Name}() {{ {SpineAbi.SlotAt(SpineLink.Slot("o", ob.Name))} return ({ob.Type}*)_a; }}");
        sb.AppendLine($"property {ob.Type}* {ob.Name} {{ get {{ return _spineOutbox_{ob.Name}(); }} }}");
    }

    /// <summary><c>pool.claim()</c> returns a deterministic Surface entity id ≥ 1, from the pool's first (a link constant).</summary>
    private static void SurfacePool(StringBuilder sb, string name)
    {
        string first = $"_spineSurf_{name}";
        sb.AppendLine($"struct _SpinePool_{name} {{ Entity claim() {{ Entity s = {{ {first}, 1u }}; return s; }} Entity slot(uint i) {{ Entity s = {{ {first} + i, 1u }}; return s; }} }};");
        sb.AppendLine($"static const _SpinePool_{name} {name} = {{}};");
    }

    /// <summary>
    /// A stored vector or matrix constant as a getter: Slang (2026.21) can't hand one to another module
    /// ("Generic type/value shouldn't be handled here!"), as <see cref="SlangModules.AsGetters"/> says of the library.
    /// </summary>
    private static string Getters(string text) => SlangModules.AsGetters(text, requirePublic: false);

    /// <summary>
    /// Every struct's vector or matrix field default (<c>float4 colour = float4(…);</c>) as a call to a function made for
    /// it: Slang (2026.21) can't build such a default in another module either, while a call it can.
    /// </summary>
    internal static string FieldDefaults(string text)
    {
        if (!text.Contains("struct", StringComparison.Ordinal))
            return text;
        var sb = new StringBuilder(text.Length + 256);
        int at = 0;
        foreach (Match m in StructHead().Matches(text))
        {
            if (m.Index < at)
                continue;
            int open = m.Index + m.Length - 1, close = Closing(text, open);
            if (close < 0)
                break;
            string name = m.Groups[1].Value;
            var made = new StringBuilder();
            var body = new StringBuilder(close - open);
            int depth = 0, from = open + 1;
            for (int i = open + 1; i <= close; i++)
            {
                char c = text[i];
                if (c != '{' && c != '}' && i != close)
                    continue;
                string part = text[from..i];
                body.Append(depth == 0 ? FieldDefault().Replace(part, f =>
                {
                    string fn = $"_spineInit_{name}_{f.Groups[2].Value}";
                    made.AppendLine($"{f.Groups[1].Value} {fn}() {{ return {f.Groups[3].Value}; }}");
                    return $"{f.Groups[1].Value} {f.Groups[2].Value} = {fn}();";
                }) : part);
                body.Append(c);
                depth += c == '{' ? 1 : -1;
                from = i + 1;
            }
            sb.Append(text, at, m.Index - at).Append(made).Append(text, m.Index, open + 1 - m.Index).Append(body);
            at = close + 1;
        }
        return sb.Append(text, at, text.Length - at).ToString();
    }

    /// <summary>The <c>}</c> closing the <c>{</c> at <paramref name="open"/>; -1 when none does.</summary>
    private static int Closing(string text, int open)
    {
        int depth = 0;
        for (int i = open; i < text.Length; i++)
        {
            if (text[i] == '{') depth++;
            else if (text[i] == '}' && --depth == 0) return i;
        }
        return -1;
    }

    [GeneratedRegex(@"\bstruct\s+(\w+)[^{;]*\{")]
    private static partial Regex StructHead();

    [GeneratedRegex(@"\b((?:float|int|uint|half|bool|double)[234](?:x[234])?)\s+(\w+)\s*=\s*([^;]+);")]
    private static partial Regex FieldDefault();

    /// <summary>
    /// The text with <c>public</c> and <c>internal</c> dropped: a Slang module that marks anything makes the rest of it
    /// internal, and every unit's declarations are reached from the modules that import it.
    /// </summary>
    private static string Visible(string text) => Visibility().Replace(text, "$1");

    [GeneratedRegex(@"(^|[\s;{}])(?:public|internal)\s+(?=\w)", RegexOptions.Multiline)]
    private static partial Regex Visibility();
}
