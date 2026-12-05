// The rig's parts drawn onto the frame: every triangle of every part shown is one copy, its corners in the part's
// own space (`corners`, kept while the art lives), placed by the part's place from `pose`. The host lists the parts
// it draws in order as spans; a run of the canvas draws a range of copies, so the rig's parts interleave by layer
// with whatever else the drawer draws between them.
import xanadu;

/// A triangle corner of a part's art, in the art's space. `curve` is the triangle's curve tag (CanvasCurves):
/// 0 plain, 1 filled between chord and curve, 2 between curve and control. A bent part's corner is skin point
/// `skin` instead (skin.xs); NO_SKIN for a part carried whole.
struct RigCorner
{
    float2 point;
    /// Where the corner sits in its part's art, for a shaded part's texture spot (shade.xs); its `point` but for a bent part.
    float2 art;
    float4 colour;
    uint curve;
    uint skin;
    uint pad1, pad2;
};

const uint NO_SKIN = 0xFFFFFFFF;

/// Some of one part's triangles drawn in one place: the copies from `copyStart` on are its triangles from
/// `firstCorner` on, of part `part` in instance `instance`, tinted by `modulate` (its own modulate and fade). A part
/// clipped to another (XifClipMask) shows only inside that part's shape: `maskTriangles` of its triangles from
/// `maskCorner` on, placed as part `maskPart`; none when it isn't clipped. A chain's art is placed on segment
/// `segment` of chain run `chain` (chain.xs) instead of on a part; NO_CHAIN for a part. A chain's guide (the
/// animator's line through it, `look` LOOK_LINE or LOOK_DOT) is a unit square laid along segment `segment`, or a
/// unit circle on point `segment`, `size` pixels across. A shaded span (shade.xs) also says where its art's box
/// sits (`uvAt`, `uvSize`, shifted across by `uvShift`) for its texture spots, where its corners go in
/// `xanaduPlacedCorners` (`placedAt`) and where its shader's values from the rig go in `xanaduPlacedWords` (`wordsAt`).
struct RigSpan
{
    uint copyStart;
    uint firstCorner;
    uint part;
    uint instance;
    float4 modulate;
    uint maskCorner;
    uint maskTriangles;
    uint maskPart;
    /// Set when the mask is a bridged part: its triangles are then `bridgeCorners`, in rig space.
    uint maskBridged;
    uint chain;
    uint segment;
    uint look;
    float size;
    float2 uvAt;
    float2 uvSize;
    float uvShift;
    uint placedAt;
    uint wordsAt;
    /// The bone whose angle a shaded chain or cloth hands its shader; -1 for none. A part's is its own.
    int bone;
    /// Where a clipped shaded span's mask triangles go in `xanaduPlacedMasks`.
    uint maskAt;
    uint pad0, pad1, pad2;
};

const uint LOOK_ART = 0, LOOK_LINE = 1, LOOK_DOT = 2;
/// A cloth's art (a corner's `skin` its cell, its `point` its place in it), and its guide's lines and dots; `chain`
/// is then the cloth run and `segment` the point.
const uint LOOK_CLOTH = 3, LOOK_CLOTH_ACROSS = 4, LOOK_CLOTH_DOWN = 5, LOOK_CLOTH_DOT = 6;
/// A bridged part's triangles, made this frame in rig space (bridge.xs): `firstCorner` is in `bridgeCorners`.
const uint LOOK_BRIDGE = 7;

const uint NO_CHAIN = 0xFFFFFFFF;

inbox RigCorner corners;
inbox RigSpan spans;

[Default(0)] uniform int spanCount;
[Default(0)] uniform int copyCount;

/// The span copy `c` falls in: the last whose start is at or before it.
RigSpan spanOf(uint c)
{
    uint lo = 0, hi = uint(spanCount);
    while (hi - lo > 1)
    {
        uint mid = (lo + hi) / 2;
        if (spans[mid].copyStart <= c)
            lo = mid;
        else
            hi = mid;
    }
    return spans[lo];
}

/// Corner `at` of triangle `triangle` of a span: of the kept art, or of the triangles its bridge made this frame.
RigCorner cornerOf(RigSpan s, uint triangle, uint at)
{
    uint i = s.firstCorner + triangle * 3 + at;
    return s.look == LOOK_BRIDGE ? bridgeCorners[i] : corners[i];
}

/// Where a corner of a span lands in rig space: on its part (carried or bent), its bridge, its chain or its cloth.
float2 rigPointOf(RigSpan s, RigInstance inst, RigCorner c)
{
    float pixel = 1.0 / max(length(inst.placeX), 1e-6);
    return s.look == LOOK_BRIDGE ? c.point
        : s.chain == NO_CHAIN ? (c.skin != NO_SKIN ? bent(inst, s.part, c.skin) : partWorld[inst.firstPart + s.part].apply(c.point))
        : s.look == LOOK_ART ? onChain(chainRuns[s.chain], s.segment, c.point)
        : s.look <= LOOK_DOT ? guide(chainRuns[s.chain], s, c.point, s.size * pixel)
        : s.look == LOOK_CLOTH ? onCloth(clothRuns[s.chain], c.skin, c.point)
        : clothGuide(clothRuns[s.chain], s.look, s.segment, c.point, s.size * pixel);
}

