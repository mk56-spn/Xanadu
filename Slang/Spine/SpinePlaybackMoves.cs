using System.Collections.Generic;

namespace Xanadu.Slang.Spine;

/// <summary>
/// The second half of playback (<see cref="SpinePlaybackCodegen"/>): growing, moving, closing holes, settling counts
/// and writing values. A move appends at the target's end and leaves a hole; holes are filled from the tail in
/// parallel (the same rows as Friflo's swap-remove, maybe in another order, which nothing may depend on).
/// </summary>
internal static class SpinePlaybackMoves
{
    public static IEnumerable<(string Entry, string Body)> Bodies(SpineSlots slots)
    {
        string deleteEmit = SpineChangePlayback.DeleteEmit(slots);
        string moveEmit = SpineChangePlayback.MoveEmit(slots);
        // Where each touched archetype's holes go in the hole list, and how many tail rows there are to look at.
        yield return ("_spine_pb_plan", $$"""
            void _spine_pb_plan_at()
            {
                uint touched = _spinePbTouched(), holes = 0u;
                for (uint i = 0u; i < touched; i++)
                {
                    uint* a = _spineArch(_spineTouchedTargets()[i]);
                    a[SPINE_A_HOLEBASE] = holes;
                    holes += a[SPINE_A_OUT];
                }
                _spineWorld()->holeTotal = holes;
            }
            """);

        // Preflight for the pool: every block this playback will ask for (archetype growth and the tree's parents),
        // simulated against the free lists and the pool's end before anything is allocated or moved. A shortage raises
        // the pool word and leaves the playback pending: nothing moves, its scratch is kept, and the CPU grows the
        // buffer and replays the late phases (SpinePlaybackCodegen).
        yield return ("_spine_pb_reserve", $$"""
            void _spine_pb_reserve_at()
            {
                if (_spinePoolFailed()) return;
                uint demand[32];
                for (uint c = 0u; c < 32u; c++) demand[c] = 0u;
                uint touched = _spinePbTouched();
                for (uint g = 0u; g < touched; g++)
                {
                    uint* a = _spineArch(_spineTouchedTargets()[g]);
                    uint need = a[SPINE_A_COUNT] + a[SPINE_A_IN];
                    if (need <= a[SPINE_A_CAP]) continue;
                    uint cap = max(SPINE_MIN_CAPACITY, 1u << (firstbithigh(need - 1u) + 1u));
                    demand[_spineBlockClass(cap * a[SPINE_A_ROWBYTES])]++;
                }
                uint n = _spinePbTreeEntryCount();
                uint4* en = _spineTreeEntries();
                for (uint k = 0u; k < n; k++)
                {
                    uint p = en[k].x;
                    if ((k > 0u && en[k - 1u].x == p) || !_spinePbWillAlive(p)) continue;
                    uint leaves = 0u, inserts = 0u, adds = 0u;
                    for (uint e = k; e < n && en[e].x == p; e++)
                    {
                        uint grp = en[e].y >> 24u;
                        if (grp == 0u) leaves++; else if (grp == 1u) inserts++; else adds++;
                    }
                    SpineTreeRow r = _spineTreeRows()[p];
                    uint kept = r.count - min(leaves, r.count), total = kept + inserts + adds;
                    if (leaves == 0u && inserts == 0u && r.block != SPINE_NONE && _spineTreeRoom(r.count) == _spineTreeRoom(total)) continue;
                    if (total > 0u) demand[_spineBlockClass(_spineTreeRoom(total) * 4u)]++;
                }
                uint64_t end = uint64_t(_spineWorld()->poolCursor);
                for (uint c = 0u; c < 32u; c++)
                {
                    uint d = demand[c];
                    if (d == 0u) continue;
                    uint free = _spineFreeBlocks(c)[0];
                    uint supply = free <= SPINE_FREE_PER_CLASS ? free : 0u;
                    if (d > supply) end += uint64_t(d - supply) * uint64_t(1u << c);
                }
                if (end > uint64_t(_spinePoolBytes())) _spineFail(SPINE_ERR_POOL, uint(min(end, 0xFFFFFFFFull)));
            }
            """);

        // Rule 4: an archetype that would pass its capacity doubles (from 512) into a new block before anything moves.
        yield return ("_spine_pb_grow", $$"""
            void _spine_pb_grow_at(uint g)
            {
                if (_spinePoolFailed()) return;
                uint* a = _spineArch(_spineTouchedTargets()[g]);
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
        // The world stands still, in bounds, until the CPU grows the buffer and replays these late phases.

        // A grown archetype's rows copied into its new block, every thread on each in turn; the old block goes back to its class.
        yield return ("_spine_pb_copy", $$"""
            void _spine_pb_copy_at(uint lane, uint lanes, uint g)
            {
                if (_spinePoolFailed()) return;
                uint* a = _spineArch(_spineTouchedTargets()[g]);
                uint old = a[SPINE_A_OLDBLOCK], oldCap = a[SPINE_A_OLDCAP], count = a[SPINE_A_COUNT];
                if (old == SPINE_NONE || oldCap == 0u) return;
                uint64_t pool = _spinePoolAt();
                uint* fromIds = (uint*)(pool + uint64_t(old));
                uint* toIds = (uint*)(pool + uint64_t(a[SPINE_A_BLOCK]));
                for (uint r = lane; r < count; r += lanes) toIds[r] = fromIds[r];
                for (uint c = 0u; c < SPINE_COMPONENTS; c++)
                {
                    uint per = a[SPINE_A_COL + c];
                    if (per == SPINE_NONE) continue;
                    uint* from = (uint*)(pool + uint64_t(old) + uint64_t(oldCap) * per);
                    uint* to = (uint*)(pool + uint64_t(a[SPINE_A_BLOCK]) + uint64_t(a[SPINE_A_CAP]) * per);
                    uint words = count * _spineStrides[c] / 4u;
                    for (uint w = lane; w < words; w += lanes) to[w] = from[w];
                }
                if (lane == 0u) _spineFreeBlock(old, oldCap * a[SPINE_A_ROWBYTES]);
            }
            """);

        // Rule 5 and rule 7: a mover's components copied into its reserved row (default for the ones it gains), its row
        // in the source marked leaving; a delete clears the node, bumps the revision and frees the id.
        yield return ("_spine_pb_move", $$"""
            void _spine_pb_move_at(uint i)
            {
                if (i >= _spinePbChanges() || _spinePoolFailed()) return;
                uint* r = _spineChange(i);
                uint flags = r[SPINE_C_FLAGS], id = r[SPINE_C_ID], old = r[SPINE_C_OLD], row = r[SPINE_C_ROW], was;
                bool alive = (flags & SPINE_F_ALIVE) != 0u;
                if ((flags & SPINE_F_DELETE) != 0u)
                {
                    if (alive)
                    {
            {{deleteEmit}}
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
            {{moveEmit}}
            }
            """);

        // Leavers below their archetype's cut (count - leaving) are the holes; each claims a place in the hole list.
        yield return ("_spine_pb_holes", $$"""
            void _spine_pb_holes_at(uint i)
            {
                if (i >= _spinePbChanges() || _spinePoolFailed()) return;
                uint* r = _spineChange(i);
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
            void _spine_pb_fill_at(uint i)
            {
                uint t = i;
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
            void _spine_pb_compact_at(uint i)
            {
                if (i >= _spinePbChanges() || _spinePoolFailed()) return;
                uint* r = _spineChange(i);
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
            void _spine_pb_settle_at(uint g)
            {
                if (_spinePoolFailed()) return;
                uint* a = _spineArch(_spineTouchedTargets()[g]);
                a[SPINE_A_COUNT] = a[SPINE_A_COUNT] - a[SPINE_A_OUT] + a[SPINE_A_IN];
                a[SPINE_A_IN] = 0u; a[SPINE_A_OUT] = 0u; a[SPINE_A_HOLECLAIM] = 0u; a[SPINE_A_FILL] = 0u; a[SPINE_A_FLAGS] = 0u;
            }
            """);

        // ExecuteCommands: the winning add of each (entity, component) writes its value into the entity's row now. The
        // fold slot each command used is kept for the clear.
        yield return ("_spine_pb_values", $$"""
            void _spine_pb_values_at(uint i)
            {
                if (i >= _spinePbCommands() || _spinePoolFailed()) return;
                uint4 cmd = _spineCommands()[i];
                uint id = cmd.x, op = cmd.y & 255u, kind = (cmd.y >> 8u) & 255u;
                if (id >= SPINE_ENTITIES || (op != SPINE_OP_ADD && op != SPINE_OP_REMOVE)) return;
                uint slot = _spineFoldSlot(id, kind, false);
                bool wins = slot != SPINE_NONE && _spineFold()[slot].seq == _spineCmdSeq(cmd) + 1ull;
                _spineCommands()[i].z = slot;
                if (!wins || op != SPINE_OP_ADD || cmd.w == SPINE_NONE || kind >= SPINE_COMPONENTS || !_spineHasKind(id, kind)) return;
                uint s = _spineStrides[kind];
                _spineCopyWords(_spineValuesAt() + uint64_t(cmd.w), _spineRowAt(id, kind, s), s);
            }
            """);

        // Relations (SpineRelations): every thread at once on each type's commands and on despawned owners and targets.
        yield return ("_spine_pb_relations", "void _spine_pb_relations_at(uint t) { if (!_spinePoolFailed()) _spineRelationsPlayback(t); }");

        yield return ("_spine_pb_clear", $$"""
            void _spine_pb_clear_at(uint t)
            {
                if (_spinePoolFailed()) return;
                uint n = max(_spinePbCommands(), _spinePbChanges());
                for (uint i = t; i < n; i += {{SpinePlan.PlaybackThreads}}u)
                {
                    if (i < _spinePbCommands())
                    {
                        uint4 cmd = _spineCommands()[i];
                        uint op = cmd.y & 255u;
                        if ((op == SPINE_OP_ADD || op == SPINE_OP_REMOVE || op >= SPINE_OP_ADOPT) && cmd.z < SPINE_FOLD)
                            _spineFold()[cmd.z] = (SpineFoldEntry)0;
                    }
                    if (i < _spinePbChanges())
                    {
                        uint id = _spineChange(i)[SPINE_C_ID];
                        if (id < SPINE_ENTITIES) _spineChangeOf()[id] = SPINE_NONE;
                    }
                }
            }
            """);

        yield return ("_spine_pb_end", $$"""
            void _spine_pb_end_at()
            {
                SpineWorldMeta* w = _spineWorld();
                // A pool shortage stopped the playback before anything moved: keep its command stream, value arena,
                // change records, fold, touched archetypes and tree entries exactly as the early phases left them, and
                // mark it pending with the step it runs under. The CPU grows the world and replays the late phases;
                // the world stands still until it does.
                if (_spinePoolFailed())
                {
                    w->playbackPending = 1u;
                    w->playbackStep = _spineStep;
                    w->playbackRound = _spineRound;
                    return;
                }
                w->cmdPeak = max(w->cmdPeak, w->cmdCount); w->valuePeak = max(w->valuePeak, w->valueCursor);
                w->cmdCount = 0u; w->valueCursor = 0u; w->changeCount = 0u; w->missCount = 0u;
                w->touchedTargets = 0u; w->holeTotal = 0u; w->playbackDeletes = 0u;
                w->playbackPending = 0u; w->playbackStep = 0u; w->playbackRound = 0u;
            }
            """);
    }
}
