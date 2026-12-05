// BUILD: four ways to size the shader IDE's tree (tree.xs) bottom up, each one workgroup in groupshared memory, each
// its own pass so the GPU times show what each costs. Every container that fits a side takes the sum of its children
// along its stack (plus gaps) and the widest across, plus its padding; whole pixels, so every way gets the same answer.
//
//   sizeLevels    as the canvas does now: the host's parents by level, deepest first, a warp a parent (wave sums).
//   sizeByDepth   radix: the GPU sorts the nodes by depth itself (one digit, a counting sort), then each level's nodes
//                 settle and add themselves into their parent with atomics: a thread a node, no warp a parent.
//   sizeJumping   tree contraction: a node waiting on one child keeps its size as max(a, x + b) of that child's, and
//                 jumps to its child's child by composing them, so a chain resolves in log rounds, not one a level.
//   sizeByKids    radix on (depth, child count): each level's small parents (up to SmallKids children) a thread each,
//                 the big ones a warp each.
//
// Each pass sizes the tree Reps times over, so its own cost stands above the dispatch's. `check` counts the nodes each
// way sized differently from sizeLevels; the bars in the preview are red for any.
import xanadu;

const uint MostNodes = 256;
const uint Reps = 32;
const uint SmallKids = 8;
const int Never = -(1 << 28);

list uint nodeBits[MostNodes];
list uint2 nodePadGap[MostNodes];
list uint2 nodeFixed[MostNodes];
list uint nodeParent[MostNodes];
list uint nodeDepth[MostNodes];
list uint2 nodeKids[MostNodes];       // where its children start in kidOrder, how many
list uint kidOrder[MostNodes];
list uint levelParents[MostNodes];    // the nodes with children, by depth
list uint levelStarts[32];            // where each depth's begin in levelParents; [31] the deepest depth
list uint2 sizes[4 * MostNodes];      // each way's sizes, a block of MostNodes each
list uint results[8];                 // [1..3] nodes sized differently from sizeLevels; [4] rounds sizeJumping took

/// From one thread: the tree as the host would send it (parents first, so a node's depth follows its parent's).
system prep each i < 1 in groups of 1 writes kidOrder, levelParents, levelStarts, nodeBits, nodeDepth, nodeFixed, nodeKids, nodePadGap, nodeParent, results
{
    uint deepest = 0;
    for (uint v = 0; v < NODES; v++)
    {
        nodeBits[v] = treeBits[v];
        nodePadGap[v] = treePadGap[v];
        nodeFixed[v] = treeFixed[v];
        nodeParent[v] = treeParent[v];
        uint d = treeParent[v] == NoNode ? 0 : nodeDepth[treeParent[v]] + 1;
        nodeDepth[v] = d;
        deepest = max(deepest, d);
        nodeKids[v] = uint2(0, 0);
    }
    for (uint v = 0; v < NODES; v++)
    {
        if (treeParent[v] != NoNode)
            nodeKids[treeParent[v]].y += 1;
    }
    uint run = 0;
    for (uint v = 0; v < NODES; v++)
    {
        nodeKids[v].x = run;
        run += nodeKids[v].y;
        nodeKids[v].y = 0;
    }
    for (uint v = 0; v < NODES; v++)
    {
        uint p = treeParent[v];
        if (p != NoNode)
        {
            kidOrder[nodeKids[p].x + nodeKids[p].y] = v;
            nodeKids[p].y += 1;
        }
    }
    uint at = 0;
    for (uint d = 0; d <= deepest; d++)
    {
        levelStarts[d] = at;
        for (uint v = 0; v < NODES; v++)
        {
            if (nodeDepth[v] == d && nodeKids[v].y > 0)
                levelParents[at++] = v;
        }
    }
    levelStarts[deepest + 1] = at;
    levelStarts[31] = deepest;
    for (uint k = 0; k < 8; k++)
        results[k] = 0;
}

// ---- What every way shares: the tree in groupshared memory, and the sizing rule.

groupshared uint gBits[MostNodes];
groupshared uint2 gPadGap[MostNodes];
groupshared uint2 gFixed[MostNodes];
groupshared uint gParent[MostNodes];
groupshared uint gDepth[MostNodes];
groupshared uint2 gKids[MostNodes];
groupshared uint gOrder[MostNodes];
groupshared uint gLevelParents[MostNodes];
groupshared uint gLevelStarts[32];
groupshared uint2 gSize[MostNodes];

void loadTree(uint t)
{
    if (t < NODES)
    {
        gBits[t] = nodeBits[t];
        gPadGap[t] = nodePadGap[t];
        gFixed[t] = nodeFixed[t];
        gParent[t] = nodeParent[t];
        gDepth[t] = nodeDepth[t];
        gKids[t] = nodeKids[t];
        gOrder[t] = kidOrder[t];
        gLevelParents[t] = levelParents[t];
    }
    if (t < 32)
        gLevelStarts[t] = levelStarts[t];
    GroupMemoryBarrierWithGroupSync();
}