/// A corner's colour, tinted by its part and its rig: modulated, then mixed towards the flash.
float4 tintOf(RigSpan s, RigInstance inst, RigCorner c)
{
    float4 tinted = c.colour * s.modulate * inst.modulate;
    tinted.rgb = lerp(tinted.rgb, inst.flash.rgb, saturate(inst.flash.a));
    return tinted;
}

/// One triangle a copy: the quad's first three vertices are the triangle's, its last three collapse onto its first.
[OrderDepth]
system rigDraw each n < copyCount
    reads spans, corners, instances, bones, partWorld, boneWorld, joints, bridgeCorners, chainRuns, chainState, sheetRows,
        clothRuns, clothState, skinPoints, influences, skinShares, restBones, restParts
{
    ItemVertex corner(uint q)
    {
        ItemVertex v = item.corner(q);
        RigSpan s = spanOf(n);
        uint k = v.index % 6;
        uint at = k < 3 ? k : 0;
        RigCorner c = cornerOf(s, n - s.copyStart, at);
        RigInstance inst = instances[s.instance];
        float2 rig = rigPointOf(s, inst, c);
        float2 onItem = inst.placeAt + inst.placeX * rig.x + inst.placeY * rig.y;
        // The item's own place on the target comes in as the run's quad.
        v.position = v.rest.corner + v.rest.xAxis * onItem.x + v.rest.yAxis * onItem.y;
        v.colour = tintOf(s, inst, c);
        // A curve triangle's canonical coordinates: start (0, 0), control (½, 0), end (1, 1), the curve where u² = v; a
        // plain one sits wholly inside. uv.x says which side a curve keeps: +1 the chord's, -1 the control's.
        v.local = c.curve == 0 ? float2(0.0, 1.0) : at == 0 ? float2(0.0) : at == 1 ? float2(0.5, 0.0) : float2(1.0);
        v.uv = float2(c.curve == 2 ? -1.0 : 1.0, 0.0);
        v.depth = 0.0;
        // Clipped, where this corner falls in the mask's art (in rig space for a bridged mask): the shade tests each pixel there.
        if (s.maskTriangles > 0)
            v.world = float3(s.maskBridged != 0 ? rig : partWorld[inst.firstPart + s.maskPart].undo(rig), 0.0);
        return v;
    }
    raster 4 corners of corner as strip

    each fragment ItemInput f
    {
        merge rigLook(f, spanOf(n)) into frame with blend mix;
    }
}

/// Whether `p`, in a mask part's art space (rig space for a bridged one), is inside its shape: any of its triangles,
/// trimmed to its curves.
bool insideMask(RigSpan s, float2 p)
{
    for (uint t = 0; t < s.maskTriangles; t++)
    {
        uint at = s.maskCorner + t * 3;
        RigCorner a = s.maskBridged != 0 ? bridgeCorners[at] : corners[at];
        RigCorner b = s.maskBridged != 0 ? bridgeCorners[at + 1] : corners[at + 1];
        RigCorner c = s.maskBridged != 0 ? bridgeCorners[at + 2] : corners[at + 2];
        float2 e1 = b.point - a.point, e2 = c.point - a.point, d = p - a.point;
        float det = e1.x * e2.y - e1.y * e2.x;
        if (abs(det) < 1e-12)
            continue;
        float wb = (d.x * e2.y - d.y * e2.x) / det, wc = (e1.x * d.y - e1.y * d.x) / det;
        if (wb < 0.0 || wc < 0.0 || wb + wc > 1.0)
            continue;
        if (a.curve == 0)
            return true;
        // The canonical coordinates there: start (0, 0), control (½, 0), end (1, 1).
        float2 uv = float2(0.5 * wb + wc, wc);
        float f = uv.x * uv.x - uv.y;
        if (a.curve == 2 ? f >= 0.0 : f <= 0.0)
            return true;
    }
    return false;
}

float4 rigLook(ItemInput i, RigSpan s)
{
    // The curve's distance in pixels, from u² − v over its screen gradient (as the canvas stack trims); taken before
    // any branch so the derivatives are defined everywhere.
    float2 dx = ddx(i.local), dy = ddy(i.local);
    float curve = i.local.x * i.local.x - i.local.y;
    float2 slope = float2(2.0 * i.local.x * dx.x - dx.y, 2.0 * i.local.x * dy.x - dy.y);
    float across = curve / max(length(slope), 1e-6);
    float cover = saturate(0.5 - across * i.uv.x);

    if (s.maskTriangles > 0 && !insideMask(s, i.world.xy))
        return float4(0.0);
    return float4(i.vertexColour.rgb, i.vertexColour.a * cover);
}
