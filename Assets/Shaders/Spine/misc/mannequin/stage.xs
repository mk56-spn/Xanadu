module misc.mannequin.stage;
use engine.view;
use misc.mannequin.rig;
use misc.mannequin.platformer;

// The test stage: a depth-buffered offscreen 3D surface, an antialiased checkerboard test floor
// with grounded contact shadow under the character's feet/dress, atmospheric distance & height mist,
// and a clean composite onto FinalFrame.

pool Surface stageBuf[1] { format: rgba16f, size: screen, depthStencil: true, life: one_frame };

/// Checkerboard tile size in metres.
[Default(0.55)] uniform float checkerTile;

/// Exponential atmospheric mist density.
[Default(0.065)] uniform float mistDensity;

/// Tag + component for the checkerboard floor meshlet/look pair.
public component CheckerFloor {
    float halfExtent;
    float pad0;
    float pad1;
    float pad2;
}

/// Tag for the fullscreen composite pass that resolves sky/mist behind the 3D scene.
public tag StageComposite;

/// Component for the 3D beveled stone platforms in 2D Platformer mode.
public component PlatformerLevel {
    uint count;
    uint pad0;
    uint pad1;
    uint pad2;
}

/// Component for the parallax background gothic pillars, lintels, and glowing lanterns.
public component PlatformerBg {
    uint count;
    uint pad0;
    uint pad1;
    uint pad2;
}

Entity stageTarget() { return stageBuf.claim(); }

/// Atmospheric mist colour by elevation:
///   - Platformer mode: Bloodstained-inspired moonlit gothic twilight sky with glowing silver full moon
///   - Studio mode: clean studio twilight slate-lavender
float3 mistSky(float3 rayDir)
{
    // Engine space: -y is up, +y is down.
    float up = saturate(-rayDir.y);
    if (sceneMode == 0u) {
        float3 zenith  = float3(0.06, 0.07, 0.16);
        float3 midSky  = float3(0.15, 0.14, 0.27);
        float3 horizon = float3(0.28, 0.25, 0.40);
        float3 below   = float3(0.10, 0.09, 0.16);
        float3 sky = rayDir.y <= 0.0
            ? lerp(horizon, lerp(midSky, zenith, smoothstep(0.15, 0.72, up)), smoothstep(0.0, 0.55, up))
            : lerp(horizon, below, saturate(rayDir.y * 2.8));

        // Pale silver-violet full moon + soft atmospheric halo visible in upper-right twilight sky
        float3 moonDir = normalize(float3(0.22, -0.15, 0.96));
        float mDot = dot(normalize(rayDir), moonDir);
        float moonDisc = smoothstep(0.9972, 0.9982, mDot);
        float moonHalo = pow(saturate(mDot), 16.0) * 0.30 + pow(saturate(mDot), 160.0) * 0.45;
        sky += float3(0.45, 0.44, 0.68) * moonHalo;
        sky = lerp(sky, float3(0.95, 0.94, 1.00), moonDisc);

        // Subtle drifting twilight cloud wisps
        float cloud = sin(rayDir.x * 9.0 + time * 0.06) * cos(rayDir.y * 14.0 - rayDir.x * 3.0);
        sky += float3(0.05, 0.04, 0.09) * saturate(cloud * 0.5 + 0.5) * smoothstep(0.02, 0.35, up) * (1.0 - smoothstep(0.45, 0.80, up));
        return sky;
    }

    float3 horizon = float3(0.56, 0.56, 0.64);
    float3 zenith  = float3(0.22, 0.23, 0.32);
    float3 below   = float3(0.34, 0.34, 0.41);
    float3 sky = rayDir.y <= 0.0
        ? lerp(horizon, zenith, pow(up, 0.58))
        : lerp(horizon, below, saturate(rayDir.y * 2.5));

    // Subtle cool-warm studio key haze near upper-left sky
    float3 keyDir = normalize(float3(-0.48, -0.72, -0.50));
    float glow = pow(saturate(dot(rayDir, keyDir)), 5.0);
    sky += float3(0.10, 0.08, 0.13) * glow;
    return sky;
}

