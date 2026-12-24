using System;
using System.Collections.Generic;
using System.Numerics;

namespace Xanadu.Core.Storage;

/// <summary>Which part of a world a backup section holds (Docs/engine.md step 6).</summary>
public enum SpineBackupPart
{
    World,
    Meta,
    Entities,
    Archetypes,
    List,
    Buffer,
    Relation,
    Surface,
}

/// <summary>One field of a component's row in a backed-up world's plan layout.</summary>
public sealed record SpineBackupField(string Name, int Offset, int Size, bool Whole, bool Signed);

/// <summary>One component of a backed-up world's plan layout.</summary>
public sealed record SpineBackupComponent(string Name, int Kind, int Stride, IReadOnlyList<SpineBackupField> Fields, bool Uncompared);

/// <summary>One tag of a backed-up world's plan layout.</summary>
public sealed record SpineBackupTag(string Name, int Kind);

/// <summary>One prefab of a backed-up world's plan layout: its number, and how many from it on are built on it, itself counted.</summary>
public sealed record SpineBackupPrefab(string Name, int Number, int Span);

/// <summary>One system-local list of a backed-up world's plan.</summary>
public sealed record SpineBackupList(string Name, string Type, int Stride, int Capacity);

/// <summary>One <c>pool Buffer</c> of a backed-up world's plan.</summary>
public sealed record SpineBackupBuffer(string Name, string Type, int Stride, int Count, int Rows, string? File, string? Asset,
    IReadOnlyList<SpineBackupField> Fields, bool Uncompared);

/// <summary>One relation type of a backed-up world's plan.</summary>
public sealed record SpineBackupRelation(string Name, string Key, string KeyType, int Stride, int Capacity);

/// <summary>
/// One <c>pool Surface</c> of a backed-up world's plan: its declaration, as the code wrote it. Kept pools
/// (<see cref="MultiFrame"/> or <see cref="History"/>) have their textures' bytes in the backup's Surface sections.
/// </summary>
public sealed record SpineBackupSurface(string Name, string Format, int Width, int Height, bool ScreenSized, int Mips,
    bool DepthStencil, bool MultiFrame, bool History, int Count)
{
    /// <summary>How many textures the pool holds: both halves of a History pool.</summary>
    public int Slots => Math.Max(1, Count) * (History ? 2 : 1);

    /// <summary>Whether its contents outlive a frame and so belong in a snapshot.</summary>
    public bool Kept => MultiFrame || History;
}

/// <summary>The layout of a backed-up world's plan: enough to carry it by name into a recompiled plan.</summary>
public sealed record SpineBackupLayout(
    int Ids,
    int CpuIds,
    int Components,
    int Tags,
    int Queries,
    int Archetypes,
    int Commands,
    int ValueBytes,
    long DeclaredPoolBytes,
    IReadOnlyList<SpineBackupComponent> ComponentSlots,
    IReadOnlyList<SpineBackupTag> TagSlots,
    IReadOnlyList<SpineBackupPrefab> Prefabs,
    IReadOnlyList<SpineBackupList> Lists,
    IReadOnlyList<SpineBackupBuffer> Buffers,
    IReadOnlyList<SpineBackupRelation> Relations,
    IReadOnlyList<SpineBackupSurface> Surfaces,
    IReadOnlyList<string> Modules)
{
    /// <summary>The words a row has beside its components, by code (<c>SpineRowNotes</c>).</summary>
    public IReadOnlyList<int> Notes { get; init; } = [];
}

/// <summary>A buffer's device address when the world was saved: old DynamicMesh bases name it.</summary>
public sealed record SpineBackupBufferAddress(string Name, ulong Address);

/// <summary>
/// One buffer's or surface texture's bytes in a backup: a surface section is one texture (all its mip levels, level 0
/// first), with the width and height it was taken at (screen-sized surfaces resolve at runtime).
/// </summary>
public sealed record SpineBackupSection(SpineBackupPart Part, int Index, string Name, byte[] Bytes, int Width = 0, int Height = 0);

/// <summary>How many times a file-backed pool had been filled when the world was saved (so a changed file refills it on restore).</summary>
public sealed record SpineBackupFill(string Pool, int Count);

/// <summary>A history surface pool's double-buffer parity when the world was saved: true when its halves were swapped.</summary>
public sealed record SpineBackupHistory(string Pool, bool Flipped);

/// <summary>The clock a backed-up world last ran at.</summary>
public sealed record SpineBackupClock(uint Frame, float Time, float Dt, float Beat);

/// <summary>Where the pointer stood in a tape frame.</summary>
public readonly record struct SpineBackupPointer(Vector2 At, uint Held, int Wheel);

/// <summary>One gamepad row of a tape frame.</summary>
public readonly record struct SpineBackupGamepad(Vector4 Sticks, Vector2 Triggers, uint Held, uint Slot);

/// <summary>
/// One key or button going down or up in a tape frame: where the pointer was, how long before the frame's input was read, and
/// where the music was then.
/// </summary>
public readonly record struct SpineBackupButton(Vector2 Pointer, uint Code, uint Down, float Ago, float SongTime, uint SongCommand);

