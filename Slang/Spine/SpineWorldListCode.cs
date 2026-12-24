using System.Collections.Generic;
using System.Linq;
using XSlang.Compiler;
using static Xanadu.Slang.Spine.SpineWorldList;

namespace Xanadu.Slang.Spine;

/// <summary>
/// <see cref="SpineWorldList"/>'s steps on the GPU: the place of every entity that shows, in pre-order, worked out in
/// parallel however many there are, and the page of rows asked for.
/// <para>
/// Each entity gets a slot: a parent's children in a row, in their order, and after all children the roots by id (two
/// prefix sums over the ids: <c>count</c>, <c>sums</c>, <c>slots</c>). Each entity that shows adds one to its own slot and
/// to every parent's above it (<c>show</c>), so a slot holds how many rows its entity's subtree takes. A prefix sum over
/// the slots (<c>scan</c>, <c>page</c>) then gives the rows before an entity among its siblings as one subtraction, and
/// its place is that added up the tree (<c>rows</c>).
/// </para>
/// Sums wrap around a <c>uint</c> harmlessly: only differences are read.
/// </summary>
internal static class SpineWorldListCode
{
    /// <summary>The steps in order, and whether a group a block of ids runs (its args written by <c>begin</c>) or one.</summary>
    public static readonly (string Phase, bool EveryId)[] Phases =
        [("begin", false), ("count", true), ("sums", false), ("slots", true), ("show", true), ("scan", true), ("page", false), ("rows", true)];

    /// <summary>The sums a block of ids keeps (children, roots, slots), and the words of state after them.</summary>
    public const int BlockLists = 3, StateWords = 8;

    public static string Call(string phase) => $"_wl_{phase}(_gid.x, _wg.x);";

    /// <summary>The steps' code, in the plan module; empty in a plan without the list.</summary>
    public static string Header(SpineIr ir) => !ir.Inboxes.Any(i => i.Name == Request) ? ""
        : Shared + Begin(ir) + Count + Sums + Slots + Show + Scan + Page + Rows;

    private static readonly string Shared = $$"""
        property uint WL_BLOCKS { get { return (_spineFrame.ids + {{GroupThreads - 1}}u) / {{GroupThreads}}u; } }
        static const uint WL_OPEN = 1u, WL_SHOWN = 2u, WL_HELD = 4u, WL_ROOT_SHIFT = 8u;
        groupshared uint _wlA[256];
        groupshared uint _wlB[256];
        uint* _wlRequest() { return _spineInbox_{{Request}}(); }
        uint* _wlPage() { return _spineList_{{SpineWorldList.Page}}(); }
        uint* _wlArches() { return _spineList_{{Archetypes}}(); }
        /// An id's flags, and from WL_ROOT_SHIFT up its place among the roots.
        uint* _wlMarks() { return _spineList_{{Prefix}}begin__marks(); }
        /// The slot of an id's first child.
        uint* _wlBases() { return _spineList_{{Prefix}}begin__bases(); }
        /// A slot's rows; after `scan`, the rows of the slots before it in its block.
        uint* _wlSizes() { return _spineList_{{Prefix}}begin__sizes(); }
        /// A block's children, roots and slots' rows, each then summed over the blocks before it; then the state.
        uint* _wlBlocks() { return _spineList_{{Prefix}}begin__blocks(); }
        uint* _wlState() { return _wlBlocks() + {{BlockLists}}u * WL_BLOCKS; }
        static const uint WL_CHILDREN = 0u, WL_ROOTS = 1u, WL_ROWS = 2u, WL_ARCH = 3u;
        uint _wlIds() { return min(_spineWorld()->sequenceId, SPINE_ENTITIES); }
        /// _wlA and _wlB each summed over the lanes, this one's included.
        void _wlSum(uint t)
        {
            for (uint step = 1u; step < 256u; step <<= 1u)
            {
                GroupMemoryBarrierWithGroupSync();
                uint a = t >= step ? _wlA[t - step] : 0u, b = t >= step ? _wlB[t - step] : 0u;
                GroupMemoryBarrierWithGroupSync();
                _wlA[t] += a;
                _wlB[t] += b;
            }
            GroupMemoryBarrierWithGroupSync();
        }
        uint _wlFirst(uint parent) { return parent == SPINE_NONE ? _wlState()[WL_CHILDREN] : _wlBases()[parent]; }
        uint _wlSlot(uint id)
        {
            SpineTreeRow tr = _spineTreeRows()[id];
            return tr.parent == SPINE_NONE ? _wlState()[WL_CHILDREN] + (_wlMarks()[id] >> WL_ROOT_SHIFT) : _wlBases()[tr.parent] + tr.index;
        }
        /// The rows in the slots before `slot`.
        uint _wlBefore(uint slot) { return slot >= _wlIds() ? _wlState()[WL_ROWS] : _wlSizes()[slot] + _wlBlocks()[2u * WL_BLOCKS + slot / 256u]; }
        /// Where a shown entity sits among the rows, its parent's place + 1 (0 at the top), and how deep.
        uint _wlPlace(uint id, out uint above, out uint depth)
        {
            uint place = 0xFFFFFFFFu;
            above = 0u; depth = 0u;
            for (uint q = id, steps = 0u; q != SPINE_NONE && steps <= SPINE_TREE_DEPTH; steps++)
            {
                uint parent = _spineTreeRows()[q].parent;
                uint mine = _wlBefore(_wlSlot(q)) - _wlBefore(_wlFirst(parent)) + 1u;
                place += mine;
                if (steps == 0u) above = 0u - mine;
                if (parent != SPINE_NONE) depth++;
                q = parent;
            }
            above = depth == 0u ? 0u : place + above + 1u;
            return place;
        }

        """;

