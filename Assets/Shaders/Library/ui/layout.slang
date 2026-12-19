// ui.layout: the UI's layout on the GPU, what the canvas runs (Assets/Shaders/Engine/canvas) and any stack can run
// over rows of its own (Misc/ui_wall). Declare a `block LayoutRows tree[Nodes, Levels];`, populate each row in a
// setup system, call `tree.shape()`, and run `tree.run();` to pack inputs and lay out every row:
//
//     block LayoutRows tree[Nodes, Levels];
//     system setup once { for (uint r = 0; r < Nodes; r++) tree.clear(r); …; tree.shape(); }
//     tree.run();
//
// Parents come level by level in `levelParents` (each its row, its tree's first row, where its children start in
// childOrder and how many, its container packed), then one more level of the rows under no other; `levelStarts` says
// where each level begins, then the end (Rendering/Kept/LevelParents.cs builds them for the canvas). Trees too big for
// one group run a dispatch a level (fitLevel, arrangeLevel), or a group a subtree (fitBranch, arrangeBranch).
module layout;
import xanadu.store;

// ---- 2D places, boxes and what a row's ancestors leave it -----------------------------------------------------

/// Rectangle, in its own space: the box the UI asks for, when nothing sizes it. Layout makes the box it has (LaidBox).
public struct Rectangle
{
    public float2 min;
    public float2 max;

    public float2 centre() { return (min + max) * 0.5; }

    public float2 size() { return max - min; }

    public bool holds(float2 p) { return all(p >= min) && all(p < max); }
};

/// Position: where the UI puts it in its parent, when no stack or anchor places it.
public typealias Position = float2;
/// UiRotation: its own turn, about its origin.
public typealias Turn = float;
/// UiPose: a group's pose, between its slide and its turn (Transform2D: x axis, y axis, then origin).
public struct GroupPose
{
    public float4 basis;
    public float4 origin;  // xy, unused

    public static GroupPose identity() { GroupPose p = { float4(1, 0, 0, 1), float4(0) }; return p; }
    public Affine affine() { return Affine(basis, origin.xy); }
};
/// UiTweens played out: their pose about its box's centre, and their fade (ResidentTween).
public struct TweenPose
{
    public float4 offsetScale;
    public float4 turnFade;

    public static TweenPose identity() { TweenPose p = { float4(0, 0, 1, 1), float4(0, 1, 0, 0) }; return p; }
    /// Uniformly scaled about its box's centre.
    public static TweenPose scaled(float s) { TweenPose p = { float4(0, 0, s, s), float4(0, 1, 0, 0) }; return p; }
    /// Scaled, slid, turned (radians) and faded about its box's centre.
    public static TweenPose of(float2 offset, float2 scale = float2(1), float turn = 0, float fade = 1)
    {
        TweenPose p = { float4(offset, scale), float4(turn, fade, 0, 0) };
        return p;
    }
    public float fade() { return turnFade.y; }

    /// Scaled and turned about `pivot`, then slid (TweenPose.Around).
    public Affine around(float2 pivot)
    {
        float c = cos(turnFade.x), s = sin(turnFade.x);
        float2 x = float2(c, s) * offsetScale.z;
        float2 y = float2(-s, c) * offsetScale.w;
        return Affine(float4(x, y), pivot + offsetScale.xy - (x * pivot.x + y * pivot.y));
    }
};
/// Opacity: multiplies its alpha and its subtree's.
public typealias Opacity = float;
/// UiContainer.Clip: it cuts its children to its box.
public typealias Clips = uint;
/// The TakesInput tag, unless greyed out: the pointer can land on it.
public typealias TakesInput = uint;

// ---- 2D places ---------------------------------------------------------------------------------------------------

/// A 2D place: two axes and an origin (Transform2D).
public struct Affine
{
    public float4 basis;
    public float2 origin;

    public __init() { basis = float4(1, 0, 0, 1); origin = float2(0, 0); }

    public __init(float4 basis, float2 origin)
    {
        this.basis = basis;
        this.origin = origin;
    }

    public float2 apply(float2 p) { return origin + basis.xy * p.x + basis.zw * p.y; }

    public float2 turn(float2 v) { return basis.xy * v.x + basis.zw * v.y; }

    /// This, then `inner`: inner's points placed by inner, then by this (Transform2D's this * inner).
    public Affine then(Affine inner) { return Affine(float4(turn(inner.basis.xy), turn(inner.basis.zw)), apply(inner.origin)); }

    /// `p` taken back into the space this places; far away when it squashes everything flat.
    public float2 undo(float2 p)
    {
        float2 x = basis.xy, y = basis.zw;
        float det = x.x * y.y - x.y * y.x;
        if (abs(det) < 1e-12)
            return float2(1e30, 1e30);
        float2 d = p - origin;
        return float2(d.x * y.y - d.y * y.x, x.x * d.y - x.y * d.x) / det;
    }

    /// The rect (min x, y, max x, y) around a rect once placed.
    public float4 bounds(float4 r)
    {
        float2 p0 = apply(r.xy), p1 = apply(float2(r.z, r.y)), p2 = apply(r.zw), p3 = apply(float2(r.x, r.w));
        return float4(min(min(p0, p1), min(p2, p3)), max(max(p0, p1), max(p2, p3)));
    }

    public float4 bounds(Rectangle b) { return bounds(float4(b.min, b.max)); }
};

/// Slid to `at`.
public Affine slid(float2 at) { return Affine(float4(1, 0, 0, 1), at); }

/// Turned about the origin.
public Affine turned(float radians)
{
    float c = cos(radians), s = sin(radians);
    return Affine(float4(c, s, -s, c), float2(0, 0));
}

/// What its ancestors leave of the tree's space: nothing cut yet, a rect, or nothing at all.
public struct Cut
{
    public float4 rect;  // min x, y, max x, y
    public uint state;

    public __init() { rect = float4(0, 0, 0, 0); state = Uncut; }

    public __init(float4 rect, uint state) { this.rect = rect; this.state = state; }

    /// This cut and `r` both (Rect2.Intersection): nothing left unless they overlap with room to spare.
    public Cut meet(float4 r)
    {
        if (state == CutAway)
            return this;
        if (state == Uncut)
            return Cut(r, Cutting);
        float4 m = float4(max(rect.xy, r.xy), min(rect.zw, r.zw));
        return Cut(m, rect.x < r.z && r.x < rect.z && rect.y < r.w && r.y < rect.w ? Cutting : CutAway);
    }

    public bool keeps(float2 p) { return state == Uncut || (state == Cutting && all(p >= rect.xy) && all(p < rect.zw)); }
};

public static const uint Uncut = 0, Cutting = 1, CutAway = 2;

/// A row in its tree's space: its place and fade with all its ancestors', the cut they give it, and the cut it gives
/// its children.
public struct World
{
    public Affine place;
    public float fade;
    public Cut cut;
    public Cut inner;

    /// The tree's own space: what the top rows hang in.
    public __init() { place = Affine(); fade = 1; cut = Cut(); inner = Cut(); }

    /// Whether `p`, in the tree's space, lands inside `box` and every cut above it.
    public bool under(float2 p, Rectangle box) { return cut.keeps(p) && box.holds(place.undo(p)); }
};

/// A World as `worlds` keeps it: four float4s, so it goes through memory a float4 at a time (as a World, its cuts'
/// states break the alignment and it moves a float at a time).
public struct LaidWorld
{
    public float4 basis;
    public float4 originFade;  // origin xy, fade, the cut's state | the inner cut's state << 2 (uint bits)
    public float4 cut;
    public float4 inner;

    public __init(World w)
    {
        basis = w.place.basis;
        originFade = float4(w.place.origin, w.fade, asfloat(w.cut.state | (w.inner.state << 2)));
        cut = w.cut.rect;
        inner = w.inner.rect;
    }

    public World world()
    {
        uint states = asuint(originFade.w);
        World w;
        w.place = Affine(basis, originFade.xy);
        w.fade = originFade.z;
        w.cut = Cut(cut, states & 3);
        w.inner = Cut(inner, states >> 2);
        return w;
    }
};

// ---- What the UI says about layout (UI/Systems/Rendering/UiMirrored.cs) -----------------------------------------

public static const uint Vertical = 0, IsContainer = 1, Horizontal = 2, Grids = 4, AutoWidth = 8, AutoHeight = 16, KeepsTop = 32, KeepsLeft = 64;
public static const uint AlignStart = 0, AlignCenter = 1, AlignEnd = 2, AlignStretch = 3;

