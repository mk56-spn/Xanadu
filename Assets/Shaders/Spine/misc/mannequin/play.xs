module misc.mannequin.play;
use engine.view;
use engine.input;
use misc.mannequin.data;
use misc.mannequin.platformer;
use misc.mannequin.rig;
use misc.mannequin.face;
use misc.mannequin.head;
use misc.mannequin.hands;
use misc.mannequin.stage;

// PS1 Fighter Mannequin (Bayonetta / BlazBlue proportions) in a black-to-purple dress,
// sculpted low-poly black hair, analytic SVG-shape face, and 27-bone GPU skinned rig
// on a checkerboard test floor with atmospheric mist.
//
// Run directly:
//   ./run.sh game --stack=misc/mannequin/play
// Or open in the Shader IDE:
//   ./run.sh shaders --open=Spine/misc/mannequin/play

/// Camera preset angles for inspection.
[Options("Front 3/4|Front|Side|Back|Close-Up Face|Face 3/4|Face Profile|Top of Head|Full Orbit|Hands")]
[Default(0)] uniform uint camMode;

/// Extra manual camera yaw (radians), pitch (radians), and zoom multiplier.
[Default(0.0)] uniform float camYawOffset;
[Default(0.0)] uniform float camPitchOffset;
[Default(1.0)] uniform float camZoom;

/// PS1 facet blend: 0 = smooth normals, 1 = pure flat PS1 polygon facets.
[Default(0.58)] uniform float ps1Facet;

/// Draw rig skeleton overlay (0 = off, 1 = on).
[Default(0.0)] uniform float showBones;

/// Component carrying the mannequin's active meshlet count (pairs mannequin_mesh <-> mannequin_look).
public component MannequinMesh {
    uint meshlets;
    uint verts;
    uint bones;
    uint pad;
}

/// Component for optional 3D bone-debug overlay meshlet.
public component RigDebugOverlay {
    uint bones;
    uint pad0;
    uint pad1;
    uint pad2;
}

/// Spawns the eye, checkerboard floor, 2D platformer level/background, rigged mannequin, bone overlay, and stage composite.
system mannequin_start
    once
{
    list uint state[1];        // eye entity id + 1
    list float2 orbit[1];      // interactive pointer drag yaw, pitch (Studio Showcase mode)
    list uint levelSpawned[2]; // platformer level + gothic background entities (safe across hot-reloads!)

    if (levelSpawned[0] == 0u || !has<PlatformerLevel>(levelSpawned[0] - 1u)) {
        let lvl = spawn;
        add PlatformerLevel(count: PlatformCount, pad0: 0u, pad1: 0u, pad2: 0u) to lvl;
        add Target(stageTarget()) to lvl;
        levelSpawned[0] = lvl.id + 1u;
    }
    if (levelSpawned[1] == 0u || !has<PlatformerBg>(levelSpawned[1] - 1u)) {
        let bg = spawn;
        add PlatformerBg(count: BgPillarCount, pad0: 0u, pad1: 0u, pad2: 0u) to bg;
        add Target(stageTarget()) to bg;
        levelSpawned[1] = bg.id + 1u;
    }

    if (state[0] != 0u) return;

    let eye = spawn;
    add View() to eye;
    state[0] = eye.id + 1u;
    orbit[0] = float2(0.0, 0.0);

    let floorEnt = spawn;
    add CheckerFloor(halfExtent: 45.0, pad0: 0.0, pad1: 0.0, pad2: 0.0) to floorEnt;
    add Target(stageTarget()) to floorEnt;

    uint4 meta = mannequinMeta[0];
    let girl = spawn;
    add MannequinMesh(meshlets: min(meta.y, MaxMannequinMeshlets), verts: min(meta.x, MaxMannequinVerts), bones: min(meta.z, MaxMannequinBones), pad: 0u) to girl;
    add Target(stageTarget()) to girl;

    let bonesEnt = spawn;
    add RigDebugOverlay(bones: min(meta.z, MaxMannequinBones), pad0: 0u, pad1: 0u, pad2: 0u) to bonesEnt;
    add Target(stageTarget()) to bonesEnt;

    let comp = spawn;
    add StageComposite to comp;
    add Reads(stageBuf.claim()) to comp;
    add DrawRect(rect: float4(0.0, 0.0, 1920.0, 1080.0)) to comp;
    add Target(FinalFrame) to comp;
}

