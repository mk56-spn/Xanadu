using System.Collections.Generic;

namespace Xanadu.Slang.Spine;

/// <summary>The bodies of the playback passes (<see cref="SpinePlaybackCodegen"/>), in run order.</summary>
internal static class SpinePlaybackPasses
{
    private const string Cmd = "[shader(\"compute\")] [numthreads(64, 1, 1)]";
    private const string One = "[shader(\"compute\")] [numthreads(1, 1, 1)]";

    public static IEnumerable<(string Entry, string Body)> Bodies()
    {
        // Nothing recorded: every indirect pass below runs no groups.
        yield return ("_spine_pb_begin", $$"""
            {{One}}
            void _spine_pb_begin(uint3 _tid : SV_DispatchThreadID)
            {
                uint n = _spinePbCommands();
                _spinePbSetArgs({{SpinePlaybackCodegen.ArgsCommands}}u, n, 64u);
                _spinePbSetArgs({{SpinePlaybackCodegen.ArgsChanges}}u, 0u, 64u);
                _spinePbSetArgs({{SpinePlaybackCodegen.ArgsTouched}}u, 0u, 1u);
                _spinePbSetArgs({{SpinePlaybackCodegen.ArgsTails}}u, 0u, 64u);
            }
            """);

        // One change record per entity (Friflo's EntityChange), seeded from its archetype; each add or remove claims its
        // (entity, kind) fold slot and raises it to its order, so the last one recorded wins.
        yield return ("_spine_pb_claim", $$"""
            {{Cmd}}
            void _spine_pb_claim(uint3 _tid : SV_DispatchThreadID)
            {
                if (_tid.x >= _spinePbCommands()) return;
                uint4 cmd = _spineCommands()[_tid.x];
                uint id = cmd.x, op = cmd.y & 255u, kind = (cmd.y >> 8u) & 255u;
                if (id >= SPINE_ENTITIES) return;
                uint was;
                InterlockedCompareExchange(_spineChangeOf()[id], SPINE_NONE, 0xFFFFFFFEu, was);
                if (was == SPINE_NONE)
                {
                    uint c;
                    InterlockedAdd(_spineWorld()->changeCount, 1u, c);
                    if (c >= SPINE_CHANGES) { _spineFail(SPINE_ERR_CHANGES, c + 1u); return; }
                    SpineNode n = _spineNodes()[id];
                    uint* r = _spineChange(c);
                    r[SPINE_C_ID] = id; r[SPINE_C_OLD] = n.arch; r[SPINE_C_FLAGS] = n.arch != SPINE_NONE ? SPINE_F_ALIVE : 0u;
                    r[SPINE_C_TARGET] = SPINE_NONE; r[SPINE_C_SLOT] = 0u; r[SPINE_C_ROW] = n.row;
                    for (uint w = 0u; w < SPINE_KEY_WORDS; w++) r[SPINE_C_KEY + w] = n.arch != SPINE_NONE ? _spineArch(n.arch)[SPINE_A_KEY + w] : 0u;
                    _spineChangeOf()[id] = c;
                }
                if (op == SPINE_OP_ADD || op == SPINE_OP_REMOVE)
                {
                    uint slot = _spineFoldSlot(id, kind, true);
                    if (slot == SPINE_NONE) { _spineFail(SPINE_ERR_COMMANDS, SPINE_FOLD + 1u); return; }
                    uint64_t prior;
                    InterlockedMax(_spineFold()[slot].seq, _spineCmdSeq(cmd) + 1ull, prior);
                }
            }
            """);

        yield return ("_spine_pb_changes", $$"""
            {{One}}
            void _spine_pb_changes(uint3 _tid : SV_DispatchThreadID) { _spinePbSetArgs({{SpinePlaybackCodegen.ArgsChanges}}u, _spinePbChanges(), 64u); }
            """);

        // Creates and deletes mark their record; each (entity, kind)'s winning command sets or clears its key bit.
        // CSlot counts the adds and removes, so a delete can tell commands aimed at the entity it deletes.
        yield return ("_spine_pb_fold", $$"""
            {{Cmd}}
            void _spine_pb_fold(uint3 _tid : SV_DispatchThreadID)
            {
                if (_tid.x >= _spinePbCommands()) return;
                uint4 cmd = _spineCommands()[_tid.x];
                uint id = cmd.x, op = cmd.y & 255u, kind = (cmd.y >> 8u) & 255u, was;
                if (id >= SPINE_ENTITIES) return;
                uint c = _spineChangeOf()[id];
                if (c >= SPINE_CHANGES) return;
                uint* r = _spineChange(c);
                if (op == SPINE_OP_CREATE) { InterlockedOr(r[SPINE_C_FLAGS], SPINE_F_CREATE, was); return; }
                if (op == SPINE_OP_DELETE) { InterlockedOr(r[SPINE_C_FLAGS], SPINE_F_DELETE, was); return; }
                InterlockedAdd(r[SPINE_C_SLOT], 1u, was);
                uint slot = _spineFoldSlot(id, kind, false);
                if (slot == SPINE_NONE || _spineFold()[slot].seq != _spineCmdSeq(cmd) + 1ull) return;
                uint bit = 1u << (kind & 31u);
                if (op == SPINE_OP_ADD) InterlockedOr(r[SPINE_C_KEY + (kind >> 5u)], bit, was);
                else InterlockedAnd(r[SPINE_C_KEY + (kind >> 5u)], ~bit, was);
            }
            """);

        // Where each changed entity goes: nowhere (deleted), where it is (same key), or the archetype with its new key.
        // Misses wait for the one-thread create pass.
        // A dead target's error word names the entity, whether it was deleted in this playback, and the step that recorded
        // it (SpineWorldLayout.DeadIdBits): playback runs with the recording step's frame uniform.
        yield return ("_spine_pb_resolve", $$"""
            void _spinePbDead(uint id, bool deleted)
            {
                uint step = min(_spineFrame.step + 1u, 255u);
                _spineFail(SPINE_ERR_DEADTARGET, (step << SPINE_DEAD_STEP_SHIFT) | (deleted ? SPINE_DEAD_DELETED : 0u) | (id + 1u));
            }
            {{Cmd}}
            void _spine_pb_resolve(uint3 _tid : SV_DispatchThreadID)
            {
                if (_tid.x >= _spinePbChanges()) return;
                uint* r = _spineChange(_tid.x);
                uint id = r[SPINE_C_ID], flags = r[SPINE_C_FLAGS], others = r[SPINE_C_SLOT];
                r[SPINE_C_SLOT] = 0u;
                bool alive = (flags & SPINE_F_ALIVE) != 0u, created = (flags & SPINE_F_CREATE) != 0u;
                if ((flags & SPINE_F_DELETE) != 0u)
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
                _spineMisses()[m] = _tid.x;
            }
            """);

        // New archetypes, one at a time: a key two changes both missed is made once and found by the second.
        yield return ("_spine_pb_create", $$"""
            {{One}}
            void _spine_pb_create(uint3 _tid : SV_DispatchThreadID)
            {
                uint misses = min(_spineWorld()->missCount, SPINE_CHANGES);
                for (uint i = 0u; i < misses; i++)
                {
                    uint* r = _spineChange(_spineMisses()[i]);
                    uint a = _spineFindArch(r + SPINE_C_KEY);
                    if (a == SPINE_NONE) a = _spineMakeArch(r + SPINE_C_KEY);
                    r[SPINE_C_TARGET] = a;
                    if (a == SPINE_NONE) r[SPINE_C_FLAGS] = r[SPINE_C_FLAGS] & ~SPINE_F_MOVES;
                }
            }
            """);

        // Rows reserved: each mover takes the next slot past its target's rows; leavers count out of their source.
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
            {{Cmd}}
            void _spine_pb_count(uint3 _tid : SV_DispatchThreadID)
            {
                if (_tid.x >= _spinePbChanges()) return;
                uint* r = _spineChange(_tid.x);
                uint flags = r[SPINE_C_FLAGS], was;
                if ((flags & SPINE_F_MOVES) == 0u) return;
                if ((flags & SPINE_F_ALIVE) != 0u)
                {
                    InterlockedAdd(_spineArch(r[SPINE_C_OLD])[SPINE_A_OUT], 1u, was);
                    _spine_pb_touch(r[SPINE_C_OLD]);
                }
                uint t = r[SPINE_C_TARGET];
                if ((flags & SPINE_F_DELETE) != 0u || t == SPINE_NONE) return;
                InterlockedAdd(_spineArch(t)[SPINE_A_IN], 1u, r[SPINE_C_SLOT]);
                _spine_pb_touch(t);
            }
            """);

        foreach ((string entry, string body) in SpinePlaybackMoves.Bodies())
            yield return (entry, body);
    }
}
