module engine.touch;
using engine.touch_points as points;

// Which shapes touch which, found on the GPU every frame.
//
//     prefab Ball { touch.Position; touch.Shape(radius: 20); }
//     void Bounce(ref Velocity v, touch.Touching[] touches) { … }
//     void Frame() { MoveBalls(); touch.FindTouches(); Bounce(); }
//
// A shape is a box of half extents `half`, rounded out by `radius`: a circle or a sphere has only a radius, a capsule one
// half extent and a radius, a box only a half, and a rounded box both. With a Rotation it is turned: `touch.rotationOf(0.5)`
// turns it in a 2D game. A 2D game leaves every z at 0.
//
// Every event names the shape that is told (self) and the shape it touches (other), so a system taking
// `touch.Touching[] touches` gets every touch of its own entity. A shape is told about the shapes on the layers in its
// `touches`: two shapes that both ask hear of each other, each from its own side. A wall with `touches: 0` is felt by
// others, is told nothing and costs no search. One shape's events come in the order of the others' ids.
//
// `touch.ballCast` finds the first shape a small ball meets on its way from one point to another, and `touch.rayCast` the
// first along a line. Any system can call them once `FindTouches` has run in the frame:
//
//     touch.CastHit hit;
//     if (touch.ballCast(p.position, p.position + v.velocity * dt, 3, 1, hit)) v.velocity = reflect(v.velocity, hit.normal);
//
// How it works: shapes are filed in a hash table of grid cells, one grid for each size of shape (cells a power of two
// wide, at least as wide as the shape), then each shape looks through the cells around it in every grid in use. A shape
// that would look through more cells than there are shapes checks them all instead. Each shape keeps its contacts of
// the last step in the order of the others' ids, which is how starts and ends are told apart. Nothing sent depends on the
// order threads ran in, so the same shapes give the same events every run.
//
// A table that is too small grows. Until it has, no step is taken: nothing starts, nothing ends, and `Touches.waiting` is
// true. The wait is a fixed number of frames, so that a replay waits as long as the run did.

public component Position { float3 position; }

/// Which way a shape is turned, as a unit quaternion.
public component Rotation { float4 rotation = float4(0, 0, 0, 1); }

public component Shape {
    float3 half;                    // half extents of the box
    float radius;                   // added around the box
    uint layers = 1;                // the layers it is on
    uint touches = 0xFFFFFFFF;      // the layers it is told about
}

/// Also finds the shapes up to `distance` away, for `firstNear`, and the ones that ask about this shape though it doesn't
/// ask about them. No events come of it. engine.physics keeps it on its bodies.
public component Nearby { float distance; }

/// `self` and `other` touch. Sent every step they do. `normal` is the unit vector from self to other, `depth` how far
/// they overlap along it and `point` where, halfway between their surfaces.
public event Touching { Entity self; Entity other; float3 normal; float depth; float3 point; }

/// The first step `self` touches `other`. `Touching` is sent for it too.
public event TouchStarted { Entity self; Entity other; float3 normal; float depth; float3 point; }

/// `self` touched `other` last step and doesn't now. Either may be gone.
public event TouchEnded { Entity self; Entity other; }

/// How many contacts there are: one for each shape and shape it is told about. `near` counts what Nearby finds too.
/// `waiting`: no step was taken this frame, because a table is growing.
public singleton Touches { uint count; uint near; bool waiting; }

/// How many rows of a growing buffer are in use. New rows arrive a few frames after they are asked for, sooner or later by
/// how busy the machine is, so they are taken into use a fixed number of frames after.
public struct Room { uint rows; uint asked; uint wait; };

const uint RoomWait = 8;

/// `r` a frame later, when `want` rows are wanted and the buffer holds `have`. Ask the buffer for `asked` while `wait` isn't 0.
public Room roomAfter(Room r, uint want, uint have)
{
    if (r.wait > 0) {
        r.wait--;
        if (r.wait == 0) {
            if (have >= r.asked) r.rows = r.asked;
            else r.wait = 1;
        }
    }
    // A world carried over to other buffers may have less than it had.
    if (have < r.rows) { want = max(want, r.rows); r.rows = have; }
    if (want > r.rows && want > (r.wait > 0 ? r.asked : 0)) {
        r.asked = max(r.rows, 256);
        while (r.asked < want) r.asked *= 2;
        r.wait = RoomWait;
    }
    return r;
}

