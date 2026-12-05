// BUILD, the jumping ways (build.slang): a node waiting on one child keeps its size as max(a, x + b) of that child's,
// per side, and composes it with that child's own when the child waits too. The rounds are the canvas fit's.
import xanadu;

/// The size of `v` from its one child left, from the rest's sums.
int4 waitingOn(uint v)
{
    uint bits = nodeBits[v];
    bool h = (bits & 2) != 0;
    int pad2 = int(2 * nodePadGap[v].x);
    uint2 fixed = nodeFixed[v];
    int2 along = (bits & (h ? 4u : 8u)) != 0 ? int2(0, pad2 + int(sum[v])) : int2(int(alongOf(fixed, h)), Never);
    int2 wide = (bits & (h ? 8u : 4u)) != 0 ? int2(pad2 + int(most[v]), pad2) : int2(int(acrossOf(fixed, h)), Never);
    return h ? int4(along, wide) : int4(wide, along);
}

uint2 apply(int4 f, uint2 x) { return uint2(max(f.x, int(x.x) + f.y), max(f.z, int(x.y) + f.w)); }

int4 compose(int4 outer, int4 inner)
{
    return int4(max(outer.x, inner.x + outer.y), max(inner.y + outer.y, Never),
                max(outer.z, inner.z + outer.w), max(inner.w + outer.w, Never));
}

/// After clearing: a child the parent must wait for counts itself in; one already known adds its size.
void startNode(uint v)
{
    uint p = nodeParent[v];
    if (p == NoNode || !fits(p))
        return;
    if (fits(v))
    {
        InterlockedAdd(waiting[p], 1);
        InterlockedXor(last[p], v);
    }
    else
        push(v, nodeFixed[v]);
}

/// Settles a node with every child known, or starts waiting on its one left. True while it isn't known.
bool settleNode(uint v)
{
    uint s = state[v];
    if ((s & Done) != 0)
        return false;
    uint w = waiting[v];
    if (w == 0)
    {
        size[v] = settle(v);
        state[v] = s | Done | Fresh;
        return false;
    }
    if (w == 1 && (s & HasFn) == 0)
    {
        fn[v] = waitingOn(v);
        on[v] = last[v];
        state[v] = s | HasFn;
    }
    return true;
}

void readNode(uint v)
{
    uint kind = 0;
    if ((state[v] & (Done | HasFn)) == HasFn)
    {
        uint u = on[v];
        uint us = state[u];
        if ((us & Done) != 0)
        {
            nextSize[v] = apply(fn[v], size[u]);
            kind = 1;
        }
        else if ((us & HasFn) != 0)
        {
            nextFn[v] = compose(fn[v], fn[u]);
            nextOn[v] = on[u];
            kind = 2;
        }
    }
    nextKind[v] = kind;
}

void writeNode(uint v)
{
    uint kind = nextKind[v];
    uint s = state[v];
    if (kind == 1)
    {
        size[v] = nextSize[v];
        s |= Done | Fresh;
    }
    else if (kind == 2)
    {
        fn[v] = nextFn[v];
        on[v] = nextOn[v];
    }
    if ((s & Fresh) == 0)
        return;
    state[v] = s & ~Fresh;
    uint p = nodeParent[v];
    if (p != NoNode && fits(p) && (state[p] & HasFn) == 0)
    {
        push(v, size[v]);
        InterlockedAdd(waiting[p], 0xFFFFFFFFu);
        InterlockedXor(last[p], v);
    }
}

groupshared uint gLeft;

void jumpOneRun(uint t)
{
    for (uint v = t; v < N; v += OneGroup)
        clearNode(v);
    if (t == 0)
        gLeft = 0;
    AllMemoryBarrierWithGroupSync();
    for (uint v = t; v < N; v += OneGroup)
        startNode(v);
    AllMemoryBarrierWithGroupSync();
    for (uint round = 0; round < 64; round++)
    {
        uint left = 0;
        for (uint v = t; v < N; v += OneGroup)
            left += settleNode(v) ? 1 : 0;
        if (left != 0)
            InterlockedAdd(gLeft, left);
        AllMemoryBarrierWithGroupSync();
        if (gLeft == 0)
            break;
        for (uint v = t; v < N; v += OneGroup)
            readNode(v);
        AllMemoryBarrierWithGroupSync();
        if (t == 0)
            gLeft = 0;
        for (uint v = t; v < N; v += OneGroup)
            writeNode(v);
        AllMemoryBarrierWithGroupSync();
    }
}

