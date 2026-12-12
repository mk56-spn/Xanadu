module misc.walk;
use engine.input;
use engine.view;
use engine.mesh;
use render.lit;
use render.surfaces;
use render.frame;
use render.forward;
use render.lights.clustered;

// WALK: a test bed for lighting on shapes (Docs/xslang/lighting.md). A 200 m by 200 m ground, a walker you move with
// WASD or a pad's left stick (Q and E or the right stick turn; the binds are Assets/ShaderData/misc/walk_binds.xsd), and a place built of boxes: a house lit only through its door and window (bounced light, leaks),
// a portico (an overhang over a row of columns), stairs to a platform, a pergola of thin slats (striped penumbrae),
// a block knocked askew; some spheres, a Bézier canopy, five lamps and the sun. Every thing is a shape
// (engine/mesh.xs), lit by render/forward.xs; each slot's technique is a dropdown.
// Units are metres; space is xanadu.space's, y down, so up is -y.
//
// Open it with ./run.sh shaders --open=Spine/misc/walk (click the preview to give it the keys).

public const float WalkHalf = 100.0;
const uint WalkBlocks = 59u;

pool Buffer walkBinds[1] { type: Bind, rows: 16, file: "misc/walk_binds" };

/// How fast the walker goes (m/s) and turns (radians a second).
[Default(5)] uniform float pace;
[Default(1.6)] uniform float turnRate;
/// Where the eye sits behind and above the walker (m), how far it tips down, its field of view (radians, top to bottom).
[Default(7, 3.5)] uniform float2 eyeBehind;
[Default(0.35)] uniform float eyeTip;
[Default(1.0)] uniform float fov;

/// What walks.
public tag Walker;