/// Updates camera: smooth side-scrolling 2.5D follow cam in Platformer mode, or orbit/preset cam in Studio mode.
system mannequin_camera
    after mannequin_start, input_ingest, platformer_sim
    once
{
    uint eyeSlot = mannequin_start.state[0];
    if (eyeSlot == 0u || !has<View>(eyeSlot - 1u)) return;

    if (sceneMode == 0u) {
        PlatformerState ps = platformer_sim.state[0];
        float yaw = camYawOffset;
        float pitch = clamp(0.055 + camPitchOffset, -0.35, 0.55);
        float dist = 12.0 / max(camZoom, 0.25);
        float3 target = float3(ps.cam.x, ps.cam.y, 0.0);
        float3 ahead = float3(sin(yaw) * cos(pitch), sin(pitch), cos(yaw) * cos(pitch));
        float3 eyePos = target - ahead * dist;
        *at<View>(eyeSlot - 1u) = viewLooking(eyePos, yaw, pitch, 0.52);
        return;
    }

    // Optional left-drag orbit in live Studio Showcase viewer
    uint inp = input_ingest.state[0];
    if (inp != 0u && has<Pointer>(inp - 1u)) {
        Pointer p = get<Pointer>(inp - 1u);
        if ((p.held & 1u) != 0u) {
            float2 o = mannequin_start.orbit[0];
            o.x += p.moved.x * 0.006;
            o.y = clamp(o.y + p.moved.y * 0.004, -0.55, 0.65);
            mannequin_start.orbit[0] = o;
        }
    }

    float yaw = 0.0;
    float pitch = 0.12;
    float dist = 3.00;
    float3 target = float3(0.0, -0.96 + LegHeightDrop * 0.5, 0.0);
    float fov = 0.68;

    if (camMode == 0u) {
        // Heroic Front 3/4 view (shows silhouette, waist inset, legs, face & hair sweep!)
        yaw = -0.40;
        pitch = 0.08;
        dist = 2.90;
        target = float3(0.0, -0.97 + LegHeightDrop * 0.5, 0.0);
    } else if (camMode == 1u) {
        // Straight Front orthographic-feel view
        yaw = 0.0;
        pitch = 0.05;
        dist = 2.95;
        target = float3(0.0, -0.97 + LegHeightDrop * 0.5, 0.0);
    } else if (camMode == 2u) {
        // Clean Profile Side view (shows S-curve, bust/waist/hip, calf contour, nose & back hair!)
        yaw = -1.52;
        pitch = 0.06;
        dist = 2.90;
        target = float3(0.0, -0.97 + LegHeightDrop * 0.5, 0.0);
    } else if (camMode == 3u) {
        // Back 3/4 view (shows layered back hair, shoulder straps, waist cinch, skirt pleats!)
        yaw = 2.72;
        pitch = 0.10;
        dist = 2.90;
        target = float3(0.0, -0.97 + LegHeightDrop * 0.5, 0.0);
    } else if (camMode == 4u) {
        // Close-Up Face & Head portrait shot
        yaw = -0.18;
        pitch = 0.03;
        dist = 0.75;
        target = float3(0.0, -1.638 + LegHeightDrop, -0.02);
        fov = 0.56;
    } else if (camMode == 5u) {
        // Close-Up 3/4 Face inspection (shows cheek/jaw curve & nose projection!)
        yaw = -0.62;
        pitch = 0.03;
        dist = 0.74;
        target = float3(0.0, -1.638 + LegHeightDrop, -0.01);
        fov = 0.56;
    } else if (camMode == 6u) {
        // Close-Up Side Profile inspection (shows nose, lips, chin, jawline & forehead profile!)
        yaw = -1.48;
        pitch = 0.02;
        dist = 0.74;
        target = float3(0.0, -1.638 + LegHeightDrop, 0.00);
        fov = 0.56;
    } else if (camMode == 7u) {
        // High-angle Top-of-Head inspection (shows crown dome, hair part, bangs root blend!)
        yaw = -0.22;
        pitch = 0.76;
        dist = 0.72;
        target = float3(0.0, -1.675 + LegHeightDrop, 0.00);
        fov = 0.56;
    } else if (camMode == 8u) {
        // Full 360 turntable orbit
        yaw = time * 0.55;
        pitch = 0.10;
        dist = 2.95;
        target = float3(0.0, -0.97 + LegHeightDrop * 0.5, 0.0);
    } else {
        // Close-Up Hands inspection (shows sculpted palm + 5 separated fingers!)
        yaw = -0.82;
        pitch = 0.12;
        dist = 0.44;
        target = float3(0.25, -0.93 + LegHeightDrop, -0.04);
        fov = 0.52;
    }

    float2 drag = mannequin_start.orbit[0];
    yaw += camYawOffset + drag.x;
    pitch = clamp(pitch + camPitchOffset + drag.y, -0.45, 0.85);
    dist /= max(camZoom, 0.25);

    // viewLooking(at, yaw, pitch, fov) looks along ahead = (sin(yaw)*cos(pitch), sin(pitch), cos(yaw)*cos(pitch)).
    // So placing the eye at target - ahead * dist looks squarely at `target`!
    float3 ahead = float3(sin(yaw) * cos(pitch), sin(pitch), cos(yaw) * cos(pitch));
    float3 eyePos = target - ahead * dist;
    // Keep camera above floor
    eyePos.y = min(eyePos.y, -0.12);
    *at<View>(eyeSlot - 1u) = viewLooking(eyePos, yaw, pitch, fov);
}