/// UiContainer: how a container lays out its children.
public struct Container
{
    public uint flags;
    public uint main;      // where children sit along its direction: AlignStart, AlignCenter, AlignEnd
    public uint cross;     // and across it: those, or AlignStretch
    public uint columns;   // a grid's, row by row; 0 stacks
    public float padding;
    public float spacing;  // between children; between a grid's columns
    public float rowSpacing;
    public float skew;

    public bool exists() { return (flags & IsContainer) != 0; }
    public bool isGrid() { return (flags & Grids) != 0; }
    public bool isHorizontal() { return (flags & Horizontal) != 0; }
    public bool fitsWidth() { return (flags & AutoWidth) != 0; }
    public bool fitsHeight() { return (flags & AutoHeight) != 0; }
    public bool keepsTop() { return (flags & KeepsTop) != 0; }
    public bool keepsLeft() { return (flags & KeepsLeft) != 0; }

    public float along(float2 size) { return isHorizontal() ? size.x : size.y; }
    public float across(float2 size) { return isHorizontal() ? size.y : size.x; }
    public float2 size(float along, float across) { return isHorizontal() ? float2(along, across) : float2(across, along); }

    /// A container fitting its content both ways, stacking along `flags` (Vertical or Horizontal).
    public static Container stack(uint flags, uint main, uint cross, float padding, float spacing)
    {
        Container c = fixedStack(flags, main, cross, padding, spacing);
        c.flags |= AutoWidth | AutoHeight;
        return c;
    }

    /// A container keeping the box its row asks for, stacking along `flags` (Vertical or Horizontal).
    public static Container fixedStack(uint flags, uint main, uint cross, float padding, float spacing)
    {
        Container c = (Container)0;
        c.flags = IsContainer | flags;
        c.main = main;
        c.cross = cross;
        c.padding = padding;
        c.spacing = spacing;
        return c;
    }

    /// A grid container fitting its content both ways, `columns` wide.
    public static Container grid(uint columns, uint cross, float padding, float spacing, float rowSpacing, uint main = AlignStart)
    {
        Container c = stack(Grids, main, cross, padding, spacing);
        c.columns = columns;
        c.rowSpacing = rowSpacing;
        return c;
    }
};

/// UiFlex: how a node sizes in its parent's stack.
public struct Flex
{
    public float2 natural;
    public float2 min;
    public float2 max;
    public float grow;
    public uint flags;

    public bool exists() { return (flags & 1) != 0; }
    public bool stretches() { return (flags & 2) != 0; }

    /// Stretching across its parent's stack and taking a `grow` share of the room left along it, `natural` at rest,
    /// never under `least`.
    public static Flex grows(float2 natural, float grow = 1.0, float2 least = float2(0))
    {
        Flex f = { natural, least, float2(0), grow, 3 };
        return f;
    }

    public float2 clamp(float2 size) { return float2(held(size.x, min.x, max.x), held(size.y, min.y, max.y)); }

    public static float held(float value, float least, float most)
    {
        if (most > 0 && value > most)
            value = most;
        return value < least ? least : value;
    }
};

/// UiAnchor: the point of its parent's box it sticks to.
public struct Anchor
{
    public float2 point;
    public float2 pivot;
    public float2 inset;
    public uint flags;
    public float unused;

    public bool exists() { return flags != 0; }

    /// Pinned so `pivot` of this box (0..1) meets `point` of its parent's box (0..1), offset by `inset`.
    public static Anchor pinned(float2 point, float2 pivot, float2 inset = float2(0))
    {
        Anchor a = { point, pivot, inset, 1, 0 };
        return a;
    }

    /// Pinned to its parent's top-left corner, offset by `inset`.
    public static Anchor topLeft(float2 inset = float2(0)) => pinned(float2(0, 0), float2(0, 0), inset);
    /// Pinned to its parent's top-right corner, offset by `inset`.
    public static Anchor topRight(float2 inset = float2(0)) => pinned(float2(1, 0), float2(1, 0), inset);
    /// Pinned to its parent's bottom-left corner, offset by `inset`.
    public static Anchor bottomLeft(float2 inset = float2(0)) => pinned(float2(0, 1), float2(0, 1), inset);
    /// Pinned to its parent's bottom-right corner, offset by `inset`.
    public static Anchor bottomRight(float2 inset = float2(0)) => pinned(float2(1, 1), float2(1, 1), inset);
};

/// ScrollOffset: a viewport, and how far down its content is scrolled.
public struct Scroll
{
    public float exists;
    public float offset;

    /// A vertical scroll viewport scrolled down by `y`.
    public static Scroll vertical(float y) { Scroll s = { 1, y }; return s; }
};

public typealias DropdownList = float2;
public typealias IgnoresLayout = uint;


/// A row with children, as layout walks it: where its children are, and its container packed (packContainer).
public struct LevelParent
{
    public uint4 range;        // row, first row of its tree, orderStart, childCount (0 for a top row)
    public float4 container;   // padding, spacing, skew, flags | main << 8 | cross << 10 (as uint bits)
};

public typealias Requested = float2;
public typealias Hidden = uint;
public typealias Owner = uint;
public typealias LaidBox = Rectangle;
public typealias LaidPosition = float2;

/// A row with no parent: a tree's top.
public static const uint NoParent = 0xFFFFFFFF;

/// Every list layout reads and writes, one per component, `n` rows of each, for a tree `levels` parent levels deep.
/// A stack declares one as a block (`block LayoutRows tree[Nodes, Levels];`), says each row's parent in `parents`,
/// then `shape()` writes the tree's shape (childOrder, levelParents, levelStarts) from them, and `tree.run();` packs
/// inputs and lays out every row:
///
///     system setup once { for (uint r = 0; r < Nodes; r++) tree.clear(r); …; tree.parents[3] = 1; …; tree.shape(); }
///     tree.run();
///
/// Misc/ui_wall fills one from lists of its own instead, its shape built on the GPU, and leaves `parents` unset.
[Block(n, levels)]
public struct LayoutRows
{
    public uint n, levels;
    // What the UI says.
    [Size(n)] public List<Position> positions;
    [Size(n)] public List<Rectangle> boxes;
    [Size(n)] public List<Turn> turns;
    [Size(n)] public List<GroupPose> groupPoses;
    [Size(n)] public List<TweenPose> tweenPoses;
    [Size(n)] public List<Opacity> opacities;
    [Size(n)] public List<Clips> clips;
    [Size(n)] public List<TakesInput> takesInput;
    [Size(n)] public List<Hidden> hidden;
    [Size(n)] public List<Owner> owners;
    [Size(n)] public List<Container> containers;
    [Size(n)] public List<Flex> flexes;
    [Size(n)] public List<Anchor> anchors;
    [Size(n)] public List<DropdownList> dropdownLists;
    [Size(n)] public List<Scroll> scrolls;
    [Size(n)] public List<IgnoresLayout> ignoresLayout;
    // The tree's shape: each row's parent (NoParent for a top) as the stack says it, and what shape() makes of it.
    // A parent has a child and no two parents share one, so parents and tops together are at most n entries.
    [Size(n)] public List<uint> parents;
    [Size(n)] public List<uint> kids;   // shape()'s own: each row's children counted, then where its next one goes
    [Size(n)] public List<uint> childOrder;
    [Size(n)] public List<LevelParent> levelParents;
    [Size(levels + 2)] public List<uint> levelStarts;
    // What layout works out.
    [Size(n)] public List<Requested> requested;
    [Size(n)] public List<uint> rowFlags;
    [Size(n)] public List<LaidBox> laidBoxes;
    [Size(n)] public List<LaidPosition> laidPositions;
    [Size(n)] public List<LaidWorld> worlds;

    /// Row `r` back to nothing: no container, a top, every other component neutral (clearRow).
    public void clear(uint r)
    {
        clearRow(this, r);
        containers[r] = (Container)0;
        parents[r] = NoParent;
    }

