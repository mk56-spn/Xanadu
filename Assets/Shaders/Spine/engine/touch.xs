module engine.touch;

// Which shapes touch which, found on the GPU every frame.
//
//     prefab Ball { touch.Position; touch.Shape(radius: 20); }
//     void Bounce(ref Velocity v, touch.Touching[] touches) { … }
//     void Frame() { MoveBalls(); touch.FindTouches(); Bounce(); }
//
// A shape is a box of half extents `half`, rounded out by `radius`: a circle or a sphere has only a radius, a box only a
// half, and both together make a rounded box. Boxes don't turn. A 2D game leaves every z at 0.
//
// Every event names the shape that is told (self) and the shape it touches (other), so a system taking
// `touch.Touching[] touches` gets every touch of its own entity. A shape is told about the shapes on the layers in its
// `touches`: two shapes that both ask hear of each other, each from its own side. A wall with `touches: 0` is felt by
// others, is told nothing and costs no search. The order of one shape's events is not fixed.
//
// How it works: shapes are filed in a hash table of grid cells, one grid for each size of shape (cells a power of two
// wide, at least as wide as the shape), then each shape looks through the cells around it in every grid in use. A shape
// that would look through more cells than there are shapes checks them all instead. Each shape keeps its contacts of
// the last step, which is how starts and ends are told apart.

public component Position { float3 position; }

public component Shape {
    float3 half;                    // half extents of the box
    float radius;                   // added around the box
    uint layers = 1;                // the layers it is on
    uint touches = 0xFFFFFFFF;      // the layers it is told about
}

/// `self` and `other` touch. Sent every step they do. `normal` is the unit vector from self to other and `depth` how far
/// they overlap along it.
public event Touching { Entity self; Entity other; float3 normal; float depth; }

/// The first step `self` touches `other`. `Touching` is sent for it too.
public event TouchStarted { Entity self; Entity other; float3 normal; float depth; }

/// `self` touched `other` last step and doesn't now. Either may be gone.
public event TouchEnded { Entity self; Entity other; }

/// How many contacts there are: one for each shape and shape it is told about.
public singleton Touches { uint count; }

singleton State { uint step; }

struct ShapeRecord {
    float3 position; float radius;
    float3 half; uint layers;
    int3 cell; uint level;
    uint next;                      // entity id + 1 of the next shape filed in the same slot
    uint gen;
    uint step;                      // the step it was filed in
    uint found[2];                  // by step & 1: the step its contacts were found in,
    uint first[2];                  // its first contact (index + 1)
    uint count[2];                  // and how many
};

struct Contact { Entity self; Entity other; uint next; };

const uint Levels = 31;             // grid sizes: level l has cells 2^(l - LevelBias) wide
const int LevelBias = 10;
const uint OffPlane = 0x80000000;   // in the word of levels in use: some shape is off the z = 0 plane

// Words of `work`; the ones by step & 1 take two.
const uint WorkSlots = 0, WorkLevels = 1, WorkShapes = 2, WorkContacts = 3, WorkRoom = 5;

// Threads of the two systems that run over a table and not over shapes: a fixed number, so the GPU needn't first work
// out how many. Each takes every 1024th row.
const uint TableThreads = 1024;

pool Buffer work { type: uint, rows: 8 };
// By entity id. The GPU's ids start at 32768, above the CPU's, so this has room for them from the start.
pool Buffer records { type: ShapeRecord, rows: 40960 };
pool Buffer filed { type: uint, rows: 1024 };                  // the ids of this step's shapes
pool Buffer cells { type: uint, rows: 4096 };                  // the hash table: entity id + 1 of a slot's first shape
pool Buffer contacts[2] { type: Contact, rows: 4096 };         // by step & 1

/// Every `Touching`, `TouchStarted` and `TouchEnded` of the shapes where they are now has been sent, and `touchCount` and
/// `Touches` answer for them. Call it once a frame, after shapes have moved.
public void FindTouches()
{
    ClearCells();
    FileShapes();
    FindContacts();
    EndLostContacts();
}

/// How many shapes `e` is touching.
public uint touchCount(Entity e)
{
    if (e.id >= records.rows) return 0;
    ShapeRecord* r = records + e.id;
    uint now = State.step & 1;
    return r->found[now] == State.step && r->gen == e.gen ? r->count[now] : 0;
}

/// Slots of the hash table this step: a power of two, a few for each shape, as far as the buffer goes.
uint slotCount()
{
    uint want = 256;
    while (want < 4 * Count<Shape>() && want < 0x1000000) want *= 2;
    while (want > cells.rows) want /= 2;
    return want;
}

