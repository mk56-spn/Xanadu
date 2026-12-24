module engine.particles;
using engine.touch as touch;
using engine.view as view;

// Particles, of two kinds.
//
//     prefab Sparks : particles.Burst { particles.Emitter(count: 300); particles.Launch(speed: float2(100, 600)); }
//     prefab Smoke : particles.Stream { particles.Emitter(rate: 60); particles.Motion(gravity: float3(0, -80, 0)); }
//     prefab Shards : particles.WorldParticles { particles.Collision(bounce: 0.5); }
//     singleton Shard : Shards { }
//
//     void Explode(…) {
//         cmd.Spawn(Sparks, particles.place(at));                       // calculated
//         particles.throwParticles(Shard, at, float3(0, -400, 0), 40);  // real entities
//     }
//     void FixedStep() { …; particles.Update(); }   // or in the Frame of a game without steps
//
// CALCULATED particles touch nothing: smoke, glow, trails, sparks. Only the emitter is an entity. Where each particle is
// follows from the emitter, the particle's number and its age, worked out as it is drawn, so a particle takes no memory
// and there is no limit to how many there are. A Burst starts all of its particles at once and deletes itself when the
// last has died. A Stream starts `rate` a second for as long as it exists, or for `runs` seconds and then deletes itself.
// - A stream may move (write its touch.Position): each particle stays where it was born. The stream keeps the last
//   PathPoints places it was at, spread evenly over the longest life, and curves between them, so a turn or a change of
//   `rate` quicker than 1/13 of that life is smoothed. To jump without a streak, set Path.count to 0, which drops the
//   particles there are. A burst doesn't keep a path: moving it moves all of it.
// - A rate of 0 stops a stream. Changing Launch, Motion or Appearance changes the particles there already are, and the
//   longest life can't grow once a stream has started.
//
// WORLD particles are entities (WorldParticle): debris, embers, pickups. They bounce off or stick to the engine.touch
// shapes on the layers in Collision.touches, and don't feel each other. A system may read, move or delete them. What they
// have in common is their kind, an entity made from WorldParticles, which draws all of them at once.
// - There are at most WorldParticleCap. Past it the newest replace the oldest, and World counts how many were replaced.
// - A kind that is deleted takes its particles with it.
// - A particle is a ball. One update moves it in up to 8 steps of its radius, so one that goes further than that in one can
//   pass through a shape thinner than a step.
// - Hits are sent by Update, so a system that reads them comes after it and can't throw in the same frame: it may spawn a
//   Burst, or throw from an event sent with cmd.EmitAfter.
//
// Both launch, move and look by the same three components: Launch, Motion and Appearance. Units are the target's pixels
// with y down; an entity with InSpace is in engine.view's 3D world instead, its particles facing the camera.
// engine.mesh shapes on the same target are drawn over all particles, also those in front of them.
//
// Looks: a soft round dot, unless the prefab has OwnLook. A look of a game's own names DynamicMesh and Particle:
//
//     [Blend(Premultiplied)] colour ShardLook(DynamicMesh, particles.Particle, Shards, Pixel px)
//     { return particles.drawnParticle(px.worldPos, px.normal).colour * (abs(px.uv.x - 0.5) < 0.3 ? 1 : 0); }

/// The most world particles there are at once.
public const uint WorldParticleCap = 50000;

/// Everything engine.particles draws: an emitter, or a kind of world particle.
public tag Particle;
/// Drawn by a look of the game's, not as a soft round dot.
public tag OwnLook;
/// In engine.view's 3D world: units are the world's, and directions spread in all three axes.
public tag InSpace;

/// How many particles there are. A burst has `count`; a stream has `rate` a second, for `runs` seconds (0: for ever).
public component Emitter {
    float rate;
    uint count;
    float runs;
    // Kept by particles.Update.
    float started = -1;     // when it was made
    uint seed;
    uint emitted;           // particles started so far, in 256ths of one; it may wrap
    float owed;             // and what is left over, in the same
}

