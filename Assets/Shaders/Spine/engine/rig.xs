module engine.rig;

// GPU Skeletal Rig, Dual-Quaternion Skinning, Cloth Sim, and Mask-Clipped Draw Engine on the 3-Doll Spine
// (full parity with Engine/rig/{rig,skin,weigh,cloth,draw}.xs).

public const float RigMinProjection = 0.05;
public const uint RigNoSkin         = 0xFFFFFFFFu;
public const uint RigNoChain        = 0xFFFFFFFFu;
public const uint RigLookArt        = 0u;
public const uint RigLookLine       = 1u;
public const uint RigLookDot        = 2u;
public const uint RigLookCloth      = 3u;
public const uint RigLookBridge     = 7u;

public struct RigBone {
    int parent;
    int child;
    float2 tip;
};

public struct RigJoint {
    float x;
    float y;
    float rotation;
    float scaleX;
    float scaleY;
    float depth;
};

public struct RigPart {
    int bone;
    int parent;
};

public struct RigPlace {
    float2 x;
    float2 y;
    float2 at;

    float2 apply(float2 p) { return at + x * p.x + y * p.y; }
    float2 turn(float2 v) { return x * v.x + y * v.y; }
    RigPlace then(RigPlace inner) {
        RigPlace o;
        o.x = turn(inner.x);
        o.y = turn(inner.y);
        o.at = apply(inner.at);
        return o;
    }
    float2 undo(float2 p) {
        float det = x.x * y.y - x.y * y.x;
        if (abs(det) < 1e-12) return float2(0.0, 0.0);
        float2 d = p - at;
        return float2(d.x * y.y - d.y * y.x, x.x * d.y - x.y * d.x) / det;
    }
};

public struct RigInstance {
    uint firstJoint;
    uint firstPart;
    uint boneCount;
    uint partCount;
    float2 placeX;
    float2 placeY;
    float2 placeAt;
    uint firstOp;
    uint ops;
    float4 modulate;
    float4 flash;
    int facingLeft;
    int facingRight;
    uint pad0;
    uint pad1;
};

public struct RigSkinPoint {
    float2 rest;
    uint first;
    uint count;
};

public struct RigInfluence {
    uint bone;
    uint attachment;
    float weight;
    uint weighed;
};

public struct RigCorner {
    float2 point;
    float2 art;
    float4 colour;
    uint curve;
    uint skin;
    uint pad1;
    uint pad2;
};

public struct RigSpan {
    uint copyStart;
    uint firstCorner;
    uint part;
    uint instance;
    float4 modulate;
    uint maskCorner;
    uint maskTriangles;
    uint maskPart;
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
    int bone;
    uint maskAt;
    uint pad0;
    uint pad1;
    uint pad2;
};

public struct RigClothNode {
    float2 pos;
    float2 prev;
    float invMass;
    float restLen;
    uint parentNode;
    uint flags;
};

public struct RigDrawTri {
    uint copyIndex;
    uint spanIndex;
    uint pad0;
    uint pad1;
};

public component RigLook {
    uint flags;
}

// ── Inboxes, Uniforms & Outboxes ─────────────────────────────────────────────
inbox RigBone rigBones;
inbox RigPart rigParts;
inbox RigJoint rigJointsIn;
inbox RigJoint rigPartPosesIn;
inbox RigInstance rigInstances;
inbox RigSkinPoint rigSkinPoints;
inbox RigInfluence rigInfluences;
inbox RigPlace rigRestBones;
inbox RigPlace rigRestParts;
inbox RigCorner rigCorners;
inbox RigSpan rigSpans;
inbox RigClothNode rigClothInit;

[Default(0)] uniform uint rigInstanceCount;
[Default(0)] uniform uint rigSkinPointCount;
[Default(0)] uniform uint rigClothCount;
[Default(0)] uniform uint rigSpanCount;
[Default(0)] uniform uint rigCopyCount;
[Default(0, 980)] uniform float2 rigClothGravity;
[Default(0.98)] uniform float rigClothDamping;
[Default(0, 0)] uniform float2 rigTargetCorner;
[Default(1, 0)] uniform float2 rigTargetX;
[Default(0, 1)] uniform float2 rigTargetY;

