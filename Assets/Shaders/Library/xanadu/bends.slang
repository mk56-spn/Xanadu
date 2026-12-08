// xanadu.bends: the usual corner moves for `deform`, in the plane (wave, curl, twist, sway,
// squash, shake…). They need no mesh: a quad cut into cells ([Grid] on deform) is enough.
module bends;
import xanadu.math;
import xanadu.pixel;
import xanadu.colour;
import xanadu.space;
import xanadu.looks;

// ---- Bending in 2D: what deform does most -----------------------------------------------

/// The usual corner moves for `deform`, in the plane: each changes a corner where it lands
/// (the verb) or gives a moved copy (the participle), measured from the quad as it was at rest,
/// so they stack in any order. They need corners inside the quad to bend it (`[Grid]` on
/// deform); on four corners only squash, shake and tilt show.
///
///     ItemVertex deform(ItemVertex v)
///     {
///         v.wave(12, 200, time);                    // a flag
///         v.squash(0.15 * beats.pulse());           // a thump on every beat
///         return v;
///     }
public extension ItemVertex
{
    /// Moves the corner to where world point `p` lands through `camera`, and gives it p's depth
    /// so the nearest part of a surface wins where it overlaps itself: a hand-built deform's
    /// last step (`v.place(shaped(v.uv), camera()); return v;`).
    [mutating] public void place(float3 p, Camera camera)
    {
        position = rest.position + camera.projected(p);
        depth = camera.screenDepth(p);
    }

    /// A copy moved to where `p` lands through `camera`, with its depth.
    public ItemVertex placed(float3 p, Camera camera) { ItemVertex r = this; r.place(p, camera); return r; }

    /// This corner's place on the quad at rest, from its middle, in pixels.
    public property float2 fromMiddle => position - rest.position;

    /// Waves it up and down: `amplitude` px, a wave every `wavelength` px across, moving with `phase` (pass time).
    [mutating] public void wave(float amplitude, float wavelength, float phase = 0.0)
    {
        position.y += sin((fromMiddle.x / max(wavelength, 1e-3) - phase) * TAU) * amplitude;
    }

    /// A copy waved up and down.
    public ItemVertex waved(float amplitude, float wavelength, float phase = 0.0) { ItemVertex r = this; r.wave(amplitude, wavelength, phase); return r; }

    /// Twists it round the quad's middle: the rim turns by `angle` radians, the middle stays (a whirlpool).
    [mutating] public void twist(float angle)
    {
        float2 d = fromMiddle;
        float reach = length(rest.size) * 0.5;
        position = rest.position + rotate(d, angle * saturate(length(d) / max(reach, 1e-3)));
    }

    /// A copy twisted round the middle.
    public ItemVertex twisted(float angle) { ItemVertex r = this; r.twist(angle); return r; }

    /// Swells it out round `centre` (px from the middle) within `radius`: `strength` 1 pushes
    /// corners there half way out, negative pinches them in (a lens, a bump).
    [mutating] public void bulge(float2 centre, float radius, float strength)
    {
        float2 d = fromMiddle - centre;
        float k = 1.0 - saturate(length(d) / max(radius, 1e-3));
        position += d * k * k * strength * 0.5;
    }

    /// A copy swollen round `centre`.
    public ItemVertex bulged(float2 centre, float radius, float strength) { ItemVertex r = this; r.bulge(centre, radius, strength); return r; }

    /// Squashes it from the bottom, keeping its area: `amount` 0.2 is a fifth shorter and wider;
    /// negative stretches it tall. Cartoon squash and stretch.
    [mutating] public void squash(float amount)
    {
        float2 d = fromMiddle;
        float tall = 1.0 - amount;
        float bottom = rest.size.y * 0.5;
        position = rest.position + float2(d.x / max(tall, 0.05), (d.y - bottom) * tall + bottom);
    }

    /// A copy squashed from the bottom.
    public ItemVertex squashed(float amount) { ItemVertex r = this; r.squash(amount); return r; }