/// How a particle starts: for how long it lives (seconds, shortest and longest; for ever when 0, world particles only), how
/// fast it leaves, which way, up to `spread` radians to any side of that, and how far from the emitter it may be born, on
/// each axis.
public component Launch {
    float2 life = float2(1, 1);
    float2 speed = float2(0, 0);
    float3 direction = float3(0, -1, 0);
    float spread = 3.1415927;
    float3 area;
}

/// What moves a particle after that. `drag` is the share of its speed it loses, per second. `sway` is how far it is carried
/// about by the end of its life by a turbulence whose eddies are `swayWidth` wide (calculated particles only).
public component Motion {
    float3 gravity;
    float drag;
    float sway;
    float swayWidth = 150;
}

/// How a particle looks from its birth to its death. `add` is 0 to cover what is behind it, 1 to add to it as light does.
public component Appearance {
    float4 startColour = float4(1, 1, 1, 1);
    float4 endColour = float4(1, 1, 1, 0);
    float startSize = 8;    // across
    float endSize = 8;
    float sizeSpread;       // 0..1: how much smaller than that a particle may be
    float fadeIn;           // the share of its life it takes to appear
    float turn;             // how fast it turns, in radians a second, to either side (calculated particles only; the
                            // others roll along x)
    float add;
}

const uint PathPoints = 14;

/// Where a stream was: `count` places, one each `interval` seconds, the newest at (count - 1) % PathPoints.
public component Path {
    uint count;
    float interval;
    float since;            // seconds since the newest place
    uint lastEmitted;       // last frame's Emitter.emitted
    float3 last;            // and place
    float3 points[PathPoints];
    uint emitted[PathPoints];
}

/// What a kind of world particle does where it meets a shape. `bounce` is the share of its speed it comes back with, and
/// `friction` how much it is slowed along the shape, for each unit of speed the shape takes from it. It feels the shapes on
/// the layers in `touches`; 0 is none, and costs nothing. With `sticks` it stays where it first touches.
/// A meeting at `hitSpeed` or faster sends a ParticleHit, unless that is 0.
public component Collision {
    float bounce = 0.4;
    float friction = 0.3;
    uint touches = 0xFFFFFFFF;
    uint sticks;
    float hitSpeed;
}

/// One world particle: 48 bytes.
public component WorldParticle {
    float3 position;
    float born;             // time
    float3 velocity;
    float life;             // seconds; 0 is for ever
    uint colour;            // times its kind's, a byte each of red, green, blue and alpha, red lowest
    float size;             // times its kind's
    uint number;            // how many of the particles there are are older: always below WorldParticleCap
    uint kind;              // the kind's entity id, and Stuck
}

const uint Stuck = 0x80000000;

public prefab Burst { Particle; Emitter(count: 100); Launch; Motion; Appearance; touch.Position; DynamicMesh; DrawOrder; }
public prefab Stream { Particle; Emitter(rate: 100); Path; Launch; Motion; Appearance; touch.Position; DynamicMesh; DrawOrder; }
public prefab WorldParticles { Particle; Collision; Launch; Motion; Appearance; DynamicMesh; DrawOrder; }

/// World particle `particle` met the shape `other` at `speed`, along `normal`, the unit vector out of the shape. The order
/// of one frame's hits is not fixed.
public event ParticleHit { Entity particle; Entity other; float3 position; float3 normal; float speed; }

event Throw { Entity world; Entity kind; float3 position; float3 velocity; uint count; uint colour; }

/// How many world particles there are, and how many have been replaced by newer ones since the start because there were
/// WorldParticleCap, those thrown past the cap in one frame included.
public component WorldTotals { uint count; uint replaced; }
prefab WorldRoot { WorldTotals; }
public singleton World : WorldRoot { }

// ── Starting particles ──

/// Where an emitter is, on the target or in space.
public touch.Position place(float2 at) { return touch.Position(float3(at, 0)); }
public touch.Position place(float3 at) { return touch.Position(at); }

/// Throws `count` world particles of `kind` from `position` at the next particles.Update, `velocity` added to what their
/// kind's Launch gives each. `colour` is multiplied with the kind's.
public void throwParticles(Entity kind, float3 position, float3 velocity, uint count, float4 colour)
{
    cmd.Emit(Throw(World, kind, position, velocity, count, packColour(colour)));
}
public void throwParticles(Entity kind, float3 position, float3 velocity, uint count) { throwParticles(kind, position, velocity, count, float4(1, 1, 1, 1)); }

