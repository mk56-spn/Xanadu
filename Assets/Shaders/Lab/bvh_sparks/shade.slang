// Sparks that pile up: a fountain falls onto the floor and every spark pushes off its
// neighbours, found by walking a BVH rebuilt round them every frame (xanadu.bvh). Crowded
// sparks glow hotter. It is small, but it walks into the three places a "one thing at a time"
// abstraction usually breaks:
//
// 1. Reading the others while writing yourself. move is a system: it writes every spark while
//    every spark reads its neighbours. Read from the world, a neighbour may already have moved
//    this frame or not. So move reads neighbours only from the tree, whose leaves are a snapshot
//    taken before anything moved.
// 2. A fixed tree over a changing crowd. The tree has a leaf at each of COUNT spots, so code and
//    leaves are plain [Pass]es over all of them: a spot past the sparks listed this frame gets an
//    empty box, which no walk enters.
// 3. Finding yourself. Your own leaf is in the tree; the leaf carries your entity's place, so it
//    is skipped.
//
// A frame: Sim bears sparks at a steady rate, ages them, and its end lists the living (a query); then
// Collide, a group of this stack's own after Sim, builds the tree round that list and moves them through it.
import xanadu;

static const uint COUNT = 2048;
static const float RADIUS = 3;                  // pixels each spark keeps clear of the next
static const float2 WALL = float2(240, 125);    // pixels from the middle
static const float2 EMITTER = float2(0, -90);
static const float GRAVITY = 300;
static const float GIVE = 0.5;                  // share of an overlap a spark moves out of, a frame
static const float DRAG = 0.8;

[Component]
struct Spark
{
    float2 position;    // pixels from the middle, y down
    float2 velocity;    // pixels a second
    float crowd;        // how hard its neighbours pushed it this frame
    float age;          // seconds since its birth
    float life;         // seconds it lives

    /// 0 at birth, 1 at death.
    float lived() { return saturate(age / life); }
};

/// The moves through the tree, in a group of their own after Sim: the tree is built first thing in it.
[Group(after: Sim)] struct Collide {};

Stored<Births> births;
[Size(COUNT)] Query<Spark> sparks;              // the living, listed at Sim's end: the tree's leaves and the draw's copies

[Size(COUNT)] List<uint> keys;                  // Morton codes, sorted in place
[Size(COUNT)] List<uint> ids;                   // the place at each sorted spot
[Size(COUNT)] List<uint> keysB;                 // the sort's other half
[Size(COUNT)] List<uint> idsB;
[Size(COUNT)] List<uint> counts;                // the sort's histograms
[Size(2 * COUNT)] globallycoherent List<bvh.Node> nodes;   // inner 0..n-2, leaves n-1..2n-2
[Size(2 * COUNT)] List<uint> parents;
[Size(COUNT)] globallycoherent List<uint> arrivals;

/// Where the codes are measured inside: the walls, a little over.
Bounds room() { return Bounds(float3(-WALL - 8, -1), float3(WALL + 8, 1)); }

/// One thread, first: this frame's births (a spark lives 12 s on average, so COUNT stay alive).
[System(Sim, 1, over: 1)]
void plan(uint i) => births.step(COUNT / 12.0, COUNT);

/// Each birth a spark at the emitter; e.random(n) is new every life.
[System(Sim, over: COUNT)]
void bear(uint i)
{
    if (i >= births.due)
        return;
    Entity e = world.spawn();
    Spark s;
    s.position = EMITTER;
    s.velocity = float2(e.random(1) * 160 - 80, -60 - 60 * e.random(2));
    s.crowd = 0;
    s.age = 0;
    s.life = 10 + 4 * e.random(3);
    world.set(e, s);
}

/// Every spark a frame older: gone at the end of its life.
[System(Sim)]
void age(Entity e, inout Spark s)
{
    s.age += dt;
    if (s.age >= s.life)
        world.despawn(e);
}

/// The spot's spark, or nothing past the list.
bool sparkAt(uint spot, out Spark s)
{
    s = (Spark)0;
    if (spot >= sparks.count)
        return false;
    s = world.get<Spark>(sparks[spot]);
    return true;
}

/// Every spot gets a code, listed or not.
[Pass(256, over: COUNT)]
void code(uint i)
{
    Spark s;
    sparkAt(i, s);
    keys[i] = bvh.morton(float3(s.position, 0), room());
    ids[i] = i;
}

/// A leaf at every sorted spot: a listed spark's box, or an empty one no walk enters. It carries the spark's place.
[Pass(256, over: COUNT)]
void leaves(uint i)
{
    uint spot = ids[i];
    Spark s;
    bool listed = sparkAt(spot, s);
    float3 at = float3(s.position, 0);
    Bounds box = listed ? Bounds(at - RADIUS, at + RADIUS) : Bounds(float3(1e30), float3(-1e30));
    nodes[COUNT - 1 + i] = bvh.leaf(box, i, listed ? sparks[spot].index : 0xFFFFFFFFu);
}

/// A walk that adds up how far a spark overlaps each neighbour: the neighbour's place is the
/// middle of its leaf, from before anything moved, never the world being written.
struct Pushes : bvh.IVisit
{
    float2 at;
    uint self;
    float2 push;

    [mutating] float near(bvh.Node node)
    {
        float2 gap = max(max(node.low.xy - at, at - node.high.xy), 0);
        float far = length(gap);
        return far < RADIUS ? far : bvh.SKIP;
    }

    [mutating] bool reach(bvh.Node node)
    {
        if (node.right == self)
            return false;
        float2 apart = at - 0.5 * (node.low.xy + node.high.xy);
        float d = length(apart);
        if (d < 2 * RADIUS)
            push += (d > 1e-4 ? apart / d : float2(random(uint3(self, node.right, 7)) - 0.5, -1)) * (2 * RADIUS - d);
        return false;
    }
};

/// The tree round the sparks Sim's end listed, before anything moves through it.
[System(Collide)]
void grow()
{
    code();
    sort.radix(COUNT, keys, ids, keysB, idsB, counts);
    leaves();
    bvh.tree(COUNT, keys, nodes, parents, arrivals);
}

[System(Collide)]
void move(Entity e, inout Spark s)
{
    Pushes pushes;
    pushes.at = s.position;
    pushes.self = e.index;
    pushes.push = float2(0);
    bvh.walk(nodes, COUNT, 0, pushes);

    // Moved out of half its overlaps (the neighbour moves out of the other half), and the
    // move kept as speed, so piles settle instead of springing apart.
    s.crowd = length(pushes.push);
    float2 out = pushes.push * GIVE;
    s.velocity = particles.forced(s.velocity, float2(0, GRAVITY));
    s.velocity = particles.dragged(s.velocity, DRAG);
    s.position += s.velocity * dt + out;
    s.velocity += out / max(dt, 1e-3) * 0.5;
    particles.bounce(s.position, s.velocity, -WALL, WALL, bool4(true), 0.2, 0.3);
}

[Draw(shade: look, copies: sparks)]
ItemVertex speck(ItemVertex v)
{
    Spark s = world.get<Spark>(sparks[copy]);
    float2 offset = (v.uv - 0.5) * 2 * RADIUS;
    v.position = v.rest.position + s.position + offset;
    v.local = offset;
    float fade = 1 - smoothstep(0.85, 1, s.lived());
    v.colour = lerp(colours.steelBlue, colours.gold, saturate(s.crowd / RADIUS)).withAlpha(fade);
    return v;
}

float4 look(ItemInput i) { return float4(i.colour.rgb, i.colour.a * Circle(RADIUS).filled(i.local, 1)); }

void graph()
{
    speck(frame);
}
