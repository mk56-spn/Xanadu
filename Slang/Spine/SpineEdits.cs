using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Text;
using Xanadu.Core.Storage;
using XSlang;
using XSlang.Compiler;

namespace Xanadu.Slang.Spine;

/// <summary>
/// World editing and its undo journal on the GPU (Docs/engine.md step 4, Docs/xslang/spine.md §12.4). The IDE's builds
/// get a generated step (<see cref="Step"/>, one workgroup) that carries out the rows of the <see cref="Inbox"/>, one
/// edit a round, with the world's playback after each, before every authored system of the frame: spawn, delete with
/// its subtree, duplicate with its subtree (links inside the copy remapped), tags and components added and removed, a
/// field set or moved, and reparenting. Each edit it carries out goes on the journal, a list of the step's own
/// (<c>journal</c>) holding the row and what it replaced (a field's old words, a deleted subtree's whole contents and
/// the links and relation rows aimed at it from outside, a child's old parent and index). Undo and redo are rows of the
/// same inbox: undo puts back what the newest applied entry replaced, redo carries its row out again with the ids it
/// had. The journal is world state (a list), so snapshots, the frame ring, world files and STOP put it back with the
/// world they put back, and a replay of the tape rebuilds it. The <see cref="Outbox"/> says how the last row went.
/// </summary>
public static class SpineEdits
{
    /// <summary>The host-&gt;GPU channel: <see cref="RowWords"/> <c>uint</c> words an edit.</summary>
    public const string Inbox = "spineEditIn";

    /// <summary>The GPU-&gt;host channel: the journal's state and the last row's outcome (<see cref="Status"/>).</summary>
    public const string Outbox = "spineEditOut";

    /// <summary>The generated step's name (hidden from the graph: starts <c>xanadu</c>).</summary>
    public const string Step = "xanaduEdit";

    public const int RowWords = 20, OutboxWords = 16, Threads = 1024;

    /// <summary>
    /// A row's words: op, entity, target (a parent), kind, a field's first word and word count, index, group, value, the ids a
    /// spawn or duplicate was given, a scene's number and shape (<see cref="SpineEdit.Number"/>), the child to go before, the
    /// sender's ticket, the palette's widget a spawn makes, and whether the sender must hear of it when it can't be done.
    /// </summary>
    public const int ROp = 0, REntity = 1, RTarget = 2, RKind = 3, RField = 4, RCount = 5, RIndex = 6, RGroup = 7, RValue = 8, RNewId = 12, RNewRev = 13,
        RNumber = 14, RShape = 15, RBefore = 16, RTicket = 17, REntry = 18, RMust = 19;

    /// <summary>Entries the journal keeps, and the words of its ring arena for what they replaced (1 MB).</summary>
    public const int Most = 512, EntryWords = RowWords + 4, ArenaWords = 1 << 18;

    /// <summary>The journal's header words (the row in hand from <see cref="RowAt"/>), then its entries (a row, then where its payload is and its words), then its arena.</summary>
    public const int HeaderWords = 48, RowAt = 16, EntriesAt = HeaderWords, ArenaAt = EntriesAt + Most * EntryWords,
        JournalWords = ArenaAt + ArenaWords;

    /// <summary>The header: layout hash, oldest entry kept, entries kept, entries applied, arena head and tail, entries
    /// dropped for room, clears, edits done, the last spawned or copied root, the last status, then the row in hand's
    /// scratch (mode, subtree size, payload place and words, op, and a subtree's commands, value bytes and outside rows) the last row's ticket and the last missed one's.</summary>
    public const int HLayout = 0, HBase = 1, HCount = 2, HCursor = 3, HHead = 4, HTail = 5, HDropped = 6, HCleared = 7, HEdits = 8,
        HLast = 9, HStatus = 10, HMode = 11, HN = 12, HPay = 13, HWords = 14, HOp = 15, HCmds = 40, HBytes = 41, HItems = 42, HTicket = 43, HMissed = 44;

    /// <summary>The most entities one delete or duplicate takes with its subtree; a bigger one is refused (<see cref="EditStatus.TooBig"/>).</summary>
    public const int MostEntities = 1 << 16;

    /// <summary>The step's order list: a subtree's ids, their record words, then a word per thread twice for its scans.</summary>
    public const int OrderWords = 2 * MostEntities + 2 * Threads;

    /// <summary>What happened to the last row carried out.</summary>
    public enum EditStatus : uint
    {
        None = 0,
        Ok = 1,
        Unchanged = 2,
        Dead = 3,
        BadKind = 4,
        BadField = 5,
        Cycle = 6,
        TooBig = 7,
        NotUndoable = 8,
        NothingToUndo = 9,
        NothingToRedo = 10,
        Unknown = 11,
        Conflict = 12,
        IdsFull = 13,
    }

