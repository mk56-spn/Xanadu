using System.Collections.Generic;
using System.Linq;
using System.Text;
using XSlang;
using XSlang.Compiler;

namespace Xanadu.Slang.Spine;

/// <summary>
/// Relations on the Spine (Docs/xslang/spine.md §9.4f), Friflo's <c>IRelation&lt;TKey&gt;</c> and <c>ILinkRelation</c>:
/// an entity carries any number of a relation type, one per key. Friflo keeps a type's relations as one archetype of
/// its own (<c>AbstractEntityRelations</c>: an entity id and a value a row) with a map from owner to its rows; here a
/// type's rows are one array sorted by (owner, key), so an owner's rows are a run found by binary search and nothing
/// costs an entity that carries none. Adds and removes are commands in the world's stream, played back with it
/// (<see cref="SpineRelationPlayback"/>); in-place writes go through <c>at&lt;R&gt;(e, key)</c>, as a component's do.
/// </summary>
public static class SpineRelations
{
    /// <summary>The rows a relation type holds without a capacity written (<c>relation Buff by kind { … }</c>).</summary>
    public const int DefaultCapacity = 4096;

    /// <summary>
    /// The most rows a type holds: its rows and one playback's commands (as many again) sort in one workgroup, which
    /// handles 16384 records.
    /// </summary>
    public const int MaxCapacity = 8192;

    /// <summary>The most relation types a plan holds: a command keeps the type's ordinal as its 8-bit kind.</summary>
    public const int MaxTypes = 256;

    /// <summary>The relations cap's error word: the type's ordinal from this bit up.</summary>
    public const int ErrorOrdinalShift = 24;

    /// <summary>Set when a playback's commands of the type overflowed; clear, its rows did.</summary>
    public const uint ErrorCommands = 1u << 23;

    /// <summary>How many were asked for, in the low bits.</summary>
    public const uint ErrorAskedMask = ErrorCommands - 1u;

    internal static string Row(string n) => $"_SpineRow_{n}";
    internal static string Head(string n) => $"_spineRelHead_{n}";
    internal static string Rows(string n) => $"_spineRelRows_{n}";
    internal static string Spare(string n) => $"_spineRelSpare_{n}";
    internal static string Work(string n) => $"_spineRelWork_{n}";
    internal static string Gather(string n) => $"_spineRelGather_{n}";
    internal static string Count(string n) => $"_spineRelCount_{n}";
    internal static string Lower(string n) => $"_spineRelLower_{n}";
    internal static string Find(string n) => $"_spineRelFind_{n}";
    internal static string Range(string n) => $"_SpineRelations_{n}";
    internal static string Remove(string n) => $"_spineRelRemove_{n}";
    internal static string Playback(string n) => $"_spineRelPlayback_{n}";

    /// <summary>Each relation type's slots, in declaration order; caps and keys checked loudly.</summary>
    internal static List<SpineRelationSlot> Slots(SpineIr ir, SpineConstants constants, ref int next)
    {
        if (ir.Relations.Count > MaxTypes)
            throw new XsError(ir.Relations[MaxTypes].SourceLabel, ir.Relations[MaxTypes].Line,
                $"a plan holds {MaxTypes} relation types; this one declares {ir.Relations.Count} (a command keeps the type in 8 bits)");
        List<SpineRelationSlot> slots = [];
        foreach (SpineRelation rel in ir.Relations)
        {
            if (!RelationKeys.Fits(rel.KeyType))
                throw new XsError(rel.SourceLabel, rel.Line, $"relation {rel.Name}'s key {rel.Key} is a {rel.KeyType}; a key is one 32-bit whole number (uint, int, an enum) or an Entity");
            long capacity = rel.CapacityExpr is null ? DefaultCapacity : constants.Evaluate(rel.CapacityExpr)
                ?? throw new XsError(rel.SourceLabel, rel.Line, $"relation {rel.Name}: capacity '{rel.CapacityExpr}' isn't a whole-number constant");
            if (capacity < 1 || capacity > MaxCapacity)
                throw new XsError(rel.SourceLabel, rel.Line, capacity < 1
                    ? $"relation {rel.Name}: capacity {capacity} must be at least 1"
                    : $"relation {rel.Name}: capacity {capacity} is above {MaxCapacity}; a type's rows and a playback's commands sort in one workgroup, so a larger one is not supported yet");
            int cap = (int)capacity, sort = 1;
            while (sort < 2 * cap) sort <<= 1;
            slots.Add(new SpineRelationSlot(rel.Name, slots.Count, rel.Key, rel.KeyType, next++, next++, next++, 0, cap, sort));
        }
        return slots;
    }

    /// <summary>Each relation's struct and its row (the value, then its owner's id), beside the components'.</summary>
    internal static string Types(SpineIr ir)
    {
        var sb = new StringBuilder();
        foreach (SpineRelation rel in ir.Relations)
        {
            sb.AppendLine(SpineLines.Mark(rel.SourceLabel, rel.Line, $"struct {rel.Name} {{ {rel.BodyText} }};"));
            sb.AppendLine($"struct {Row(rel.Name)} {{ {rel.Name} value; uint owner; }};");
        }
        return sb.ToString();
    }

