using System.Collections.Generic;
using Xanadu.Core.Items;
using Xanadu.Model.Ecs.Components;
using Xanadu.Model.Settings;

namespace Xanadu.Model.Levels;

/// <summary>
/// A level as saved: which song it charts, its notes and its chords. Everything else the
/// classic game had (items, groups, layers, shaders) is gone; each comes back
/// as its own field or list when it is rebuilt.
/// </summary>
public sealed class LevelDocument
{
    /// <summary>Stable level identity; unrelated to its file path.</summary>
    public string Id { get; set; } = System.Guid.NewGuid().ToString("N");

    /// <summary>Stable human-readable level slug.</summary>
    public string Slug { get; set; } = "";

    /// <summary>The program-owned song this chart references.</summary>
    public string SongId { get; set; } = "";

    public string Name { get; set; } = "Untitled";

    public int SnapDivision { get; init; } = 4;

    /// <summary>A new level's playfield, in units on each side; the editor and the play camera scroll round it.</summary>
    public const int DefaultFieldSize = 5000;

    public int PlayfieldWidth { get; init; } = DefaultFieldSize;

    public int PlayfieldHeight { get; init; } = DefaultFieldSize;

    public List<NoteDocument> Notes { get; set; } = [];

    public List<ChordDocument> Chords { get; set; } = [];

    public List<PadDocument> Pads { get; set; } = [];

    public List<DraftDocument> Drafts { get; set; } = [];

    /// <summary>Dash enders: a dash entering one ends there.</summary>
    public List<DashStopDocument> DashStops { get; set; } = [];

    public List<TeleporterDocument> Teleporters { get; set; } = [];

    /// <summary>Saws: a touch kills the body.</summary>
    public List<SawDocument> Saws { get; set; } = [];

    /// <summary>Blocks: one grid cell of solid each.</summary>
    public List<CellDocument> Blocks { get; set; } = [];

    /// <summary>Spikes: one grid cell each, point up; a touch kills the body.</summary>
    public List<CellDocument> Spikes { get; set; } = [];

    /// <summary>Placed Xifs that only look: grass, flares.</summary>
    public List<DecoDocument> Decos { get; set; } = [];

    /// <summary>The level's groups: sets of items, by id, and the keys over song beats that move and fade them.</summary>
    public List<GroupDocument> Groups { get; set; } = [];
}

/// <summary>A deco as saved: its origin and its own Xif tree.</summary>
public sealed class DecoDocument
{
    public float X { get; init; }

    public float Y { get; init; }

    public Xif Xif { get; set; } = new();

    public Deco ToDeco() => new(new Vector2(X, Y), XifCopy.Clone(Xif));

    public static DecoDocument From(in Deco deco) => new() { X = deco.Position.X, Y = deco.Position.Y, Xif = XifCopy.Clone(deco.Xif) };
}

/// <summary>A chord as saved: when it starts, and where its first line meets the judgement line.</summary>
public sealed class ChordDocument
{
    public long TimeMs { get; init; }

    public float X { get; init; }

    public float Y { get; init; }

    public Chord ToChord() => new(TimeMs, new Vector2(X, Y));

    public static ChordDocument From(in Chord chord) => new()
    {
        TimeMs = chord.TimeMs,
        X = chord.Anchor.X,
        Y = chord.Anchor.Y,
    };
}

/// <summary>A pad as saved: its centre, the upward speed it launches at, and when it is in the level.</summary>
public sealed class PadDocument
{
    public float X { get; init; }

    public float Y { get; init; }

    public float Speed { get; init; }

    /// <summary>A timed pad's time, ms; -1 fires on touch.</summary>
    public long TimeMs { get; init; } = -1;

    /// <summary>When it is in the level, ms (<see cref="Playfields.SongSpans"/>).</summary>
    public long FromMs { get; init; } = long.MinValue;

    public long ToMs { get; init; } = long.MaxValue;

    public Pad ToPad() => new(new Vector2(X, Y), Speed, TimeMs) { FromMs = FromMs, ToMs = ToMs };

    public static PadDocument From(in Pad pad) => new()
    {
        X = pad.Position.X,
        Y = pad.Position.Y,
        Speed = pad.Speed,
        TimeMs = pad.TimeMs,
        FromMs = pad.FromMs,
        ToMs = pad.ToMs,
    };
}

/// <summary>An updraft as saved: its emitter's centre and its hover height.</summary>
public sealed class DraftDocument
{
    public float X { get; init; }