    /// Leans it over from the bottom like grass in wind: the top moves `amount` px sideways,
    /// on a curve so it bends rather than shears.
    [mutating] public void sway(float amount)
    {
        float up = saturate(0.5 - fromMiddle.y / max(rest.size.y, 1e-3));   // 0 at the bottom, 1 at the top
        position.x += amount * up * up;
    }

    /// A copy leaned over from the bottom.
    public ItemVertex swayed(float amount) { ItemVertex r = this; r.sway(amount); return r; }

    /// Bends a rooted stalk or blade in wind (`looks.wind`), curving sideways by `up^2` and dipping down by `up^3 * dip`
    /// where `up = 1 - saturate(uv.y)` (0 at root, 1 at tip).
    [mutating] public void windBend(float seed, float speed, float gust, float strength, float unit, float dip = 0.3)
    {
        float up = 1.0 - saturate(uv.y);
        float bend = looks.wind(position, seed, speed, gust) * strength * unit;
        position.x += bend * up * up;
        position.y += abs(bend) * up * up * up * dip;
    }

    /// Shakes it: every corner jumps together by up to `amount` px, `rate` times a second.
    [mutating] public void shake(float amount, float rate = 30.0)
    {
        float tick = floor(time * rate);
        position += (random2(float2(tick, 7.0)) - 0.5) * 2.0 * amount;
    }

    /// A copy shaken.
    public ItemVertex shaken(float amount, float rate = 30.0) { ItemVertex r = this; r.shake(amount, rate); return r; }

    /// Jitters it: each corner jumps on its own by up to `amount` px, `rate` times a second
    /// (shared corners stay joined): a nervous, hand-drawn boil.
    [mutating] public void jitter(float amount, float rate = 12.0)
    {
        float tick = floor(time * rate);
        position += (random2(float2(float(index), tick)) - 0.5) * 2.0 * amount;
    }

    /// A copy jittered.
    public ItemVertex jittered(float amount, float rate = 12.0) { ItemVertex r = this; r.jitter(amount, rate); return r; }

    /// Tilts it in 3D round its upright middle line by `angle` radians, through a camera `distance`
    /// px away (a card turning, a door opening): works on its four corners alone.
    [mutating] public void tilt(float angle, float distance = 900.0)
    {
        float2 d = fromMiddle;
        float3 p = rotate3(float3(d, 0.0), float3(0.0, angle, 0.0));
        position = rest.position + Camera(distance).projected(p);
        depth = p.z;
    }

    /// A copy tilted round its upright middle line.
    public ItemVertex tilted(float angle, float distance = 900.0) { ItemVertex r = this; r.tilt(angle, distance); return r; }

    /// Curls it up from its bottom right corner like a page being turned, `progress` 0 flat to 1
    /// turned right over, round a roll `radius` px thick.
    [mutating] public void curl(float progress, float radius = 40.0)
    {
        float2 d = fromMiddle;
        float2 corner = rest.size * 0.5;
        // The fold line runs across the diagonal, sweeping from the corner to past the far one.
        float2 across = normalize(float2(1.0, 0.6));
        float reach = dot(corner, across) * 2.0 + PI * radius;
        float fold = dot(corner, across) - progress * reach;
        float past = dot(d, across) - fold;
        if (past <= 0.0)
            return;
        // Wrapped round a cylinder of `radius`, then flat back over once it's gone half round.
        float a = past / max(radius, 1e-3);
        float3 bent = a < PI ? float3(sin(a) * radius, 0.0, -(1.0 - cos(a)) * radius)
                             : float3(-(past - PI * radius), 0.0, -2.0 * radius);
        float2 along = float2(-across.y, across.x);
        float2 flat = (fold + bent.x) * across + dot(d, along) * along;
        position = rest.position + Camera(900.0).projected(float3(flat, bent.z));
        depth = bent.z;
    }

    /// A copy curled like a page.
    public ItemVertex curled(float progress, float radius = 40.0) { ItemVertex r = this; r.curl(progress, radius); return r; }
}