singleton State {
    uint step;                      // steps taken
    uint filing;                    // times shapes were filed
    uint now;                       // the filing of the last step taken
    uint before;                    // and of the one before it
    uint slots;                     // of the hash table
    uint levels;                    // a bit for each grid in use, and OffPlane
    uint shapes;                    // shapes filed
    uint found;                     // contacts found
    uint told;                      // and how many of them somebody is told about
    uint highest;                   // the highest entity id seen, + 1
    uint lowest;                    // the lowest entity id of this filing
    uint short;                     // some shape had no row
    bool waiting;
    Room records;
    Room filed;
    Room cells;
    Room contacts;
}

struct ShapeRecord {
    float3 position; float radius;
    float3 half; uint layers;
    float4 rotation;
    float3 reach;                   // half the box around it, with what is near it
    float nearby;                   // -1: it has no Nearby
    int3 cell; uint level;
    uint touches;
    uint next;                      // entity id + 1 of the next shape filed in the same slot
    uint gen;
    uint filing;                    // the filing it is from
    Found found[2];                 // by step & 1
};

/// The contacts a shape had in a step: the first (index + 1) and how many it was told about.
struct Found { uint filing; uint gen; uint first; uint count; };

struct Contact {
    Entity other; uint next;
    float3 normal; float depth;     // negative: only near
    float3 point; uint told;
};

const uint FirstRecords = 40960, FirstShapes = 1024, FirstCells = 4096, FirstContacts = 4096;
const uint Levels = 31;             // grid sizes: level l has cells 2^(l - LevelBias) wide
const int LevelBias = 10;
const uint OffPlane = 0x80000000;   // in the word of levels in use: some shape is off the z = 0 plane

// Threads of the two systems that run over a table and not over shapes: a fixed number, so the GPU needn't first work
// out how many. Each takes every 1024th row.
const uint TableThreads = 1024;

// By entity id. The GPU's ids start at 32768, above the CPU's, so this has room for them from the start.
pool Buffer records { type: ShapeRecord, rows: 40960 };
pool Buffer filed { type: uint, rows: 1024 };                  // the ids of this step's shapes
pool Buffer cells { type: uint, rows: 4096 };                  // the hash table: entity id + 1 of a slot's first shape
pool Buffer contacts[2] { type: Contact, rows: 4096 };         // by step & 1

void Start()
{
    State.records.rows = FirstRecords;
    State.filed.rows = FirstShapes;
    State.cells.rows = FirstCells;
    State.contacts.rows = FirstContacts;
}

/// Every `Touching`, `TouchStarted` and `TouchEnded` of the shapes where they are now has been sent, and `touchCount`,
/// `Touches` and the casts answer for them. Call it once a frame, after shapes have moved. A game with engine.physics
/// leaves it to `physics.Step`.
public void FindTouches()
{
    ClearCells();
    FileShapes();
    FindContacts();
    TakeStep();
    SendTouches();
    EndLostTouches();
}

// ── Asking ──

/// A turn of `angle` radians about z, clockwise on screen.
public Rotation rotationOf(float angle)
{
    Rotation r;
    r.rotation = float4(0, 0, sin(angle * 0.5), cos(angle * 0.5));
    return r;
}

/// How far a shape is turned about z, in radians.
public float angleOf(Rotation r) { return 2 * atan2(r.rotation.z, r.rotation.w); }

/// How many shapes `e` is touching.
public uint touchCount(Entity e)
{
    Found f = foundIn(e, State.now);
    return f.count;
}

/// The first of the shapes `e` is told about or near to, 0 for none, then `nextNear`, in the order of their ids. `nearShape`
/// says which shape it is.
public uint firstNear(Entity e) { Found f = foundIn(e, State.now); return f.first; }
public uint nextNear(uint contact) { return contacts.slot(State.step & 1)[contact - 1].next; }
public Entity nearShape(uint contact) { return contacts.slot(State.step & 1)[contact - 1].other; }

/// Whether `self` is told about `other`.
public bool asksAbout(Entity self, Entity other)
{
    return self.id < State.records.rows && other.id < State.records.rows && (records[other.id].layers & records[self.id].touches) != 0;
}