/// The kind a world particle is of.
public Entity particleKind(WorldParticle p) { return entityOf(p.kind & ~Stuck); }
/// Whether it has stuck to a shape. It stays there until it dies, also when the shape moves away.
public bool particleStuck(WorldParticle p) { return (p.kind & Stuck) != 0; }

/// Every particle is where it is this frame, finished emitters and dead particles are deleted, and what was thrown is in
/// the world. Call it once a frame, after emitters and shapes have moved and particles were thrown.
public void Update()
{
    RecordPaths();
    PlaceEmitters();
    if (worldInUse()) UpdateWorld();
}

bool worldInUse() { return Count<Collision>() > 0; }

// ── Chance ──

uint mixBits(uint x)
{
    x ^= x >> 16; x *= 0x7feb352d;
    x ^= x >> 15; x *= 0x846ca68b;
    return x ^ (x >> 16);
}

/// The next of a row of numbers from 0 to 1, which follow from the first `state`.
float nextChance(inout uint state)
{
    state = mixBits(state + 0x9e3779b9);
    return float(state >> 8) * (1.0 / 16777216);
}

uint packColour(float4 c)
{
    uint4 b = uint4(saturate(c) * 255 + 0.5);
    return b.x | (b.y << 8) | (b.z << 16) | (b.w << 24);
}
float4 unpackColour(uint c) { return float4(c & 255, (c >> 8) & 255, (c >> 16) & 255, c >> 24) / 255; }

/// How one particle starts.
struct Start { float3 offset; float3 velocity; float life; float size; };

Start startOf(Launch l, Appearance a, bool inSpace, uint chance)
{
    Start s;
    s.life = lerp(l.life.x, l.life.y, nextChance(chance));
    s.size = 1 - a.sizeSpread * nextChance(chance);
    s.offset.x = l.area.x * (2 * nextChance(chance) - 1);
    s.offset.y = l.area.y * (2 * nextChance(chance) - 1);
    s.offset.z = l.area.z * (2 * nextChance(chance) - 1);
    float speed = lerp(l.speed.x, l.speed.y, nextChance(chance));
    float side = nextChance(chance), around = nextChance(chance) * 6.2831853;
    if (!inSpace) {
        float angle = atan2(l.direction.y, l.direction.x) + l.spread * (2 * side - 1);
        s.velocity = float3(cos(angle), sin(angle), 0) * speed;
        return s;
    }
    float3 ahead = normalize(l.direction);
    float3 right = normalize(cross(abs(ahead.y) < 0.99 ? float3(0, 1, 0) : float3(1, 0, 0), ahead));
    float along = lerp(cos(min(l.spread, 3.1415927)), 1, side), out_ = sqrt(max(1 - along * along, 0));
    s.velocity = (ahead * along + (right * cos(around) + cross(ahead, right) * sin(around)) * out_) * speed;
    return s;
}

// ── Calculated particles ──

/// Where a particle is `age` seconds after it left `from`: the exact path under gravity and drag, then the turbulence.
float3 travelled(Motion m, float3 from, float3 velocity, float age, float share, bool inSpace)
{
    // v' = gravity - drag v. The two factors go to age and age² / 2 as the drag goes to 0, where the division can't be done.
    float k = m.drag * age;
    float slowed = k < 0.02 ? age * (1 - k / 2 + k * k / 6) : (1 - exp(-k)) / m.drag;
    float fallen = k < 0.02 ? age * age * (0.5 - k / 6 + k * k / 24) : (age - slowed) / m.drag;
    float3 at = from + velocity * slowed + m.gravity * fallen;
    if (m.sway == 0) return at;
    float3 q = at / m.swayWidth * 6.2831853;
    float3 carried;
    carried.x = 0.65 * sin(q.y + 1.3 * gameTime) + 0.35 * sin(2.1 * q.y - 1.7 * gameTime + q.x);
    carried.y = 0.4 * sin(q.x - 1.1 * gameTime) + 0.2 * sin(1.9 * q.x + 2.3 * gameTime + q.y);
    carried.z = inSpace ? 0.65 * sin(q.y - 1.2 * gameTime + 2) + 0.35 * sin(2.3 * q.x + 1.5 * gameTime) : 0;
    return at + carried * m.sway * share;
}

