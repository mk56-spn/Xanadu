module misc.mannequin.hands;
use engine.view;
use misc.mannequin.data;
use misc.mannequin.rig;
use misc.mannequin.head;
use misc.mannequin.stage;

// Hand-sculpted 3D articulated 5-finger hands (palm + thumb + index + middle + ring + pinky)
// for both left and right arms, skinned seamlessly to BoneForearmL/R and BoneHandL/R.
// Replaces the old mitten hand vertices (v546..v585 and v636..v675) in play.xs live!

/// Component pairing mannequin_hands_mesh <-> mannequin_hands_look (12 meshlet parts: 6 per hand).
public component MannequinHands {
    uint parts;
    uint pad0;
    uint pad1;
    uint pad2;
}

/// Blends world-space position between forearm and hand bone matrices for smooth wrist deformation.
float3 skinWristPos(BoneMat foreM, BoneMat handM, float3 pRest, float wHand)
{
    return lerp(matPoint(foreM, pRest), matPoint(handM, pRest), wHand);
}

/// Blends world-space normal between forearm and hand bone matrices.
float3 skinWristDir(BoneMat foreM, BoneMat handM, float3 nRest, float wHand)
{
    return normalize(lerp(matDir(foreM, nRest), matDir(handM, nRest), wHand));
}

/// Orthonormal rest-space hand frame (engine space: +x char left, -y up, -z front):
///   uDown  = along hand from wrist toward middle fingertip
///   uOut   = dorsal outward (+x on Left hand, -x on Right hand)
///   uFront = anterior / thumb-side (-z = front!)
void handRestFrame(bool isRight, out float3 origin, out float3 uDown, out float3 uOut, out float3 uFront)
{
    float sx = isRight ? -1.0 : 1.0;
    // Matches BoneRest[9/13] head & forearm wrist ring center v538..v543
    origin = float3(0.2835 * sx, -0.955, 0.001);
    uDown  = normalize(float3(0.11 * sx, 0.99, -0.055));
    float3 rawOut = float3(sx, 0.0, 0.0);
    uOut   = normalize(rawOut - uDown * dot(rawOut, uDown));
    float3 rawFront = float3(0.0, 0.0, -1.0);
    uFront = normalize(rawFront - uDown * dot(rawFront, uDown) - uOut * dot(rawFront, uOut));
}

/// Evaluates one ring vertex on the sculpted palm (ring r in 0..5, angle k in 0..9).
/// Local coordinates: `along` along uDown, `out` along uOut (+dorsal / -palmar), `front` along uFront (+thumb / -pinky).
void palmRingSample(uint r, uint k, out float3 localPos, out float3 localNorm, out float wHand, out float ao)
{
    float ang = float(k) * (6.2831853 / 10.0);
    float ca = cos(ang); // +1 = dorsal (+uOut), -1 = palmar (-uOut)
    float sa = sin(ang); // +1 = front/thumb (+uFront), -1 = back/pinky (-uFront)

    float along = 0.0;
    float rOut  = 0.012;
    float rFrt  = 0.020;
    float shiftOut = 0.0;
    float shiftFrt = 0.0;
    wHand = 1.0;
    ao = 0.96;

    if (r == 0u) {
        // Wrist collar matching forearm wrist ring v538..v543 flush (zero cuff step!)
        along = -0.004;
        rOut  = 0.0124;
        rFrt  = 0.0202;
        wHand = 0.52;
        ao    = 0.94;
    } else if (r == 1u) {
        // Slender carpal wrist transition
        along = 0.008;
        rOut  = 0.0116;
        rFrt  = 0.0204;
        wHand = 0.82;
        ao    = 0.97;
    } else if (r == 2u) {
        // Upper palm + sculpted thenar thumb muscle pad on palmar-front side
        along = 0.024;
        rOut  = 0.0112;
        rFrt  = 0.0228;
        shiftFrt = 0.0014;
        ao    = 0.98;
    } else if (r == 3u) {
        // Mid-palm (graceful slender width + subtle palmar hollow)
        along = 0.041;
        rOut  = 0.0094;
        rFrt  = 0.0236;
        shiftFrt = 0.0006;
        ao    = 0.98;
    } else if (r == 4u) {
        // Knuckle arch tapering smoothly into the 4 finger roots (no flat shelf!)
        along = 0.055;
        rOut  = 0.0068;
        rFrt  = 0.0226;
        shiftFrt = 0.0003;
        ao    = 0.95;
    } else {
        // Distal webbing taper closing seamlessly between the 4 finger bases
        along = 0.060;
        rOut  = 0.0032;
        rFrt  = 0.0196;
        shiftFrt = 0.0003;
        ao    = 0.86;
    }

    // Anatomical palm sculpting:
    //   - Subtle thenar eminence pad at r=2 on palmar-front (-ca, +sa)
    //   - Soft palmar cup hollow at r=3..4 on palmar center (-ca)
    //   - Natural distal knuckle arch (middle slightly longer, pinky sloping softly back)
    float outCoord = ca * rOut + shiftOut;
    float frtCoord = sa * rFrt + shiftFrt;

    if (r == 2u) {
        float thenar = saturate(-ca) * saturate(sa);
        outCoord -= thenar * 0.0032;
        frtCoord += thenar * 0.0022;
    }
    if (r == 3u || r == 4u) {
        float cup = pow(saturate(-ca), 1.6) * (1.0 - 0.55 * sa * sa);
        outCoord += cup * 0.0020; // gentle palm hollow inward toward dorsal
        ao *= (1.0 - cup * 0.14);
        // Subtle metacarpal arch on dorsal back of hand
        float arch = saturate(ca) * (1.0 - sa * sa);
        outCoord += arch * 0.0012;
    }
    if (r >= 4u) {
        // Knuckle line curves naturally: longest near middle (+0.25), sloping gently down to pinky (-1.0)
        float archAlong = 0.0024 * cos((sa - 0.22) * 1.45) - 0.0038 * pow(saturate(-sa), 1.8);
        along += archAlong;
    }

    localPos  = float3(outCoord, along, frtCoord);
    localNorm = normalize(float3(ca / max(rOut, 1e-4), (r == 5u ? 0.35 : 0.0), sa / max(rFrt, 1e-4)));
}