/// Applies exponential distance + subtle low-lying ground mist to a world point `at`.
float3 applyMist(float3 col, float3 eye, float3 at)
{
    float3 d = at - eye;
    float dist = length(d);
    float3 rayDir = d / max(dist, 1e-5);

    if (sceneMode == 0u) {
        // Keep the player & foreground platforms crisp while gently veiling distant gothic colonnade in twilight mist
        float nearMask = smoothstep(7.0, 18.0, dist);
        float t = saturate((1.0 - exp(-max(dist - 6.0, 0.0) * 0.085)) * (0.25 + 0.75 * nearMask));
        return lerp(col, mistSky(rayDir), t * 0.72);
    }

    // Distance fog + gentle low ground mist layer near y = 0 (engine y <= 0 is above floor)
    float h = max(-at.y, 0.0);
    float groundBoost = 1.0 + 0.85 * exp(-h * 0.95);
    float fogAmt = 1.0 - exp(-dist * mistDensity * groundBoost);
    // Keep character crystal-clear up close, smoothly rolling mist in beyond ~2.8m
    float nearMask = smoothstep(1.8, 5.0, dist);
    float t = saturate(fogAmt * (0.28 + 0.72 * nearMask));
    return lerp(col, mistSky(rayDir), t);
}

/// Perspective ray direction for screen uv (0..1, y down).
float3 stageRay(View v, float2 uv)
{
    float sx = length(v.row0.xyz), sy = length(v.row1.xyz);
    float2 ndc = float2(uv.x * 2.0 - 1.0, 1.0 - uv.y * 2.0);
    return normalize(v.row3.xyz + v.row0.xyz / sx * (ndc.x / sx) + v.row1.xyz / sy * (ndc.y / sy));
}

/// Large flat checkerboard floor quad (2 triangles at y = 0) — active in Studio Showcase mode.
system stage_floor_mesh
    each meshlet m (4 corners, 2 triangles) of entity e (in CheckerFloor cf)
{
    uint view = viewDrawing(view_find.found, view_find.drawing);
    bool seen = view != 0u && sceneMode != 0u;
    m.setCounts(seen ? 4u : 0u, seen ? 2u : 0u);
    if (!seen) return;
    View v = get<View>(view - 1u);
    float s = cf.halfExtent;
    if (m.thread < 4u) {
        float ux = (m.thread & 1u) != 0u ? 1.0 : -1.0;
        float uz = (m.thread >> 1u) != 0u ? 1.0 : -1.0;
        float3 p = float3(ux * s, 0.0, uz * s);
        float2 uv = float2(ux * 0.5 + 0.5, uz * 0.5 + 0.5);
        m.setCorner(m.thread, viewClip(v, p), uv, p.xz, float2(1.0, 1.0), p, float3(0.0, -1.0, 0.0));
    }
    if (m.thread == 0u) {
        m.setTriangle(0u, 0u, 1u, 3u);
        m.setTriangle(1u, 0u, 3u, 2u);
    }
}

/// Analytically filtered checkerboard pattern (zero Moire shimmer in the distance).
float filteredChecker(float2 p)
{
    float2 w = max(fwidth(p), float2(1e-4, 1e-4));
    float2 i = (abs(frac((p - 0.5 * w) * 0.5) - 0.5)
              - abs(frac((p + 0.5 * w) * 0.5) - 0.5)) / w;
    return 0.5 - 0.5 * i.x * i.y;
}

/// Checkerboard floor look: crisp filtered tiles + grounded shadow under feet & skirt + mist.
[Opaque]
system stage_floor_look
    each fragment px of entity e (in CheckerFloor cf)
{
    uint view = view_find.found[0];
    View v = get<View>(view - 1u);
    float3 p = px.worldPos;

    float2 tileCoord = p.xz / max(checkerTile, 0.05);
    float chk = filteredChecker(tileCoord);

    // Classic studio test checkerboard: muted cool light slate vs deeper cool slate
    float3 lightTile = float3(0.64, 0.64, 0.70);
    float3 darkTile  = float3(0.28, 0.28, 0.35);
    float3 col = lerp(darkTile, lightTile, chk);

    // Subtle crisp tile border & origin ring under character
    float radial = length(p.xz);
    float ring = exp(-abs(radial - 0.72) * 18.0) * 0.14;
    col = lerp(col, float3(0.42, 0.36, 0.56), ring);

    // Soft grounded shadow under feet, ankles, and dress canopy (follows live rig joints!)
    float3 fl = mannequin_rig.jointHead[BoneFootL].xyz;
    float3 flt = mannequin_rig.jointTail[BoneFootL].xyz;
    float3 fr = mannequin_rig.jointHead[BoneFootR].xyz;
    float3 frt = mannequin_rig.jointTail[BoneFootR].xyz;
    float3 pel = mannequin_rig.jointHead[BonePelvis].xyz;

    // Slight key-light shadow offset (+x, +z opposite upper-front-left key)
    float2 kOff = float2(0.14, 0.18);
    float2 fLm = 0.5 * (fl.xz + flt.xz);
    float2 fRm = 0.5 * (fr.xz + frt.xz);
    float hL = max(-min(fl.y, flt.y), 0.0);
    float hR = max(-min(fr.y, frt.y), 0.0);

    float shL = exp(-dot(p.xz - (fLm + kOff * (0.2 + hL)), p.xz - (fLm + kOff * (0.2 + hL))) / (0.016 + hL * 0.06))
              * exp(-hL * 1.4);
    float shR = exp(-dot(p.xz - (fRm + kOff * (0.2 + hR)), p.xz - (fRm + kOff * (0.2 + hR))) / (0.016 + hR * 0.06))
              * exp(-hR * 1.4);
    // Soft broader shadow from dress/body silhouette
    float2 bodyCenter = pel.xz + kOff * 0.65;
    float shBody = exp(-dot(p.xz - bodyCenter, p.xz - bodyCenter) / 0.14) * 0.42;

    float shadow = saturate(max(shBody, max(shL, shR) * 0.72));
    col *= lerp(1.0, 0.40, shadow);

    // Subtle distance vignette + atmospheric mist
    col = applyMist(col, v.eye.xyz, p);
    merge float4(col, 1.0) into e.target;
}

