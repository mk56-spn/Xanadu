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

[Pass(OneGroup, groups: 1)]
void jumpOne(uint t)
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

[Pass(256, over: N)]
void jumpStartMany(uint v) { startNode(v); }

[Pass(256, over: N)]
void jumpSettleMany(uint v) { settleNode(v); }

[Pass(256, over: N)]
void jumpReadMany(uint v) { readNode(v); }

[Pass(256, over: N)]
void jumpWriteMany(uint v) { writeNode(v); }

/// The nodes each way sized differently from levelsOne.
[Pass(256, over: N)]
void check(uint v)
{
    for (uint way = 1; way < 4; way++)
    {
        if (any(sizes[way * N + v] != sizes[v]))
            InterlockedAdd(results[way], 1);
    }
}

void graph()
{
    prep();
    levelsOne();
    keep(0);
    jumpOne();
    keep(1);
    clearAll();
    for (uint k = 0; k <= DEPTH; k++)
        levelMany(DEPTH - k);
    keep(2);
    clearAll();
    jumpStartMany();
    for (uint round = 0; round < FULL; round++)
    {
        jumpSettleMany();
        jumpReadMany();
        jumpWriteMany();
    }
    jumpSettleMany();
    keep(3);
    check();
}