    /// <summary>A key as the rows sort it: an entity key's id, any other key as a uint.</summary>
    internal static string KeyOf(SpineRelationSlot rel, string value) => rel.Link ? $"({value}).id" : $"uint({value})";

    /// <summary>
    /// Every relation type's reach and accessors (after the world's, before helpers): its rows by BDA slot, the run an
    /// owner's rows make, <c>get/has/at/set</c> by key, <c>count</c> and <c>relations</c> for an owner, remove by key;
    /// then playback (<see cref="SpineRelationPlayback"/>) and the init pass's clear. Empty functions without relations.
    /// </summary>
    internal static string Header(SpineSlots slots)
    {
        var sb = new StringBuilder(4096);
        foreach (SpineRelationSlot rel in slots.Relations)
            Accessors(sb, rel);
        sb.Append(SpineRelationPlayback.Source(slots));
        sb.AppendLine("void _spineRelationsClear()\n{");
        foreach (SpineRelationSlot rel in slots.Relations)
            sb.AppendLine($"    {Head(rel.Name)}()[0] = 0u; for (uint w = 0u; w < 4u; w++) {Work(rel.Name)}()[w] = 0u;");
        sb.AppendLine("}");
        return sb.ToString();
    }

    private static void Accessors(StringBuilder sb, SpineRelationSlot rel)
    {
        string n = rel.Name, row = Row(n), k = rel.KeyType;
        string keyAt = KeyOf(rel, $"{Rows(n)}()[i].value.{rel.Key}");
        sb.AppendLine($$"""
            static const uint _spineRelType_{{n}} = {{rel.Ordinal}}u;
            uint* {{Head(n)}}() { {{SpineAbi.SlotAddr(rel.RowsBdaSlot)}} return (uint*)_a; }
            {{row}}* {{Rows(n)}}() { {{SpineAbi.SlotAddr(rel.RowsBdaSlot)}} return ({{row}}*)(_a + {{SpineRelationSlot.HeadBytes}}ull); }
            {{row}}* {{Spare(n)}}() { {{SpineAbi.SlotAddr(rel.SpareBdaSlot)}} return ({{row}}*)_a; }
            uint* {{Work(n)}}() { {{SpineAbi.SlotAddr(rel.WorkBdaSlot)}} return (uint*)_a; }
            uint* {{Gather(n)}}() { return {{Work(n)}}() + 4u + 4u * {{rel.SortSize}}u; }
            uint {{Count(n)}}() { return min({{Head(n)}}()[0], {{rel.Capacity}}u); }
            uint _spineRelKeyAt_{{n}}(uint i) { return {{keyAt}}; }
            /// The first row at or past (owner, key): the rows are sorted by owner, then key.
            uint {{Lower(n)}}(uint owner, uint key)
            {
                uint lo = 0u, hi = {{Count(n)}}();
                while (lo < hi)
                {
                    uint mid = (lo + hi) >> 1u, o = {{Rows(n)}}()[mid].owner;
                    if (o < owner || (o == owner && _spineRelKeyAt_{{n}}(mid) < key)) lo = mid + 1u; else hi = mid;
                }
                return lo;
            }
            /// The row of (owner, key); SPINE_NONE when the owner carries none with that key.
            uint {{Find(n)}}(uint owner, uint key)
            {
                if (owner >= SPINE_ENTITIES) return SPINE_NONE;
                uint i = {{Lower(n)}}(owner, key);
                return i < {{Count(n)}}() && {{Rows(n)}}()[i].owner == owner && _spineRelKeyAt_{{n}}(i) == key ? i : SPINE_NONE;
            }
            /// An owner's relations of this type, in key order (Friflo's Relations<T>): r.count, r[i], r.at(i).
            struct {{Range(n)}}
            {
                uint first; uint count;
                __subscript(uint i) -> {{n}} { get { return {{Rows(n)}}()[first + i].value; } }
                {{n}}* at(uint i) { return &{{Rows(n)}}()[first + i].value; }
            };
            {{Range(n)}} _spineRelations_{{n}}(uint id)
            {
                {{Range(n)}} r; r.first = 0u; r.count = 0u;
                if (id >= SPINE_ENTITIES) return r;
                r.first = {{Lower(n)}}(id, 0u);
                r.count = {{Lower(n)}}(id + 1u, 0u) - r.first;
                return r;
            }
            {{Range(n)}} _spineRelations_{{n}}(Entity e) { return _spineRelations_{{n}}(_spineLive(e) ? e.id : SPINE_ENTITIES); }
            uint _spineRelCountOf_{{n}}(uint id) { return _spineRelations_{{n}}(id).count; }
            uint _spineRelCountOf_{{n}}(Entity e) { return _spineRelations_{{n}}(e).count; }
            bool _spineHas_{{n}}(uint id) { return _spineRelCountOf_{{n}}(id) != 0u; }
            bool _spineHas_{{n}}(Entity e) { return _spineRelCountOf_{{n}}(e) != 0u; }
            bool _spineHas_{{n}}(uint id, {{k}} key) { return {{Find(n)}}(id, {{KeyOf(rel, "key")}}) != SPINE_NONE; }
            bool _spineHas_{{n}}(Entity e, {{k}} key) { return _spineLive(e) && _spineHas_{{n}}(e.id, key); }
            /// The value under key, or zero when there is none (Friflo's TryGetRelation, its default).
            {{n}} _spineGet_{{n}}(uint id, {{k}} key) { uint i = {{Find(n)}}(id, {{KeyOf(rel, "key")}}); return i == SPINE_NONE ? ({{n}})0 : {{Rows(n)}}()[i].value; }
            {{n}} _spineGet_{{n}}(Entity e, {{k}} key) { return _spineLive(e) ? _spineGet_{{n}}(e.id, key) : ({{n}})0; }
            /// The value under key to write in place, or the void (written, never read) when there is none. Its key isn't to change.
            {{n}}* _spineAt_{{n}}(uint id, {{k}} key) { uint i = {{Find(n)}}(id, {{KeyOf(rel, "key")}}); return i == SPINE_NONE ? ({{n}}*)_spinePoolAt() : &{{Rows(n)}}()[i].value; }
            {{n}}* _spineAt_{{n}}(Entity e, {{k}} key) { return _spineLive(e) ? _spineAt_{{n}}(e.id, key) : ({{n}}*)_spinePoolAt(); }
            /// Adds the relation, or replaces the one under its key, at playback: the last recorded wins.
            void _spineSet_{{n}}(uint id, {{n}} v)
            {
                uint o = _spineValueAlloc(uint(sizeof({{n}})));
                if (o == SPINE_NONE) return;
                *({{n}}*)(_spineValuesAt() + uint64_t(o)) = v;
                _spineRecord(id, SPINE_OP_REL_ADD, _spineRelType_{{n}}, o);
            }
            void _spineSet_{{n}}(Entity e, {{n}} v) { if (_spineSame(e)) _spineSet_{{n}}(e.id, v); }
            /// Removes the relation under key at playback; none there, nothing happens.
            void {{Remove(n)}}(uint id, {{k}} key) { _spineRecord(id, SPINE_OP_REL_REMOVE, _spineRelType_{{n}}, {{KeyOf(rel, "key")}}); }
            void {{Remove(n)}}(Entity e, {{k}} key) { if (_spineSame(e)) {{Remove(n)}}(e.id, key); }
            """);
    }