    private static string Begin(SpineIr ir)
    {
        IEnumerable<string> everyId = Phases.Where(p => p.EveryId).Select(p => SpineLink.Args(Prefix + p.Phase));
        return $$"""
            // The page's head cleared, and a group a block of ids for the steps that run over them.
            void _wl_begin(uint t, uint g)
            {
                if (t < {{RowsAt}}u) _wlPage()[t] = t == 0u ? _wlRequest()[0] : 0u;
                if (t != 0u) return;
                uint blocks = (_wlIds() + 255u) / 256u;
            {{string.Concat(everyId.Select(at => $"    _spineArgs()[{at}] = uint4(blocks, 1u, 1u, 0u);\n"))}}
            }

            """;
    }

    private const string Count = """
        // Each id's flags and rows cleared, and a block's children and roots counted.
        void _wl_count(uint t, uint g)
        {
            uint id = g * 256u + t;
            bool alive = id < _wlIds() && _spineAlive(id);
            SpineTreeRow tr = _spineTreeRows()[min(id, SPINE_ENTITIES - 1u)];
            if (id < _wlIds()) { _wlMarks()[id] = 0u; _wlSizes()[id] = 0u; }
            _wlA[t] = alive ? tr.count : 0u;
            _wlB[t] = alive && tr.parent == SPINE_NONE ? 1u : 0u;
            _wlSum(t);
            if (t != 255u) return;
            _wlBlocks()[g] = _wlA[255];
            _wlBlocks()[WL_BLOCKS + g] = _wlB[255];
        }

        """;

    private static readonly string Sums = $$"""
        // A key as it is listed: as many words of kinds as the most there can be, then its prefab's number.
        void _wlKey(uint* key, uint* to)
        {
            for (uint w = 0u; w < {{KindWords}}u; w++) to[w] = w < SPINE_KEY_PREFAB ? key[w] : 0u;
            to[{{KindWords}}] = key[SPINE_KEY_PREFAB];
        }
        // The blocks' sums; the open branches marked, a revealed entity's parents among them; the archetypes.
        void _wl_sums(uint t, uint g)
        {
            uint blocks = (_wlIds() + 255u) / 256u, per = (blocks + 255u) / 256u;
            uint a = 0u, b = 0u;
            for (uint i = t * per; i < min((t + 1u) * per, blocks); i++) { a += _wlBlocks()[i]; b += _wlBlocks()[WL_BLOCKS + i]; }
            _wlA[t] = a; _wlB[t] = b;
            _wlSum(t);
            uint atA = _wlA[t] - a, atB = _wlB[t] - b;
            for (uint i = t * per; i < min((t + 1u) * per, blocks); i++)
            {
                uint children = _wlBlocks()[i], roots = _wlBlocks()[WL_BLOCKS + i];
                _wlBlocks()[i] = atA; _wlBlocks()[WL_BLOCKS + i] = atB;
                atA += children; atB += roots;
            }
            if (t == 255u) { _wlState()[WL_CHILDREN] = _wlA[255]; _wlState()[WL_ROOTS] = _wlB[255]; }
            if (t == 0u) _wlState()[WL_ARCH] = SPINE_NONE;
            AllMemoryBarrierWithGroupSync();

            uint* request = _wlRequest();
            uint* page = _wlPage();
            uint was;
            for (uint k = t; k < min(request[{{RequestOpens}}], {{MostOpen}}u); k += 256u)
            {
                uint key = request[{{RequestOpens + 1}}u + k];
                if (key != 0u && key <= _wlIds()) InterlockedOr(_wlMarks()[key - 1u], WL_OPEN, was);
            }
            uint requested = request[4];
            for (uint arch = t; arch < _spineWorld()->archCount; arch += 256u)
            {
                uint* r = _spineArch(arch);
                uint key = 2166136261u;
                for (uint w = 0u; w < SPINE_KEY_WORDS; w++) key = (key ^ r[SPINE_A_KEY + w]) * 16777619u;
                key = clamp(key, 2u, 0xFFFFFFFEu);
                if (requested != 0u && key == requested) _wlState()[WL_ARCH] = arch;
                uint holds = r[SPINE_A_COUNT];
                if (holds == 0u) continue;
                InterlockedAdd(page[1], holds, was);
                InterlockedAdd(page[6], 1u, was);
                if (request[5] == 0u || was >= {{MostArchetypes}}u) continue;
                uint* o = _wlArches() + was * {{ArchWords}}u;
                o[0] = key; o[1] = holds;
                _wlKey(r + SPINE_A_KEY, o + 2u);
            }
            if (t != 0u || request[3] == 0u) return;
            page[8] = request[3];
            if (!_spineAlive(request[3] - 1u)) return;
            uint parents = 0u;
            for (uint p = _spineTreeRows()[request[3] - 1u].parent; p != SPINE_NONE && parents <= SPINE_TREE_DEPTH; p = _spineTreeRows()[p].parent)
            {
                InterlockedOr(_wlMarks()[p], WL_OPEN, was);
                if (parents < {{MostParents}}u) page[{{Head}}u + parents] = p + 1u;
                parents++;
            }
            page[9] = min(parents, {{MostParents}}u);
        }

        """;