/// <summary>One place the pointer came to in a tape frame, timed as a <see cref="SpineBackupButton"/> is.</summary>
public readonly record struct SpineBackupMove(Vector2 To, float Ago, float SongTime, uint SongCommand);

/// <summary>Where the music stood in a tape frame.</summary>
public readonly record struct SpineBackupMusic(float Seconds, uint Playing, uint Seq);

/// <summary>The player's input in one tape frame: key bits, pointer, pads, the keys, buttons and moves with their times, the music's place and the characters typed.</summary>
public sealed record SpineBackupInput(uint[] Keys, SpineBackupPointer Pointer, IReadOnlyList<SpineBackupGamepad> Pads, IReadOnlyList<SpineBackupButton> Buttons, IReadOnlyList<SpineBackupMove> Moves, SpineBackupMusic Music, uint[] Text);

/// <summary>
/// What a world edit asks (Docs/engine.md step 4, Docs/xslang/spine.md §12.4): the IDE sends these to a GPU world as rows
/// of its edit inbox, the GPU's edit step carries them out and keeps them in its undo journal. The numbers are the rows'
/// op words on the GPU (<c>SpineEdits</c>).
/// </summary>
public enum SpineEditOp : uint
{
    Spawn = 1,
    Delete = 2,
    Duplicate = 3,
    AddTag = 4,
    RemoveTag = 5,
    AddComponent = 6,
    RemoveComponent = 7,
    SetField = 8,
    Move = 9,
    Reparent = 10,
    Undo = 11,
    Redo = 12,
    /// <summary>Gives a scene's entity another number: no edit of its own, so the journal doesn't hold it.</summary>
    Number = 13,
    /// <summary>Empties the undo journal; the world stays as it is.</summary>
    Forget = 14,
}

/// <summary>
/// One world edit made by hand on a frame (Docs/engine.md step 4): what it asks (<see cref="Op"/>), the entity it is
/// about, the other entity it names (a spawn's or reparent's parent, <see cref="None"/> for none), the kind by name (a
/// tag or component; a set's or move's component), a set's or move's field and value, a reparent's index among the
/// parent's children (<see cref="None"/>: after the last), and the group a drag's sets share so they undo as one step
/// (0: none). Kept on the tape and in world files by name, so a replay against changed code finds its kinds again.
/// </summary>
public sealed record SpineEdit(SpineEditOp Op, uint Entity, uint Target = SpineEdit.None, string Kind = "", string Field = "",
    Vector4 Value = default, uint Index = SpineEdit.None, uint Group = 0)
{
    /// <summary>No entity, or no index.</summary>
    public const uint None = 0xFFFFFFFFu;

    /// <summary>The entity the last spawn or duplicate made: what an edit sent with it is about, before anyone knows its id. As an index: after the parent's other children.</summary>
    public const uint Last = 0xFFFFFFFEu;

    /// <summary>A child of the parent to go right before, in place of an <see cref="Index"/>; <see cref="None"/>: none.</summary>
    public uint Before { get; init; } = None;

    /// <summary>Which of the palette's widgets a spawn makes; <see cref="None"/>: an entity of nothing.</summary>
    public uint Entry { get; init; } = None;

    /// <summary>
    /// The number a scene's entity gets (its <see cref="Kind"/> the component that holds it), and the shape of the scene it
    /// was given in. On a duplicate, what each copy's number is its original's xor-ed with; 0: copies have no number.
    /// </summary>
    public uint Number { get; init; }

    public uint Shape { get; init; }

    /// <summary>A set's <see cref="Value"/> holds the field's words as they are, not numbers to convert: packed characters, two halves.</summary>
    public bool Bits { get; init; }

    /// <summary>A number the sender knows the edit by: the journal tells the last one it carried out, and the last one it couldn't that is a <see cref="Must"/>.</summary>
    public uint Ticket { get; init; }

    /// <summary>The sender's own copy of the world is wrong if this isn't carried out.</summary>
    public bool Must { get; init; }

    public static SpineEdit Spawn(uint parent = None) => new(SpineEditOp.Spawn, None, parent);
    public static SpineEdit Delete(uint entity) => new(SpineEditOp.Delete, entity);
    public static SpineEdit Duplicate(uint entity) => new(SpineEditOp.Duplicate, entity);
    public static SpineEdit Tag(uint entity, string tag, bool on) => new(on ? SpineEditOp.AddTag : SpineEditOp.RemoveTag, entity, Kind: tag);
    public static SpineEdit Component(uint entity, string component, bool on) =>
        new(on ? SpineEditOp.AddComponent : SpineEditOp.RemoveComponent, entity, Kind: component);
    public static SpineEdit Set(uint entity, string component, string field, Vector4 value, uint group = 0) =>
        new(SpineEditOp.SetField, entity, Kind: component, Field: field, Value: value, Group: group);

    /// <summary>Sets a field by its words. One larger than four is set a part at a time: <c>chars[2]</c> is its third four words.</summary>
    public static SpineEdit SetWords(uint entity, string component, string field, ReadOnlySpan<uint> words)
    {
        Span<float> value = stackalloc float[4];
        for (int i = 0; i < words.Length; i++)
            value[i] = BitConverter.UInt32BitsToSingle(words[i]);
        return new(SpineEditOp.SetField, entity, Kind: component, Field: field, Value: new Vector4(value)) { Bits = true };
    }

    public static SpineEdit Move(uint entity, string component, string field, Vector4 value, uint group) =>
        new(SpineEditOp.Move, entity, Kind: component, Field: field, Value: value, Group: group);
    public static SpineEdit Reparent(uint entity, uint parent, uint index = None) => new(SpineEditOp.Reparent, entity, parent, Index: index);

    /// <summary>One of the palette's widgets, an entity of a scene like those it spawned itself: under <paramref name="parent"/>, before its child <paramref name="before"/>.</summary>
    public static SpineEdit Place(uint entry, uint parent, uint before, string numbered, uint number, uint shape, uint group) =>
        new(SpineEditOp.Spawn, None, parent, numbered, Group: group) { Entry = entry, Before = before, Number = number, Shape = shape };

    /// <summary>A duplicate whose copies are the scene's too, each numbered its original's number xor <paramref name="page"/>.</summary>
    public static SpineEdit Copy(uint entity, uint page, uint group) => new(SpineEditOp.Duplicate, entity, Group: group) { Number = page };

    /// <summary>Under <paramref name="parent"/>, which may be the one it has, before its child <paramref name="before"/> (<see cref="None"/>: after the last).</summary>
    public static SpineEdit MoveBefore(uint entity, uint parent, uint before, uint group) =>
        new(SpineEditOp.Reparent, entity, parent, Index: before == None ? Last : None, Group: group) { Before = before };
    public static SpineEdit Renumber(uint entity, string numbered, uint number, uint shape) => new(SpineEditOp.Number, entity, Kind: numbered) { Number = number, Shape = shape };
    public static SpineEdit Forget() => new(SpineEditOp.Forget, None);

    /// <summary>Undoes the newest edit; with a <paramref name="group"/>, only one of that group's.</summary>
    public static SpineEdit Undo(uint group = 0) => new(SpineEditOp.Undo, None, Group: group);
    public static SpineEdit Redo(uint group = 0) => new(SpineEditOp.Redo, None, Group: group);
}

