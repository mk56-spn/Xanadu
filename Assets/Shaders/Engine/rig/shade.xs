// The rig's shaded parts: a part drawn with a common shader isn't drawn by `rigDraw` but by that shader's copy graph,
// which reads its triangles from `xanaduPlacedCorners` (SlangCopies), shared by every graph that places triangles for
// one. This pass places them there each frame, one thread a triangle: its corners posed as `rigDraw` poses them, onto
// the item, tinted, with the texture spot the shader expects (0..1 across the art's box, its whole part the copy) and
// the triangle's rest frame. The host hands the shaded spans over in order, `copyStart` counting triangles among them.
import xanadu;

/// SlangCopies' corner of a copy graph's triangle, 80 bytes: the same type everywhere the list is shared.
struct XanaduCopyCorner
{
    float2 position;
    float2 uv;
    float4 colour;
    float2 local;
    float2 restCorner;
    float2 restX;
    float2 restY;
    uint index;
    uint pad0, pad1, pad2;
};

/// What every common shader's copy graph may read this frame: SlangCopies.PlacedCorners.
[Shared] list XanaduCopyCorner xanaduPlacedCorners[98304];

/// The values a shaded part's shader takes from the rig, a span's from `wordsAt` on: its bone's angle in rig space
/// (`xif_bone_angle`), its bone's depth (`xif_depth`, -1..1 over DEPTH_REFERENCE rig units) and which way the rig
/// faces (`xif_facing`). Shared with every common shader's copy graph, as SlangCopies.PlacedWords.
[Shared] list uint xanaduPlacedWords[16384];

/// Rig depth units that read as ±1 in `xif_depth` and `xif_facing`.
const float DEPTH_REFERENCE = 50.0;

/// A joint's depth as `xif_depth` reads it; 0 for no bone.
float depthOf(RigInstance inst, int bone)
{
    return bone >= 0 ? clamp(joints[inst.firstJoint + uint(bone)].depth / DEPTH_REFERENCE, -1.0, 1.0) : 0.0;
}

/// Which way the rig faces, -1..1: the depth between its shoulders (or arms) when they are apart, else -1 when its
/// root is flipped, else 0.
float facingOf(RigInstance inst)
{
    if (inst.facingLeft >= 0 && inst.facingRight >= 0)
    {
        float delta = joints[inst.firstJoint + uint(inst.facingLeft)].depth - joints[inst.firstJoint + uint(inst.facingRight)].depth;
        if (abs(delta) > 1e-3)
            return clamp(delta / DEPTH_REFERENCE, -1.0, 1.0);
    }
    if (inst.boneCount > 0)
    {
        RigJoint root = joints[inst.firstJoint];
        if (cos(root.rotation) * root.scaleX < 0.0)
            return -1.0;
    }
    return 0.0;
}

/// SlangCopies' corner of a triangle a placed copy is clipped to, in the item's space.
struct XanaduMaskCorner
{
    float2 point;
    uint curve;
    uint pad;
};

/// Every clipped shaded span's mask, in the item's space: SlangCopies.PlacedMaskCorners.
[Shared] list XanaduMaskCorner xanaduPlacedMasks[32768];

/// The clipped shaded spans again, `copyStart` counting their mask's triangles among them.
inbox RigSpan maskedSpans;
[Default(0)] uniform int maskedSpanCount;
[Default(0)] uniform int maskedTriangles;

inbox RigSpan shadedSpans;
[Default(0)] uniform int shadedSpanCount;
[Default(0)] uniform int shadedTriangles;

/// The shaded span triangle `t` falls in: the last whose start is at or before it.
RigSpan shadedSpanOf(uint t)
{
    uint lo = 0, hi = uint(shadedSpanCount);
    while (hi - lo > 1)
    {
        uint mid = (lo + hi) / 2;
        if (shadedSpans[mid].copyStart <= t)
            lo = mid;
        else
            hi = mid;
    }
    return shadedSpans[lo];
}

/// The clipped span mask triangle `t` falls in: the last whose start is at or before it.
RigSpan maskedSpanOf(uint t)
{
    uint lo = 0, hi = uint(maskedSpanCount);
    while (hi - lo > 1)
    {
        uint mid = (lo + hi) / 2;
        if (maskedSpans[mid].copyStart <= t)
            lo = mid;
        else
            hi = mid;
    }
    return maskedSpans[lo];
}

