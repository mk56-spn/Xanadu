using System.Text;
using static Xanadu.Slang.Spine.SpineEdits;

namespace Xanadu.Slang.Spine;

/// <summary>
/// The edit step's entry (<see cref="SpineEdits"/>): round r takes the inbox's row r, a new edit, an undo or a redo, all
/// the workgroup's threads together; then the outbox reports the journal.
/// </summary>
internal static class SpineEditStep
{
    /// <summary>The step: a row a round, new edits, undo and redo, then the outbox.</summary>
    public static void Emit(StringBuilder sb) => sb.AppendLine($$"""
        void _spineEdDo(uint t)
        {
            uint* j = _spineEdJ();
            if (t == 0u) _spineEdCheck(j);
            DeviceMemoryBarrierWithGroupSync();
            uint mode = j[ED_H_MODE];
            if (mode == ED_M_NONE) return;
            if (mode == ED_M_COALESCE) { if (t == 0u) _spineEdJoin(j); return; }
            if (mode == ED_M_SUBTREE)
            {
                _spineEdSize(t);
                DeviceMemoryBarrierWithGroupSync();
                if (t == 0u) _spineEdSized(j);
                DeviceMemoryBarrierWithGroupSync();
                if (j[ED_H_MODE] == ED_M_NONE) { _spineEdUnmark(t); return; }
            }
            if (t == 0u) j[ED_H_PAY] = _spineEdRoom(j, j[ED_H_WORDS]) ? j[ED_H_HEAD] : SPINE_NONE;
            DeviceMemoryBarrierWithGroupSync();
            uint pay = j[ED_H_PAY];
            if (mode == ED_M_SUBTREE) _spineEdKeepSubtree(t, pay);
            else if (t == 0u && pay != SPINE_NONE) _spineEdKeepOne(_spineEdRow(), pay);
            DeviceMemoryBarrierWithGroupSync();
            if (mode == ED_M_SUBTREE) _spineEdDoSubtree(t, pay);
            else if (t == 0u) _spineEdDoOne(j, _spineEdRow(), false);
            DeviceMemoryBarrierWithGroupSync();
            if (t == 0u && j[ED_H_MODE] != ED_M_NONE)
            {
                if (pay != SPINE_NONE) _spineEdPush(j);
                else j[ED_H_STATUS] = ED_S_NOTUNDOABLE;
            }
            if (mode == ED_M_SUBTREE) _spineEdUnmark(t);
        }
        /// Whether the entry is one the undo or redo in hand asks for: any, or only those of its group.
        bool _spineEdOfGroup(uint* j, uint entry)
        {
            uint group = j[ED_ROW_AT + ED_R_GROUP];
            return group == 0u || _spineEdEntry(entry)[ED_R_GROUP] == group;
        }
        void _spineEdUndo(uint t)
        {
            uint* j = _spineEdJ();
            if (t == 0u)
            {
                j[ED_H_MODE] = ED_M_ONE;
                j[ED_H_STATUS] = ED_S_OK;
                if (j[ED_H_CURSOR] == 0u) _spineEdRefuse(j, ED_S_NOUNDO);
                else if (!_spineEdOfGroup(j, j[ED_H_BASE] + j[ED_H_CURSOR] - 1u)) _spineEdRefuse(j, ED_S_UNCHANGED);
                else
                {
                    uint* e = _spineEdEntry(j[ED_H_BASE] + j[ED_H_CURSOR] - 1u);
                    for (uint k = 0u; k < ED_ROW_WORDS; k++) j[ED_ROW_AT + k] = e[k];
                    j[ED_H_PAY] = e[ED_E_PAY];
                    j[ED_H_WORDS] = e[ED_E_WORDS];
                    uint op = e[ED_R_OP];
                    if (op == ED_OP_DELETE || op == ED_OP_DUPLICATE) j[ED_H_MODE] = ED_M_SUBTREE;
                }
            }
            DeviceMemoryBarrierWithGroupSync();
            uint mode = j[ED_H_MODE];
            if (mode == ED_M_NONE) return;
            if (mode == ED_M_SUBTREE)
            {
                if (t == 0u) _spineEdClaimSubtree(j, true);
                DeviceMemoryBarrierWithGroupSync();
                if (j[ED_H_MODE] == ED_M_NONE) return;
                _spineEdUndoSubtree(t, j[ED_H_PAY]);
            }
            else if (t == 0u) _spineEdUndoOne(j, _spineEdRow(), j[ED_H_PAY]);
            DeviceMemoryBarrierWithGroupSync();
            if (t == 0u && j[ED_H_MODE] != ED_M_NONE) j[ED_H_CURSOR] -= 1u;
        }
        void _spineEdRedo(uint t)
        {
            uint* j = _spineEdJ();
            if (t == 0u)
            {
                j[ED_H_MODE] = ED_M_ONE;
                j[ED_H_STATUS] = ED_S_OK;
                if (j[ED_H_CURSOR] >= j[ED_H_COUNT]) _spineEdRefuse(j, ED_S_NOREDO);
                else if (!_spineEdOfGroup(j, j[ED_H_BASE] + j[ED_H_CURSOR])) _spineEdRefuse(j, ED_S_UNCHANGED);
                else
                {
                    uint* e = _spineEdEntry(j[ED_H_BASE] + j[ED_H_CURSOR]);
                    for (uint k = 0u; k < ED_ROW_WORDS; k++) j[ED_ROW_AT + k] = e[k];
                    j[ED_H_PAY] = e[ED_E_PAY];
                    j[ED_H_WORDS] = e[ED_E_WORDS];
                    uint op = e[ED_R_OP], id = e[ED_R_ENTITY];
                    if (op == ED_OP_DELETE || op == ED_OP_DUPLICATE)
                    {
                        if (!_spineAlive(id)) _spineEdRefuse(j, ED_S_DEAD);
                        else _spineEdWalkInto(j, id);
                        if (j[ED_H_MODE] != ED_M_NONE && op == ED_OP_DUPLICATE) _spineEdClaimSubtree(j, false);
                    }
                }
            }
            DeviceMemoryBarrierWithGroupSync();
            uint mode = j[ED_H_MODE];
            if (mode == ED_M_NONE) { _spineEdUnmark(t); return; }
            if (mode == ED_M_SUBTREE) _spineEdDoSubtree(t, j[ED_H_PAY]);
            else if (t == 0u) _spineEdDoOne(j, _spineEdRow(), true);
            DeviceMemoryBarrierWithGroupSync();
            if (t == 0u && j[ED_H_MODE] != ED_M_NONE) j[ED_H_CURSOR] += 1u;
            if (mode == ED_M_SUBTREE) _spineEdUnmark(t);
        }
        void _spineEditStep(uint t)
        {
            uint* j = _spineEdJ();
            uint rows = _spineCount_{{Inbox}}() / ED_ROW_WORDS, r = _spineRound;
            if (t == 0u)
            {
                if (j[ED_H_LAYOUT] != ED_LAYOUT)
                {
                    if (j[ED_H_LAYOUT] != 0u) _spineEdClear(j);
                    j[ED_H_LAYOUT] = ED_LAYOUT;
                }
                if (r < rows)
                {
                    uint* row = _spineInbox_{{Inbox}}() + r * ED_ROW_WORDS;
                    for (uint k = 0u; k < ED_ROW_WORDS; k++) j[ED_ROW_AT + k] = row[k];
                    if (row[ED_R_ENTITY] == ED_LAST) j[ED_ROW_AT + ED_R_ENTITY] = j[ED_H_LAST];
                    if (row[ED_R_TARGET] == ED_LAST) j[ED_ROW_AT + ED_R_TARGET] = j[ED_H_LAST];
                    j[ED_H_OP] = row[ED_R_OP];
                    // A spawn or copy that is refused leaves nothing to call the last.
                    if (row[ED_R_OP] == ED_OP_SPAWN || row[ED_R_OP] == ED_OP_DUPLICATE) j[ED_H_LAST] = SPINE_NONE;
                    j[ED_H_TICKET] = row[ED_R_TICKET];
                    j[ED_H_N] = 0u;
                }
            }
            DeviceMemoryBarrierWithGroupSync();
            if (r < rows)
            {
                uint op = j[ED_H_OP];
                if (op == ED_OP_UNDO) _spineEdUndo(t);
                else if (op == ED_OP_REDO) _spineEdRedo(t);
                else _spineEdDo(t);
                DeviceMemoryBarrierWithGroupSync();
                if (t == 0u)
                {
                    uint* sent = _spineInbox_{{Inbox}}() + r * ED_ROW_WORDS;
                    uint s = j[ED_H_STATUS];
                    // What is so already is as good as done; an undo of another group's edit isn't.
                    bool done = s == ED_S_OK || s == ED_S_NOTUNDOABLE || s == ED_S_UNCHANGED && op != ED_OP_UNDO && op != ED_OP_REDO;
                    if (!done && sent[ED_R_MUST] != 0u) j[ED_H_MISSED] = sent[ED_R_TICKET];
                    j[ED_H_EDITS] += 1u;
                }
            }
            if (t == 0u) _spineEdReport(j);
        }
        """);
}
