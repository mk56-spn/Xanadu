module engine.physics;
using engine.touch as touch;
using engine.touch_points as points;

// Rigid bodies that fall, collide, stack, roll and hang from joints, on the GPU.
//
//     prefab Crate : physics.Body { touch.Shape(half: float3(20, 20, 0)); DrawRect; }
//     prefab Floor : physics.Wall { touch.Shape(half: float3(900, 20, 0), touches: 0); DrawRect; }
//     void Jump(Entity e, Player) { if (keyPressed(KeySpace)) physics.push(e, float3(0, -400, 0)); }
//     void Frame() { Jump(); physics.Step(); DrawCrates(); }
//
// A shape with a Surface is solid. With a Velocity too it moves, and with a Mass too it is pushed: a `Wall` stands still, a
// `Mover` goes where its Velocity says and nothing stops it (a lift), a `Body` does all of it. A shape without a Surface is
// only told what touches it. Where a shape is and how it is turned are engine.touch's Position and Rotation. A 2D game leaves
// every z at 0, and its bodies turn only about z.
//
// Lengths are the game's own: `Physics.metre` says how many make a metre, 100 in a game measured in pixels, 1 in one measured
// in metres. y is down. Two solids meet when either is told about the other's layer (touch.Shape's `layers` and `touches`).
//
// Push bodies from any system with `push`, `pushAt`, `turn` and `force`, before or after Step, or write their Velocity and
// Spin. `Step` sends touch's events, and a `Hit` for each blow. `impulseOf` says how hard two shapes press together.
//
// Joints are relations: `cmd.Add(a, physics.hinge(b, anchor, otherAnchor))`, each anchor in its own body's space. There are
// distance, hinge, weld and spring; one with `breaks` set comes apart under that force and sends JointBroke. `spawnRope`
// and `spawnSoftBody` make ropes and soft bodies out of them.
//
// How it works: time goes in steps of 1/240 s, up to 8 a frame; a longer frame loses the rest (`Physics.lost`). Each step
// every body adds up what all its contacts and joints ask of it, from the velocities all bodies had a moment before, and
// repeats that. Each contact is worked out by both of its bodies, which come to the same numbers, so nothing is written by
// two threads. Live runs of one scene still differ, and joints can come apart (Docs/xslang/frame-lists.md, Physics). A body with n contacts shares its mass between them, which keeps the sum
// from overshooting. The impulses of the last frame are where the next one starts, so a stack settles over a few
// frames and then sleeps. A body never moves further in a frame than it looked for others, so it can't pass through a wall.

/// How far something moves in a second.
public component Velocity { float3 velocity; }

/// The axis it turns about, as long as the radians it turns in a second: z in a 2D game, clockwise on screen.
public component Spin { float3 spin; }

/// What makes a shape solid. Two surfaces' friction is the root of its product, their bounce the larger.
public component Surface {
    float friction = 0.6;           // how much of the pressing force can be held sideways
    float bounce = 0;               // how much of its speed a hit gives back, 0 to 1
}

/// What makes a body give way to others.
public component Mass {
    float mass = 1;
    float gravity = 1;              // how much of Physics.gravity it feels
    float drag = 0;                 // how much of its speed and spin it loses in a second
    float turning = 1;              // how easily it turns; 0 never, for a character that stays upright
}

/// How long a body has been still. From SleepAfter on it is asleep, until something it touches moves or it is pushed.
public component Rest { float seconds; }

/// What a body was pushed by since the last frame, in whole numbers, so that the order of pushes makes no difference.
component Pushed { int3 velocity; int3 spin; }

/// Where a body's numbers are this step (`slot`), its contacts and how many joints it has. `key` is its place among others for
/// as long as it lives. It comes from where it was at first, for ids differ from run to run where many threads spawned the bodies.
component Rows { uint slot; uint key; uint first; uint count; uint joints; uint step; }

/// Solid, and never moves.
public prefab Wall { touch.Position; touch.Rotation; touch.Shape(touches: 0); Surface; }
/// Solid, and moves by its Velocity and Spin only.
public prefab Mover : Wall { touch.Nearby; Velocity; Spin; Rest; Rows; Pushed; }
/// Solid, and pushed about.
public prefab Body : Mover { touch.Shape; Mass; }

/// `self` hit `other` at `speed`. Sent to every solid that is told about the other, in the frame of the blow.
public event Hit { Entity self; Entity other; float3 point; float3 normal; float impulse; float speed; }

/// The joint from `owner` to `other` broke under `force`.
public event JointBroke { Entity owner; Entity other; float force; }

public singleton Physics {
    float3 gravity = float3(0, 980, 0);
    float metre = 100;              // how many units make a metre
    float speed = 1;                // of time; 0 stands still
    uint bodies;                    // that move
    uint awake;
    float lost;                     // seconds left out because frames were too long, or a table had to grow
    bool waiting;                   // no step was taken this frame, because a table is growing
}

public const float StepTime = 1.0 / 240;
public const float SleepAfter = 0.5;

// ── Joints ──

public enum JointKind { Distance, Hinge, Weld, Spring };

/// Holds its owner to `other`. Anchors are in each one's own space. An owner has at most one joint to each other entity.
public relation Joint by other {
    Entity other;
    JointKind kind;
    float3 anchor;
    float3 otherAnchor;
    float length;                   // between the anchors, for Distance and Spring
    float hertz;                    // how fast it pulls back, in swings a second; 0 is as stiff as a step allows
    float damping;                  // how soon it stops swinging: 1 at once, 0 never
    float breaks;                   // the force it breaks under; 0 never
    float4 turn;                    // other's rotation seen from the owner, for Weld
    uint collide;                   // 1: the two still push each other
    float force;                    // it held in the last step
    float3 impulse;
    float3 twist;
    uint row;
}

Joint jointOf(JointKind kind, Entity other, float3 anchor, float3 otherAnchor)
{
    Joint j = {};
    j.other = other;
    j.kind = kind;
    j.anchor = anchor;
    j.otherAnchor = otherAnchor;
    j.turn = float4(0, 0, 0, 1);
    j.damping = 1;
    return j;
}

