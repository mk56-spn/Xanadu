module game.rift;
use engine.item;
import xanadu.art;

// The entrance's rift, round its middle: everything near it the drawer sets numbers for each frame, in item units
// (made screen pixels with `unit`) unless a pixel width is said. Charging or dormant: a soft glow, motes spiralling in,
// a ring imploding on the beat, the seam (two lenses), four pips counting the beats in and an arrow the way a dash exit
// goes. Released (release.y = 1): a bloom, two shockwaves, sparks flying out and the seam flung wide then snapping
// shut. The flare up and down the field is game.rift_flare.
public component Rift {
    /// Half the body's width, the seam's half height.
    float2 size = float2(30, 120);
    /// The glow's radii and alpha.
    float3 glow = float3(75, 156, 0.18);
    /// The seam: the outer lens's half width, the inner's, their alphas.
    float4 lens = float4(5, 2.4, 0.35, 0.85);
    /// The imploding ring: radius, width (pixels), alpha.
    float3 ring = float3(0, 2, 0);
    /// The motes: their phase (song ms over one trip), how far out they start, their alpha scale, shown (0 or 1).
    float4 motes = float4(0, 312, 0.35, 0);
    /// The pips: beats left to the release, shown (0 or 1), the pip spacing and radius.
    float4 pips = float4(4, 0, 22, 6);
    /// The dash exit's arrow: its way (x, y), its alpha, shown (0 or 1).
    float4 exit = float4(0, 0, 0, 0);
    /// The release: how far through it (0..1), released (0 or 1).
    float2 release = float2(0, 0);
    /// The rift's colour: the entrance's blue, a teleporter's red. Motes, seam and bloom are it washed towards white.
    float4 hue = float4(0.4, 0.65, 1, 1);
}

public const int RiftMotes = 18;
public const int RiftSparks = 12;

/// The rift's shape: an upright lens, pointed top and bottom, widest at its
/// middle (half width `halfWidth`, half height `halfHeight`). Roughly a distance.
struct Seam : IShape
{
    Placement placement = Placement();
    float halfWidth = 0;
    float halfHeight = 0;

    __init(float halfWidth, float halfHeight) { this.halfWidth = halfWidth; this.halfHeight = halfHeight; }

    float local(float2 p)
    {
        if (abs(p.y) >= halfHeight)
            return max(abs(p.y) - halfHeight, abs(p.x));
        float along = (p.y + halfHeight) / (2 * halfHeight);
        return abs(p.x) - halfWidth * pow(max(sin(PI * along), 0), 0.7);
    }
}

system rift_look
    each fragment px of entity e (in Rift r, in Modulate m, in Unit u)
{
    ItemInput i = itemInput(px, m.colour, u.pixels);
    colour hue = r.hue;
    float bodyHalf = r.size.x * unit, halfHeight = r.size.y * unit;
    colour c = colours.transparent;

    if (r.release.y > 0.5)
    {
        float t = saturate(r.release.x);
        float fade = 1 - t;
        float quick = max(0, 1 - t * 2.5);

        // A quick bloom of light, gone well before the shockwaves are.
        c.paint(Radial(halfHeight * (1 + 1.2 * t)), hue.washed(0.78).withAlpha(0.55 * quick * quick));

        // Two shockwaves, the second a little behind.
        float wave = ease.outQuad(t);
        c.paint(Circle(halfHeight * (0.6 + 4 * wave)).stroked(2 + 8 * fade), colours.white.withAlpha(0.9 * fade));
        float late = saturate((t - 0.15) / 0.85);
        if (late > 0)
            c.paint(Circle(halfHeight * (0.5 + 2.6 * ease.outQuad(late))).stroked(2 + 4 * (1 - late)), hue.withAlpha(0.8 * (1 - late)));

        // RiftSparks: short streaks racing out all round.
        for (int k = 0; k < RiftSparks; k++)
        {
            float2 way = rotate(float2(1, 0), k * TAU / RiftSparks + 0.3 * sin(k * 2.1));
            float reach = halfHeight * (0.5 + (2.8 + 0.8 * sin(k * 1.7)) * wave);
            c.paint(Line(way * reach, way * (reach + halfHeight * 0.45 * fade), 2 * (1 + fade)), colours.white.withAlpha(fade));
        }

        // The rift flung wide as the player comes through, then snapping shut.
        float shut = saturate(t / 0.35);
        float open = bodyHalf * 1.3 * (1 - shut * shut);
        if (open > 0.3)
            c.paint(Seam(open, halfHeight * (1 + 0.2 * (1 - shut))), colours.white.withAlpha(0.95 * (1 - shut)));
    }
    else
    {
        // The glow round it.
        c.paint(Radial(r.glow.xy * unit), hue.withAlpha(r.glow.z));

        // RiftMotes spiralling into the rift.
        if (r.motes.w > 0.5)
        {
            for (int k = 0; k < RiftMotes; k++)
            {
                float trip = saw(r.motes.x + k / float(RiftMotes));
                float away = r.motes.y * unit * (1 - trip) * (1 - trip) + halfHeight * 0.08;
                float2 at = rotate(float2(1, 0), k * 2.39996 + trip * 1.6) * float2(0.75, 1) * away;
                float shown = 4 * trip * (1 - trip) * r.motes.z;
                c.paint(Circle(1.5 + 2 * trip).moved(at), hue.washed(0.6).withAlpha(shown));
            }
        }

        // A ring imploding onto the rift on the beat.
        if (r.ring.z > 0)
            c.paint(Circle(r.ring.x * unit).stroked(r.ring.y), colours.white.withAlpha(r.ring.z));

        // The seam: a wide faint lens round a bright sliver; a hairline when shut.
        c.paint(Seam(i.pixels(r.lens.x, 0.5), halfHeight * 1.05), hue.withAlpha(r.lens.z));
        c.paint(Seam(i.pixels(r.lens.y, 0.5), halfHeight), hue.washed(0.85).withAlpha(r.lens.w));

        // Four pips under it, one lighting per beat of the charge.
        if (r.pips.y > 0.5)
        {
            float left = r.pips.x;
            float radius = i.pixels(r.pips.w, 2.5);
            float2 row = float2(0, halfHeight + 26 * unit);
            for (int k = 0; k < 4; k++)
            {
                float2 place = row + float2((k - 1.5) * r.pips.z * unit, 0);
                float litFor = (4 - left) - k;
                // A lit pip swells for half a beat as it lights; an unlit one is a ring.
                if (litFor >= 0)
                    c.paint(Circle(radius * (1 + 0.6 * max(0, 1 - litFor * 2))).moved(place), colours.white.withAlpha(0.95));
                else
                    c.paint(Circle(radius).moved(place).stroked(1.5), hue.withAlpha(0.6));
            }
        }

        // The arrow the way a dash exit launches the player.
        if (r.exit.w > 0.5)
        {
            float2 way = r.exit.xy;
            float2 side = float2(-way.y, way.x) * halfHeight * 0.25;
            float2 tip = way * halfHeight * 1.9;
            float2 back = tip - way * halfHeight * 0.3;
            Polyline head = Polyline(3).added(back + side).added(tip).added(back - side);
            let arrow = Line(way * halfHeight * 0.7, tip, 3).or(head);
            c.paint(arrow, colours.white.withAlpha(0.85 * r.exit.z));
        }
    }

    // The item's colour carries its self modulate and fades.
    merge c * i.colour into e.target with blend mix;
}