/// Notes when an emitter was made, and what its particles' chances follow from. Not its id: that isn't the same every run.
void begin(inout Emitter m, float3 at)
{
    m.started = gameTime;
    m.seed = mixBits(asuint(gameTime) ^ mixBits(asuint(at.x) ^ mixBits(asuint(at.y) ^ mixBits(asuint(at.z)))));
}

/// Starts this frame's particles of each stream and keeps where it is now.
void RecordPaths(ref Emitter m, ref Path p, in Launch l, in touch.Position now)
{
    float3 at = now.position;
    if (m.started < 0) begin(m, at);
    if (p.count == 0) {
        p.count = 1;
        p.interval = max(l.life.y, 0.001) / (PathPoints - 1);
        p.since = 0;
        p.points[0] = at;
        p.emitted[0] = m.emitted;
    }
    else {
        if (m.runs == 0 || gameTime - m.started < m.runs) {
            m.owed += max(m.rate, 0) * dt * 256;
            uint whole = uint(m.owed);
            m.emitted += whole;
            m.owed -= whole;
        }
        // The places kept are exactly an interval apart, on the line from last frame's place to this one's.
        float since = p.since + dt;
        for (uint i = 0; i < PathPoints && since >= p.interval; i++) {
            since -= p.interval;
            float share = saturate(1 - since / max(dt, 1e-6));
            uint k = p.count % PathPoints;
            p.points[k] = lerp(p.last, at, share);
            p.emitted[k] = p.lastEmitted + uint(share * float(m.emitted - p.lastEmitted));
            p.count++;
        }
        p.since = min(since, p.interval);
    }
    p.last = at;
    p.lastEmitted = m.emitted;
}

/// The oldest place a path keeps, in steps back from the newest.
uint oldestStep(Path* p) { return min(p->count, PathPoints) - 1; }
uint pathSlot(Path* p, uint step) { return (p->count - 1 - step) % PathPoints; }

/// Emitter.emitted at a stream's oldest place, whole particles.
uint firstEmitted(Path* p) { return p->emitted[pathSlot(p, oldestStep(p))] & ~255u; }

/// Says how many particles each emitter draws, and deletes those that are done.
void PlaceEmitters(Entity e, ref Emitter m, ref DynamicMesh mesh, in Launch l, in touch.Position at)
{
    if (m.started < 0) begin(m, at.position);
    bool stream = has<Path>(e.id);
    if ((!stream || m.runs > 0) && gameTime - m.started > l.life.y + (stream ? m.runs : 0)) { cmd.Delete(e); return; }
    uint count = m.count;
    if (stream) {
        Path* p = at<Path>(e.id);
        count = p->count == 0 ? 0 : (m.emitted - firstEmitted(p)) >> 8;
    }
    mesh = DynamicMesh(count);
}

/// Where a stream was `step` places back, and how long ago. -1 is now.
float3 pathPoint(Path* p, int step, out float age)
{
    age = step < 0 ? 0 : p->since + step * p->interval;
    return step < 0 ? p->last : p->points[pathSlot(p, uint(step))];
}

/// Where and how long ago the particle that is `behind` (in 256ths of a particle) the newest was born.
float3 bornAt(Path* p, uint behind, out float age)
{
    // The newest place that had been left when it was born. Those further back are further behind.
    int low = 0, high = int(oldestStep(p));
    while (low < high) {
        int middle = (low + high) / 2;
        if (p->lastEmitted - p->emitted[pathSlot(p, uint(middle))] >= behind) high = middle;
        else low = middle + 1;
    }
    float ageBefore, ageAfter;
    float3 before = pathPoint(p, low, ageBefore), after = pathPoint(p, low - 1, ageAfter);
    float behindBefore = float(p->lastEmitted - p->emitted[pathSlot(p, uint(low))]);
    float behindAfter = low == 0 ? 0 : float(p->lastEmitted - p->emitted[pathSlot(p, uint(low - 1))]);
    float share = saturate((behindBefore - float(behind)) / max(behindBefore - behindAfter, 1));
    age = lerp(ageBefore, ageAfter, share);

    // A cubic between the two places, with at each the slope between the places to either side of it.
    float span = max(ageBefore - ageAfter, 1e-6), further;
    float3 slopeBefore = after - before, slopeAfter = slopeBefore;
    if (low < int(oldestStep(p))) {
        float3 point = pathPoint(p, low + 1, further);
        slopeBefore = (after - point) * (span / (further - ageAfter));
    }
    if (low > 0) {
        float3 point = pathPoint(p, low - 2, further);
        slopeAfter = (point - before) * (span / max(ageBefore - further, 1e-6));
    }
    float s = share, s2 = s * s, s3 = s2 * s;
    return before * (2 * s3 - 3 * s2 + 1) + slopeBefore * (s3 - 2 * s2 + s) + after * (3 * s2 - 2 * s3) + slopeAfter * (s3 - s2);
}