/// GPU meshlet assembly for the skinned mannequin (up to 64 corners, 92 triangles per meshlet).
system mannequin_mesh
    each meshlet m (64 corners, 92 triangles) of entity e (in MannequinMesh mm)
    parts mm.meshlets
{
    uint view = viewDrawing(view_find.found, view_find.drawing);
    bool seen = view != 0u && m.part < mm.meshlets;
    if (!seen) {
        m.setCounts(0u, 0u);
        return;
    }
    MeshletDesc d = mannequinMeshlets[m.part];
    uint vc = min(d.vertCount, 64u);
    uint tc = min(d.triCount, 92u);
    m.setCounts(vc, tc);

    View v = get<View>(view - 1u);
    BoneMat headM = mannequin_rig.skin[BoneHead];
    float3 crownWhorl = matPoint(headM, float3(0.0, -1.765, 0.008));
    float3 headAxisX = normalize(matDir(headM, float3(1.0, 0.0, 0.0)));
    float3 headCenterW = matPoint(headM, float3(0.0, -1.65, 0.0));
    for (uint i = m.thread; i < vc; i += 32u) {
        uint vid = mannequinVidx[d.vertOffset + i];
        SkinnedVert sv = mannequin_skin.verts[vid];
        float3 wp = sv.posMat.xyz;
        float3 wn = sv.normShade.xyz;
        // Seat the hair cap cleanly 12mm lower in head-local space (safe under ANY world position & facing rotation!):
        if (vid >= 1006u) {
            wp += matDir(headM, float3(0.0, 0.012, 0.0));
            if (vid <= 1021u) {
                wp = crownWhorl;
                wn = normalize(matDir(headM, float3(0.0, -1.0, 0.0)));
            } else if (vid == 1022u || vid == 1023u || vid == 1024u || vid == 1036u || vid == 1037u
                || vid == 1038u || vid == 1039u || vid == 1040u || vid == 1052u || vid == 1053u) {
                wp += matDir(headM, float3(0.0, 0.006, 0.010));
            } else if (vid == 1054u || vid == 1055u || vid == 1056u || vid == 1068u || vid == 1069u
                || vid == 1070u || vid == 1071u || vid == 1072u || vid == 1084u || vid == 1085u) {
                wp += matDir(headM, float3(0.0, 0.002, 0.022));
            } else if (vid == 1057u || vid == 1067u || vid == 1073u || vid == 1083u) {
                float sideAmt = dot(wp - headCenterW, headAxisX);
                wp -= headAxisX * (sideAmt * 0.06);
                wp += matDir(headM, float3(0.0, 0.0, 0.010));
            }
        }
        // Pack seamless radial (cos, sin) into UV for hair verts so cylindrical strand texturing never has a wrap seam!
        float2 uvOut = sv.uvParam.xy;
        if (vid >= 1006u) {
            float ang = sv.uvParam.x * 6.2831853;
            uvOut = float2(cos(ang), sin(ang));
        }
        // Pack material id + baked shade into `local`, and extra params into `rectSize`!
        m.setCorner(i, viewClip(v, wp), uvOut, float2(sv.posMat.w, sv.normShade.w), sv.uvParam.zw, wp, wn);
    }
    for (uint i = m.thread; i < tc; i += 32u) {
        uint packed = mannequinTris[d.triOffset + i];
        uint a = packed & 0xFFu;
        uint b = (packed >> 8u) & 0xFFu;
        uint c = (packed >> 16u) & 0xFFu;
        // Skip old generated head (134..235) and mitten hands (546..585, 636..675); replaced live by head.xs & hands.xs!
        uint vidA = mannequinVidx[d.vertOffset + a];
        if ((vidA >= 134u && vidA <= 235u) || (vidA >= 546u && vidA <= 585u) || (vidA >= 636u && vidA <= 675u)) {
            a = 0u;
            b = 0u;
            c = 0u;
        }
        m.setTriangle(i, a, b, c);
    }
}