    private const string Slots = """
        // Each id's children's first slot, and a root's place among the roots.
        void _wl_slots(uint t, uint g)
        {
            uint id = g * 256u + t;
            bool alive = id < _wlIds() && _spineAlive(id);
            SpineTreeRow tr = _spineTreeRows()[min(id, SPINE_ENTITIES - 1u)];
            uint a = alive ? tr.count : 0u, b = alive && tr.parent == SPINE_NONE ? 1u : 0u;
            _wlA[t] = a; _wlB[t] = b;
            _wlSum(t);
            if (!alive) return;
            _wlBases()[id] = _wlBlocks()[g] + _wlA[t] - a;
            if (b != 0u) _wlMarks()[id] |= (_wlBlocks()[WL_BLOCKS + g] + _wlB[t] - b) << WL_ROOT_SHIFT;
        }

        """;

    private static readonly string Show = $$"""
        /// Whether an entity holds what is asked: the archetype, and every word of the filter in its id, its kinds or its prefabs.
        bool _wlHolds(uint id)
        {
            uint* request = _wlRequest();
            uint arch = _spineNodes()[id].arch;
            if (request[4] != 0u && arch != _wlState()[WL_ARCH]) return false;
            for (uint k = 0u; k < request[6]; k++)
            {
                uint* term = request + {{RequestTerms}}u + k * {{TermWords}}u;
                bool holds = false;
                uint* key = _spineArch(arch) + SPINE_A_KEY;
                for (uint w = 0u; w < SPINE_KEY_PREFAB; w++) holds = holds || (key[w] & term[4u + w]) != 0u;
                for (uint m = 0u; m < term[3]; m++) holds = holds || _spineKeyHas(key, request[term[2] + m]);
                uint digits = term[1] & 255u;
                if (!holds && digits != 0u)
                {
                    uint span = 1u;
                    for (uint d = 1u; d < digits; d++) span *= 10u;
                    // Every run of so many digits in the id, from its end: the last one starts it.
                    for (uint x = id; (digits == 1u || x >= span) && !holds; x /= 10u)
                    {
                        holds = x % (span * 10u) == term[0] && ((term[1] & {{TermStarts}}u) == 0u || x < span * 10u);
                        if (x < 10u) break;
                    }
                }
                if (!holds) return false;
            }
            return true;
        }
        // Which entities show, each adding a row to itself and all above it: without a filter those whose parents are all
        // open; with one those that hold it and all above them, each parent counted by the thread that marks it first.
        void _wl_show(uint t, uint g)
        {
            uint id = g * 256u + t, was;
            if (id >= _wlIds() || !_spineAlive(id)) return;
            if (_wlRequest()[4] != 0u || _wlRequest()[6] != 0u)
            {
                if (!_wlHolds(id)) return;
                InterlockedOr(_wlMarks()[id], WL_HELD, was);
                for (uint p = id, up = 0u; p != SPINE_NONE && up <= SPINE_TREE_DEPTH; p = _spineTreeRows()[p].parent, up++)
                {
                    InterlockedOr(_wlMarks()[p], WL_SHOWN, was);
                    if ((was & WL_SHOWN) != 0u) return;
                    for (uint q = p, more = 0u; q != SPINE_NONE && more <= SPINE_TREE_DEPTH; q = _spineTreeRows()[q].parent, more++)
                        InterlockedAdd(_wlSizes()[_wlSlot(q)], 1u, was);
                }
                return;
            }
            for (uint p = _spineTreeRows()[id].parent, up = 0u; p != SPINE_NONE && up <= SPINE_TREE_DEPTH; p = _spineTreeRows()[p].parent, up++)
                if ((_wlMarks()[p] & WL_OPEN) == 0u) return;
            InterlockedOr(_wlMarks()[id], WL_SHOWN | WL_HELD, was);
            for (uint q = id, more = 0u; q != SPINE_NONE && more <= SPINE_TREE_DEPTH; q = _spineTreeRows()[q].parent, more++)
                InterlockedAdd(_wlSizes()[_wlSlot(q)], 1u, was);
        }

        """;

