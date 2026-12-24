using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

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
    /// The one-thread update, in an args entry: new archetypes matched, the row prefix rebuilt; returns the rows.
    /// </summary>
    public string Update(int kindWords)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"static const uint _spineQAll{Index}[{kindWords}] = {{ {Mask(All, kindWords)} }};");
        sb.AppendLine($"static const uint _spineQNone{Index}[{kindWords}] = {{ {Mask(None, kindWords)} }};");
        List<uint> none = SpineKinds.Apart(None), any = SpineKinds.Apart(Any ?? []);
        var marks = new StringBuilder();
        if (SpineKinds.Within(All) is var within && within != SpineKinds.Every)
            marks.Append($"\n        _match = _match && _spineKeyHas(_key, 0x{within:X8}u);");
        if (none.Count > 0)
            marks.Append(Marks(sb, $"_spineQNoneOf{Index}", none, "_match = _match && !"));
        if (Any is not null)
        {
            sb.AppendLine($"static const uint _spineQAny{Index}[{kindWords}] = {{ {Mask(Any, kindWords)} }};");
            marks.Append("\n        bool _any = false;");
            marks.Append($"\n        for (uint _w = 0u; _w < SPINE_KEY_PREFAB; _w++) _any = _any || (_key[_w] & _spineQAny{Index}[_w]) != 0u;");
            if (any.Count > 0)
                marks.Append(Marks(sb, $"_spineQAnyOf{Index}", any, "_any = _any || "));
            marks.Append("\n        _match = _match && _any;");
        }

        return sb.Append(Body($"_spineQueryUpdate{Index}()", $"{Index}u", $"_spineQAll{Index}[_w]", $"_spineQNone{Index}[_w]", marks.ToString())).ToString();
    }

    /// <summary>A table of marks, and the loop that asks the key for each.</summary>
    private static string Marks(StringBuilder tables, string name, List<uint> marks, string joined)
    {
        tables.AppendLine($"static const uint {name}[{marks.Count}] = {{ {Words(marks)} }};");
        return $"\n        for (uint _m = 0u; _m < {marks.Count}u; _m++) {joined}_spineKeyHas(_key, {name}[_m]);";
    }

    /// <summary>
    /// The words of a query's row in <c>_spineQueryKeys</c>: the kinds it requires, those it excludes, the one mark that asks
    /// for every prefab it requires, then where the marks it excludes are and how many.
    /// </summary>
    public static int RowWords(int kindWords) => 2 * kindWords + 3;

    /// <summary>The table <see cref="UpdateAny"/> reads: a row a query, then the marks they exclude.</summary>
    public static string Keys(IReadOnlyList<SpineQuery> queries, int kindWords)
    {
        int after = RowWords(kindWords) * queries.Count;
        List<uint> marks = [];
        List<string> rows = [];
        foreach (SpineQuery q in queries)
        {
            List<uint> none = SpineKinds.Apart(q.None);
            rows.Add($"{Mask(q.All, kindWords)}, {Mask(q.None, kindWords)}, 0x{SpineKinds.Within(q.All):X8}u, {after + marks.Count}u, {none.Count}u");
            marks.AddRange(none);
        }

        if (marks.Count > 0)
            rows.Add(Words(marks));
        return $"static const uint _spineQueryKeys[{Math.Max(1, after + marks.Count)}] = {{ {(rows.Count == 0 ? "0u" : string.Join(", ", rows))} }};";
    }

    /// <summary>The update of query <c>_query</c>, whose row is at <c>_at</c> in <c>_spineQueryKeys</c>: one code for them all.</summary>
    public static string UpdateAny => Body("_spineQueryUpdateOf(uint _query, uint _at)", "_query", "_spineQueryKeys[_at + _w]", "_spineQueryKeys[_at + SPINE_KEY_PREFAB + _w]", """

                uint _marks = _at + 2u * SPINE_KEY_PREFAB;
                _match = _match && _spineKeyHas(_key, _spineQueryKeys[_marks]);
                for (uint _m = 0u; _m < _spineQueryKeys[_marks + 2u]; _m++) _match = _match && !_spineKeyHas(_key, _spineQueryKeys[_spineQueryKeys[_marks + 1u] + _m]);
        """);

    private static string Words(IEnumerable<uint> words) => string.Join(", ", words.Select(w => $"0x{w:X8}u"));

    private static string Mask(IEnumerable<uint> kinds, int kindWords)
    {
        uint[] mask = new uint[kindWords];
        foreach (uint kind in kinds.Where(k => !SpineKinds.IsMark(k)))
            mask[kind / 32] |= 1u << (int)(kind % 32);
        return Words(mask);
    }

    /// <param name="marks">What else an archetype whose kinds match (<c>_match</c>) is asked of its <c>_key</c>.</param>
    private static string Body(string signature, string query, string all, string none, string marks)
    {
        return $$"""
            uint {{signature}}
            {
                uint* _uq = _spineQuery({{query}});
                uint _archs = min(_spineWorld()->archCount, SPINE_ARCHS);
                for (uint _a = _uq[0]; _a < _archs; _a++)
                {
                    uint* _key = _spineArch(_a) + SPINE_A_KEY;
                    bool _match = true;
                    for (uint _w = 0u; _w < SPINE_KEY_PREFAB; _w++)
                        _match = _match && (_key[_w] & {{all}}) == {{all}} && (_key[_w] & {{none}}) == 0u;{{marks}}
                    if (!_match) continue;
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
    }

    /// <summary>
    /// The start of a query's thread: past its rows it returns; else <c>_arch</c>, <c>_row</c> and the entity
    /// <paramref name="entity"/> (id and revision) are set.
    /// </summary>
    /// <param name="query">Which query, when the step running says so and not this one's index.</param>
    public string Locate(string thread, string entity, string? query = null) => $$"""
            uint* _q = _spineQuery({{query ?? $"{Index}u"}});
            if ({{thread}} >= _q[2]) return;
            uint _lo = 0u, _hi = _q[1];
            while (_hi - _lo > 1u) { uint _mid = (_lo + _hi) / 2u; if (_q[4u + SPINE_QUERY_ARCHS + _mid] <= {{thread}}) _lo = _mid; else _hi = _mid; }
            uint _arch = _q[4u + _lo];
            uint _row = {{thread}} - _q[4u + SPINE_QUERY_ARCHS + _lo];
            uint _eid = _spineIds(_arch)[_row];
            Entity {{entity}} = { _eid, _spineNodes()[_eid].rev };
        """;
}