/// Keeps the anchors `length` apart.
public Joint distance(Entity other, float3 anchor, float3 otherAnchor, float length)
{
    Joint j = jointOf(JointKind.Distance, other, anchor, otherAnchor);
    j.length = length;
    return j;
}

/// Keeps the anchors together; both turn freely about them.
public Joint hinge(Entity other, float3 anchor, float3 otherAnchor) { return jointOf(JointKind.Hinge, other, anchor, otherAnchor); }

/// Keeps the anchors together and `other` turned by `turn` as seen from the owner.
public Joint weld(Entity other, float3 anchor, float3 otherAnchor, float4 turn)
{
    Joint j = jointOf(JointKind.Weld, other, anchor, otherAnchor);
    j.turn = turn;
    return j;
}

/// Pulls the anchors to `length` apart, swinging `hertz` times a second.
public Joint spring(Entity other, float3 anchor, float3 otherAnchor, float length, float hertz, float damping)
{
    Joint j = jointOf(JointKind.Spring, other, anchor, otherAnchor);
    j.length = length;
    j.hertz = hertz;
    j.damping = damping;
    return j;
}

// ── Ropes and soft bodies ──

/// A piece of a rope: a capsule along its own x.
public prefab RopeLink : Body { }

/// A ball of a soft body.
public prefab SoftPoint : Body { SoftPart; }
/// Which soft body a ball is of, by the ball of its first corner, and its place in it.
public component SoftPart { Entity body; uint column; uint row; }

/// The two ends of a rope, to join to other things, and where on each the end is.
public struct Rope { Entity first; Entity last; float3 start; float3 end; };

/// Spawns a rope from `from` to `to`: `count` links that weigh `mass` together, hinged end to end. Both ends hang loose.
/// The links are RopeLinks with nothing to draw: give them a look with cmd.Add.
///
///     physics.Rope r = physics.spawnRope(from, to, 20, 4, 1);
///     cmd.Add(r.first, physics.hinge(post, r.start, postAnchor));
public Rope spawnRope(float3 from, float3 to, uint count, float radius, float mass)
{
    count = max(count, 1);
    float3 along = (to - from) / count;
    float half = 0.5 * length(along);
    float3 way = half > 0 ? along / (2 * half) : float3(1, 0, 0);
    // The shortest turn from x to the way it goes.
    float4 rotation = way.x < -0.9999 ? float4(0, 0, 1, 0) : normalize(float4(0, -way.z, way.y, 1 + way.x));
    Rope rope = {};
    rope.start = float3(-half, 0, 0);
    rope.end = float3(half, 0, 0);
    for (uint i = 0; i < count; i++) {
        Entity e = cmd.Spawn(RopeLink, touch.Position(from + along * (i + 0.5)), touch.Rotation(rotation),
            touch.Shape(half: float3(max(half - radius, 0), 0, 0), radius: radius), Mass(mass: mass / count, drag: 0.5));
        if (i == 0) rope.first = e;
        else cmd.Add(rope.last, hinge(e, rope.end, rope.start));
        rope.last = e;
    }
    return rope;
}

const uint MostAcross = 64;

/// Spawns a soft body `size` large around `middle`: `across` by `down` balls (2 to 64 across, more are made 64) that weigh
/// `mass` together, each tied to the ones around it by springs that swing `hertz` times a second; more is firmer. Gives its
/// first ball, which every ball's SoftPart names. The balls are SoftPoints with nothing to draw.
public Entity spawnSoftBody(float3 middle, float2 size, uint across, uint down, float mass, float hertz)
{
    across = clamp(across, 2, MostAcross);
    down = max(down, 2);
    // The balls' outsides are the body's outside.
    float radius = 0.35 * min(size.x / across, size.y / down);
    float2 gap = (size - 2 * radius) / float2(across - 1, down - 1);
    float slant = length(gap);
    Entity above[64], body = {};
    for (uint y = 0; y < down; y++) {
        Entity left = {}, corner = {};
        for (uint x = 0; x < across; x++) {
            float3 at = middle + float3(radius - 0.5 * size + gap * float2(x, y), 0);
            Entity e = cmd.Spawn(SoftPoint, touch.Position(at), touch.Shape(radius: radius), Mass(mass: mass / (across * down)));
            if (x == 0 && y == 0) body = e;
            cmd.Add(e, SoftPart(body, x, y));
            if (x > 0) cmd.Add(e, spring(left, float3(0), float3(0), gap.x, hertz, 0.7));
            if (y > 0) {
                cmd.Add(e, spring(above[x], float3(0), float3(0), gap.y, hertz, 0.7));
                if (x > 0) cmd.Add(e, spring(corner, float3(0), float3(0), slant, hertz, 0.7));
                if (x + 1 < across) cmd.Add(e, spring(above[x + 1], float3(0), float3(0), slant, hertz, 0.7));
            }
            corner = above[x];
            above[x] = e;
            left = e;
        }
    }
    return body;
}

// ── What the solver works on ──

/// A body for one frame. Row 0 stands for everything that doesn't move.
struct BodyRow {
    Entity entity; uint key;
    float3 position;
    float weight;                   // 1 / mass; 0 can't be pushed
    float3 ease;                    // how easily it turns: the inverse of its inertia in the world, the diagonal
    float3 easeOff;                 // and xy, xz, yz
    float3 pull;                    // the speed a step's gravity adds
    float slow;                     // what a step's drag leaves
    float most;                     // how far it may move this frame
    float rest;
    float share;                    // the contacts and joints its mass is shared between
    uint firstLink;
    uint awake;
};

/// Where a body has got to in the frame. Two of each: a pass reads one and writes the other.
struct Motion { float3 velocity; float3 spin; float3 moved; float4 turned; };

/// The other of a contact, and its key.
struct Met { Entity other; uint key; };

/// One of a body's contacts. `a` is the one of the two with the lower key, and everything is as seen from it.
struct ContactRow {
    Met met; uint slot;             // of the other
    bool leads;                     // the body is a
    uint first; uint count;         // points
    float3 normal;                  // from a to b
    float3 between;                 // from a's middle to b's
    float friction; float bounce;
};

struct PointRow {
    float3 arm;                     // from a's middle
    float apart;
    float closing;                  // how fast they came apart as the frame started; negative: together
    float3 impulse;                 // along the normal and the two ways across it
    float kept;                     // of the normal impulse, what the last step started from
    float total;                    // normal impulse of the whole frame
};