/// One thread, once: the eye, the ground, the walker, the place, the things in it and the lights.
system walk_start
    once
{
    list uint state[1];   // the eye's id + 1
    if (state[0] != 0u) return;

    let eye = spawn;
    add View() to eye;
    state[0] = eye.id + 1u;
    for (uint i = 0u; i < walkBinds.rows; i++) {
        Bind row = walkBinds[i];
        if (!bindWorks(row)) continue;
        let bind = spawn;
        add Bind(action: row.action, key: row.key, buttons: row.buttons, push: row.push, padButtons: row.padButtons, padAxis: row.padAxis) to bind;
    }

    let ground = spawn;
    add SheetSurface to ground;
    add Size(size: float2(WalkHalf * 2.0, WalkHalf * 2.0)) to ground;
    add Transform(offset: float3(0.0, 0.0, 0.0), scale: 1.0, angles: float3(1.5707963, 0.0, 0.0)) to ground;
    add Cuts(cells: uint2(1u, 1u)) to ground;
    add Finish(albedo: float4(0.45, 0.45, 0.43, 1.0), roughness: 0.85, metal: 0.0) to ground;
    add Target(frameTarget()) to ground;

    let walker = spawn;
    add Walker to walker;
    add CapsuleSurface to walker;
    add Radius(r: 0.3) to walker;
    add Length(l: 1.2) to walker;
    add Transform(offset: float3(0.0, -0.9, 0.0), scale: 1.0, angles: float3(0.0, 0.0, 0.0)) to walker;
    add Cuts(cells: uint2(16u, 8u)) to walker;
    add Finish(albedo: float4(0.85, 0.35, 0.2, 1.0), roughness: 0.5, metal: 0.0) to walker;
    add Target(frameTarget()) to walker;

    // Looks for the blocks: plaster, stone, wood, terracotta, steel (colour, roughness; steel is the metal).
    static const float4 looks[5] = {
        float4(0.85, 0.82, 0.76, 0.9), float4(0.62, 0.6, 0.56, 0.75), float4(0.42, 0.28, 0.16, 0.6),
        float4(0.62, 0.3, 0.2, 0.8), float4(0.9, 0.9, 0.92, 0.25)
    };
    // Each block twice: its low corner (x, up, z) and its turn about the up axis, then its high corner and its look.
    static const float4 walkBlocks[118] = {
        // the house: back wall
        float4(-14.0, 0.0, 15.7, 0.0), float4(-6.0, 3.5, 16.0, 0.0),
        // side wall
        float4(-14.0, 0.0, 8.3, 0.0), float4(-13.7, 3.5, 15.7, 0.0),
        // window wall, either side of the window and under and over it
        float4(-6.3, 0.0, 8.3, 0.0), float4(-6.0, 3.5, 11.0, 0.0),
        float4(-6.3, 0.0, 13.0, 0.0), float4(-6.0, 3.5, 15.7, 0.0),
        float4(-6.3, 0.0, 11.0, 0.0), float4(-6.0, 1.0, 13.0, 0.0),
        float4(-6.3, 2.4, 11.0, 0.0), float4(-6.0, 3.5, 13.0, 0.0),
        // front wall, either side of the door and over it
        float4(-14.0, 0.0, 8.0, 0.0), float4(-11.0, 3.5, 8.3, 0.0),
        float4(-9.5, 0.0, 8.0, 0.0), float4(-6.0, 3.5, 8.3, 0.0),
        float4(-11.0, 2.4, 8.0, 0.0), float4(-9.5, 3.5, 8.3, 0.0),
        // roof, overhanging
        float4(-14.4, 3.5, 7.6, 0.0), float4(-5.6, 3.8, 16.4, 3.0),
        // portico columns
        float4(-2.25, 0.0, 19.75, 0.0), float4(-1.75, 4.0, 20.25, 1.0),
        float4(-2.25, 0.0, 23.75, 0.0), float4(-1.75, 4.0, 24.25, 1.0),
        float4(-0.25, 0.0, 19.75, 0.0), float4(0.25, 4.0, 20.25, 1.0),
        float4(-0.25, 0.0, 23.75, 0.0), float4(0.25, 4.0, 24.25, 1.0),
        float4(1.75, 0.0, 19.75, 0.0), float4(2.25, 4.0, 20.25, 1.0),
        float4(1.75, 0.0, 23.75, 0.0), float4(2.25, 4.0, 24.25, 1.0),
        float4(3.75, 0.0, 19.75, 0.0), float4(4.25, 4.0, 20.25, 1.0),
        float4(3.75, 0.0, 23.75, 0.0), float4(4.25, 4.0, 24.25, 1.0),
        float4(5.75, 0.0, 19.75, 0.0), float4(6.25, 4.0, 20.25, 1.0),
        float4(5.75, 0.0, 23.75, 0.0), float4(6.25, 4.0, 24.25, 1.0),
        float4(7.75, 0.0, 19.75, 0.0), float4(8.25, 4.0, 20.25, 1.0),
        float4(7.75, 0.0, 23.75, 0.0), float4(8.25, 4.0, 24.25, 1.0),
        float4(9.75, 0.0, 19.75, 0.0), float4(10.25, 4.0, 20.25, 1.0),
        float4(9.75, 0.0, 23.75, 0.0), float4(10.25, 4.0, 24.25, 1.0),
        float4(11.75, 0.0, 19.75, 0.0), float4(12.25, 4.0, 20.25, 1.0),
        float4(11.75, 0.0, 23.75, 0.0), float4(12.25, 4.0, 24.25, 1.0),
        float4(13.75, 0.0, 19.75, 0.0), float4(14.25, 4.0, 20.25, 1.0),
        float4(13.75, 0.0, 23.75, 0.0), float4(14.25, 4.0, 24.25, 1.0),
        // portico roof
        float4(-2.6, 4.0, 19.4, 0.0), float4(14.6, 4.4, 24.6, 1.0),
        // stairs
        float4(6.0, 0.0, 8.0, 0.0), float4(10.0, 0.25, 8.4, 1.0),
        float4(6.0, 0.0, 8.4, 0.0), float4(10.0, 0.5, 8.8, 1.0),
        float4(6.0, 0.0, 8.8, 0.0), float4(10.0, 0.75, 9.2, 1.0),
        float4(6.0, 0.0, 9.2, 0.0), float4(10.0, 1.0, 9.6, 1.0),
        float4(6.0, 0.0, 9.6, 0.0), float4(10.0, 1.25, 10.0, 1.0),
        float4(6.0, 0.0, 10.0, 0.0), float4(10.0, 1.5, 10.4, 1.0),
        float4(6.0, 0.0, 10.4, 0.0), float4(10.0, 1.75, 10.8, 1.0),
        float4(6.0, 0.0, 10.8, 0.0), float4(10.0, 2.0, 11.2, 1.0),
        // platform and parapet
        float4(6.0, 0.0, 11.2, 0.0), float4(10.0, 2.0, 15.0, 1.0),
        float4(6.0, 2.0, 14.8, 0.0), float4(10.0, 3.0, 15.0, 1.0),
        // pergola posts, beams, slats
        float4(1.9, 0.0, 0.9, 0.0), float4(2.1, 2.8, 1.1, 2.0),
        float4(7.9, 0.0, 0.9, 0.0), float4(8.1, 2.8, 1.1, 2.0),
        float4(1.9, 0.0, 4.9, 0.0), float4(2.1, 2.8, 5.1, 2.0),
        float4(7.9, 0.0, 4.9, 0.0), float4(8.1, 2.8, 5.1, 2.0),
        float4(1.8, 2.8, 0.9, 0.0), float4(8.2, 3.0, 1.1, 2.0),
        float4(1.8, 2.8, 4.9, 0.0), float4(8.2, 3.0, 5.1, 2.0),
        float4(2.2, 3.0, 0.7, 0.0), float4(2.3, 3.15, 5.3, 2.0),
        float4(2.7, 3.0, 0.7, 0.0), float4(2.8, 3.15, 5.3, 2.0),
        float4(3.2, 3.0, 0.7, 0.0), float4(3.3, 3.15, 5.3, 2.0),
        float4(3.7, 3.0, 0.7, 0.0), float4(3.8, 3.15, 5.3, 2.0),
        float4(4.2, 3.0, 0.7, 0.0), float4(4.3, 3.15, 5.3, 2.0),
        float4(4.7, 3.0, 0.7, 0.0), float4(4.8, 3.15, 5.3, 2.0),
        float4(5.2, 3.0, 0.7, 0.0), float4(5.3, 3.15, 5.3, 2.0),
        float4(5.7, 3.0, 0.7, 0.0), float4(5.8, 3.15, 5.3, 2.0),
        float4(6.2, 3.0, 0.7, 0.0), float4(6.3, 3.15, 5.3, 2.0),
        float4(6.7, 3.0, 0.7, 0.0), float4(6.8, 3.15, 5.3, 2.0),
        float4(7.2, 3.0, 0.7, 0.0), float4(7.3, 3.15, 5.3, 2.0),
        float4(7.7, 3.0, 0.7, 0.0), float4(7.8, 3.15, 5.3, 2.0),
        // a block turned, and a steel one
        float4(-5.0, 0.0, 0.0, 0.6), float4(-3.0, 1.0, 1.0, 1.0),
        float4(11.0, 0.0, -2.0, 0.0), float4(12.0, 3.0, -1.0, 4.0)
    };
    for (uint i = 0u; i < WalkBlocks; i++) {
        float4 lo = walkBlocks[i * 2u], hi = walkBlocks[i * 2u + 1u];
        uint look = uint(hi.w);
        let block = spawn;
        add BoxSurface to block;
        add Extent(size: float3(hi.x - lo.x, hi.y - lo.y, hi.z - lo.z)) to block;
        add Transform(offset: float3(lo.x + hi.x, -(lo.y + hi.y), lo.z + hi.z) * 0.5, scale: 1.0,
            angles: float3(0.0, lo.w, 0.0)) to block;
        add Finish(albedo: float4(looks[look].rgb, 1.0), roughness: looks[look].w, metal: look == 4u ? 1.0 : 0.0) to block;
        add Target(frameTarget()) to block;
    }

    // Spheres: where (middle; up is -y), radius, colour, roughness, metal. A mirror, a gold one, one in the house,
    // one under the portico, one under the pergola.
    static const float4 balls[5] = {
        float4(-3.0, -1.0, 4.0, 1.0), float4(1.0, -0.6, 12.0, 0.6), float4(-10.0, -0.8, 13.0, 0.8),
        float4(6.0, -1.0, 22.0, 1.0), float4(5.0, -0.4, 3.0, 0.4)
    };
    static const float4 ballLooks[5] = {
        float4(0.95, 0.95, 0.95, 0.05), float4(1.0, 0.78, 0.34, 0.25), float4(0.9, 0.9, 0.9, 0.9),
        float4(0.8, 0.1, 0.1, 0.5), float4(0.15, 0.3, 0.9, 0.4)
    };
    static const float metals[5] = { 1.0, 1.0, 0.0, 0.0, 0.0 };
    for (uint i = 0u; i < 5u; i++) {
        let ball = spawn;
        add SphereSurface to ball;
        add Radius(r: balls[i].w) to ball;
        add Transform(offset: balls[i].xyz, scale: 1.0, angles: float3(0.0, 0.0, 0.0)) to ball;
        add Cuts(cells: uint2(16u, 8u)) to ball;
        add Finish(albedo: float4(ballLooks[i].rgb, 1.0), roughness: ballLooks[i].w, metal: metals[i]) to ball;
        add Target(frameTarget()) to ball;
    }

    // A ring standing on its edge and a tube standing up, ahead of the walker.
    let ring = spawn;
    add TorusSurface to ring;
    add Radius(r: 1.2) to ring;
    add Thickness(t: 0.35) to ring;
    add Transform(offset: float3(3.0, -1.55, 6.0), scale: 1.0, angles: float3(1.5707963, 0.0, 0.0)) to ring;
    add Cuts(cells: uint2(32u, 12u)) to ring;
    add Finish(albedo: float4(0.9, 0.6, 0.2, 1.0), roughness: 0.3, metal: 1.0) to ring;
    add Target(frameTarget()) to ring;
    let tube = spawn;
    add CylinderSurface to tube;
    add Radius(r: 0.6) to tube;
    add Length(l: 2.4) to tube;
    add Transform(offset: float3(-1.5, -1.2, 9.0), scale: 1.0, angles: float3(0.0, 0.0, 0.0)) to tube;
    add Cuts(cells: uint2(24u, 2u)) to tube;
    add Finish(albedo: float4(0.3, 0.7, 0.4, 1.0), roughness: 0.5, metal: 0.0) to tube;
    add Target(frameTarget()) to tube;

    // A flag on the wind: a shape written one point at a time (walk_flag).
    let flag = spawn;
    add FlagCloth to flag;
    add Transform(offset: float3(-5.0, -2.6, 8.0), scale: 1.0, angles: float3(0.0, 0.9, 0.0)) to flag;
    add Finish(albedo: float4(0.85, 0.15, 0.2, 1.0), roughness: 0.6, metal: 0.0) to flag;
    add Target(frameTarget()) to flag;

    // A canopy: a 6 m patch lying flat (its z turns to up), its middle raised and its corners let down.
    float4 net[16];
    for (uint j = 0u; j < 4u; j++)
        for (uint k = 0u; k < 4u; k++) {
            bool inner = (j == 1u || j == 2u) && (k == 1u || k == 2u);
            bool corner = (j == 0u || j == 3u) && (k == 0u || k == 3u);
            net[j * 4u + k] = float4((float(k) / 3.0 - 0.5) * 6.0, (float(j) / 3.0 - 0.5) * 6.0, inner ? 2.5 : (corner ? -1.0 : 0.6), 0.0);
        }
    let canopy = spawn;
    add PatchSurface to canopy;
    add ControlPoints(points: net) to canopy;
    add Transform(offset: float3(15.0, -2.5, 8.0), scale: 1.0, angles: float3(1.5707963, 0.0, 0.0)) to canopy;
    add Cuts(cells: uint2(8u, 8u)) to canopy;
    add Finish(albedo: float4(0.8, 0.75, 0.65, 1.0), roughness: 0.35, metal: 0.0) to canopy;
    add Target(frameTarget()) to canopy;

    // Lamps: two under the portico, one on the platform, one in the house, one under the pergola (where, up is -y;
    // colour times strength; reach).
    static const float4 lampsAt[5] = {
        float4(2.0, -3.4, 22.0, 12.0), float4(10.0, -3.4, 22.0, 12.0), float4(8.0, -3.0, 13.0, 10.0),
        float4(-12.0, -2.5, 14.0, 10.0), float4(5.0, -2.5, 3.0, 8.0)
    };
    static const float3 glows[5] = {
        float3(20.0, 16.0, 10.0), float3(8.0, 12.0, 20.0), float3(15.0, 4.5, 13.5), float3(10.0, 7.0, 4.0),
        float3(3.0, 10.0, 7.0)
    };
    for (uint i = 0u; i < 5u; i++) {
        let lamp = spawn;
        add PointLight to lamp;
        add Transform(offset: lampsAt[i].xyz, scale: 1.0, angles: float3(0.0, 0.0, 0.0)) to lamp;
        add Glow(colour: glows[i], reach: lampsAt[i].w) to lamp;
        add Radius(r: 0.25) to lamp;
    }
}