void jumpStartManyRun(uint v) { startNode(v); }

void jumpSettleManyRun(uint v) { settleNode(v); }

void jumpReadManyRun(uint v) { readNode(v); }

void jumpWriteManyRun(uint v) { writeNode(v); }

/// The nodes each way sized differently from levelsOne.
void checkRun(uint v)
{
    for (uint way = 1; way < 4; way++)
    {
        if (any(sizes[way * N + v] != sizes[v]))
            InterlockedAdd(results[way], 1);
    }
}

// The schedule: the ways in turn, each kept in its quarter of `sizes`, then checked against levelsOne.
system prep each i < 1 in groups of 1 writes byDepth, lastAt, levelStarts, nodeBits, nodeDepth, nodeFixed, nodeKids, nodePadGap, nodeParent, results
{
    prepRun(i);
}

system levelsOne after prep each t < OneGroup in groups of OneGroup reads byDepth, levelStarts, nodeBits, nodeFixed, nodeKids, nodePadGap, nodeParent writes last, most, on, size, state, sum, waiting
{
    levelsOneRun(t);
}

system keep0 after levelsOne each v < N in groups of 256 reads size writes sizes
{
    keepRun(v, 0);
}

system jumpOne after keep0 each t < OneGroup in groups of OneGroup reads nodeBits, nodeFixed, nodeKids, nodePadGap, nodeParent writes fn, last, most, nextFn, nextKind, nextOn, nextSize, on, size, state, sum, waiting
{
    jumpOneRun(t);
}

system keep1 after jumpOne each v < N in groups of 256 reads size writes sizes
{
    keepRun(v, 1);
}

system clearAll0 after keep1 each v < N in groups of 256 reads nodeBits, nodeFixed, nodeKids writes last, most, on, size, state, sum, waiting
{
    clearAllRun(v);
}

system levelMany after clearAll0 repeat k < DEPTH + 1 each i < MAXW in groups of 256 reads byDepth, levelStarts, nodeBits, nodeFixed, nodeKids, nodePadGap, nodeParent writes most, size, sum
{
    levelManyRun(i, DEPTH - k);
}

system keep2 after levelMany each v < N in groups of 256 reads size writes sizes
{
    keepRun(v, 2);
}

system clearAll1 after keep2 each v < N in groups of 256 reads nodeBits, nodeFixed, nodeKids writes last, most, on, size, state, sum, waiting
{
    clearAllRun(v);
}

system jumpStartMany after clearAll1 each v < N in groups of 256 reads nodeBits, nodeFixed, nodeKids, nodePadGap, nodeParent writes last, most, sum, waiting
{
    jumpStartManyRun(v);
}

system jumpSettleMany after jumpStartMany repeat round < FULL each v < N in groups of 256 reads last, most, nodeBits, nodeFixed, nodePadGap, sum, waiting writes fn, on, size, state
{
    jumpSettleManyRun(v);
}

system jumpReadMany after jumpSettleMany repeat round < FULL each v < N in groups of 256 reads fn, on, size, state writes nextFn, nextKind, nextOn, nextSize
{
    jumpReadManyRun(v);
}

system jumpWriteMany after jumpReadMany repeat round < FULL each v < N in groups of 256 reads nextFn, nextKind, nextOn, nextSize, nodeBits, nodeKids, nodePadGap, nodeParent writes fn, last, most, on, size, state, sum, waiting
{
    jumpWriteManyRun(v);
}

system jumpSettleLast after jumpWriteMany each v < N in groups of 256 reads last, most, nodeBits, nodeFixed, nodePadGap, sum, waiting writes fn, on, size, state
{
    jumpSettleManyRun(v);
}

system keep3 after jumpSettleLast each v < N in groups of 256 reads size writes sizes
{
    keepRun(v, 3);
}

system check after keep3 each v < N in groups of 256 reads sizes writes results
{
    checkRun(v);
}
