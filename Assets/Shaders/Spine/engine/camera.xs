module engine.camera;
using engine.place as place;
using engine.view as view;

// Cameras: entities that say where the world is looked at from, 2D (Flat) or 3D (Eye). What a camera does is the components it has:
//
//     cmd.Spawn(camera.FlatCamera, camera.Follow(target: player, dead: float3(80, 40, 0), ahead: 0.3), camera.Within(float3(0, 0, 0), float3(9000, 2000, 0)));
//     cmd.Spawn(Tree, place.Position(float3(400, 900, 0)), camera.InWorld(float2(120, 300)));    // drawn where it stands in the world
//     void Frame() { MoveThings(); camera.Run(); }
//
// - Run works out every camera, then what is seen. Call it after things have moved and before mesh.CutShapes. Things that move in a
//   FixedStep are followed at the frame's own time when they are place.Smooth.
// - The Camera of the highest priority is in charge. When another is, what is seen goes over to it in its `blend` seconds, also in
//   the middle of going over to one before.
// - A Flat camera's place is the point in the middle of the target, and `zoom` how many pixels of a 1080 high target a unit is. An Eye looks
//   along its own z.
// - A place that is followed, framed or eased to is the same at every frame rate.
// - engine.camera has the main View (engine.view) for what is drawn in 3D: don't spawn another without a Target.

public component Camera { uint priority = 1; float blend = 0.5; }
public component Flat { float zoom = 1; }
public component Eye { float fov = 1; }

public prefab FlatCamera { Camera; Flat; place.Position; }
public prefab EyeCamera { Camera; Eye; place.Position; place.Rotation; }

/// Goes after an entity. `dead` is how far that may go from the middle, each way, before the camera moves. `ahead` looks so many seconds in
/// front of it. It is 95% there after `time`. `offset` is where the camera stands from it: in the camera's own axes
/// for an Eye, or in the target's when it also LooksAt something, so behind a car stays behind it.
/// What follows `ahead` is Run's own; set `kept` to false after a jump, and it starts afresh from there.
public component Follow {
    Entity target = ENTITY_NONE;
    float3 offset;
    float3 dead;
    float time = 0.3;
    float ahead;
    bool kept;
    float3 last; float3 goal; float3 pace; float3 at;
    bool turned; float4 axes;
}

/// Keeps every entity with a Framed in the picture, `margin` times as much as they need: a Flat camera by its zoom, between `furthest` and
/// `closest`, an Eye by going back.
public component Frames {
    float margin = 1.2;
    float furthest = 0.1;
    float closest = 1;
    float time = 0.4;
    bool kept;
    float3 goal; float3 at;
    float needs; float has;         // the logarithm of the zoom or of the distance
}
public component Framed { float radius = 1; }

/// The camera stays in this box: a Flat one with all it shows, or in its middle when it shows more, an Eye with its place.
public component Within { float3 least; float3 most; }

/// Turns an Eye to an entity.
public component LooksAt { Entity target = ENTITY_NONE; float time = 0.2; bool kept; }

/// Goes to a zoom in `time`, as fast in as out.
public component Zooms { float to = 1; float time = 0.4; }

/// A smooth line through up to 32 points, and an entity that is on it: `at` 1.5 is half way from the second point to the third. Not only for cameras.
public component Path { float4 points[32]; uint count; bool closed; }
public component OnPath { Entity path = ENTITY_NONE; float at; }

/// A thing of the 2D world, `size` units across and down around its place: its DrawRect is where a Flat camera sees it. Out of the picture it costs no draw.
public component InWorld { float2 size; }

/// What is seen: the camera in charge, `id` + 1 of it, or on the way to it. Without the shake.
public singleton Main {
    uint camera; bool flat;
    float3 position; float zoom = 1; float4 rotation = float4(0, 0, 0, 1); float fov = 1;
    // What there was of a difference when the last camera took charge.
    float3 fromPosition; float fromZoom; float4 fromRotation = float4(0, 0, 0, 1); float fromFov;
    float blend; float blended;
}

/// How hard it shakes at most, in pixels of a 1080 high target for a Flat camera and radians for an Eye, how fast, and how long the hardest lasts.
public singleton Shake {
    float pixels = 40; float turn = 0.04; float speed = 18; float time = 0.8;
    uint added; float left; float3 now;
}