    /// The tree's shape from `parents`, from one thread: every parent's children in childOrder (in row order), the
    /// parents level by level in levelParents with their containers packed, then the tops, and levelStarts. Set the
    /// containers first. Parents deeper than `levels` are left out. A pass over the rows a level: for small trees.
    public void shape()
    {
        const uint Placing = 0x80000000u;
        for (uint r = 0; r < n; r++)
            kids[r] = 0;
        for (uint r = 0; r < n; r++)
        {
            uint p = parents[r];
            if (p < n && p != r)
                kids[p] += 1;
        }

        // childOrder[lo..hi) holds the rows of the level being walked; level 0's are the tops, scanned for.
        uint entries = 0, order = 0, lo = 0, hi = 0;
        for (uint level = 0; level < levels; level++)
        {
            levelStarts[level] = entries;
            uint count = level == 0 ? n : hi - lo;
            for (uint k = 0; k < count; k++)
            {
                uint p = level == 0 ? k : childOrder[lo + k];
                uint has = kids[p];
                if ((level == 0 && parents[p] != NoParent) || has == 0 || entries >= n)
                    continue;
                LevelParent lp;
                lp.range = uint4(p, 0, order, has);
                lp.container = packContainer(containers[p]);
                levelParents[entries++] = lp;
                kids[p] = Placing | order;
                order += has;
            }

            // This level's parents take their children, in row order, then let go of their places.
            for (uint r = 0; r < n && entries > levelStarts[level]; r++)
            {
                uint p = parents[r];
                if (p >= n || p == r || (kids[p] & Placing) == 0)
                    continue;
                uint at = kids[p] & ~Placing;
                childOrder[at] = r;
                kids[p] = Placing | (at + 1);
            }
            for (uint e = levelStarts[level]; e < entries; e++)
                kids[levelParents[e].range.x] = 0;
            lo = hi;
            hi = order;
        }

        levelStarts[levels] = entries;
        for (uint r = 0; r < n && entries < n; r++)
        {
            if (parents[r] != NoParent)
                continue;
            LevelParent top = (LevelParent)0;
            top.range.x = r;
            levelParents[entries++] = top;
        }
        levelStarts[levels + 1] = entries;
    }

    /// Sets row `r`'s requested box to a centred rectangle of size `s`.
    public void size(uint r, float2 s) { boxes[r] = centred(s); }

    /// Sets row `r`'s requested box to `s` and gives it a growing flex (stretch across, `grow` share along, at least `least`).
    public void flex(uint r, float2 s, float grow = 1.0, float2 least = float2(0))
    {
        boxes[r] = centred(s);
        flexes[r] = Flex.grows(s, grow, least);
    }

    /// Row `r` read into its asked size and flags: a thread a row, before layOut.
    public void prep(uint r) => prepRows(this, r, 1);

    /// Every row laid out and placed: 512 threads in one group (LargeWalkers), after every row's prep.
    public void layOut(uint thread) => layOutRows(this, thread, levels, 0xFFFFFFFF);

    /// Whether row `r`, as laid out (its box, its turns, its ancestors' clips), holds `p`.
    public bool holds(uint r, float2 p) => rowHolds(this, r, p);

    /// Topmost row (highest index) accepting input that holds `p`, or 0 when none does.
    public uint pick(float2 p)
    {
        for (uint r = n; r-- > 0;)
        {
            if (takesInput[r] != 0 && holds(r, p))
                return r;
        }
        return 0;
    }

    /// Tree point `p` in row `r`'s own space, where its laid box (laidBoxes[r]) is (pointedAt).
    public float2 local(uint r, float2 p) => pointedAt(worlds[r].world(), p, laidBoxes[r].size()).local;

    /// Where `p` sits across row `r`'s laid box, clamped to (0, 0) at its top-left and (1, 1) at its bottom-right.
    public float2 fraction(uint r, float2 p)
    {
        Rectangle box = laidBoxes[r];
        return saturate((local(r, p) - box.min) / max(box.size(), float2(1.0)));
    }

    /// The pointer's place along row `r`'s box, 0 at its left and 1 at its right, held between: a slider's value.
    public float along(uint r, float2 p) => fraction(r, p).x;

    /// Whether row `r`'s ancestor clips keep `local` (measured from `laidBoxes[r]`'s centre, as `Screen.placed` sets `i.local`).
    public bool keeps(uint r, float2 local)
    {
        World w = worlds[r].world();
        return w.cut.keeps(w.place.apply(local + laidBoxes[r].centre()));
    }

    /// Row `r`'s laid top-left corner in the tree's space.
    public float2 topLeft(uint r) => worlds[r].world().place.apply(laidBoxes[r].min);

    /// Row `r`'s laid corner `uv` (0 to 1 across its box) in the tree's space.
    public float2 corner(uint r, float2 uv)
    {
        Rectangle box = laidBoxes[r];
        return worlds[r].world().place.apply(lerp(box.min, box.max, uv));
    }
};

/// Sets row `r`'s non-structural components to neutral defaults (identity poses, opacity 1, no flex/anchor/scroll/clip).
public void clearRow(LayoutRows rows, uint r)
{
    rows.positions[r] = float2(0);
    rows.turns[r] = 0;
    rows.groupPoses[r] = GroupPose.identity();
    rows.tweenPoses[r] = TweenPose.identity();
    rows.opacities[r] = 1;
    rows.clips[r] = 0;
    rows.takesInput[r] = 0;
    rows.hidden[r] = 0;
    rows.owners[r] = 0;
    rows.flexes[r] = (Flex)0;
    rows.anchors[r] = (Anchor)0;
    rows.dropdownLists[r] = float2(0);
    rows.scrolls[r] = (Scroll)0;
    rows.ignoresLayout[r] = 0;
}

// ---- Shared math helpers ------------------------------------------------------------------------------------------

/// A container as a level parent carries it: padding, spacing, skew, and its flags and alignments as uint bits.
public float4 packContainer(Container c)
{
    return float4(c.padding, c.spacing, c.skew, asfloat((c.flags & 0xFF) | ((c.main & 3) << 8) | ((c.cross & 3) << 10)));
}

/// Restores a non-grid container from its packed LevelParent entry (grids still read rows.containers for columns/rowSpacing).
public Container unpackContainer(float4 packed)
{
    Container c = (Container)0;
    uint bits = asuint(packed.w);
    c.flags = bits & 0xFF;
    c.main = (bits >> 8) & 3;
    c.cross = (bits >> 10) & 3;
    c.padding = packed.x;
    c.spacing = packed.y;
    c.skew = packed.z;
    return c;
}

public bool fitsContent(Container container) { return container.exists() && (container.fitsWidth() || container.fitsHeight()); }

public float2 fitted(Container container, float2 size, float2 content)
{
    content += container.padding * 2;
    return float2(container.fitsWidth() ? content.x : size.x, container.fitsHeight() ? content.y : size.y);
}

public float2 roomFor(DropdownList list, float2 size, Container stack)
{
    if (all(list == 0))
        return size;
    if (stack.isHorizontal())
        return float2(max(size.x, list.x), size.y);
    return float2(size.x, size.y + list.y + 4);
}

public Rectangle centred(float2 size)
{
    Rectangle box;
    box.min = -size * 0.5;
    box.max = size * 0.5;
    return box;
}

public float2 anchored(Anchor anchor, Rectangle own, Rectangle parentBox)
{
    float2 size = own.size();
    return parentBox.min + parentBox.size() * anchor.point - size * anchor.pivot + size * 0.5 + anchor.inset;
}

public float start(Container stack, Rectangle box, float total)
{
    float length = stack.along(box.size());
    if (stack.main == AlignStart)
        return -length * 0.5 + stack.padding;
    if (stack.main == AlignEnd)
        return length * 0.5 - stack.padding - total;
    return -total * 0.5;
}

public float crossOffset(Container stack, Rectangle box, float childAcross)
{
    float room = stack.across(box.size()) - stack.padding * 2;
    if (stack.cross == AlignStart)
        return -room * 0.5 + childAcross * 0.5;
    if (stack.cross == AlignEnd)
        return room * 0.5 - childAcross * 0.5;
    return 0;
}

// ---- What a row's own inputs say, packed (both paths) ------------------------------------------------------------

/// A row's flags: what its own inputs say, packed so a walk tests a bit instead of reading the list. The fast path
/// keeps its levelParents entry plus one in [16..23]; [24..31] is its tree.
public static const uint FlagIgnores       = 1 << 0;
public static const uint FlagHasDropdown   = 1 << 1;
public static const uint FlagHasFlex       = 1 << 2;
public static const uint FlagFlexStretches = 1 << 3;
public static const uint FlagFlexClamped   = 1 << 4;
public static const uint FlagFlexGrows     = 1 << 5;
public static const uint FlagIsContainer   = 1 << 6;
public static const uint FlagFits          = 1 << 7;
public static const uint FlagKeepsTop      = 1 << 8;
public static const uint FlagKeepsLeft     = 1 << 9;
public static const uint FlagHasScroll     = 1 << 10;
public static const uint FlagHasAnchor     = 1 << 11;
public static const uint FlagHasTransform  = 1 << 12;
public static const uint FlagClips         = 1 << 13;
public static const uint FlagHidden        = 1 << 14;
public static const uint FlagTakesInput    = 1 << 15;