bool across(uint v) { return (gBits[v] & 2) != 0; }
uint alongOf(uint2 s, bool h) { return h ? s.x : s.y; }
uint acrossOf(uint2 s, bool h) { return h ? s.y : s.x; }

/// A container's size from its children: `sum` their room along its stack, each with a gap after it; `most` the widest
/// across; `count` how many. Sides it doesn't fit keep their fixed size.
uint2 settle(uint v, uint sum, uint most, uint count)
{
    uint bits = gBits[v];
    bool h = (bits & 2) != 0;
    uint pad = gPadGap[v].x, gap = gPadGap[v].y;
    uint along = 2 * pad + (count > 0 ? sum - gap : 0);
    uint wide = 2 * pad + most;
    bool fitAlong = (bits & (h ? 4u : 8u)) != 0;
    bool fitAcross = (bits & (h ? 8u : 4u)) != 0;
    uint2 fixed = gFixed[v];
    along = fitAlong ? along : alongOf(fixed, h);
    wide = fitAcross ? wide : acrossOf(fixed, h);
    return h ? uint2(along, wide) : uint2(wide, along);
}

/// A child's room in its parent's stack, and its width across it.
uint roomIn(uint p, uint2 s) { return alongOf(s, across(p)) + gPadGap[p].y; }

void keep(uint t, uint way)
{
    if (t < NODES)
        sizes[way * MostNodes + t] = gSize[t];
}

// ---- 0: by the host's levels, a warp a parent.

system sizeLevels after prep each t < 512 in groups of 512 reads kidOrder, levelParents, levelStarts, nodeBits, nodeDepth, nodeFixed, nodeKids, nodePadGap, nodeParent writes sizes
{
    loadTree(t);
    uint lane = WaveGetLaneIndex(), waveSize = WaveGetLaneCount();
    uint warp = t / waveSize, warps = 512 / waveSize;
    uint deepest = gLevelStarts[31];
    for (uint rep = 0; rep < Reps; rep++)
    {
        if (t < NODES)
            gSize[t] = gFixed[t];
        GroupMemoryBarrierWithGroupSync();
        for (uint level = deepest + 1; level-- > 0;)
        {
            uint end = gLevelStarts[level + 1];
            for (uint at = gLevelStarts[level] + warp; at < end; at += warps)
            {
                uint v = gLevelParents[at];
                uint2 kids = gKids[v];
                uint sum = 0, most = 0;
                for (uint base = 0; base < kids.y; base += waveSize)
                {
                    uint k = base + lane;
                    bool on = k < kids.y;
                    uint2 s = on ? gSize[gOrder[kids.x + k]] : uint2(0, 0);
                    sum += WaveActiveSum(on ? roomIn(v, s) : 0);
                    most = max(most, WaveActiveMax(on ? acrossOf(s, across(v)) : 0));
                }
                if (lane == 0)
                    gSize[v] = settle(v, sum, most, kids.y);
            }
            GroupMemoryBarrierWithGroupSync();
        }
    }
    keep(t, 0);
}

// ---- 1: radix by depth, a thread a node, children adding into their parent.

groupshared uint gCount[64];
groupshared uint gStart[65];
groupshared uint gScan[64];
groupshared uint gWaveTotal[2];
groupshared uint gSorted[MostNodes];
groupshared uint gSum[MostNodes];
groupshared uint gMost[MostNodes];

/// The starts of 64 buckets from their counts, in two waves' prefix sums (any wave of 32 or 64).
void startsFromCounts(uint t)
{
    uint waveSize = WaveGetLaneCount();
    if (t < 64)
    {
        uint count = gCount[t];
        uint before = WavePrefixSum(count);
        gScan[t] = before;
        if (WaveGetLaneIndex() == waveSize - 1 || t == 63)
            gWaveTotal[t / waveSize] = before + count;
    }
    GroupMemoryBarrierWithGroupSync();
    if (t < 64)
    {
        uint start = gScan[t] + (t >= waveSize ? gWaveTotal[0] : 0);
        gStart[t] = start;
        if (t == 63)
            gStart[64] = start + gCount[63];
    }
    GroupMemoryBarrierWithGroupSync();
}

