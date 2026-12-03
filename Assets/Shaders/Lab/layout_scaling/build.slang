// BUILD: does sizing a tree by jumping (tree contraction, as the canvas's fit.slang) scale past one workgroup, and past
// trees the size of a screen? A made-up tree (size.slang, from make_size.py: N nodes, no deeper than CAP) sized bottom up four ways:
//
//   levelsOne    one workgroup, deepest level first, a barrier a level: a thread a node adds itself into its parent.
//   jumpOne      one workgroup, jumping: three barriers a round, few rounds however deep.
//   levelMany    the whole GPU: a dispatch a level, over the widest level.
//   jump*Many    the whole GPU: three dispatches a round (settle, read, write), over every node.
//
// Everything is in memory, not groupshared (a big tree doesn't fit). `check` counts the nodes each way sized
// differently from levelsOne; the preview's bars are red for any.
import xanadu;

static const uint NoNode = 0xFFFFFFFF;
static const int Never = -(1 << 28);
static const uint Done = 1;
static const uint HasFn = 2;
static const uint Fresh = 4;
static const uint OneGroup = 1024;

[Size(N)] List<uint> nodeParent;
[Size(N)] List<uint> nodeBits;
[Size(N)] List<uint2> nodePadGap;
[Size(N)] List<uint2> nodeFixed;
[Size(N)] List<uint> nodeDepth;
[Size(N)] List<uint> nodeKids;
[Size(N)] List<uint> byDepth;          // the nodes, shallowest first
[Size(64)] List<uint> lastAt;
[Size(66)] List<uint> levelStarts;     // where each depth's nodes begin in byDepth, then the end
[Size(N)] List<uint2> size;
[Size(N)] List<uint> sum;
[Size(N)] List<uint> most;
[Size(N)] List<uint> waiting;
[Size(N)] List<uint> last;
[Size(N)] List<uint> state;
[Size(N)] List<uint> on;
[Size(N)] List<int4> fn;
[Size(N)] List<uint> nextOn;
[Size(N)] List<int4> nextFn;
[Size(N)] List<uint2> nextSize;
[Size(N)] List<uint> nextKind;        // 1 settled, 2 jumped
[Size(4 * N)] List<uint2> sizes;      // each way's, N apiece
[Size(8)] List<uint> results;         // [1..3] nodes sized differently from levelsOne

uint mix(uint x)
{
    x ^= x >> 16;
    x *= 0x7feb352du;
    x ^= x >> 15;
    x *= 0x846ca68bu;
    x ^= x >> 16;
    return x;
}

/// The tree, from one thread: a quarter of the nodes wrap the one before (a chain), the rest hang off the newest node
/// of a random depth. make_size.py makes the same tree to count its levels and rounds.
[Pass(1, groups: 1)]
void prep(uint i)
{
    uint deepest = 0;
    for (uint v = 0; v < N; v++)
    {
        uint h = mix((v * 0x9E3779B9u) ^ SEED);
        uint p = NoNode, d = 0;
        if (v > 0)
        {
            if ((h & 3) == 0 && nodeDepth[v - 1] < CAP)
                p = v - 1;
            else
                p = lastAt[(h >> 8) % (min(deepest, CAP - 1) + 1)];
            d = nodeDepth[p] + 1;
        }
        nodeParent[v] = p;
        nodeDepth[v] = d;
        lastAt[d] = v;
        deepest = max(deepest, d);
        uint h2 = mix(h ^ 0x5bd1e995u);
        uint r = (h2 >> 2) & 7;
        uint fits = r < 5 ? 12u : r == 5 ? 4u : r == 6 ? 8u : 0u;
        nodeBits[v] = 1 | (h2 & 2) | fits;
        nodeFixed[v] = uint2(16 + (h2 >> 5) % 200, 16 + (h2 >> 13) % 60);
        nodePadGap[v] = uint2((h2 >> 21) % 5, (h2 >> 25) % 7);
        nodeKids[v] = 0;
    }
    for (uint v = 1; v < N; v++)
        nodeKids[nodeParent[v]] += 1;
    for (uint d = 0; d < 66; d++)
        levelStarts[d] = 0;
    for (uint v = 0; v < N; v++)
        levelStarts[nodeDepth[v] + 1] += 1;
    for (uint d = 1; d < 66; d++)
        levelStarts[d] += levelStarts[d - 1];
    for (uint d = 0; d < 64; d++)
        lastAt[d] = levelStarts[d];
    for (uint v = 0; v < N; v++)
    {
        uint d = nodeDepth[v];
        byDepth[lastAt[d]] = v;
        lastAt[d] += 1;
    }
    for (uint k = 0; k < 8; k++)
        results[k] = 0;
}

// ---- The sizing rule every way shares.

bool horizontal(uint v) { return (nodeBits[v] & 2) != 0; }
bool fits(uint v) { return nodeKids[v] > 0 && (nodeBits[v] & 12) != 0; }
uint alongOf(uint2 s, bool h) { return h ? s.x : s.y; }
uint acrossOf(uint2 s, bool h) { return h ? s.y : s.x; }

uint2 settle(uint v)
{
    uint bits = nodeBits[v];
    bool h = (bits & 2) != 0;
    uint pad = nodePadGap[v].x, gap = nodePadGap[v].y;
    uint along = 2 * pad + sum[v] - gap;
    uint wide = 2 * pad + most[v];
    uint2 fixed = nodeFixed[v];
    along = (bits & (h ? 4u : 8u)) != 0 ? along : alongOf(fixed, h);
    wide = (bits & (h ? 8u : 4u)) != 0 ? wide : acrossOf(fixed, h);
    return h ? uint2(along, wide) : uint2(wide, along);
}

/// A known size into its parent's sums, if the parent fits.
void push(uint v, uint2 s)
{
    uint p = nodeParent[v];
    if (p == NoNode || !fits(p))
        return;
    bool h = horizontal(p);
    InterlockedAdd(sum[p], alongOf(s, h) + nodePadGap[p].y);
    InterlockedMax(most[p], acrossOf(s, h));
}

void clearNode(uint v)
{
    sum[v] = 0;
    most[v] = 0;
    waiting[v] = 0;
    last[v] = 0;
    on[v] = NoNode;
    state[v] = fits(v) ? 0 : Done;
    size[v] = nodeFixed[v];
}

[Pass(256, over: N)]
void clearAll(uint v) { clearNode(v); }

[Pass(256, over: N)]
void keep(uint v, uint way) { sizes[way * N + v] = size[v]; }

// ---- By levels.

void levelNode(uint v)
{
    uint2 s = fits(v) ? settle(v) : nodeFixed[v];
    size[v] = s;
    push(v, s);
}

[Pass(OneGroup, groups: 1)]
void levelsOne(uint t)
{
    for (uint v = t; v < N; v += OneGroup)
        clearNode(v);
    AllMemoryBarrierWithGroupSync();
    for (uint level = DEPTH + 1; level-- > 0;)
    {
        uint end = levelStarts[level + 1];
        for (uint at = levelStarts[level] + t; at < end; at += OneGroup)
            levelNode(byDepth[at]);
        AllMemoryBarrierWithGroupSync();
    }
}

[Pass(256, over: MAXW)]
void levelMany(uint i, uint level)
{
    uint at = levelStarts[level] + i;
    if (at < levelStarts[level + 1])
        levelNode(byDepth[at]);
}