/// Whether every shape is in the z = 0 plane.
public bool isFlat() { return (State.levels & OffPlane) == 0; }

/// A shape as it was when touches were last found.
public points.Solid solidOf(Entity e)
{
    points.Solid s = {};
    s.rotation = float4(0, 0, 0, 1);
    if (e.id < State.records.rows) s = solidAt(e.id);
    return s;
}

/// How `a` and `b` meet, seen from a. False when they are more than `within` apart.
public bool meetingOf(Entity a, Entity b, float within, out points.Meeting m)
{
    // Always worked out from the same side, so that both hear the same: from the one that is higher up, for ids differ from run
    // to run where many threads spawned the shapes.
    points.Solid first = solidOf(a), second = solidOf(b);
    float3 between = second.position - first.position;
    float side = between.y != 0 ? between.y : between.x != 0 ? between.x : between.z != 0 ? between.z : float(b.id) - float(a.id);
    bool turn = side < 0;
    if (turn) { points.Solid kept = first; first = second; second = kept; }
    bool flat = first.position.z == 0 && second.position.z == 0 && first.half.z == 0 && second.half.z == 0;
    bool near = points.meet(first, second, within, flat, m);
    if (turn) m.normal = -m.normal;
    return near;
}

/// What a cast met: the shape, how far along the cast, the point of the shape's surface and the way it faces there.
/// `depth` isn't 0 when the cast began inside the shape: `normal * depth` moves it out.
public struct CastHit { Entity entity; float distance; float3 point; float3 normal; float depth; };

/// The first shape on one of `layers` that a ball meets on its way in a straight line from `from` to `to`, turned and rounded
/// shapes too, as the shapes were when `FindTouches` last ran. The ball is at `from + normalize(to - from) * hit.distance` then.
/// Of shapes it meets at the same distance it is the one it is deepest in, then the one with the lowest id. A shape it only
/// rests on and isn't moving into isn't met. With `to` the same as `from`, it is the shape the ball is deepest in.
public bool ballCast(float3 from, float3 to, float radius, uint layers, out CastHit hit)
{
    float far = length(to - from);
    return cast(from, far > 0 ? (to - from) / far : float3(0), far, radius, layers, hit);
}

/// The same for a ray: the first shape within `far` of `from` along the unit vector `way`. With `far` 0, the shape `from` is in.
public bool rayCast(float3 from, float3 way, float far, uint layers, out CastHit hit) { return cast(from, way, far, 0, layers, hit); }

bool cast(float3 from, float3 way, float far, float radius, uint layers, out CastHit hit)
{
    hit = {};
    hit.distance = far;
    bool found = false;
    uint inUse = State.levels & ~OffPlane, shapes = min(State.shapes, State.filed.rows);
    bool flat = isFlat();
    float looked = 0;
    for (uint bits = inUse; bits != 0; bits &= bits - 1) {
        float width = widthOf(firstbitlow(bits)), across = 2 * radius / width + 2.5;
        looked += (2 * far / width + 1) * across * across * (flat ? 1 : across);
    }
    if (looked > float(shapes)) {
        // A list too short for them all holds whichever came first, so until it has grown they are gone through by id.
        bool listed = State.shapes <= State.filed.rows;
        for (uint k = listed ? 0 : State.lowest; k < (listed ? shapes : min(State.highest, State.records.rows)); k++) {
            uint id = listed ? filed[k] : k;
            if (records[id].filing == State.filing) castAt(id, from, way, radius, layers, hit, found);
        }
        return found;
    }
    for (uint bits = inUse; bits != 0; bits &= bits - 1) {
        // Steps of half a cell: no part of the way is further than a quarter of one from a step.
        uint level = firstbitlow(bits);
        float stride = 0.5 * widthOf(level);
        uint steps = uint(ceil(far / stride));
        for (uint s = 0; s <= steps && s * stride <= hit.distance + stride; s++) {
            int3 low, high;
            cellsAround(from + way * min(s * stride, far), float3(radius + 0.5 * stride), level, flat, low, high);
            for (int z = low.z; z <= high.z; z++)
                for (int y = low.y; y <= high.y; y++)
                    for (int x = low.x; x <= high.x; x++) {
                        int3 cell = int3(x, y, z);
                        for (uint c = cells[slotOf(cell, level)]; c != 0; c = records[c - 1].next)
                            if (records[c - 1].level == level && all(records[c - 1].cell == cell)) castAt(c - 1, from, way, radius, layers, hit, found);
                    }
        }
    }
    return found;
}