system sizeByDepth after sizeLevels each t < 512 in groups of 512 reads kidOrder, levelParents, levelStarts, nodeBits, nodeDepth, nodeFixed, nodeKids, nodePadGap, nodeParent writes sizes
{
    loadTree(t);
    uint deepest = gLevelStarts[31];
    for (uint rep = 0; rep < Reps; rep++)
    {
        if (t < 64)
            gCount[t] = 0;
        if (t < NODES)
        {
            gSize[t] = gFixed[t];
            gSum[t] = 0;
            gMost[t] = 0;
        }
        GroupMemoryBarrierWithGroupSync();
        uint slot = 0;
        if (t < NODES)
            InterlockedAdd(gCount[gDepth[t]], 1, slot);
        GroupMemoryBarrierWithGroupSync();
        startsFromCounts(t);
        if (t < NODES)
            gSorted[gStart[gDepth[t]] + slot] = t;
        GroupMemoryBarrierWithGroupSync();

        for (uint level = deepest + 1; level-- > 0;)
        {
            uint at = gStart[level] + t;
            if (at < gStart[level + 1])
            {
                uint v = gSorted[at];
                uint2 kids = gKids[v];
                uint2 s = kids.y > 0 ? settle(v, gSum[v], gMost[v], kids.y) : gFixed[v];
                gSize[v] = s;
                uint p = gParent[v];
                if (p != NoNode)
                {
                    InterlockedAdd(gSum[p], roomIn(p, s));
                    InterlockedMax(gMost[p], acrossOf(s, across(p)));
                }
            }
            GroupMemoryBarrierWithGroupSync();
        }
    }
    keep(t, 1);
}

// ---- 2: tree contraction. A node waiting on one child holds its size as max(a, x + b) of that child's, per side;
// waiting on a node that itself waits on one, it composes the two and waits on that one's instead.

groupshared uint gDone[MostNodes];      // its size is known
groupshared uint gFresh[MostNodes];     // known this round, not yet added into its parent
groupshared uint gWaiting[MostNodes];   // children not known yet
groupshared uint gLast[MostNodes];      // those children's ids xor'd: the one left, once one is
groupshared int4 gFn[MostNodes];        // width = max(x, x' + y), height = max(z, h' + w), of gOn's size
groupshared uint gOn[MostNodes];        // the node gFn waits on, or NoNode
groupshared uint gLeft;

/// The size of `v` as a function of its one child not known yet, from the rest.
int4 waitingOn(uint v)
{
    uint bits = gBits[v];
    bool h = (bits & 2) != 0;
    int pad2 = int(2 * gPadGap[v].x);
    bool fitAlong = (bits & (h ? 4u : 8u)) != 0;
    bool fitAcross = (bits & (h ? 8u : 4u)) != 0;
    uint2 fixed = gFixed[v];
    int2 along = fitAlong ? int2(0, pad2 + int(gSum[v])) : int2(int(alongOf(fixed, h)), Never);
    int2 wide = fitAcross ? int2(pad2 + int(gMost[v]), pad2) : int2(int(acrossOf(fixed, h)), Never);
    return h ? int4(along, wide) : int4(wide, along);
}

uint2 apply(int4 f, uint2 x) { return uint2(max(f.x, int(x.x) + f.y), max(f.z, int(x.y) + f.w)); }

/// `outer` after `inner`: still of the form max(a, x + b).
int4 compose(int4 outer, int4 inner)
{
    return int4(max(outer.x, inner.x + outer.y), max(inner.y + outer.y, Never),
                max(outer.z, inner.z + outer.w), max(inner.w + outer.w, Never));
}