/// A joint as one of its bodies sees it: each has a row of its own, which come to the same numbers.
struct LinkRow {
    Entity owner; Entity other; uint a; uint b;
    uint next; uint key;            // of the end that isn't this body
    JointKind kind; uint collide;
    float3 armA; float3 armB; float3 between;
    float length; float rate; float soft;
    float4 turnA; float4 turnB;     // a's rotation as the weld wants b, and b's
    float3 impulse; float3 twist;
    float most;                     // the largest force in the frame
};

singleton Solver {
    float left;                     // time not yet stepped
    uint steps;                     // this frame
    uint step;                      // frames that stepped, which says whose contacts are the last one's
    uint slots; uint rows; uint points; uint links;
    uint joints;                    // in the world
    float3 gravity;                 // of the last step
    bool wake;                      // gravity has changed, so nobody sleeps on
    touch.Room slotRoom; touch.Room rowRoom; touch.Room pointRoom; touch.Room linkRoom;
}

const uint MostSteps = 8;           // a frame
// Pass 0 adds gravity and the last impulses, 1 to 6 solve, 7 to 9 take back the speed that only pushed overlaps apart.
const uint PassMove = 6;
const uint PassLast = 9;
const float PushScale = 262144;     // whole numbers in a metre a second

const uint FirstSlots = 1024, FirstRows = 4096, FirstPoints = 8192, FirstLinks = 1024;
pool Buffer bodies { type: BodyRow, rows: 1024 };
pool Buffer motions[2] { type: Motion, rows: 1024 };
pool Buffer contactRows[2] { type: ContactRow, rows: 4096 };   // by step & 1
pool Buffer pointRows[2] { type: PointRow, rows: 8192 };
pool Buffer links { type: LinkRow, rows: 1024 };

void Start()
{
    Solver.slotRoom.rows = FirstSlots;
    Solver.rowRoom.rows = FirstRows;
    Solver.pointRoom.rows = FirstPoints;
    Solver.linkRoom.rows = FirstLinks;
}

/// Bodies have fallen, hit each other and come to where they are now, and `Touching`, `TouchStarted`, `TouchEnded` and `Hit`
/// have been sent for the shapes as they were before. Call it once a frame, in place of touch.FindTouches.
public void Step()
{
    PlanSteps();
    TakePushes();
    CountJoints();
    touch.FindTouches();
    if (StepIsReady()) {
        GatherBodies();
        GatherJoints();
        PrepareBodies();
        for (uint s = 0; s < 8; s++) if (Solver.steps > s) SolveStep();
        MoveBodies();
        FinishJoints();
    }
}

void SolveStep() { for (uint pass = 0; pass < 10; pass++) SolveBodies(pass); }

// ── Pushing ──

/// Pushes a body at its middle: its speed changes by impulse / mass.
public void push(Entity e, float3 impulse)
{
    if (!has<Mass>(e) || !has<Pushed>(e)) return;
    addPush(e, impulse / get<Mass>(e).mass, float3(0));
}

/// Pushes a body at a point in the world, which turns it too.
public void pushAt(Entity e, float3 impulse, float3 at)
{
    if (!has<Mass>(e) || !has<Pushed>(e)) return;
    addPush(e, impulse / get<Mass>(e).mass, easeOf(e, cross(at - get<touch.Position>(e).position, impulse)));
}

/// Turns a body: its spin changes by impulse / inertia.
public void turn(Entity e, float3 impulse)
{
    if (has<Mass>(e) && has<Pushed>(e)) addPush(e, float3(0), easeOf(e, impulse));
}

/// Pushes a body with a force for this frame. Call it every frame the force lasts.
public void force(Entity e, float3 amount) { push(e, amount * dt); }

void addPush(Entity e, float3 velocity, float3 spin)
{
    int3 v = int3(round(velocity * (PushScale / Physics.metre))), w = int3(round(spin * PushScale));
    Pushed* p = at<Pushed>(e);
    int was;
    InterlockedAdd(p->velocity.x, v.x, was);
    InterlockedAdd(p->velocity.y, v.y, was);
    InterlockedAdd(p->velocity.z, v.z, was);
    InterlockedAdd(p->spin.x, w.x, was);
    InterlockedAdd(p->spin.y, w.y, was);
    InterlockedAdd(p->spin.z, w.z, was);
}

float3 easeOf(Entity e, float3 impulse)
{
    float4 q = get<touch.Rotation>(e).rotation;
    return points.turned(q, points.unturned(q, impulse) * easeAlong(get<touch.Shape>(e), get<Mass>(e)));
}

/// The inverse of a shape's inertia about its own axes.
float3 easeAlong(touch.Shape s, Mass m)
{
    if (m.mass <= 0) return float3(0);
    float3 h = abs(s.half);
    float r = s.radius;
    bool flat = touch.isFlat();
    // A disc in the plane, a ball in space.
    float3 square = h * h / 3 + h * (2.0 / 3 * r);
    float3 inertia = float3(square.y + square.z, square.x + square.z, square.x + square.y) + r * r * (flat ? 0.5 : 0.4);
    if (flat) inertia = float3(inertia.z);
    return m.turning / max(m.mass * inertia, 1e-12);
}

// ── A frame ──

/// How many steps this frame takes. It rounds, so that a frame about as long as a step takes one step every time.
void PlanSteps()
{
    Solver.left += dt * Physics.speed;
    int due = max(int(floor(Solver.left / StepTime + 0.5)), 0);
    if (due > int(MostSteps)) {
        Physics.lost += (due - int(MostSteps)) * StepTime;
        Solver.left -= (due - int(MostSteps)) * StepTime;
        due = int(MostSteps);
    }
    Solver.left -= due * StepTime;
    Solver.steps = uint(due);
    Solver.joints = 0;
}

void CountJoints(in Joint j) { Solver.joints++; }

