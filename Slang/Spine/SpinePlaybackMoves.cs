using System.Collections.Generic;

namespace Xanadu.Slang.Spine;

/// <summary>
/// The second half of playback (<see cref="SpinePlaybackCodegen"/>): growing, moving, closing holes, settling counts
/// and writing values. A move appends at the target's end and leaves a hole; holes are filled from the tail in
/// parallel (the same rows as Friflo's swap-remove, maybe in another order, which nothing may depend on).
/// </summary>
internal static class SpinePlaybackMoves
{
    private const string Cmd = "[shader(\"compute\")] [numthreads(64, 1, 1)]";
    private const string One = "[shader(\"compute\")] [numthreads(1, 1, 1)]";

    public static IEnumerable<(string Entry, string Body)> Bodies()
    {
        // Where each touched archetype's holes go in the hole list, and how many tail rows there are to look at.
        yield return ("_spine_pb_plan", $$"""
            {{One}}
            void _spine_pb_plan(uint3 _tid : SV_DispatchThreadID)
            {
                uint touched = _spinePbTouched(), holes = 0u;
                for (uint i = 0u; i < touched; i++)
                {
                    uint* a = _spineArch(_spineTouchedTargets()[i]);
                    a[SPINE_A_HOLEBASE] = holes;
                    holes += a[SPINE_A_OUT];
                }
                _spineWorld()->holeTotal = holes;
                _spinePbSetArgs({{SpinePlaybackCodegen.ArgsTouched}}u, touched, 1u);
                _spinePbSetArgs({{SpinePlaybackCodegen.ArgsTails}}u, holes, 64u);
            }
            """);

        // Rule 4: an archetype that would pass its capacity doubles (from 512) into a new block before anything moves.
        yield return ("_spine_pb_grow", $$"""
            {{One}}
            void _spine_pb_grow(uint3 _wg : SV_GroupID)
            {
                uint* a = _spineArch(_spineTouchedTargets()[_wg.x]);
                a[SPINE_A_OLDBLOCK] = SPINE_NONE;
                a[SPINE_A_OLDCAP] = 0u;
                uint need = a[SPINE_A_COUNT] + a[SPINE_A_IN];
                if (need <= a[SPINE_A_CAP]) return;
                uint cap = max(SPINE_MIN_CAPACITY, 1u << (firstbithigh(need - 1u) + 1u));
                uint block = _spineAllocBlock(cap * a[SPINE_A_ROWBYTES]);
                if (block == SPINE_NONE) return;
                a[SPINE_A_OLDBLOCK] = a[SPINE_A_BLOCK];
                a[SPINE_A_OLDCAP] = a[SPINE_A_CAP];
                a[SPINE_A_BLOCK] = block;
                a[SPINE_A_CAP] = cap;
            }
            """);

        // Once the pool has failed to grow an archetype, nothing moves any more (move, holes, fill, compact, settle): an
        // archetype whose arrivals got no room would count rows past its block, and every query would read past it.
        // The world stands still, in bounds, until the runner reads the error word back and throws.

        // A grown archetype's rows copied into its new block, a workgroup each; the old block goes back to its class.
        yield return ("_spine_pb_copy", $$"""
            {{Cmd}}
            void _spine_pb_copy(uint3 _gid : SV_GroupThreadID, uint3 _wg : SV_GroupID)
            {
                uint* a = _spineArch(_spineTouchedTargets()[_wg.x]);
                uint old = a[SPINE_A_OLDBLOCK], oldCap = a[SPINE_A_OLDCAP], count = a[SPINE_A_COUNT];
                if (old == SPINE_NONE || oldCap == 0u) return;
                uint64_t pool = _spinePoolAt();
                uint* fromIds = (uint*)(pool + uint64_t(old));
                uint* toIds = (uint*)(pool + uint64_t(a[SPINE_A_BLOCK]));
                for (uint i = _gid.x; i < count; i += 64u) toIds[i] = fromIds[i];
                for (uint c = 0u; c < SPINE_COMPONENTS; c++)
                {
                    uint per = a[SPINE_A_COL + c];
                    if (per == SPINE_NONE) continue;
                    uint* from = (uint*)(pool + uint64_t(old) + uint64_t(oldCap) * per);
                    uint* to = (uint*)(pool + uint64_t(a[SPINE_A_BLOCK]) + uint64_t(a[SPINE_A_CAP]) * per);
                    uint words = count * _spineStrides[c] / 4u;
                    for (uint w = _gid.x; w < words; w += 64u) to[w] = from[w];
                }
                if (_gid.x == 0u) _spineFreeBlock(old, oldCap * a[SPINE_A_ROWBYTES]);
            }
            """);

        // Rule 5 and rule 7: a mover's components copied into its reserved row (default for the ones it gains), its row
        // in the source marked leaving; a delete clears the node, bumps the revision and frees the id.
        yield return ("_spine_pb_move", $$"""
            {{Cmd}}
            void _spine_pb_move(uint3 _tid : SV_DispatchThreadID)
            {
                if (_tid.x >= _spinePbChanges() || _spinePoolFailed()) return;
                uint* r = _spineChange(_tid.x);
                uint flags = r[SPINE_C_FLAGS], id = r[SPINE_C_ID], old = r[SPINE_C_OLD], row = r[SPINE_C_ROW], was;
                bool alive = (flags & SPINE_F_ALIVE) != 0u;
                if ((flags & SPINE_F_DELETE) != 0u)
                {
                    if (alive)
                    {
                        _spineIds(old)[row] |= SPINE_LEAVING;
                        SpineNode n = { SPINE_NONE, 0u, _spineNodes()[id].rev + 1u };
                        _spineNodes()[id] = n;
                        InterlockedAdd(_spineWorld()->live, 0xFFFFFFFFu, was);
                    }
                    if (id >= SPINE_CPU_ENTITIES && (alive || (flags & SPINE_F_CREATE) != 0u))
                    {
                        uint top;
                        InterlockedAdd(_spineWorld()->freeTop, 1u, top);
                        _spineFreeIds()[top] = id;
                    }
                    return;
                }
                uint t = r[SPINE_C_TARGET];
                if ((flags & SPINE_F_MOVES) == 0u || t == SPINE_NONE) return;
                uint to = _spineArch(t)[SPINE_A_COUNT] + r[SPINE_C_SLOT];
                // A pool that could not grow it has raised its error word; the entity stays where it was.
                if (_spineArch(t)[SPINE_A_BLOCK] == SPINE_NONE || to >= _spineArch(t)[SPINE_A_CAP]) return;
                for (uint c = 0u; c < SPINE_COMPONENTS; c++)
                {
                    uint64_t col = _spineColumn(t, c);
                    if (col == 0ull) continue;
                    uint s = _spineStrides[c];
                    uint64_t from = alive ? _spineColumn(old, c) : 0ull;
                    if (from != 0ull) _spineCopyWords(from + uint64_t(row) * s, col + uint64_t(to) * s, s);
                    else _spineZeroWords(col + uint64_t(to) * s, s);
                }
                _spineIds(t)[to] = id;
                if (alive) _spineIds(old)[row] |= SPINE_LEAVING;
                else InterlockedAdd(_spineWorld()->live, 1u, was);
                SpineNode n = { t, to, _spineNodes()[id].rev };
                _spineNodes()[id] = n;
            }
            """);

        // Leavers below their archetype's cut (count - leaving) are the holes; each claims a place in the hole list.
        yield return ("_spine_pb_holes", $$"""
            {{Cmd}}
            void _spine_pb_holes(uint3 _tid : SV_DispatchThreadID)
            {
                if (_tid.x >= _spinePbChanges() || _spinePoolFailed()) return;
                uint* r = _spineChange(_tid.x);
                uint flags = r[SPINE_C_FLAGS];
                if ((flags & SPINE_F_ALIVE) == 0u || (flags & SPINE_F_MOVES) == 0u) return;
                uint* a = _spineArch(r[SPINE_C_OLD]);
                if (r[SPINE_C_ROW] >= a[SPINE_A_COUNT] - a[SPINE_A_OUT]) return;
                uint j;
                InterlockedAdd(a[SPINE_A_HOLECLAIM], 1u, j);
                _spineHoles()[a[SPINE_A_HOLEBASE] + j] = r[SPINE_C_ROW];
            }
            """);

        // A thread a tail row (the last `leaving` rows of each touched archetype): a survivor there fills a hole.
        yield return ("_spine_pb_fill", $$"""
            {{Cmd}}
            void _spine_pb_fill(uint3 _tid : SV_DispatchThreadID)
            {
                uint t = _tid.x;
                if (t >= _spineWorld()->holeTotal || _spinePoolFailed()) return;
                uint lo = 0u, hi = _spinePbTouched();
                while (hi - lo > 1u)
                {
                    uint mid = (lo + hi) / 2u;
                    if (_spineArch(_spineTouchedTargets()[mid])[SPINE_A_HOLEBASE] <= t) lo = mid; else hi = mid;
                }
                uint arch = _spineTouchedTargets()[lo];
                uint* a = _spineArch(arch);
                uint base = a[SPINE_A_HOLEBASE], cut = a[SPINE_A_COUNT] - a[SPINE_A_OUT];
                uint row = cut + (t - base);
                if ((_spineIds(arch)[row] & SPINE_LEAVING) != 0u) return;
                uint j;
                InterlockedAdd(a[SPINE_A_FILL], 1u, j);
                _spineMoveRow(arch, row, _spineHoles()[base + j]);
            }
            """);

        // Rows that arrived sit past the old count; where rows also left, the last of them move down into the gap.
        yield return ("_spine_pb_compact", $$"""
            {{Cmd}}
            void _spine_pb_compact(uint3 _tid : SV_DispatchThreadID)
            {
                if (_tid.x >= _spinePbChanges() || _spinePoolFailed()) return;
                uint* r = _spineChange(_tid.x);
                uint flags = r[SPINE_C_FLAGS], t = r[SPINE_C_TARGET];
                if ((flags & SPINE_F_MOVES) == 0u || (flags & SPINE_F_DELETE) != 0u || t == SPINE_NONE) return;
                uint* a = _spineArch(t);
                uint count = a[SPINE_A_COUNT], leaving = a[SPINE_A_OUT], arriving = a[SPINE_A_IN];
                if (leaving == 0u) return;
                uint m = min(leaving, arriving), at = count + r[SPINE_C_SLOT], first = count + arriving - m;
                if (at < first) return;
                _spineMoveRow(t, at, count - leaving + (at - first));
            }
            """);

        yield return ("_spine_pb_settle", $$"""
            {{One}}
            void _spine_pb_settle(uint3 _wg : SV_GroupID)
            {
                if (_spinePoolFailed()) return;
                uint* a = _spineArch(_spineTouchedTargets()[_wg.x]);
                a[SPINE_A_COUNT] = a[SPINE_A_COUNT] - a[SPINE_A_OUT] + a[SPINE_A_IN];
                a[SPINE_A_IN] = 0u; a[SPINE_A_OUT] = 0u; a[SPINE_A_HOLECLAIM] = 0u; a[SPINE_A_FILL] = 0u; a[SPINE_A_FLAGS] = 0u;
            }
            """);

        // ExecuteCommands: the winning add of each (entity, component) writes its value into the entity's row now. The
        // fold slot each command used is kept for the clear.
        yield return ("_spine_pb_values", $$"""
            {{Cmd}}
            void _spine_pb_values(uint3 _tid : SV_DispatchThreadID)
            {
                if (_tid.x >= _spinePbCommands()) return;
                uint4 cmd = _spineCommands()[_tid.x];
                uint id = cmd.x, op = cmd.y & 255u, kind = (cmd.y >> 8u) & 255u;
                if (id >= SPINE_ENTITIES || (op != SPINE_OP_ADD && op != SPINE_OP_REMOVE)) return;
                uint slot = _spineFoldSlot(id, kind, false);
                bool wins = slot != SPINE_NONE && _spineFold()[slot].seq == _spineCmdSeq(cmd) + 1ull;
                _spineCommands()[_tid.x].z = slot;
                if (!wins || op != SPINE_OP_ADD || cmd.w == SPINE_NONE || kind >= SPINE_COMPONENTS || !_spineHasKind(id, kind)) return;
                uint s = _spineStrides[kind];
                _spineCopyWords(_spineValuesAt() + uint64_t(cmd.w), _spineRowAt(id, kind, s), s);
            }
            """);

        yield return ("_spine_pb_clear", $$"""
            {{Cmd}}
            void _spine_pb_clear(uint3 _tid : SV_DispatchThreadID)
            {
                if (_tid.x >= _spinePbCommands()) return;
                uint4 cmd = _spineCommands()[_tid.x];
                if (cmd.x < SPINE_ENTITIES) _spineChangeOf()[cmd.x] = SPINE_NONE;
                uint op = cmd.y & 255u;
                if ((op == SPINE_OP_ADD || op == SPINE_OP_REMOVE) && cmd.z < SPINE_FOLD) _spineFold()[cmd.z] = (SpineFoldEntry)0;
            }
            """);

        yield return ("_spine_pb_end", $$"""
            {{One}}
            void _spine_pb_end(uint3 _tid : SV_DispatchThreadID)
            {
                SpineWorldMeta* w = _spineWorld();
                w->cmdPeak = max(w->cmdPeak, w->cmdCount); w->valuePeak = max(w->valuePeak, w->valueCursor);
                w->cmdCount = 0u; w->valueCursor = 0u; w->changeCount = 0u; w->missCount = 0u;
                w->touchedTargets = 0u; w->holeTotal = 0u;
            }
            """);
    }
}
