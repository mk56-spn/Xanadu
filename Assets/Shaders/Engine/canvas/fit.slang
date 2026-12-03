// The fast path's fit (layout_fast.slang) by tree contraction: every row that fits its content sized in a few rounds,
// however deep the tree. Such a row is a node, worked by the thread that holds it as a child (a place in childOrder),
// its state under its levelParents entry. A child whose size is known adds its room into its parent's sums (fixed
// point, so they add up the same in any order) and counts itself off; a parent with none left settles. A parent with
// one child left keeps its size as a function of that child's, per side max(low, min(high, x + shift)); when that
// child waits on one of its own, the parent composes the two and waits on that one instead, so a chain of single
// waits halves each round where the levels took one each. Lab/layout_sizing measures it against the other ways.
//
// Nothing else uses sKept while the fit runs, so each entry's first two hold its sums and then its function.

static const float FitScale = 1024;
static const float Unbounded = 1e30;
/// sFitState: its children taking room whose size isn't known yet.
static const uint FitWaiting = 0x3FF;
/// sFitState: those children's entries + 1 summed (the one left, once one is); with FitHasFn, the entry it waits on.
static const uint FitOnShift = 10;
static const uint FitOnMask = 0x3FFFF;
static const uint FitHasFn = 1u << 28;
static const uint FitDone = 1u << 29;

groupshared uint sFitState[FastParents];     // 1,024
groupshared uint sFitLeft;                   //     4

void storeFitFn(uint e, float3 x, float3 y)
{
    sKept[e * 3] = asuint(float4(x, y.x));
    sKept[e * 3 + 1].xy = asuint(y.yz);
}

void loadFitFn(uint e, out float3 x, out float3 y)
{
    float4 a = asfloat(sKept[e * 3]);
    x = a.xyz;
    y = float3(a.w, asfloat(sKept[e * 3 + 1].xy));
}

float fitApply(float3 f, float v) { return max(f.x, min(f.y, v + f.z)); }

/// `outer` after `inner`: still max(low, min(high, x + shift)).
float3 fitCompose(float3 outer, float3 inner)
{
    return float3(max(outer.x, min(outer.y, inner.x + outer.z)), min(outer.y, inner.y + outer.z),
                  max(inner.z + outer.z, -Unbounded));
}

/// A known child's room into its parent's sums (along, widest across, how many), and off the parent's waiting count
/// by `waited` if the parent was waiting on it.
void fitPush(uint parent, float2 size, float2 list, uint waited)
{
    Container stack = unpackSContainer(sParentContainer[parent]);
    float2 room = roomFor(list, size, stack);
    InterlockedAdd(sKept[parent * 3].x, asuint(int(round(stack.along(room) * FitScale))));
    InterlockedMax(sKept[parent * 3].y, uint(round(max(stack.across(room), 0) * FitScale)));
    InterlockedAdd(sKept[parent * 3].z, 1);
    if (waited != 0)
        InterlockedAdd(sFitState[parent], 0u - waited);
}

/// `flex` is the row's own, read ahead (anything when it has none).
float2 heldByFlex(float2 size, uint rf, Flex flex)
{
    if ((rf & FlagFlexClamped) != 0)
        return flex.clamp(size);
    if ((rf & FlagHasFlex) != 0)
        return max(size, float2(0, 0));
    return size;
}

/// A fitting row's size once every child has added itself in.
float2 fitSettle(uint e, uint row, uint rf, Flex flex)
{
    Container c = unpackSContainer(sParentContainer[e]);
    uint4 sums = sKept[e * 3];
    float along = asint(sums.x) / FitScale + (sums.z > 1 ? c.spacing * (sums.z - 1) : 0);
    return heldByFlex(fitted(c, sAsked[row], c.size(along, sums.y / FitScale)), rf, flex);
}

/// A fitting row's size as a function of its one child left (row `kid`), from the rest's sums: (low, high, shift) a side.
void fitWaitOn(uint e, uint row, uint rf, Flex flex, uint kid, out float3 fx, out float3 fy)
{
    Container c = unpackSContainer(sParentContainer[e]);
    uint4 sums = sKept[e * 3];
    float pad2 = c.padding * 2;
    float others = asint(sums.x) / FitScale + c.spacing * sums.z;
    float most = sums.y / FitScale;

    // The child's room from its size (roomFor): max(low, x + shift) along and across.
    float roomLowAlong = -Unbounded, roomShiftAlong = 0;
    if ((sFlags[kid] & FlagHasDropdown) != 0)
    {
        float2 list = dropdownLists[kid];
        if (c.isHorizontal())
            roomLowAlong = list.x;
        else
            roomShiftAlong = list.y + 4;
    }
    float2 low = c.size(pad2 + others + roomLowAlong, pad2 + most);
    float2 shift = c.size(pad2 + others + roomShiftAlong, pad2);
    float2 given = sAsked[row];
    if (!c.fitsWidth())
    {
        low.x = given.x;
        shift.x = -Unbounded;
    }
    if (!c.fitsHeight())
    {
        low.y = given.y;
        shift.y = -Unbounded;
    }

    float2 high = float2(Unbounded, Unbounded);
    if ((rf & FlagFlexClamped) != 0)
    {
        high = select(flex.max > 0, flex.max, high);
        low = max(flex.min, min(high, low));
    }
    else if ((rf & FlagHasFlex) != 0)
    {
        low = max(low, float2(0, 0));
    }
    fx = float3(low.x, high.x, shift.x);
    fy = float3(low.y, high.y, shift.y);
}