/// Adds the pushes since the last frame, and looks as far ahead as each body can get in this one.
void TakePushes(ref Velocity v, ref Spin w, ref Pushed p, ref touch.Nearby near, in touch.Shape s)
{
    v.velocity += float3(p.velocity) * (Physics.metre / PushScale);
    w.spin += float3(p.spin) / PushScale;
    p = Pushed(int3(0), int3(0));
    float span = max(Solver.steps, 1) * StepTime;
    float speed = length(v.velocity) + length(w.spin) * (length(s.half) + s.radius) + length(Physics.gravity) * span;
    near.distance = 0.02 * Physics.metre + 1.5 * speed * span;
}

/// Whether a step is due and there is room for it.
bool StepIsReady()
{
    uint near = touch.Touches.near, joints = 2 * Solver.joints, moving = Count<Rows>() + 1;
    uint most = near * (touch.isFlat() ? 2 : 4);
    bool short = moving > Solver.slotRoom.rows || near > Solver.rowRoom.rows || most > Solver.pointRoom.rows || joints > Solver.linkRoom.rows;
    Solver.slotRoom = touch.roomAfter(Solver.slotRoom, wantOf(moving, Solver.slotRoom.rows), min(bodies.rows, motions.rows));
    Solver.rowRoom = touch.roomAfter(Solver.rowRoom, wantOf(near, Solver.rowRoom.rows), contactRows.rows);
    Solver.pointRoom = touch.roomAfter(Solver.pointRoom, wantOf(most, Solver.pointRoom.rows), pointRows.rows);
    Solver.linkRoom = touch.roomAfter(Solver.linkRoom, wantOf(joints, Solver.linkRoom.rows), links.rows);
    if (Solver.slotRoom.wait > 0) { bodies.ensure(Solver.slotRoom.asked); motions.ensure(Solver.slotRoom.asked); }
    if (Solver.rowRoom.wait > 0) contactRows.ensure(Solver.rowRoom.asked);
    if (Solver.pointRoom.wait > 0) pointRows.ensure(Solver.pointRoom.asked);
    if (Solver.linkRoom.wait > 0) links.ensure(Solver.linkRoom.asked);
    Physics.waiting = short || touch.Touches.waiting;
    if (Physics.waiting) { Physics.lost += Solver.steps * StepTime; return false; }
    if (Solver.steps == 0) return false;

    Solver.step++;
    Solver.wake = any(Solver.gravity != Physics.gravity);
    Solver.gravity = Physics.gravity;
    Solver.slots = 1;
    Solver.rows = 0;
    Solver.points = 0;
    Solver.links = 0;
    Physics.bodies = 0;
    Physics.awake = 0;
    BodyRow still = {};
    still.share = 1;
    still.rest = 1000;
    bodies[0] = still;
    Motion none = {};
    none.turned = float4(0, 0, 0, 1);
    motions.slot(0)[0] = none;
    motions.slot(1)[0] = none;
    return true;
}

/// The rows to ask for: twice what is used once three quarters are.
uint wantOf(uint used, uint rows) { return 4 * used > 3 * rows ? 2 * used : 0; }

void GatherBodies(Entity e, ref Rows rows, in touch.Position p, in touch.Rotation q, in touch.Shape s, in touch.Nearby near, in Velocity v, in Spin w, in Rest rest)
{
    rows.slot = Solver.slots++;
    if (rows.key == 0) rows.key = keyAt(p.position + 0.25 * v.velocity + 7 * (s.half + s.radius));
    BodyRow b = {};
    b.entity = e;
    b.key = rows.key;
    b.position = p.position;
    b.slow = 1;
    b.most = 1e30;
    b.share = 1;
    b.awake = 1;
    b.rest = any(v.velocity != 0) || any(w.spin != 0) ? 0 : 1000;
    if (has<Mass>(e.id) && get<Mass>(e.id).mass > 0) {
        Mass m = get<Mass>(e.id);
        float3 ease = easeAlong(s, m);
        float3 x = points.turned(q.rotation, float3(1, 0, 0)), y = points.turned(q.rotation, float3(0, 1, 0)), z = points.turned(q.rotation, float3(0, 0, 1));
        b.weight = 1 / m.mass;
        b.ease = x * x * ease.x + y * y * ease.y + z * z * ease.z;
        b.easeOff = x.xxy * x.yzz * ease.x + y.xxy * y.yzz * ease.y + z.xxy * z.yzz * ease.z;
        b.pull = Physics.gravity * (m.gravity * StepTime);
        b.slow = 1 / (1 + StepTime * m.drag);
        b.most = near.distance;
        b.rest = rest.seconds;
    }
    bodies[rows.slot] = b;
    motions.slot(0)[rows.slot] = Motion(v.velocity, w.spin, float3(0), float4(0, 0, 0, 1));
}

uint keyAt(float3 p)
{
    uint h = asuint(p.x + 0.0) * 73856093 ^ asuint(p.y + 0.0) * 19349663 ^ asuint(p.z + 0.0) * 83492791;
    h ^= h >> 16;
    h *= 0x7feb352d;
    h ^= h >> 15;
    return max(h, 1);
}

/// The key of a body; that of something that doesn't move is from where it is.
uint keyOf(Entity e, uint slot) { return slot != 0 ? bodies[slot].key : keyAt(touch.solidOf(e).position); }

/// The body row of an entity: 0 when it doesn't move.
uint slotOf(Entity e)
{
    if (!has<Rows>(e)) return 0;
    uint slot = get<Rows>(e).slot;
    if (slot >= Solver.slotRoom.rows || bodies[slot].entity != e) return 0;
    return slot;
}

// ── Joints ──

void GatherJoints(ref Joint j, Entity owner)
{
    uint row = Solver.links += 2;
    j.row = row;
    LinkRow l = {};
    l.owner = owner;
    l.other = j.other;
    l.a = slotOf(owner);
    l.b = slotOf(j.other);
    l.kind = j.kind;
    l.collide = j.collide;
    points.Solid a = touch.solidOf(owner), b = touch.solidOf(j.other);
    l.armA = points.turned(a.rotation, j.anchor);
    l.armB = points.turned(b.rotation, j.otherAnchor);
    l.between = b.position - a.position;
    l.length = j.length;
    l.turnA = points.turnedBy(j.turn, a.rotation);
    l.turnB = b.rotation;
    // A spring pulls back as a weight swinging `hertz` times a second would (Erin Catto, "Soft Constraints").
    bool stiff = j.hertz <= 0;
    float swing = 6.2831853 * (stiff ? 60 : min(j.hertz, 60)), a1 = 2 * (stiff ? 2 : j.damping) + StepTime * swing;
    l.rate = swing / a1;
    l.soft = 1 / (StepTime * swing * a1);
    l.impulse = j.impulse;
    l.twist = j.twist;
    for (uint side = 0; side < 2; side++) {
        uint slot = side == 0 ? l.a : l.b;
        l.next = 0;
        l.key = side == 0 ? keyOf(j.other, l.b) : keyOf(owner, l.a);
        if (slot != 0) InterlockedExchange(bodies[slot].firstLink, row + side + 1, l.next);
        links[row + side] = l;
    }
}