/// Evaluates an articulated 3D finger centerline, cross-section basis, and radius for finger `f` (0=thumb, 1=index, 2=middle, 3=ring, 4=pinky) at t in [0, 1].
void fingerCenterline(uint f, float t, out float3 pos, out float3 tang, out float3 outN, out float3 frtN, out float radOut, out float radFrt, out float ao)
{
    // Base attachment in hand-local (out, along, front), tucked cleanly inside palm so inter-finger webs are airtight!
    float3 root;
    float len, baseR, tipR;
    float splay;       // radians in (along, front) plane (+ = forward/thumb-side, - = backward/pinky-side)
    float c0, c1, c2;  // gentle poised curl angles (radians inward toward palm -uOut) at MCP, PIP, DIP!

    if (f == 0u) {
        // Thumb: emerging organically from the thenar pad, gracefully angled forward & softly curved
        root  = float3(-0.0025, 0.019, 0.0142);
        len   = 0.052;
        baseR = 0.0074;
        tipR  = 0.0048;
        splay = 0.42;
        c0    = 0.14;
        c1    = 0.14;
        c2    = 0.10;
    } else if (f == 1u) {
        // Index finger: natural slender feminine proportions, poised & clearly split
        root  = float3(0.0000, 0.053, 0.0170);
        len   = 0.059;
        baseR = 0.0056;
        tipR  = 0.0040;
        splay = 0.095;
        c0    = 0.06;
        c1    = 0.12;
        c2    = 0.09;
    } else if (f == 2u) {
        // Middle finger: longest, graceful silhouette peak
        root  = float3(0.0006, 0.055, 0.0056);
        len   = 0.066;
        baseR = 0.0058;
        tipR  = 0.0041;
        splay = 0.015;
        c0    = 0.08;
        c1    = 0.15;
        c2    = 0.11;
    } else if (f == 3u) {
        // Ring finger: delicately curled slightly more than middle
        root  = float3(0.0003, 0.053, -0.0058);
        len   = 0.061;
        baseR = 0.0054;
        tipR  = 0.0038;
        splay = -0.060;
        c0    = 0.12;
        c1    = 0.19;
        c2    = 0.13;
    } else {
        // Pinky finger: clearly split & delicately curved
        root  = float3(-0.0008, 0.049, -0.0166);
        len   = 0.048;
        baseR = 0.0047;
        tipR  = 0.0033;
        splay = -0.145;
        c0    = 0.15;
        c1    = 0.22;
        c2    = 0.14;
    }

    // 3 phalanx segments: proximal (0..0.44), middle (0.44..0.76), distal (0.76..1.0)
    // Integrated smoothly so joints look sculpted and never pinch!
    float seg1 = 0.44;
    float seg2 = 0.32;
    float seg3 = 0.24;

    // Direction of each phalanx in hand-local (out, along, front):
    // Start direction splayed in (along, front) plane, then curled inward (-out) by cumulative angle.
    float cs = cos(splay), ss = sin(splay);
    float3 dBase = float3(0.0, cs, ss); // along-front direction before curl
    float3 dSide = float3(0.0, -ss, cs); // orthogonal in along-front plane

    float a1 = c0;
    float a2 = c0 + c1;
    float a3 = c0 + c1 + c2;

    float3 dir1 = normalize(dBase * cos(a1) - float3(1.0, 0.0, 0.0) * sin(a1));
    float3 dir2 = normalize(dBase * cos(a2) - float3(1.0, 0.0, 0.0) * sin(a2));
    float3 dir3 = normalize(dBase * cos(a3) - float3(1.0, 0.0, 0.0) * sin(a3));

    // Thumb opposes slightly toward the palm & rotates its nail plane obliquely!
    if (f == 0u) {
        dir1 = normalize(dir1 + float3(-0.18, 0.0, 0.10));
        dir2 = normalize(dir2 + float3(-0.22, 0.08, -0.12));
        dir3 = normalize(dir3 + float3(-0.14, 0.14, -0.22));
    }

    float3 p1 = root + dir1 * (len * seg1);
    float3 p2 = p1   + dir2 * (len * seg2);
    float3 p3 = p2   + dir3 * (len * seg3);

    // Piecewise position + smooth joint tangents
    if (t <= seg1) {
        float u = t / seg1;
        pos = lerp(root, p1, u);
        tang = normalize(lerp(dir1, dir2, smoothstep(0.65, 1.0, u) * 0.5));
    } else if (t <= seg1 + seg2) {
        float u = (t - seg1) / seg2;
        pos = lerp(p1, p2, u);
        tang = normalize(lerp(lerp(dir1, dir2, 0.5), lerp(dir2, dir3, 0.5), u));
    } else {
        float u = (t - seg1 - seg2) / seg3;
        pos = lerp(p2, p3, u);
        tang = normalize(lerp(lerp(dir2, dir3, 0.5), dir3, smoothstep(0.0, 0.45, u)));
    }

    // Local cross-section frame orthogonal to finger tangent
    frtN = normalize(dSide - tang * dot(dSide, tang));
    outN = normalize(cross(tang, frtN));
    if (outN.x < 0.0) outN = -outN;
    frtN = normalize(cross(outN, tang));

    // Sculpted anatomical finger taper: smooth knuckle flare at base, subtle PIP/DIP joints, soft rounded fingertip!
    float baseProfile = lerp(baseR, tipR, pow(t, 0.85));
    float rootFlare = exp(-t / 0.13) * 0.14;
    float pipJoint = exp(-pow((t - seg1) / 0.085, 2.0)) * 0.055;
    float dipJoint = exp(-pow((t - (seg1 + seg2)) / 0.075, 2.0)) * 0.040;
    float tipRound = smoothstep(0.88, 1.0, t);
    float r = baseProfile * (1.0 + rootFlare + pipJoint + dipJoint) * lerp(1.0, 0.78, tipRound * tipRound);

    // Subtle anatomical oval cross-section (slightly wider side-to-side than dorsal-palmar at the fingertip/nail!)
    radOut = r * lerp(0.94, 0.78, smoothstep(0.65, 1.0, t));
    radFrt = r * lerp(1.04, 1.06, smoothstep(0.65, 1.0, t));

    // Soft web AO near finger base, brightening cleanly down the finger
    ao = lerp(0.80, 1.02, smoothstep(0.0, 0.28, t));
}

