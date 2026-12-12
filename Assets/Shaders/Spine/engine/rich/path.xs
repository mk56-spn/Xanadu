module engine.rich.path;

// Rich text on a path: a laid text bent along a curve, each glyph whole at its own arc length and turned to the
// tangent there (rich_corners, draw.xs, places it after its effects have moved it).
//
// An entity wears `RichPath` and one tag for the curve's kind; without a kind tag the path is a straight line from
// `a.xy` to `a.zw`. The text is laid in its `DrawRect` as ever, and the box's left edge then runs along the path from
// arc length `offset` (plus `speed` a second): x in the box is length along the path, and y below the box's top is
// distance across it, so a line's baseline rides the path at `lift` pixels off it (out from a circle, up from a
// line) and further lines follow parallel under it. `align` puts the box at the path's start, middle or end, so a
// box as wide as its text, [center]ed, sits in the middle of the curve. With `RichPathLoops` a glyph past the end
// comes round from the start (a ring of text, a banner scrolling forever).

/// The curve: what `a` and `b` mean depends on the kind tag. Lengths in target pixels, angles in radians, y down.
public component RichPath {
    float4 a;           // arc: centre xy, radius, start angle (0 right, + clockwise); bezier: p0 p1; sine, line: start, end
    float4 b;           // arc: sweep (+ clockwise); bezier: p2 p3 (a quadratic: p2 its end); sine: amplitude, waves, phase (turns), turns a second
    float offset;       // arc length at which the box's left edge sits, pixels
    float speed;        // pixels a second the text runs along the path (scrolling)
    float lift;         // pixels the baseline sits off the path, away from the side the glyphs' feet face
    uint align;         // 0 the box from the path's start, 1 centred on its middle, 2 ending at its end
}

public tag RichOnArc;           // a circle's arc: text reads clockwise for a + sweep (over the top), its feet to the centre
public tag RichOnQuadratic;     // a quadratic bezier a.xy, a.zw (control), b.xy
public tag RichOnCubic;         // a cubic bezier a.xy, a.zw, b.xy, b.zw
public tag RichOnSine;          // a sine wave along the line a.xy to a.zw
public tag RichPathLoops;       // arc length wraps at the path's length

/// Segments the arc-length table of a curve has (bezier, sine).
public const uint RichPathSteps = 32u;

/// A curve's point at parameter u (0..1) for kind 1 quadratic, 2 cubic, 3 sine, 4 line.
float2 richCurveAt(RichPath p, uint kind, float u)
{
    float v = 1.0 - u;
    if (kind == 1u) return v * v * p.a.xy + 2.0 * v * u * p.a.zw + u * u * p.b.xy;
    if (kind == 2u) return v * v * v * p.a.xy + 3.0 * v * v * u * p.a.zw + 3.0 * v * u * u * p.b.xy + u * u * u * p.b.zw;
    float2 along = p.a.zw - p.a.xy;
    float2 across = float2(along.y, -along.x) / max(length(along), 1e-4);   // up for a line read left to right
    float wave = kind == 3u ? p.b.x * sin(6.2831853 * (u * p.b.y + p.b.z + p.b.w * time)) : 0.0;
    return p.a.xy + along * u + across * wave;
}

/// The arc length the curve has reached at each of its RichPathSteps + 1 table points (bezier, sine, line).
void richPathTable(RichPath p, uint kind, out float lens[RichPathSteps + 1u])
{
    lens[0] = 0.0;
    float2 last = richCurveAt(p, kind, 0.0);
    for (uint k = 1u; k <= RichPathSteps; k++) {
        float2 here = richCurveAt(p, kind, float(k) / float(RichPathSteps));
        lens[k] = lens[k - 1u] + length(here - last);
        last = here;
    }
}

/// Where the path is at arc length `s` and its unit tangent there (the way text reads), given its table. Past
/// either end a curve goes on straight along its end's tangent; an arc goes on round its circle.
float2 richPathAt(RichPath p, uint kind, float lens[RichPathSteps + 1u], float s, out float2 tangent)
{
    if (kind == 0u) {
        float r = max(p.a.z, 1.0);
        float turn = p.b.x >= 0.0 ? 1.0 : -1.0;
        float th = p.a.w + turn * s / r;
        tangent = float2(-sin(th), cos(th)) * turn;
        return p.a.xy + float2(cos(th), sin(th)) * r;
    }
    uint seg = 0u;
    while (seg + 1u < RichPathSteps && lens[seg + 1u] < s) seg++;
    float span = max(lens[seg + 1u] - lens[seg], 1e-4);
    float u = (float(seg) + saturate((s - lens[seg]) / span)) / float(RichPathSteps);
    float h = 0.125 / float(RichPathSteps);
    float2 ahead = richCurveAt(p, kind, min(u + h, 1.0)), behind = richCurveAt(p, kind, max(u - h, 0.0));
    tangent = normalize(ahead - behind + float2(1e-6, 0.0));
    float2 at = richCurveAt(p, kind, u);
    float total = lens[RichPathSteps];
    if (s < 0.0) at += tangent * s;
    else if (s > total) at += tangent * (s - total);
    return at;
}

/// A corner the text's effects put at `spot` (target pixels, laid in `box`), of a glyph whose pen is `pen`, advance
/// `advance`, on a line whose top is `lineTop`, bent onto the path: the glyph's middle goes to its arc length, and the
/// corner keeps its place round that middle, turned to the tangent. `kind`: 0 arc, 1 quadratic, 2 cubic, 3 sine, 4 line.
float2 richPathPlace(RichPath p, uint kind, bool loops, float4 box, float2 pen, float advance, float lineTop, float2 spot)
{
    float lens[RichPathSteps + 1u];
    float total = abs(p.b.x) * max(p.a.z, 1.0);
    if (kind != 0u) {
        richPathTable(p, kind, lens);
        total = lens[RichPathSteps];
    }
    float2 mid = float2(pen.x + advance * 0.5, pen.y);
    float start = p.align == 1u ? (total - box.z) * 0.5 : p.align == 2u ? total - box.z : 0.0;
    float s = start + p.offset + p.speed * time + (mid.x - box.x);
    if (loops && total > 1.0) s -= total * floor(s / total);
    float2 tangent;
    float2 at = richPathAt(p, kind, lens, s, tangent);
    float2 down = float2(-tangent.y, tangent.x);     // the glyph's own down: a quarter turn on from its reading way
    float2 d = spot - mid;
    return at + tangent * d.x + down * (d.y + lineTop - box.y - p.lift);
}