bool linkBefore(LinkRow* x, LinkRow* y)
{
    if (x->key != y->key) return x->key < y->key;
    return x->owner.id != y->owner.id ? x->owner.id < y->owner.id : x->other.id < y->other.id;
}

/// A body's joints in the order of the other ends' keys: threads filed them in any order.
uint sortedLinks(uint first)
{
    uint done = 0;
    while (first != 0) {
        uint l = first;
        first = links[l - 1].next;
        uint before = 0, after = done;
        while (after != 0 && linkBefore(links + (after - 1), links + (l - 1))) { before = after; after = links[after - 1].next; }
        links[l - 1].next = after;
        if (before != 0) links[before - 1].next = l; else done = l;
    }
    return done;
}

// ── Contacts ──

/// Whether a joint keeps two entities from pushing each other.
bool jointedTo(uint firstLink, Entity other)
{
    for (uint l = firstLink; l != 0; l = links[l - 1].next)
        if (links[l - 1].collide == 0 && (links[l - 1].owner == other || links[l - 1].other == other)) return true;
    return false;
}

/// Writes a body's contacts, with the impulses they had last frame, and works out whether it sleeps.
void PrepareBodies(Entity e, ref Rows rows, ref Rest rest)
{
    BodyRow* b = bodies + rows.slot;
    Rows old = rows;
    if (old.step + 1 != Solver.step) old.count = 0;
    rows.count = 0;
    rows.step = Solver.step;
    Physics.bodies++;
    if (b->weight == 0) { rest.seconds = b->rest; return; }

    uint share = 0;
    float calm = 1000, span = Solver.steps * StepTime;
    b->firstLink = sortedLinks(b->firstLink);
    for (uint l = b->firstLink; l != 0; l = links[l - 1].next) {
        share++;
        calm = min(calm, bodies[links[l - 1].a == rows.slot ? links[l - 1].b : links[l - 1].a].rest);
    }

    for (uint c = touch.firstNear(e); c != 0; c = touch.nextNear(c))
        if (pushes(touch.nearShape(c), b->firstLink)) rows.count++;
    rows.first = Solver.rows += rows.count;
    ContactRow* now = contactRows.slot(Solver.step & 1);
    ContactRow* before = contactRows.slot((Solver.step ^ 1) & 1);
    uint at = rows.first, was = old.first, end = old.first + old.count;
    for (uint c = touch.firstNear(e); c != 0; c = touch.nextNear(c)) {
        Entity other = touch.nearShape(c);
        if (pushes(other, b->firstLink)) now[at++].met = Met(other, keyOf(other, slotOf(other)));
    }
    sortMet(now + rows.first, rows.count);
    bool dropped = false;           // something that pressed on it is gone
    for (uint i = 0; i < rows.count; i++) {
        ContactRow r = contactOf(e, rows.slot, now[rows.first + i].met);
        // Both lists are in the order of the others' keys.
        while (was < end && metBefore(before[was].met, r.met)) dropped |= pressed(before[was++]);
        if (was < end && before[was].met.other == r.met.other) {
            carryImpulses(r, before[was]);
            dropped |= gapOf(r, 0) > 0.02 * Physics.metre && pressed(before[was]);
            was++;
        }
        now[rows.first + i] = r;
        // One that only passes by wakes nobody; one that will hit in this frame does, so that the blow is felt.
        if (gapOf(r, span) < 0.02 * Physics.metre) calm = min(calm, bodies[r.slot].rest);
    }
    while (was < end) dropped |= pressed(before[was++]);
    rows.joints = share;
    share += rows.count;
    b->share = max(float(share), 1);

    // Still for as long as everything it touches. The least of them spreads by one body a frame, so by SleepAfter a whole pile
    // has the same time and falls asleep in one frame. Bodies that slept early would jolt the ones on them.
    Motion m = motions.slot(0)[rows.slot];
    touch.Shape s = get<touch.Shape>(e.id);
    float slow = 0.05 * Physics.metre;
    bool still = length(m.velocity) < slow && length(m.spin) * (length(s.half) + s.radius) < slow && !dropped && rows.joints == old.joints && !Solver.wake;
    rest.seconds = still ? min(min(rest.seconds, calm) + span, 1000) : 0;
    b->awake = rest.seconds < SleepAfter ? 1 : 0;
    if (b->awake != 0) Physics.awake++;
}

bool pushes(Entity other, uint firstLink) { return has<Surface>(other) && !jointedTo(firstLink, other); }

bool metBefore(Met x, Met y) { return x.key != y.key ? x.key < y.key : x.other.id < y.other.id; }

/// Puts contacts in the order of the others' keys (a shell sort: most bodies have a handful, a few may have hundreds).
void sortMet(ContactRow* list, uint count)
{
    uint gap = 1;
    while (gap < count / 3) gap = 3 * gap + 1;
    for (; gap > 0; gap /= 3)
        for (uint i = gap; i < count; i++) {
            Met m = list[i].met;
            uint k = i;
            for (; k >= gap; k -= gap) {
                Met before = list[k - gap].met;
                if (!metBefore(m, before)) break;
                list[k].met = before;
            }
            list[k].met = m;
        }
}

