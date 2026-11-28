// The UI's drawn entities on the GPU (Docs/render-graph.md "UI layout and hits on the GPU"): a row per entity of every
// tree, a column per component. Each component is its own type, so a [System] names its columns by its parameters.
// The CPU owns what the UI says (UI/Systems/Canvas/ResidentColumns.cs, sent when it moves); the systems own what they
// work out (`laidBoxes`, `laidPositions`, `locals`, `worlds`).

// ---- What the UI says -----------------------------------------------------------------------------------------

/// Position: where the UI puts it in its parent, when no stack or anchor places it.
typealias Position = float2;
/// Rectangle, in its own space: the box the UI asks for, when nothing sizes it. Layout makes the box it has (LaidBox).
struct Rectangle
{
    float2 min;
    float2 max;

    float2 centre() { return (min + max) * 0.5; }

    float2 size() { return max - min; }

    bool holds(float2 p) { return all(p >= min) && all(p < max); }
};
/// The box its recording was drawn against (the CPU's Laid, as last read back): its drawings follow the difference
/// from the box it has now.
typealias DrawnBox = Rectangle;
/// UiRotation: its own turn, about its origin.
typealias Turn = float;
/// UiPose: a group's pose, between its slide and its turn (Transform2D: x axis, y axis, then origin).
struct GroupPose
{
    float4 basis;
    float4 origin;  // xy, unused

    Affine affine() { return Affine(basis, origin.xy); }
};
/// UiTweens played out: their pose about its box's centre, and their fade (ResidentTween).
struct TweenPose
{
    float4 offsetScale;
    float4 turnFade;

    float fade() { return turnFade.y; }

    /// Scaled and turned about `pivot`, then slid (TweenPose.Around).
    Affine around(float2 pivot)
    {
        float c = cos(turnFade.x), s = sin(turnFade.x);
        float2 x = float2(c, s) * offsetScale.z;
        float2 y = float2(-s, c) * offsetScale.w;
        return Affine(float4(x, y), pivot + offsetScale.xy - (x * pivot.x + y * pivot.y));
    }
};
/// Opacity: multiplies its alpha and its subtree's.
typealias Opacity = float;
/// UiContainer.Clip: it cuts its children to its box.
typealias Clips = uint;
/// The TakesInput tag, unless greyed out: the pointer can land on it.
typealias TakesInput = uint;

[Host] List<Position> positions;
[Host] List<Rectangle> boxes;
[Host] List<DrawnBox> drawnBoxes;
[Host] List<Turn> turns;
[Host] List<GroupPose> groupPoses;
[Host] List<TweenPose> tweenPoses;
[Host] List<Opacity> opacities;
[Host] List<Clips> clips;
[Host] List<TakesInput> takesInput;

// ---- What the host keeps (Rendering/ResidentRows.cs) -------------------------------------------------------------

/// The row it hangs under, in its tree (NoParent: under the mount).
typealias ParentSlot = uint;
/// How deep in its tree: 0 under the mount.
typealias Depth = uint;
/// Draws nothing: its item is gone or hidden.
typealias Hidden = uint;
/// Cut to its item's own rect.
typealias ItemClips = uint;
/// Its place in its tree's paint order: z, then walk order.
typealias Rank = uint;
/// Its tree.
typealias Owner = uint;
/// Theme, state, hover start, press start (float bits): ResidentPaint.
typealias Paint = uint4;
/// Its children: where they start in `childOrder`, and how many. Every parent's sit back to back there.
typealias ChildStart = uint;
typealias ChildCount = uint;

[Host] List<ParentSlot> parents;
[Host] List<Depth> depths;
[Host] List<ChildStart> childStarts;
[Host] List<ChildCount> childCounts;
/// Not a row's own: every parent's children, back to back, in their order (rows of their tree).
[Host] List<uint> childOrder;
[Host] List<Hidden> hidden;
[Host] List<ItemClips> itemClips;
[Host] List<Item> items;
[Host] List<Paint> rowPaints;
[Host] List<Rank> ranks;
[Host] List<Owner> owners;

// ---- What the systems work out ----------------------------------------------------------------------------------

/// Its box, and its place in its parent, as layout leaves them (layout.slang): what it is drawn in, cuts its children to
/// and is hit in. Read back to the CPU's Laid, a few frames late.
typealias LaidBox = Rectangle;
typealias LaidPosition = float2;

[Reported] List<LaidBox> laidBoxes;
[Reported] List<LaidPosition> laidPositions;