// ── World particles ──

const uint AliveWords = 1563;       // a bit for each number: WorldParticleCap / 32
const uint BlockNumbers = 512;      // numbers in a block
const uint Blocks = 98;
const uint WorldThreads = 256;
const uint CellSlots = 4096;
const uint Levels = 31;             // grid sizes: level l has cells 2^(l - LevelBias) wide
const int LevelBias = 10;

/// Worked out again every update.
[Scratch] singleton Work {
    uint alive[AliveWords];         // by number: whether that particle lives on
    uint older[Blocks];             // how many do in each block, then in all the blocks before it
    uint thrown;
    uint removed;                   // how many of the oldest make room for the thrown
    uint kept;
    uint levels;                    // the grids that hold a shape
    uint offPlane;                  // some shape is off the z = 0 plane
}

struct ShapeRow { uint id; uint next; };                        // next: row + 1

[Uncompared] pool Buffer order { type: uint, rows: 50000 };                  // by number: the particle's entity id
[Uncompared] pool Buffer cells { type: uint, rows: 4096 };                   // hash table of grid cells: row + 1 of a slot's first shape
[Uncompared] pool Buffer shapeRows { type: ShapeRow, rows: 8192 };           // the shapes particles can meet

void UpdateWorld()
{
    ClearWork();
    MarkAlive();
    CountThrown();
    MakeRoom();
    FileShapes();
    MoveParticles();
    SpawnThrown();
    PlaceKinds();
}

[Threads(WorldThreads)]
void ClearWork(uint i)
{
    for (uint k = i; k < CellSlots; k += WorldThreads) cells[k] = 0;
    for (uint k = i; k < AliveWords; k += WorldThreads) Work.alive[k] = 0;
    if (i < Blocks) Work.older[i] = 0;
    Work.thrown = 0;
    Work.levels = 0;
    Work.offPlane = 0;
}

float cellWidth(uint level) { return exp2(float(int(level) - LevelBias)); }

uint cellSlot(int3 cell, uint level)
{
    return mixBits(uint(cell.x) * 73856093 ^ uint(cell.y) * 19349663 ^ uint(cell.z) * 83492791 ^ level * 2654435761) & (CellSlots - 1);
}

/// Files each shape in the cell its centre is in, of the grid whose cells are as wide as the shape or up to twice that.
void FileShapes(Entity e, in touch.Position p, in touch.Shape s)
{
    if (s.layers == 0) return;
    uint row = threadIndex;
    float3 reach = abs(s.half) + s.radius;
    float across = 2 * max(reach.x, max(reach.y, reach.z));
    uint level = uint(clamp(int(ceil(log2(max(across, 1e-6)))) + LevelBias, 0, int(Levels) - 1));
    Work.levels |= 1u << level;
    if (p.position.z != 0) Work.offPlane |= 1;
    uint next;
    InterlockedExchange(cells[cellSlot(int3(floor(p.position / cellWidth(level))), level)], row + 1, next);
    ShapeRow filed = { e.id, next };
    shapeRows[row] = filed;
}

bool livesOn(WorldParticle p) { return has<Collision>(p.kind & ~Stuck) && (p.life == 0 || gameTime - p.born < p.life); }

