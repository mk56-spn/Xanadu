module engine.rich.pose;
use engine.rich.rich;
use engine.rich.effects;
use engine.rich.kinetic;

// A glyph's pose: where its effects put each point of its own space (pixels from its pen on the baseline, y down) in
// the text's flat space (target pixels, before a path bends it or a tilt turns it): flat = rows · l + t. Everything
// that moves a glyph is affine (wave, shake, tornado, pulse, swing, bounce, spin, italic and skew, a [rotate] span,
// the pop, drop and jelly reveals, the beat's kick and thump), so one map holds it all: rich_corners places a quad's
// corners with it, and a fragment that only knows a flat point (a bent text, path.xs) undoes it to find the glyph's
// own space.

/// Seconds a glyph takes to show once revealed.
public const float RichRevealTime = 0.28;

float richOutBack(float k) { float m = k - 1.0; return 1.0 + 2.70158 * m * m * m + 1.70158 * m * m; }

/// flat = float2(dot(r0, l), dot(r1, l)) + t.
public struct RichPose {
    float2 r0;
    float2 r1;
    float2 t;
};

float2 richPosed(RichPose p, float2 l) { return float2(dot(p.r0, l), dot(p.r1, l)) + p.t; }

/// The glyph's own point that its pose puts at flat point `f` (far away when the pose has squashed it flat).
float2 richUnposed(RichPose p, float2 f)
{
    float2 v = f - p.t;
    float det = p.r0.x * p.r1.y - p.r0.y * p.r1.x;
    if (abs(det) < 1e-8) return float2(1e9, 1e9);
    return float2(p.r1.y * v.x - p.r0.y * v.y, p.r0.x * v.y - p.r1.x * v.x) / det;
}

/// `a` after `b`: the rows of a · b.
RichPose richPoseRows(float2 a0, float2 a1, RichPose b)
{
    RichPose p;
    p.r0 = a0.x * b.r0 + a0.y * b.r1;
    p.r1 = a1.x * b.r0 + a1.y * b.r1;
    p.t = float2(dot(a0, b.t), dot(a1, b.t));
    return p;
}

/// A glyph's pose `reveal` seconds after it showed. A background (`still`) only rides the beat's thump; ink, shadow
/// and glow take every effect. `beat`, `b`, `sung` and `k` are the text's RichBeat and RichSung when it has them, `box`
/// its DrawRect.
RichPose richPose(RichGlyph g, float reveal, bool still, bool beat, RichBeat b, bool sung, RichSung k, float4 box)
{
    RichPose p;
    p.r0 = float2(1.0, 0.0);
    p.r1 = float2(0.0, 1.0);
    p.t = g.at;
    if (!still) {
        float2 pivot = float2(g.advance * 0.5, -g.size * 0.32);
        uint mode = (g.flags >> RichRevealShift) & RichRevealMask;
        // jelly squashes about the foot of the glyph's middle, then italic and skew lean it about a line under the baseline
        float2 j = mode == 6u ? richJelly(reveal - RichJellyFall) : float2(1.0, 1.0);
        float lean = ((g.flags & RichItalic) != 0u ? 0.21 : 0.0) + g.shape.y;
        RichPose d;
        d.r0 = float2(j.x, -lean * j.y);
        d.r1 = float2(0.0, j.y);
        d.t = float2(g.advance * 0.5 * (1.0 - j.x) - pivot.x - lean * g.size * 0.1, -pivot.y);

        float idx = float(g.index);
        float amp = g.motion.x, freq = g.motion.y;
        float scale = 1.0, angle = 0.0;
        float2 move = float2(0.0, 0.0);
        uint f = g.flags;
        if ((f & RichWave) != 0u) move.y += sin(time * freq * 2.0 + idx * 0.55) * amp;
        if ((f & RichShake) != 0u) {
            uint tick = uint(time * 24.0);
            move += (float2(richHash(g.index, tick), richHash(g.index + 911u, tick)) - 0.5) * 2.0 * amp;
        }
        if ((f & RichTornado) != 0u) {
            float a = time * freq * 2.0 + idx * 0.6;
            move += float2(cos(a), sin(a)) * amp;
        }
        if ((f & RichPulse) != 0u) scale *= 1.0 + 0.16 * (0.5 + 0.5 * sin(time * freq * 2.0));
        if ((f & RichSwing) != 0u) angle += sin(time * freq * 1.5 + idx * 0.45) * 0.3;
        if ((f & RichBounce) != 0u) move.y -= abs(sin(time * freq * 1.5 + idx * 0.35)) * amp * 1.8;
        if ((f & RichSpin) != 0u) angle += time * freq * 1.2 + idx * 0.4;

        float k01 = saturate(reveal / RichRevealTime);
        if (mode == 0u) { scale *= richOutBack(k01); angle += (1.0 - k01) * 0.6; }
        else if (mode == 1u) move.y -= (1.0 - k01) * (1.0 - k01) * g.size * 0.9;
        else if (mode == 6u) { float fall = 1.0 - saturate(reveal / RichJellyFall); move.y -= fall * fall * g.size * 0.7; }
        if (beat || sung) richKineticMove(beat, b, sung, k, g.index, reveal, scale, move);

        float cs = cos(angle) * scale, sn = sin(angle) * scale;
        p = richPoseRows(float2(cs, -sn), float2(sn, cs), d);
        p.t += g.at + pivot + move;
        if (g.shape.x != 0.0) {
            // a [rotate] span turns as one piece about its middle
            float2 middle = float2(g.at.x - g.shape.z, g.at.y - g.size * 0.32);
            float rc = cos(g.shape.x), rsn = sin(g.shape.x);
            p.t -= middle;
            p = richPoseRows(float2(rc, -rsn), float2(rsn, rc), p);
            p.t += middle;
        }
    }
    if (beat) {
        // the whole text's thump about its box's middle
        float2 middle = box.xy + box.zw * 0.5;
        float grow = 1.0 + b.thump * richKick(b, 0u);
        p.r0 *= grow;
        p.r1 *= grow;
        p.t = middle + (p.t - middle) * grow;
    }
    return p;
}

/// A glyph's background box in its own space (lo, hi): the line's height under its advance, a highlighter's rounded
/// ends past it, and room for the [cursor] caret when it stands after this glyph (`caret`).
float4 richBackBox(RichGlyph g, bool caret)
{
    float2 lo = float2(0.0, g.lineTop - g.at.y);
    float2 hi = float2(g.advance, g.lineTop + g.lineHeight - g.at.y);
    if ((g.fx & RichFxMark) != 0u) {
        if ((g.fx & RichFxStart) != 0u) lo.x -= g.size * 0.4;
        if ((g.fx & RichFxEnd) != 0u) hi.x += g.size * 0.4;
    }
    if (caret) hi.x += g.size * 0.2;
    return float4(lo, hi);
}
