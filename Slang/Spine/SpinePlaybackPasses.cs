using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace Xanadu.Slang.Spine;

/// <summary>
/// The playback phases (<see cref="SpinePlaybackCodegen"/>), in run order: each a function <c>NAME_at</c> of the item
/// it works on (a command, a change record, a tail row or a touched archetype), or of nothing when one thread runs it;
/// the codegen's one entry strides its threads over each in turn.
/// </summary>
internal static class SpinePlaybackPasses
{
    /// <summary>How many new keys one round of <c>_spine_pb_create</c> tells apart.</summary>
    private const int Buckets = 256;

    public static IEnumerable<(string Entry, string Body)> Bodies(SpineSlots slots)
    {
        // Every command can take a fold entry and a change record.
        yield return ("_spine_pb_start", $$"""
            void _spine_pb_start_at()
            {
                uint commands = _spinePbCommands();
                if (commands > _spineFrame.fold) _spineHold(SPINE_PB_START, SPINE_ERR_FOLD, commands);
                if (commands > SPINE_CHANGES) _spineHold(SPINE_PB_START, SPINE_ERR_CHANGES, commands);
            }
            """);

        // One change record per entity (Friflo's EntityChange), seeded from its archetype; each add or remove claims its
        // (entity, kind) fold slot and raises it to its order, so the last one recorded wins.
        yield return ("_spine_pb_claim", $$"""
            void _spine_pb_claim_at(uint i)
            {
                if (i >= _spinePbCommands()) return;
                uint4 cmd = _spineCommands()[i];
                uint id = cmd.x, op = cmd.y & 255u, kind = (cmd.y >> 8u) & 255u;
                // A thread past what an order key holds, or the last statement one does (SpineEntityCode).
                if (op == 0u) { _spineFail(SPINE_ERR_THREADS, (1u << 24u) + 1u); return; }
                if ((cmd.z & {{(1 << SpineEntityCode.StatementBits) - 1}}u) == {{(1 << SpineEntityCode.StatementBits) - 1}}u) _spineFail(SPINE_ERR_STATEMENTS, {{1 << SpineEntityCode.StatementBits}}u);
                if (id >= SPINE_ENTITIES) return;
                // A tree command changes no archetype: it claims its child's tree slot, no change record.
                if (op >= SPINE_OP_ADOPT) { _spinePbTreeClaim(cmd); return; }
                uint was;
                InterlockedCompareExchange(_spineChangeOf()[id], SPINE_NONE, 0xFFFFFFFEu, was);
                if (was == SPINE_NONE)
                {
                    uint c;
                    InterlockedAdd(_spineWorld()->changeCount, 1u, c);
                    SpineNode n = _spineNodes()[id];
                    uint* r = _spineChange(c);
                    r[SPINE_C_ID] = id; r[SPINE_C_OLD] = n.arch; r[SPINE_C_FLAGS] = n.arch != SPINE_NONE ? SPINE_F_ALIVE : 0u;
                    r[SPINE_C_TARGET] = SPINE_NONE; r[SPINE_C_SLOT] = 0u; r[SPINE_C_ROW] = n.arch != SPINE_NONE ? n.row : SPINE_NONE;
                    for (uint w = 0u; w < SPINE_KEY_WORDS; w++) r[SPINE_C_KEY + w] = n.arch != SPINE_NONE ? _spineArch(n.arch)[SPINE_A_KEY + w] : 0u;
                    _spineChangeOf()[id] = c;
                }
                // A prefab's remove clears only the ones it names, so it claims nothing: the last add has the slot.
                if (op == SPINE_OP_ADD || (op == SPINE_OP_REMOVE && kind != SPINE_PREFAB))
                {
                    uint slot = _spineFoldSlot(id, kind, true);
                    uint64_t prior;
                    InterlockedMax(_spineFold()[slot].seq, _spineCmdSeq(cmd) + 1ull, prior);
                }
            }
            """);

        // A create marks its record, and one that says what its entity is made of (SpineWholeSpawn) gives it that key, before
        // any add or remove after it is folded in; the last add of a prefab gives its number here, before the removes after
        // it look at it. The record's row is where its block is: a new entity has no row yet.
        yield return ("_spine_pb_seed", $$"""
            void _spine_pb_seed_at(uint i)
            {
                uint4 cmd = _spineCommands()[i];
                bool made = (cmd.y & 0xFFFFu) == (SPINE_OP_ADD | (SPINE_PREFAB << 8u));
                if (((cmd.y & 255u) != SPINE_OP_CREATE && !made) || cmd.x >= SPINE_ENTITIES) return;
                uint c = _spineChangeOf()[cmd.x], was;
                if (c >= SPINE_CHANGES) return;
                uint* r = _spineChange(c);
                uint numbered = _spineFoldSlot(cmd.x, SPINE_PREFAB, false);
                if (made)
                {
                    if (numbered != SPINE_NONE && _spineFold()[numbered].seq == _spineCmdSeq(cmd) + 1ull) r[SPINE_C_KEY + SPINE_KEY_PREFAB] = cmd.w;
                    return;
                }
                InterlockedOr(r[SPINE_C_FLAGS], SPINE_F_CREATE, was);
                if (cmd.w == SPINE_NONE || r[SPINE_C_OLD] != SPINE_NONE) return;
                r[SPINE_C_ROW] = cmd.w;
                uint* key = (uint*)(_spineValuesAt() + uint64_t(cmd.w));
                for (uint w = 0u; w < SPINE_KEY_PREFAB; w++) r[SPINE_C_KEY + w] = key[w];
                if (numbered == SPINE_NONE) r[SPINE_C_KEY + SPINE_KEY_PREFAB] = key[SPINE_KEY_PREFAB];
            }
            """);

        // Deletes mark their record; each (entity, kind)'s winning command sets or clears its key bit, and a prefab's remove its number.
        // CSlot counts the adds and removes (a relation's too), so a delete can tell commands aimed at the entity it deletes.
        yield return ("_spine_pb_fold", $$"""
            void _spine_pb_fold_at(uint i)
            {
                if (i >= _spinePbCommands()) return;
                uint4 cmd = _spineCommands()[i];
                uint id = cmd.x, op = cmd.y & 255u, kind = (cmd.y >> 8u) & 255u, was;
                if (id >= SPINE_ENTITIES || op == SPINE_OP_CREATE) return;
                uint c = _spineChangeOf()[id];
                if (c >= SPINE_CHANGES) return;
                uint* r = _spineChange(c);
                if (op == SPINE_OP_DELETE) { InterlockedOr(r[SPINE_C_FLAGS], SPINE_F_DELETE, was); _spineWorld()->playbackDeletes = 1u; return; }
                InterlockedAdd(r[SPINE_C_SLOT], 1u, was);
                // A relation's command (SpineRelations plays it) or a tree's (aimed at the entity, so a delete in the same
                // playback is a dead target) goes no further.
                if (op != SPINE_OP_ADD && op != SPINE_OP_REMOVE) return;
                uint slot = _spineFoldSlot(id, kind, false);
                if (kind == SPINE_PREFAB)
                {
                    // Its number is in the key (_spine_pb_seed): a remove no add came after clears the one it names.
                    if (op == SPINE_OP_REMOVE && (slot == SPINE_NONE || _spineFold()[slot].seq < _spineCmdSeq(cmd) + 1ull) && _spineKeyHas(r + SPINE_C_KEY, cmd.w))
                        r[SPINE_C_KEY + SPINE_KEY_PREFAB] = 0u;
                    return;
                }
                if (slot == SPINE_NONE || _spineFold()[slot].seq != _spineCmdSeq(cmd) + 1ull) return;
                uint bit = 1u << (kind & 31u);
                if (op == SPINE_OP_ADD) InterlockedOr(r[SPINE_C_KEY + (kind >> 5u)], bit, was);
                else InterlockedAnd(r[SPINE_C_KEY + (kind >> 5u)], ~bit, was);
            }
            """);

        // A despawn strips link components aimed at it from live entities (Friflo's EntityIndex.RemoveLinksWithTarget):
        // clear the link kind out of their folded key and make sure they have a change record, so they move to the
        // archetype without it (raising Removed<Link> when consumed).
        yield return ("_spine_pb_strip", SpinePlaybackLinks.Body(slots));

        // Where each changed entity goes: nowhere (deleted), where it is (same key), or the archetype with its new key.
        // Misses wait for the one-thread create pass.
        // A dead target's error word names the entity, whether it was deleted in this playback, and the step that recorded
        // it (SpineWorldLayout.DeadIdBits): playback runs with the recording step's frame uniform.
        // An indexed or link component whose presence bit changed between the entity's old key and its folded key marks
        // its index dirty for the next frame's build.
        var marks = new StringBuilder();
        foreach (SpineIndexSlot slot in slots.Indexes)
        {
            if (slot.ComponentKind < 0)
                continue;
            int word = slot.ComponentKind >> 5;
            uint bit = 1u << (slot.ComponentKind & 31);
            marks.AppendLine($$"""
                {
                    bool _was = alive && (_spineArch(r[SPINE_C_OLD])[SPINE_A_KEY + {{word}}u] & 0x{{bit:X8}}u) != 0u;
                    bool _now = (flags & SPINE_F_DELETE) == 0u && (r[SPINE_C_KEY + {{word}}u] & 0x{{bit:X8}}u) != 0u;
                    if (_was != _now) _spineIndexMark_{{slot.Name}}();
                }
                """);
        }
        yield return ("_spine_pb_resolve", $$"""
            void _spinePbDead(uint id, bool deleted)
            {
                uint step = min(_spineStep + 1u, 255u);
                _spineFail(SPINE_ERR_DEADTARGET, (step << SPINE_DEAD_STEP_SHIFT) | (deleted ? SPINE_DEAD_DELETED : 0u) | (id + 1u));
            }
            void _spine_pb_resolve_at(uint i)
            {
                if (i >= _spinePbChanges()) return;
                uint* r = _spineChange(i);
                uint id = r[SPINE_C_ID], flags = r[SPINE_C_FLAGS], others = r[SPINE_C_SLOT];
                r[SPINE_C_SLOT] = 0u;
                bool alive = (flags & SPINE_F_ALIVE) != 0u, created = (flags & SPINE_F_CREATE) != 0u;
                {{marks}}                if ((flags & SPINE_F_DELETE) != 0u)
                {
                    if (others != 0u) _spinePbDead(id, true);
                    if (!alive && !created && id >= SPINE_CPU_ENTITIES) _spinePbDead(id, false);
                    r[SPINE_C_FLAGS] = flags | (alive ? SPINE_F_MOVES : 0u);
                    return;
                }
                if (!alive && !created && id >= SPINE_CPU_ENTITIES) { _spinePbDead(id, false); r[SPINE_C_FLAGS] = 0u; return; }
                uint old = r[SPINE_C_OLD];
                if (alive && _spineKeyIs(_spineArch(old) + SPINE_A_KEY, r + SPINE_C_KEY)) { r[SPINE_C_TARGET] = old; return; }
                r[SPINE_C_FLAGS] = flags | SPINE_F_MOVES;
                uint a = _spineFindArch(r + SPINE_C_KEY);
                r[SPINE_C_TARGET] = a;
                if (a != SPINE_NONE) return;
                uint m;
                InterlockedAdd(_spineWorld()->missCount, 1u, m);
                _spineMisses()[m] = i;
            }
            """);

        // New archetypes, by rounds, since a thousand entities may miss the same key: the misses still without a target
        // each stand for their key's bucket, one thread makes the archetype of each bucket's one (its lowest id's), and every miss looks its
        // key up again. Only keys that share a bucket need another round. Run again after a hold, it goes on from the
        // misses that found none.
        yield return ("_spine_pb_create", $$"""
            groupshared uint _spinePbStands[{{Buckets}}];
            groupshared uint _spinePbLeft;
            void _spine_pb_create_at(uint t)
            {
                uint misses = _spineWorld()->missCount, was;
                if (misses == 0u) return;
                for (uint round = 0u; round < misses; round++)
                {
                    for (uint b = t; b < {{Buckets}}u; b += {{SpinePlan.PlaybackThreads}}u) _spinePbStands[b] = SPINE_NONE;
                    if (t == 0u) _spinePbLeft = 0u;
                    AllMemoryBarrierWithGroupSync();
                    for (uint i = t; i < misses; i += {{SpinePlan.PlaybackThreads}}u)
                    {
                        uint* r = _spineChange(_spineMisses()[i]);
                        if (r[SPINE_C_TARGET] == SPINE_NONE) InterlockedMin(_spinePbStands[_spineKeyHash(r + SPINE_C_KEY) % {{Buckets}}u], r[SPINE_C_ID], was);
                    }
                    AllMemoryBarrierWithGroupSync();
                    for (uint b = 0u; t == 0u && b < {{Buckets}}u; b++)
                    {
                        if (_spinePbStands[b] == SPINE_NONE) continue;
                        uint* key = _spineChange(_spineChangeOf()[_spinePbStands[b]]) + SPINE_C_KEY;
                        if (_spineFindArch(key) != SPINE_NONE || _spineMakeArch(key) != SPINE_NONE) continue;
                        _spineHold(SPINE_PB_CREATE, SPINE_ERR_ARCHETYPES, SPINE_ARCHS + 1u);
                        break;
                    }
                    AllMemoryBarrierWithGroupSync();
                    if (_spineHeld()) return;
                    for (uint i = t; i < misses; i += {{SpinePlan.PlaybackThreads}}u)
                    {
                        uint* r = _spineChange(_spineMisses()[i]);
                        if (r[SPINE_C_TARGET] != SPINE_NONE) continue;
                        uint a = _spineFindArch(r + SPINE_C_KEY);
                        if (a == SPINE_NONE) InterlockedOr(_spinePbLeft, 1u, was);
                        else r[SPINE_C_TARGET] = a;
                    }
                    AllMemoryBarrierWithGroupSync();
                    bool done = _spinePbLeft == 0u;
                    // Every thread has read it before the next round clears it: one that left early would be waited for.
                    GroupMemoryBarrierWithGroupSync();
                    if (done) return;
                }
            }
            """);

        // Rows reserved: how many arrive in each target and leave each source; which arrives where is _spine_pb_order's.
        // An archetype touched either way joins the touched list once.
        yield return ("_spine_pb_count", $$"""
            void _spine_pb_touch(uint a)
            {
                uint was;
                InterlockedOr(_spineArch(a)[SPINE_A_FLAGS], 1u, was);
                if ((was & 1u) != 0u) return;
                uint t;
                InterlockedAdd(_spineWorld()->touchedTargets, 1u, t);
                if (t < SPINE_ARCHS) _spineTouchedTargets()[t] = a;
            }
            void _spine_pb_count_at(uint i)
            {
                if (i >= _spinePbChanges()) return;
                uint* r = _spineChange(i);
                uint flags = r[SPINE_C_FLAGS], was;
                // Made and deleted before it ever was: its id goes back as one nobody took.
                if ((flags & (SPINE_F_DELETE | SPINE_F_CREATE | SPINE_F_ALIVE)) == (SPINE_F_DELETE | SPINE_F_CREATE)) InterlockedAdd(_spineWorld()->spawned, 0xFFFFFFFFu, was);
                if ((flags & SPINE_F_MOVES) == 0u) return;
                if ((flags & SPINE_F_ALIVE) != 0u)
                {
                    InterlockedAdd(_spineArch(r[SPINE_C_OLD])[SPINE_A_OUT], 1u, was);
                    _spine_pb_touch(r[SPINE_C_OLD]);
                }
                uint t = r[SPINE_C_TARGET];
                if ((flags & SPINE_F_DELETE) != 0u || t == SPINE_NONE) return;
                InterlockedAdd(_spineArch(t)[SPINE_A_IN], 1u, was);
                _spine_pb_touch(t);
            }
            """);

        foreach ((string entry, string body) in SpinePlaybackOrder.Bodies().Concat(SpinePlaybackMoves.Bodies(slots)))
            yield return (entry, body);
    }
}