/// Spawns the sculpted 5-finger hands entity (safe across hot-reloads!).
system mannequin_hands_start
    once
{
    list uint spawned[1];
    if (spawned[0] == 0u || !has<MannequinHands>(spawned[0] - 1u)) {
        let handsEnt = spawn;
        add MannequinHands(parts: 12u, pad0: 0u, pad1: 0u, pad2: 0u) to handsEnt;
        add Target(stageTarget()) to handsEnt;
        spawned[0] = handsEnt.id + 1u;
    }
}

/// Emits 12 meshlets (Left: palm + 5 fingers; Right: palm + 5 fingers) skinned to the live rig.
system mannequin_hands_mesh
    after mannequin_rig
    each meshlet m (64 corners, 124 triangles) of entity e (in MannequinHands mh)
    parts mh.parts
{
    uint view = viewDrawing(view_find.found, view_find.drawing);
    if (view == 0u || m.part >= mh.parts) {
        m.setCounts(0u, 0u);
        return;
    }

    View v = get<View>(view - 1u);
    bool isRight = m.part >= 6u;
    uint sub = isRight ? (m.part - 6u) : m.part; // 0 = palm, 1..5 = thumb..pinky

    BoneMat foreM = mannequin_rig.skin[isRight ? BoneForearmR : BoneForearmL];
    BoneMat handM = mannequin_rig.skin[isRight ? BoneHandR : BoneHandL];

    float3 origin, uDown, uOut, uFront;
    handRestFrame(isRight, origin, uDown, uOut, uFront);

    if (sub == 0u) {
        // Sculpted Palm + Wrist: 6 rings x 10 verts + 2 pole caps = 62 corners, 120 tris
        m.setCounts(62u, 120u);
        for (uint idx = m.thread; idx < 62u; idx += 32u) {
            float3 lPos, lNorm;
            float wHand, ao;
            float tipFactor = 0.0;
            if (idx < 60u) {
                uint r = idx / 10u;
                uint k = idx % 10u;
                palmRingSample(r, k, lPos, lNorm, wHand, ao);
                tipFactor = float(r) / 5.0;
            } else if (idx == 60u) {
                // Wrist cap center
                lPos = float3(0.0, -0.011, 0.0);
                lNorm = float3(0.0, -1.0, 0.0);
                wHand = 0.45;
                ao = 0.88;
            } else {
                // Distal palm web cap center
                lPos = float3(0.0, 0.061, 0.0003);
                lNorm = float3(0.0, 1.0, 0.0);
                wHand = 1.0;
                ao = 0.84;
                tipFactor = 1.0;
            }

            float3 pRest = origin + uOut * lPos.x + uDown * lPos.y + uFront * lPos.z;
            float3 nRest = normalize(uOut * lNorm.x + uDown * lNorm.y + uFront * lNorm.z);
            float3 wp = skinWristPos(foreM, handM, pRest, wHand);
            float3 wn = skinWristDir(foreM, handM, nRest, wHand);
            m.setCorner(idx, viewClip(v, wp), float2(0.0, tipFactor), float2(MatSkin, ao), float2(0.0, tipFactor), wp, wn);
        }

        // 5 bands x 10 quads (100 tris) + 2 caps x 10 tris (20 tris) = 120 tris
        for (uint q = m.thread; q < 50u; q += 32u) {
            uint r = q / 10u;
            uint k = q % 10u;
            uint kn = (k + 1u) % 10u;
            uint a = r * 10u + k;
            uint b = r * 10u + kn;
            uint c = (r + 1u) * 10u + kn;
            uint d = (r + 1u) * 10u + k;
            if (!isRight) {
                m.setTriangle(q * 2u,      a, c, b);
                m.setTriangle(q * 2u + 1u, a, d, c);
            } else {
                m.setTriangle(q * 2u,      a, b, c);
                m.setTriangle(q * 2u + 1u, a, c, d);
            }
        }
        if (m.thread < 10u) {
            uint k = m.thread;
            uint kn = (k + 1u) % 10u;
            // Wrist cap (ring 0 -> pole 60)
            if (!isRight) m.setTriangle(100u + k, 60u, k, kn);
            else          m.setTriangle(100u + k, 60u, kn, k);
            // Distal palm cap (ring 5 -> pole 61)
            uint r5 = 50u;
            if (!isRight) m.setTriangle(110u + k, 61u, r5 + kn, r5 + k);
            else          m.setTriangle(110u + k, 61u, r5 + k, r5 + kn);
        }
    } else {
        // Individual Sculpted 3D Finger (sub 1..5 -> finger 0..4: thumb, index, middle, ring, pinky)
        // 8 rings x 6 sides + 1 fingertip apex = 49 corners, 7*12 + 6 = 90 triangles
        uint f = sub - 1u;
        m.setCounts(49u, 90u);

        static const float ringT[8] = { 0.0, 0.14, 0.30, 0.44, 0.60, 0.76, 0.90, 0.985 };

        for (uint idx = m.thread; idx < 49u; idx += 32u) {
            float3 lPos, lNorm;
            float ao;
            float tipT;
            if (idx < 48u) {
                uint r = idx / 6u;
                uint k = idx % 6u;
                tipT = ringT[r];
                float3 cen, tang, outN, frtN;
                float rOut, rFrt;
                fingerCenterline(f, tipT, cen, tang, outN, frtN, rOut, rFrt, ao);

                float ang = float(k) * (6.2831853 / 6.0);
                float ca = cos(ang);
                float sa = sin(ang);
                lPos  = cen + outN * (ca * rOut) + frtN * (sa * rFrt);
                lNorm = normalize(outN * (ca / max(rOut, 1e-4)) + frtN * (sa / max(rFrt, 1e-4)) + tang * (r == 7u ? 0.55 : 0.0));
                // Subtle warm shadow on the inner palmar side of each finger
                ao *= lerp(0.92, 1.02, saturate(ca * 0.5 + 0.5));
            } else {
                // Rounded fingertip apex
                tipT = 1.0;
                float3 cen, tang, outN, frtN;
                float rOut, rFrt;
                fingerCenterline(f, 1.0, cen, tang, outN, frtN, rOut, rFrt, ao);
                lPos  = cen + tang * (rFrt * 0.42);
                lNorm = tang;
            }

            float3 pRest = origin + uOut * lPos.x + uDown * lPos.y + uFront * lPos.z;
            float3 nRest = normalize(uOut * lNorm.x + uDown * lNorm.y + uFront * lNorm.z);
            float3 wp = matPoint(handM, pRest);
            float3 wn = normalize(matDir(handM, nRest));
            m.setCorner(idx, viewClip(v, wp), float2(float(f) * 0.25, tipT), float2(MatSkin, ao), float2(0.0, tipT), wp, wn);
        }

        // 7 bands x 6 quads = 42 quads = 84 tris
        for (uint q = m.thread; q < 42u; q += 32u) {
            uint r = q / 6u;
            uint k = q % 6u;
            uint kn = (k + 1u) % 6u;
            uint a = r * 6u + k;
            uint b = r * 6u + kn;
            uint c = (r + 1u) * 6u + kn;
            uint d = (r + 1u) * 6u + k;
            if (!isRight) {
                m.setTriangle(q * 2u,      a, c, b);
                m.setTriangle(q * 2u + 1u, a, d, c);
            } else {
                m.setTriangle(q * 2u,      a, b, c);
                m.setTriangle(q * 2u + 1u, a, c, d);
            }
        }
        // Fingertip cap (ring 7 -> apex 48): 6 tris
        if (m.thread < 6u) {
            uint k = m.thread;
            uint kn = (k + 1u) % 6u;
            uint r7 = 42u;
            if (!isRight) m.setTriangle(84u + k, 48u, r7 + kn, r7 + k);
            else          m.setTriangle(84u + k, 48u, r7 + k, r7 + kn);
        }
    }
}