singleton Charge { uint best; uint id; }
singleton Gathered { int leastX; int leastY; int leastZ; int mostX; int mostY; int mostZ; }
prefab LensView { view.View; }
singleton Lens : LensView { }

const float GroupUnits = 1024;      // to a unit: places are put together as whole numbers

// ── Using them ──

/// Shakes what is seen, 0 to 1. More shakes together shake harder, and it dies away. Any system may call it.
public void shake(float strength) { Shake.added += uint(saturate(strength) * 1000); }

/// The point of the 2D world in the middle of what is seen, shake and all.
public float2 middle() { return Main.position.xy + Shake.now.xy; }

/// Target pixels for a unit of the 2D world.
public float pixelsPerUnit() { return Main.zoom * screenSize.y / 1080; }

/// A point of the 2D world in pixels of the target, and back.
public float2 toScreen(float2 at) { return (at - middle()) * pixelsPerUnit() + screenSize * 0.5; }
public float2 toWorld(float2 pixel) { return (pixel - screenSize * 0.5) / pixelsPerUnit() + middle(); }

/// The DrawRect of something `size` units across and down around `at`.
public DrawRect rectOf(float2 at, float2 size) { return DrawRect(float4(toScreen(at - size * 0.5), size * pixelsPerUnit())); }

/// Whether any of a circle of the 2D world is seen.
public bool sees(float2 at, float radius)
{
    float2 far = abs(toScreen(at) - screenSize * 0.5) - screenSize * 0.5;
    return max(far.x, far.y) < radius * pixelsPerUnit();
}

/// Point `at` of a path: Catmull-Rom, so through its points.
public float3 pathPoint(Path* path, float at)
{
    uint count = path->count;
    if (count == 0) return float3(0, 0, 0);
    if (path->closed) at -= float(count) * floor(at / float(count));
    else at = clamp(at, 0, float(count - 1));
    int i = int(floor(at));
    float t = at - float(i);
    float3 a = pathCorner(path, i - 1), b = pathCorner(path, i), c = pathCorner(path, i + 1), d = pathCorner(path, i + 2);
    return 0.5 * (2 * b + (c - a) * t + (2 * a - 5 * b + 4 * c - d) * t * t + (3 * b - a - 3 * c + d) * t * t * t);
}

float3 pathCorner(Path* path, int i)
{
    int count = int(path->count);
    return path->points[path->closed ? (i + count) % count : clamp(i, 0, count - 1)].xyz;
}

/// Where something at `x` is after this frame that goes after a goal which went from `from` to `to` in it, 95% there after `time`: the exact
/// answer, so that ten short frames are one long one.
public float3 chase(float3 x, float3 from, float3 to, float time) { return chaseFor(dt, x, from, to, time); }

float3 chaseFor(float passed, float3 x, float3 from, float3 to, float time)
{
    if (time <= 0 || passed <= 0) return time <= 0 ? to : x;
    float rate = 3 / time;
    float3 behind = (to - from) / (passed * rate);
    return to - behind + (x - from + behind) * exp(-rate * passed);
}

// ── A frame ──

public void Run()
{
    PutOnPaths();
    FollowTargets();
    EmptyGroup();
    GatherGroup();
    FrameGroup();
    EaseZooms();
    StayWithin();
    TurnToTargets();
    FindBest();
    FindCharge();
    TakeCharge();
    MoveShake();
    WriteLens();
    PlaceInWorld();
}

void PutOnPaths(in OnPath on, ref place.Position p)
{
    if (on.path.id != ENTITY_NONE.id && has<Path>(on.path.id)) p.position = pathPoint(at<Path>(on.path.id), on.at);
}