ContactRow contactOf(Entity e, uint slot, Met met)
{
    ContactRow r = {};
    Entity other = met.other;
    r.met = met;
    r.slot = slotOf(other);
    bool turned = metBefore(met, Met(e, bodies[slot].key));
    r.leads = !turned;
    Entity a = e, b = other;
    if (turned) { a = other; b = e; }
    uint slotA = turned ? r.slot : slot, slotB = turned ? slot : r.slot;
    points.Meeting m;
    points.Solid sa = touch.solidOf(a), sb = touch.solidOf(b);
    points.meet(sa, sb, get<touch.Nearby>(e).distance + (r.slot != 0 ? get<touch.Nearby>(other).distance : 0), touch.isFlat(), m);
    r.normal = m.normal;
    r.between = sb.position - sa.position;
    r.count = m.count;
    r.first = Solver.points += m.count;
    Surface fa = get<Surface>(a), fb = get<Surface>(b);
    r.friction = sqrt(max(fa.friction * fb.friction, 0));
    r.bounce = max(fa.bounce, fb.bounce);
    Motion ma = motions.slot(0)[slotA], mb = motions.slot(0)[slotB];
    PointRow* rows = pointRows.slot(Solver.step & 1);
    for (uint k = 0; k < m.count; k++) {
        PointRow p = {};
        p.arm = m.points[k].xyz - sa.position;
        p.apart = m.points[k].w;
        p.closing = dot(m.normal, mb.velocity + cross(mb.spin, p.arm - r.between) - ma.velocity - cross(ma.spin, p.arm));
        rows[r.first + k] = p;
    }
    return r;
}

/// Whether a contact of the last step pressed.
bool pressed(ContactRow old)
{
    for (uint k = 0; k < old.count; k++) if (pointRows.slot((Solver.step ^ 1) & 1)[old.first + k].impulse.x > 0) return true;
    return false;
}

/// The least gap between two bodies, `ahead` seconds on.
float gapOf(ContactRow r, float ahead)
{
    float least = 1e30;
    for (uint k = 0; k < r.count; k++) {
        PointRow p = pointRows.slot(Solver.step & 1)[r.first + k];
        least = min(least, p.apart + min(p.closing, 0) * ahead);
    }
    return least;
}

/// Gives each point the impulse of the nearest one of last frame. What points that are gone held is shared by the new ones.
void carryImpulses(ContactRow r, ContactRow old)
{
    PointRow* now = pointRows.slot(Solver.step & 1) + r.first;
    PointRow* before = pointRows.slot((Solver.step ^ 1) & 1) + old.first;
    uint taken = 0, given = 0;
    for (uint n = 0; n < min(r.count, old.count); n++) {
        float best = 1e30;
        uint k = 0, o = 0;
        for (uint i = 0; i < r.count; i++)
            for (uint j = 0; j < old.count; j++) {
                if ((given >> i & 1) != 0 || (taken >> j & 1) != 0) continue;
                float3 da = now[i].arm - before[j].arm, db = da - r.between + old.between;
                float away = min(dot(da, da), dot(db, db));
                if (away < best) { best = away; k = i; o = j; }
            }
        given |= 1 << k;
        taken |= 1 << o;
        now[k].impulse = before[o].impulse;
        now[k].kept = before[o].kept;
    }
    float3 spare = float3(0);
    float kept = 0;
    for (uint j = 0; j < old.count; j++) if ((taken >> j & 1) == 0) { spare += before[j].impulse; kept += before[j].kept; }
    uint left = r.count - countbits(given);
    for (uint i = 0; i < r.count; i++) if (left > 0 && (given >> i & 1) == 0) { now[i].impulse = spare / left; now[i].kept = kept / left; }
}

// ── Solving ──

/// How a body gives way: not at all while it sleeps. Read once for each pair, for every use of it would be a load.
struct Give { float weight; float share; float3 ease; float3 easeOff; };

Give giveOf(uint slot)
{
    BodyRow* b = bodies + slot;
    Give g = {};
    g.share = b->share;
    if (b->awake == 0) return g;
    g.weight = b->weight;
    g.ease = b->ease;
    g.easeOff = b->easeOff;
    return g;
}

/// The spin an impulse gives a body.
float3 eased(Give g, float3 l)
{
    return g.ease * l + float3(g.easeOff.x * l.y + g.easeOff.y * l.z, g.easeOff.x * l.x + g.easeOff.z * l.z, g.easeOff.y * l.x + g.easeOff.z * l.y);
}

/// Two bodies' velocities while a contact or joint is worked out, and the impulses given so far: `push` on b and its
/// opposite on a, `turnA` and `turnB` about their middles. Each body counts as if it had only its share of its mass.
struct Two {
    Give a; Give b;
    float3 va; float3 wa; float3 vb; float3 wb;
    float3 push; float3 turnA; float3 turnB;
};

Two twoOf(Give a, Give b, Motion ma, Motion mb)
{
    Two t = {};
    t.a = a;
    t.b = b;
    t.va = ma.velocity; t.wa = ma.spin;
    t.vb = mb.velocity; t.wb = mb.spin;
    return t;
}

void give(inout Two t, float3 push, float3 armA, float3 armB)
{
    float3 la = -cross(armA, push), lb = cross(armB, push);
    t.push += push;
    t.turnA += la;
    t.turnB += lb;
    t.va -= push * (t.a.weight * t.a.share);
    t.wa += eased(t.a, la) * t.a.share;
    t.vb += push * (t.b.weight * t.b.share);
    t.wb += eased(t.b, lb) * t.b.share;
}

void giveTwist(inout Two t, float3 twist)
{
    t.turnA -= twist;
    t.turnB += twist;
    t.wa -= eased(t.a, twist) * t.a.share;
    t.wb += eased(t.b, twist) * t.b.share;
}

/// The speed that a unit impulse along n makes between two points: with the whole mass of the bodies (x) and their shares (y).
float2 yieldAlong(Two t, float3 n, float3 armA, float3 armB)
{
    float3 ca = cross(armA, n), cb = cross(armB, n);
    float a = t.a.weight + dot(ca, eased(t.a, ca)), b = t.b.weight + dot(cb, eased(t.b, cb));
    return float2(a + b, a * t.a.share + b * t.b.share);
}

float3 speedBetween(Two t, float3 armA, float3 armB) { return t.vb + cross(t.wb, armB) - t.va - cross(t.wa, armA); }

/// The two ways across a normal: in the plane first.
float3 acrossOf(float3 n) { return abs(n.z) < 0.7 ? normalize(float3(-n.y, n.x, 0)) : normalize(float3(0, -n.z, n.y)); }