/// A row's layout inputs: its starting asked size, given box, and packed flags (Flag*).
public struct RowIn
{
    public float2 requested;
    public float4 box;
    public uint flags;
};

/// Reads every input of row `r` before working on any: each load is issued up front with no branch between them, so
/// they all wait together. Lists are reached by pointer, so the driver can't lift a load out of a branch (or past a
/// short-circuit) itself, and one behind a branch waits its own full trip to memory.
public RowIn readRow(LayoutRows rows, uint r, uint mostTrees)
{
    Container c = rows.containers[r];
    Flex flex = rows.flexes[r];
    Rectangle box = rows.boxes[r];
    uint owner = rows.owners[r];
    uint ignores = rows.ignoresLayout[r];
    float2 list = rows.dropdownLists[r];
    float scroll = rows.scrolls[r].exists;
    uint anchor = rows.anchors[r].flags;
    GroupPose gp = rows.groupPoses[r];
    TweenPose tp = rows.tweenPoses[r];
    float turn = rows.turns[r];
    float opacity = rows.opacities[r];
    uint clip = rows.clips[r];
    uint hide = rows.hidden[r];
    uint input = rows.takesInput[r];

    bool flexed = flex.exists();
    bool fits = fitsContent(c);
    float2 size = flexed ? flex.natural : box.size();
    size = fits ? fitted(c, size, float2(0, 0)) : size;
    size = flexed ? flex.clamp(size) : size;

    uint f = min(owner, mostTrees) << 24;
    f |= select(ignores != 0, FlagIgnores, 0u);
    f |= select(any(list != 0), FlagHasDropdown, 0u);
    if (flexed)
    {
        f |= FlagHasFlex;
        f |= select(flex.stretches(), FlagFlexStretches, 0u);
        f |= select(any(flex.min != 0) | any(flex.max > 0), FlagFlexClamped, 0u);
        f |= select(flex.grow > 0, FlagFlexGrows, 0u);
    }
    f |= select(c.exists(), FlagIsContainer, 0u);
    f |= select(fits, FlagFits, 0u);
    f |= select(c.keepsTop(), FlagKeepsTop, 0u);
    f |= select(c.keepsLeft(), FlagKeepsLeft, 0u);
    f |= select(scroll != 0, FlagHasScroll, 0u);
    f |= select(anchor != 0, FlagHasAnchor, 0u);
    bool moved = (turn != 0.0) | any(gp.basis != float4(1, 0, 0, 1)) | any(gp.origin.xy != 0.0)
        | any(tp.offsetScale != float4(0, 0, 1, 1)) | any(tp.turnFade.xy != float2(0, 1)) | (opacity != 1.0);
    f |= select(moved, FlagHasTransform, 0u);
    f |= select(clip != 0, FlagClips, 0u);
    f |= select(hide != 0, FlagHidden, 0u);
    f |= select(input != 0, FlagTakesInput, 0u);

    RowIn row;
    row.requested = size;
    row.box = float4(box.min, box.max);
    row.flags = f;
    return row;
}

public static const uint LargeWalkers = 512;

/// Multi-SM prep: computes initial rows.asked[r] and packs all per-row boolean/presence flags into rows.rowFlags[r]
/// so layOutLarge skips reading unused global buffers (turns, poses, tweens, opacities, clips, flexes, anchors, etc.).
public void prepRows(LayoutRows rows, uint r, uint mostTrees)
{
    RowIn row = readRow(rows, r, mostTrees);
    rows.requested[r] = row.requested;
    rows.rowFlags[r] = row.flags;
}

public float2 keptEdgesLarge(LayoutRows rows, uint row, uint f, float2 at, Rectangle box)
{
    if ((f & (FlagKeepsTop | FlagKeepsLeft)) == 0)
        return at;
    Rectangle given = rows.boxes[row];
    if ((f & FlagKeepsTop) != 0)
        at.y += given.min.y - box.min.y;
    if ((f & FlagKeepsLeft) != 0)
        at.x += given.min.x - box.min.x;
    return at;
}

/// Settles layout box/position and immediately computes and writes World transform (flag-gated: skips 5 global
/// buffers on 99% of rows that have no transform or clip).
public void settleAndPlaceLarge(LayoutRows rows, World above, uint row, uint f, Rectangle box, float2 at)
{
    rows.laidBoxes[row] = box;
    rows.laidPositions[row] = at;

    if ((f & (FlagHasTransform | FlagClips)) == 0)
    {
        LaidWorld lw;
        lw.basis = above.place.basis;
        lw.originFade = float4(above.place.apply(at), above.fade, asfloat(above.inner.state | (above.inner.state << 2)));
        lw.cut = above.inner.rect;
        lw.inner = above.inner.rect;
        rows.worlds[row] = lw;
        return;
    }

    World world;
    if ((f & FlagHasTransform) == 0)
    {
        world.place = Affine(above.place.basis, above.place.apply(at));
        world.fade = above.fade;
    }
    else
    {
        TweenPose tp = rows.tweenPoses[row];
        Affine localPlace = slid(at).then(rows.groupPoses[row].affine()).then(turned(rows.turns[row])).then(tp.around(box.centre()));
        world.place = above.place.then(localPlace);
        world.fade = above.fade * (rows.opacities[row] * tp.fade());
    }
    world.cut = above.inner;
    world.inner = (f & FlagClips) != 0 ? world.cut.meet(world.place.bounds(box)) : world.cut;
    rows.worlds[row] = LaidWorld(world);
}

public void placeLarge(LayoutRows rows, World above, Rectangle parentBox, Scroll scroll, bool hasScroll, uint k, uint child, uint cf, Rectangle own, float2 at)
{
    if (k == 0 && hasScroll)
    {
        float room = parentBox.size().y, height = own.size().y;
        at.y = -room * 0.5 + height * 0.5 - clamp(scroll.offset, 0, max(0, height - room));
    }
    settleAndPlaceLarge(rows, above, child, cf, own, at);
}

public void placeOwnLarge(LayoutRows rows, World above, Rectangle parentBox, Scroll scroll, bool hasScroll, uint k, uint child, uint cf)
{
    Rectangle own = (cf & FlagFits) != 0 ? centred(rows.requested[child]) : rows.boxes[child];
    float2 at;
    if ((cf & FlagHasAnchor) != 0)
        at = anchored(rows.anchors[child], own, parentBox);
    else
        at = keptEdgesLarge(rows, child, cf, rows.positions[child], own);
    placeLarge(rows, above, parentBox, scroll, hasScroll, k, child, cf, own, at);
}

public uint columnsOf(Container grid) { return max(grid.columns, 1); }

public static const uint MaxFastGridCols = 4;

public float columnWidthGlobal(LayoutRows rows, uint first, uint orderStart, uint count, uint columns, uint column)
{
    float width = 0;
    uint index = 0;
    for (uint k = 0; k < count; k++)
    {
        uint child = first + rows.childOrder[orderStart + k];
        if ((rows.rowFlags[child] & FlagIgnores) == 0 && index++ % columns == column)
            width = max(width, rows.requested[child].x);
    }
    return width;
}

public float lineHeightGlobal(LayoutRows rows, uint first, uint orderStart, uint count, uint from, uint columns)
{
    float height = 0;
    uint taken = 0;
    for (uint k = from; k < count && taken < columns; k++)
    {
        uint child = first + rows.childOrder[orderStart + k];
        if ((rows.rowFlags[child] & FlagIgnores) != 0)
            continue;
        height = max(height, rows.requested[child].y);
        taken++;
    }
    return height;
}