void MarkAlive(in WorldParticle p)
{
    if (!livesOn(p)) return;
    Work.alive[p.number / 32] |= 1u << (p.number % 32);
    Work.older[p.number / BlockNumbers]++;
}

void CountThrown(Throw t) { if (has<Collision>(t.kind.id)) Work.thrown += t.count; }

/// Works out how many of the oldest go, so that the thrown fit under the cap, and sees to it that every shape has a row.
void MakeRoom()
{
    if (!shapeRows.reserve(Count<touch.Shape>())) return;
    uint alive = 0;
    for (uint b = 0; b < Blocks; b++) {
        uint count = Work.older[b];
        Work.older[b] = alive;
        alive += count;
    }
    uint arriving = min(Work.thrown, WorldParticleCap);
    uint removed = max(alive + arriving, WorldParticleCap) - WorldParticleCap;
    Work.removed = removed;
    Work.kept = alive - removed;
    World.count = alive - removed + arriving;
    World.replaced += removed + Work.thrown - arriving;
}

/// How many of the particles that live on are older than number `n`.
uint olderThan(uint n)
{
    uint count = Work.older[n / BlockNumbers];
    for (uint w = n / BlockNumbers * (BlockNumbers / 32); w < n / 32; w++) count += countbits(Work.alive[w]);
    return count + countbits(Work.alive[n / 32] & ((1u << (n % 32)) - 1));
}

/// A particle in a shape: the way out, how far that is, and the shape.
struct Meeting { float3 normal; float depth; Entity other; };

/// Whether a ball is in a shape, and the way out of it.
bool meets(float3 centre, float radius, uint id, out Meeting m)
{
    touch.Shape s = get<touch.Shape>(id);
    float3 apart = centre - get<touch.Position>(id).position, half = abs(s.half);
    float3 side = float3(apart.x < 0 ? -1 : 1, apart.y < 0 ? -1 : 1, apart.z < 0 ? -1 : 1);
    float3 gap = abs(apart) - half;
    float round = radius + s.radius;
    m.other = entityOf(id);
    m.normal = float3(0, -1, 0);
    m.depth = round;
    if (any(gap > 0)) {
        float3 between = max(gap, float3(0)) * side;
        float distance = length(between);
        m.normal = between / distance;
        m.depth = round - distance;
        return distance < round;
    }
    // Its centre is in the box: out along the axis that is shortest. z isn't one in a 2D game, where no box has a depth.
    float least = 1e30;
    for (uint k = 0; k < 3; k++) {
        if (half[k] <= 0 || -gap[k] >= least) continue;
        least = -gap[k];
        m.normal = float3(k == 0 ? side.x : 0, k == 1 ? side.y : 0, k == 2 ? side.z : 0);
    }
    if (least < 1e30) m.depth = least + round;
    return true;
}

/// The shape on `layers` a ball is deepest in. Of two as deep the one with the lower id, whatever order they are filed in.
bool findShape(float3 centre, float radius, uint layers, out Meeting found)
{
    found = {};
    bool any = false;
    for (uint bits = Work.levels; bits != 0; bits &= bits - 1) {
        uint level = firstbitlow(bits);
        float width = cellWidth(level);
        int3 low = int3(floor((centre - radius) / width - 0.5)), high = int3(floor((centre + radius) / width + 0.5));
        if (Work.offPlane == 0) { low.z = 0; high.z = 0; }
        for (int z = low.z; z <= high.z; z++)
            for (int y = low.y; y <= high.y; y++)
                for (int x = low.x; x <= high.x; x++)
                    for (uint r = cells[cellSlot(int3(x, y, z), level)]; r != 0; r = shapeRows[r - 1].next) {
                        uint id = shapeRows[r - 1].id;
                        Meeting m;
                        if ((get<touch.Shape>(id).layers & layers) == 0 || !meets(centre, radius, id, m)) continue;
                        if (any && (m.depth < found.depth || (m.depth == found.depth && m.other.id > found.other.id))) continue;
                        any = true;
                        found = m;
                    }
    }
    return any;
}