void FollowTargets(Entity e, ref Follow f, ref place.Position p)
{
    if (f.target.id == ENTITY_NONE.id || !isAlive(f.target)) return;
    float3 now = place.shown(f.target.id).position;
    if (!f.kept) {
        f.last = f.goal = f.at = now;
        f.turned = false;
        f.pace = float3(0, 0, 0);
        f.kept = true;
    }
    else if (dt > 0) {
        // A long frame is taken in short parts, as what is ahead doesn't move in a straight line.
        uint parts = clamp(uint(ceil(dt * 240 - 0.01)), 1, 32);
        float passed = dt / float(parts);
        float3 pace = (now - f.last) / dt;
        for (uint i = 1; i <= parts; i++) {
            float3 was = f.goal + f.pace * f.ahead, there = lerp(f.last, now, float(i) / float(parts));
            // The pace is eased, so that a turn swings the view round and doesn't flick it.
            f.pace = lerp(pace, f.pace, exp(-6 * passed));
            f.goal = clamp(f.goal, there - f.dead, there + f.dead);
            f.at = chaseFor(passed, f.at, was, f.goal + f.pace * f.ahead, f.time);
        }
        f.last = now;
    }
    float4 axes = float4(0, 0, 0, 1);
    if (has<LooksAt>(e.id)) {
        axes = place.shown(f.target.id).rotation;
        if (f.turned && f.time > 0) axes = between(axes, f.axes, exp(-3 * dt / f.time));
        f.axes = axes;
        f.turned = true;
    }
    else if (has<Eye>(e.id)) axes = get<place.Rotation>(e.id).rotation;
    p.position = f.at + place.turn(axes, f.offset);
}

void EmptyGroup()
{
    Gathered.leastX = Gathered.leastY = Gathered.leastZ = 0x7FFFFFFF;
    Gathered.mostX = Gathered.mostY = Gathered.mostZ = -0x7FFFFFFF;
}

void GatherGroup(Entity e, in Framed f)
{
    float3 p = place.shown(e.id).position;
    int3 least = int3(floor((p - f.radius) * GroupUnits)), most = int3(ceil((p + f.radius) * GroupUnits));
    Gathered.leastX = min(Gathered.leastX, least.x);
    Gathered.leastY = min(Gathered.leastY, least.y);
    Gathered.leastZ = min(Gathered.leastZ, least.z);
    Gathered.mostX = max(Gathered.mostX, most.x);
    Gathered.mostY = max(Gathered.mostY, most.y);
    Gathered.mostZ = max(Gathered.mostZ, most.z);
}

void FrameGroup(Entity e, ref Frames f, ref place.Position p)
{
    if (Gathered.mostX < Gathered.leastX) return;
    float3 least = float3(Gathered.leastX, Gathered.leastY, Gathered.leastZ) / GroupUnits, most = float3(Gathered.mostX, Gathered.mostY, Gathered.mostZ) / GroupUnits;
    float3 middle = (least + most) * 0.5, half = max((most - least) * 0.5 * f.margin, 1e-4);
    bool flat = has<Flat>(e.id);
    float needs = flat ? log(clamp(min(960 / half.x, 540 / half.y), f.furthest, f.closest)) : log(length(half) / tan(get<Eye>(e.id).fov * 0.5));
    if (!f.kept) {
        f.goal = f.at = middle;
        f.needs = f.has = needs;
        f.kept = true;
    }
    f.at = chase(f.at, f.goal, middle, f.time);
    f.has = chase(float3(f.has, 0, 0), float3(f.needs, 0, 0), float3(needs, 0, 0), f.time).x;
    f.goal = middle;
    f.needs = needs;
    p.position = flat ? float3(f.at.xy, p.position.z) : f.at - place.turn(get<place.Rotation>(e.id).rotation, float3(0, 0, exp(f.has)));
    if (!flat) return;
    // Behind a group that spreads fast it still shows them all.
    float3 reach = max(max(most - f.at, f.at - least), 1e-4);
    at<Flat>(e.id)->zoom = clamp(min(exp(f.has), min(960 / reach.x, 540 / reach.y)), f.furthest, f.closest);
}

void EaseZooms(ref Flat f, in Zooms z)
{
    float to = log(max(z.to, 1e-4));
    f.zoom = exp(chase(float3(log(max(f.zoom, 1e-4)), 0, 0), float3(to, 0, 0), float3(to, 0, 0), z.time).x);
}

void StayWithin(Entity e, in Within w, ref place.Position p)
{
    float3 half = has<Flat>(e.id) ? float3(float2(960, 540) / get<Flat>(e.id).zoom, 0) : float3(0, 0, 0);
    float3 least = w.least + half, most = w.most - half, middle = (w.least + w.most) * 0.5;
    p.position = float3(least.x > most.x ? middle.x : clamp(p.position.x, least.x, most.x),
        least.y > most.y ? middle.y : clamp(p.position.y, least.y, most.y), least.z > most.z ? middle.z : clamp(p.position.z, least.z, most.z));
}

