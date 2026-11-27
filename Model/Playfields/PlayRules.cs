using Xanadu.Model.Levels;

namespace Xanadu.Model.Playfields;

/// <summary>
/// The rework's fixed rules (started 2026-11-17): one fixed floor, and a
/// hovering blue body, a rect 1 wide by 2.5 tall, that follows the curve notes it hits.
/// </summary>
public static class PlayRules
{
    /// <summary>The fixed floor's depth, playfield units up from the field's bottom edge.</summary>
    public const float FloorDepth = 300f;

    /// <summary>Where the floor's top is, in playfield units.</summary>
    public static float FloorY(Ecs.Components.Playfield playfield) => playfield.Height - FloorDepth;

    /// <summary>The body's width, playfield units.</summary>
    public const float BodyWidth = 72f;

    /// <summary>The body's height: 2.5 times its width.</summary>
    public const float BodyHeight = BodyWidth * 2.5f;

    /// <summary>The body's size, playfield units: a rect 1 wide by 2.5 tall.</summary>
    public static Vector2 BodySize => new(BodyWidth, BodyHeight);

    /// <summary>
    /// Where the body starts in a level without an entrance note: the middle of
    /// the field, halfway between its top and the floor.
    /// </summary>
    public static Vector2 EntrancePosition(Ecs.Components.Playfield playfield) =>
        new(playfield.Width / 2f, FloorY(playfield) / 2f);

    /// <summary>How far the body bobs up and down while hovering, playfield units: the slightest drift.</summary>
    public const float BobHeight = 7f;

    /// <summary>One bob, up and back down, ms.</summary>
    public const double BobPeriodMs = 1800d;

    /// <summary>How far down the hover bob has the body at a song time, playfield units (negative is up); looks only, the body's place is untouched.</summary>
    public static float Bob(double songMs) =>
        BobHeight * MathF.Sin((float)(songMs / BobPeriodMs * Math.Tau));

    /// <summary>How often the body puffs thrust out of its bottom, ms.</summary>
    public const double ThrustEveryMs = 33d;

    /// <summary>
    /// How visible the body is: not there at all until the entrance releases it.
    /// A level without an entrance shows it throughout.
    /// </summary>
    public static float BodyAlpha(double songMs, double releaseMs) =>
        !double.IsNaN(releaseMs) && songMs < releaseMs ? 0f : 1f;

    /// <summary>Roughly how long the body takes to settle on a curve's exit speed, ms; the real time is the nearest beat division to it.</summary>
    public const double ExitSettleTargetMs = 150d;

    /// <summary>The beat divisions the exit settle may take (the editor's snap divisions).</summary>
    private static readonly int[] SettleDivisions = [1, 2, 3, 4, 6, 8, 12];

    /// <summary>
    /// How long the body takes to settle on a curve's exit speed after the curve
    /// ends at <paramref name="endMs"/>: the beat division there closest to
    /// <see cref="ExitSettleTargetMs"/>, so the settle stays in step with the song.
    /// </summary>
    public static double ExitSettleMs(TempoMap tempo, double endMs)
    {
        double beat = TempoMap.BeatMs(tempo.At(endMs).Bpm);
        double best = beat;
        foreach (int division in SettleDivisions)
        {
            double length = beat / division;
            if (Math.Abs(length - ExitSettleTargetMs) < Math.Abs(best - ExitSettleTargetMs))
                best = length;
        }

        return best;
    }

    /// <summary>The pull down on the body, playfield units a second squared.</summary>
    public const float Gravity = 1800f;

    /// <summary>
    /// The one sideways speed, playfield units a second: the body runs at it,
    /// and orbs cross at it. Dashes take no time at all.
    /// </summary>
    public const float CruiseSpeed = 900f;

    /// <summary>The way a direction key dashes, unit length (y points down); zero for an action key.</summary>
    public static Vector2 DashDirection(Settings.KeybindAction key) => key switch
    {
        Settings.KeybindAction.Left => new Vector2(-1f, 0f),
        Settings.KeybindAction.Right => new Vector2(1f, 0f),
        Settings.KeybindAction.Up => new Vector2(0f, -1f),
        Settings.KeybindAction.Down => new Vector2(0f, 1f),
        _ => Vector2.Zero,
    };

    /// <summary>How far the body's spear pokes, playfield units from the body's centre to its tip.</summary>
    public const float SpearReach = 250f;

    /// <summary>How far the spear's butt sticks out behind the body's centre, playfield units.</summary>
    public const float SpearBack = 100f;

    /// <summary>
    /// The way an action key pokes the spear, unit length (y points down),
    /// laid out like the keys: the left one up and to the left, the middle one
    /// straight up, the right one up and to the right. Zero for a direction key.
    /// </summary>
    public static Vector2 SpearWay(Settings.KeybindAction key) => key switch
    {
        Settings.KeybindAction.Action1 => Vector2.Normalize(new Vector2(-1f, -1f)),
        Settings.KeybindAction.Action2 => new Vector2(0f, -1f),
        Settings.KeybindAction.Action3 => Vector2.Normalize(new Vector2(1f, -1f)),
        _ => Vector2.Zero,
    };

    /// <summary>The share of a poke's life spent shooting out to full reach; the rest pulls it back. A held poke stays at full reach.</summary>
    public const float SpearOutShare = 0.3f;

    /// <summary>How far the ranger's mid strike (<see cref="Ecs.Components.Pierce"/>) reaches, playfield units from the body's centre.</summary>
    public const float MidReach = 425f;

    /// <summary>How far the ranger's far strike (<see cref="Ecs.Components.Bolt"/>) reaches: inside half the view's height, so it lands on screen.</summary>
    public const float FarReach = 600f;

    /// <summary>
    /// How far the ranger strikes on an action key: the left key near (the
    /// spear), the right key mid, Space far. The key picks only the distance: a
    /// ranger's tap sits anywhere on the circle that far round the body, and
    /// the strike flies at it (<see cref="RangeWay"/>).
    /// </summary>
    public static float RangeReach(Settings.KeybindAction key) => key switch
    {
        Settings.KeybindAction.Action1 => SpearReach,
        Settings.KeybindAction.Action3 => MidReach,
        Settings.KeybindAction.Action2 => FarReach,
        _ => 0f,
    };

    /// <summary>The way the ranger strikes from <paramref name="body"/> at a tap at <paramref name="target"/>, unit length; straight up with nothing struck.</summary>
    public static Vector2 RangeWay(Vector2 body, Vector2? target) =>
        target is { } at && Vector2.DistanceSquared(at, body) > 1f ? Vector2.Normalize(at - body) : new Vector2(0f, -1f);

    /// <summary>How far <paramref name="fighter"/> strikes on an action key, playfield units.</summary>
    public static float StrikeReach(Fighter fighter, Settings.KeybindAction key) =>
        fighter == Fighter.Lancer ? SpearReach : RangeReach(key);


    /// <summary>The body's motion as it pops out of the entrance: heading right at <see cref="CruiseSpeed"/>.</summary>
    public static Vector2 SpawnVelocity => new(CruiseSpeed, 0f);
}