/// Composites the 3D offscreen stage over the misty twilight backdrop onto FinalFrame.
system stage_composite_look
    each fragment px of entity e (in Reads r) with StageComposite
{
    Entity surf = { r.target.id, 1u };
    float4 scene = sampleSurface(surf, px.screenUv);
    float3 col = scene.rgb;

    if (scene.a <= 0.0) {
        uint view = view_find.found[0];
        if (view != 0u) {
            View v = get<View>(view - 1u);
            col = mistSky(stageRay(v, px.screenUv));
        } else {
            col = float3(0.40, 0.40, 0.48);
        }
    }

    // Gentle subtle studio contrast curve (preserves deep black dress + violet gradient!)
    col = saturate(col);
    merge float4(col, 1.0) into e.target;
}

/// Helper: computes corner `ci` (0..23) of an axis-aligned 3D box `[bMin, bMax]` with crisp per-face normals.
void boxCorner(uint ci, float3 bMin, float3 bMax, out float3 pos, out float3 norm, out float2 uv)
{
    uint face = ci / 4u;
    uint c    = ci % 4u;
    float u = (c == 1u || c == 2u) ? 1.0 : 0.0;
    float v = (c == 2u || c == 3u) ? 1.0 : 0.0;
    uv = float2(u, v);

    if (face == 0u) {        // Front (-Z)
        pos  = float3(lerp(bMin.x, bMax.x, u), lerp(bMin.y, bMax.y, v), bMin.z);
        norm = float3(0.0, 0.0, -1.0);
    } else if (face == 1u) { // Back (+Z)
        pos  = float3(lerp(bMax.x, bMin.x, u), lerp(bMin.y, bMax.y, v), bMax.z);
        norm = float3(0.0, 0.0, 1.0);
    } else if (face == 2u) { // Top (-Y is UP!)
        pos  = float3(lerp(bMin.x, bMax.x, u), bMin.y, lerp(bMax.z, bMin.z, v));
        norm = float3(0.0, -1.0, 0.0);
    } else if (face == 3u) { // Bottom (+Y)
        pos  = float3(lerp(bMin.x, bMax.x, u), bMax.y, lerp(bMin.z, bMax.z, v));
        norm = float3(0.0, 1.0, 0.0);
    } else if (face == 4u) { // Left (-X)
        pos  = float3(bMin.x, lerp(bMin.y, bMax.y, v), lerp(bMax.z, bMin.z, u));
        norm = float3(-1.0, 0.0, 0.0);
    } else {                 // Right (+X)
        pos  = float3(bMax.x, lerp(bMin.y, bMax.y, v), lerp(bMin.z, bMax.z, u));
        norm = float3(1.0, 0.0, 0.0);
    }
}

/// Evaluates warm flickering amber lantern bounce light from the background colonnade sconces!
float3 lanternBounceLight(float3 wp, float3 n)
{
    float3 sum = float3(0.0, 0.0, 0.0);
    for (uint i = 0u; i < BgPillarCount; i++) {
        float4 p = bgPillarInfo(i);
        float3 lPos = float3(p.x, -2.55, p.z - 0.55);
        float3 toL = lPos - wp;
        float d2 = dot(toL, toL) + 0.65;
        float att = 1.0 / (d2 * 0.45 + 0.35);
        float ndl = saturate(dot(n, toL * rsqrt(d2)) * 0.65 + 0.35);
        float flick = 0.90 + 0.10 * sin(time * 7.5 + float(i) * 2.1);
        sum += float3(1.00, 0.62, 0.24) * (att * ndl * flick * 0.42);
    }
    return sum;
}