/// Meets one shape with a ball on its way, and keeps it if it comes before `hit`.
void castAt(uint id, float3 from, float3 way, float radius, uint layers, inout CastHit hit, inout bool found)
{
    ShapeRecord* r = records + id;
    if ((r->layers & layers) == 0) return;
    points.Solid s = solidAt(id);
    s.radius += radius;
    float at, depth;
    float3 normal;
    if (!points.rayMeets(s, from, way, hit.distance, at, normal, depth) || at > hit.distance) return;
    if (found && at == hit.distance && (depth < hit.depth || (depth == hit.depth && id >= hit.entity.id))) return;
    found = true;
    hit.entity = Entity(id, r->gen);
    hit.distance = at;
    hit.point = from + way * at - normal * (radius - depth);
    hit.normal = normal;
    hit.depth = depth;
}

// ── Finding ──

points.Solid solidAt(uint id)
{
    ShapeRecord* r = records + id;
    points.Solid s;
    s.position = r->position;
    s.radius = r->radius;
    s.half = r->half;
    s.rotation = r->rotation;
    return s;
}

/// The contacts `e` had in the step of `filing`; none if it wasn't a shape then.
Found foundIn(Entity e, uint filing)
{
    Found none = {};
    if (e.id >= State.records.rows) return none;
    Found f = records[e.id].found[(filing == State.now ? State.step : State.step ^ 1) & 1];
    if (f.filing == filing && f.gen == e.gen) return f;
    return none;
}

float widthOf(uint level) { return exp2(float(int(level) - LevelBias)); }

/// Starts a step: empties the hash table and the counts.
[Threads(TableThreads)]
void ClearCells(uint i)
{
    uint slots = tableSlots();
    for (uint k = i; k < slots; k += TableThreads) cells[k] = 0;
    if (i != 0) return;
    State.filing++;
    State.slots = slots;
    State.levels = 0;
    State.shapes = 0;
    State.found = 0;
    State.told = 0;
    State.short = 0;
    State.lowest = 0xFFFFFFFF;
}

/// Slots of the hash table this step: a power of two, a few for each shape, as far as the buffer goes.
uint tableSlots()
{
    uint want = 256;
    while (want < 4 * Count<Shape>() && want < 0x1000000) want *= 2;
    while (want > State.cells.rows) want /= 2;
    return want;
}

uint slotOf(int3 cell, uint level)
{
    uint h = uint(cell.x) * 73856093 ^ uint(cell.y) * 19349663 ^ uint(cell.z) * 83492791 ^ level * 2654435761;
    h ^= h >> 16;
    h *= 0x7feb352d;
    h ^= h >> 15;
    return h & (State.slots - 1);
}

/// Writes each shape down under its entity and files it in its cell.
void FileShapes(Entity e, in Position p, in Shape s)
{
    State.highest = max(State.highest, e.id + 1);
    State.lowest = min(State.lowest, e.id);
    if (e.id >= State.records.rows) { State.short |= 1; return; }
    ShapeRecord* r = records + e.id;
    float4 q = float4(0, 0, 0, 1);
    if (has<Rotation>(e.id)) q = get<Rotation>(e.id).rotation;
    float3 half = abs(s.half);
    r->position = p.position;
    r->radius = s.radius;
    r->half = half;
    r->rotation = q;
    r->nearby = has<Nearby>(e.id) ? max(get<Nearby>(e.id).distance, 0) : -1;
    r->layers = s.layers;
    r->touches = s.touches;
    r->reach = abs(points.turned(q, float3(half.x, 0, 0))) + abs(points.turned(q, float3(0, half.y, 0)))
        + abs(points.turned(q, float3(0, 0, half.z))) + s.radius + max(r->nearby, 0);
    float across = 2 * max(r->reach.x, max(r->reach.y, r->reach.z));
    uint level = uint(clamp(int(ceil(log2(max(across, 1e-6)))) + LevelBias, 0, int(Levels) - 1));
    r->level = level;
    r->cell = int3(floor(p.position / widthOf(level)));
    r->gen = e.gen;
    r->filing = State.filing;
    uint next;
    InterlockedExchange(cells[slotOf(r->cell, level)], e.id + 1, next);
    r->next = next;

    State.levels |= (1u << level) | (p.position.z != 0 ? OffPlane : 0);
    uint row = State.shapes++;
    if (row < State.filed.rows) filed[row] = e.id;
}

