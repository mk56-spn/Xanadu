using Xanadu.Core.Theme;
using Xanadu.Model.Ecs.Components;
using Xanadu.Model.Settings;
using Xanadu.Ui.Systems.Canvas;

namespace Xanadu.Model.Playfields;

/// <summary>The playfield's colours: what a note, a bar or a piece of terrain is coloured, for whoever draws it or matches it.</summary>
public static class PlayfieldColors
{
    public static readonly Color PlayBackground = Palette.DeepBlue;
    public static readonly Color PlayfieldBackground = new(0f, 0f, 0f);
    public static readonly Color BorderColor = Palette.BorderStrong;
    public static readonly Color GridColor = CanvasGrid.LineColor;
    public static readonly Color AxisColor = CanvasGrid.AxisColor;
    public static readonly Color AccentColor = Palette.Accent;
    public static readonly Color DimTextColor = Palette.TextDim;
    public static readonly Color SelectedNoteColor = new(1f, 0.9f, 0.3f);
    public static readonly Color PlayerColor = Palette.Text;
    public static readonly Color NeutralColor = Palette.TextBright;
    public static readonly Color GuideColor = Palette.Text;
    public static readonly Color FrameColor = Palette.SurfaceAlt;

    /// <summary>The dark rim of the editor's handles, which are not part of any block.</summary>
    public static readonly Color HandleEdge = Palette.BorderStrong;


    /// <summary>The curve rework's fixed floor and its top edge.</summary>
    public static readonly Color FloorColor = Palette.SurfaceAlt;
    public static readonly Color FloorEdgeColor = Palette.BorderStrong;

    /// <summary>The rework's hovering body: blue, with a brighter edge.</summary>
    public static readonly Color BodyFill = Palette.PrimarySoft;
    public static readonly Color BodyEdge = Palette.Primary;

    /// <summary>The colour of wall notes.</summary>
    public static readonly Color WallNoteColor = new(0.55f, 0.95f, 0.85f);

    /// <summary>The timing bar's strip, a missed note on it, and the edge round each note on it.</summary>
    public static readonly Color TimingBarFill = new(0.05f, 0.06f, 0.09f, 0.85f);
    public static readonly Color TimingBarMissed = new(0.4f, 0.4f, 0.5f, 0.6f);
    public static readonly Color TimingBarEdge = new(0f, 0f, 0f, 0.6f);

    /// <summary>The timing bar's mark, its dashes and its orbs: muted, so the bar sits back from the field.</summary>
    public static readonly Color TimingBarMark = new(0.62f, 0.64f, 0.68f);
    public static readonly Color TimingBarDash = new(0.52f, 0.56f, 0.64f);
    public static readonly Color TimingBarOrb = new(0.70f, 0.60f, 0.40f);

    /// <summary>Every action key's colour: one muted forest green, since where a tap sits tells the key, not its colour.</summary>
    public static readonly Color ActionColor = new(0.33f, 0.47f, 0.35f);

    /// <summary>A note's colour: its key's (the ranger's are its bands', <see cref="RangeColor"/>), or the neutral colour for a dash, which any direction key hits.</summary>
    public static Color ColorFor(Note note, Fighter fighter = Fighter.Lancer) =>
        note.IsOrb ? OrbColor : note.IsDash || note.IsEntrance ? NeutralColor
        : fighter == Fighter.Ranger ? RangeColor(note.Target) : ColorFor(note.Target);

    /// <summary>An updraft: pale sky blue, air.</summary>
    public static readonly Color DraftColor = new(0.55f, 0.88f, 1f);

    /// <summary>Dash enders: a muted amber, warm apart from the cool items, so a dash's end reads at a glance.</summary>
    public static readonly Color DashStopColor = new(0.85f, 0.62f, 0.42f);

    /// <summary>A teleporter's rifts: red, the entrance rift's look in another colour.</summary>
    public static readonly Color TeleporterColor = new(0.9f, 0.22f, 0.2f);

    /// <summary>A pad: a muted rose.</summary>
    public static readonly Color PadColor = new(0.82f, 0.5f, 0.68f);

    /// <summary>A block: a cool slate, quiet so what sits on and round it reads first.</summary>
    public static readonly Color BlockColor = new(0.52f, 0.6f, 0.74f);

    /// <summary>A saw: a muted red, danger without shouting.</summary>
    public static readonly Color SawColor = new(0.85f, 0.38f, 0.34f);

    /// <summary>An orb hold: warm gold, apart from every key's colour.</summary>
    public static readonly Color OrbColor = new(1f, 0.82f, 0.35f);

    /// <summary>The ranger's mid strike and its taps: muted violet, a lance of light, apart from the sage of near.</summary>
    public static readonly Color PierceColor = new(0.5f, 0.4f, 0.68f);

    /// <summary>The ranger's far strike and its taps: muted teal, a bolt.</summary>
    public static readonly Color BoltColor = new(0.3f, 0.56f, 0.66f);

    /// <summary>The colour of a ranger's action key: near is the spear's colour, mid <see cref="PierceColor"/>, far <see cref="BoltColor"/>.</summary>
    public static Color RangeColor(KeybindAction action) => action switch
    {
        KeybindAction.Action3 => PierceColor,
        KeybindAction.Action2 => BoltColor,
        _ => ColorFor(action),
    };

    /// <summary>The colour of an action key's notes; direction keys get the neutral colour.</summary>
    public static Color ColorFor(KeybindAction action) =>
        KeybindActions.IsDirection(action) ? NeutralColor : ActionColor;
}
