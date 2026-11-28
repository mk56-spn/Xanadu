// Sparks that pile up: a fountain falls onto the floor and every spark pushes off its
// neighbours, found by walking a BVH rebuilt round them every frame (xanadu.bvh). Crowded
// sparks glow hotter. It is small, but it walks into the three places a "one thing at a time"
// abstraction usually breaks:
//
// 1. Reading the others while writing yourself. move is an [Each]: it writes every spark while
//    every spark reads its neighbours. Read from the list, a neighbour may already have moved this
//    frame or not, or have just been born again at the emitter. So move reads neighbours only
//    from the tree, whose leaves are a snapshot taken before anything moved.
// 2. Every place, not every living one. The tree needs a leaf at every place, so code and leaves
//    are plain [Pass]es over all of them; an [Each] would skip the dead, and their old leaves
//    would stay in the tree for others to bump into. Dead and waiting sparks get an empty box,
//    which no walk enters.
// 3. Finding yourself. Your own leaf is in the tree; the leaf carries its place, so it is skipped.
import xanadu;

static const uint COUNT = 2048;
static const float RADIUS = 3;                  // pixels each spark keeps clear of the next
static const float2 WALL = float2(240, 125);    // pixels from the middle
static const float2 EMITTER = float2(0, -90);
static const float GRAVITY = 300;
static const float GIVE = 0.5;                  // share of an overlap a spark moves out of, a frame
static const float DRAG = 0.8;

struct Spark
{
    float2 position;    // pixels from the middle, y down
    float2 velocity;    // pixels a second
    float crowd;        // how hard its neighbours pushed it this frame

    static Spark born(inout Birth b)
    {
        Spark s;
        s.position = EMITTER;
        s.velocity = float2(b.random(1) * 160 - 80, -60 - 60 * b.random(2));
        s.crowd = 0;
        b.lasts = 10 + 4 * b.random(3);
        return s;
    }
};

[Size(COUNT)] Lives<Spark> sparks;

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

/// Every place gets a code, living or not.
[Pass(256, over: COUNT)]
void code(uint i)
{
    keys[i] = bvh.morton(float3(sparks[i].position, 0), room());
    ids[i] = i;
}

/// A leaf at every sorted spot: a living spark's box, or an empty one no walk enters.
[Pass(256, over: COUNT)]
void leaves(uint i)
{
    uint place = ids[i];
    float3 at = float3(sparks[place].position, 0);
    Bounds box = sparks.life(place).alive ? Bounds(at - RADIUS, at + RADIUS) : Bounds(float3(1e30), float3(-1e30));
    nodes[COUNT - 1 + i] = bvh.leaf(box, i, place);
}

/// A walk that adds up how far a spark overlaps each neighbour: the neighbour's place is the
/// middle of its leaf, last frame's, never the list being written.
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

[Each]
void move(inout Spark s, uint place)
{
    Pushes pushes;
    pushes.at = s.position;
    pushes.self = place;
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

[Draw(each: sparks, shade: look)]
ItemVertex speck(Spark s, Life life, ItemVertex v)
{
    float2 offset = (v.uv - 0.5) * 2 * RADIUS;
    v.position = v.rest.position + s.position + offset;
    v.local = offset;
    float fade = 1 - smoothstep(0.85, 1, life.lived);
    v.colour = lerp(colours.steelBlue, colours.gold, saturate(s.crowd / RADIUS)).withAlpha(fade);
    return v;
}

float4 look(ItemInput i) { return float4(i.colour.rgb, i.colour.a * Circle(RADIUS).filled(i.local, 1)); }

void graph()
{
    code();
    sort.radix(COUNT, keys, ids, keysB, idsB, counts);
    leaves();
    bvh.tree(COUNT, keys, nodes, parents, arrivals);
    move();
    speck(frame);
}
