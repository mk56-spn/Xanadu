// A row's children worked through together (Docs/shaders.md §21 "Systems"): a [System(…, together)] runs a workgroup
// a row with children (256 lanes), and these share the children out among its lanes, so a list of thousands
// takes as long as one of a few dozen. Each takes what to do per child as a small struct, the way a comparer is passed
// in C#: `sumOverChildren(parent, RoomAlong(stack))`.

/// Which of its row's lanes this thread is; set by a together system's pass.
static uint lane;

static const uint Lanes = 256;
groupshared float laneValues[Lanes];

/// A number per child, for sums and maxima.
interface IPerChild
{
    float value(Row child);
}

/// Something done to each child, in no order.
interface IEachChild
{
    void visit(Row child);
}

/// Something done to each child in order, told how much the children before it took.
interface IInOrder
{
    /// How much this child takes, for the ones after it.
    float length(Row child);

    void visit(Row child, float before);
}

/// `per`'s value summed over the parent's children.
float sumOverChildren<P : IPerChild>(Row parent, P per)
{
    float own = 0;
    for (uint k = lane; k < childCount(parent); k += Lanes)
        own += per.value(childAt(parent, k));
    return laneSum(own);
}

/// The most of `per`'s value over the parent's children; 0 for none.
float mostOverChildren<P : IPerChild>(Row parent, P per)
{
    float own = 0;
    for (uint k = lane; k < childCount(parent); k += Lanes)
        own = max(own, per.value(childAt(parent, k)));
    return laneMost(own);
}

/// `per` done to every child; what it wrote is seen by every lane after.
void eachChild<P : IEachChild>(Row parent, P per)
{
    for (uint k = lane; k < childCount(parent); k += Lanes)
        per.visit(childAt(parent, k));
    AllMemoryBarrierWithGroupSync();
}

/// `per` done to every child in order, each told the lengths of the ones before it added up; seen by every lane after.
/// Each lane takes a run of neighbours: it adds up its run, the lanes' totals are run through once, then each lane
/// walks its run again from where the lanes before it left off.
void inOrder<P : IInOrder>(Row parent, P per)
{
    uint count = childCount(parent), run = (count + Lanes - 1) / Lanes;
    uint from = min(lane * run, count), to = min(from + run, count);

    float mine = 0;
    Row child = childAt(parent, from);
    for (uint k = from; k < to; k++, child = nextSibling(child))
        mine += per.length(child);

    float before = laneRunningTotal(mine) - mine;
    GroupMemoryBarrierWithGroupSync();
    child = childAt(parent, from);
    for (uint k = from; k < to; k++, child = nextSibling(child))
    {
        per.visit(child, before);
        before += per.length(child);
    }

    AllMemoryBarrierWithGroupSync();
}

// ---- Across the lanes ------------------------------------------------------------------------------------------------

/// Every lane's value added up, handed back to every lane.
float laneSum(float value)
{
    laneValues[lane] = value;
    GroupMemoryBarrierWithGroupSync();
    for (uint half = Lanes / 2; half > 0; half /= 2)
    {
        if (lane < half)
            laneValues[lane] += laneValues[lane + half];
        GroupMemoryBarrierWithGroupSync();
    }

    float sum = laneValues[0];
    GroupMemoryBarrierWithGroupSync();
    return sum;
}

/// The most of every lane's value, handed back to every lane.
float laneMost(float value)
{
    laneValues[lane] = value;
    GroupMemoryBarrierWithGroupSync();
    for (uint half = Lanes / 2; half > 0; half /= 2)
    {
        if (lane < half)
            laneValues[lane] = max(laneValues[lane], laneValues[lane + half]);
        GroupMemoryBarrierWithGroupSync();
    }

    float most = laneValues[0];
    GroupMemoryBarrierWithGroupSync();
    return most;
}

/// This lane's value plus every lower lane's; the whole sum is left in the last lane's slot until the next barrier.
float laneRunningTotal(float value)
{
    laneValues[lane] = value;
    GroupMemoryBarrierWithGroupSync();
    for (uint step = 1; step < Lanes; step *= 2)
    {
        float lower = lane >= step ? laneValues[lane - step] : 0;
        GroupMemoryBarrierWithGroupSync();
        laneValues[lane] += lower;
        GroupMemoryBarrierWithGroupSync();
    }

    return laneValues[lane];
}
