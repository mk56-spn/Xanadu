module engine.place;

// Where a thing is, how it is turned and how big it is. Shapes, touch, physics, particles, lights and a game's own systems
// all read these three components, and they are always the place in the world:
//
//     prefab Ship { place.Position; place.Rotation; }
//     void Fly(ref place.Position p, in Speed s) { p.position += s.speed * dt; }
//
// A child in the entity tree with a Local is carried by its parent:
//
//     Entity gun = cmd.SpawnChild(ship, Gun, place.Local(position: float3(0, 1, 2)));
//     void Frame() { MoveShips(); place.Follow(); mesh.CutShapes(); }
//
// Follow works the child's place out from its parent's. Write a child's Local to move it, not its Position. The steps of a
// FixedStep follow by themselves, before anything else in the step; in Frame call Follow after things have moved.
//
// - A child without a Local isn't carried.
// - A physics body with a Local goes where its parent takes it and pushes others. Without one it moves freely.
// - Given another parent, a child keeps its Local and so jumps to the same place on the new one. To stay where it is,
//   give it localOf(child, parent) in the same command.
// - Let go with cmd.RemoveChild, it stays where it is. When its parent is deleted, it and all it carries are too.
// - A turned parent turns its children, a big one makes them bigger. A size is one number, so nothing is ever sheared.
//
// Follow is one dispatch however deep the tree is: each child walks up to the first ancestor that isn't carried. A world with
// no Local dispatches nothing.

public component Position { float3 position; }

/// A unit quaternion. See turned and turnedBy.
public component Rotation { float4 rotation = float4(0, 0, 0, 1); }

public component Scale { float scale = 1; }

/// A child's place on its parent. `on` is Follow's: the parent that carries it.
public component Local { float3 position; float scale = 1; float4 rotation = float4(0, 0, 0, 1); Entity on = ENTITY_NONE; }

/// Draws a thing that moves in the FixedStep between its last two steps, at the frame's own time, so it moves evenly at
/// every frame rate. Read it with shown; shapes do. `kept` false starts afresh from where it is: set it after a jump.
public component Smooth { float3 position; bool kept; float4 rotation; float scale; }

/// The three as one value.
public struct Place {
    float3 position;
    float scale;
    float4 rotation;
};

// ── Turning ──

/// `angles` radians about x, then y, then z.
public Rotation turned(float3 angles)
{
    float3 s = sin(angles * 0.5), c = cos(angles * 0.5);
    Rotation r;
    r.rotation = turnThen(turnThen(float4(s.x, 0, 0, c.x), float4(0, s.y, 0, c.y)), float4(0, 0, s.z, c.z));
    return r;
}

/// `angle` radians about z: clockwise on a 2D screen.
public Rotation turnedBy(float angle)
{
    Rotation r;
    r.rotation = float4(0, 0, sin(angle * 0.5), cos(angle * 0.5));
    return r;
}

/// How far it is turned about z, in radians.
public float angleOf(Rotation r) { return 2 * atan2(r.rotation.z, r.rotation.w); }

/// `v` turned by `q`.
public float3 turn(float4 q, float3 v)
{
    float3 t = 2 * cross(q.xyz, v);
    return v + q.w * t + cross(q.xyz, t);
}

/// `v` turned back.
public float3 turnBack(float4 q, float3 v) { return turn(float4(-q.xyz, q.w), v); }

/// The rotation `first`, then `second`.
public float4 turnThen(float4 first, float4 second)
{
    return float4(second.w * first.xyz + first.w * second.xyz + cross(second.xyz, first.xyz), second.w * first.w - dot(second.xyz, first.xyz));
}

// ── Places ──

/// Where entity `id` is. What it has no component for is 0, unturned and of size 1.
public Place placeOf(uint id)
{
    // `at` reads zeros where a component is missing: right for a position, and no rotation is all zero.
    Place p;
    p.position = at<Position>(id)->position;
    p.scale = at<Scale>(id)->scale;
    if (p.scale == 0 && !has<Scale>(id)) p.scale = 1;
    p.rotation = at<Rotation>(id)->rotation;
    if (all(p.rotation == 0)) p.rotation.w = 1;
    return p;
}

/// Where to draw entity `id`: between its last two steps when it is Smooth.
public Place shown(uint id)
{
    Place now = placeOf(id);
    if (!has<Smooth>(id)) return now;
    Smooth s = get<Smooth>(id);
    if (!s.kept) return now;
    float t = GameClock.blend;
    now.position = lerp(s.position, now.position, t);
    now.scale = lerp(s.scale, now.scale, t);
    now.rotation = normalize(lerp(dot(s.rotation, now.rotation) < 0 ? -s.rotation : s.rotation, now.rotation, t));
    return now;
}

/// Point `v` of a thing's own space, in the world.
public float3 toWorld(Place p, float3 v) { return p.position + turn(p.rotation, v * p.scale); }

/// A world point in the thing's own space.
public float3 toOwn(Place p, float3 v) { return turnBack(p.rotation, v - p.position) / p.scale; }

/// The place of a thing at `inner` on something at `outer`.
public Place placeOn(Place outer, Place inner)
{
    Place p;
    p.position = toWorld(outer, inner.position);
    p.scale = outer.scale * inner.scale;
    p.rotation = turnThen(inner.rotation, outer.rotation);
    return p;
}

/// The Local that leaves `child` where it is when it is carried by `parent`.
public Local localOf(Entity child, Entity parent)
{
    Place outer = placeOf(parent.id), now = placeOf(child.id);
    Local l;
    l.position = toOwn(outer, now.position);
    l.scale = now.scale / outer.scale;
    l.rotation = turnThen(now.rotation, float4(-outer.rotation.xyz, outer.rotation.w));
    return l;
}

// ── Following ──

public void BeforeStep() { CarryChildren(); KeepPlaces(); }

/// Carries every child with a Local to where its parent has taken it.
public void Follow() { CarryChildren(); }

void CarryChildren(Entity e, ref Local l, ref Position p)
{
    Entity up = parentOf(e), top = e;
    Place here = Place(l.position, l.scale, l.rotation);
    while (up.id != ENTITY_NONE.id && has<Local>(up.id)) {
        Local on = get<Local>(up.id);
        top = up;
        up = parentOf(up);
        if (up.id != ENTITY_NONE.id) here = placeOn(Place(on.position, on.scale, on.rotation), here);
    }
    if (up.id == ENTITY_NONE.id) {
        // The top one was let go, and stands where it is, or its parent is gone.
        Entity was = get<Local>(top.id).on;
        if (was.id != ENTITY_NONE.id && !isAlive(was)) { cmd.Delete(e); return; }
        l.on = parentOf(e);
        if (top.id == e.id) return;
        up = top;
    }
    else l.on = parentOf(e);
    here = placeOn(placeOf(up.id), here);
    p.position = here.position;
    if (has<Rotation>(e.id)) at<Rotation>(e.id)->rotation = normalize(here.rotation);
    if (has<Scale>(e.id)) at<Scale>(e.id)->scale = here.scale;
}

void KeepPlaces(Entity e, ref Smooth s)
{
    Place now = placeOf(e.id);
    s.position = now.position;
    s.scale = now.scale;
    s.rotation = now.rotation;
    s.kept = true;
}
