module learn.render;
using engine.input;
using engine.mesh as mesh;
using engine.view as view;
using engine.place as place;
using render.scene as scene;
using render.shapes as shapes;
using render.lights as lights;

// The lighting library on a place to walk in: a 200 m ground, a walker you move with WASD or the left stick (Q and E or
// the right stick turn), a house lit only through its door and window, a portico, stairs to a platform, a pergola of
// thin slats, a block knocked askew, spheres, a ring, a tube, a Bézier canopy, a flag, five lamps and the sun.
// Units are metres; space is xanadu.space's, y down, so up is -y.

component Walk { float yaw; }
tag Walker;
tag Flag;

prefab Camera { view.View; }
prefab Block : mesh.BoxShape { shapes.Material; scene.sceneTarget(); }
prefab Ball : mesh.SphereShape { shapes.Material; scene.sceneTarget(); }
prefab Person : mesh.CapsuleShape { place.Rotation; Walker; Walk; shapes.Material; scene.sceneTarget(); }
prefab Ground : mesh.SheetShape { shapes.Material; scene.sceneTarget(); }
prefab Ring : mesh.TorusShape { shapes.Material; scene.sceneTarget(); }
prefab Tube : mesh.CylinderShape { shapes.Material; scene.sceneTarget(); }
prefab Canopy : mesh.PatchShape { shapes.Material; scene.sceneTarget(); }
prefab Banner { Flag; scene.LitMesh; place.Position; shapes.Material; scene.sceneTarget(); }

const float GroundHalf = 100;
const uint BlockCount = 59;
const uint KeyE = 8, KeyQ = 20, KeyS = 22, KeyW = 26;

/// How fast the walker goes (m/s) and turns (radians a second).
[Default(5)] uniform float pace;
[Default(1.6)] uniform float turnRate;
/// Where the eye sits behind and above the walker (m), how far it tips down, its field of view (radians, top to bottom).
[Default(7, 3.5)] uniform float2 eyeBehind;
[Default(0.35)] uniform float eyeTip;
[Default(1.0)] uniform float fieldOfView;