public float2 gridSizeGlobal(LayoutRows rows, Container grid, uint first, uint orderStart, uint childCount)
{
    uint columns = columnsOf(grid), count = 0;
    float height = 0, line = 0;
    if (columns <= MaxFastGridCols)
    {
        float4 colW = float4(0, 0, 0, 0);
        for (uint k = 0; k < childCount; k++)
        {
            uint child = first + rows.childOrder[orderStart + k];
            if ((rows.rowFlags[child] & FlagIgnores) != 0)
                continue;
            float2 sz = rows.requested[child];
            uint col = count % columns;
            if (col == 0) colW.x = max(colW.x, sz.x);
            else if (col == 1) colW.y = max(colW.y, sz.x);
            else if (col == 2) colW.z = max(colW.z, sz.x);
            else colW.w = max(colW.w, sz.x);
            line = max(line, sz.y);
            if (++count % columns == 0)
            {
                height += line;
                line = 0;
            }
        }
        uint lines = (count + columns - 1) / columns, used = min(columns, count);
        float width = (used > 0 ? colW.x : 0) + (used > 1 ? colW.y : 0) + (used > 2 ? colW.z : 0) + (used > 3 ? colW.w : 0);
        if (count % columns != 0)
            height += line;
        if (used > 1)
            width += grid.spacing * (used - 1);
        if (lines > 1)
            height += grid.rowSpacing * (lines - 1);
        return float2(width, height);
    }

    for (uint k = 0; k < childCount; k++)
    {
        uint child = first + rows.childOrder[orderStart + k];
        if ((rows.rowFlags[child] & FlagIgnores) != 0)
            continue;
        line = max(line, rows.requested[child].y);
        if (++count % columns == 0)
        {
            height += line;
            line = 0;
        }
    }

    uint lines = (count + columns - 1) / columns, used = min(columns, count);
    float width = 0;
    for (uint c = 0; c < used; c++)
        width += columnWidthGlobal(rows, first, orderStart, childCount, columns, c);
    if (count % columns != 0)
        height += line;
    if (used > 1)
        width += grid.spacing * (used - 1);
    if (lines > 1)
        height += grid.rowSpacing * (lines - 1);
    return float2(width, height);
}

public void arrangeGridLarge(LayoutRows rows, World above, Container grid, Rectangle parentBox, Scroll scroll, bool hasScroll, uint first, uint orderStart, uint childCount)
{
    uint columns = columnsOf(grid);
    float4 colW = float4(0, 0, 0, 0);
    bool fastCols = columns <= MaxFastGridCols;
    float2 extent;
    if (fastCols)
    {
        uint count = 0;
        float height = 0, line = 0;
        for (uint k = 0; k < childCount; k++)
        {
            uint child = first + rows.childOrder[orderStart + k];
            if ((rows.rowFlags[child] & FlagIgnores) != 0)
                continue;
            float2 sz = rows.requested[child];
            uint col = count % columns;
            if (col == 0) colW.x = max(colW.x, sz.x);
            else if (col == 1) colW.y = max(colW.y, sz.x);
            else if (col == 2) colW.z = max(colW.z, sz.x);
            else colW.w = max(colW.w, sz.x);
            line = max(line, sz.y);
            if (++count % columns == 0)
            {
                height += line;
                line = 0;
            }
        }
        uint lines = (count + columns - 1) / columns, used = min(columns, count);
        float width = (used > 0 ? colW.x : 0) + (used > 1 ? colW.y : 0) + (used > 2 ? colW.z : 0) + (used > 3 ? colW.w : 0);
        if (count % columns != 0)
            height += line;
        if (used > 1)
            width += grid.spacing * (used - 1);
        if (lines > 1)
            height += grid.rowSpacing * (lines - 1);
        extent = float2(width, height);
    }
    else
    {
        extent = gridSizeGlobal(rows, grid, first, orderStart, childCount);
    }

    float2 size = parentBox.size();
    float left = grid.main == AlignStart ? -size.x * 0.5 + grid.padding
        : grid.main == AlignEnd ? size.x * 0.5 - grid.padding - extent.x : -extent.x * 0.5;
    float top = grid.cross == AlignStart ? -size.y * 0.5 + grid.padding
        : grid.cross == AlignEnd ? size.y * 0.5 - grid.padding - extent.y : -extent.y * 0.5;

    uint index = 0;
    float y = top, height = 0, x = left;
    for (uint k = 0; k < childCount; k++)
    {
        uint child = first + rows.childOrder[orderStart + k];
        uint cf = rows.rowFlags[child];
        if ((cf & FlagIgnores) != 0)
        {
            placeOwnLarge(rows, above, parentBox, scroll, hasScroll, k, child, cf);
            continue;
        }

        uint column = index++ % columns;
        if (column == 0)
        {
            y += height + (index > 1 ? grid.rowSpacing : 0);
            height = lineHeightGlobal(rows, first, orderStart, childCount, k, columns);
            x = left;
        }

        float width = fastCols
            ? (column == 0 ? colW.x : column == 1 ? colW.y : column == 2 ? colW.z : colW.w)
            : columnWidthGlobal(rows, first, orderStart, childCount, columns, column);
        placeLarge(rows, above, parentBox, scroll, hasScroll, k, child, cf, centred(rows.requested[child]), float2(x + width * 0.5, y + height * 0.5));
        x += width + grid.spacing;
    }
}

public struct Kid
{
    public uint row;
    public uint flags;
    public uint takes;
    public float2 size;
    public float2 list;
    public float grow;
    public float most;

    public float grown(Container stack, float each)
    {
        float along = stack.along(size);
        if (grow <= 0 || each <= 0)
            return along;
        along += each * grow;
        return most > 0 ? min(along, most) : along;
    }

    public float room(Container stack, float along) { return stack.along(roomFor(list, stack.size(along, stack.across(size)), stack)); }
};

public Kid emptyKid()
{
    Kid kid;
    kid.row = 0; kid.flags = 0; kid.takes = 0;
    kid.size = float2(0, 0); kid.list = float2(0, 0);
    kid.grow = 0; kid.most = 0;
    return kid;
}

public Kid readKidLarge(LayoutRows rows, Container stack, float2 inside, uint row)
{
    Kid kid = emptyKid();
    kid.row = row;
    uint cf = rows.rowFlags[row];
    kid.flags = cf;
    if ((cf & FlagIgnores) != 0)
        return kid;
    kid.takes = 1;

    float2 size = rows.requested[row];
    if (stack.cross == AlignStretch || (cf & FlagFlexStretches) != 0)
        size = stack.size(stack.along(size), stack.across(inside));
    if ((cf & (FlagFlexClamped | FlagFlexGrows)) != 0)
    {
        Flex flex = rows.flexes[row];
        size = flex.clamp(size);
        kid.most = stack.along(flex.max);
        if (flex.grow > 0 && !(kid.most > 0 && stack.along(size) >= kid.most))
            kid.grow = flex.grow;
    }
    else if ((cf & FlagHasFlex) != 0)
    {
        size = max(size, float2(0, 0));
    }

    kid.size = size;
    if ((cf & FlagHasDropdown) != 0)
        kid.list = rows.dropdownLists[row];
    return kid;
}

/// Threads a whole-GPU layout pass runs (fitLevel, placeTops, arrangeLevel): every warp of them shares a level's
/// parents. A stack runs those [Pass(64, groups: 256)].
public static const uint SpreadThreads = 16384;

/// One fitting parent (levelParents entry `at`) sized from its children, by the warp that holds it.
void fitParent(LayoutRows rows, uint at, uint lane, uint waveSize)
{
    LevelParent lp = rows.levelParents[at];
    uint4 e = lp.range;
    uint row = e.x;
    uint rf = rows.rowFlags[row];
    if ((rf & FlagFits) == 0)
        return;

    uint first = e.y, orderStart = e.z, childCount = e.w & 0xFFFFFu;
    Container container = unpackContainer(lp.container);

    float2 content;
    if (container.isGrid())
    {
        if (lane != 0)
            return;
        container = rows.containers[row];
        content = gridSizeGlobal(rows, container, first, orderStart, childCount);
    }
    else if (childCount == 1)
    {
        if (lane != 0)
            return;
        uint child = first + rows.childOrder[orderStart];
        uint cf = rows.rowFlags[child];
        float2 room = float2(0, 0);
        if ((cf & FlagIgnores) == 0)
        {
            room = rows.requested[child];
            if ((cf & FlagHasDropdown) != 0)
                room = roomFor(rows.dropdownLists[child], room, container);
        }
        content = room;
    }
    else
    {
        uint count = 0;
        float along = 0, across = 0;
        for (uint base = 0; base < childCount; base += waveSize)
        {
            uint k = base + lane;
            bool active = k < childCount;
            uint child = active ? (first + rows.childOrder[orderStart + k]) : 0;
            uint cf = active ? rows.rowFlags[child] : 0;
            bool takes = active && (cf & FlagIgnores) == 0;
            float2 room = float2(0, 0);
            if (takes)
            {
                room = rows.requested[child];
                if ((cf & FlagHasDropdown) != 0)
                    room = roomFor(rows.dropdownLists[child], room, container);
            }
            along += WaveActiveSum(takes ? container.along(room) : 0.0);
            across = max(across, WaveActiveMax(takes ? container.across(room) : 0.0));
            count += WaveActiveCountBits(takes);
        }
        if (lane != 0)
            return;
        if (count > 1)
            along += container.spacing * (count - 1);
        content = container.size(along, across);
    }

    float2 size = fitted(container, rows.requested[row], content);
    if ((rf & FlagFlexClamped) != 0)
        size = rows.flexes[row].clamp(size);
    else if ((rf & FlagHasFlex) != 0)
        size = max(size, float2(0, 0));
    rows.requested[row] = size;
}