void TurnToTargets(ref LooksAt l, ref place.Rotation r, in place.Position p)
{
    if (l.target.id == ENTITY_NONE.id || !isAlive(l.target)) return;
    float3 way = place.shown(l.target.id).position - p.position;
    float flat = length(way.xz);
    if (flat + abs(way.y) < 1e-5) return;
    // About y first and then down or up, so the horizon stays level.
    float4 to = place.turnThen(place.turned(float3(-atan2(way.y, flat), 0, 0)).rotation, place.turned(float3(0, atan2(way.x, way.z), 0)).rotation);
    r.rotation = l.kept && l.time > 0 ? between(to, r.rotation, exp(-3 * dt / l.time)) : to;
    l.kept = true;
}

/// From `a` to `b`, the short way.
float4 between(float4 a, float4 b, float k) { return normalize(lerp(a, dot(a, b) < 0 ? -b : b, k)); }

// ── Which is seen ──

void FindBest(in Camera c)
{
    if (c.priority > 0) Charge.best = max(Charge.best, c.priority);
}

/// Of those of the highest priority, the one with the highest id.
void FindCharge(Entity e, in Camera c, place.Position)
{
    if (c.priority > 0 && c.priority == Charge.best) Charge.id = max(Charge.id, e.id + 1);
}

void TakeCharge()
{
    uint now = Charge.id;
    Charge.best = 0;
    Charge.id = 0;
    if (now == 0) return;
    uint id = now - 1;
    place.Place at = place.placeOf(id);
    bool flat = has<Flat>(id);
    float zoom = flat ? get<Flat>(id).zoom : 1, fov = flat ? 1 : get<Eye>(id).fov;
    if (Main.camera != now) {
        // Between 2D and 3D, and to the first there is, it cuts.
        Main.blend = Main.camera == 0 || Main.flat != flat ? 0 : get<Camera>(id).blend;
        Main.blended = 0;
        Main.fromPosition = Main.position - at.position;
        Main.fromZoom = log(Main.zoom / zoom);
        Main.fromFov = Main.fov - fov;
        Main.fromRotation = place.turnThen(float4(-at.rotation.xyz, at.rotation.w), Main.rotation);
        Main.camera = now;
        Main.flat = flat;
    }
    Main.blended = min(Main.blended + dt, Main.blend);
    float x = Main.blend > 0 ? Main.blended / Main.blend : 1;
    float left = 1 - x * x * (3 - 2 * x);
    Main.position = at.position + Main.fromPosition * left;
    Main.zoom = zoom * exp(Main.fromZoom * left);
    Main.fov = fov + Main.fromFov * left;
    Main.rotation = normalize(place.turnThen(at.rotation, between(float4(0, 0, 0, 1), Main.fromRotation, left)));
}

/// A smooth line through random heights from -1 to 1.
float wobble(float t, uint which)
{
    float i = floor(t), f = t - i;
    return lerp(height(i, which), height(i + 1, which), f * f * (3 - 2 * f));
}

float height(float i, uint which) { return frac(sin(i * 127.1 + float(which) * 311.7) * 43758.5453) * 2 - 1; }

void MoveShake()
{
    Shake.left = min(max(Shake.left - dt / max(Shake.time, 1e-3), 0) + float(Shake.added) / 1000, 1);
    Shake.added = 0;
    float hard = Shake.left * Shake.left, t = time * Shake.speed;
    Shake.now = float3(wobble(t, 1), wobble(t, 2), wobble(t, 3)) * hard * (Main.flat ? Shake.pixels / Main.zoom : Shake.turn);
}

void WriteLens(ref view.View v, Lens)
{
    if (Main.camera == 0) return;
    if (Main.flat) v = view.viewFlat(float3(middle(), Main.position.z), Main.zoom);
    else v = view.viewPlaced(Main.position, place.turnThen(place.turned(Shake.now).rotation, Main.rotation), Main.fov);
}

void PlaceInWorld(Entity e, ref DrawRect r, in InWorld w, place.Position)
{
    place.Place p = place.shown(e.id);
    r = rectOf(p.position.xy, w.size * p.scale);
}
