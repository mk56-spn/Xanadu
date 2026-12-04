// ui.placing: placing a laid-out tree by pointer jumping, instead of a level at a time (ui.layout's arrangeLevel).
// Once the fit has sized every container from its children (fitLevel, deepest first), what is left is three chains
// that each run from a row up to its top row, and each step of each chain composes with the next:
//
//   sizes   a row's size from its parent's, a side each: max(low, min(high, a * x + b)). Stretched across: the
//           parent's inside; a stack's grower: its share of the spare room; anything else: its own size.
//   worlds  a row's place and fade, after its parent's (Affine.then, a product).
//   cuts    the clip its ancestors leave it: its own box, if it clips, met with theirs.
//
// So each row composes its step with the step of the row it points at and then points twice as far up: JumpRounds
// rounds whatever the depth. Between sizes and worlds, every parent arranges its children once, all parents at once
// (ui.layout's arrangeWith, from the parent's final size and in its own space).
//
// A frame: linkKids (and clipsUnknown), sizeStart, sizeJump × JumpRounds, arrangeAll, worldJump × JumpRounds, then
// only if anyClips: cutJump × JumpRounds, placeEnd. Exact for stacks (stretch, grow without caps), grids, anchors and own places; a grower that hits its cap
// does not hand its share on to the others, as arrangeWith does.
module placing;
import xanadu.store;
import ui.layout;

public static const uint NoParent = 0xFFFFFFFF;
/// Rounds of jumping: enough for chains of 2^5 = 32 rows (ui.layout's 31 parent levels).
public static const uint JumpRounds = 5;

static const float Unbounded = 1e30;
static const float4 Everywhere = float4(-1e30, -1e30, 1e30, 1e30);

/// What placing keeps beside a LayoutRows: each list `stride` rows long a layer.
public struct JumpRows
{
    public List<uint> parentOf;        // stride: the row a row hangs under, NoParent for top rows
    public List<float2> spareOf;       // stride: a stack's children's room along plus gaps, and their grow summed
    public List<float4> steps;         // 4 * stride: two layers of a float4 pair a row (sizes: x then y; places)
    public List<uint> ups;             // 2 * stride: two layers of the row each row's step reaches
    public List<float4> cuts;          // 2 * stride: two layers of the cut a row leaves its children
    public List<uint> clipping;        // one: how many rows clip this frame (the cut rounds idle at 0)
    public uint stride;
};

// ---- Linking ---------------------------------------------------------------------------------------------------------

/// Every warp of SpreadThreads a parent (all levels at once): its children point at it, and a stack sums its children's
/// room along and grow. A top row points at nothing.
public void linkKids(LayoutRows rows, JumpRows jump, uint thread, uint rowLevels)
{
    uint lane = WaveGetLaneIndex(), waveSize = WaveGetLaneCount(), warps = SpreadThreads / waveSize;
    uint tops = rows.levelStarts[rowLevels], end = rows.levelStarts[rowLevels + 1];
    for (uint at = thread / waveSize; at < end; at += warps)
    {
        uint4 e = rows.levelParents[at].range;
        uint row = e.x, first = e.y, orderStart = e.z, count = e.w & 0xFFFFFu;
        if (at >= tops)
        {
            if (lane == 0)
                jump.parentOf[row] = NoParent;
            continue;
        }
        bool stack = (rows.rowFlags[row] & FlagIsContainer) != 0;
        Container c = stack ? rows.containers[row] : (Container)0;
        stack = stack && !c.isGrid();
        float used = 0, weights = 0;
        uint takes = 0;
        for (uint base = 0; base < count; base += waveSize)
        {
            uint k = base + lane;
            bool active = k < count;
            uint child = active ? first + rows.childOrder[orderStart + k] : 0;
            if (active)
                jump.parentOf[child] = row;
            Kid kid = active && stack ? readKidLarge(rows, c, float2(0, 0), child) : emptyKid();
            bool counts = kid.takes != 0;
            used += WaveActiveSum(counts ? kid.room(c, c.along(kid.size)) : 0.0);
            weights += WaveActiveSum(counts ? kid.grow : 0.0);
            takes += WaveActiveCountBits(counts);
        }
        if (lane == 0)
            jump.spareOf[row] = float2(used + (takes > 1 ? c.spacing * (takes - 1) : 0), weights);
    }
}

// ---- Sizes -----------------------------------------------------------------------------------------------------------

float4 still(float size) => float4(size, size, 0, 0);

float sized(float4 f, float x) => max(f.x, min(f.y, f.z * x + f.w));

/// `outer` after `inner`, both max(low, min(high, a * x + b)) with a >= 0.
float4 sizeThen(float4 outer, float4 inner)
{
    return float4(max(outer.x, min(outer.y, outer.z * inner.x + outer.w)), min(outer.y, outer.z * inner.y + outer.w),
                  outer.z * inner.z, outer.z * inner.w + outer.w);
}

