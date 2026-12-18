using System;
using System.Collections.Generic;
using System.Numerics;

namespace Xanadu.Core.Storage;

/// <summary>Which part of a world a backup section holds (Docs/engine.md step 6).</summary>
public enum SpineBackupPart
{
    World,
    Meta,
    List,
    Buffer,
    Relation,
    Surface,
}

/// <summary>One field of a component's row in a backed-up world's plan layout.</summary>
public sealed record SpineBackupField(string Name, int Offset, int Size, bool Whole, bool Signed);

/// <summary>One component of a backed-up world's plan layout.</summary>
public sealed record SpineBackupComponent(string Name, int Kind, int Stride, IReadOnlyList<SpineBackupField> Fields);

/// <summary>One tag of a backed-up world's plan layout.</summary>
public sealed record SpineBackupTag(string Name, int Kind);

/// <summary>One system-local list of a backed-up world's plan.</summary>
public sealed record SpineBackupList(string Name, string Type, int Stride, int Capacity);

/// <summary>One <c>pool Buffer</c> of a backed-up world's plan.</summary>
public sealed record SpineBackupBuffer(string Name, string Type, int Stride, int Count, int Rows, string? File, string? Asset);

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
    IReadOnlyList<SpineBackupList> Lists,
    IReadOnlyList<SpineBackupBuffer> Buffers,
    IReadOnlyList<SpineBackupRelation> Relations,
    IReadOnlyList<SpineBackupSurface> Surfaces);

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

/// <summary>Where the music stood in a tape frame.</summary>
public readonly record struct SpineBackupMusic(float Seconds, uint Playing, uint Seq);

/// <summary>The player's input in one tape frame: key bits, pointer, pads and the music's place.</summary>
public sealed record SpineBackupInput(uint[] Keys, SpineBackupPointer Pointer, IReadOnlyList<SpineBackupGamepad> Pads, SpineBackupMusic Music);

/// <summary>An entity field edited by hand in one tape frame.</summary>
public sealed record SpineBackupEdit(uint Entity, string Component, string Field, Vector4 Value);

/// <summary>A plan scalar tuned by hand in one tape frame.</summary>
public sealed record SpineBackupTune(string Scalar, Vector4 Value);

/// <summary>One frame of a world backup's tape: what the world was given to reach the saved state.</summary>
public sealed record SpineBackupFrame(
    SpineBackupInput Input,
    float Time,
    float Dt,
    float Beat,
    IReadOnlyList<SpineBackupEdit> Edits,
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