/// Tests shape `j` against `self`, and files the contact if they touch or are near.
void testPair(uint self, uint j)
{
    ShapeRecord* r = records + self;
    ShapeRecord* other = records + j;
    if (j == self || other->filing != State.filing) return;
    bool asks = (other->layers & r->touches) != 0;
    if (!asks && (r->nearby < 0 || (r->layers & other->touches) == 0)) return;
    float within = r->nearby < 0 ? 0 : r->nearby + max(other->nearby, 0);
    points.Meeting m;
    if (!meetingOf(Entity(self, r->gen), Entity(j, other->gen), within, m)) return;
    uint at = State.found++;
    if (at >= State.contacts.rows) return;
    Contact c;
    c.other = Entity(j, other->gen);
    c.normal = m.normal;
    c.depth = -m.apart;
    c.point = float3(0);
    for (uint k = 0; k < m.count; k++) c.point += m.points[k].xyz / m.count;
    c.told = asks && m.apart <= 0 ? 1 : 0;
    uint now = (State.step + 1) & 1;
    c.next = r->found[now].first;
    contacts.slot(now)[at] = c;
    r->found[now].first = at + 1;
    r->found[now].count += c.told;
}

/// The cells of `level` that can hold a shape of that grid reaching into the box `reach` around `position`.
void cellsAround(float3 position, float3 reach, uint level, bool flat, out int3 low, out int3 high)
{
    float width = widthOf(level);
    float3 far = reach + 0.5 * width;
    low = int3(floor((position - far) / width));
    high = int3(floor((position + far) / width));
    if (flat) { low.z = 0; high.z = 0; }
}

/// Finds what each shape touches now.
void FindContacts(Entity e, Position, Shape)
{
    if (e.id >= State.records.rows || State.short != 0) return;
    ShapeRecord* r = records + e.id;
    uint now = (State.step + 1) & 1;
    r->found[now] = Found(State.filing, e.gen, 0, 0);
    if (r->touches == 0 && r->nearby < 0) return;

    uint shapes = min(State.shapes, State.filed.rows), inUse = State.levels & ~OffPlane;
    bool flat = isFlat();
    float looked = 0;
    for (uint bits = inUse; bits != 0; bits &= bits - 1) {
        int3 low, high;
        cellsAround(r->position, r->reach, firstbitlow(bits), flat, low, high);
        float3 n = float3(high - low + 1);
        looked += n.x * n.y * n.z;
    }
    if (looked > float(shapes)) {
        for (uint k = 0; k < shapes; k++) testPair(e.id, filed[k]);
        inUse = 0;
    }
    for (uint bits = inUse; bits != 0; bits &= bits - 1) {
        uint level = firstbitlow(bits);
        int3 low, high;
        cellsAround(r->position, r->reach, level, flat, low, high);
        for (int z = low.z; z <= high.z; z++)
            for (int y = low.y; y <= high.y; y++)
                for (int x = low.x; x <= high.x; x++) {
                    int3 cell = int3(x, y, z);
                    for (uint c = cells[slotOf(cell, level)]; c != 0; c = records[c - 1].next)
                        // Other cells share the slot.
                        if (records[c - 1].level == level && all(records[c - 1].cell == cell)) testPair(e.id, c - 1);
                }
    }
    r->found[now].first = sorted(contacts.slot(now), r->found[now].first);
    State.told += r->found[now].count;
}

