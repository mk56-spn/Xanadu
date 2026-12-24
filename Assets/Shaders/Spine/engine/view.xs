module engine.view;

// Views of the 3D world. An entity with a View is a camera. Axes are xanadu.space's: x right, y down, z ahead. The View with
// no Target is the main one. A View with a Target is used by draws into that surface only (a shadow map, a cubemap face).
//
//     prefab Camera { View; }
//     void MoveCamera(ref View v, Camera) { v = viewLooking(Player.position, Player.yaw, Player.pitch, 1.0); }
//     void Frame() { MoveCamera(); …; mesh.CutShapes(); }
//
// FindViews records which view each surface is drawn with. engine.mesh's CutShapes calls it.

public const float ViewNear = 0.05;
public const float ViewFar = 2000.0;
const uint MaxSurfaces = 256;

/// World to clip space as four rows (clip y up, depth 0 at ViewNear to 1 at ViewFar), the camera's position, and how many
/// pixels one unit covers at a distance of one unit.
public component View {
    float4 row0;
    float4 row1;
    float4 row2;
    float4 row3;
    float3 position;
    float pixelsPerUnit;
}

/// The main view and each surface's own, as entity id + 1; 0 is none.
[Scratch] singleton Views { uint main; uint ofSurface[MaxSurfaces]; }

/// Finds this frame's views. Call it after the cameras have moved.
public void FindViews()
{
    ClearViews();
    RecordViews();
}

[Threads(MaxSurfaces)] void ClearViews(uint i) { Views.ofSurface[i] = 0; Views.main = 0; }
void RecordViews(Entity e, View)
{
    if (has<Target>(e.id)) Views.ofSurface[get<Target>(e.id).target.id & (MaxSurfaces - 1)] = e.id + 1;
    else Views.main = e.id + 1;
}

/// The main view. False when there is none.
public bool mainView(out View v)
{
    v = {};
    if (Views.main == 0) return false;
    v = get<View>(Views.main - 1);
    return true;
}

/// In a look or geometry: the view of the surface being drawn, else the main view. False when there is neither.
public bool drawnView(out View v)
{
    uint own = Views.ofSurface[passSurface & (MaxSurfaces - 1)];
    if (own == 0) return mainView(v);
    v = get<View>(own - 1);
    return true;
}

/// The view from `position`, turned `yaw` about the vertical axis (0 looks along +z) and `pitch` down, with a vertical field
/// of view of `fov` radians on a 16:9 target 1080 pixels high.
public View viewLooking(float3 position, float yaw, float pitch, float fov)
{
    float3 ahead = float3(sin(yaw) * cos(pitch), sin(pitch), cos(yaw) * cos(pitch));
    float3 right = float3(cos(yaw), 0, -sin(yaw));
    float focal = 1 / tan(fov * 0.5);
    return perspective(position, ahead, right, float2(focal * 1080 / 1920, focal), 540);
}

/// Face `face` of a cube around `position` (+x, -x, +y, -y, +z, -z: the usual cubemap order), `pixels` across, 90 degrees wide.
public View viewFace(float3 position, uint face, float pixels)
{
    static const float3 aheads[6] = { float3(1, 0, 0), float3(-1, 0, 0), float3(0, 1, 0), float3(0, -1, 0), float3(0, 0, 1), float3(0, 0, -1) };
    static const float3 downs[6] = { float3(0, 1, 0), float3(0, 1, 0), float3(0, 0, -1), float3(0, 0, 1), float3(0, 1, 0), float3(0, 1, 0) };
    return perspective(position, aheads[face], cross(downs[face], aheads[face]), float2(1, 1), pixels * 0.5);
}

/// `focal` is the focal length across and down, in half targets; `halfHeight` is half the target's height in pixels.
View perspective(float3 position, float3 ahead, float3 right, float2 focal, float halfHeight)
{
    float3 down = cross(ahead, right);
    float a = ViewFar / (ViewFar - ViewNear), b = -ViewNear * a;
    View v;
    v.row0 = float4(right, -dot(right, position)) * focal.x;
    v.row1 = float4(-down, dot(down, position)) * focal.y;
    v.row2 = float4(ahead * a, -dot(ahead, position) * a + b);
    v.row3 = float4(ahead, -dot(ahead, position));
    v.position = position;
    v.pixelsPerUnit = focal.y * halfHeight;
    return v;
}

