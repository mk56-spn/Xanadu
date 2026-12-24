using System.Linq;
using System.Text;

namespace Xanadu.Slang.Spine;

/// <summary>
/// The edit step's work on kinds and relations (<see cref="SpineEditSubtree"/>): a copy's <c>Entity</c>
/// fields remapped, an entity's relation rows kept, put back and copied, and the outside scan: each link component and
/// link relation row aimed into a deleted subtree from outside it, kept as an item <c>[0 component | 1 relation, owner,
/// kind or ordinal, its row's words]</c>. The scan splits ids and relation rows into a contiguous chunk a thread, so the
/// items land in the same order every run. Which kinds those are, and where their entities sit, are tables (<see cref="SpineTables"/>).
/// </summary>
internal static class SpineEditKinds
{
    /// <summary>What a relation's ordinal is marked with among the kinds whose <c>Entity</c> fields a copy remaps.</summary>
    private const string Relation = "0x10000u";

    public static void Emit(StringBuilder sb, SpineEditCode code, SpineTables tables)
    {
        string[] entities =
        [
            .. code.Components.SelectMany(c => c.EntityFields.SelectMany(f => new[] { $"{c.Kind}u", SpineTables.FieldAt(c.Name, f) })),
            .. code.Relations.SelectMany(rel => rel.EntityFields.SelectMany(f => new[] { $"0x{0x10000 + rel.Ordinal:X}u", SpineTables.FieldAt(rel.Name, f) })),
        ];
        tables.Add("EdEntities", entities, 2);
        tables.Number("_spineEdEntityCount", entities.Length / 2);
        sb.AppendLine($$"""
            bool _spineEdInside(Entity e) { if (e.id >= SPINE_ENTITIES) return false; uint m = _spineEdMarks()[e.id]; return m != 0u && (m & ED_CLAIM) == 0u && _spineNodes()[e.id].rev == e.gen; }
            void _spineEdChunk(uint n, uint t, out uint lo, out uint hi) { uint chunk = (n + ED_THREADS - 1u) / ED_THREADS; lo = min(t * chunk, n); hi = min(lo + chunk, n); }
            /// A copied row's entities aimed inside the subtree aim at its copy: of a component's kind, or a marked relation's ordinal.
            void _spineEdRemapRow(uint kind, uint64_t addr, uint pay)
            {
                for (uint k = 0u; k < _spineEdEntityCount; k++)
                {
                    uint2 field = _spineEdEntities()[k];
                    if (field.x != kind) continue;
                    Entity* e = (Entity*)(addr + uint64_t(field.y));
                    *e = _spineEdRemap(*e, pay);
                }
            }

            // ── An entity's relation rows: per relation, their count, then each row's value words ──
            /// A relation row of type `ordinal` added to `owner`, its value kept at arena place `pos`.
            void _spineEdRelAdd(uint ordinal, uint owner, uint pos)
            {
                uint words = _spineEdRelWords(ordinal), o = _spineValueAlloc(words * 4u);
                if (o == SPINE_NONE) return;
                uint* v = (uint*)(_spineValuesAt() + uint64_t(o));
                for (uint w = 0u; w < words; w++) v[w] = _spineEdGet(pos + w);
                _spineRecord(owner, SPINE_OP_REL_ADD, ordinal, o);
            }
            uint _spineEdRelWords(uint ordinal) { return ordinal < _spineRelationCount ? _spineRel(ordinal).value : 0u; }
            uint _spineEdRelationWords(uint id, inout uint cmds, inout uint bytes)
            {
                uint words = 0u;
                for (uint type = 0u; type < _spineRelationCount; type++)
                {
                    SpineRel rel = _spineRel(type);
                    uint count = rel.of(id).y;
                    words += 1u + count * rel.value; cmds += count; bytes += count * ((rel.value * 4u + 15u) & ~15u);
                }
                return words;
            }
            void _spineEdKeepRelations(uint id, uint pos)
            {
                for (uint type = 0u; type < _spineRelationCount; type++)
                {
                    SpineRel rel = _spineRel(type);
                    uint2 range = rel.of(id);
                    _spineEdPut(pos++, range.y);
                    for (uint i = 0u; i < range.y; i++)
                    {
                        uint* v = rel.row(range.x + i);
                        for (uint w = 0u; w < rel.value; w++) _spineEdPut(pos++, v[w]);
                    }
                }
            }
            void _spineEdPutRelations(uint id, uint pos)
            {
                for (uint type = 0u; type < _spineRelationCount; type++)
                    for (uint left = _spineEdGet(pos++); left > 0u; left--) { _spineEdRelAdd(type, id, pos); pos += _spineEdRelWords(type); }
            }
            void _spineEdCopyRelations(uint old, uint made, uint pay)
            {
                for (uint type = 0u; type < _spineRelationCount; type++)
                {
                    SpineRel rel = _spineRel(type);
                    uint2 range = rel.of(old);
                    for (uint i = 0u; i < range.y; i++)
                    {
                        uint o = _spineValueAlloc(rel.value * 4u);
                        if (o == SPINE_NONE) return;
                        uint* v = (uint*)(_spineValuesAt() + uint64_t(o));
                        uint* from = rel.row(range.x + i);
                        for (uint w = 0u; w < rel.value; w++) v[w] = from[w];
                        _spineEdRemapRow({{Relation}} | type, uint64_t(v), pay);
                        _spineRecord(made, SPINE_OP_REL_ADD, type, o);
                    }
                }
            }

            // ── What aims into the subtree from outside ──
            void _spineEdKeepOutside(uint type, uint owner, uint kind, uint* v, uint n, bool write, inout uint pos, inout uint items, inout uint words)
            {
                if (write)
                {
                    _spineEdPut(pos, type); _spineEdPut(pos + 1u, owner); _spineEdPut(pos + 2u, kind);
                    for (uint w = 0u; w < n; w++) _spineEdPut(pos + 3u + w, v[w]);
                }
                pos += 3u + n; words += 3u + n; items += 1u;
            }
            /// Thread `t`'s share of it: counted, and written from `pos` when `write`.
            void _spineEdOutside(uint t, bool write, uint pos, inout uint items, inout uint words)
            {
                uint* marks = _spineEdMarks();
                uint lo, hi;
                _spineEdChunk(min(_spineWorld()->sequenceId, SPINE_ENTITIES), t, lo, hi);
                for (uint id = lo; id < hi; id++)
                {
                    if (marks[id] != 0u || !_spineAlive(id)) continue;
                    for (uint k = 0u; k < _spineLinkKindCount; k++)
                    {
                        uint kind = _spineLinkKinds()[k].x;
                        if (!_spineHasKind(id, kind)) continue;
                        uint64_t row = _spineRowAt(id, kind, _spineStrides()[kind]);
                        if (_spineEdInside(*(Entity*)(row + uint64_t(_spineLinkKinds()[k].y))))
                            _spineEdKeepOutside(0u, id, kind, (uint*)row, _spineStrides()[kind] / 4u, write, pos, items, words);
                    }
                }
                for (uint type = 0u; type < _spineRelationCount; type++)
                {
                    SpineRel rel = _spineRel(type);
                    if (rel.link == 0u) continue;
                    _spineEdChunk(rel.head()[0], t, lo, hi);
                    for (uint i = lo; i < hi; i++)
                    {
                        uint* row = rel.row(i);
                        uint owner = row[rel.owner];
                        Entity aim = { row[rel.key], row[rel.key + 1u] };
                        if (owner < SPINE_ENTITIES && marks[owner] == 0u && _spineEdInside(aim))
                            _spineEdKeepOutside(1u, owner, type, row, rel.value, write, pos, items, words);
                    }
                }
            }
            /// Thread 0: the outside items put back (their owners still alive).
            void _spineEdPutOutside(uint pos, uint items)
            {
                for (uint i = 0u; i < items; i++)
                {
                    uint type = _spineEdGet(pos), owner = _spineEdGet(pos + 1u), kind = _spineEdGet(pos + 2u);
                    uint w = type == 0u ? _spineStrides()[kind] / 4u : _spineEdRelWords(kind);
                    if (_spineAlive(owner))
                    {
                        if (type == 0u) _spineEdAddFrom(owner, kind, pos + 3u);
                        else _spineEdRelAdd(kind, owner, pos + 3u);
                    }
                    pos += 3u + w;
                }
            }
            """);
    }
}