/// One top row (no parent): its layout settled and its World worked out in one step.
public void placeTop(LayoutRows rows, uint at)
{
    World identityWorld = World();
    uint row = rows.levelParents[at].range.x;
    uint f = rows.rowFlags[row];
    Rectangle box = (f & FlagFits) != 0 ? centred(rows.requested[row]) : rows.boxes[row];
    settleAndPlaceLarge(rows, identityWorld, row, f, box, keptEdgesLarge(rows, row, f, rows.positions[row], box));
}

/// One parent's children (levelParents entry `at`) arranged, composed and placed, by the warp that holds it.
void arrangeParent(LayoutRows rows, uint at, uint lane, uint waveSize)
{
    uint row = rows.levelParents[at].range.x;
    LaidWorld pw = rows.worlds[row];
    World above;
    above.place = Affine(pw.basis, pw.originFade.xy);
    above.fade = pw.originFade.z;
    above.cut = Cut();
    above.inner = Cut(pw.inner, asuint(pw.originFade.w) >> 2);
    arrangeWith(rows, at, lane, waveSize, rows.laidBoxes[row], above);
}

/// One parent's children (levelParents entry `at`) arranged in `parentBox` and placed under `above`, by the warp that
/// holds it.
public void arrangeWith(LayoutRows rows, uint at, uint lane, uint waveSize, Rectangle parentBox, World above)
{
    LevelParent lp = rows.levelParents[at];
    uint4 e = lp.range;
    uint row = e.x, first = e.y, orderStart = e.z, childCount = e.w & 0xFFFFFu;
    uint pf = rows.rowFlags[row];
    bool hasScroll = (pf & FlagHasScroll) != 0;
    Scroll scroll = hasScroll ? rows.scrolls[row] : (Scroll)0;

    if ((pf & FlagIsContainer) == 0)
    {
        for (uint k = lane; k < childCount; k += waveSize)
        {
            uint child = first + rows.childOrder[orderStart + k];
            placeOwnLarge(rows, above, parentBox, scroll, hasScroll, k, child, rows.rowFlags[child]);
        }
        return;
    }

    Container container = unpackContainer(lp.container);
    if (container.isGrid())
    {
        if (lane == 0)
            arrangeGridLarge(rows, above, rows.containers[row], parentBox, scroll, hasScroll, first, orderStart, childCount);
    }
    else if (childCount <= waveSize)
    {
        // Single-wave register-cached path: each child is read from global memory exactly once.
        float2 inside = parentBox.size() - container.padding * 2;
        bool active = lane < childCount;
        Kid kid = active ? readKidLarge(rows, container, inside, first + rows.childOrder[orderStart + lane]) : emptyKid();
        bool takes = active && kid.takes != 0;
        float baseAlong = container.along(kid.size);
        float baseRoom = takes ? kid.room(container, baseAlong) : 0.0;
        float along = baseAlong;
        float before = 0.0;

        if (childCount == 1)
        {
            if (lane == 0 && takes)
            {
                float spare = container.along(inside) - baseRoom;
                if (kid.grow > 0 && spare > 0.001)
                {
                    along += spare;
                    if (kid.most > 0)
                        along = min(along, kid.most);
                }
                float total = kid.room(container, along);
                before = start(container, parentBox, total);
            }
        }
        else if (!WaveActiveAnyTrue(kid.grow > 0))
        {
            float step = takes ? (baseRoom + container.spacing) : 0.0;
            float prefix = WavePrefixSum(step);
            if (container.main == AlignStart)
            {
                before = -container.along(parentBox.size()) * 0.5 + container.padding + prefix;
            }
            else
            {
                uint count = WaveActiveCountBits(takes);
                float total = count > 0 ? (WaveReadLaneAt(prefix + step, waveSize - 1) - container.spacing) : 0.0;
                before = start(container, parentBox, total) + prefix;
            }
        }
        else
        {
            uint count = WaveActiveCountBits(takes);
            float used = WaveActiveSum(baseRoom);
            float weights = WaveActiveSum(kid.grow);
            bool capped = WaveActiveAnyTrue(kid.grow > 0 && kid.most > 0);
            bool listed = WaveActiveAnyTrue(any(kid.list != 0));

            float gaps = count > 1 ? container.spacing * (count - 1) : 0;
            used += gaps;

            float spare = container.along(inside) - used, free = spare, each = 0;
            if (weights > 0 && spare > 0.001)
            {
                float left = weights;
                each = free / left;
                for (uint round = 0; capped && round < 64; round++)
                {
                    bool hit = kid.grow > 0 && kid.most > 0 && baseAlong + each * kid.grow >= kid.most;
                    float taken = WaveActiveSum(hit ? (kid.most - baseAlong) : 0.0);
                    float stopped = WaveActiveSum(hit ? kid.grow : 0.0);
                    free = spare - taken;
                    float rest = weights - stopped;
                    if (rest == left)
                        break;
                    left = rest;
                    if (left <= 0 || free <= 0.001)
                        break;
                    each = free / left;
                }

                if (left <= 0)
                    spare -= max(free, 0);
            }

            if (takes && kid.grow > 0 && each > 0)
            {
                along += each * kid.grow;
                if (kid.most > 0)
                    along = min(along, kid.most);
            }
            float room = takes ? kid.room(container, along) : 0.0;
            float total = used;
            if (each > 0)
            {
                total += spare;
                if (listed)
                    total = gaps + WaveActiveSum(room);
            }

            float step = takes ? (room + container.spacing) : 0.0;
            before = start(container, parentBox, total) + WavePrefixSum(step);
        }

        if (active)
        {
            if (!takes)
                placeOwnLarge(rows, above, parentBox, scroll, hasScroll, lane, kid.row, kid.flags);
            else
            {
                float2 size = container.size(along, container.across(kid.size));
                float2 atPos = container.size(before + along * 0.5, crossOffset(container, parentBox, container.across(size)));
                if (container.skew != 0 && !container.isHorizontal())
                    atPos.x -= tan(container.skew) * atPos.y;
                placeLarge(rows, above, parentBox, scroll, hasScroll, lane, kid.row, kid.flags, centred(size), atPos);
            }
        }
    }
    else
    {
        // Multi-wave path for wide containers (> 32 children).
        float2 inside = parentBox.size() - container.padding * 2;
        uint count = 0;
        float used = 0, weights = 0;
        bool capped = false, listed = false;
        for (uint base = 0; base < childCount; base += waveSize)
        {
            uint k = base + lane;
            bool active = k < childCount;
            Kid kid = active ? readKidLarge(rows, container, inside, first + rows.childOrder[orderStart + k]) : emptyKid();
            bool takes = active && kid.takes != 0;
            count += WaveActiveCountBits(takes);
            used += WaveActiveSum(takes ? kid.room(container, container.along(kid.size)) : 0.0);
            weights += WaveActiveSum(kid.grow);
            capped = capped || WaveActiveAnyTrue(kid.grow > 0 && kid.most > 0);
            listed = listed || WaveActiveAnyTrue(any(kid.list != 0));
        }

        float gaps = count > 1 ? container.spacing * (count - 1) : 0;
        used += gaps;

        float spare = container.along(inside) - used, free = spare, each = 0;
        if (weights > 0 && spare > 0.001)
        {
            float left = weights;
            each = free / left;
            for (uint round = 0; capped && round < 64; round++)
            {
                float taken = 0, stopped = 0;
                for (uint base = 0; base < childCount; base += waveSize)
                {
                    uint k = base + lane;
                    bool active = k < childCount;
                    Kid kid = active ? readKidLarge(rows, container, inside, first + rows.childOrder[orderStart + k]) : emptyKid();
                    bool hit = kid.grow > 0 && kid.most > 0 && container.along(kid.size) + each * kid.grow >= kid.most;
                    taken += WaveActiveSum(hit ? (kid.most - container.along(kid.size)) : 0.0);
                    stopped += WaveActiveSum(hit ? kid.grow : 0.0);
                }

                free = spare - taken;
                float rest = weights - stopped;
                if (rest == left)
                    break;
                left = rest;
                if (left <= 0 || free <= 0.001)
                    break;
                each = free / left;
            }

            if (left <= 0)
                spare -= max(free, 0);
        }

        float total = used;
        if (each > 0)
        {
            total += spare;
            if (listed)
            {
                total = gaps;
                for (uint base = 0; base < childCount; base += waveSize)
                {
                    uint k = base + lane;
                    bool active = k < childCount;
                    Kid kid = active ? readKidLarge(rows, container, inside, first + rows.childOrder[orderStart + k]) : emptyKid();
                    bool takes = active && kid.takes != 0;
                    total += WaveActiveSum(takes ? kid.room(container, kid.grown(container, each)) : 0.0);
                }
            }
        }

        float carry = start(container, parentBox, total);
        for (uint base = 0; base < childCount; base += waveSize)
        {
            uint k = base + lane;
            bool active = k < childCount;
            Kid kid = active ? readKidLarge(rows, container, inside, first + rows.childOrder[orderStart + k]) : emptyKid();
            bool takes = active && kid.takes != 0;
            float along = takes ? kid.grown(container, each) : 0.0;
            float room = takes ? kid.room(container, along) : 0.0;
            float step = takes ? (room + container.spacing) : 0.0;
            float before = carry + WavePrefixSum(step);
            carry += WaveActiveSum(step);
            if (active)
            {
                if (!takes)
                    placeOwnLarge(rows, above, parentBox, scroll, hasScroll, k, kid.row, kid.flags);
                else
                {
                    float2 size = container.size(along, container.across(kid.size));
                    float2 atPos = container.size(before + along * 0.5, crossOffset(container, parentBox, container.across(size)));
                    if (container.skew != 0 && !container.isHorizontal())
                        atPos.x -= tan(container.skew) * atPos.y;
                    placeLarge(rows, above, parentBox, scroll, hasScroll, k, kid.row, kid.flags, centred(size), atPos);
                }
            }
        }
    }
}