/// Starts a step: empties the hash table and asks for the room this step's shapes need.
[Threads(TableThreads)]
void ClearCells(uint i)
{
    uint slots = slotCount();
    for (uint k = i; k < slots; k += TableThreads) cells[k] = 0;
    if (i != 0) return;
    uint now = ++State.step & 1;
    work[WorkSlots] = slots;
    work[WorkLevels] = 0;
    work[WorkShapes] = 0;
    work[WorkContacts + now] = 0;
    // Room is asked for ahead of need: what is asked for now is there in a few frames.
    uint shapes = Count<Shape>();
    filed.ensure(2 * shapes);
    cells.ensure(4 * shapes);
    contacts.ensure(2 * work[WorkContacts + (now ^ 1)]);
    work[WorkRoom + now] = contacts.rows;
}

/// Half the size of the box around a shape.
float3 reachOf(float3 half, float radius) { return abs(half) + radius; }

uint slotOf(int3 cell, uint level)
{
    uint h = uint(cell.x) * 73856093 ^ uint(cell.y) * 19349663 ^ uint(cell.z) * 83492791 ^ level * 2654435761;
    h ^= h >> 16;
    h *= 0x7feb352d;
    h ^= h >> 15;
    return h & (work[WorkSlots] - 1);
}

/// Writes each shape down under its entity and files it in its cell.
void FileShapes(Entity e, in Position p, in Shape s)
{
    records.ensure(e.id + 4096);    // ahead of the ids in use, since new room takes a few frames
    if (e.id >= records.rows) return;
    float3 reach = reachOf(s.half, s.radius);
    float across = 2 * max(reach.x, max(reach.y, reach.z));
    uint level = uint(clamp(int(ceil(log2(max(across, 1e-6)))) + LevelBias, 0, int(Levels) - 1));
    ShapeRecord* r = records + e.id;
    r->position = p.position;
    r->radius = s.radius;
    r->half = abs(s.half);
    r->layers = s.layers;
    r->level = level;
    r->cell = int3(floor(p.position / exp2(float(int(level) - LevelBias))));
    r->gen = e.gen;
    r->step = State.step;
    uint next;
    InterlockedExchange(cells[slotOf(r->cell, level)], e.id + 1, next);
    r->next = next;

    uint bits = WaveActiveBitOr((1u << level) | (p.position.z != 0 ? OffPlane : 0));
    if (WaveIsFirstLane()) InterlockedOr(work[WorkLevels], bits);
    uint row;
    InterlockedAdd(work[WorkShapes], 1, row);
    if (row < filed.rows) filed[row] = e.id;
}

/// Whether two shapes touch: the unit vector from a to b and how far they overlap along it.
bool overlapOf(ShapeRecord* a, ShapeRecord* b, out float3 normal, out float depth)
{
    float3 apart = b->position - a->position;
    float3 boxes = a->half + b->half;
    float3 gap = abs(apart) - boxes;
    float3 side = float3(apart.x < 0 ? -1 : 1, apart.y < 0 ? -1 : 1, apart.z < 0 ? -1 : 1);
    float round = a->radius + b->radius;
    normal = float3(1, 0, 0);
    depth = round;
    if (any(gap > 0)) {
        float3 between = max(gap, float3(0)) * side;
        float distance = length(between);
        if (distance > round) return false;
        normal = between / distance;
        depth = round - distance;
        return true;
    }
    // The boxes overlap: the way out is along the axis they overlap least on. An axis neither box has a size on doesn't
    // count, which is z in a 2D game. With no such axis, two balls have the same centre.
    float least = 1e30;
    for (uint k = 0; k < 3; k++) {
        if (boxes[k] <= 0 || -gap[k] >= least) continue;
        least = -gap[k];
        normal = float3(k == 0 ? side.x : 0, k == 1 ? side.y : 0, k == 2 ? side.z : 0);
    }
    if (least < 1e30) depth = least + round;
    return true;
}

/// Whether `self` had `other` among its contacts in the step before this one.
bool touchedBefore(Entity self, Entity other)
{
    ShapeRecord* r = records + self.id;
    uint before = (State.step ^ 1) & 1;
    if (r->found[before] != State.step - 1) return false;
    for (uint c = r->first[before]; c != 0; c = contacts.slot(before)[c - 1].next) {
        Contact k = contacts.slot(before)[c - 1];
        if (k.self == self && k.other == other) return true;
    }
    return false;
}