/// PS1-styled mannequin look:
///   - Porcelain/matte mannequin skin with subtle studio key, cool bounce, and crisp rim light
///   - Solid black dress with subtle purple top-to-bottom gradient & pleat rim sheen
///   - Jet-black sculpted hair with anime/PS1 indigo-violet anisotropic specular band
///   - Razor-sharp analytic SVG-shape vector face on the front head region
///   - Atmospheric distance mist matching the stage
[Opaque]
system mannequin_look
    each fragment px of entity e (in MannequinMesh mm)
{
    uint view = view_find.found[0];
    View v = get<View>(view - 1u);

    float3 wp = px.worldPos;
    float3 toEye = normalize(v.eye.xyz - wp);

    // Hardware derivatives in uniform control flow for PS1 faceted normal blend & SVG face AA
    float3 dpx = ddx(wp);
    float3 dpy = ddy(wp);
    float3 flatN = cross(dpx, dpy);
    float flatLen = length(flatN);
    flatN = flatLen > 1e-8 ? (flatN / flatLen) : normalize(px.normal);

    float3 smoothN = normalize(px.normal);
    if (dot(smoothN, toEye) < 0.0) smoothN = -smoothN;
    if (dot(flatN, smoothN) < 0.0) flatN = -flatN;

    // Keep the face, neck, and hair smooth relative to live rig height (invariant to jumping/platform height!)
    float matId = px.local.x;
    float shadeAo = saturate(px.local.y);
    float faceMask = (matId < 1.0) ? saturate(px.rectSize.x) : 0.0;
    float3 neckJoint = mannequin_rig.jointHead[BoneNeck].xyz;
    float aboveNeck = -(wp.y - neckJoint.y);
    float neckSmooth = (matId < 1.5) ? smoothstep(-0.04, 0.04, aboveNeck) : 0.0;
    float hairSmooth = (matId >= 2.5 && matId < 3.5) ? 0.90 : 0.0;
    float facetAmt = lerp(ps1Facet, ps1Facet * 0.12, max(max(faceMask, neckSmooth), hairSmooth));
    float3 n = normalize(lerp(smoothN, flatN, facetAmt));

    // Three-point stylized PS1 studio lighting (engine space: -y is up, -z is front)
    float3 keyDir  = normalize(float3(-0.52, -0.64, -0.56)); // upper front-right key
    float3 fillDir = normalize(float3( 0.68, -0.22, -0.70)); // soft cool left fill
    float3 rimDir  = normalize(float3( 0.25, -0.52,  0.82)); // crisp cool-violet back rim

    float ndlKey = dot(n, keyDir);
    float keyTerm = saturate(ndlKey * 0.58 + 0.42);
    keyTerm = lerp(keyTerm, smoothstep(0.20, 0.78, keyTerm), 0.30);
    float fillTerm = saturate(dot(n, fillDir) * 0.5 + 0.5);
    float hemi = saturate(-n.y * 0.5 + 0.5);
    float fresnel = pow(1.0 - saturate(dot(n, toEye)), 3.0);
    float rimTerm = pow(saturate(dot(n, rimDir) * 0.5 + 0.5), 2.0) * fresnel;

    // Evaluate face SVG in uniform control flow so fwidth is always valid
    float3 skinBase = float3(0.95, 0.85, 0.79); // warm ivory skin matching head.xs
    float3 faceAlbedo = evalFaceSvg(px.uv, skinBase);

    float3 col;
    if (matId < 1.5) {
        // Skin & Body (0): shared warm Bloodstained/FF8 painterly skin shader + crisp diagonal chin cast shadow on neck
        float3 albedo = lerp(skinBase, faceAlbedo, faceMask);
        float3 relNeck = wp - neckJoint;
        float chinShadow = smoothstep(0.025, 0.095, aboveNeck) * smoothstep(0.055, -0.02, length(relNeck.xz));
        float aoWithChin = shadeAo * (1.0 - chinShadow * 0.52);
        col = shadeAnimeSkin(albedo, n, toEye, aoWithChin, faceMask);
    } else if (matId < 2.5) {
        // Dress (2): SOLID BLACK with a SLIGHT purple top-to-bottom gradient!
        float gradT = saturate(px.rectSize.x);
        float pleatHint = px.rectSize.y;

        // Top bodice: deep obsidian black; Hem: deep black-plum / subtle midnight violet
        float3 dressTop = float3(0.024, 0.022, 0.032);
        float3 dressBot = float3(0.072, 0.034, 0.118);
        float3 dressAlbedo = lerp(dressTop, dressBot, smoothstep(0.08, 0.98, gradT));

        float3 lit = dressAlbedo * (
            float3(0.48, 0.44, 0.58) * lerp(0.65, 1.08, hemi)
            + float3(1.10, 1.00, 1.22) * keyTerm
            + float3(0.24, 0.18, 0.34) * fillTerm
        );

        // Subtle dark silk sheen + refined cool-violet rim so black dress separates cleanly from mist!
        float3 hKey = normalize(keyDir + toEye);
        float spec = pow(saturate(dot(n, hKey)), 26.0) * (0.60 + 0.40 * pleatHint);
        lit += lerp(float3(0.06, 0.05, 0.09), float3(0.13, 0.07, 0.21), gradT) * spec;
        lit += lerp(float3(0.10, 0.08, 0.18), float3(0.20, 0.11, 0.32), gradT) * fresnel * 0.55;
        lit += float3(0.14, 0.09, 0.24) * rimTerm * 0.65;
        col = lit * lerp(0.78, 1.04, shadeAo);
    } else if (matId < 3.5) {
        // Hair (3): unified strand-textured Bloodstained anime hair matching sculpted bangs in head.xs!
        float strandT = saturate(px.rectSize.x);
        float ridge = px.rectSize.y;
        // Seamless radial azimuth decoded from interpolated (cos, sin) — zero wrap seam around crown or back!
        float az = atan2(px.uv.y, px.uv.x);
        float strandPhase = az * 24.0;
        // Align crown halo height with the sculpted bangs (haloT=0.34 right at the upper crown curve!)
        float haloT = saturate(strandT * 2.25);
        // Subtle macro lock-bundle shading matching the sculpted bang borders (fades smoothly to 1.0 at crown whorl)
        float bundle = 0.5 + 0.5 * cos(az * 12.0);
        float crownFade = smoothstep(0.06, 0.24, strandT);
        float edgeDark = lerp(1.0, lerp(0.70, 1.06, smoothstep(0.05, 0.35, bundle)), crownFade);
        col = shadeAnimeHair(n, toEye, strandPhase, strandT, haloT, ridge, edgeDark, shadeAo);
    } else {
        // Shoes (4): sleek glossy black patent/leather fighter heels with subtle dark-plum sole accent!
        float isUpper = saturate(px.rectSize.x);
        float3 shoeBase = lerp(float3(0.085, 0.030, 0.125), float3(0.026, 0.024, 0.036), isUpper);
        float3 lit = shoeBase * (
            float3(0.50, 0.48, 0.60) * lerp(0.65, 1.10, hemi)
            + float3(1.10, 1.04, 1.20) * keyTerm
        );
        float3 hKey = normalize(keyDir + toEye);
        float spec = pow(saturate(dot(n, hKey)), 42.0);
        lit += float3(0.28, 0.24, 0.36) * spec * (0.5 + 0.5 * isUpper);
        lit += float3(0.16, 0.11, 0.26) * fresnel * 0.65;
        col = lit * lerp(0.76, 1.04, shadeAo);
    }

    col = applyMist(col, v.eye.xyz, wp);
    merge float4(col, 1.0) into e.target;
}