/// Procedural gothic ashlar stone texture (brick lines, bevels, subtle weathering).
float3 shadeGothicStone(float3 wp, float3 n, float trimFlag, float bgFactor)
{
    // Project brick coordinates cleanly on front/side vs top faces
    float2 p2 = abs(n.y) > 0.6 ? wp.xz : (abs(n.x) > 0.6 ? wp.zy : wp.xy);
    float2 brickScale = trimFlag > 0.5 ? float2(1.4, 3.2) : float2(1.15, 2.2);
    float2 g = p2 * brickScale;
    float row = floor(g.y);
    g.x += frac(row * 0.5) * 0.5;
    float2 cell = frac(g);
    float2 id = floor(g);

    // Mortar lines & subtle per-stone value hash
    float mortar = smoothstep(0.035, 0.075, cell.x) * smoothstep(0.035, 0.075, 1.0 - cell.x)
                 * smoothstep(0.045, 0.095, cell.y) * smoothstep(0.045, 0.095, 1.0 - cell.y);
    float h = frac(sin(dot(id, float2(127.1, 311.7))) * 43758.5453);

    float3 stoneBase = trimFlag > 0.5
        ? lerp(float3(0.20, 0.19, 0.27), float3(0.27, 0.26, 0.35), h)
        : lerp(float3(0.14, 0.14, 0.21), float3(0.21, 0.20, 0.29), h);
    stoneBase *= lerp(0.68, 1.04, mortar);

    // Moonlight key from upper-right-front + soft indigo fill + warm lantern bounce!
    float3 moonKey = normalize(float3(0.32, -0.68, -0.66));
    float ndl = saturate(dot(n, moonKey) * 0.60 + 0.40);
    float upLight = saturate(-n.y * 0.5 + 0.5);
    float3 lit = stoneBase * (
        float3(0.48, 0.50, 0.68) * lerp(0.55, 1.12, upLight)
        + float3(0.86, 0.85, 1.02) * ndl
    );
    // Subtle moonlight sheen along top walking surfaces so platform edges read cleanly without glaring!
    if (n.y < -0.5) {
        lit += float3(0.06, 0.07, 0.13) * (0.45 + 0.55 * mortar);
    }
    lit += stoneBase * lanternBounceLight(wp, n);
    return lit * lerp(1.0, 0.76, bgFactor);
}

/// Emits 12 beveled 3D gothic stone platforms (coping trim slab + ashlar body = 48 corners, 24 tris each).
system platformer_level_mesh
    each meshlet m (48 corners, 24 triangles) of entity e (in PlatformerLevel pl)
    parts pl.count
{
    uint view = viewDrawing(view_find.found, view_find.drawing);
    bool seen = view != 0u && sceneMode == 0u && m.part < pl.count;
    m.setCounts(seen ? 48u : 0u, seen ? 24u : 0u);
    if (!seen) return;

    View v = get<View>(view - 1u);
    float4 b = platformBox(m.part); // minX, maxX, topY, height
    float hz = platformHalfDepth(m.part);

    // Sub-box 0: carved gothic coping trim slab at topY; Sub-box 1: recessed ashlar masonry body underneath
    float trimH = min(0.09, b.w * 0.35);
    float3 trimMin = float3(b.x - 0.05, b.z, -hz - 0.05);
    float3 trimMax = float3(b.y + 0.05, b.z + trimH, hz + 0.05);
    float3 bodyMin = float3(b.x, b.z + trimH, -hz);
    float3 bodyMax = float3(b.y, b.z + b.w, hz);

    for (uint i = m.thread; i < 48u; i += 32u) {
        bool isTrim = i < 24u;
        uint ci = isTrim ? i : (i - 24u);
        float3 p, n;
        float2 uv;
        boxCorner(ci, isTrim ? trimMin : bodyMin, isTrim ? trimMax : bodyMax, p, n, uv);
        m.setCorner(i, viewClip(v, p), uv, float2(isTrim ? 1.0 : 0.0, float(m.part)), float2(b.z, 0.0), p, n);
    }
    if (m.thread < 12u) {
        uint face = m.thread;
        uint base = face * 4u;
        m.setTriangle(face * 2u,      base, base + 1u, base + 2u);
        m.setTriangle(face * 2u + 1u, base, base + 2u, base + 3u);
    }
}