/// Tests shape `j` against `self` and, if it is told about it and they touch, files the contact and sends it.
void testPair(Entity self, uint touches, uint j)
{
    ShapeRecord* other = records + j;
    if (j == self.id || (other->layers & touches) == 0 || other->step != State.step) return;
    ShapeRecord* r = records + self.id;
    float3 normal;
    float depth;
    if (!overlapOf(r, other, normal, depth)) return;
    uint now = State.step & 1;
    uint at;
    InterlockedAdd(work[WorkContacts + now], 1, at);
    // With no room the contact isn't sent at all, so that it starts once, when it fits.
    if (at >= contacts.rows) { contacts.ensure(at + 1); return; }
    Entity found = Entity(j, other->gen);
    contacts.slot(now)[at] = Contact(self, found, r->first[now]);
    r->first[now] = at + 1;
    r->count[now]++;
    if (!touchedBefore(self, found)) cmd.Emit(TouchStarted(self, found, normal, depth));
    cmd.Emit(Touching(self, found, normal, depth));
}

/// The cells of `level` that can hold a shape of that grid reaching into the box `reach` around `position`.
void cellsAround(float3 position, float3 reach, uint level, bool flat, out int3 low, out int3 high)
{
    float width = exp2(float(int(level) - LevelBias));
    float3 far = reach + 0.5 * width;
    low = int3(floor((position - far) / width));
    high = int3(floor((position + far) / width));
    if (flat) { low.z = 0; high.z = 0; }
}

void testAround(Entity self, float3 position, float3 reach, uint touches)
{
    uint word = work[WorkLevels], shapes = min(work[WorkShapes], filed.rows);
    bool flat = (word & OffPlane) == 0;
    uint inUse = word & ~OffPlane;

    float looked = 0;
    for (uint bits = inUse; bits != 0; bits &= bits - 1) {
        int3 low, high;
        cellsAround(position, reach, firstbitlow(bits), flat, low, high);
        float3 n = float3(high - low + 1);
        looked += n.x * n.y * n.z;
    }
    if (looked > float(shapes)) {
        for (uint k = 0; k < shapes; k++) testPair(self, touches, filed[k]);
        return;
    }

    for (uint bits = inUse; bits != 0; bits &= bits - 1) {
        uint level = firstbitlow(bits);
        int3 low, high;
        cellsAround(position, reach, level, flat, low, high);
        for (int z = low.z; z <= high.z; z++)
            for (int y = low.y; y <= high.y; y++)
                for (int x = low.x; x <= high.x; x++) {
                    int3 cell = int3(x, y, z);
                    for (uint c = cells[slotOf(cell, level)]; c != 0; c = records[c - 1].next)
                        // Other cells share the slot.
                        if (records[c - 1].level == level && all(records[c - 1].cell == cell)) testPair(self, touches, c - 1);
                }
    }
}

/// Finds what each shape touches now, and ends what it touched last step and doesn't now.
void FindContacts(Entity e, in Position p, in Shape s)
{
    if (e.id >= records.rows) return;
    ShapeRecord* r = records + e.id;
    uint now = State.step & 1, before = now ^ 1;
    r->found[now] = State.step;
    r->first[now] = 0;
    r->count[now] = 0;
    if (s.touches != 0) testAround(e, p.position, reachOf(s.half, s.radius), s.touches);

    if (r->found[before] != State.step - 1) return;
    for (uint c = r->first[before]; c != 0; c = contacts.slot(before)[c - 1].next) {
        Contact k = contacts.slot(before)[c - 1];
        // Asked of the shapes and not of this step's contacts, so that one with no room this step doesn't end. A contact
        // of an entity that had this id before ends too.
        if (k.self == e && k.other.id < records.rows) {
            ShapeRecord* other = records + k.other.id;
            float3 normal;
            float depth;
            if (other->step == State.step && other->gen == k.other.gen && (other->layers & s.touches) != 0
                && overlapOf(r, other, normal, depth)) continue;
        }
        cmd.Emit(TouchEnded(k.self, k.other));
    }
}

/// Contacts found last step: how many are stored.
uint contactsBefore()
{
    uint before = (State.step ^ 1) & 1;
    return min(work[WorkContacts + before], min(work[WorkRoom + before], contacts.rows));
}

/// Ends the contacts of the entities that are no longer shapes, which FindContacts doesn't run for.
[Threads(TableThreads)]
void EndLostContacts(uint i)
{
    uint now = State.step & 1;
    if (i == 0) Touches.count = min(work[WorkContacts + now], contacts.rows);
    uint count = contactsBefore();
    for (uint c = i; c < count; c += TableThreads) {
        Contact k = contacts.slot(now ^ 1)[c];
        if (k.self.id < records.rows && records[k.self.id].step != State.step) cmd.Emit(TouchEnded(k.self, k.other));
    }
}