/// One mask triangle a thread: the part a shaded span is clipped to, placed onto the item for its copy graph to clip to.
system placeMasks each t < maskedTriangles reads maskedSpans, instances, bridgeCorners, corners, partWorld writes xanaduPlacedMasks
{
    RigSpan s = maskedSpanOf(t);
    uint triangle = t - s.copyStart;
    RigInstance inst = instances[s.instance];
    for (uint k = 0; k < 3; k++)
    {
        uint at = s.maskCorner + triangle * 3 + k;
        RigCorner c = s.maskBridged != 0 ? bridgeCorners[at] : corners[at];
        float2 rig = s.maskBridged != 0 ? c.point : partWorld[inst.firstPart + s.maskPart].apply(c.point);
        XanaduMaskCorner placed = { inst.placeAt + inst.placeX * rig.x + inst.placeY * rig.y, c.curve, 0 };
        xanaduPlacedMasks[s.maskAt + triangle * 3 + k] = placed;
    }
}

/// A corner's texture spot: where its art point sits in the art's box (x kept short of the next copy), shifted across.
/// A bridged part's box is the one its bridge made this frame (`segment` is its bridge run).
float2 shadedUv(RigSpan s, RigCorner c)
{
    float4 box = s.look == LOOK_BRIDGE ? bridgeBoxes[s.segment] : float4(s.uvAt, s.uvSize);
    float2 uv = (c.art - box.xy) / max(box.zw, float2(1e-3));
    return float2(clamp(uv.x, 0.0, 0.999) + s.uvShift, uv.y);
}

/// The quad a triangle's texture spots span (Rendering's RestFrame.Of): the point at uv (0, 0) and the two sides.
void restFrame(float2 pa, float2 pb, float2 pc, float2 ua, float2 ub, float2 uc, out float2 corner, out float2 x, out float2 y)
{
    float2 d1 = pb - pa, d2 = pc - pa, e1 = ub - ua, e2 = uc - ua;
    float det = e1.x * e2.y - e2.x * e1.y;
    if (abs(det) < 1e-12)
    {
        corner = (pa + pb + pc) / 3.0;
        x = float2(0.0);
        y = float2(0.0);
        return;
    }
    x = (d1 * e2.y - d2 * e1.y) / det;
    y = (d2 * e1.x - d1 * e2.x) / det;
    corner = pa - x * ua.x - y * ua.y;
}

/// One shaded triangle a thread, placed into `xanaduPlacedCorners`. A triangle filled out to its curve's bulge (curve
/// tag 1) is dropped, as the copy graphs drop it; one cut in by its curve is drawn whole.
system placeShaded each t < shadedTriangles
    reads shadedSpans, instances, parts, bones, boneWorld, partWorld, joints, corners, bridgeCorners, bridgeBoxes, chainRuns,
        chainState, sheetRows, clothRuns, clothState, skinPoints, influences, skinShares, restBones, restParts
    writes xanaduPlacedWords, xanaduPlacedCorners
{
    RigSpan s = shadedSpanOf(t);
    uint triangle = t - s.copyStart;
    RigInstance inst = instances[s.instance];
    if (triangle == 0)
    {
        RigPart part = parts[inst.firstPart + s.part];
        bool onPart = s.chain == NO_CHAIN;
        RigPlace place = !onPart ? boneWorld[inst.firstJoint + uint(max(s.bone, 0))]
            : part.bone >= 0 ? boneWorld[inst.firstJoint + uint(part.bone)] : partWorld[inst.firstPart + s.part];
        float angle = onPart || s.bone >= 0 ? atan2(place.x.y, place.x.x) : 0.0;
        xanaduPlacedWords[s.wordsAt] = asuint(angle);
        xanaduPlacedWords[s.wordsAt + 1] = asuint(depthOf(inst, onPart ? part.bone : s.bone));
        xanaduPlacedWords[s.wordsAt + 2] = asuint(facingOf(inst));
    }
    float2 p[3];
    float2 uv[3];
    float4 colour[3];
    uint curve = 0;
    for (uint k = 0; k < 3; k++)
    {
        RigCorner c = cornerOf(s, triangle, k);
        float2 rig = rigPointOf(s, inst, c);
        p[k] = inst.placeAt + inst.placeX * rig.x + inst.placeY * rig.y;
        uv[k] = shadedUv(s, c);
        colour[k] = tintOf(s, inst, c);
        curve = c.curve;
    }
    if (curve == 1)
        p[1] = p[2] = p[0];
    float2 corner, x, y;
    restFrame(p[0], p[1], p[2], uv[0], uv[1], uv[2], corner, x, y);
    for (uint k = 0; k < 3; k++)
    {
        XanaduCopyCorner placed = { p[k], uv[k], colour[k], p[k], corner, x, y, triangle * 3 + k, 0, 0, 0 };
        xanaduPlacedCorners[s.placedAt + triangle * 3 + k] = placed;
    }
}
