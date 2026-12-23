module engine.rich.pose;
using engine.rich.glyphs;
using engine.rich.effects;
using engine.rich.dispatch;

// A glyph's pose: where built-in italic, its Letter effects and its reveal put each point of its own space in flat
// target space: flat = rows · l + t.

public const uint PopEffectId = 0x51335FD0u;

public struct RichPose {
    float2 r0;
    float2 r1;
    float2 t;
    float alpha;
};

public float2 richPosed(RichPose p, float2 l) { return float2(dot(p.r0, l), dot(p.r1, l)) + p.t; }

public float2 richUnposed(RichPose p, float2 f)
{
    float2 v = f - p.t;
    float det = p.r0.x * p.r1.y - p.r0.y * p.r1.x;
    if (abs(det) < 1e-8) return float2(1e9, 1e9);
    return float2(p.r1.y * v.x - p.r0.y * v.y, p.r0.x * v.y - p.r1.x * v.x) / det;
}

RichPose richPoseRows(float2 a0, float2 a1, RichPose b)
{
    RichPose p;
    p.r0 = a0.x * b.r0 + a0.y * b.r1;
    p.r1 = a1.x * b.r0 + a1.y * b.r1;
    p.t = float2(dot(a0, b.t), dot(a1, b.t));
    p.alpha = b.alpha;
    return p;
}

public RichPose richPose(RichGlyph g, RichSpan sp, uint effectBase, uint index, uint count, float reveal, bool still, float4 box)
{
    RichPose p;
    p.r0 = float2(1.0, 0.0);
    p.r1 = float2(0.0, 1.0);
    p.t = g.at;
    p.alpha = 1.0;
    if (still) return p;

    float adv = glyphAdvance(g);
    float2 pivot = float2(adv * 0.5, -sp.size * 0.32);

    Letter l = {};
    l.move = float2(0.0, 0.0);
    l.stretch = float2(1.0, 1.0);
    l.turn = 0.0;
    l.lean = (sp.flags & RichItalic) != 0u ? 0.21 : 0.0;
    l.at = g.at;
    l.middle = sp.middle;
    l.index = index;
    l.count = count;
    l.size = sp.size;
    l.advance = adv;
    l.age = reveal;
    l.reveal = saturate(reveal / RichRevealTime);
    l.alpha = 1.0;
    l.box = box;

    uint fxCount = spanEffectCount(sp);
    uint fxStart = effectBase + spanEffectOffset(sp);
    for (uint k = 0u; k < fxCount; k++) {
        RichEffect fx = richEffects[fxStart + k];
        _richApplyLetter(fx.id, l, 1.0, fx.args);
    }

    // Apply reveal effect with amount = 1 when starting to show, 0 once settled.
    uint revId = sp.reveal != 0u ? sp.reveal : PopEffectId;
    float revAmount = 1.0 - saturate(reveal / RichRevealTime);
    if (revAmount > 0.0) {
        uint noArgs[6] = { 0u, 0u, 0u, 0u, 0u, 0u };
        _richApplyLetter(revId, l, revAmount, noArgs);
    }

    RichPose d;
    d.r0 = float2(l.stretch.x, -l.lean * l.stretch.y);
    d.r1 = float2(0.0, l.stretch.y);
    d.t = float2(adv * 0.5 * (1.0 - l.stretch.x) - pivot.x - l.lean * sp.size * 0.1, -pivot.y);
    d.alpha = l.alpha;

    float cs = cos(l.turn), sn = sin(l.turn);
    p = richPoseRows(float2(cs, -sn), float2(sn, cs), d);
    p.t += g.at + pivot + l.move;
    if (sp.turn != 0.0) {
        // [rotate] pivots the whole span as one piece about its middle.
        float2 mid = float2(box.x + sp.middle, g.at.y - sp.size * 0.32);
        RichPose spanP = richPoseRows(float2(1, 0), float2(0, 1), d);
        spanP.t += g.at + pivot + l.move - mid;
        p = richPoseRows(float2(cs, -sn), float2(sn, cs), spanP);
        p.t += mid;
    }
    p.alpha = l.alpha;
    return p;
}