    /// <summary>
    /// <paramref name="ir"/> with the edit inbox, outbox and step, the step first among the systems after the CPU's
    /// component records, so a frame's edits are made before any authored system runs (as its input is).
    /// </summary>
    internal static SpineIr Prepare(SpineIr ir)
    {
        if (ir.Inboxes.Any(i => i.Name == Inbox))
            return ir;
        if (ir.Outboxes.Any(o => o.Name == Outbox))
            throw new XsError("spine", 0, $"{Inbox} and {Outbox} are the edit channels' names; the IDE's builds reserve them");
        List<SpineLocalList> lists =
        [
            new(Step, "journal", "uint", JournalWords.ToString()),
            new(Step, "marks", "uint", "0") { PerIds = new(1, 1) },
            new(Step, "order", "uint", OrderWords.ToString()),
        ];
        var step = new SpineDoll1System(Step, false, new GroupsDomain("1", Threads.ToString()), [], [], [], null, null, null,
            "_spineEditStep(_tid.x);", [], lists, 0, "spine-edit");
        List<SpineDoll1System> systems = [.. ir.Doll1Systems];
        systems.Insert(systems.FindIndex(s => s.Name == SpineCpuComponents.Step) + 1, step);
        return ir with
        {
            Inboxes = [.. ir.Inboxes, new SpineInbox(Inbox, "uint", null)],
            Outboxes = [.. ir.Outboxes, new SpineOutbox(Outbox, "uint", OutboxWords.ToString(), false)],
            Doll1Systems = systems,
        };
    }

    /// <summary>Whether <paramref name="plan"/> takes edits (the IDE's builds).</summary>
    public static bool In(SpinePlan plan) => plan.Inboxes.Any(i => i.Name == Inbox);

    /// <summary>
    /// The inbox words of <paramref name="edits"/> for <paramref name="plan"/>, in order: kinds and fields by name to
    /// their numbers and words; an edit naming what the plan lacks is left out.
    /// </summary>
    public static uint[] Rows(SpinePlan plan, IEnumerable<SpineEdit> edits)
    {
        List<uint> words = [];
        foreach (SpineEdit edit in edits)
            if (Row(plan, edit) is { } row)
                words.AddRange(row);
        return [.. words];
    }

    /// <summary>One edit's row for <paramref name="plan"/>; null when it names a kind or field the plan lacks.</summary>
    public static uint[]? Row(SpinePlan plan, SpineEdit edit)
    {
        uint[] row = new uint[RowWords];
        row[ROp] = (uint)edit.Op;
        row[REntity] = edit.Entity;
        row[RTarget] = edit.Target;
        row[RIndex] = edit.Index;
        row[RGroup] = edit.Group;
        row[RNewId] = row[RNewRev] = uint.MaxValue;
        (row[RNumber], row[RShape], row[RBefore], row[RTicket], row[REntry]) = (edit.Number, edit.Shape, edit.Before, edit.Ticket, edit.Entry);
        row[RMust] = edit.Must ? 1u : 0u;
        if (edit.Op == SpineEditOp.Spawn)
            row[RKind] = uint.MaxValue; // No scene's.
        switch (edit.Op)
        {
            case SpineEditOp.AddTag or SpineEditOp.RemoveTag:
                // A prefab's name is given as a tag is: its number takes the place of the one the entity has.
                if (plan.Tags.FirstOrDefault(t => t.Name == edit.Kind) is { } tag)
                    row[RKind] = (uint)tag.Kind;
                else if (plan.Prefabs.FirstOrDefault(p => p.Name == edit.Kind) is { } prefab)
                    row[RKind] = prefab.Mark;
                else
                    return null;
                break;
            case SpineEditOp.AddComponent or SpineEditOp.RemoveComponent or SpineEditOp.Number:
            case SpineEditOp.Spawn when edit.Kind.Length > 0:
                if (plan.Components.FirstOrDefault(c => c.Name == edit.Kind) is not { } added)
                    return null;
                row[RKind] = (uint)added.Kind;
                break;
            case SpineEditOp.SetField or SpineEditOp.Move:
                if (plan.Components.FirstOrDefault(c => c.Name == edit.Kind) is not { } set || FieldOf(set, edit.Field) is not { } field)
                    return null;
                row[RKind] = (uint)set.Kind;
                row[RField] = (uint)(field.Offset / 4);
                row[RCount] = (uint)(field.Size / 4);
                Span<float> channels = [edit.Value.X, edit.Value.Y, edit.Value.Z, edit.Value.W];
                for (int c = 0; c < field.Size / 4; c++)
                    row[RValue + c] = field.Whole && !edit.Bits ? Whole(channels[c], field.Signed) : BitConverter.SingleToUInt32Bits(channels[c]);
                break;
        }
        return row;
    }