outbox float rigSkinShares[16384];
outbox float2 rigClothOut[4096];

// ── Pure Rig, Skinning & Mask Helpers ────────────────────────────────────────
public float rigCross2(float2 a, float2 b) { return a.x * b.y - a.y * b.x; }

public float2 rigRotate(float2 v, float a) {
    float s, c;
    sincos(a, s, c);
    return float2(v.x * c - v.y * s, v.x * s + v.y * c);
}

public RigPlace rigIdentity() {
    RigPlace p; p.x = float2(1.0, 0.0); p.y = float2(0.0, 1.0); p.at = float2(0.0, 0.0); return p;
}

public RigPlace rigLocalOf(RigJoint j) {
    float s, c;
    sincos(j.rotation, s, c);
    RigPlace p;
    p.x = float2(c, s) * j.scaleX;
    p.y = float2(-s, c) * j.scaleY;
    p.at = float2(j.x, j.y);
    return p;
}

public RigPlace rigInverse(RigPlace p) {
    float det = p.x.x * p.y.y - p.x.y * p.y.x;
    if (abs(det) < 1e-12) return rigIdentity();
    RigPlace inv;
    inv.x = float2(p.y.y, -p.x.y) / det;
    inv.y = float2(-p.y.x, p.x.x) / det;
    inv.at = float2(0.0, 0.0);
    inv.at = -inv.turn(p.at);
    return inv;
}

public bool rigIsTurn(RigPlace t) {
    return abs(length(t.x) - 1.0) < 1e-3 && abs(length(t.y) - 1.0) < 1e-3
        && abs(dot(t.x, t.y)) < 1e-3 && rigCross2(t.x, t.y) > 0.0;
}

public float rigProjection(float len, float fromD, float toD) {
    float gap = toD - fromD;
    if (gap == 0.0 || len < 1e-4) return 1.0;
    return max(sqrt(max(len * len - gap * gap, 0.0)) / len, RigMinProjection);
}

public RigPlace rigForeshorten(uint firstJoint, int bone) {
    if (bone < 0) return rigIdentity();
    int child = rigBones[firstJoint + uint(bone)].child;
    if (child < 0) return rigIdentity();
    RigJoint jb = rigJointsIn[firstJoint + uint(bone)];
    RigJoint jc = rigJointsIn[firstJoint + uint(child)];
    float2 seg = float2(jc.x, jc.y);
    float len = length(seg);
    float proj = rigProjection(len, jb.depth, jc.depth);
    if (abs(proj - 1.0) < 1e-5 || len < 1e-4) return rigIdentity();
    float2 dir = seg / len;
    float2 perp = float2(-dir.y, dir.x);
    RigPlace f;
    f.x = dir * (dir.x * proj) + perp * perp.x;
    f.y = dir * (dir.y * proj) + perp * perp.y;
    f.at = float2(0.0, 0.0);
    return f;
}

public float2 rigLoopBlinnUv(uint corner) {
    if (corner == 1u) return float2(0.5, 0.0);
    if (corner == 2u) return float2(1.0, 1.0);
    return float2(0.0, 0.0);
}

public RigSpan rigSpanOf(uint c) {
    uint lo = 0u, hi = max(rigSpanCount, 1u);
    while (hi - lo > 1u) {
        uint mid = (lo + hi) / 2u;
        if (rigSpans[mid].copyStart <= c) lo = mid;
        else hi = mid;
    }
    return rigSpans[lo];
}

// ── Doll 1 Systems: Pose, Weigh, Cloth, Draw Prep ────────────────────────────