/// Every row laid out and placed from one group of LargeWalkers threads: a barrier a level, no dispatch between.
public void layOutRows(LayoutRows rows, uint thread, uint rowLevels, uint fitLevelsMask)
{
    uint lane = WaveGetLaneIndex();
    uint waveSize = WaveGetLaneCount();
    uint warp = thread / waveSize;
    uint warps = LargeWalkers / waveSize;

    // Bottom-up fit: deepest level first, skipping levels with no auto-sizing containers.
    for (uint level = rowLevels; level-- > 0;)
    {
        if (level < 31 && (fitLevelsMask & (1u << level)) == 0)
            continue;
        for (uint at = rows.levelStarts[level] + warp; at < rows.levelStarts[level + 1]; at += warps)
            fitParent(rows, at, lane, waveSize);
        AllMemoryBarrierWithGroupSync();
    }

    for (uint at = rows.levelStarts[rowLevels] + thread; at < rows.levelStarts[rowLevels + 1]; at += LargeWalkers)
        placeTop(rows, at);
    AllMemoryBarrierWithGroupSync();

    // Top-down: arrange + compose + place fused, a warp a parent.
    for (uint level = 0; level < rowLevels; level++)
    {
        for (uint at = rows.levelStarts[level] + warp; at < rows.levelStarts[level + 1]; at += warps)
            arrangeParent(rows, at, lane, waveSize);
        AllMemoryBarrierWithGroupSync();
    }
}

// ---- The whole GPU: a dispatch a level, every warp sharing its parents ---------------------------------------------
//
// For trees too big for one group: fitLevel for each level from the deepest up, placeTops, then arrangeLevel for
// each level from the top down. Each costs a dispatch (about 11k cycles), so a tree under about a thousand rows is
// quicker in layOutRows.

/// Every fitting parent at `level` sized from its children (none when `fitLevelsMask` says the level has none).
public void fitLevel(LayoutRows rows, uint thread, uint level, uint fitLevelsMask)
{
    if (level < 31 && (fitLevelsMask & (1u << level)) == 0)
        return;
    uint waveSize = WaveGetLaneCount();
    uint warps = SpreadThreads / waveSize;
    for (uint at = rows.levelStarts[level] + thread / waveSize; at < rows.levelStarts[level + 1]; at += warps)
        fitParent(rows, at, WaveGetLaneIndex(), waveSize);
}

/// Every top row settled, after the fit.
public void placeTops(LayoutRows rows, uint thread, uint rowLevels)
{
    for (uint at = rows.levelStarts[rowLevels] + thread; at < rows.levelStarts[rowLevels + 1]; at += SpreadThreads)
        placeTop(rows, at);
}

/// Every parent at `level` arranging and placing its children, after the level above.
public void arrangeLevel(LayoutRows rows, uint thread, uint level)
{
    uint waveSize = WaveGetLaneCount();
    uint warps = SpreadThreads / waveSize;
    for (uint at = rows.levelStarts[level] + thread / waveSize; at < rows.levelStarts[level + 1]; at += warps)
        arrangeParent(rows, at, WaveGetLaneIndex(), waveSize);
}

// ---- A group a branch: subtrees laid out side by side, a barrier a level -------------------------------------------
//
// For a tree whose rows split into many separate subtrees (branches), each small enough for one group: every branch
// is fitted by a group of its own, then the rest of the tree above them is fitted, placed and arranged (by level, as
// above), then every branch is arranged by its group. The branches run side by side across the GPU, so a deep tree
// costs a barrier a level, not a dispatch. A branch's parents come level by level in a run of `levelParents`, and
// `levelStarts[from + l]` says where its level `l` begins, `levelStarts[from + levels]` where the run ends. Every
// thread of the group calls, with the same `from` and `levels`.

/// Branch `from`'s parents sized from their children, deepest level first, by `walkers` threads (the whole group).
public void fitBranch(LayoutRows rows, uint thread, uint walkers, uint from, uint levels)
{
    uint lane = WaveGetLaneIndex();
    uint waveSize = WaveGetLaneCount();
    uint warps = walkers / waveSize;
    for (uint level = levels; level-- > 0;)
    {
        for (uint at = rows.levelStarts[from + level] + thread / waveSize; at < rows.levelStarts[from + level + 1]; at += warps)
            fitParent(rows, at, lane, waveSize);
        AllMemoryBarrierWithGroupSync();
    }
}

/// Branch `from`'s parents arranging and placing their children, top level first, once its top row is placed.
public void arrangeBranch(LayoutRows rows, uint thread, uint walkers, uint from, uint levels)
{
    uint lane = WaveGetLaneIndex();
    uint waveSize = WaveGetLaneCount();
    uint warps = walkers / waveSize;
    for (uint level = 0; level < levels; level++)
    {
        for (uint at = rows.levelStarts[from + level] + thread / waveSize; at < rows.levelStarts[from + level + 1]; at += warps)
            arrangeParent(rows, at, lane, waveSize);
        AllMemoryBarrierWithGroupSync();
    }
}

/// Fits branch `from`'s parents from deepest level up, on a single warp (no cross-warp barrier).
public void fitBranchWarp(LayoutRows rows, uint from, uint levels)
{
    uint lane = WaveGetLaneIndex();
    uint waveSize = WaveGetLaneCount();
    for (uint level = levels; level-- > 0;)
    {
        for (uint at = rows.levelStarts[from + level]; at < rows.levelStarts[from + level + 1]; at++)
            fitParent(rows, at, lane, waveSize);
        AllMemoryBarrier();
    }
}

/// Arranges branch `from`'s parents from top level down, on a single warp (no cross-warp barrier).
public void arrangeBranchWarp(LayoutRows rows, uint from, uint levels)
{
    uint lane = WaveGetLaneIndex();
    uint waveSize = WaveGetLaneCount();
    for (uint level = 0; level < levels; level++)
    {
        for (uint at = rows.levelStarts[from + level]; at < rows.levelStarts[from + level + 1]; at++)
            arrangeParent(rows, at, lane, waveSize);
        AllMemoryBarrier();
    }
}

// ---- Wide single parent: a whole workgroup (256 threads) cooperates on one parent -----------------------------------

groupshared float wideAlong[16];
groupshared float wideAcross[16];
groupshared uint wideCount[16];