    /// <summary>The words a set writes, one to four: a field's, or of a larger one the four that <c>name[i]</c> says; null for no such.</summary>
    private static SpineFieldSlot? FieldOf(SpineComponentSlot component, string name)
    {
        int part = name.IndexOf('[');
        if (!component.Fields.TryGetValue(part < 0 ? name : name[..part], out SpineFieldSlot field))
            return null;
        if (part >= 0)
        {
            int at = 16 * int.Parse(name.AsSpan(part + 1, name.Length - part - 2), System.Globalization.CultureInfo.InvariantCulture);
            if (at < 0 || at + 16 > field.Size)
                return null;
            field = field with { Offset = field.Offset + at, Size = 16 };
        }

        return field.Size is < 4 or > 16 || field.Offset % 4 != 0 ? null : field;
    }

    /// <summary>The rounded whole number as its word, kept to the field's range (0 for NaN), as an inspector's value field types it.</summary>
    private static uint Whole(float value, bool signed)
    {
        double rounded = Math.Round((double)value);
        if (double.IsNaN(rounded))
            rounded = 0;
        return signed ? unchecked((uint)(int)Math.Clamp(rounded, int.MinValue, int.MaxValue)) : (uint)Math.Clamp(rounded, uint.MinValue, uint.MaxValue);
    }

    /// <summary>
    /// The journal and the last row as the outbox tells them: edits carried out since the world started, entries kept
    /// (<see cref="Count"/>, of which <see cref="Cursor"/> are applied: undo takes the one before the cursor, redo the one
    /// at it), the last row's op and outcome, the last spawned or copied root (none: <see cref="SpineEdit.None"/>), entries
    /// dropped for room and clears (an edit too big to keep, or a plan laid out otherwise), the arena's words in use, the
    /// group of the entry undo takes next (0: none, or it has none), and the <see cref="SpineEdit.Ticket"/>s of the last row and of the
    /// last <see cref="SpineEdit.Must"/> that couldn't be carried out.
    /// </summary>
    public readonly record struct Status(uint Edits, uint Count, uint Cursor, EditStatus Last, uint LastId, SpineEditOp? Op,
        uint Dropped, uint Cleared, uint Used, uint Group, uint Ticket, uint Missed)
    {
        public bool CanUndo => Cursor > 0;
        public bool CanRedo => Cursor < Count;
    }

    /// <summary>The status in the outbox's words; null before the step wrote one.</summary>
    public static Status? StatusOf(ReadOnlySpan<uint> words)
    {
        if (words.Length < OutboxWords || words[15] != 1u)
            return null;
        SpineEditOp? op = Enum.IsDefined((SpineEditOp)words[5]) ? (SpineEditOp)words[5] : null;
        return new Status(words[0], words[1], words[2], (EditStatus)words[3], words[4], op, words[6], words[7], words[9], words[10], words[11], words[12]);
    }

    /// <summary>What an outcome means, for the bar.</summary>
    public static string Describe(EditStatus status) => status switch
    {
        EditStatus.Ok => "done",
        EditStatus.Unchanged => "nothing to change",
        EditStatus.Dead => "the entity isn't alive",
        EditStatus.BadKind => "the entity can't take that kind",
        EditStatus.BadField => "the component has no such field",
        EditStatus.Cycle => "an entity can't be a child of its own subtree",
        EditStatus.TooBig => $"too big for one edit (more than {MostEntities} entities, or past the world's command or value caps)",
        EditStatus.NotUndoable => "done, but too big for the undo journal: it was cleared",
        EditStatus.NothingToUndo => "nothing to undo",
        EditStatus.NothingToRedo => "nothing to redo",
        EditStatus.Conflict => "its entities' ids were taken since: not put back",
        EditStatus.IdsFull => "the world has no free ids",
        _ => "unknown edit",
    };

    /// <summary>
    /// A hash of what the journal's rows assume of the world (each kind's number, name and declaration): a plan laid out
    /// otherwise clears the journal at its next edit, as its old rows and kind numbers mean nothing there.
    /// </summary>
    internal static uint Layout(SpineIr ir)
    {
        var text = new StringBuilder();
        foreach (SpineComponent c in ir.Components)
            text.Append("c:").Append(c.Name).Append('{').Append(c.BodyText).Append('}');
        foreach (SpineTag t in ir.Tags)
            text.Append("t:").Append(t.Name).Append(';');
        foreach (SpinePrefab p in ir.Prefabs)
            text.Append("p:").Append(p.Name).Append(':').Append(p.Span).Append(';');
        foreach (SpineRelation r in ir.Relations)
            text.Append("r:").Append(r.Name).Append('{').Append(r.BodyText).Append('}');
        uint hash = 2166136261u;
        foreach (char ch in text.ToString())
            hash = (hash ^ ch) * 16777619u;
        return hash | 1u;
    }
}