/// The stack row `r` is placed in by, if any: its parent, when that is a container that stacks and `r` takes room.
bool stackedIn(LayoutRows rows, JumpRows jump, uint r, out uint parent, out Container c)
{
    parent = jump.parentOf[r];
    c = (Container)0;
    if (parent == NoParent || (rows.rowFlags[parent] & FlagIsContainer) == 0 || (rows.rowFlags[r] & FlagIgnores) != 0)
        return false;
    c = rows.containers[parent];
    return !c.isGrid();
}

/// A row's own box: what it is when nothing above sizes it.
Rectangle ownBox(LayoutRows rows, uint r) => (rows.rowFlags[r] & FlagFits) != 0 ? centred(rows.asked[r]) : rows.boxes[r];

/// A thread a row: its size as a step from its parent's, pointing at the parent when it depends on it.
public void sizeStart(LayoutRows rows, JumpRows jump, uint r)
{
    uint parent;
    Container c;
    float2 own = ownBox(rows, r).size();
    float4 fx = still(own.x), fy = still(own.y);
    uint up = NoParent;
    if (stackedIn(rows, jump, r, parent, c))
    {
        uint cf = rows.rowFlags[r];
        Kid kid = readKidLarge(rows, c, float2(0, 0), r);
        float pad2 = c.padding * 2, base = c.along(kid.size);
        float4 along = still(base);
        float2 spare = jump.spareOf[parent];
        if (kid.grow > 0 && spare.y > 0)
        {
            float a = kid.grow / spare.y;
            along = float4(base, kid.most > 0 ? kid.most : Unbounded, a, base - a * (pad2 + spare.x));
        }
        float4 across = still(c.across(kid.size));
        if (c.cross == AlignStretch || (cf & FlagFlexStretches) != 0)
        {
            across = float4(0, Unbounded, 1, -pad2);
            if ((cf & (FlagFlexClamped | FlagFlexGrows)) != 0)
            {
                Flex flex = rows.flexes[r];
                float least = c.across(flex.min), most = c.across(flex.max);
                across = float4(max(across.x, least), most > 0 ? most : Unbounded, 1, -pad2);
            }
            up = parent;
        }
        if (along.z > 0)
            up = parent;
        bool h = c.isHorizontal();
        fx = h ? along : across;
        fy = h ? across : along;
    }
    jump.steps[r * 2] = fx;
    jump.steps[r * 2 + 1] = fy;
    jump.ups[r] = up;
}

/// A thread a row, a round: its size step after the step it points at; it points twice as far.
public void sizeJump(JumpRows jump, uint r, uint from)
{
    uint read = from * jump.stride, write = (from ^ 1) * jump.stride;
    float4 fx = jump.steps[(read + r) * 2], fy = jump.steps[(read + r) * 2 + 1];
    uint up = jump.ups[read + r];
    if (up != NoParent)
    {
        fx = sizeThen(fx, jump.steps[(read + up) * 2]);
        fy = sizeThen(fy, jump.steps[(read + up) * 2 + 1]);
        up = jump.ups[read + up];
    }
    jump.steps[(write + r) * 2] = fx;
    jump.steps[(write + r) * 2 + 1] = fy;
    jump.ups[write + r] = up;
}

/// Row `r`'s final box, once its size steps reach no further (layer `layer`): centred at its size when a stack places
/// it, else its own.
Rectangle finalBox(LayoutRows rows, JumpRows jump, uint r, uint layer)
{
    uint parent;
    Container c;
    if (!stackedIn(rows, jump, r, parent, c))
        return ownBox(rows, r);
    uint at = layer * jump.stride + r;
    return centred(float2(sized(jump.steps[at * 2], 0), sized(jump.steps[at * 2 + 1], 0)));
}

// ---- Arranging -------------------------------------------------------------------------------------------------------

/// Every warp of SpreadThreads a parent (all levels at once): its children arranged in its final box, each placed in
/// the parent's own space (`worlds` holds each row's place in its parent for now); top rows placed as they are.
public void arrangeAll(LayoutRows rows, JumpRows jump, uint thread, uint rowLevels, uint layer)
{
    uint lane = WaveGetLaneIndex(), waveSize = WaveGetLaneCount(), warps = SpreadThreads / waveSize;
    uint tops = rows.levelStarts[rowLevels], end = rows.levelStarts[rowLevels + 1];
    for (uint at = thread / waveSize; at < end; at += warps)
    {
        if (at >= tops)
        {
            if (lane == 0)
                placeTop(rows, at);
            continue;
        }
        arrangeWith(rows, at, lane, waveSize, finalBox(rows, jump, rows.levelParents[at].range.x, layer), World());
    }
}

