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
        void _spineEdUndo(uint t)
        {
            uint* j = _spineEdJ();
            if (t == 0u)
            {
                j[ED_H_MODE] = ED_M_ONE;
                j[ED_H_STATUS] = ED_S_OK;
                if (j[ED_H_CURSOR] == 0u) _spineEdRefuse(j, ED_S_NOUNDO);
                else
                {
                    uint* e = _spineEdEntry(j[ED_H_BASE] + j[ED_H_CURSOR] - 1u);
                    for (uint k = 0u; k < ED_ROW_WORDS; k++) j[ED_ROW_AT + k] = e[k];
                    j[ED_H_PAY] = e[16];
                    j[ED_H_WORDS] = e[17];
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
                else
                {
                    uint* e = _spineEdEntry(j[ED_H_BASE] + j[ED_H_CURSOR]);
                    for (uint k = 0u; k < ED_ROW_WORDS; k++) j[ED_ROW_AT + k] = e[k];
                    j[ED_H_PAY] = e[16];
                    j[ED_H_WORDS] = e[17];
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
                    j[ED_H_OP] = row[ED_R_OP];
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
                if (t == 0u) j[ED_H_EDITS] += 1u;
            }
            if (t == 0u) _spineEdReport(j);
        }
        """);
}