void Start()
{
    cmd.Spawn(Camera);
    cmd.Spawn(Ground, mesh.SheetSize(float2(GroundHalf * 2, GroundHalf * 2)),
        place.turned(float3(1.5707963, 0, 0)), shapes.Material(float3(0.45, 0.45, 0.43), 0.85, 0));
    cmd.Spawn(Person, mesh.Radius(0.3), mesh.Length(1.2), place.Position(float3(0, -0.9, 0)),
        shapes.Material(float3(0.85, 0.35, 0.2), 0.5, 0));

    // Plaster, stone, wood, terracotta, steel: colour and roughness. Steel is the metal.
    static const float4 kinds[5] = {
        float4(0.85, 0.82, 0.76, 0.9), float4(0.62, 0.6, 0.56, 0.75), float4(0.42, 0.28, 0.16, 0.6),
        float4(0.62, 0.3, 0.2, 0.8), float4(0.9, 0.9, 0.92, 0.25)
    };
    // Each block twice: its low corner (x, up, z) and its turn about the up axis, then its high corner and its kind.
    static const float4 Blocks[118] = {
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
    for (uint i = 0; i < BlockCount; i++) {
        float4 low = Blocks[i * 2], high = Blocks[i * 2 + 1];
        uint kind = uint(high.w);
        cmd.Spawn(Block, mesh.BoxSize(float3(high.x - low.x, high.y - low.y, high.z - low.z)),
            place.Position(float3(low.x + high.x, -(low.y + high.y), low.z + high.z) * 0.5), place.turned(float3(0, low.w, 0)),
            shapes.Material(kinds[kind].rgb, kinds[kind].w, kind == 4 ? 1 : 0));
    }

    // Spheres (middle, radius): a mirror, a gold one, one in the house, one under the portico, one under the pergola.
    static const float4 balls[5] = {
        float4(-3, -1, 4, 1), float4(1, -0.6, 12, 0.6), float4(-10, -0.8, 13, 0.8), float4(6, -1, 22, 1), float4(5, -0.4, 3, 0.4)
    };
    static const float4 ballColours[5] = {
        float4(0.95, 0.95, 0.95, 0.05), float4(1, 0.78, 0.34, 0.25), float4(0.9, 0.9, 0.9, 0.9), float4(0.8, 0.1, 0.1, 0.5),
        float4(0.15, 0.3, 0.9, 0.4)
    };
    static const float metals[5] = { 1, 1, 0, 0, 0 };
    for (uint i = 0; i < 5; i++)
        cmd.Spawn(Ball, mesh.Radius(balls[i].w), place.Position(balls[i].xyz),
            shapes.Material(ballColours[i].rgb, ballColours[i].w, metals[i]));

    // A ring standing on its edge and a tube standing up.
    cmd.Spawn(Ring, mesh.Radius(1.2), mesh.Thickness(0.35), place.Position(float3(3, -1.55, 6)), place.turned(float3(1.5707963, 0, 0)),
        shapes.Material(float3(0.9, 0.6, 0.2), 0.3, 1));
    cmd.Spawn(Tube, mesh.Radius(0.6), mesh.Length(2.4), place.Position(float3(-1.5, -1.2, 9)),
        shapes.Material(float3(0.3, 0.7, 0.4), 0.5, 0));

    // A 6 m patch lying flat (its z turns to up), its middle raised and its corners let down.
    mesh.ControlPoints net = {};
    for (uint j = 0; j < 4; j++)
        for (uint k = 0; k < 4; k++) {
            bool inner = (j == 1 || j == 2) && (k == 1 || k == 2);
            bool corner = (j == 0 || j == 3) && (k == 0 || k == 3);
            net.points[j * 4 + k] = float4((k / 3.0 - 0.5) * 6, (j / 3.0 - 0.5) * 6, inner ? 2.5 : (corner ? -1.0 : 0.6), 0);
        }
    cmd.Spawn(Canopy, net, place.Position(float3(15, -2.5, 8)), place.turned(float3(1.5707963, 0, 0)),
        shapes.Material(float3(0.8, 0.75, 0.65), 0.35, 0));

    cmd.Spawn(Banner, place.Position(float3(-5, -2.6, 8)), place.turned(float3(0, 0.9, 0)),
        shapes.Material(float3(0.85, 0.15, 0.2), 0.6, 0));

    // Lamps: two under the portico, one on the platform, one in the house, one under the pergola (where, reach).
    static const float4 lampsAt[5] = {
        float4(2, -3.4, 22, 12), float4(10, -3.4, 22, 12), float4(8, -3, 13, 10), float4(-12, -2.5, 14, 10), float4(5, -2.5, 3, 8)
    };
    static const float3 lampColours[5] = {
        float3(20, 16, 10), float3(8, 12, 20), float3(15, 4.5, 13.5), float3(10, 7, 4), float3(3, 10, 7)
    };
    for (uint i = 0; i < 5; i++)
        cmd.Spawn(lights.Lamp, lights.PointLight(lampColours[i], lampsAt[i].w, 0.25), place.Position(lampsAt[i].xyz));
}

void Frame()
{
    MoveWalker();
    FollowWalker();
    scene.LightScene();
}

/// WASD or the left stick moves it over the ground, never off it; Q and E or the right stick turn.
void MoveWalker(ref place.Position t, ref place.Rotation r, ref Walk w, Walker)
{
    float2 stick = Pad.sticks.xy;
    if (keyHeld(KeyA)) stick.x -= 1;
    if (keyHeld(KeyD)) stick.x += 1;
    if (keyHeld(KeyW)) stick.y -= 1;
    if (keyHeld(KeyS)) stick.y += 1;
    float turning = Pad.sticks.z + (keyHeld(KeyE) ? 1 : 0) - (keyHeld(KeyQ) ? 1 : 0);
    w.yaw += turning * turnRate * dt;
    float3 ahead = float3(sin(w.yaw), 0, cos(w.yaw)), right = float3(cos(w.yaw), 0, -sin(w.yaw));
    float3 at = t.position + (right * stick.x - ahead * stick.y) * pace * dt;
    float limit = GroundHalf - 0.3;
    t.position = float3(clamp(at.x, -limit, limit), at.y, clamp(at.z, -limit, limit));
    r = place.turned(float3(0, w.yaw, 0));
}

singleton CameraPlace { float3 position; float yaw; }

void FollowWalker()
{
    FindWalker();
    AimCamera();
}

void FindWalker(in place.Position t, in Walk w, Walker)
{
    CameraPlace.yaw = w.yaw;
    CameraPlace.position = float3(t.position.x, 0, t.position.z) - float3(sin(w.yaw), 0, cos(w.yaw)) * eyeBehind.x + float3(0, -eyeBehind.y, 0);
}

void AimCamera(ref view.View v, Camera) { v = view.viewLooking(CameraPlace.position, CameraPlace.yaw, eyeTip, fieldOfView); }

/// The flag's cloth, 4 m by 2.4 m: a wave runs along it that grows away from the pole.
[Grid(24, 16)]
float3 PlaceBanner(GridPoint p, Flag, scene.LitMesh)
{
    float wave = sin(p.uv.x * 7 - time * 4) * 0.35 * p.uv.x;
    return float3(p.uv.x * 4, (p.uv.y - 0.5) * 2.4 + wave * 0.2, wave);
}
