using System.Collections.Generic;
using System.Linq;

namespace Xanadu.Slang.Spine;

/// <summary>
/// A query over archetypes: the kinds it requires and the kinds it excludes, as key
/// masks, and, when <see cref="Any"/> is given, kinds of which it wants at least one (none given: it matches nothing). A
/// prefab among them is asked for by its mark (<see cref="SpineKinds"/>). Its args entry adds the archetypes made since it
/// last looked (Friflo's <c>lastArchetypeCount</c>) and lays
/// their rows end to end; its threads find their archetype and row in that prefix, with no per-entity test.
/// </summary>
internal sealed record SpineQuery(int Index, IReadOnlyList<uint> All, IReadOnlyList<uint> None, IReadOnlyList<uint>? Any = null)
{
    /// <summary>
    /// Every query's row in one table: the masks of the kinds it requires, excludes and wants one of; the one mark that asks for
    /// every prefab it requires, whether it wants one of any; then where the marks it excludes and those it wants one of are, and how many.
    /// </summary>
    public static void Tables(IReadOnlyList<SpineQuery> queries, int kindWords, SpineTables tables)
    {
        int after = (3 * kindWords + Marks) * queries.Count;
        List<uint> marks = [], rows = [];
        foreach (SpineQuery q in queries.OrderBy(q => q.Index))
        {
            List<uint> none = SpineKinds.Apart(q.None), any = SpineKinds.Apart(q.Any ?? []);
            rows.AddRange([.. Mask(q.All, kindWords), .. Mask(q.None, kindWords), .. Mask(q.Any ?? [], kindWords), SpineKinds.Within(q.All), q.Any is null ? 0u : 1u,
                (uint)(after + marks.Count), (uint)none.Count, (uint)(after + marks.Count + none.Count), (uint)any.Count]);
            marks.AddRange([.. none, .. any]);
        }

        tables.Add("QueryKeys", rows.Concat(marks).Select(w => $"0x{w:X8}u"));
    }

    /// <summary>The words of a query's row after its masks.</summary>
    private const int Marks = 6;

    private static uint[] Mask(IEnumerable<uint> kinds, int kindWords)
    {
        uint[] mask = new uint[kindWords];
        foreach (uint kind in kinds.Where(k => !SpineKinds.IsMark(k)))
            mask[kind / 32] |= 1u << (int)(kind % 32);
        return mask;
    }

    /// <summary>The one-thread update of a query, by its number, for the entries that work args out: new archetypes matched, the row prefix rebuilt; returns the rows.</summary>
    public static string Update => $$"""
        uint _spineQueryUpdate(uint query)
        {
            uint* _uq = _spineQuery(query);
            uint* _keys = _spineQueryKeys();
            uint* _all = _keys + query * (3u * SPINE_KEY_PREFAB + {{Marks}}u);
            uint* _none = _all + SPINE_KEY_PREFAB;
            uint* _some = _none + SPINE_KEY_PREFAB;
            uint* _marks = _some + SPINE_KEY_PREFAB;
            uint _archs = min(_spineWorld()->archCount, SPINE_ARCHS);
            for (uint _a = _uq[0]; _a < _archs; _a++)
            {
                uint* _key = _spineArch(_a) + SPINE_A_KEY;
                bool _match = _spineKeyHas(_key, _marks[0]), _any = _marks[1] == 0u;
                for (uint _w = 0u; _w < SPINE_KEY_PREFAB; _w++)
                {
                    _match = _match && (_key[_w] & _all[_w]) == _all[_w] && (_key[_w] & _none[_w]) == 0u;
                    _any = _any || (_key[_w] & _some[_w]) != 0u;
                }
                for (uint _m = 0u; _m < _marks[3]; _m++) _match = _match && !_spineKeyHas(_key, _keys[_marks[2] + _m]);
                for (uint _m = 0u; _m < _marks[5]; _m++) _any = _any || _spineKeyHas(_key, _keys[_marks[4] + _m]);
                if (!_match || !_any) continue;
                if (_uq[1] >= SPINE_QUERY_ARCHS) { _spineFail(SPINE_ERR_QUERYARCHETYPES, _uq[1] + 1u); continue; }
                _uq[4u + _uq[1]] = _a;
                _uq[1] = _uq[1] + 1u;
            }
            _uq[0] = _archs;
            // Each archetype's first row: its count read eight archetypes at a time, so the reads overlap rather
            // than each waiting on the store before it.
            uint _rows = 0u;
            uint _n = _uq[1];
            for (uint _i = 0u; _i < _n; _i += 8u)
            {
                uint _c[8];
                [unroll] for (uint _j = 0u; _j < 8u; _j++)
                    _c[_j] = _i + _j < _n ? _spineArch(_uq[4u + _i + _j])[SPINE_A_COUNT] : 0u;
                [unroll] for (uint _j = 0u; _j < 8u; _j++)
                {
                    if (_i + _j < _n) _uq[4u + SPINE_QUERY_ARCHS + _i + _j] = _rows;
                    _rows += _c[_j];
                }
            }
            _uq[4u + SPINE_QUERY_ARCHS + _n] = _rows;
            _uq[2] = _rows;
            return _rows;
        }

        """;

    /// <summary>
    /// The start of a query's thread: past its rows it returns; else <c>_arch</c>, <c>_row</c> and the entity
    /// <paramref name="entity"/> (id and revision) are set.
    /// </summary>
    /// <param name="query">Which query: its number.</param>
    public static string Locate(string thread, string entity, string query) => $$"""
            uint* _q = _spineQuery({{query}});
            if ({{thread}} >= _q[2]) return;
            uint _lo = 0u, _hi = _q[1];
            while (_hi - _lo > 1u) { uint _mid = (_lo + _hi) / 2u; if (_q[4u + SPINE_QUERY_ARCHS + _mid] <= {{thread}}) _lo = _mid; else _hi = _mid; }
            uint _arch = _q[4u + _lo];
            uint _row = {{thread}} - _q[4u + SPINE_QUERY_ARCHS + _lo];
            uint _eid = _spineIds(_arch)[_row];
            Entity {{entity}} = { _eid, _spineNodes()[_eid].rev };
        """;
}