/// A row in its parent's space, and its own fade.
struct Local
{
    Affine place;
    float fade;
};

/// What its ancestors leave of the tree's space: nothing cut yet, a rect, or nothing at all.
struct Cut
{
    float4 rect;  // min x, y, max x, y
    uint state;

    __init() { rect = float4(0, 0, 0, 0); state = Uncut; }

    __init(float4 rect, uint state) { this.rect = rect; this.state = state; }

    /// This cut and `r` both (Rect2.Intersection): nothing left unless they overlap with room to spare.
    Cut meet(float4 r)
    {
        if (state == CutAway)
            return this;
        if (state == Uncut)
            return Cut(r, Cutting);
        float4 m = float4(max(rect.xy, r.xy), min(rect.zw, r.zw));
        return Cut(m, rect.x < r.z && r.x < rect.z && rect.y < r.w && r.y < rect.w ? Cutting : CutAway);
    }

    bool keeps(float2 p) { return state == Uncut || (state == Cutting && all(p >= rect.xy) && all(p < rect.zw)); }
};

static const uint Uncut = 0, Cutting = 1, CutAway = 2;

/// A row in its tree's space: its place and fade with all its ancestors', the cut they give it, and the cut it gives
/// its children.
struct World
{
    Affine place;
    float fade;
    Cut cut;
    Cut inner;

    /// The tree's own space: what the top rows hang in.
    __init() { place = Affine(); fade = 1; cut = Cut(); inner = Cut(); }

    /// Whether `p`, in the tree's space, lands inside `box` and every cut above it.
    bool under(float2 p, Rectangle box) { return cut.keeps(p) && box.holds(place.undo(p)); }
};

List<Local> locals;
List<World> worlds;

// ---- The rows systems run over ----------------------------------------------------------------------------------

/// A row: its place in the shared lists, its tree, and where its tree's rows start.
struct Row
{
    uint index;
    uint first;
    TreeMount tree;
    uint sibling;   // where it sits among its parent's children, when it was reached as one
    uint siblings;  // just past its parent's last child

    /// The pointer, in the tree's space.
    float2 pointer() { return tree.origin.zw; }
};

/// A row of a tree drawn this frame, and one of its own (not waste of an older range).
[Rows(over: rowCount, levels: rowLevels, parent: parentOf, depth: depthOf, children: firstChild, next: nextSibling,
    parents: parentAt, most: mostParents)]
bool rowAt(uint index, out Row row)
{
    row.index = index;
    row.first = 0;
    row.sibling = 0;
    row.siblings = 0;
    row.tree = trees[0];
    uint t = owners[index];
    if (t >= treeCount)
        return false;
    row.tree = trees[t];
    row.first = row.tree.bases.x;
    return row.tree.more.z != 0 && index >= row.first && index < row.first + row.tree.more.w;
}

uint parentOf(Row row)
{
    uint p = parents[row.index];
    return p == NoParent ? NoSlot : row.first + p;
}

uint depthOf(Row row) { return depths[row.index]; }

/// The rows with children, level by level (Rendering/Kept/LevelParents.cs): where each level's start, then the end.
[Host] List<uint> levelParents;
[Host] List<uint> levelStarts;
/// The most rows with children at any level: how many workgroups a system working through children together runs.
[Default(0)] uniform uint mostParents;

/// The `g`th row with children at `level`, when there is one.
bool parentAt(uint level, uint g, out Row row)
{
    uint at = levelStarts[level] + g;
    if (at >= levelStarts[level + 1])
    {
        rowAt(0, row);
        return false;
    }

    return rowAt(levelParents[at], row);
}

/// Its first child; one whose index is NoSlot when it has none.
Row firstChild(Row parent)
{
    uint start = childStarts[parent.index];
    return sibling(parent, start, start + childCounts[parent.index]);
}

/// The next sibling; one whose index is NoSlot when there is none.
Row nextSibling(Row child) { return sibling(child, child.sibling + 1, child.siblings); }

/// How many children it has, and its `k`th (counting from 0).
uint childCount(Row parent) { return childCounts[parent.index]; }

Row childAt(Row parent, uint k)
{
    uint start = childStarts[parent.index];
    return sibling(parent, start + k, start + childCounts[parent.index]);
}

/// The child at `at` of a range of `childOrder` ending at `end`, in the same tree as `row`.
Row sibling(Row row, uint at, uint end)
{
    row.sibling = at;
    row.siblings = end;
    row.index = at < end ? row.first + childOrder[row.first + at] : NoSlot;
    return row;
}
