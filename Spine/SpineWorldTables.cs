using System;
using MoonWorks.Graphics;
using Xanadu.Slang.Spine;
using Xanadu.Spine.Device;
using Buffer = MoonWorks.Graphics.Buffer;

namespace Xanadu.Spine;

/// <summary>
/// The tables of a world that grow (Docs/xslang/spine.md §10.6), a buffer each, their sizes in the frame's uniform: the
/// entity ids', the archetype records, the commands a step records and the values they carry, and what a playback works
/// in, its fold and its change records. The ids, the commands and the values grow ahead of need, once three quarters
/// full, because a step that finds them full loses what it was doing; a playback finds out before it starts, so it
/// waits (<c>_spineHold</c>) and what it works in grows to what it asked for. Growing copies what a table holds.
/// </summary>
internal sealed class SpineWorldTables : IDisposable
{
    /// <summary>How much each table holds.</summary>
    private readonly record struct Sizes(int Ids, int Archetypes, int Commands, int ValueBytes, int Fold, int Changes);

    private readonly GraphicsDevice _device;
    private readonly SpineWorldLayout _layout;
    private readonly SpineUploads _uploads;
    private readonly SpineRetire _retire;
    private Sizes _now, _wanted;
    private int _madeIds;
    private bool _madeFold;

    public SpineWorldTables(GraphicsDevice device, SpineWorldLayout layout, SpineUploads uploads, SpineRetire retire)
    {
        (_device, _layout, _uploads, _retire) = (device, layout, uploads, retire);
        _now = _wanted = new Sizes(layout.Ids, layout.Archetypes, layout.Commands, layout.ValueBytes, layout.Fold, layout.Fold);
        Entities = Create("the entity tables", (long)_now.Ids * SpineWorldLayout.EntityBytes);
        Archetypes = Create("the archetype records", ArchetypeBytes(_now.Archetypes));
        CommandStream = Create("the command stream", CommandBytes(_now.Commands));
        Values = Create("the commands' values", _now.ValueBytes);
        Fold = Create("a playback's fold", (long)_now.Fold * SpineWorldLayout.FoldBytes);
        Changes = Create("a playback's changes", (long)_now.Changes * layout.ChangeBytes);
        _madeIds = _now.Ids;
    }

    /// <summary>Every id's node, then its place in the tree, the free ids and the ids' changes (<see cref="SpineWorldLayout.EntityBytes"/>).</summary>
    public Buffer Entities { get; private set; }

    public Buffer Archetypes { get; private set; }
    public Buffer CommandStream { get; private set; }
    public Buffer Values { get; private set; }
    public Buffer Fold { get; private set; }
    public Buffer Changes { get; private set; }

    public int Ids => _now.Ids;

    /// <summary>How much of a cap there is room for now (0: not one of these).</summary>
    public long Room(SpineWorldCap cap) => cap switch
    {
        SpineWorldCap.Ids => _now.Ids,
        SpineWorldCap.Archetypes => _now.Archetypes,
        SpineWorldCap.Commands => _now.Commands,
        SpineWorldCap.Values => _now.ValueBytes,
        _ => 0,
    };

    /// <summary>The device bytes the tables take.</summary>
    public long Bytes => (long)Entities.Size + Archetypes.Size + CommandStream.Size + Values.Size + Fold.Size + Changes.Size;

    /// <summary>The ids an entity table holds.</summary>
    public static int IdsIn(Buffer entities) => (int)(entities.Size / SpineWorldLayout.EntityBytes);

    /// <summary>Tells the shaders how much each table holds.</summary>
    public void Size(ref SpineFrameUniform frame) =>
        (frame.Ids, frame.Archs, frame.Commands, frame.ValueBytes, frame.Fold, frame.Changes) =
            ((uint)_now.Ids, (uint)_now.Archetypes, (uint)_now.Commands, (uint)_now.ValueBytes, (uint)_now.Fold, (uint)_now.Changes);

    /// <summary>Takes in how full a finished frame left the tables that grow ahead of need.</summary>
    public void Took(ReadOnlySpan<uint> header) => _wanted = _wanted with
    {
        Ids = Math.Max(_wanted.Ids, SpineGrow.Ahead(_now.Ids, header[SpineWorldGauges.SequenceId], SpineWorldLayout.MostIds)),
        Archetypes = Math.Max(_wanted.Archetypes, SpineGrow.Ahead(_now.Archetypes, header[SpineWorldGauges.ArchCount], SpineWorldLayout.MostArchetypes)),
        Commands = Math.Max(_wanted.Commands, SpineGrow.Ahead(_now.Commands, header[SpineWorldGauges.CommandPeak], SpineWorldLayout.MostCommands)),
        ValueBytes = Math.Max(_wanted.ValueBytes, SpineGrow.Ahead(_now.ValueBytes, header[SpineWorldGauges.ValuePeak], SpineWorldLayout.MostValueBytes)),
    };