/// Renders the sculpted 5-finger hands with the shared warm Bloodstained/FF8 painterly skin shader.
[Opaque]
system mannequin_hands_look
    each fragment px of entity e (in MannequinHands mh)
{
    uint view = view_find.found[0];
    View v = get<View>(view - 1u);

    float3 wp = px.worldPos;
    float3 toEye = normalize(v.eye.xyz - wp);

    float3 dpx = ddx(wp);
    float3 dpy = ddy(wp);
    float3 flatN = cross(dpx, dpy);
    float flatLen = length(flatN);
    flatN = flatLen > 1e-8 ? (flatN / flatLen) : normalize(px.normal);

    float3 smoothN = normalize(px.normal);
    if (dot(smoothN, toEye) < 0.0) smoothN = -smoothN;
    if (dot(flatN, smoothN) < 0.0) flatN = -flatN;

    // Keep hands smooth like the face/neck so slim sculpted fingers read cleanly!
    float3 n = normalize(lerp(smoothN, flatN, 0.08));
    float ao = saturate(px.local.y);
    float tipT = saturate(px.rectSize.y);

    // Warm ivory skin matching the arms + delicate rosy blush toward fingertips & knuckles!
    float3 skinBase = float3(0.95, 0.85, 0.79);
    float3 tipBlush = float3(0.96, 0.79, 0.75);
    float3 albedo = lerp(skinBase, tipBlush, smoothstep(0.55, 1.0, tipT) * 0.35);

    float3 col = shadeAnimeSkin(albedo, n, toEye, ao, 0.0);
    col = applyMist(col, v.eye.xyz, wp);
    merge float4(col, 1.0) into e.target;
}