/// What a world particle does where it meets a shape: this is all of its response, for engine.physics to take over.
void respond(inout WorldParticle p, Collision k, Meeting m)
{
    p.position += m.normal * m.depth;
    if (k.sticks != 0) {
        p.velocity = float3(0, 0, 0);
        p.kind |= Stuck;
        return;
    }
    float into = -dot(p.velocity, m.normal);
    if (into <= 0) return;
    float3 along = p.velocity + m.normal * into;
    float slide = length(along), taken = k.friction * (1 + k.bounce) * into;
    // A particle at rest is pulled into the shape by one step of gravity each step, and gives back less of it each time.
    p.velocity = along * (slide > taken ? 1 - taken / slide : 0) + m.normal * (into * k.bounce);
}

/// Deletes the dead and the oldest over the cap, numbers the rest from 0 again and moves them.
void MoveParticles(Entity e, ref WorldParticle p)
{
    if (!livesOn(p)) { cmd.Delete(e); return; }
    uint older = olderThan(p.number);
    if (older < Work.removed) { cmd.Delete(e); return; }
    p.number = older - Work.removed;
    order[p.number] = e.id;
    if (particleStuck(p)) return;

    uint kind = p.kind;
    Motion m = get<Motion>(kind);
    Collision k = get<Collision>(kind);
    p.velocity = (p.velocity + m.gravity * dt) * exp(-m.drag * dt);
    if (k.touches == 0) { p.position += p.velocity * dt; return; }
    float radius = 0.5 * particleSize(get<Appearance>(kind), p.size, lifeShare(p));
    uint steps = clamp(uint(ceil(length(p.velocity) * dt / max(radius, 1e-6))), 1, 8);
    for (uint i = 0; i < steps && !particleStuck(p); i++) {
        p.position += p.velocity * (dt / steps);
        Meeting met;
        if (!findShape(p.position, radius, k.touches, met)) continue;
        float speed = -dot(p.velocity, met.normal);
        respond(p, k, met);
        if (k.hitSpeed > 0 && speed >= k.hitSpeed) cmd.Emit(ParticleHit(e, met.other, p.position, met.normal, speed));
    }
}

/// Makes what was thrown, in the order it was: of more than the cap in one frame, the last.
void SpawnThrown(WorldRoot, Throw[] thrown)
{
    uint arriving = min(Work.thrown, WorldParticleCap), skipped = Work.thrown - arriving, number = Work.kept, nth = 0;
    for (uint t = 0; t < thrown.count; t++) {
        Throw one = thrown[t];
        if (!has<Collision>(one.kind.id)) continue;
        uint first = min(skipped, one.count);
        skipped -= first;
        nth += first;
        Launch l = get<Launch>(one.kind.id);
        Appearance a = get<Appearance>(one.kind.id);
        bool inSpace = has<InSpace>(one.kind.id);
        for (uint i = first; i < one.count; i++) {
            Start s = startOf(l, a, inSpace, mixBits(asuint(gameTime) ^ mixBits(nth++)));
            WorldParticle p;
            p.position = one.position + s.offset;
            p.born = gameTime;
            p.velocity = one.velocity + s.velocity;
            p.life = s.life;
            p.colour = one.colour;
            p.size = s.size;
            p.number = number;
            p.kind = one.kind.id;
            Entity e = cmd.Spawn(p);
            order[number++] = e.id;
        }
    }
}

void PlaceKinds(ref DynamicMesh mesh, Collision) { mesh = DynamicMesh(World.count); }

/// How much of its life a world particle has had, 0 to 1.
public float lifeShare(WorldParticle p) { return p.life > 0 ? saturate((gameTime - p.born) / p.life) : 0; }

// ── Drawing ──

/// A particle as a look sees it.
public struct DrawnParticle {
    float4 colour;      // what [Blend(Premultiplied)] takes, `add` included: multiply it by how much of the pixel is covered
    float age;          // 0 at its birth, 1 at its death
    float chance;       // a number of its own, 0 to 1
};

/// In a look: the particle it draws, which PlaceParticle hands over in px.worldPos and px.normal. px.uv is the place on it, 0 to 1, and px.local the pixels (or units) from its middle.
public DrawnParticle drawnParticle(float3 worldPos, float3 normal)
{
    DrawnParticle d = { float4(worldPos, normal.x), normal.y, normal.z };
    return d;
}