    private const string Scan = """
        // A block's slots summed: each then holds the rows before it in the block.
        void _wl_scan(uint t, uint g)
        {
            uint slot = g * 256u + t;
            uint mine = slot < _wlIds() ? _wlSizes()[slot] : 0u;
            _wlA[t] = mine; _wlB[t] = 0u;
            _wlSum(t);
            if (slot < _wlIds()) _wlSizes()[slot] = _wlA[t] - mine;
            if (t == 255u) _wlBlocks()[2u * WL_BLOCKS + g] = _wlA[255];
        }

        """;

    private static readonly string Page = $$"""
        // The blocks' rows summed, then the page's head: how many rows show, where the page starts (turned to a revealed
        // entity it wouldn't hold, kept within the rows), and the selected entity's place.
        void _wl_page(uint t, uint g)
        {
            uint blocks = (_wlIds() + 255u) / 256u, per = (blocks + 255u) / 256u;
            uint* sums = _wlBlocks() + 2u * WL_BLOCKS;
            uint mine = 0u;
            for (uint i = t * per; i < min((t + 1u) * per, blocks); i++) mine += sums[i];
            _wlA[t] = mine; _wlB[t] = 0u;
            _wlSum(t);
            uint at = _wlA[t] - mine;
            for (uint i = t * per; i < min((t + 1u) * per, blocks); i++) { uint rows = sums[i]; sums[i] = at; at += rows; }
            if (t == 255u) _wlState()[WL_ROWS] = _wlA[255];
            AllMemoryBarrierWithGroupSync();
            if (t != 0u) return;
            uint* request = _wlRequest();
            uint* page = _wlPage();
            uint roots = _wlState()[WL_CHILDREN];
            uint shown = _wlBefore(roots + _wlState()[WL_ROOTS]) - _wlBefore(roots);
            uint first = request[1], above, depth;
            if (request[3] != 0u && _spineAlive(request[3] - 1u) && (_wlMarks()[request[3] - 1u] & WL_SHOWN) != 0u)
            {
                uint place = _wlPlace(request[3] - 1u, above, depth);
                if (place < first || place >= first + {{PageRows}}u) first = place - min(place, {{PageRows / 2}}u);
            }
            first = min(first, shown > {{PageRows}}u ? shown - {{PageRows}}u : 0u);
            page[2] = shown;
            page[3] = first;
            page[4] = min(shown - first, {{PageRows}}u);
            if (request[2] != 0u && _spineAlive(request[2] - 1u) && (_wlMarks()[request[2] - 1u] & WL_SHOWN) != 0u)
                page[5] = _wlPlace(request[2] - 1u, above, depth) + 1u;
        }

        """;

    private static readonly string Rows = $$"""
        // Each entity on the page writes its row.
        void _wl_rows(uint t, uint g)
        {
            uint id = g * 256u + t;
            if (id >= _wlIds() || !_spineAlive(id) || (_wlMarks()[id] & WL_SHOWN) == 0u) return;
            uint* page = _wlPage();
            uint above, depth;
            uint place = _wlPlace(id, above, depth);
            if (place < page[3] || place >= page[3] + page[4]) return;
            uint mark = _wlMarks()[id];
            uint* o = page + {{RowsAt}}u + (place - page[3]) * {{RowWords}}u;
            o[0] = id + 1u;
            o[1] = above;
            o[2] = depth;
            o[3] = (_spineTreeRows()[id].count != 0u ? {{RowBranch}}u : 0u) | ((mark & WL_OPEN) != 0u ? {{RowOpen}}u : 0u) | ((mark & WL_HELD) != 0u ? {{RowHeld}}u : 0u);
            uint* key = _spineArch(_spineNodes()[id].arch) + SPINE_A_KEY;
            _wlKey(key, o + 4u);
        }

        """;
}
