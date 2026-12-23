using System.Collections.Generic;
using System.Linq;
using System.Text;
using XSlang;

namespace Xanadu.Slang.Spine;

/// <summary>
/// Link components' part of playback (Docs/xslang/spine.md §9.4h), Friflo's <c>EntityIndex.RemoveLinksWithTarget</c>:
/// a despawn strips every link component aimed at the despawned entity from the live entities that carry it. Runs after
/// the fold (when every deleted entity's record is marked) and before resolve (so the stripped entity moves to the
/// archetype without the link, raising <c>Removed&lt;L&gt;</c> when consumed). A playback that deleted nothing skips
/// the scan entirely. It takes a change record more for each entity stripped that no command named; when there is no
/// room for them all the playback is held, those already stripped keeping their records.
/// </summary>
internal static class SpinePlaybackLinks
{
    private const int Threads = SpinePlan.PlaybackThreads;

    public static string Body(SpineSlots slots)
    {
        List<SpineComponentSlot> links = [.. slots.Components.Where(c => c.Index == ComponentIndexKind.Link && c.IndexField is not null)];
        var sb = new StringBuilder(2048);
        sb.AppendLine($$"""
            /// Strips one link component from a live entity: clears its bit in the entity's folded key, claiming a change record.
            void _spinePbStrip(uint id, uint kind)
            {
                uint c = _spineChangeOf()[id], was;
                if (c < SPINE_CHANGES)
                {
                    uint* r = _spineChange(c);
                    if ((r[SPINE_C_FLAGS] & SPINE_F_DELETE) != 0u) return;
                    uint bit = 1u << (kind & 31u);
                    if ((r[SPINE_C_KEY + (kind >> 5u)] & bit) == 0u) return;
                    InterlockedAnd(r[SPINE_C_KEY + (kind >> 5u)], ~bit, was);
                    return;
                }
                InterlockedCompareExchange(_spineChangeOf()[id], SPINE_NONE, 0xFFFFFFFEu, was);
                if (was != SPINE_NONE) return;
                uint n;
                InterlockedAdd(_spineWorld()->changeCount, 1u, n);
                if (n >= SPINE_CHANGES) { _spineChangeOf()[id] = SPINE_NONE; return; }
                SpineNode node = _spineNodes()[id];
                uint* rec = _spineChange(n);
                rec[SPINE_C_ID] = id; rec[SPINE_C_OLD] = node.arch; rec[SPINE_C_FLAGS] = SPINE_F_ALIVE; rec[SPINE_C_TARGET] = SPINE_NONE;
                rec[SPINE_C_SLOT] = 0u; rec[SPINE_C_ROW] = node.row;
                for (uint w = 0u; w < SPINE_KEY_WORDS; w++) rec[SPINE_C_KEY + w] = _spineArch(node.arch)[SPINE_A_KEY + w];
                InterlockedAnd(rec[SPINE_C_KEY + (kind >> 5u)], ~(1u << (kind & 31u)), was);
                _spineChangeOf()[id] = n;
            }
            void _spine_pb_strip_at(uint t)
            {
                if (_spineWorld()->playbackDeletes == 0u) return;
                uint archs = min(_spineWorld()->archCount, SPINE_ARCHS);
                for (uint a = 0u; a < archs; a++)
                {
            """);
        foreach (SpineComponentSlot link in links)
        {
            string n = link.Name, field = link.IndexField!;
            sb.AppendLine($$"""
                    if (_spineArchHas(a, {{SpineLink.Component(n)}}))
                    {
                        uint count = _spineArch(a)[SPINE_A_COUNT];
                        uint64_t col = _spineColumn(a, {{SpineLink.Component(n)}});
                        for (uint r = t; r < count; r += {{Threads}}u)
                        {
                            uint id = _spineIds(a)[r] & ~SPINE_LEAVING;
                            if (id >= SPINE_ENTITIES) continue;
                            {{n}} c = *({{n}}*)(col + uint64_t(r) * _spineStride_{{n}});
                            if (_spinePbDeletedNow(c.{{field}}.id)) _spinePbStrip(id, {{SpineLink.Component(n)}});
                        }
                    }
                """);
        }
        sb.AppendLine("""
                }
                DeviceMemoryBarrierWithGroupSync();
                uint changes = _spineWorld()->changeCount;
                if (t != 0u || changes <= SPINE_CHANGES) return;
                _spineHold(SPINE_PB_STRIP, SPINE_ERR_CHANGES, changes);
                _spineWorld()->changeCount = SPINE_CHANGES;
            }

            """);
        return sb.ToString();
    }
}