/// Shades the 3D gothic stone platforms with procedural ashlar masonry, lantern bounce, and live player drop-shadow!
[Opaque]
system platformer_level_look
    after platformer_sim
    each fragment px of entity e (in PlatformerLevel pl)
{
    uint view = view_find.found[0];
    View v = get<View>(view - 1u);

    float3 wp = px.worldPos;
    float3 n = normalize(px.normal);
    float trimFlag = px.local.x;
    float3 col = shadeGothicStone(wp, n, trimFlag, 0.0);

    // Crisp grounded landing shadow directly beneath the character on any platform top below her feet!
    PlatformerState ps = platformer_sim.state[0];
    if (n.y < -0.5) {
        float heightAbove = wp.y - ps.posVel.y; // positive when platform top is below character feet!
        if (heightAbove >= -0.05 && heightAbove < 4.5) {
            float dx = wp.x - ps.posVel.x;
            float dz = wp.z;
            float spread = 0.24 + max(heightAbove, 0.0) * 0.14;
            float sh = exp(-(dx * dx + dz * dz) / (spread * spread)) * exp(-max(heightAbove, 0.0) * 0.65);
            col *= lerp(1.0, 0.30, sh * 0.85);
        }
    }

    col = applyMist(col, v.eye.xyz, wp);
    merge float4(col, 1.0) into e.target;
}

/// Emits parallax background gothic stone columns, arch lintels, and glowing warm amber lanterns (72 corners, 36 tris each).
system platformer_bg_mesh
    each meshlet m (72 corners, 36 triangles) of entity e (in PlatformerBg bg)
    parts bg.count
{
    uint view = viewDrawing(view_find.found, view_find.drawing);
    bool seen = view != 0u && sceneMode == 0u && m.part < bg.count;
    m.setCounts(seen ? 72u : 0u, seen ? 36u : 0u);
    if (!seen) return;

    View v = get<View>(view - 1u);
    float4 p = bgPillarInfo(m.part); // x, baseY, z, height
    float x = p.x, by = p.y, z = p.z, h = p.w;

    // Sub-box 0: tall stone column shaft; Sub-box 1: upper gothic capital & lintel beam; Sub-box 2: glowing amber lantern!
    float3 colMin = float3(x - 0.34, by - h, z - 0.34);
    float3 colMax = float3(x + 0.34, by + 2.8, z + 0.34);
    float3 capMin = float3(x - 2.25, by - h - 0.48, z - 0.44);
    float3 capMax = float3(x + 2.25, by - h + 0.12, z + 0.44);
    float3 lanMin = float3(x - 0.12, -2.72, z - 0.60);
    float3 lanMax = float3(x + 0.12, -2.38, z - 0.38);

    for (uint i = m.thread; i < 72u; i += 32u) {
        uint sub = i / 24u;
        uint ci = i % 24u;
        float3 bMin = sub == 0u ? colMin : (sub == 1u ? capMin : lanMin);
        float3 bMax = sub == 0u ? colMax : (sub == 1u ? capMax : lanMax);
        float3 pos, n;
        float2 uv;
        boxCorner(ci, bMin, bMax, pos, n, uv);
        m.setCorner(i, viewClip(v, pos), uv, float2(float(sub), float(m.part)), float2(0.0, 0.0), pos, n);
    }
    for (uint face = m.thread; face < 18u; face += 32u) {
        uint base = face * 4u;
        m.setTriangle(face * 2u,      base, base + 1u, base + 2u);
        m.setTriangle(face * 2u + 1u, base, base + 2u, base + 3u);
    }
}

/// Shades the background gothic columns, capitals, and flickering warm amber lanterns.
[Opaque]
system platformer_bg_look
    each fragment px of entity e (in PlatformerBg bg)
{
    uint view = view_find.found[0];
    View v = get<View>(view - 1u);

    float3 wp = px.worldPos;
    float3 n = normalize(px.normal);
    float sub = px.local.x;
    float idx = px.local.y;

    float3 col;
    if (sub > 1.5) {
        // Warm flickering gothic wrought-iron lantern glow!
        float flick = 0.90 + 0.10 * sin(time * 7.5 + idx * 2.1);
        float2 c = abs(px.uv - float2(0.5, 0.5));
        float frame = step(0.40, max(c.x, c.y));
        float core = exp(-dot(c, c) * 6.0);
        float3 glow = lerp(float3(1.00, 0.58, 0.18), float3(1.00, 0.92, 0.65), core) * (1.25 * flick);
        col = lerp(glow, float3(0.09, 0.08, 0.12), frame);
    } else {
        col = shadeGothicStone(wp, n, sub > 0.5 ? 1.0 : 0.0, 1.0);
    }

    col = applyMist(col, v.eye.xyz, wp);
    merge float4(col, 1.0) into e.target;
}