void solveContact(ContactRow r, Motion ma, Motion mb, uint pass, inout Two t)
{
    PointRow* rows = pointRows.slot(Solver.step & 1) + r.first;
    float3 t1 = acrossOf(r.normal), t2 = cross(r.normal, t1);
    float slop = 0.005 * Physics.metre;
    // An overlap is pushed apart as a stiff, heavily damped spring would, and no faster than this.
    const float swing = 6.2831853 * 30, a1 = 2 * 10 + StepTime * swing, rate = swing / a1, soft = 1 / (StepTime * swing * a1);
    float mostPush = 3 * Physics.metre;

    for (uint k = 0; k < r.count; k++) {
        PointRow p = rows[k];
        float3 armA = p.arm, armB = p.arm - r.between;
        if (pass == 0 && p.impulse.x <= 0) {
            if (p.kept != 0) rows[k].kept = 0;
            continue;
        }
        float2 yield = yieldAlong(t, r.normal, armA, armB);
        if (yield.x <= 0) continue;
        if (pass == 0) {
            // Starts from the last impulse, but a blow is over: only what was also there the step before goes on.
            float start = min(p.impulse.x, 2 * p.kept + 40 * Physics.metre * StepTime / yield.x);
            p.impulse *= start / p.impulse.x;
            p.kept = start;
            rows[k] = p;
            give(t, r.normal * p.impulse.x + t1 * p.impulse.y + t2 * p.impulse.z, armA, armB);
            continue;
        }
        float3 way = mb.moved + points.turned(mb.turned, armB) - armB - ma.moved - points.turned(ma.turned, armA) + armA;
        float apart = p.apart + dot(way, r.normal) + slop;
        bool relax = pass > PassMove;
        // What wasn't hit in the step isn't stopped by it: the next step sees how near it has come.
        if (relax && p.impulse.x <= 0) continue;
        if (!relax && p.impulse.x <= 0 && apart > 0 && dot(speedBetween(t, armA, armB), r.normal) * StepTime + apart >= 0) continue;
        float speed = dot(speedBetween(t, armA, armB), r.normal), wanted = 0, gives = 0;
        if (apart > 0) wanted = -apart / StepTime;
        else if (!relax) { wanted = min(-rate * apart, mostPush); gives = soft * yield.x; }
        if (relax && p.closing < -Physics.metre) wanted = max(wanted, -r.bounce * p.closing);
        float next = max(p.impulse.x - (speed - wanted + gives * p.impulse.x) / (yield.y + gives), 0);
        give(t, r.normal * (next - p.impulse.x), armA, armB);
        p.impulse.x = next;

        // Friction holds the points still across the normal, with up to its part of the pressing force.
        float3 slide = speedBetween(t, armA, armB);
        float2 held = p.impulse.yz - float2(dot(slide, t1) / yieldAlong(t, t1, armA, armB).y, dot(slide, t2) / yieldAlong(t, t2, armA, armB).y);
        float most = r.friction * next, size = length(held);
        if (size > most) held *= most / size;
        give(t, t1 * (held.x - p.impulse.y) + t2 * (held.y - p.impulse.z), armA, armB);
        p.impulse.yz = held;
        if (pass == PassLast) p.total += next;
        rows[k] = p;
    }
}

/// The impulse that solves k * x = v, for a symmetric k; zero where nothing gives way.
float3 solved(float3x3 k, float3 v)
{
    float3 x = cross(k[1], k[2]), y = cross(k[2], k[0]), z = cross(k[0], k[1]);
    float size = dot(k[0], x);
    if (abs(size) < 1e-30) return float3(0);
    return (x * v.x + y * v.y + z * v.z) / size;
}

float3x3 yieldOf(Give b, float3 arm)
{
    float w = b.weight;
    float3 x = float3(1, 0, 0), y = float3(0, 1, 0), z = float3(0, 0, 1);
    return float3x3(x * w + cross(eased(b, cross(arm, x)), arm), y * w + cross(eased(b, cross(arm, y)), arm), z * w + cross(eased(b, cross(arm, z)), arm));
}

float3x3 easeMatrix(Give b) { return float3x3(eased(b, float3(1, 0, 0)), eased(b, float3(0, 1, 0)), eased(b, float3(0, 0, 1))); }

void solveLink(LinkRow* l, Motion ma, Motion mb, uint pass, inout Two t)
{
    if (t.a.weight + t.b.weight == 0) return;
    if (pass == 0) {
        give(t, l->impulse, l->armA, l->armB);
        if (l->kind == JointKind.Weld) giveTwist(t, l->twist);
        return;
    }
    // A spring always gives; a stiff joint only while it pulls its ends back together.
    bool relax = pass > PassMove && l->kind != JointKind.Spring;
    float rate = relax ? 0 : l->rate, soft = relax ? 0 : l->soft;
    if (l->kind == JointKind.Weld) {
        float4 a = points.turnedBy(l->turnA, ma.turned), b = points.turnedBy(l->turnB, mb.turned);
        float4 off = points.turnedBy(float4(-a.xyz, a.w), b);
        float3 angle = 2 * off.xyz * (off.w < 0 ? -1 : 1);
        float3x3 ka = easeMatrix(t.a), kb = easeMatrix(t.b), k = ka + kb;
        float3 twist = -solved(ka * t.a.share + kb * t.b.share + k * soft, t.wb - t.wa + angle * rate + mul(k, l->twist) * soft);
        l->twist += twist;
        giveTwist(t, twist);
    }
    float3 gap = l->between + mb.moved + points.turned(mb.turned, l->armB) - ma.moved - points.turned(ma.turned, l->armA);
    float3 speed = speedBetween(t, l->armA, l->armB), push;
    if (l->kind == JointKind.Hinge || l->kind == JointKind.Weld) {
        float3x3 ka = yieldOf(t.a, l->armA), kb = yieldOf(t.b, l->armB), k = ka + kb;
        push = -solved(ka * t.a.share + kb * t.b.share + k * soft, speed + gap * rate + mul(k, l->impulse) * soft);
    }
    else {
        float size = length(gap);
        float3 n = size > 1e-6 ? gap / size : float3(0, 1, 0);
        float2 yield = yieldAlong(t, n, l->armA, l->armB);
        float held = dot(l->impulse, n);
        // The way it pulls turns with its ends: what it held goes along the new way.
        push = n * (held - (dot(speed, n) + (size - l->length) * rate + yield.x * soft * held) / (yield.y + yield.x * soft)) - l->impulse;
    }
    l->impulse += push;
    give(t, push, l->armA, l->armB);
    if (pass == PassLast) l->most = max(l->most, length(l->impulse) / StepTime);
}