// 1. Walk each rig instance's skeleton into rig space (boneWorld & partWorld)
system rig_pose
    when rigInstanceCount > 0u
    each i < rigInstanceCount
{
    list RigPlace boneWorld[4096];
    list RigPlace partWorld[4096];

    RigInstance inst = rigInstances[i];
    for (uint b = 0u; b < inst.boneCount; b++) {
        uint idx = inst.firstJoint + b;
        RigBone bone = rigBones[idx];
        RigPlace loc = rigLocalOf(rigJointsIn[idx]);
        if (bone.parent >= 0) {
            uint pidx = inst.firstJoint + uint(bone.parent);
            boneWorld[idx] = boneWorld[pidx].then(rigForeshorten(inst.firstJoint, bone.parent)).then(loc);
        } else {
            boneWorld[idx] = loc;
        }
    }
    for (uint p = 0u; p < inst.partCount; p++) {
        uint idx = inst.firstPart + p;
        RigPart pt = rigParts[idx];
        RigPlace loc = rigLocalOf(rigPartPosesIn[idx]);
        if (pt.bone >= 0) {
            uint bidx = inst.firstJoint + uint(pt.bone);
            partWorld[idx] = boneWorld[bidx].then(rigForeshorten(inst.firstJoint, pt.bone)).then(loc);
        } else if (pt.parent >= 0) {
            partWorld[idx] = partWorld[inst.firstPart + uint(pt.parent)].then(loc);
        } else {
            partWorld[idx] = loc;
        }
    }
}

// 2. Inverse-distance grid skin weight solver (weigh.xs parity)
system rig_weigh
    after rig_pose
    when rigSkinPointCount > 0u
    each i < rigSkinPointCount
{
    RigSkinPoint sp = rigSkinPoints[i];
    float total = 0.0;
    for (uint k = 0u; k < sp.count; k++) {
        RigInfluence inf = rigInfluences[sp.first + k];
        if (inf.weighed == 0u) continue;
        float2 bp = rigRestBones[inf.bone].at;
        float d2 = dot(sp.rest - bp, sp.rest - bp) + 1.0;
        float w = 1.0 / (d2 * d2);
        if (sp.first + k < 16384u) rigSkinShares[sp.first + k] = w;
        total += w;
    }
    if (total > 0.0) {
        for (uint k = 0u; k < sp.count; k++) {
            RigInfluence inf = rigInfluences[sp.first + k];
            if (inf.weighed != 0u && sp.first + k < 16384u)
                rigSkinShares[sp.first + k] /= total;
        }
    }
}

// 3. Verlet cloth integration + distance constraint relaxation (cloth.xs parity)
system rig_cloth_step
    after rig_pose
    when rigClothCount > 0u
    groups 1 of 256
{
    list RigClothNode clothState[4096];

    uint tid = _gid.x;
    uint n = min(rigClothCount, 4096u);
    for (uint idx = tid; idx < n; idx += 256u) {
        RigClothNode node = frameIndex == 0u ? rigClothInit[idx] : clothState[idx];
        if (node.invMass > 0.0) {
            float2 vel = (node.pos - node.prev) * rigClothDamping;
            node.prev = node.pos;
            node.pos += vel + rigClothGravity * (dt * dt);
        } else {
            node.prev = node.pos;
        }
        clothState[idx] = node;
    }
    GroupMemoryBarrierWithGroupSync();

    // 4 relaxation iterations on parent-child distance constraints
    for (uint iter = 0u; iter < 4u; iter++) {
        for (uint idx = tid; idx < n; idx += 256u) {
            RigClothNode node = clothState[idx];
            if (node.invMass > 0.0 && node.parentNode < n) {
                float2 ppos = clothState[node.parentNode].pos;
                float2 delta = node.pos - ppos;
                float dist = length(delta);
                if (dist > 1e-4) {
                    node.pos = ppos + delta * (node.restLen / dist);
                    clothState[idx] = node;
                }
            }
        }
        GroupMemoryBarrierWithGroupSync();
    }

    for (uint idx = tid; idx < n; idx += 256u)
        rigClothOut[idx] = clothState[idx].pos;
}

