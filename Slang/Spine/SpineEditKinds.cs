using System.Linq;
using System.Text;

namespace Xanadu.Slang.Spine;

/// <summary>
/// The edit step's code generated per component and relation (<see cref="SpineEditSubtree"/>): a copy's <c>Entity</c>
/// fields remapped, an entity's relation rows kept, put back and copied, and the outside scan: each link component and
/// link relation row aimed into a deleted subtree from outside it, kept as an item <c>[0 component | 1 relation, owner,
/// kind or ordinal, its row's words]</c>. The scan splits ids and relation rows into a contiguous chunk a thread, so the
/// items land in the same order every run.
/// </summary>
internal static class SpineEditKinds
{
    public static void Emit(StringBuilder sb, SpineEditCode code, string mark)
    {
        sb.AppendLine("bool _spineEdInside(Entity e) { if (e.id >= SPINE_ENTITIES) return false; uint m = _spineEdMarks()[e.id]; return m != 0u && (m & ED_CLAIM) == 0u && _spineNodes()[e.id].rev == e.gen; }");
        sb.AppendLine("void _spineEdChunk(uint n, uint t, out uint lo, out uint hi) { uint chunk = (n + ED_THREADS - 1u) / ED_THREADS; lo = min(t * chunk, n); hi = min(lo + chunk, n); }");

        sb.AppendLine("void _spineEdRemapRow(uint kind, uint64_t addr, uint pay)\n{");
        foreach (EditComponentCode c in code.Components.Where(c => c.EntityFields.Count > 0))
        {
            sb.Append($"    if (kind == {c.Kind}u) {{ {c.Name}* c = ({c.Name}*)addr;");
            foreach (string f in c.EntityFields)
                sb.Append($" c->{f} = _spineEdRemap(c->{f}, pay);");
            sb.AppendLine(" return; }");
        }
        sb.AppendLine("}");

        // An entity's relation rows: per relation, their count, then each row's value words.
        var words = new StringBuilder();
        var keep = new StringBuilder();
        var put = new StringBuilder();
        var copy = new StringBuilder();
        var add = new StringBuilder();
        foreach (EditRelationCode r in code.Relations)
        {
            string n = r.Name, w = $"({SpineAbi.SizeOf(n)} / 4u)";
            words.AppendLine($$"""
                    { uint k = _spineRelations_{{n}}(id).count; words += 1u + k * {{w}}; cmds += k; bytes += k * (({{SpineAbi.SizeOf(n)}} + 15u) & ~15u); }
                """);
            keep.AppendLine($$"""
                    {
                        {{SpineRelations.Range(n)}} range = _spineRelations_{{n}}(id);
                        _spineEdPut(pos++, range.count);
                        for (uint i = 0u; i < range.count; i++)
                        {
                            uint* v = (uint*)range.at(i);
                            for (uint q = 0u; q < {{w}}; q++) _spineEdPut(pos++, v[q]);
                        }
                    }
                """);
            put.AppendLine($$"""
                    { uint k = _spineEdGet(pos++); for (uint i = 0u; i < k; i++) { _spineEdRelAdd({{r.Ordinal}}u, id, pos); pos += {{w}}; } }
                """);
            string remap = string.Concat(r.EntityFields.Select(f => $" v->{f} = _spineEdRemap(v->{f}, pay);"));
            copy.AppendLine($$"""
                    {
                        {{SpineRelations.Range(n)}} range = _spineRelations_{{n}}(old);
                        for (uint i = 0u; i < range.count; i++)
                        {
                            uint o = _spineValueAlloc({{SpineAbi.SizeOf(n)}});
                            if (o == SPINE_NONE) return;
                            {{n}}* v = ({{n}}*)(_spineValuesAt() + uint64_t(o));
                            *v = range[i];{{remap}}
                            _spineRecord(made, SPINE_OP_REL_ADD, _spineRelType_{{n}}, o);
                        }
                    }
                """);
            add.AppendLine($$"""
                    if (ordinal == {{r.Ordinal}}u)
                    {
                        uint o = _spineValueAlloc({{SpineAbi.SizeOf(n)}});
                        if (o == SPINE_NONE) return;
                        uint* v = (uint*)(_spineValuesAt() + uint64_t(o));
                        for (uint q = 0u; q < {{w}}; q++) v[q] = _spineEdGet(pos + q);
                        _spineRecord(owner, SPINE_OP_REL_ADD, _spineRelType_{{n}}, o);
                        return;
                    }
                """);
        }
        sb.AppendLine($$"""
            /// A relation row of type `ordinal` added to `owner`, its value kept at arena place `pos`.
            void _spineEdRelAdd(uint ordinal, uint owner, uint pos)
            {
            {{add}}}
            uint _spineEdRelationWords(uint id, inout uint cmds, inout uint bytes)
            {
                uint words = 0u;
            {{words}}    return words;
            }
            void _spineEdKeepRelations(uint id, uint pos)
            {
            {{keep}}}
            void _spineEdPutRelations(uint id, uint pos)
            {
            {{put}}}
            void _spineEdCopyRelations(uint old, uint made, uint pay)
            {
            {{copy}}}
            """);
        EmitOutside(sb, code, mark);
    }