/// The walker: the stick moves it over the ground (never off it), the second stick's x turns it; the eye follows behind.
system walk_move
    after walk_start, input_actions
    each entity e (inout Transform t) with Walker
{
    float2 stick = float2(0.0, 0.0);
    float turning = 0.0;
    uint input = input_ingest.state[0];
    if (input != 0u && has<Actions>(input - 1u)) {
        Actions a = get<Actions>(input - 1u);
        stick = actionStick(a);
        turning = actionStick2(a).x;
    }
    float yaw = t.angles.y + turning * turnRate * dt;
    float3 ahead = float3(sin(yaw), 0.0, cos(yaw));
    float3 right = float3(cos(yaw), 0.0, -sin(yaw));
    float3 at = t.offset + (right * stick.x - ahead * stick.y) * pace * dt;
    float limit = WalkHalf - 0.3;
    t.offset = float3(clamp(at.x, -limit, limit), at.y, clamp(at.z, -limit, limit));
    t.angles = float3(0.0, yaw, 0.0);

    uint eye = walk_start.state[0];
    if (eye == 0u || !has<View>(eye - 1u)) return;
    float3 standing = float3(t.offset.x, 0.0, t.offset.z) - ahead * eyeBehind.x + float3(0.0, -eyeBehind.y, 0.0);
    *at<View>(eye - 1u) = viewLooking(standing, yaw, eyeTip, fov);
}

/// The flag's cloth, 4 m by 2.4 m: each point of a 24 x 16 grid placed in its own space, a wave running along it that
/// grows away from the pole (u 0). The compiler cuts it into meshlets, places it by its Transform and finds normals.
public tag FlagCloth;

system walk_flag
    each point v of grid (24, 16) of entity e with FlagCloth
{
    float lift = v.uv.x;
    float wave = sin(v.uv.x * 7.0 - time * 4.0) * 0.35 * lift;
    v.place(float3(v.uv.x * 4.0, (v.uv.y - 0.5) * 2.4 + wave * 0.2, wave));
}