/// Fits one wide non-grid parent (`at`) using a 256-thread workgroup (for roots with thousands of children).
public void fitWideParent(LayoutRows rows, uint at, uint thread)
{
    LevelParent lp = rows.levelParents[at];
    uint4 e = lp.range;
    uint row = e.x;
    uint rf = rows.rowFlags[row];
    if ((rf & FlagFits) == 0)
        return;

    uint first = e.y, orderStart = e.z, childCount = e.w & 0xFFFFFu;
    Container container = unpackContainer(lp.container);
    if (container.isGrid())
    {
        if (thread < WaveGetLaneCount())
            fitParent(rows, at, WaveGetLaneIndex(), WaveGetLaneCount());
        return;
    }

    uint waveSize = WaveGetLaneCount();
    uint lane = WaveGetLaneIndex();
    uint warp = thread / waveSize;
    uint warps = 256 / waveSize;

    uint count = 0;
    float along = 0, across = 0;
    for (uint k = thread; k < childCount; k += 256)
    {
        uint child = first + rows.childOrder[orderStart + k];
        uint cf = rows.rowFlags[child];
        if ((cf & FlagIgnores) != 0)
            continue;
        float2 room = rows.requested[child];
        if ((cf & FlagHasDropdown) != 0)
            room = roomFor(rows.dropdownLists[child], room, container);
        along += container.along(room);
        across = max(across, container.across(room));
        count++;
    }

    float wAlong = WaveActiveSum(along);
    float wAcross = WaveActiveMax(across);
    uint wCount = WaveActiveSum(count);
    if (lane == 0)
    {
        wideAlong[warp] = wAlong;
        wideAcross[warp] = wAcross;
        wideCount[warp] = wCount;
    }
    GroupMemoryBarrierWithGroupSync();

    if (thread == 0)
    {
        float totalAlong = 0, maxAcross = 0;
        uint totalCount = 0;
        for (uint w = 0; w < warps; w++)
        {
            totalAlong += wideAlong[w];
            maxAcross = max(maxAcross, wideAcross[w]);
            totalCount += wideCount[w];
        }
        if (totalCount > 1)
            totalAlong += container.spacing * (totalCount - 1);
        float2 size = fitted(container, rows.requested[row], container.size(totalAlong, maxAcross));
        if ((rf & FlagFlexClamped) != 0)
            size = rows.flexes[row].clamp(size);
        else if ((rf & FlagHasFlex) != 0)
            size = max(size, float2(0, 0));
        rows.requested[row] = size;
    }
}

/// Arranges one wide non-grid, non-flex parent (`at`) using a 256-thread workgroup (falls back to single warp if flex).
public void arrangeWideParent(LayoutRows rows, uint at, uint thread)
{
    LevelParent lp = rows.levelParents[at];
    uint4 e = lp.range;
    uint row = e.x, first = e.y, orderStart = e.z, childCount = e.w & 0xFFFFFu;
    uint pf = rows.rowFlags[row];
    Container container = unpackContainer(lp.container);
    if ((pf & FlagIsContainer) == 0 || container.isGrid())
    {
        if (thread < WaveGetLaneCount())
            arrangeParent(rows, at, WaveGetLaneIndex(), WaveGetLaneCount());
        return;
    }

    Rectangle parentBox = rows.laidBoxes[row];
    World above = rows.worlds[row].world();
    bool hasScroll = (pf & FlagHasScroll) != 0;
    Scroll scroll = hasScroll ? rows.scrolls[row] : (Scroll)0;
    float2 inside = parentBox.size() - container.padding * 2;

    uint waveSize = WaveGetLaneCount();
    uint lane = WaveGetLaneIndex();
    uint warp = thread / waveSize;
    uint warps = 256 / waveSize;

    // Pass 1: total used room and flex check across all 256 threads.
    uint count = 0;
    float used = 0, weights = 0;
    for (uint k = thread; k < childCount; k += 256)
    {
        Kid kid = readKidLarge(rows, container, inside, first + rows.childOrder[orderStart + k]);
        if (kid.takes != 0)
        {
            count++;
            used += kid.room(container, container.along(kid.size));
            weights += kid.grow;
        }
    }
    float wUsed = WaveActiveSum(used);
    float wWeights = WaveActiveSum(weights);
    uint wCount = WaveActiveSum(count);
    if (lane == 0)
    {
        wideAlong[warp] = wUsed;
        wideAcross[warp] = wWeights;
        wideCount[warp] = wCount;
    }
    GroupMemoryBarrierWithGroupSync();

    float totalUsed = 0, totalWeights = 0;
    uint totalCount = 0;
    for (uint w = 0; w < warps; w++)
    {
        totalUsed += wideAlong[w];
        totalWeights += wideAcross[w];
        totalCount += wideCount[w];
    }

    if (totalWeights > 0)
    {
        if (thread < waveSize)
            arrangeParent(rows, at, lane, waveSize);
        return;
    }

    float gaps = totalCount > 1 ? container.spacing * (totalCount - 1) : 0;
    float carry = start(container, parentBox, totalUsed + gaps);

    // Pass 2: 256-thread chunks with prefix sum across warps.
    for (uint base = 0; base < childCount; base += 256)
    {
        uint k = base + thread;
        bool active = k < childCount;
        Kid kid = active ? readKidLarge(rows, container, inside, first + rows.childOrder[orderStart + k]) : emptyKid();
        bool takes = active && kid.takes != 0;
        float along = takes ? container.along(kid.size) : 0.0;
        float room = takes ? kid.room(container, along) : 0.0;
        float step = takes ? (room + container.spacing) : 0.0;
        float lanePrefix = WavePrefixSum(step);
        float warpSum = WaveActiveSum(step);
        if (lane == 0)
            wideAlong[warp] = warpSum;
        GroupMemoryBarrierWithGroupSync();

        float warpPrefix = 0;
        for (uint w = 0; w < warp; w++)
            warpPrefix += wideAlong[w];
        float chunkSum = warpPrefix;
        for (uint w = warp; w < warps; w++)
            chunkSum += wideAlong[w];

        if (active)
        {
            if (!takes)
                placeOwnLarge(rows, above, parentBox, scroll, hasScroll, k, kid.row, kid.flags);
            else
            {
                float before = carry + warpPrefix + lanePrefix;
                float2 size = container.size(along, container.across(kid.size));
                float2 atPos = container.size(before + along * 0.5, crossOffset(container, parentBox, container.across(size)));
                if (container.skew != 0 && !container.isHorizontal())
                    atPos.x -= tan(container.skew) * atPos.y;
                placeLarge(rows, above, parentBox, scroll, hasScroll, k, kid.row, kid.flags, centred(size), atPos);
            }
        }
        carry += chunkSum;
        GroupMemoryBarrierWithGroupSync();
    }
}

// ---- Hit-testing -----------------------------------------------------------------------------------------------------

/// A point in a row's own space, and how far its box's 0..1 coordinates move a unit of the tree's x and y.
public struct Pointed
{
    public float2 local;
    public float2 perX;
    public float2 perY;
};

/// Point `p` (in the tree's space) as row space under `world`, for a box `size` big; far away when the row is flat.
public Pointed pointedAt(World world, float2 p, float2 size)
{
    Pointed o;
    size = max(size, float2(1e-6, 1e-6));
    if (all(world.place.basis == float4(1, 0, 0, 1)))
    {
        o.local = p - world.place.origin;
        o.perX = float2(1.0 / size.x, 0.0);
        o.perY = float2(0.0, 1.0 / size.y);
        return o;
    }
    float2 x = world.place.basis.xy, y = world.place.basis.zw;
    float det = x.x * y.y - x.y * y.x;
    if (abs(det) < 1e-12)
    {
        o.local = float2(1e30, 1e30);
        o.perX = float2(0, 0);
        o.perY = float2(0, 0);
        return o;
    }
    float invDet = 1.0 / det;
    float2 d = p - world.place.origin;
    o.local = float2(d.x * y.y - d.y * y.x, x.x * d.y - x.y * d.x) * invDet;
    o.perX = float2(y.y, -x.y) * (invDet / size);
    o.perY = float2(-y.x, x.x) * (invDet / size);
    return o;
}

/// Whether row `r`, as laid out, is under `p` (in the tree's space): shown, not cut away there, its box holding it.
public bool rowHolds(LayoutRows rows, uint r, float2 p)
{
    if ((rows.rowFlags[r] & FlagHidden) != 0)
        return false;
    World world = rows.worlds[r].world();
    Rectangle box = rows.laidBoxes[r];
    return world.cut.keeps(p) && box.holds(pointedAt(world, p, box.size()).local);
}

// ---- Passes and schedule for LayoutRows blocks -----------------------------------------------------------------------

public namespace layout
{
    /// Row `r`'s layout inputs packed into asked sizes and flags, a thread a row.
    [Pass(over: n)]
    public void prepAll(uint r, LayoutRows tree) => tree.prep(r);

    /// Every row laid out and placed from one group of 512 threads (LargeWalkers).
    [Pass(512, groups: 1)]
    public void walkAll(uint thread, LayoutRows tree) => tree.layOut(thread);

    /// Packs inputs and lays out every row of `tree`: `tree.run();`.
    [Schedule]
    public void run(LayoutRows tree)
    {
        tree.prepAll();
        tree.walkAll();
    }
}