/// A view without perspective, along the unit vector `ahead` at `middle`: `across` units from the middle to each side, depth
/// 0..1 over `deep` units either way, on a target `pixels` across.
public View viewOrtho(float3 middle, float3 ahead, float across, float deep, float pixels)
{
    float3 side = abs(ahead.y) < 0.99 ? float3(0, -1, 0) : float3(0, 0, 1);
    float3 right = normalize(cross(side, ahead));
    float3 down = cross(ahead, right);
    float k = 1 / across;
    View v;
    v.row0 = float4(right, -dot(right, middle)) * k;
    v.row1 = float4(-down, dot(down, middle)) * k;
    v.row2 = float4(ahead * (0.5 / deep), 0.5 - dot(ahead, middle) * (0.5 / deep));
    v.row3 = float4(0, 0, 0, 1);
    v.position = middle;
    v.pixelsPerUnit = pixels * 0.5 * k;
    return v;
}

/// The view from `position` that looks along z of `rotation` (a unit quaternion), with a vertical field of view of `fov` radians.
public View viewPlaced(float3 position, float4 rotation, float fov)
{
    float focal = 1 / tan(fov * 0.5);
    return perspective(position, turn(rotation, float3(0, 0, 1)), turn(rotation, float3(1, 0, 0)), float2(focal * 1080 / 1920, focal), 540);
}

float3 turn(float4 q, float3 v)
{
    float3 t = 2 * cross(q.xyz, v);
    return v + q.w * t + cross(q.xyz, t);
}

/// The 2D world: x right and y down with `middle` in the middle, `zoom` pixels of a 1080 high target for a unit, and what has the larger z behind,
/// over 1,000 units either way.
public View viewFlat(float3 middle, float zoom)
{
    float2 k = float2(zoom / 960, zoom / 540);
    View v;
    v.row0 = float4(k.x, 0, 0, -middle.x * k.x);
    v.row1 = float4(0, -k.y, 0, middle.y * k.y);
    v.row2 = float4(0, 0, 0.0005, 0.5 - middle.z * 0.0005);
    v.row3 = float4(0, 0, 0, 1);
    v.position = middle;
    v.pixelsPerUnit = zoom;
    return v;
}

/// Whether any of a ball is in the picture of `v`: false only when all of it is past one side.
public bool canSee(View v, float3 middle, float radius)
{
    return inside(v.row3 + v.row0, middle, radius) && inside(v.row3 - v.row0, middle, radius) && inside(v.row3 + v.row1, middle, radius)
        && inside(v.row3 - v.row1, middle, radius) && inside(v.row2, middle, radius) && inside(v.row3 - v.row2, middle, radius);
}

bool inside(float4 plane, float3 middle, float radius) { return dot(plane, float4(middle, 1)) >= -radius * length(plane.xyz); }

/// World point `p` in clip space.
public float4 viewClip(View v, float3 p)
{
    float4 h = float4(p, 1);
    return float4(dot(v.row0, h), dot(v.row1, h), dot(v.row2, h), dot(v.row3, h));
}

/// The way the eye looks through screen point `uv` (0..1, y down), one unit ahead: `position + viewRay(v, uv) * d` is the
/// point `d` ahead of the eye along it. A view with perspective.
public float3 viewRay(View v, float2 uv)
{
    float across = length(v.row0.xyz), down = length(v.row1.xyz);
    float2 ndc = float2(uv.x * 2 - 1, 1 - uv.y * 2);
    return v.row3.xyz + v.row0.xyz * (ndc.x / (across * across)) + v.row1.xyz * (ndc.y / (down * down));
}

/// How many pixels something `size` units wide at `p` covers.
public float viewPixels(View v, float3 p, float size) { return size * v.pixelsPerUnit / max(dot(v.row3, float4(p, 1)), ViewNear); }
