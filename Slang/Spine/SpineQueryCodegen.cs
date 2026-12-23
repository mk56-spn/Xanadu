using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace Xanadu.Slang.Spine;

/// <summary>
/// A query over archetypes: the kinds it requires and the kinds it excludes, as key
/// masks, and, when <see cref="Any"/> is given, kinds of which it wants at least one (none given: it matches nothing). Its args entry adds the archetypes made since it last looked (Friflo's <c>lastArchetypeCount</c>) and lays
/// their rows end to end; its threads find their archetype and row in that prefix, with no per-entity test.
/// </summary>
internal sealed record SpineQuery(int Index, IReadOnlyList<int> All, IReadOnlyList<int> None, IReadOnlyList<int>? Any = null)
{
    /// <summary>
    /// The one-thread update, in an args entry: new archetypes matched, the row prefix rebuilt; returns the rows.
    /// </summary>
    public string Update(int keyWords)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"static const uint _spineQAll{Index}[{keyWords}] = {{ {Mask(All, keyWords)} }};");
        sb.AppendLine($"static const uint _spineQNone{Index}[{keyWords}] = {{ {Mask(None, keyWords)} }};");
        if (Any is not null)
            sb.AppendLine($"static const uint _spineQAny{Index}[{keyWords}] = {{ {Mask(Any, keyWords)} }};");
        return sb.Append(Body($"_spineQueryUpdate{Index}()", $"{Index}u", $"_spineQAll{Index}[_w]", $"_spineQNone{Index}[_w]", Any is null ? null : $"_spineQAny{Index}[_w]")).ToString();
    }

    /// <summary>What <see cref="UpdateAny"/> reads of a query, for the <c>_spineQueryKeys</c> table: what it requires, then what it excludes.</summary>
    public string Keys(int keyWords) => $"{Mask(All, keyWords)}, {Mask(None, keyWords)}";

    /// <summary>The update of query <c>_query</c>, whose <see cref="Keys"/> are at <c>_at</c> in <c>_spineQueryKeys</c>: one code for them all.</summary>
    public static string UpdateAny => Body("_spineQueryUpdateOf(uint _query, uint _at)", "_query", "_spineQueryKeys[_at + _w]", "_spineQueryKeys[_at + SPINE_KEY_WORDS + _w]", null);

    private static string Mask(IEnumerable<int> kinds, int keyWords) =>
        string.Join(", ", Enumerable.Range(0, keyWords).Select(w => $"0x{kinds.Where(k => k / 32 == w).Aggregate(0u, (m, k) => m | 1u << (k % 32)):X8}u"));

    private static string Body(string signature, string query, string all, string none, string? any)
    {
        string anyHit = any is null ? "" : $"\n                    bool _any = false;\n                    for (uint _w = 0u; _w < SPINE_KEY_WORDS; _w++)\n                        _any = _any || (_key[_w] & {any}) != 0u;\n                    _match = _match && _any;";
        return $$"""
            uint {{signature}}
            {
                uint* _uq = _spineQuery({{query}});
                uint _archs = min(_spineWorld()->archCount, SPINE_ARCHS);
                for (uint _a = _uq[0]; _a < _archs; _a++)
                {
                    uint* _key = _spineArch(_a) + SPINE_A_KEY;
                    bool _match = true;
                    for (uint _w = 0u; _w < SPINE_KEY_WORDS; _w++)
                        _match = _match && (_key[_w] & {{all}}) == {{all}} && (_key[_w] & {{none}}) == 0u;{{anyHit}}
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
