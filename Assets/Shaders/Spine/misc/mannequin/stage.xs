module misc.mannequin.stage;
use engine.view;
use misc.mannequin.rig;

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

Entity stageTarget() { return stageBuf.claim(); }

/// Atmospheric mist colour by elevation (cool twilight slate-lavender so black dress & hair pop cleanly).
float3 mistSky(float3 rayDir)
{
    // Engine space: -y is up, +y is down.
    float up = saturate(-rayDir.y);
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

/// Large flat checkerboard floor quad (2 triangles at y = 0).
system stage_floor_mesh
    each meshlet m (4 corners, 2 triangles) of entity e (in CheckerFloor cf)
{
    uint view = viewDrawing(view_find.found, view_find.drawing);
    bool seen = view != 0u;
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
    Entity surf = { r.id, 1u };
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