// ---- Worlds ----------------------------------------------------------------------------------------------------------
//
// The rounds carry only a row's place and fade (two float4s in `steps`: basis, then origin and fade); the cuts wait
// for their own rounds.

/// Row `r`'s place and fade at layer `from`: before the first round, its place in its parent (in `worlds`).
void placeIn(LayoutRows rows, JumpRows jump, uint r, uint from, bool first, out float4 basis, out float4 at)
{
    if (first)
    {
        LaidWorld w = rows.worlds[r];
        basis = w.basis;
        at = float4(w.originFade.xyz, 0);
        return;
    }
    uint i = (from * jump.stride + r) * 2;
    basis = jump.steps[i];
    at = jump.steps[i + 1];
}

/// A thread a row, a round: its place and fade after those of the row it points at (its parent, the first round).
/// The last round also starts the cuts: its own box in the world if it clips, else everywhere.
public void worldJump(LayoutRows rows, JumpRows jump, uint r, uint from, bool first, bool last)
{
    float4 basis, at;
    placeIn(rows, jump, r, from, first, basis, at);
    uint up = first ? jump.parentOf[r] : jump.ups[from * jump.stride + r];
    if (up != NoParent)
    {
        float4 upBasis, upAt;
        placeIn(rows, jump, up, from, first, upBasis, upAt);
        Affine above = Affine(upBasis, upAt.xy), place = above.then(Affine(basis, at.xy));
        basis = place.basis;
        at = float4(place.origin, at.z * upAt.z, 0);
        up = first ? jump.parentOf[up] : jump.ups[from * jump.stride + up];
    }
    uint i = ((from ^ 1) * jump.stride + r) * 2;
    jump.steps[i] = basis;
    jump.steps[i + 1] = at;
    jump.ups[(from ^ 1) * jump.stride + r] = up;
    if (last)
    {
        // Its place is final. Uncut but for clips: when no row clips, that is its World whole and the cuts idle.
        bool clips = (rows.rowFlags[r] & FlagClips) != 0;
        jump.cuts[r] = clips ? Affine(basis, at.xy).bounds(rows.laidBoxes[r]) : Everywhere;
        if (clips)
            InterlockedAdd(jump.clipping[0], 1);
        World w;
        w.place = Affine(basis, at.xy);
        w.fade = at.z;
        w.cut = Cut();
        w.inner = Cut();
        rows.worlds[r] = LaidWorld(w);
    }
}

/// One thread, before the world rounds: no row known to clip yet.
public void clipsUnknown(JumpRows jump) => jump.clipping[0] = 0;

// ---- Cuts ----------------------------------------------------------------------------------------------------------
//
// Only when some row clips (`clipping`); else the last world round wrote every World whole.

float4 meet(float4 a, float4 b) => float4(max(a.xy, b.xy), min(a.zw, b.zw));

float4 cutIn(JumpRows jump, uint r, uint layer) => jump.cuts[layer * jump.stride + r];

/// A thread a row, a round: the cut it leaves its children, met with the one the row it points at leaves.
public void cutJump(JumpRows jump, uint r, uint from, bool first)
{
    float4 cut = cutIn(jump, r, from);
    uint up = first ? jump.parentOf[r] : jump.ups[from * jump.stride + r];
    if (up != NoParent)
    {
        cut = meet(cut, cutIn(jump, up, from));
        up = first ? jump.parentOf[up] : jump.ups[from * jump.stride + up];
    }
    jump.cuts[(from ^ 1) * jump.stride + r] = cut;
    jump.ups[(from ^ 1) * jump.stride + r] = up;
}

/// A rect cut as a Cut: everywhere is uncut, an empty one cut away.
Cut cutOf(float4 r)
{
    if (all(r == Everywhere))
        return Cut();
    return Cut(r, r.x < r.z && r.y < r.w ? Cutting : CutAway);
}

/// Whether the cut rounds have anything to do this frame.
public bool anyClips(JumpRows jump) => jump.clipping[0] != 0;

/// A thread a row, after the cuts (`worldLayer`, `cutLayer` where they ended): its World whole, into `worlds`.
public void placeEnd(LayoutRows rows, JumpRows jump, uint r, uint worldLayer, uint cutLayer)
{
    uint i = (worldLayer * jump.stride + r) * 2, parent = jump.parentOf[r];
    float4 at = jump.steps[i + 1];
    World w;
    w.place = Affine(jump.steps[i], at.xy);
    w.fade = at.z;
    w.inner = cutOf(cutIn(jump, r, cutLayer));
    w.cut = parent == NoParent ? Cut() : cutOf(cutIn(jump, parent, cutLayer));
    rows.worlds[r] = LaidWorld(w);
}