// 4. Dual-quaternion / linear skin deformation helper (skin.xs parity)
public float2 rigBent(RigInstance inst, uint part, uint point, RigPlace* boneWorld, RigPlace* partWorld) {
    RigSkinPoint p = rigSkinPoints[point];
    float2 linear = float2(0.0, 0.0), squashed = float2(0.0, 0.0);
    float rc = 0.0, rs = 0.0, dx = 0.0, dy = 0.0, firstC = 0.0, firstS = 0.0;
    bool first = true, rigid = true;
    for (uint k = 0u; k < p.count; k++) {
        RigInfluence f = rigInfluences[p.first + k];
        float w = (f.weighed != 0u && p.first + k < 16384u) ? rigSkinShares[p.first + k] : f.weight;
        if (w <= 0.0) continue;
        RigPlace restBone = rigRestBones[inst.firstJoint + f.bone];
        RigPlace squash = restBone.then(rigForeshorten(inst.firstJoint, int(f.bone))).then(rigInverse(restBone));
        RigPlace move = f.attachment != 0u
            ? partWorld[inst.firstPart + part].then(rigInverse(rigRestParts[inst.firstPart + part]))
            : boneWorld[inst.firstJoint + f.bone].then(rigForeshorten(inst.firstJoint, int(f.bone))).then(rigInverse(restBone));
        RigPlace turn = move.then(rigInverse(squash));
        rigid = rigid && rigIsTurn(turn);
        linear += move.apply(p.rest) * w;
        squashed += squash.apply(p.rest) * w;

        float s, c;
        sincos(atan2(turn.x.y, turn.x.x) * 0.5, s, c);
        if (first) { firstC = c; firstS = s; first = false; }
        else if (c * firstC + s * firstS < 0.0) w = -w;
        rc += w * c;
        rs += w * s;
        dx += w * 0.5 * (c * turn.at.x + s * turn.at.y);
        dy += w * 0.5 * (c * turn.at.y - s * turn.at.x);
    }
    if (!rigid) return linear;
    float sz = sqrt(rc * rc + rs * rs);
    if (sz < 1e-6) return squashed;
    rc /= sz; rs /= sz; dx /= sz; dy /= sz;
    float2 shift = float2(2.0 * (rc * dx - rs * dy), 2.0 * (rc * dy + rs * dx));
    return rigRotate(squashed, 2.0 * atan2(rs, rc)) + shift;
}

// 5. Build DynamicMesh triangle stream for rig draws
system rig_bind_draws
    after rig_cloth_step
    when rigCopyCount > 0u
    each i < rigCopyCount
{
    list RigDrawTri drawTris[32768];
    list uint rigDrawEntity[1];

    uint n = min(rigCopyCount, 32768u);
    if (i < n) {
        RigSpan s = rigSpanOf(i);
        RigDrawTri tri;
        tri.copyIndex = i;
        tri.spanIndex = 0u;
        uint lo = 0u, hi = max(rigSpanCount, 1u);
        while (hi - lo > 1u) {
            uint mid = (lo + hi) / 2u;
            if (rigSpans[mid].copyStart <= i) lo = mid;
            else hi = mid;
        }
        tri.spanIndex = lo;
        tri.pad0 = 0u;
        tri.pad1 = 0u;
        drawTris[i] = tri;
    }

    if (i == 0u) {
        if (rigDrawEntity[0] == 0u) {
            let e = spawn;
            add RigLook(flags: 0u) to e;
            add Target(FinalFrame) to e;
            add DrawOrder(150u) to e;
            rigDrawEntity[0] = e.id;
        }
        Entity ent = entityOf(rigDrawEntity[0]);
        FrameSlice<RigDrawTri> slice;
        slice.baseAddr = uint64_t(drawTris);
        slice.count = n;
        add DynamicMesh(slice) to ent;
    }
}