/// A list of contacts in the order of the others' ids. The cells give them in the order threads filed them, which differs
/// from run to run. Merges runs of 1, 2, 4, … contacts.
uint sorted(Contact* list, uint first)
{
    for (uint size = 1; size != 0; size *= 2) {
        uint from = first, last = 0, merges = 0;
        first = 0;
        while (from != 0) {
            merges++;
            uint a = from, b = from, left = 0, right = size;
            while (left < size && b != 0) { left++; b = list[b - 1].next; }
            while (left > 0 || (right > 0 && b != 0)) {
                uint take;
                if (left > 0 && (right == 0 || b == 0 || list[a - 1].other.id < list[b - 1].other.id)) { take = a; a = list[a - 1].next; left--; }
                else { take = b; b = list[b - 1].next; right--; }
                if (last != 0) list[last - 1].next = take; else first = take;
                last = take;
            }
            from = b;
        }
        if (last != 0) list[last - 1].next = 0;
        if (merges <= 1) break;
    }
    return first;
}

/// Takes the step, unless a table was too small for it: then what was found is dropped, and the step before stands.
void TakeStep()
{
    uint shapes = Count<Shape>();
    State.waiting = State.short != 0 || shapes > State.filed.rows || State.found > State.contacts.rows;
    // Rows are asked for before they are needed, so that only a sudden crowd has to wait.
    State.records = roomAfter(State.records, State.highest + 4096 > State.records.rows ? State.highest + 4096 : 0, records.rows);
    State.filed = roomAfter(State.filed, 4 * shapes > 3 * State.filed.rows ? 2 * shapes : 0, filed.rows);
    State.cells = roomAfter(State.cells, 2 * shapes, cells.rows);
    State.contacts = roomAfter(State.contacts, 4 * State.found > 3 * State.contacts.rows ? 2 * State.found : 0, contacts.rows);
    if (State.records.wait > 0) records.ensure(State.records.asked);
    if (State.filed.wait > 0) filed.ensure(State.filed.asked);
    if (State.cells.wait > 0) cells.ensure(State.cells.asked);
    if (State.contacts.wait > 0) contacts.ensure(State.contacts.asked);
    Touches.waiting = State.waiting;
    if (State.waiting) return;
    State.step++;
    State.before = State.now;
    State.now = State.filing;
    Touches.count = State.told;
    Touches.near = State.found;
}

/// The next contact from `c` on, itself too, that its shape is told about.
uint nextTold(Contact* list, uint c)
{
    while (c != 0 && list[c - 1].told == 0) c = list[c - 1].next;
    return c;
}

/// Sends each shape's touches, and the ends of the ones it had last step and hasn't now. Both lists are in the order of the
/// others' ids, so one pass over the two finds what is new and what is gone.
void SendTouches(Entity e, Position, Shape)
{
    if (State.waiting) return;
    Contact* now = contacts.slot(State.step & 1);
    Contact* before = contacts.slot((State.step ^ 1) & 1);
    Found found = foundIn(e, State.now), last = foundIn(e, State.before);
    uint c = nextTold(now, found.first), b = nextTold(before, last.first);
    while (c != 0 || b != 0) {
        uint idNow = c != 0 ? now[c - 1].other.id : 0xFFFFFFFF, idBefore = b != 0 ? before[b - 1].other.id : 0xFFFFFFFF;
        // An id used again since is another shape.
        bool same = idNow == idBefore && now[c - 1].other.gen == before[b - 1].other.gen;
        if (idBefore <= idNow) {
            if (!same) cmd.Emit(TouchEnded(e, before[b - 1].other));
            b = nextTold(before, before[b - 1].next);
        }
        if (idNow <= idBefore) {
            Contact k = now[c - 1];
            if (!same) cmd.Emit(TouchStarted(e, k.other, k.normal, k.depth, k.point));
            cmd.Emit(Touching(e, k.other, k.normal, k.depth, k.point));
            c = nextTold(now, k.next);
        }
    }
}

/// Ends the touches of the entities that are no longer shapes, which SendTouches doesn't run for.
[Threads(TableThreads)]
void EndLostTouches(uint i)
{
    if (State.waiting) return;
    Contact* before = contacts.slot((State.step ^ 1) & 1);
    for (uint id = i; id < min(State.highest, State.records.rows); id += TableThreads) {
        Found last = records[id].found[(State.step ^ 1) & 1];
        if (last.filing != State.before || last.count == 0) continue;
        if (records[id].filing == State.filing && records[id].gen == last.gen) continue;
        for (uint c = nextTold(before, last.first); c != 0; c = nextTold(before, before[c - 1].next))
            cmd.Emit(TouchEnded(Entity(id, last.gen), before[c - 1].other));
    }
}