/// Optional 3D bone skeleton overlay (toggled via `showBones > 0.5`) — renders thin diamond sticks per bone.
system rig_debug_mesh
    each meshlet m (32 corners, 32 triangles) of entity e (in RigDebugOverlay rd)
    parts rd.bones
{
    uint view = viewDrawing(view_find.found, view_find.drawing);
    bool active = view != 0u && showBones > 0.5 && m.part < rd.bones;
    if (!active) {
        m.setCounts(0u, 0u);
        return;
    }
    m.setCounts(6u, 8u);
    View v = get<View>(view - 1u);
    float3 a = mannequin_rig.jointHead[m.part].xyz;
    float3 b = mannequin_rig.jointTail[m.part].xyz;
    float3 d = b - a;
    float len = max(length(d), 1e-4);
    float3 dir = d / len;
    float3 up = abs(dir.y) < 0.9 ? float3(0.0, 1.0, 0.0) : float3(1.0, 0.0, 0.0);
    float3 u = normalize(cross(dir, up));
    float3 w = normalize(cross(dir, u));
    float r = clamp(len * 0.085, 0.006, 0.022);
    float3 mid = a + d * 0.22;

    if (m.thread < 6u) {
        float3 p = a;
        if (m.thread == 1u) p = b;
        else if (m.thread == 2u) p = mid + u * r;
        else if (m.thread == 3u) p = mid + w * r;
        else if (m.thread == 4u) p = mid - u * r;
        else if (m.thread == 5u) p = mid - w * r;
        float4 cp = viewClip(v, p);
        // X-ray rig overlay: pull depth just in front of near plane so every bone is visible through the mesh
        cp.z = cp.w * 0.002;
        m.setCorner(m.thread, cp, float2(0.0, 0.0), float2(float(m.part), 0.0), float2(1.0, 1.0), p, dir);
    }
    if (m.thread == 0u) {
        m.setTriangle(0u, 0u, 2u, 3u);
        m.setTriangle(1u, 0u, 3u, 4u);
        m.setTriangle(2u, 0u, 4u, 5u);
        m.setTriangle(3u, 0u, 5u, 2u);
        m.setTriangle(4u, 1u, 3u, 2u);
        m.setTriangle(5u, 1u, 4u, 3u);
        m.setTriangle(6u, 1u, 5u, 4u);
        m.setTriangle(7u, 1u, 2u, 5u);
    }
}

[Opaque]
system rig_debug_look
    each fragment px of entity e (in RigDebugOverlay rd)
{
    merge float4(0.95, 0.45, 0.98, 1.0) into e.target;
}