    /// <summary>
    /// <c>each relation r of R [of entity e]</c>'s start: a thread a row, the row copied into <c>r</c> and its owner as
    /// <c>e</c>.
    /// </summary>
    internal static string Enter(RelationDomain domain)
    {
        string n = domain.Type;
        var sb = new StringBuilder();
        sb.AppendLine($"    if (_tid.x >= {Count(n)}()) return;");
        sb.AppendLine($"    {Row(n)}* _relRow = {Rows(n)}() + _tid.x;");
        sb.AppendLine($"    {n} {domain.Row} = _relRow->value;");
        if (domain.Owner is { } owner)
            sb.AppendLine($"    Entity {owner} = {{ _relRow->owner, _spineNodes()[_relRow->owner].rev }};");
        return sb.ToString();
    }

    /// <summary>Its end: the row written back, but for its key (keys only change by adding and removing).</summary>
    internal static string Leave(RelationDomain domain, SpineSlots slots)
    {
        SpineRelationSlot rel = slots.Relations.FirstOrDefault(r => r.Name == domain.Type)
            ?? throw new XsError("<spine>", 0, $"each relation {domain.Row} of {domain.Type}: {domain.Type} isn't a declared relation");
        return $"    {domain.Row}.{rel.Key} = _relRow->value.{rel.Key}; _relRow->value = {domain.Row};";
    }

    /// <summary>
    /// <paramref name="ir"/> with each link relation offered to the index (spine.md §9.4h) as a source of incoming links,
    /// so <c>incomingCount&lt;R&gt;(target)</c> / <c>incomingEntity&lt;R&gt;(target, i)</c> list the owners aiming at a
    /// target. Like a link component's, it is rebuilt at the frame's start when the relation's playback changed its rows, from
    /// the rows as the last playback left them.
    /// </summary>
    internal static SpineIr IndexLinks(SpineIr ir) => ir with
    {
        IndexSources = [.. ir.IndexSources, .. ir.Relations.Where(rel => rel.IsLink).Select(rel => new SpineIndexSource(
            rel.Name, ComponentIndexKind.Link, "Entity",
            Gather: $"    uint _n = {Count(rel.Name)}(); uint _chunk = (_n + {SpineIndex.Threads - 1}u) / {SpineIndex.Threads}u; "
                + $"uint _lo = min(t * _chunk, _n), _hi = min(_lo + _chunk, _n); "
                + $"for (uint i = _lo; i < _hi; i++) _spineIndexPush_{rel.Name}(_spineRelKeyAt_{rel.Name}(i), {Rows(rel.Name)}()[i].owner);"))],
    };
}