system sizeJumping after sizeByDepth each t < 512 in groups of 512 reads kidOrder, levelParents, levelStarts, nodeBits, nodeDepth, nodeFixed, nodeKids, nodePadGap, nodeParent writes results, sizes
{
    loadTree(t);
    uint rounds = 0;
    for (uint rep = 0; rep < Reps; rep++)
    {
        bool node = t < NODES;
        if (node)
        {
            uint bits = gBits[t];
            bool known = gKids[t].y == 0 || (bits & 12) == 0;
            gSize[t] = gFixed[t];
            gDone[t] = known ? 1 : 0;
            gFresh[t] = known ? 1 : 0;
            gWaiting[t] = gKids[t].y;
            gLast[t] = 0;
            gSum[t] = 0;
            gMost[t] = 0;
            gOn[t] = NoNode;
        }
        GroupMemoryBarrierWithGroupSync();
        if (node && gParent[t] != NoNode)
            InterlockedXor(gLast[gParent[t]], t);
        GroupMemoryBarrierWithGroupSync();

        rounds = 0;
        for (uint round = 0; round < 64; round++)
        {
            // What became known goes into its parent.
            if (node && gFresh[t] != 0)
            {
                gFresh[t] = 0;
                uint p = gParent[t];
                if (p != NoNode)
                {
                    uint2 s = gSize[t];
                    InterlockedAdd(gSum[p], roomIn(p, s));
                    InterlockedMax(gMost[p], acrossOf(s, across(p)));
                    InterlockedAdd(gWaiting[p], 0xFFFFFFFFu);
                    InterlockedXor(gLast[p], t);
                }
            }
            if (t == 0)
                gLeft = 0;
            GroupMemoryBarrierWithGroupSync();

            // All children known: settle. One left: wait on it.
            if (node && gDone[t] == 0)
            {
                if (gWaiting[t] == 0)
                {
                    gSize[t] = settle(t, gSum[t], gMost[t], gKids[t].y);
                    gDone[t] = 1;
                    gFresh[t] = 1;
                }
                else
                {
                    if (gWaiting[t] == 1 && gOn[t] == NoNode)
                    {
                        gFn[t] = waitingOn(t);
                        gOn[t] = gLast[t];
                    }
                    InterlockedAdd(gLeft, 1);
                }
            }
            GroupMemoryBarrierWithGroupSync();
            rounds = round + 1;
            if (gLeft == 0)
                break;

            // Jump: the node waited on is known (apply), or waits on one itself (compose).
            bool settled = false, jumped = false;
            uint2 size = uint2(0, 0);
            int4 fn = int4(0, 0, 0, 0);
            uint on = NoNode;
            if (node && gDone[t] == 0 && gOn[t] != NoNode)
            {
                uint u = gOn[t];
                if (gDone[u] != 0)
                {
                    size = apply(gFn[t], gSize[u]);
                    settled = true;
                }
                else if (gOn[u] != NoNode)
                {
                    fn = compose(gFn[t], gFn[u]);
                    on = gOn[u];
                    jumped = true;
                }
            }
            GroupMemoryBarrierWithGroupSync();
            if (settled)
            {
                gSize[t] = size;
                gDone[t] = 1;
                gFresh[t] = 1;
            }
            if (jumped)
            {
                gFn[t] = fn;
                gOn[t] = on;
            }
            GroupMemoryBarrierWithGroupSync();
        }
    }
    keep(t, 2);
    if (t == 0)
        results[4] = rounds;
}

// ---- 3: radix by (depth, small or big parent): small parents a thread each, big ones a warp each.

system sizeByKids after sizeJumping each t < 512 in groups of 512 reads kidOrder, levelParents, levelStarts, nodeBits, nodeDepth, nodeFixed, nodeKids, nodePadGap, nodeParent writes sizes
{
    loadTree(t);
    uint lane = WaveGetLaneIndex(), waveSize = WaveGetLaneCount();
    uint warp = t / waveSize, warps = 512 / waveSize;
    uint deepest = gLevelStarts[31];
    for (uint rep = 0; rep < Reps; rep++)
    {
        if (t < 64)
            gCount[t] = 0;
        if (t < NODES)
            gSize[t] = gFixed[t];
        GroupMemoryBarrierWithGroupSync();
        bool parent = t < NODES && gKids[t].y > 0;
        uint key = parent ? gDepth[t] * 2 + (gKids[t].y > SmallKids ? 1 : 0) : 0;
        uint slot = 0;
        if (parent)
            InterlockedAdd(gCount[key], 1, slot);
        GroupMemoryBarrierWithGroupSync();
        startsFromCounts(t);
        if (parent)
            gSorted[gStart[key] + slot] = t;
        GroupMemoryBarrierWithGroupSync();

        for (uint level = deepest + 1; level-- > 0;)
        {
            uint small = gStart[level * 2] + t;
            if (small < gStart[level * 2 + 1])
            {
                uint v = gSorted[small];
                uint2 kids = gKids[v];
                bool h = across(v);
                uint gap = gPadGap[v].y;
                uint sum = 0, most = 0;
                for (uint k = 0; k < kids.y; k++)
                {
                    uint2 s = gSize[gOrder[kids.x + k]];
                    sum += alongOf(s, h) + gap;
                    most = max(most, acrossOf(s, h));
                }
                gSize[v] = settle(v, sum, most, kids.y);
            }
            uint end = gStart[level * 2 + 2];
            for (uint at = gStart[level * 2 + 1] + warp; at < end; at += warps)
            {
                uint v = gSorted[at];
                uint2 kids = gKids[v];
                uint sum = 0, most = 0;
                for (uint base = 0; base < kids.y; base += waveSize)
                {
                    uint k = base + lane;
                    bool on = k < kids.y;
                    uint2 s = on ? gSize[gOrder[kids.x + k]] : uint2(0, 0);
                    sum += WaveActiveSum(on ? roomIn(v, s) : 0);
                    most = max(most, WaveActiveMax(on ? acrossOf(s, across(v)) : 0));
                }
                if (lane == 0)
                    gSize[v] = settle(v, sum, most, kids.y);
            }
            GroupMemoryBarrierWithGroupSync();
        }
    }
    keep(t, 3);
}

/// The nodes each way sized differently from sizeLevels.
system check after sizeByKids each v < NODES reads sizes writes results
{
    for (uint way = 1; way < 4; way++)
    {
        if (any(sizes[way * MostNodes + v] != sizes[v]))
            InterlockedAdd(results[way], 1);
    }
}