    public float Y { get; init; }

    public float Height { get; init; }

    public Draft ToDraft() => new(new Vector2(X, Y), Height);

    public static DraftDocument From(in Draft draft) => new()
    {
        X = draft.Position.X,
        Y = draft.Position.Y,
        Height = draft.Height,
    };
}

/// <summary>A dash ender as saved: its centre and when it is in the level.</summary>
public sealed class DashStopDocument
{
    public float X { get; init; }

    public float Y { get; init; }

    public long FromMs { get; init; } = long.MinValue;

    public long ToMs { get; init; } = long.MaxValue;

    public DashStop ToDashStop() => new(new Vector2(X, Y)) { FromMs = FromMs, ToMs = ToMs };

    public static DashStopDocument From(in DashStop stop) =>
        new() { X = stop.Position.X, Y = stop.Position.Y, FromMs = stop.FromMs, ToMs = stop.ToMs };
}

/// <summary>A teleporter as saved: its entry and exit, and when it is in the level.</summary>
public sealed class TeleporterDocument
{
    public float X { get; init; }

    public float Y { get; init; }

    public float ExitX { get; init; }

    public float ExitY { get; init; }

    public long FromMs { get; init; } = long.MinValue;

    public long ToMs { get; init; } = long.MaxValue;

    public Teleporter ToTeleporter() => new(new Vector2(X, Y), new Vector2(ExitX, ExitY)) { FromMs = FromMs, ToMs = ToMs };

    public static TeleporterDocument From(in Teleporter teleporter) => new()
    {
        X = teleporter.Entry.X,
        Y = teleporter.Entry.Y,
        ExitX = teleporter.Exit.X,
        ExitY = teleporter.Exit.Y,
        FromMs = teleporter.FromMs,
        ToMs = teleporter.ToMs,
    };
}

/// <summary>A saw as saved: its centre.</summary>
public sealed class SawDocument
{
    public float X { get; init; }

    public float Y { get; init; }

    public Saw ToSaw() => new(new Vector2(X, Y));

    public static SawDocument From(in Saw saw) => new() { X = saw.Position.X, Y = saw.Position.Y };
}

/// <summary>A grid cell as saved, for a block or a spike: its top-left corner and size.</summary>
public sealed class CellDocument
{
    public float X { get; init; }

    public float Y { get; init; }

    public float Width { get; init; }

    public float Height { get; init; }

    public Block ToBlock() => new(new Vector2(X, Y), new Vector2(Width, Height));

    public Spike ToSpike() => new(new Vector2(X, Y), new Vector2(Width, Height));

    public static CellDocument From(Vector2 position, Vector2 size) => new() { X = position.X, Y = position.Y, Width = size.X, Height = size.Y };
}

/// <summary>A note as saved: an action note at its time and place.</summary>
public sealed class NoteDocument
{
    public long TimeMs { get; init; }

    public float X { get; init; }

    public float Y { get; init; }

    /// <summary>The action key the note asks for.</summary>
    public KeybindAction Target { get; set; } = KeybindAction.Action1;

    public NoteKind Kind { get; init; } = NoteKind.Tap;

    /// <summary>An orb's tail, ms.</summary>
    public long EndMs { get; set; }

    /// <summary>An orb's height path (<see cref="Note.Path"/>).</summary>
    public OrbKey[]? Path { get; set; }

    /// <summary>An entrance's onset.</summary>
    public EntranceExit Exit { get; set; }

    /// <summary>Whether this note carries an orb's tail and path: an orb, or an entrance that comes out on one.</summary>
    public bool HasOrb => Kind == NoteKind.Orb || (Kind == NoteKind.Entrance && Exit == EntranceExit.Orb);

    /// <summary>The note component this document makes.</summary>
    public Note ToNote() => new(TimeMs, new Vector2(X, Y), Target, Kind)
    {
        EndMs = HasOrb || Kind == NoteKind.Tap ? Math.Max(EndMs, TimeMs) : TimeMs,
        Path = Path,
        Exit = Exit,
    };

    /// <summary>The document a note component saves as.</summary>
    public static NoteDocument From(in Note note) => new()
    {
        TimeMs = note.TimeMs,
        X = note.Position.X,
        Y = note.Position.Y,
        Target = note.Target,
        Kind = note.Kind,
        EndMs = note.EndMs,
        Path = note.Path,
        Exit = note.Exit,
    };
}