/// One pass of a step over every body: what its contacts and joints ask of it, added up in the order of the others' keys.
void SolveBodies(in Rows rows, uint pass)
{
    if (rows.slot == 0) return;
    uint slot = pass & 1;
    BodyRow* b = bodies + rows.slot;
    Motion m = motions.slot(slot)[rows.slot];
    if (b->weight > 0 && b->awake != 0) {
        float3 push = float3(0), twist = float3(0);
        Motion was = m;
        Give own = giveOf(rows.slot);
        for (uint i = 0; i < rows.count; i++) {
            ContactRow r = contactRows.slot(Solver.step & 1)[rows.first + i];
            bool first = r.leads;
            Motion other = motions.slot(slot)[r.slot], ma = other, mb = was;
            if (first) { ma = was; mb = other; }
            Give theirs = giveOf(r.slot), a = theirs, b = own;
            if (first) { a = own; b = theirs; }
            Two t = twoOf(a, b, ma, mb);
            solveContact(r, ma, mb, pass, t);
            push += first ? -t.push : t.push;
            twist += first ? t.turnA : t.turnB;
        }
        for (uint l = b->firstLink; l != 0; l = links[l - 1].next) {
            uint slotA = links[l - 1].a, slotB = links[l - 1].b;
            Motion ma = motions.slot(slot)[slotA], mb = motions.slot(slot)[slotB];
            Two t = twoOf(giveOf(slotA), giveOf(slotB), ma, mb);
            solveLink(links + (l - 1), ma, mb, pass, t);
            bool first = links[l - 1].a == rows.slot;
            push += first ? -t.push : t.push;
            twist += first ? t.turnA : t.turnB;
        }
        m.velocity += push * b->weight;
        m.spin += eased(own, twist);
        if (pass == 0) { m.velocity = (m.velocity + b->pull) * b->slow; m.spin *= b->slow; }
        // No more than a radian a step: past that a turn can't be told from one the other way.
        float turning = length(m.spin) * StepTime;
        if (turning > 1) m.spin /= turning;
    }
    else if (b->weight > 0) { m.velocity = float3(0); m.spin = float3(0); }
    if (pass == PassMove) {
        m.moved += m.velocity * StepTime;
        float far = length(m.moved);
        if (far > b->most) m.moved *= b->most / far;
        if (any(m.spin != 0)) m.turned = normalize(m.turned + 0.5 * StepTime * points.turnedBy(m.turned, float4(m.spin, 0)));
    }
    motions.slot(slot ^ 1)[rows.slot] = m;
}

/// Puts bodies where the steps took them, and tells of the blows.
void MoveBodies(Entity e, ref touch.Position p, ref touch.Rotation q, ref Velocity v, ref Spin w, in Rows rows)
{
    if (rows.slot == 0) return;
    BodyRow* b = bodies + rows.slot;
    Motion m = motions.slot(0)[rows.slot];
    v.velocity = m.velocity;
    w.spin = m.spin;
    if (b->weight > 0 && b->awake == 0) return;
    p.position += m.moved;
    if (any(m.turned.xyz != 0)) q.rotation = normalize(points.turnedBy(q.rotation, m.turned));
    for (uint i = 0; i < rows.count; i++) {
        ContactRow r = contactRows.slot(Solver.step & 1)[rows.first + i];
        float impulse = 0, speed = 0;
        float3 at = float3(0);
        for (uint k = 0; k < r.count; k++) {
            PointRow row = pointRows.slot(Solver.step & 1)[r.first + k];
            impulse += row.total;
            speed = max(speed, -row.closing);
            at += row.arm * row.total;
        }
        if (impulse <= 0 || speed < Physics.metre) continue;
        bool first = r.leads;
        at = at / impulse + b->position - (first ? float3(0) : r.between);
        float3 normal = first ? r.normal : -r.normal;
        if (touch.asksAbout(e, r.met.other)) cmd.Emit(Hit(e, r.met.other, at, normal, impulse, speed));
        // What can't be pushed doesn't look at its own contacts.
        if (bodies[r.slot].weight == 0 && touch.asksAbout(r.met.other, e)) cmd.Emit(Hit(r.met.other, e, at, -normal, impulse, speed));
    }
}

/// Keeps what each joint held for the next frame, and takes off the ones that broke.
void FinishJoints(ref Joint j, Entity owner)
{
    // The owner's row, or the other's when the owner wasn't worked out.
    BodyRow* a = bodies + links[j.row].a;
    BodyRow* b = bodies + links[j.row].b;
    if ((a->weight == 0 || a->awake == 0) && (b->weight == 0 || b->awake == 0)) return;
    LinkRow* l = links + (a->weight > 0 && a->awake != 0 ? j.row : j.row + 1);
    j.impulse = l->impulse;
    j.twist = l->twist;
    j.force = l->most;
    if (j.breaks <= 0 || l->most <= j.breaks) return;
    cmd.Emit(JointBroke(owner, j.other, l->most));
    cmd.Remove(owner, Joint(j.other));
}

/// The impulse that pressed `self` and `other` together in the last step: how hard a touch is. Divided by a frame's time it
/// is a force.
public float impulseOf(Entity self, Entity other)
{
    Entity e = self, o = other;
    if (!has<Mass>(self)) { e = other; o = self; }
    if (!has<Rows>(e)) return 0;
    Rows rows = get<Rows>(e);
    if (rows.step != Solver.step) return 0;
    float impulse = 0;
    for (uint i = 0; i < rows.count; i++) {
        ContactRow r = contactRows.slot(Solver.step & 1)[rows.first + i];
        if (r.met.other != o) continue;
        for (uint k = 0; k < r.count; k++) impulse += pointRows.slot(Solver.step & 1)[r.first + k].total;
    }
    return impulse;
}