    /// <summary>The outside scan (sized, then written at <c>pos</c>) and the items put back by thread 0.</summary>
    private static void EmitOutside(StringBuilder sb, SpineEditCode code, string mark)
    {
        var scan = new StringBuilder();
        foreach (EditComponentCode c in code.Links)
        {
            scan.AppendLine($$"""
                    if (_spineHasKind(id, {{c.Kind}}u))
                    {
                        {{c.Name}} c = *({{c.Name}}*)_spineRowAt(id, {{c.Kind}}u, _spineStrides[{{c.Kind}}u]);
                        if (_spineEdInside(c.{{c.Link}}))
                        {
                            uint w = _spineStrides[{{c.Kind}}u] / 4u;
                            if (write)
                            {
                                uint* v = (uint*)&c;
                                _spineEdPut(pos, 0u); _spineEdPut(pos + 1u, id); _spineEdPut(pos + 2u, {{c.Kind}}u);
                                for (uint q = 0u; q < w; q++) _spineEdPut(pos + 3u + q, v[q]);
                            }
                            pos += 3u + w; words += 3u + w; items += 1u;
                        }
                    }
                """);
        }
        var rels = new StringBuilder();
        foreach (EditRelationCode r in code.Relations.Where(r => r.Link))
        {
            string n = r.Name, w = $"({SpineAbi.SizeOf(n)} / 4u)";
            rels.AppendLine($$"""
                    {
                        uint lo, hi;
                        _spineEdChunk(_spineRelCount_{{n}}(), t, lo, hi);
                        for (uint i = lo; i < hi; i++)
                        {
                            {{SpineRelations.Row(n)}} row = {{SpineRelations.Rows(n)}}()[i];
                            if (row.owner >= SPINE_ENTITIES || marks[row.owner] != 0u || !_spineEdInside(row.value.{{r.Key}})) continue;
                            if (write)
                            {
                                uint* v = (uint*)&row.value;
                                _spineEdPut(pos, 1u); _spineEdPut(pos + 1u, row.owner); _spineEdPut(pos + 2u, {{r.Ordinal}}u);
                                for (uint q = 0u; q < {{w}}; q++) _spineEdPut(pos + 3u + q, v[q]);
                            }
                            pos += 3u + {{w}}; words += 3u + {{w}}; items += 1u;
                        }
                    }
                """);
        }
        sb.AppendLine($$"""
            /// Thread `t`'s share of what aims into the subtree from outside: counted, and written from `pos` when `write`.
            void _spineEdOutside(uint t, bool write, uint pos, inout uint items, inout uint words)
            {
                uint* marks = _spineEdMarks();
                uint lo, hi;
                _spineEdChunk(min(_spineWorld()->sequenceId, SPINE_ENTITIES), t, lo, hi);
                for (uint id = lo; id < hi; id++)
                {
                    if (marks[id] != 0u || !_spineAlive(id)) continue;
            {{scan}}    }
            {{rels}}}
            /// Thread 0: the outside items put back (their owners still alive).
            void _spineEdPutOutside(uint pos, uint items)
            {
                for (uint i = 0u; i < items; i++)
                {
                    uint type = _spineEdGet(pos), owner = _spineEdGet(pos + 1u), kind = _spineEdGet(pos + 2u);
                    uint w = type == 0u ? _spineStrides[kind] / 4u : _spineEdRelWords(kind);
                    if (_spineAlive(owner))
                    {
                        if (type == 0u) _spineEdAddFrom(owner, kind, pos + 3u);
                        else _spineEdRelAdd(kind, owner, pos + 3u);
                    }
                    pos += 3u + w;
                }
            }
            uint _spineEdRelWords(uint ordinal)
            {
            {{string.Concat(code.Relations.Select(r => $"    if (ordinal == {r.Ordinal}u) return {SpineAbi.SizeOf(r.Name)} / 4u;\n"))}}    return 0u;
            }
            """);
    }
}