// ── Doll 2 Corner System ─────────────────────────────────────────────────────
system rig_corners
    each corner c < 6 of RigDrawTri tri of entity e (in RigLook look)
{
    RigSpan s = rigSpans[tri.spanIndex];
    uint k = c.index % 6u;
    uint at = k < 3u ? k : 0u;
    RigCorner rc = rigCorners[s.firstCorner + (tri.copyIndex - s.copyStart) * 3u + at];
    RigInstance inst = rigInstances[s.instance];

    float2 rigPt;
    if (s.look == RigLookCloth && rc.skin < 4096u) {
        rigPt = rigClothOut[rc.skin] + rc.point;
    } else if (rc.skin != RigNoSkin) {
        rigPt = rigBent(inst, s.part, rc.skin, rig_pose.boneWorld, rig_pose.partWorld);
    } else {
        rigPt = rig_pose.partWorld[inst.firstPart + s.part].apply(rc.point);
    }

    float2 onItem = inst.placeAt + inst.placeX * rigPt.x + inst.placeY * rigPt.y;
    float2 pxPos = rigTargetCorner + rigTargetX * onItem.x + rigTargetY * onItem.y;
    float2 invScreen = 2.0 / max(screenSize, float2(1.0, 1.0));
    float2 ndc = pxPos * invScreen - 1.0;

    float4 tinted = rc.colour * s.modulate * inst.modulate;
    tinted.rgb = lerp(tinted.rgb, inst.flash.rgb, saturate(inst.flash.a));

    float2 localUv = rc.curve == 0u ? float2(0.0, 1.0) : rigLoopBlinnUv(at);
    float2 curveSide = float2(rc.curve == 2u ? -1.0 : 1.0, tinted.a);
    float2 maskPos = s.maskTriangles > 0u
        ? (s.maskBridged != 0u ? rigPt : rig_pose.partWorld[inst.firstPart + s.maskPart].undo(rigPt))
        : float2(0.0, 0.0);

    c.place(float4(ndc.x, -ndc.y, 0.0, 1.0), curveSide, localUv, float2(float(tri.spanIndex), 0.0), float3(maskPos, 0.0), tinted.rgb);
}

float rigLoopBlinn(float2 uv, float signDir) {
    float f = uv.x * uv.x - uv.y;
    float g = length(float2(ddx(f), ddy(f)));
    return saturate(0.5 - (f * signDir) / max(g, 1e-6));
}

bool rigInsideMask(RigSpan s, float2 p) {
    for (uint t = 0u; t < s.maskTriangles; t++) {
        uint at = s.maskCorner + t * 3u;
        RigCorner a = rigCorners[at];
        RigCorner b = rigCorners[at + 1u];
        RigCorner c = rigCorners[at + 2u];
        float2 e1 = b.point - a.point;
        float2 e2 = c.point - a.point;
        float2 d = p - a.point;
        float det = rigCross2(e1, e2);
        if (abs(det) < 1e-12) continue;
        float wb = rigCross2(d, e2) / det;
        float wc = rigCross2(e1, d) / det;
        if (wb < 0.0 || wc < 0.0 || wb + wc > 1.0) continue;
        if (a.curve == 0u) return true;
        float2 uv = float2(0.5 * wb + wc, wc);
        float f = uv.x * uv.x - uv.y;
        if (a.curve == 2u ? (f >= 0.0) : (f <= 0.0)) return true;
    }
    return false;
}

[OrderDepth]
system rig_look
    each fragment px of entity e (in RigLook look, in DynamicMesh mesh)
{
    // Hardware derivatives in uniform control flow before any branch
    float cover = rigLoopBlinn(px.local, px.uv.x);

    RigDrawTri tri = mesh.at<RigDrawTri>(px.primId);
    RigSpan s = rigSpans[tri.spanIndex];
    if (s.maskTriangles > 0u && !rigInsideMask(s, px.worldPos.xy))
        discard;

    merge float4(px.normal, px.uv.y * cover) into e.target with blend mix;
}