/// Where a particle is drawn.
struct Placed { float3 position; float size; float share; float turn; float chance; float4 colour; };

float particleSize(Appearance a, float size, float share) { return lerp(a.startSize, a.endSize, share) * size; }

/// Particle `i` of an emitter, the oldest first. False when it has died.
bool placeEmitted(uint id, uint i, Appearance a, bool inSpace, out Placed d)
{
    d = {};
    Emitter m = get<Emitter>(id);
    float3 from;
    float age;
    uint number = i;
    if (has<Path>(id)) {
        Path* p = at<Path>(id);
        number = firstEmitted(p) + (i + 1) * 256;
        from = bornAt(p, m.emitted - number, age);
    }
    else {
        from = get<touch.Position>(id).position;
        age = gameTime - m.started;
    }
    uint chance = mixBits(m.seed ^ mixBits(number));
    Start s = startOf(get<Launch>(id), a, inSpace, chance);
    if (m.started < 0 || age < 0 || age >= s.life) return false;
    d.chance = nextChance(chance);
    d.share = age / s.life;
    d.position = travelled(get<Motion>(id), from + s.offset, s.velocity, age, d.share, inSpace);
    d.size = particleSize(a, s.size, d.share);
    d.turn = 6.2831853 * d.chance + a.turn * (2 * nextChance(chance) - 1) * age;
    d.colour = float4(1, 1, 1, 1);
    return true;
}

/// World particle `i`, if it is of the kind `id`.
bool placeWorld(uint id, uint i, Appearance a, out Placed d)
{
    d = {};
    uint particle = order[i];
    if (!has<WorldParticle>(particle)) return false;
    WorldParticle p = get<WorldParticle>(particle);
    if ((p.kind & ~Stuck) != id || p.number != i) return false;
    uint chance = asuint(p.size) ^ asuint(p.born);
    d.chance = nextChance(chance);
    d.share = lifeShare(p);
    d.position = p.position;
    d.size = particleSize(a, p.size, d.share);
    d.turn = 6.2831853 * d.chance + 2 * p.position.x / max(d.size, 1e-6);
    d.colour = unpackColour(p.colour);
    return true;
}

[Corners(6)]
void PlaceParticle(Corner c, Entity e, Particle)
{
    static const float2 corners[6] = { float2(0, 0), float2(1, 0), float2(1, 1), float2(0, 0), float2(1, 1), float2(0, 1) };
    float2 uv = corners[c.index];
    Appearance a = get<Appearance>(e.id);
    bool inSpace = has<InSpace>(e.id);
    Placed d;
    bool drawn = has<Collision>(e.id) ? placeWorld(e.id, c.primitive, a, d) : placeEmitted(e.id, c.primitive, a, inSpace, d);
    view.View v;
    if (inSpace && !view.drawnView(v)) drawn = false;
    if (!drawn) {
        // All six corners in one place past the edge: no triangle.
        c.place(float4(2, 2, 0, 1), uv, uv, uv, float3(0, 0, 0), float3(0, 0, 0));
        return;
    }
    float2 local = (uv - 0.5) * d.size;
    float2 turned = float2(local.x * cos(d.turn) - local.y * sin(d.turn), local.x * sin(d.turn) + local.y * cos(d.turn));
    float2 across = float2(2, -2) / screenSize;     // a pixel, in clip space
    float4 clip = float4((d.position.xy + turned) * across + float2(-1, 1), 0, 1);
    if (inSpace) {
        clip = view.viewClip(v, d.position);
        clip.xy += turned * v.pixelsPerUnit * across;
    }
    float4 colour = lerp(a.startColour, a.endColour, d.share) * d.colour;
    if (a.fadeIn > 0) colour.a *= saturate(d.share / a.fadeIn);
    c.place(clip, uv, local, float2(d.size, d.size), colour.rgb * colour.a, float3(colour.a * (1 - a.add), d.share, d.chance));
}

[Blend(Premultiplied)]
colour SoftLook(DynamicMesh, Particle, !OwnLook, Pixel px)
{
    float2 from = px.uv * 2 - 1;
    float cover = saturate(1 - dot(from, from));
    return drawnParticle(px.worldPos, px.normal).colour * (cover * cover);
}