    /// <summary>Makes room for what a held playback asked for.</summary>
    public void MakeRoom(ReadOnlySpan<uint> errors)
    {
        if (errors[(int)SpineWorldCap.Ids] is > 0u and var ids)
            _wanted = _wanted with { Ids = Math.Max(_wanted.Ids, (int)Math.Min(PowerOfTwo(ids), SpineWorldLayout.MostIds)) };
        if (errors[(int)SpineWorldCap.Fold] is > 0u and var commands)
            _wanted = _wanted with { Fold = PowerOfTwo(commands) };
        if (errors[(int)SpineWorldCap.Changes] is > 0u and var changes)
            _wanted = _wanted with { Changes = PowerOfTwo(changes) };
        if (errors[(int)SpineWorldCap.Archetypes] is > 0u and var archetypes)
            _wanted = _wanted with { Archetypes = archetypes <= SpineWorldLayout.MostArchetypes ? Math.Max(_wanted.Archetypes, PowerOfTwo(archetypes))
                : throw SpineWorldFullException.Past(SpineWorldCap.Archetypes, archetypes, SpineWorldLayout.MostArchetypes) };
    }

    /// <summary>Makes room for every entity and archetype of another world.</summary>
    public void Fit(ISpineState from) => _wanted = _wanted with
    {
        Ids = Math.Max(_wanted.Ids, IdsIn(from.Entities)),
        Archetypes = Math.Max(_wanted.Archetypes, (int)Math.Min(from.Archetypes.Size / (4 * _layout.ArchWords), SpineWorldLayout.MostArchetypes)),
    };

    /// <summary>Makes what was asked for bigger before a frame reads the tables' addresses, holding what it held.</summary>
    public void Grow(CommandBuffer cmd)
    {
        if (_wanted == _now)
            return;
        CopyPass copy = cmd.BeginCopyPass();
        if (_wanted.Ids > _now.Ids)
        {
            Buffer next = Create("the entity tables", (long)_wanted.Ids * SpineWorldLayout.EntityBytes);
            CopyEntities(copy, Entities, next);
            _retire.Defer(Entities);
            Entities = next;
        }
        Archetypes = Bigger(copy, Archetypes, "the archetype records", ArchetypeBytes(_wanted.Archetypes));
        CommandStream = Bigger(copy, CommandStream, "the command stream", CommandBytes(_wanted.Commands));
        Values = Bigger(copy, Values, "the commands' values", _wanted.ValueBytes);
        Changes = Bigger(copy, Changes, "a playback's changes", (long)_wanted.Changes * _layout.ChangeBytes);
        if (_wanted.Fold > _now.Fold)
        {
            // Empty: only a playback yet to start waits for a bigger one.
            _retire.Defer(Fold);
            Fold = Create("a playback's fold", (long)_wanted.Fold * SpineWorldLayout.FoldBytes);
            _madeFold = true;
        }
        cmd.EndCopyPass(copy);
        DeviceLayer.Barrier(cmd);
        _now = _wanted;
    }

    /// <summary>
    /// What the tables grew by since the last frame that asked, for its init to make (<see cref="SpineWorldLayout.TablesGrew"/>):
    /// the first new id, and whether the fold is new.
    /// </summary>
    public (int FirstId, bool Fold)? TakeMade()
    {
        (int first, bool fold) = (_madeIds, _madeFold);
        (_madeIds, _madeFold) = (_now.Ids, false);
        return first < _now.Ids || fold ? (first, fold) : null;
    }

    /// <summary>The threads an init takes to cover the tables.</summary>
    public long InitThreads => SpineWorldLayout.TableThreads(_now.Ids, _now.Fold);

    /// <summary>Copies an entity table into one of at least as many ids: each of its parts starts further on there.</summary>
    public static void CopyEntities(CopyPass copy, Buffer from, Buffer to)
    {
        uint was = (uint)IdsIn(from), now = (uint)IdsIn(to), at = 0;
        foreach (uint bytes in (ReadOnlySpan<uint>)[SpineWorldLayout.NodeBytes, SpineWorldLayout.TreeRowBytes, 4, 4])
        {
            copy.CopyBufferToBuffer(new BufferLocation { Buffer = from.Handle, Offset = at * was },
                new BufferLocation { Buffer = to.Handle, Offset = at * now }, bytes * was, cycle: false);
            at += bytes;
        }
    }

    private long ArchetypeBytes(int archetypes) => 4L * _layout.ArchWords * archetypes;

    private static long CommandBytes(int commands) => 16L * commands;

    private static int PowerOfTwo(uint value) => checked((int)SpineGrow.NextPowerOfTwo(value));

    private Buffer Bigger(CopyPass copy, Buffer now, string what, long bytes)
    {
        if (bytes <= now.Size)
            return now;
        Buffer next = Create(what, bytes);
        copy.CopyBufferToBuffer(new BufferLocation { Buffer = now.Handle }, new BufferLocation { Buffer = next.Handle }, now.Size, cycle: false);
        _retire.Defer(now);
        return next;
    }

    private Buffer Create(string what, long bytes)
    {
        bytes = Math.Max(bytes, 16);
        if (bytes > uint.MaxValue)
            throw SpineWorldFullException.TooLarge(what, bytes);
        Buffer made = SpineAlloc.Buffer(_device, $"spine:{what}", what, (uint)bytes, SpineGrow.StorageUsage);
        _uploads.Touch(made);
        return made;
    }

    public void Dispose()
    {
        Entities.Dispose();
        Archetypes.Dispose();
        CommandStream.Dispose();
        Values.Dispose();
        Fold.Dispose();
        Changes.Dispose();
    }
}
