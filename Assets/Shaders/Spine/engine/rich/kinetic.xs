module engine.rich.kinetic;
use engine.rich.rich;

// Kinetic type: rich text that moves with the music and stands off the page. Each is an optional component on a rich
// text entity, read by rich_corners and rich_look (draw.xs):
//
//   RichBeat     a beat clock (bpm, and the song's seconds if the game sets them): every glyph kicks on the beat
//                (pop: scale about its middle, hop: a jump), the whole text thumps about its box's middle, and a
//                stagger makes the kick ripple along the line. The bar's first beat kicks harder.
//   RichSung     karaoke: every glyph shows from the start, and the typewriter's timing ([speed], [wait]) becomes
//                the time each is sung: its fill sweeps across it in `sung` colour, with a bright front, and it hops.
//   RichTilt     the text as a card in perspective: pitched and turned about a pivot, swaying, seen from `focal`.
//   RichExtrude  solid depth under every glyph: its shape repeated back along `depth`, shaded near to far.

/// The beat the text moves to. `clock` < 0 reads the engine's `time`; a game sets it to the song's seconds each
/// frame instead, so the text keeps to the music through pauses and seeks.
public component RichBeat {
    float bpm = 120.0;
    float start = 0.0;      // the clock's seconds at beat 0
    float pop = 0.0;        // a glyph's scale added on its kick, about its middle
    float hop = 0.0;        // pixels a glyph jumps on its kick
    float thump = 0.0;      // the whole text's scale added on the kick, about its box's middle
    float stagger = 0.0;    // beats one glyph's kick lags the one before it
    float decay = 6.0;      // how fast a kick dies, a beat
    float clock = -1.0;     // seconds of the song (< 0: the engine's time)
    uint bar = 4u;          // beats a bar: its first kicks half again as hard
}

/// Karaoke: the colour a sung part fills with, the front's glow, seconds the fill takes to cross one glyph (best
/// near 1 / the typing speed, so the fill runs on without steps) and pixels a glyph hops as it is sung.
public component RichSung {
    float4 colour = float4(1.0, 0.85, 0.3, 1.0);
    float4 front = float4(1.0, 1.0, 1.0, 0.9);
    float sweep = 0.1;
    float hop = 8.0;
}

/// The text as a card in 3D: pitch (about x, top away for +) and yaw (about y, right away for +), radians; the sway
/// added to each (amplitude, radians) at `rate` turns a second; the eye's distance (pixels); the point it turns
/// about (target pixels; (0, 0): its box's middle).
public component RichTilt {
    float2 angle;
    float2 sway;
    float rate = 0.25;
    float focal = 1400.0;
    float2 pivot;
}

/// Solid depth: the glyph's shape drawn again back along `depth` (pixels, in the glyph's own space, so it turns
/// with the glyph), `steps` times, from `near` at the face to `far` at the back.
public component RichExtrude {
    float2 depth = float2(4.0, 10.0);
    float4 near = float4(0.45, 0.16, 0.55, 1.0);
    float4 far = float4(0.08, 0.03, 0.14, 1.0);
    uint steps = 14u;
}

/// A glyph's kick on the beat, 0..1.5: sharp on its beat, dying over it, the bar's first beat half again.
float richKick(RichBeat b, uint index)
{
    float clock = b.clock >= 0.0 ? b.clock : time;
    float beat = (clock - b.start) * b.bpm / 60.0 - float(index) * b.stagger;
    if (beat < 0.0) return 0.0;
    float whole = floor(beat);
    float strength = (b.bar > 0u && uint(whole) % b.bar == 0u) ? 1.5 : 1.0;
    return exp(-frac(beat) * b.decay) * strength;
}

/// The beat's and the song's motion of a glyph, added to the effects' own (rich_corners).
void richKineticMove(bool beat, RichBeat b, bool sung, RichSung k, uint index, float reveal, inout float scale, inout float2 move)
{
    if (beat) {
        float kick = richKick(b, index);
        scale *= 1.0 + b.pop * kick;
        move.y -= b.hop * kick;
    }
    if (sung && reveal >= 0.0) move.y -= k.hop * sin(3.14159265 * saturate(reveal / 0.3));
}

/// The whole text's thump: `spot` scaled about the middle of its box.
float2 richThump(RichBeat b, float4 box, float2 spot)
{
    float2 middle = box.xy + box.zw * 0.5;
    return middle + (spot - middle) * (1.0 + b.thump * richKick(b, 0u));
}

/// `spot` (target pixels) on the tilted card, seen in perspective.
float2 richTiltPlace(RichTilt t, float4 box, float2 spot)
{
    float2 pivot = any(t.pivot != float2(0.0, 0.0)) ? t.pivot : box.xy + box.zw * 0.5;
    float phase = 6.2831853 * t.rate * time;
    float2 ang = t.angle + t.sway * float2(sin(phase), sin(phase * 0.77 + 1.3));
    float3 p = float3(spot - pivot, 0.0);
    float cy = cos(ang.y), sy = sin(ang.y);
    p = float3(p.x * cy + p.z * sy, p.y, -p.x * sy + p.z * cy);
    float cx = cos(ang.x), sx = sin(ang.x);
    p = float3(p.x, p.y * cx - p.z * sx, p.y * sx + p.z * cx);
    float f = max(t.focal, 1.0);
    return pivot + p.xy * f / max(f - p.z, 1.0);
}

/// A sung glyph's fill at `x` (pixels from its pen), `reveal` seconds after it is sung (< 0: not yet): the unsung colour, the sung one behind the front, a bright front.
float4 richSungFill(RichSung k, RichGlyph g, float reveal, float x, float4 fill)
{
    if (reveal < 0.0) return fill;
    float t = saturate(reveal / max(k.sweep, 1e-3));
    float front = t >= 1.0 ? 1e6 : t * g.advance;
    float done = saturate(front - x + 0.5);
    float4 c = lerp(fill, k.colour, done);
    float glow = t < 1.0 ? exp(-pow((x - front) / 5.0, 2.0)) * k.front.a : 0.0;
    c.rgb = lerp(c.rgb, k.front.rgb, glow);
    return c;
}