/// <summary>A plan scalar tuned by hand in one tape frame.</summary>
public sealed record SpineBackupTune(string Scalar, Vector4 Value);

/// <summary>One frame of a world backup's tape: what the world was given to reach the saved state.</summary>
public sealed record SpineBackupFrame(
    SpineBackupInput Input,
    float Time,
    float Dt,
    float Beat,
    IReadOnlyList<SpineEdit> Edits,
    IReadOnlyList<SpineBackupTune> Tunes);

/// <summary>The tape a world backup carries so a loaded world continues its run (REPLAY, -1 s, the track); its frames
/// lead from a reset when <see cref="FromStart"/> is true, else from a snapshot put back.</summary>
public sealed record SpineBackupTape(IReadOnlyList<SpineBackupFrame> Frames, bool FromStart);

/// <summary>
/// A whole world as bytes (Docs/engine.md step 6): the source plan's identity and layout, the clock it last ran at,
/// the tape that led there, the original list and buffer addresses, the kept surfaces' bytes and the history pools'
/// parity, and every buffer's bytes.
/// </summary>
public sealed record SpineBackup(
    string PlanId,
    SpineBackupLayout Layout,
    SpineBackupClock Clock,
    long PoolBytes,
    IReadOnlyList<ulong> ListAddresses,
    IReadOnlyList<SpineBackupBufferAddress> BufferAddresses,
    SpineBackupTape Tape,
    IReadOnlyList<SpineBackupFill> Fills,
    IReadOnlyList<SpineBackupHistory> Histories,
    IReadOnlyList<SpineBackupSection> Sections);

/// <summary>A world backup's file store: Storage provides it (<c>GameFiles.Install</c>); the host asks it to save and load.</summary>
public interface IWorldBackupStore
{
    /// <summary>The folder backups live in, as a game path (<c>user://spine-worlds</c>).</summary>
    string Folder { get; }

    /// <summary>The absolute path a backup named <paramref name="name"/> would default to, for a file dialog.</summary>
    string DefaultPath(string name);

    /// <summary>Writes <paramref name="backup"/> to the chosen <paramref name="path"/>; its path, or why the disk refused.</summary>
    (string? Path, string? Problem) Save(string path, SpineBackup backup);

    /// <summary>Reads the backup at <paramref name="path"/>; null (with the problem) when it is missing or unreadable.</summary>
    SpineBackup? Load(string path, out string? Problem);
}

/// <summary>The installed world backup store: none in a game run, one in the IDE/tools after <c>GameFiles.Install</c>.</summary>
public static class WorldBackups
{
    public static IWorldBackupStore? Store { get; private set; }

    public static void Use(IWorldBackupStore? store) => Store = store;
}
