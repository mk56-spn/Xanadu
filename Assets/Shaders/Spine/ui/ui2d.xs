module ui.ui2d;
use engine.input;

// ── Constants & Flags ────────────────────────────────────────────────────────
public const uint UiNoParent     = 0xFFFFFFFFu;
public const uint UiMostTrees    = 64u;
public const uint UiMaxOutRows   = 8192u;
public const uint UiMostNodes   = 1u << 20;  // nodes ui2d orders: its rows and levelParents hold this many
public const uint UiMostLevels  = 512u;      // deepest a tree lays out
public const uint UiJumpRounds  = 9u;        // pointer jumping's rounds (ui2d_order_jump repeats 9): 2^9 = UiMostLevels
public const uint UiSpreadThreads = 4096u;   // threads placing the roots
public const uint UiBranchBuckets = 1024u;   // parent counts the branch sort tells apart; more go in the last

// ui2d_order.tally: parents at each depth, roots at UiMostLevels; each depth's fill cursor from UiTallyCursor, the
// same way; then these
public const uint UiTallyCursor   = UiMostLevels + 1u;
public const uint UiTallyRows     = 2u * UiMostLevels + 2u;
public const uint UiTallyLevels   = UiTallyRows + 1u;
public const uint UiTallyGrids    = UiTallyRows + 2u;
public const uint UiTallyChildren = UiTallyRows + 3u;
public const uint UiTallyBranchParents = UiTallyRows + 4u;
public const uint UiTallyBranchLevels  = UiTallyRows + 5u;
public const uint UiTallyBranches      = UiTallyRows + 6u;
public const uint UiTallyRoots         = UiTallyRows + 7u;
public const uint UiTallyWords    = UiTallyRows + 8u;

public const uint UiUncut        = 0u;
public const uint UiCutting      = 1u;
public const uint UiCutAway      = 2u;
public const uint UiCutHidden    = 3u;   // under a hidden node: cut away, and not laid out

// Container flags
public const uint UiVertical     = 0u;
public const uint UiIsContainer  = 1u;
public const uint UiHorizontal   = 2u;
public const uint UiGrids        = 4u;
public const uint UiAutoWidth    = 8u;
public const uint UiAutoHeight   = 16u;
public const uint UiKeepsTop     = 32u;
public const uint UiKeepsLeft    = 64u;

// Alignment
public const uint UiAlignStart   = 0u;
public const uint UiAlignCenter  = 1u;
public const uint UiAlignEnd     = 2u;
public const uint UiAlignStretch = 3u;

// Node flags
public const uint UiFlagIgnores       = 1u << 0;
public const uint UiFlagHasDropdown   = 1u << 1;
public const uint UiFlagHasFlex       = 1u << 2;
public const uint UiFlagFlexStretches = 1u << 3;
public const uint UiFlagFlexClamped   = 1u << 4;
public const uint UiFlagFlexGrows     = 1u << 5;
public const uint UiFlagIsContainer   = 1u << 6;
public const uint UiFlagFits          = 1u << 7;
public const uint UiFlagKeepsTop      = 1u << 8;
public const uint UiFlagKeepsLeft     = 1u << 9;
public const uint UiFlagHasScroll     = 1u << 10;
public const uint UiFlagHasAnchor     = 1u << 11;
public const uint UiFlagHasTransform  = 1u << 12;
public const uint UiFlagClips         = 1u << 13;
public const uint UiFlagHidden        = 1u << 14;
public const uint UiFlagTakesInput    = 1u << 15;
public const uint UiFlagDespawn       = 1u << 31;

// ── Geometry & Layout Math Types ─────────────────────────────────────────────
public struct UiRect {
    float2 min;
    float2 max;

    float2 centre() { return (min + max) * 0.5; }
    float2 size() { return max - min; }
    bool holds(float2 p) { return all(p >= min) && all(p < max); }
};

public struct UiAffine {
    float4 basis;
    float2 origin;

    float2 apply(float2 p) { return origin + basis.xy * p.x + basis.zw * p.y; }
    float2 turn(float2 v) { return basis.xy * v.x + basis.zw * v.y; }
    UiAffine then(UiAffine inner) {
        UiAffine o;
        o.basis = float4(turn(inner.basis.xy), turn(inner.basis.zw));
        o.origin = apply(inner.origin);
        return o;
    }
    float4 bounds(float4 r) {
        float2 p0 = apply(r.xy), p1 = apply(float2(r.z, r.y)), p2 = apply(r.zw), p3 = apply(float2(r.x, r.w));
        return float4(min(min(p0, p1), min(p2, p3)), max(max(p0, p1), max(p2, p3)));
    }
};

public struct UiCut {
    float4 rect;
    uint state;

    UiCut meet(float4 r) {
        if (state >= UiCutAway) return this;
        if (state == UiUncut) { UiCut c; c.rect = r; c.state = UiCutting; return c; }
        float4 m = float4(max(rect.xy, r.xy), min(rect.zw, r.zw));
        UiCut o;
        o.rect = m;
        o.state = (rect.x < r.z && r.x < rect.z && rect.y < r.w && r.y < rect.w) ? UiCutting : UiCutAway;
        return o;
    }
    bool keeps(float2 p) { return state == UiUncut || (state == UiCutting && all(p >= rect.xy) && all(p < rect.zw)); }
};

public struct UiWorld {
    UiAffine place;
    float fade;
    UiCut cut;
    UiCut inner;
};

public struct UiPointed {
    float2 local;
    float2 perX;
    float2 perY;
};

public struct UiPointerIn {
    float4 atAndPerX;
    float4 perYAndCut;
    float4 left;
};

public struct UiTreeMount {
    float4 basis;
    float4 origin;   // xy = mount origin, zw = pointer in tree space
    float4 tint;
    float4 clip;
    uint4 bases;     // first row, first entry, entries, first instance
    uint4 more;      // first piece, first run slot, drawn this frame, rows
    uint4 press;
};

public struct UiLevelParent {
    uint4 range;     // slot, entity id, its children's first slot, childCount (0 for a root that has none)
    float4 container;// its UiContainer packed (uiPackContainer), refreshed each frame by ui2d_gather
};

// ── GPU ECS Components & Tags ────────────────────────────────────────────────
public component Ui2D {
    float4 rect;
    float4 colour;
    float cornerRadius;
    uint flags;
}

public component UiClickEvent {
    uint entityId;
    uint button;
}

public component UiNode {
    float4 box;       // min.x, min.y, max.x, max.y
    float2 position;
    float turn;
    float opacity;
    uint owner;
    uint paintRank;   // its place in its tree's paint order: the pointer hits the highest it is over
    uint flags;
}

public component UiContainer {
    uint flags;
    uint main;
    uint cross;
    uint columns;
    float padding;
    float spacing;
    float rowSpacing;
    float skew;
}

public component UiFlex {
    float2 natural;
    float2 minSize;
    float2 maxSize;
    float grow;
    uint flags;
}

public component UiAnchor {
    float2 point;
    float2 pivot;
    float2 inset;
    uint flags;
    float pad;
}

public component UiScroll {
    float active;
    float offset;
}

public component UiPose {
    float4 basis;
    float4 origin;
    float4 offsetScale;
    float4 turnFade;
}

public component UiDropdown {
    float2 size;
}

public component UiLaid {
    float4 box;
    float2 position;
    float2 requested;
}

/// A node's place in the tree's order, worked out by ui2d_order when the tree changes: its depth + 1 (0 until worked
/// out), its slot and its children's run of slots, its branch (3b's unit of work) and its levelParents and
/// branchParents entries.
public component UiOrder {
    uint4 jump;       // pointer jumping's two slots: the node it reaches and how far up, read one round, written the next
    uint depth;
    uint childCount;
    uint childStart;
    uint branch;      // the node under a root this one hangs from (itself when it is that node); UiNoParent for a root
    uint parents;     // a branch's top node: the parents in its branch, at how many levels, from where in
    uint levels;      // ui2d_order.branchParents, its level starts from where in ui2d_order.branchStarts
    uint parentsAt;
    uint levelsAt;
    uint slot;        // its row in the layout's lists (UiRows); UiNoParent when it hangs under nothing
    uint levelAt;     // its levelParents entry, or UiNoParent
    uint branchAt;    // its branchParents entry, or UiNoParent
}

public component UiLaidWorld {
    float4 basis;
    float4 originFade;
    float4 cut;
    float4 inner;
}

public struct UiRowUpdate {
    uint entityId;
    uint parentId;    // its parent in the entity tree (UiNoParent: none), filed there by ui2d_ingest
    uint owner;
    uint index;       // its index among the parent's children
    uint flags;
    uint containerFlags;
    uint containerAlign;  // main | (cross << 8) | (columns << 16)
    uint flexFlags;
    uint paintRank;
    uint pad0;
    uint pad1;
    uint pad2;
    float4 box;
    float4 posTurnOpacity;   // pos.xy, turn, opacity
    float4 containerMetrics; // padding, spacing, rowSpacing, skew
    float4 flexNaturalMin;   // natural.xy, min.xy
    float4 flexMaxGrow;      // max.xy, grow, scrollOffset
    float4 anchorPtPivot;    // point.xy, pivot.xy
    float4 anchorInsetDrop;  // inset.xy, dropdown.xy
    float4 poseBasis;
    float4 poseOrigin;
    float4 tweenOffsetScale;
    float4 tweenTurnFade;
};

public tag UiHovered;
public tag UiPressed;
public tag UiTakesInput;
public tag UiHidden;

// ── CPU <-> GPU Bridge Channels ──────────────────────────────────────────────
inbox UiRowUpdate uiRows;
inbox UiTreeMount uiTrees;
inbox float4 uiPointer;

[Default(0)] uniform uint uiHitFrame;

outbox uint4 hits[64];
outbox UiPointerIn pointerIns[8192];
outbox float4 laidBoxes[8192];
outbox UiClickEvent uiClicks[64];

// ── Pure Layout Helpers ──────────────────────────────────────────────────────
UiAffine uiIdentityAffine() {
    UiAffine a; a.basis = float4(1.0, 0.0, 0.0, 1.0); a.origin = float2(0.0, 0.0); return a;
}
UiAffine uiSlid(float2 at) {
    UiAffine a; a.basis = float4(1.0, 0.0, 0.0, 1.0); a.origin = at; return a;
}
UiAffine uiTurned(float rad) {
    float c = cos(rad), s = sin(rad);
    UiAffine a; a.basis = float4(c, s, -s, c); a.origin = float2(0.0, 0.0); return a;
}
UiAffine uiTweenAround(float4 offsetScale, float4 turnFade, float2 pivot) {
    float c = cos(turnFade.x), s = sin(turnFade.x);
    float2 x = float2(c, s) * offsetScale.z;
    float2 y = float2(-s, c) * offsetScale.w;
    UiAffine a;
    a.basis = float4(x, y);
    a.origin = pivot + offsetScale.xy - (x * pivot.x + y * pivot.y);
    return a;
}
UiWorld uiIdentityWorld() {
    UiWorld w;
    w.place = uiIdentityAffine();
    w.fade = 1.0;
    w.cut.rect = float4(0.0, 0.0, 0.0, 0.0); w.cut.state = UiUncut;
    w.inner.rect = float4(0.0, 0.0, 0.0, 0.0); w.inner.state = UiUncut;
    return w;
}
UiLaidWorld uiPackWorld(UiWorld w) {
    UiLaidWorld lw;
    lw.basis = w.place.basis;
    lw.originFade = float4(w.place.origin, w.fade, asfloat(w.cut.state | (w.inner.state << 2)));
    lw.cut = w.cut.rect;
    lw.inner = w.inner.rect;
    return lw;
}
public UiWorld uiUnpackWorld(UiLaidWorld lw) {
    uint states = asuint(lw.originFade.w);
    UiWorld w;
    w.place.basis = lw.basis;
    w.place.origin = lw.originFade.xy;
    w.fade = lw.originFade.z;
    w.cut.rect = lw.cut; w.cut.state = states & 3u;
    w.inner.rect = lw.inner; w.inner.state = states >> 2;
    return w;
}

/// What the clipping nodes above a node leave of it, as its DrawRect's cut, on whole pixels.
public float4 uiDrawnCut(UiLaidWorld lw)
{
    UiCut cut = uiUnpackWorld(lw).cut;
    if (cut.state == UiUncut) return float4(-1e9, -1e9, 1e9, 1e9);
    if (cut.state != UiCutting) return float4(0.0, 0.0, 0.0, 0.0);
    return float4(floor(cut.rect.xy), ceil(cut.rect.zw));
}
float uiHeld(float v, float lo, float hi) {
    if (hi > 0.0 && v > hi) v = hi;
    return v < lo ? lo : v;
}
float2 uiClampFlex(UiFlex f, float2 sz) {
    return float2(uiHeld(sz.x, f.minSize.x, f.maxSize.x), uiHeld(sz.y, f.minSize.y, f.maxSize.y));
}
public float4 uiCentred(float2 sz) { return float4(-sz * 0.5, sz * 0.5); }
float2 uiBoxSize(float4 b) { return b.zw - b.xy; }
float2 uiBoxCentre(float4 b) { return (b.xy + b.zw) * 0.5; }
bool uiBoxHolds(float4 b, float2 p) { return all(p >= b.xy) && all(p < b.zw); }
float uiAlong(UiContainer c, float2 sz) { return (c.flags & UiHorizontal) != 0u ? sz.x : sz.y; }
float uiAcross(UiContainer c, float2 sz) { return (c.flags & UiHorizontal) != 0u ? sz.y : sz.x; }
float2 uiAxisSize(UiContainer c, float along, float across) {
    return (c.flags & UiHorizontal) != 0u ? float2(along, across) : float2(across, along);
}
float2 uiFitted(UiContainer c, float2 sz, float2 content) {
    content += c.padding * 2.0;
    return float2((c.flags & UiAutoWidth) != 0u ? content.x : sz.x, (c.flags & UiAutoHeight) != 0u ? content.y : sz.y);
}
float2 uiRoomForDropdown(float2 drop, float2 sz, UiContainer stack) {
    if (all(drop == float2(0.0, 0.0))) return sz;
    if ((stack.flags & UiHorizontal) != 0u) return float2(max(sz.x, drop.x), sz.y);
    return float2(sz.x, sz.y + drop.y + 4.0);
}
float2 uiAnchored(UiAnchor a, float4 own, float4 parentBox) {
    float2 sz = uiBoxSize(own);
    return parentBox.xy + uiBoxSize(parentBox) * a.point - sz * a.pivot + sz * 0.5 + a.inset;
}
float uiStackStart(UiContainer c, float4 box, float total) {
    float len = uiAlong(c, uiBoxSize(box));
    if (c.main == UiAlignStart) return -len * 0.5 + c.padding;
    if (c.main == UiAlignEnd) return len * 0.5 - c.padding - total;
    return -total * 0.5;
}
float uiCrossOffset(UiContainer c, float4 box, float childAcross) {
    float room = uiAcross(c, uiBoxSize(box)) - c.padding * 2.0;
    if (c.cross == UiAlignStart) return -room * 0.5 + childAcross * 0.5;
    if (c.cross == UiAlignEnd) return room * 0.5 - childAcross * 0.5;
    return 0.0;
}
UiPointed uiPointedAt(UiWorld world, float2 p, float2 sz) {
    UiPointed o;
    sz = max(sz, float2(1e-6, 1e-6));
    if (all(world.place.basis == float4(1.0, 0.0, 0.0, 1.0))) {
        o.local = p - world.place.origin;
        o.perX = float2(1.0 / sz.x, 0.0);
        o.perY = float2(0.0, 1.0 / sz.y);
        return o;
    }
    float2 x = world.place.basis.xy, y = world.place.basis.zw;
    float det = x.x * y.y - x.y * y.x;
    if (abs(det) < 1e-12) {
        o.local = float2(1e30, 1e30);
        o.perX = float2(0.0, 0.0);
        o.perY = float2(0.0, 0.0);
        return o;
    }
    float invDet = 1.0 / det;
    float2 d = p - world.place.origin;
    o.local = float2(d.x * y.y - d.y * y.x, x.x * d.y - x.y * d.x) * invDet;
    o.perX = float2(y.y, -x.y) * (invDet / sz);
    o.perY = float2(-y.x, x.x) * (invDet / sz);
    return o;
}

/// A fitted box kept at its given top or left edge: f is the row's gathered flags, which carry the keeps.
float2 uiKeptEdges(UiNode n, uint f, float2 at, float4 box) {
    if ((f & (UiFlagKeepsTop | UiFlagKeepsLeft)) == 0u) return at;
    if ((f & UiFlagKeepsTop) != 0u) at.y += n.box.y - box.y;
    if ((f & UiFlagKeepsLeft) != 0u) at.x += n.box.x - box.x;
    return at;
}

// ── Rows by slot ─────────────────────────────────────────────────────────────
// The layout runs on dense rows, as ui.layout's LayoutRows (the old Misc/ui_wall's towers way), not on components: a
// node's slot is its place in its parent's run (a root's after every run), so a parent's children sit side by side and
// the walk reads one load a field, never node table → archetype → column. ui2d_gather fills them each frame from the
// components; ui2d_settle writes the result back to UiLaid and UiLaidWorld. Only rare data (grids, flex, anchors,
// scroll, poses, a node that places itself) goes back to the component, through `id`.

struct UiRows {
    uint* id;              // the slot's entity id
    uint* flags;           // its UiNode.flags, with the Has* bits set from the components it has
    float2* requested;         // its size asked; a fitted parent's, fitted
    float4* box;           // laid: its box
    float2* at;            // laid: its position
    UiLaidWorld* world;    // laid: its world
};

UiRows uiRowsOf(uint* id, uint* flags, float2* requested, float4* box, float2* at, UiLaidWorld* world) {
    UiRows r;
    r.id = id; r.flags = flags; r.requested = requested; r.box = box; r.at = at; r.world = world;
    return r;
}

/// A container in a levelParents entry: flags, main, cross in x; padding, spacing, skew. A grid's columns and row
/// spacing are read from its UiContainer.
float4 uiPackContainer(UiContainer c) {
    return float4(asfloat((c.flags & 0xFFu) | ((c.main & 0xFFu) << 8) | ((c.cross & 0xFFu) << 16)), c.padding, c.spacing, c.skew);
}
UiContainer uiUnpackContainer(float4 p) {
    uint w = asuint(p.x);
    UiContainer c;
    c.flags = w & 0xFFu; c.main = (w >> 8) & 0xFFu; c.cross = (w >> 16) & 0xFFu; c.columns = 0u;
    c.padding = p.y; c.spacing = p.z; c.rowSpacing = 0.0; c.skew = p.w;
    return c;
}

const uint UiFlagHas = UiFlagHasDropdown | UiFlagHasFlex | UiFlagHasAnchor | UiFlagHasScroll | UiFlagHasTransform;
// What ui2d_gather works out from a row's container and flex, never taken from the CPU's flags.
const uint UiFlagShaped = UiFlagFlexStretches | UiFlagFlexClamped | UiFlagFlexGrows | UiFlagIsContainer | UiFlagFits
    | UiFlagKeepsTop | UiFlagKeepsLeft;
const uint UiFlagOut = UiFlagHidden | UiFlagIgnores;

void uiSettleAndPlace(UiRows rows, UiWorld above, uint s, uint f, float4 box, float2 at) {
    rows.box[s] = box;
    rows.at[s] = at;

    if ((f & (UiFlagHasTransform | UiFlagClips | UiFlagHidden)) == 0u) {
        UiLaidWorld lw;
        lw.basis = above.place.basis;
        lw.originFade = float4(above.place.apply(at), above.fade, asfloat(above.inner.state | (above.inner.state << 2)));
        lw.cut = above.inner.rect;
        lw.inner = above.inner.rect;
        rows.world[s] = lw;
        return;
    }

    UiWorld world;
    if ((f & UiFlagHasTransform) == 0u) {
        world.place.basis = above.place.basis;
        world.place.origin = above.place.apply(at);
        world.fade = above.fade;
    } else {
        uint id = rows.id[s];
        UiNode n = get<UiNode>(id);
        UiPose pose = get<UiPose>(id);
        UiAffine grp; grp.basis = pose.basis; grp.origin = pose.origin.xy;
        UiAffine tw = uiTweenAround(pose.offsetScale, pose.turnFade, uiBoxCentre(box));
        UiAffine localPlace = uiSlid(at).then(grp).then(uiTurned(n.turn)).then(tw);
        world.place = above.place.then(localPlace);
        world.fade = above.fade * (n.opacity * pose.turnFade.y);
    }
    world.cut = above.inner;
    world.inner = (f & UiFlagClips) != 0u ? world.cut.meet(world.place.bounds(box)) : world.cut;
    // A hidden node hides all under it.
    if ((f & UiFlagHidden) != 0u) world.inner.state = UiCutHidden;
    rows.world[s] = uiPackWorld(world);
}

void uiPlaceChild(UiRows rows, UiWorld above, float4 parentBox, UiScroll scroll, bool hasScroll, uint k, uint s, uint f, float4 own, float2 at) {
    if (k == 0u && hasScroll) {
        float room = uiBoxSize(parentBox).y;
        float height = uiBoxSize(own).y;
        at.y = -room * 0.5 + height * 0.5 - clamp(scroll.offset, 0.0, max(0.0, height - room));
    }
    uiSettleAndPlace(rows, above, s, f, own, at);
}

/// A child that places itself (hidden, ignoring layout, or under no container): its own box and position.
void uiPlaceOwn(UiRows rows, UiWorld above, float4 parentBox, UiScroll scroll, bool hasScroll, uint k, uint s, uint f) {
    uint id = rows.id[s];
    UiNode cn = get<UiNode>(id);
    float4 own = (f & UiFlagFits) != 0u ? uiCentred(rows.requested[s]) : cn.box;
    float2 at;
    if ((f & UiFlagHasAnchor) != 0u)
        at = uiAnchored(get<UiAnchor>(id), own, parentBox);
    else
        at = uiKeptEdges(cn, f, cn.position, own);
    uiPlaceChild(rows, above, parentBox, scroll, hasScroll, k, s, f, own, at);
}

/// A child's room along a stack: its size, with a dropdown's room when it has one.
float2 uiRoomOf(UiRows rows, uint s, uint f, UiContainer c) {
    float2 sz = rows.requested[s];
    if ((f & UiFlagHasDropdown) != 0u)
        sz = uiRoomForDropdown(get<UiDropdown>(rows.id[s]).size, sz, c);
    return sz;
}

/// Parent `s`'s fitted size from its content.
void uiFitInto(UiRows rows, uint s, uint pf, UiContainer c, float2 content) {
    float2 fittedSz = uiFitted(c, rows.requested[s], content);
    if ((pf & UiFlagHasFlex) != 0u)
        fittedSz = uiClampFlex(get<UiFlex>(rows.id[s]), fittedSz);
    rows.requested[s] = fittedSz;
}

/// A grid's content: its columns' widest and its rows' tallest.
float2 uiGridContent(UiRows rows, UiContainer c, uint start, uint count) {
    uint cols = max(c.columns, 1u);
    float totalW = 0.0, totalH = 0.0;
    uint gridRows = (count + cols - 1u) / cols;
    for (uint col = 0u; col < cols; col++) {
        float colW = 0.0;
        for (uint k = col; k < count; k += cols)
            if ((rows.flags[start + k] & UiFlagOut) == 0u) colW = max(colW, rows.requested[start + k].x);
        totalW += colW;
    }
    if (cols > 1u) totalW += c.spacing * float(cols - 1u);
    for (uint r = 0u; r < gridRows; r++) {
        float rowH = 0.0;
        for (uint col = 0u; col < cols && r * cols + col < count; col++)
            if ((rows.flags[start + r * cols + col] & UiFlagOut) == 0u) rowH = max(rowH, rows.requested[start + r * cols + col].y);
        totalH += rowH;
    }
    if (gridRows > 1u) totalH += c.rowSpacing * float(gridRows - 1u);
    return float2(totalW, totalH);
}

/// Fits parent `lp` to its children: a stack sums them along and takes the widest across, a grid its columns and rows.
void uiFitParent(UiRows rows, UiLevelParent lp) {
    uint s = lp.range.x, start = lp.range.z, count = lp.range.w;
    uint pf = rows.flags[s];
    if ((pf & UiFlagFits) == 0u) return;
    UiContainer c = uiUnpackContainer(lp.container);
    if ((c.flags & UiGrids) != 0u) {
        c = get<UiContainer>(rows.id[s]);
        uiFitInto(rows, s, pf, c, uiGridContent(rows, c, start, count));
        return;
    }
    float along = 0.0, across = 0.0;
    uint shown = 0u;
    for (uint k = 0u; k < count; k++) {
        uint f = rows.flags[start + k];
        if ((f & UiFlagOut) != 0u) continue;
        float2 sz = uiRoomOf(rows, start + k, f, c);
        along += uiAlong(c, sz);
        across = max(across, uiAcross(c, sz));
        shown++;
    }
    if (shown > 1u) along += c.spacing * float(shown - 1u);
    uiFitInto(rows, s, pf, c, uiAxisSize(c, along, across));
}

/// Places root `s` in its tree's own space.
void uiPlaceTop(UiRows rows, uint s) {
    uint f = rows.flags[s];
    UiNode n = get<UiNode>(rows.id[s]);
    float4 box = (f & UiFlagFits) != 0u ? uiCentred(rows.requested[s]) : n.box;
    uiSettleAndPlace(rows, uiIdentityWorld(), s, f, box, uiKeptEdges(n, f, n.position, box));
}

/// Parent `s`'s world, as its children are placed under it.
UiWorld uiAboveOf(UiRows rows, uint s) { return uiUnpackWorld(rows.world[s]); }

/// A grid's children, by one thread.
void uiArrangeGrid(UiRows rows, UiWorld above, float4 parentBox, UiScroll scroll, bool hasScroll, UiContainer c, uint start, uint count) {
    uint cols = max(c.columns, 1u);
    uint gridRows = (count + cols - 1u) / cols;
    float y = -uiBoxSize(parentBox).y * 0.5 + c.padding;
    for (uint r = 0u; r < gridRows; r++) {
        float rowH = 0.0;
        for (uint col = 0u; col < cols && r * cols + col < count; col++)
            if ((rows.flags[start + r * cols + col] & UiFlagOut) == 0u) rowH = max(rowH, rows.requested[start + r * cols + col].y);
        float x = -uiBoxSize(parentBox).x * 0.5 + c.padding;
        for (uint col = 0u; col < cols && r * cols + col < count; col++) {
            uint k = r * cols + col;
            uint f = rows.flags[start + k];
            float colW = 0.0;
            for (uint m = col; m < count; m += cols)
                if ((rows.flags[start + m] & UiFlagOut) == 0u) colW = max(colW, rows.requested[start + m].x);
            if ((f & UiFlagOut) != 0u) {
                uiPlaceOwn(rows, above, parentBox, scroll, hasScroll, k, start + k, f);
            } else {
                float2 sz = rows.requested[start + k];
                if (c.cross == UiAlignStretch || (f & UiFlagFlexStretches) != 0u)
                    sz = float2(colW, rowH);
                uiPlaceChild(rows, above, parentBox, scroll, hasScroll, k, start + k, f, uiCentred(sz), float2(x + colW * 0.5, y + rowH * 0.5));
            }
            x += colW + c.spacing;
        }
        y += rowH + c.rowSpacing;
    }
}

/// A stacked child's final size: stretched across when asked, grown along by `extra`, held by its flex.
float2 uiStackedSize(UiRows rows, uint s, uint f, UiContainer c, float2 inside, float extra) {
    float2 sz = rows.requested[s];
    float across = uiAcross(c, sz);
    if (c.cross == UiAlignStretch || (f & UiFlagFlexStretches) != 0u)
        across = uiAcross(c, inside);
    float2 finalSz = uiAxisSize(c, uiAlong(c, sz) + extra, across);
    if ((f & UiFlagHasFlex) != 0u)
        finalSz = uiClampFlex(get<UiFlex>(rows.id[s]), finalSz);
    return finalSz;
}

/// A stacked child placed with `before` its own start along.
void uiPlaceStacked(UiRows rows, UiWorld above, float4 parentBox, UiScroll scroll, bool hasScroll, UiContainer c, uint k, uint s, uint f, float2 finalSz, float before, uint vis) {
    float mainPos = before + uiAlong(c, finalSz) * 0.5;
    float crossPos = uiCrossOffset(c, parentBox, uiAcross(c, finalSz)) + c.skew * float(vis);
    float2 pos = (c.flags & UiHorizontal) != 0u ? float2(mainPos, crossPos) : float2(crossPos, mainPos);
    uiPlaceChild(rows, above, parentBox, scroll, hasScroll, k, s, f, uiCentred(finalSz), pos);
}

/// The children of a hidden parent from `first` on, `step` apart: marked hidden with the size they ask for, not placed.
void uiMarkHidden(UiRows rows, uint start, uint count, uint first, uint step) {
    UiLaidWorld lw = (UiLaidWorld)0;
    lw.originFade.w = asfloat(UiCutHidden | (UiCutHidden << 2));
    for (uint k = first; k < count; k += step) {
        rows.box[start + k] = uiCentred(rows.requested[start + k]);
        rows.at[start + k] = float2(0.0, 0.0);
        rows.world[start + k] = lw;
    }
}

/// Places parent `lp`'s children inside it, by one thread: stacked, in a grid, or each where it asks when it is no
/// container.
void uiArrangeParent(UiRows rows, UiLevelParent lp) {
    uint s = lp.range.x, start = lp.range.z, count = lp.range.w;
    uint pf = rows.flags[s];
    float4 parentBox = rows.box[s];
    UiWorld above = uiAboveOf(rows, s);
    if (above.inner.state == UiCutHidden) { uiMarkHidden(rows, start, count, 0u, 1u); return; }
    bool hasScroll = (pf & UiFlagHasScroll) != 0u;
    UiScroll scroll = hasScroll ? get<UiScroll>(rows.id[s]) : (UiScroll)0;

    if ((pf & UiFlagIsContainer) == 0u) {
        for (uint k = 0u; k < count; k++)
            uiPlaceOwn(rows, above, parentBox, scroll, hasScroll, k, start + k, rows.flags[start + k]);
        return;
    }
    UiContainer c = uiUnpackContainer(lp.container);
    if ((c.flags & UiGrids) != 0u) {
        uiArrangeGrid(rows, above, parentBox, scroll, hasScroll, get<UiContainer>(rows.id[s]), start, count);
        return;
    }
    float2 inside = max(uiBoxSize(parentBox) - c.padding * 2.0, float2(0.0, 0.0));
    float baseTotal = 0.0, totalGrow = 0.0;
    uint shown = 0u;
    for (uint k = 0u; k < count; k++) {
        uint f = rows.flags[start + k];
        if ((f & UiFlagOut) != 0u) continue;
        baseTotal += uiAlong(c, uiRoomOf(rows, start + k, f, c));
        if ((f & UiFlagFlexGrows) != 0u) totalGrow += get<UiFlex>(rows.id[start + k]).grow;
        shown++;
    }
    if (shown > 1u) baseTotal += c.spacing * float(shown - 1u);
    float leftover = max(uiAlong(c, inside) - baseTotal, 0.0);
    float cursor = uiStackStart(c, parentBox, baseTotal + (totalGrow > 0.0 ? leftover : 0.0));
    uint vis = 0u;
    for (uint k = 0u; k < count; k++) {
        uint f = rows.flags[start + k];
        if ((f & UiFlagOut) != 0u) {
            uiPlaceOwn(rows, above, parentBox, scroll, hasScroll, k, start + k, f);
            continue;
        }
        float extra = totalGrow > 0.0 && (f & UiFlagFlexGrows) != 0u ? leftover * (get<UiFlex>(rows.id[start + k]).grow / totalGrow) : 0.0;
        float2 finalSz = uiStackedSize(rows, start + k, f, c, inside, extra);
        uiPlaceStacked(rows, above, parentBox, scroll, hasScroll, c, k, start + k, f, finalSz, cursor, vis);
        cursor += uiAlong(c, finalSz) + c.spacing;
        vis++;
    }
}

/// Parent `lp` fitted by the warp that holds it: its lanes share the children, lane 0 writes the size. Every lane of
/// the warp calls with the same parent.
void uiFitParentWave(UiRows rows, UiLevelParent lp, uint lane, uint lanes) {
    uint s = lp.range.x, start = lp.range.z, count = lp.range.w;
    uint pf = rows.flags[s];
    if ((pf & UiFlagFits) == 0u) return;
    UiContainer c = uiUnpackContainer(lp.container);
    if ((c.flags & UiGrids) != 0u || count < 2u) {
        if (lane == 0u) uiFitParent(rows, lp);
        return;
    }
    float along = 0.0, across = 0.0;
    uint shown = 0u;
    for (uint base = 0u; base < count; base += lanes) {
        uint k = base + lane;
        uint f = k < count ? rows.flags[start + k] : UiFlagOut;
        bool takes = (f & UiFlagOut) == 0u;
        float2 sz = takes ? uiRoomOf(rows, start + k, f, c) : float2(0.0, 0.0);
        along += WaveActiveSum(uiAlong(c, sz));
        across = max(across, WaveActiveMax(uiAcross(c, sz)));
        shown += WaveActiveCountBits(takes);
    }
    if (lane != 0u) return;
    if (shown > 1u) along += c.spacing * float(shown - 1u);
    uiFitInto(rows, s, pf, c, uiAxisSize(c, along, across));
}

/// Parent `lp`'s children arranged by the warp that holds it: a stack's lanes place a child each, a prefix sum giving
/// each its place along, each child read once when the run fits the warp; a grid, a stack whose children grow, or a
/// parent that is no container, lane 0 alone.
void uiArrangeParentWave(UiRows rows, UiLevelParent lp, uint lane, uint lanes) {
    uint s = lp.range.x, start = lp.range.z, count = lp.range.w;
    uint pf = rows.flags[s];
    if ((asuint(rows.world[s].originFade.w) >> 2) == UiCutHidden) { uiMarkHidden(rows, start, count, lane, lanes); return; }
    UiContainer c = uiUnpackContainer(lp.container);
    if ((pf & UiFlagIsContainer) == 0u || count < 2u || (c.flags & UiGrids) != 0u) {
        if (lane == 0u) uiArrangeParent(rows, lp);
        return;
    }
    float4 parentBox = rows.box[s];
    UiWorld above = uiAboveOf(rows, s);
    bool hasScroll = (pf & UiFlagHasScroll) != 0u;
    UiScroll scroll = hasScroll ? get<UiScroll>(rows.id[s]) : (UiScroll)0;
    float2 inside = max(uiBoxSize(parentBox) - c.padding * 2.0, float2(0.0, 0.0));

    // The first chunk of children is read once and kept for placing.
    uint f0 = lane < count ? rows.flags[start + lane] : UiFlagOut;
    bool takes0 = (f0 & UiFlagOut) == 0u;
    float2 room0 = takes0 ? uiRoomOf(rows, start + lane, f0, c) : float2(0.0, 0.0);
    bool grows = WaveActiveAnyTrue(takes0 && (f0 & UiFlagFlexGrows) != 0u);
    float baseTotal = WaveActiveSum(uiAlong(c, room0));
    uint shown = WaveActiveCountBits(takes0);
    for (uint base = lanes; base < count; base += lanes) {
        uint k = base + lane;
        uint f = k < count ? rows.flags[start + k] : UiFlagOut;
        bool takes = (f & UiFlagOut) == 0u;
        grows = grows || WaveActiveAnyTrue(takes && (f & UiFlagFlexGrows) != 0u);
        baseTotal += WaveActiveSum(takes ? uiAlong(c, uiRoomOf(rows, start + k, f, c)) : 0.0);
        shown += WaveActiveCountBits(takes);
    }
    if (grows) {
        if (lane == 0u) uiArrangeParent(rows, lp);
        return;
    }
    if (shown > 1u) baseTotal += c.spacing * float(shown - 1u);
    float cursor = uiStackStart(c, parentBox, baseTotal);
    uint visBase = 0u;
    for (uint base = 0u; base < count; base += lanes) {
        uint k = base + lane;
        bool active = k < count;
        uint f = base == 0u ? f0 : (active ? rows.flags[start + k] : UiFlagOut);
        bool takes = (f & UiFlagOut) == 0u;
        float2 finalSz = takes ? uiStackedSize(rows, start + k, f, c, inside, 0.0) : float2(0.0, 0.0);
        float step = takes ? uiAlong(c, finalSz) + c.spacing : 0.0;
        float before = cursor + WavePrefixSum(step);
        uint vis = visBase + WavePrefixCountBits(takes);
        if (active && !takes)
            uiPlaceOwn(rows, above, parentBox, scroll, hasScroll, k, start + k, f);
        if (takes)
            uiPlaceStacked(rows, above, parentBox, scroll, hasScroll, c, k, start + k, f, finalSz, before, vis);
        cursor += WaveActiveSum(step);
        visBase += WaveActiveCountBits(takes);
    }
}

// ── Doll 1 Systems ───────────────────────────────────────────────────────────

// 1. Sparse CPU -> GPU entity delta ingest
system ui2d_ingest
    each i < uiRows.count
{
    UiRowUpdate r = uiRows[i];
    Entity e = entityOf(r.entityId);
    if ((r.flags & UiFlagDespawn) != 0u) {
        despawn e;
        return;
    }

    add UiNode(
        box: r.box,
        position: r.posTurnOpacity.xy,
        turn: r.posTurnOpacity.z,
        opacity: r.posTurnOpacity.w,
        owner: r.owner,
        paintRank: r.paintRank,
        flags: r.flags
    ) to e;
    if (r.parentId != UiNoParent) add child e to r.parentId at r.index;
    else if (!(parentOf(e) is none)) remove child e from parentOf(e);

    if ((r.containerFlags & UiIsContainer) != 0u) {
        add UiContainer(
            flags: r.containerFlags,
            main: r.containerAlign & 0xFFu,
            cross: (r.containerAlign >> 8) & 0xFFu,
            columns: r.containerAlign >> 16,
            padding: r.containerMetrics.x,
            spacing: r.containerMetrics.y,
            rowSpacing: r.containerMetrics.z,
            skew: r.containerMetrics.w
        ) to e;
    } else {
        remove UiContainer from e;
    }

    if ((r.flexFlags & 1u) != 0u) {
        add UiFlex(
            natural: r.flexNaturalMin.xy,
            minSize: r.flexNaturalMin.zw,
            maxSize: r.flexMaxGrow.xy,
            grow: r.flexMaxGrow.z,
            flags: r.flexFlags
        ) to e;
    } else {
        remove UiFlex from e;
    }

    if ((r.flags & UiFlagHasAnchor) != 0u) {
        add UiAnchor(
            point: r.anchorPtPivot.xy,
            pivot: r.anchorPtPivot.zw,
            inset: r.anchorInsetDrop.xy,
            flags: 1u,
            pad: 0.0
        ) to e;
    } else {
        remove UiAnchor from e;
    }

    if ((r.flags & UiFlagHasScroll) != 0u) {
        add UiScroll(active: 1.0, offset: r.flexMaxGrow.w) to e;
    } else {
        remove UiScroll from e;
    }

    if ((r.flags & UiFlagHasTransform) != 0u) {
        add UiPose(
            basis: r.poseBasis,
            origin: r.poseOrigin,
            offsetScale: r.tweenOffsetScale,
            turnFade: r.tweenTurnFade
        ) to e;
    } else {
        remove UiPose from e;
    }

    if ((r.flags & UiFlagHasDropdown) != 0u) {
        add UiDropdown(size: r.anchorInsetDrop.zw) to e;
    } else {
        remove UiDropdown from e;
    }

    if ((r.flags & UiFlagTakesInput) != 0u) { add UiTakesInput to e; } else { remove UiTakesInput from e; }
    if ((r.flags & UiFlagHidden) != 0u) { add UiHidden to e; } else { remove UiHidden from e; }
}

// 2. Each node: its UiOrder when it has none, and its part of the tree's signature: how many nodes and two sums over
//    (id, parent, index) in the entity tree (spine.md §9.4e). ui2d_order compares the signature with the last one and works the order out again only when
//    it moved, as the old Misc/ui_wall kept its order [Cached].
uint uiHash(uint a, uint b, uint c)
{
    uint h = a * 0x9E3779B1u ^ (b + 0x7F4A7C15u) * 0x85EBCA77u ^ (c + 0x165667B1u) * 0xC2B2AE3Du;
    h ^= h >> 15u; h *= 0x2C1B3C6Du; h ^= h >> 12u; h *= 0x297A2D39u; h ^= h >> 15u;
    return h;
}

/// One word into a row's layout sign: two running hashes, each word stirred into both.
void uiSign(inout uint2 h, uint v) {
    h.x = (h.x ^ v) * 0x01000193u;
    h.y = (h.y + v) * 0x9E3779B1u;
    h.y ^= h.y >> 15u;
}
void uiSign4(inout uint2 h, float4 v) { uiSign(h, asuint(v.x)); uiSign(h, asuint(v.y)); uiSign(h, asuint(v.z)); uiSign(h, asuint(v.w)); }

system ui2d_prep
    after ui2d_ingest
    each entity e (in UiNode n)
{
    list uint sign[4];      // nodes, two hashes summed; this frame's, zeroed by ui2d_order once read

    if (!has<UiOrder>(e)) {
        UiOrder fresh = (UiOrder)0;
        fresh.slot = UiNoParent;
        fresh.levelAt = UiNoParent;
        fresh.branchAt = UiNoParent;
        set<UiOrder>(e, fresh);
    }
    uint parent = parentOf(e).id, index = childIndex(e);
    uint count = WaveActiveCountBits(true);
    uint h = WaveActiveSum(uiHash(e.id, parent, index));
    uint g = WaveActiveSum(uiHash(index ^ 0x5bd1e995u, e.id, parent));
    if (WaveIsFirstLane()) {
        uint prev;
        InterlockedAdd(sign[0], count, prev);
        InterlockedAdd(sign[1], h, prev);
        InterlockedAdd(sign[2], g, prev);
    }
}

// 2b. The layout's order, worked out on the GPU from the entity tree (spine.md §9.4e), so a tree spawned on the GPU
//     lays out like one mirrored from the CPU, which files its nodes in the same tree: parents by depth
//     (levelStarts[d]..[d + 1]), the roots after them (levelStarts[levels]..[levels + 1]), each node a slot: a
//     parent's children side by side in the tree's order, the roots after every run (rowId gives the slot's node). Each pass walks the UiNode query's rows, not the
//     id range; a node's own part of the order sits in its UiOrder. A branch is the subtree under one child of a root:
//     its parents are filed level by level in a run of branchParents (its level l from branchStarts[levelsAt + l]),
//     and the branches sorted, most parents first, in sortedBranches, so a warp can lay out each one (3b). Only when
//     the signature moved (stats[6]); otherwise last frame's order stands.
system ui2d_order
    after ui2d_prep
    once
{
    list uint rowId[UiMostNodes];               // the rows the layout reads, by slot (UiRows)
    list uint rowFlags[UiMostNodes];
    list float2 rowRequested[UiMostNodes];
    list float4 rowBox[UiMostNodes];
    list float2 rowAt[UiMostNodes];
    list UiLaidWorld rowWorld[UiMostNodes];
    list UiLevelParent levelParents[UiMostNodes];
    list uint levelStarts[UiMostLevels + 2u];
    list uint stats[8];                // rows (highest node id + 1), parents, levels, grids, roots with children, branches, rebuilt
    list uint tally[UiTallyWords];     // parents at each depth and roots, each depth's fill cursor, then UiTally*
    list UiLevelParent branchParents[UiMostNodes];
    list uint branchStarts[2u * UiMostNodes];   // each branch's level starts, then its end; counts until filed
    list uint branchFill[2u * UiMostNodes];
    list uint2 sortedBranches[UiMostNodes];     // levelsAt, levels
    list uint branchBuckets[UiBranchBuckets];   // branches by parent count; then where each count's run starts
    list uint signed[4];                        // the signature the order was worked out for
    list uint laid[2];                          // the last frame's layout sign (ui2d_gather's), which layout runs off

    for (uint w = 0u; w < 2u; w++) {
        laid[w] = ui2d_gather.sign[w];
        ui2d_gather.sign[w] = 0u;
    }
    for (uint i = 0u; i < UiMostTrees; i++)
        hits[i] = uint4(0u, UiNoParent, 0u, uiHitFrame);
    bool moved = false;
    for (uint w = 0u; w < 3u; w++) {
        moved = moved || ui2d_prep.sign[w] != signed[w];
        signed[w] = ui2d_prep.sign[w];
        ui2d_prep.sign[w] = 0u;
    }
    stats[6] = moved ? 1u : 0u;
    if (!moved) return;
    for (uint k = 0u; k < UiTallyWords; k++) tally[k] = 0u;
    for (uint b = 0u; b < UiBranchBuckets; b++) branchBuckets[b] = 0u;
}

// A node's depth and branch, by pointer jumping: each node starts pointing at its tree parent (or at itself, when its
// parent is a root or no node), and every round it takes the pointer of the node it points at, doubling how far it reaches,
// until every node points at the top of its branch (the node under a root) and knows how far up that is. Two slots,
// read one round and written the next, so no thread reads a pair half written. A node whose parent is no node (stale
// or wrong id) tops a branch of its own that hangs under nothing: it takes a slot after the runs, as a root does, but
// is neither placed nor a root.
system ui2d_order_depth
    after ui2d_order
    when ui2d_order.stats[6] != 0u
    each entity e (in UiNode n) with UiOrder
{
    uint p = parentOf(e).id;
    bool root = p == UiNoParent;
    bool top = !root && (!has<UiNode>(p) || parentOf(p) is none);
    UiOrder o = (UiOrder)0;
    o.jump = root || top ? uint4(e.id, 0u, e.id, 0u) : uint4(p, 1u, p, 1u);
    o.depth = root ? 1u : 0u;
    o.slot = UiNoParent;
    o.levelAt = UiNoParent;
    o.branchAt = UiNoParent;
    *at<UiOrder>(e) = o;
}

system ui2d_order_jump
    after ui2d_order_depth
    repeat r < 9
    when ui2d_order.stats[6] != 0u
    each entity e (in UiOrder o) with UiNode
{
    if (o.depth == 1u) return;
    uint2 mine = (r & 1u) == 0u ? o.jump.xy : o.jump.zw;
    uint2 next = mine;
    if (mine.x != e.id) {
        uint4 there = at<UiOrder>(mine.x)->jump;
        uint2 theirs = (r & 1u) == 0u ? there.xy : there.zw;
        next = uint2(theirs.x, mine.y + theirs.y);
    }
    if ((r & 1u) == 0u) at<UiOrder>(e)->jump.zw = next;
    else at<UiOrder>(e)->jump.xy = next;
}

// Depth and branch from the jumps, and each node counted into its parent's children.
system ui2d_order_count
    after ui2d_order_jump
    when ui2d_order.stats[6] != 0u
    each entity e (in UiOrder o) with UiNode
{
    uint2 got = (UiJumpRounds & 1u) == 0u ? o.jump.xy : o.jump.zw;
    uint depth = o.depth == 1u ? 1u : min(got.y + 2u, UiMostLevels);
    UiOrder* own = at<UiOrder>(e);
    own->depth = depth;
    own->branch = depth == 1u ? UiNoParent : got.x;
    uint prev;
    InterlockedMax(ui2d_order.tally[UiTallyRows], e.id + 1u, prev);
    if (has<UiContainer>(e) && (at<UiContainer>(e)->flags & UiGrids) != 0u)
        InterlockedOr(ui2d_order.tally[UiTallyGrids], 1u, prev);
    uint p = parentOf(e).id;
    if (depth > 1u && has<UiNode>(p))
        InterlockedAdd(at<UiOrder>(p)->childCount, 1u, prev);
}

// Each parent's run of slots, the parents and roots at each depth, and each branch's parents and levels.
system ui2d_order_runs
    after ui2d_order_count
    when ui2d_order.stats[6] != 0u
    each entity e (in UiOrder o) with UiNode
{
    uint prev;
    if (o.childCount > 0u) {
        InterlockedAdd(ui2d_order.tally[o.depth - 1u], 1u, prev);
        InterlockedMax(ui2d_order.tally[UiTallyLevels], o.depth, prev);
        uint s;
        InterlockedAdd(ui2d_order.tally[UiTallyChildren], o.childCount, s);
        at<UiOrder>(e)->childStart = s;
        if (o.depth >= 2u) {
            InterlockedAdd(at<UiOrder>(o.branch)->parents, 1u, prev);
            InterlockedMax(at<UiOrder>(o.branch)->levels, o.depth - 1u, prev);
        }
    }
    if (o.depth == 1u) InterlockedAdd(ui2d_order.tally[UiMostLevels], 1u, prev);
}

// Where each depth's parents start, and the roots after them.
system ui2d_order_levels
    after ui2d_order_runs
    when ui2d_order.stats[6] != 0u
    once
{
    uint levels = ui2d_order.tally[UiTallyLevels];
    uint run = 0u;
    for (uint l = 0u; l < levels; l++) {
        ui2d_order.levelStarts[l] = run;
        ui2d_order.tally[UiTallyCursor + l] = run;
        run += ui2d_order.tally[l];
    }
    ui2d_order.levelStarts[levels] = run;
    ui2d_order.tally[UiTallyCursor + UiMostLevels] = run;
    ui2d_order.levelStarts[levels + 1u] = run + ui2d_order.tally[UiMostLevels];
    ui2d_order.stats[0] = ui2d_order.tally[UiTallyRows];
    ui2d_order.stats[1] = run;
    ui2d_order.stats[2] = levels;
    ui2d_order.stats[3] = ui2d_order.tally[UiTallyGrids];
    ui2d_order.stats[4] = levels > 0u ? ui2d_order.tally[0] : 0u;
}

// Each branch's room: its parents' run in branchParents and its level starts in branchStarts (counted from 0 here),
// and its count into the buckets the sort reads.
system ui2d_order_branches
    after ui2d_order_levels
    when ui2d_order.stats[6] != 0u
    each entity e (in UiOrder o) with UiNode
{
    if (o.depth != 2u || o.parents == 0u) return;
    uint s, f, prev;
    InterlockedAdd(ui2d_order.tally[UiTallyBranchParents], o.parents, s);
    InterlockedAdd(ui2d_order.tally[UiTallyBranchLevels], o.levels + 1u, f);
    InterlockedAdd(ui2d_order.tally[UiTallyBranches], 1u, prev);
    InterlockedAdd(ui2d_order.branchBuckets[min(o.parents, UiBranchBuckets - 1u)], 1u, prev);
    UiOrder* own = at<UiOrder>(e);
    own->parentsAt = s;
    own->levelsAt = f;
    if (f + o.levels + 1u > 2u * UiMostNodes) return;
    for (uint l = 0u; l <= o.levels; l++) ui2d_order.branchStarts[f + l] = 0u;
}

// Roots (and nodes hanging under nothing) their slots after every run; each branch parent counted into its level.
system ui2d_order_place
    after ui2d_order_branches
    when ui2d_order.stats[6] != 0u
    each entity e (in UiOrder o) with UiNode
{
    uint slot;
    if (o.childCount > 0u && o.depth >= 2u) {
        uint at = at<UiOrder>(o.branch)->levelsAt + o.depth - 2u;
        if (at < 2u * UiMostNodes) InterlockedAdd(ui2d_order.branchStarts[at], 1u, slot);
    }
    if (o.depth == 1u || !has<UiNode>(parentOf(e).id)) {
        InterlockedAdd(ui2d_order.tally[UiTallyRoots], 1u, slot);
        uint s = ui2d_order.tally[UiTallyChildren] + slot;
        if (s < UiMostNodes) {
            at<UiOrder>(e)->slot = s;
            ui2d_order.rowId[s] = e.id;
        }
    }
}

// Each child's slot in its parent's run: its index in the entity tree, when every child of the parent is a node (as a
// mirrored or ui2d-built tree's are); otherwise the nodes among the siblings before it. A branch's level counts become
// where each level starts.
system ui2d_order_rank
    after ui2d_order_place
    when ui2d_order.stats[6] != 0u
    each entity e (in UiOrder o) with UiNode
{
    if (o.depth == 2u && o.parents > 0u && o.levelsAt + o.levels + 1u <= 2u * UiMostNodes) {
        uint run = o.parentsAt;
        for (uint l = 0u; l < o.levels; l++) {
            uint c = ui2d_order.branchStarts[o.levelsAt + l];
            ui2d_order.branchStarts[o.levelsAt + l] = run;
            ui2d_order.branchFill[o.levelsAt + l] = run;
            run += c;
        }
        ui2d_order.branchStarts[o.levelsAt + o.levels] = run;
    }

    uint up = parentOf(e).id;
    if (o.depth <= 1u || !has<UiNode>(up)) return;
    UiOrder* p = at<UiOrder>(up);
    uint n = p->childCount;
    uint s = p->childStart;
    if (s + n > UiMostNodes) return;
    uint before = childIndex(e);
    if (childCount(up) != n) {
        uint k = before;
        before = 0u;
        for (uint j = 0u; j < k; j++) before += has<UiNode>(childAt(up, j)) ? 1u : 0u;
    }
    at<UiOrder>(e)->slot = s + before;
    ui2d_order.rowId[s + before] = e.id;
}

// Where each parent count's branches start in sortedBranches, most parents first.
system ui2d_order_buckets
    after ui2d_order_rank
    when ui2d_order.stats[6] != 0u
    once
{
    uint pos = 0u;
    for (uint b = UiBranchBuckets; b-- > 0u;) {
        uint c = ui2d_order.branchBuckets[b];
        ui2d_order.branchBuckets[b] = pos;
        pos += c;
    }
    ui2d_order.stats[5] = min(ui2d_order.tally[UiTallyBranches], UiMostNodes);
}

// Parents into their depth's run of levelParents and roots after them; each branch parent into its level of its
// branch's run, and each branch into its place in sortedBranches. A node keeps where its entries are, so ui2d_gather
// can refresh their containers.
system ui2d_order_file
    after ui2d_order_buckets
    when ui2d_order.stats[6] != 0u
    each entity e (in UiOrder o) with UiNode
{
    if (o.slot >= UiMostNodes) return;
    UiOrder* own = at<UiOrder>(e);
    UiLevelParent lp;
    lp.range = uint4(o.slot, e.id, o.childCount > 0u ? o.childStart : 0u, o.childCount);
    lp.container = float4(0.0, 0.0, 0.0, 0.0);
    uint slot;
    if (o.childCount > 0u) {
        InterlockedAdd(ui2d_order.tally[UiTallyCursor + o.depth - 1u], 1u, slot);
        if (slot < UiMostNodes) { ui2d_order.levelParents[slot] = lp; own->levelAt = slot; }
        if (o.depth >= 2u) {
            uint at = at<UiOrder>(o.branch)->levelsAt + o.depth - 2u;
            if (at < 2u * UiMostNodes) {
                InterlockedAdd(ui2d_order.branchFill[at], 1u, slot);
                if (slot < UiMostNodes) { ui2d_order.branchParents[slot] = lp; own->branchAt = slot; }
            }
        }
    }
    if (o.depth == 1u) {
        InterlockedAdd(ui2d_order.tally[UiTallyCursor + UiMostLevels], 1u, slot);
        if (slot < UiMostNodes) ui2d_order.levelParents[slot] = lp;
    }
    if (o.depth == 2u && o.parents > 0u) {
        InterlockedAdd(ui2d_order.branchBuckets[min(o.parents, UiBranchBuckets - 1u)], 1u, slot);
        if (slot < UiMostNodes) ui2d_order.sortedBranches[slot] = uint2(o.levelsAt, o.levels);
    }
}

// 2c. Every frame: each node's flags and asked size into its slot, and each parent's container into its entries (old
//     Misc/ui_wall's prepWall).
system ui2d_gather
    after ui2d_order_file
    each entity e (in UiNode n, in UiOrder o)
{
    list uint sign[2];      // everything layout reads, summed over the rows; zeroed by ui2d_order once read

    if (o.slot >= UiMostNodes) return;
    uint2 h = uint2(0x811C9DC5u, e.id);
    uiSign4(h, n.box);
    uiSign4(h, float4(n.position, n.turn, n.opacity));
    uiSign(h, n.flags);
    uint f = n.flags & ~(UiFlagHas | UiFlagShaped);
    if (has<UiDropdown>(e)) f |= UiFlagHasDropdown;
    if (has<UiAnchor>(e)) f |= UiFlagHasAnchor;
    if (has<UiScroll>(e)) f |= UiFlagHasScroll;
    if (has<UiPose>(e)) f |= UiFlagHasTransform;
    if (has<UiContainer>(e)) {
        uint cf = get<UiContainer>(e.id).flags;
        f |= UiFlagIsContainer;
        if ((cf & (UiAutoWidth | UiAutoHeight)) != 0u) f |= UiFlagFits;
        if ((cf & UiKeepsTop) != 0u) f |= UiFlagKeepsTop;
        if ((cf & UiKeepsLeft) != 0u) f |= UiFlagKeepsLeft;
    }
    float2 requested = uiBoxSize(n.box);
    if (has<UiFlex>(e)) {
        f |= UiFlagHasFlex;
        UiFlex fl = get<UiFlex>(e.id);
        if ((fl.flags & 2u) != 0u) f |= UiFlagFlexStretches;
        if (any(fl.minSize != float2(0.0, 0.0)) || any(fl.maxSize > float2(0.0, 0.0))) f |= UiFlagFlexClamped;
        if (fl.grow > 0.0) f |= UiFlagFlexGrows;
        float2 nat = float2(fl.natural.x > 0.0 ? fl.natural.x : requested.x, fl.natural.y > 0.0 ? fl.natural.y : requested.y);
        requested = uiClampFlex(fl, nat);
    }
    uiSign(h, f);
    uiSign4(h, float4(requested, 0.0, 0.0));
    if (has<UiContainer>(e)) {
        UiContainer c = get<UiContainer>(e.id);
        uiSign4(h, float4(asfloat(c.flags), asfloat(c.main), asfloat(c.cross), asfloat(c.columns)));
        uiSign4(h, float4(c.padding, c.spacing, c.rowSpacing, c.skew));
    }
    if (has<UiFlex>(e)) {
        UiFlex fl = get<UiFlex>(e.id);
        uiSign4(h, float4(fl.natural, fl.minSize));
        uiSign4(h, float4(fl.maxSize, fl.grow, asfloat(fl.flags)));
    }
    if (has<UiAnchor>(e)) {
        UiAnchor an = get<UiAnchor>(e.id);
        uiSign4(h, float4(an.point, an.pivot));
        uiSign4(h, float4(an.inset, asfloat(an.flags), an.pad));
    }
    if (has<UiScroll>(e)) uiSign4(h, float4(get<UiScroll>(e.id).offset, 0.0, 0.0, 0.0));
    if (has<UiDropdown>(e)) uiSign4(h, float4(get<UiDropdown>(e.id).size, 0.0, 0.0));
    if (has<UiPose>(e)) {
        UiPose pose = get<UiPose>(e.id);
        uiSign4(h, pose.basis);
        uiSign4(h, pose.origin);
        uiSign4(h, pose.offsetScale);
        uiSign4(h, pose.turnFade);
    }
    uint a = WaveActiveSum(uiHash(h.x, h.y, e.id));
    uint b = WaveActiveSum(uiHash(h.y ^ 0x5bd1e995u, e.id, h.x));
    if (WaveIsFirstLane()) {
        uint prev;
        InterlockedAdd(sign[0], a, prev);
        InterlockedAdd(sign[1], b, prev);
    }

    ui2d_order.rowFlags[o.slot] = f;
    ui2d_order.rowRequested[o.slot] = requested;
    if (o.levelAt == UiNoParent && o.branchAt == UiNoParent) return;
    float4 packed = has<UiContainer>(e) ? uiPackContainer(get<UiContainer>(e.id)) : float4(0.0, 0.0, 0.0, 0.0);
    if (o.levelAt != UiNoParent) ui2d_order.levelParents[o.levelAt].container = packed;
    if (o.branchAt != UiNoParent) ui2d_order.branchParents[o.branchAt].container = packed;
}

/// Children from which the fast path fits and arranges a parent with a warp rather than a thread.
const uint UiWideParent = 4u;

// 3. Layout runs only when the order was rebuilt or what it reads moved (ui2d_gather's sign against the last
//    frame's); else the last frame's layout stands.
// 3a. Fast single-workgroup path (<= 512 rows, <= 255 parents, < 31 levels, no grids)
system ui2d_layout_fast
    after ui2d_gather
    when ui2d_order.stats[0] > 0u && ui2d_order.stats[0] <= 512u && ui2d_order.stats[1] <= 255u && ui2d_order.stats[2] < 31u && ui2d_order.stats[3] == 0u
        && (ui2d_order.stats[6] != 0u || ui2d_gather.sign[0] != ui2d_order.laid[0] || ui2d_gather.sign[1] != ui2d_order.laid[1])
    groups 1 of 512
{
    UiRows rows = uiRowsOf(ui2d_order.rowId, ui2d_order.rowFlags, ui2d_order.rowRequested, ui2d_order.rowBox, ui2d_order.rowAt, ui2d_order.rowWorld);
    uint t = _gid.x;
    uint levels = ui2d_order.stats[2];
    // A parent with many children is the level's long pole walked by one thread: a warp shares those children.
    uint lanes = WaveGetLaneCount();
    uint lane = WaveGetLaneIndex();
    uint warp = t / lanes, warps = 512u / lanes;

    for (uint up = 0u; up < levels; up++) {
        uint lvl = levels - 1u - up;
        uint from = ui2d_order.levelStarts[lvl], to = ui2d_order.levelStarts[lvl + 1u];
        for (uint at = from + t; at < to; at += 512u)
            if (ui2d_order.levelParents[at].range.w < UiWideParent) uiFitParent(rows, ui2d_order.levelParents[at]);
        for (uint at = from + warp; at < to; at += warps)
            if (ui2d_order.levelParents[at].range.w >= UiWideParent) uiFitParentWave(rows, ui2d_order.levelParents[at], lane, lanes);
        AllMemoryBarrierWithGroupSync();
    }
    for (uint at = ui2d_order.levelStarts[levels] + t; at < ui2d_order.levelStarts[levels + 1u]; at += 512u)
        uiPlaceTop(rows, ui2d_order.levelParents[at].range.x);
    AllMemoryBarrierWithGroupSync();
    for (uint lvl = 0u; lvl < levels; lvl++) {
        uint from = ui2d_order.levelStarts[lvl], to = ui2d_order.levelStarts[lvl + 1u];
        for (uint at = from + t; at < to; at += 512u)
            if (ui2d_order.levelParents[at].range.w < UiWideParent) uiArrangeParent(rows, ui2d_order.levelParents[at]);
        for (uint at = from + warp; at < to; at += warps)
            if (ui2d_order.levelParents[at].range.w >= UiWideParent) uiArrangeParentWave(rows, ui2d_order.levelParents[at], lane, lanes);
        AllMemoryBarrierWithGroupSync();
    }
}

// 3b. The tower way (the old Misc/ui_wall's way 3), for big trees, deep trees or grids (> 512 rows, > 255 parents,
//     >= 31 levels, or grids): every branch (the subtree under a root's child) is fitted by a warp of its own, every
//     level of it with no group barrier, the busiest branches first (ui2d_order's sortedBranches), several warps a
//     group; then each root is fitted, placed and arranged by a group of its own; then every branch is arranged by its
//     warp. Depth costs barriers inside a warp, not dispatches.
system ui2d_fit_branches
    after ui2d_layout_fast
    when ui2d_order.stats[0] > 0u && (ui2d_order.stats[0] > 512u || ui2d_order.stats[1] > 255u || ui2d_order.stats[2] >= 31u || ui2d_order.stats[3] != 0u)
        && (ui2d_order.stats[6] != 0u || ui2d_gather.sign[0] != ui2d_order.laid[0] || ui2d_gather.sign[1] != ui2d_order.laid[1])
    groups min((ui2d_order.stats[5] + 3u) / 4u, 65535u) of 128
{
    UiRows rows = uiRowsOf(ui2d_order.rowId, ui2d_order.rowFlags, ui2d_order.rowRequested, ui2d_order.rowBox, ui2d_order.rowAt, ui2d_order.rowWorld);
    uint lanes = WaveGetLaneCount();
    uint lane = WaveGetLaneIndex();
    uint per = 128u / lanes;
    uint stride = min((ui2d_order.stats[5] + 3u) / 4u, 65535u) * per;
    for (uint b = _wg.x * per + _gid.x / lanes; b < ui2d_order.stats[5]; b += stride) {
        uint2 br = ui2d_order.sortedBranches[b];
        for (uint l = br.y; l-- > 0u;) {
            for (uint at = ui2d_order.branchStarts[br.x + l]; at < ui2d_order.branchStarts[br.x + l + 1u]; at++)
                uiFitParentWave(rows, ui2d_order.branchParents[at], lane, lanes);
            AllMemoryBarrier();
        }
    }
}

// Each root with children fitted by a group of 256: a stack's children summed across its warps.
system ui2d_fit_roots
    after ui2d_fit_branches
    when ui2d_order.stats[0] > 0u && (ui2d_order.stats[0] > 512u || ui2d_order.stats[1] > 255u || ui2d_order.stats[2] >= 31u || ui2d_order.stats[3] != 0u)
        && (ui2d_order.stats[6] != 0u || ui2d_gather.sign[0] != ui2d_order.laid[0] || ui2d_gather.sign[1] != ui2d_order.laid[1])
    groups ui2d_order.stats[4] of 256
{
    groupshared float rootAlong[8];
    groupshared float rootAcross[8];
    groupshared uint rootShown[8];

    UiRows rows = uiRowsOf(ui2d_order.rowId, ui2d_order.rowFlags, ui2d_order.rowRequested, ui2d_order.rowBox, ui2d_order.rowAt, ui2d_order.rowWorld);
    uint t = _gid.x;
    uint lanes = WaveGetLaneCount();
    uint warp = t / lanes;
    UiLevelParent lp = ui2d_order.levelParents[ui2d_order.levelStarts[0] + _wg.x];
    uint s = lp.range.x, start = lp.range.z, count = lp.range.w;
    uint pf = rows.flags[s];
    if ((pf & UiFlagFits) == 0u) return;
    UiContainer c = uiUnpackContainer(lp.container);
    if ((c.flags & UiGrids) != 0u) {
        if (t == 0u) uiFitParent(rows, lp);
        return;
    }
    float along = 0.0, across = 0.0;
    uint shown = 0u;
    for (uint k = t; k < count; k += 256u) {
        uint f = rows.flags[start + k];
        if ((f & UiFlagOut) != 0u) continue;
        float2 sz = uiRoomOf(rows, start + k, f, c);
        along += uiAlong(c, sz);
        across = max(across, uiAcross(c, sz));
        shown++;
    }
    along = WaveActiveSum(along);
    across = WaveActiveMax(across);
    shown = WaveActiveSum(shown);
    if (WaveGetLaneIndex() == 0u) { rootAlong[warp] = along; rootAcross[warp] = across; rootShown[warp] = shown; }
    GroupMemoryBarrierWithGroupSync();
    if (t != 0u) return;
    along = 0.0; across = 0.0; shown = 0u;
    for (uint w = 0u; w < 256u / lanes; w++) { along += rootAlong[w]; across = max(across, rootAcross[w]); shown += rootShown[w]; }
    if (shown > 1u) along += c.spacing * float(shown - 1u);
    uiFitInto(rows, s, pf, c, uiAxisSize(c, along, across));
}

system ui2d_place_tops
    after ui2d_fit_roots
    when ui2d_order.stats[0] > 0u && (ui2d_order.stats[0] > 512u || ui2d_order.stats[1] > 255u || ui2d_order.stats[2] >= 31u || ui2d_order.stats[3] != 0u)
        && (ui2d_order.stats[6] != 0u || ui2d_gather.sign[0] != ui2d_order.laid[0] || ui2d_gather.sign[1] != ui2d_order.laid[1])
    each i < 4096
{
    UiRows rows = uiRowsOf(ui2d_order.rowId, ui2d_order.rowFlags, ui2d_order.rowRequested, ui2d_order.rowBox, ui2d_order.rowAt, ui2d_order.rowWorld);
    uint levels = ui2d_order.stats[2];
    for (uint at = ui2d_order.levelStarts[levels] + i; at < ui2d_order.levelStarts[levels + 1u]; at += UiSpreadThreads)
        uiPlaceTop(rows, ui2d_order.levelParents[at].range.x);
}

// Each root with children arranged by a group of 256: a stack's children placed in chunks of 256, a prefix sum across
// the group giving each its place along; anything else by its first warp.
system ui2d_arrange_roots
    after ui2d_place_tops
    when ui2d_order.stats[0] > 0u && (ui2d_order.stats[0] > 512u || ui2d_order.stats[1] > 255u || ui2d_order.stats[2] >= 31u || ui2d_order.stats[3] != 0u)
        && (ui2d_order.stats[6] != 0u || ui2d_gather.sign[0] != ui2d_order.laid[0] || ui2d_gather.sign[1] != ui2d_order.laid[1])
    groups ui2d_order.stats[4] of 256
{
    groupshared float rootSum[8];
    groupshared float rootGrow[8];
    groupshared uint rootCount[8];

    UiRows rows = uiRowsOf(ui2d_order.rowId, ui2d_order.rowFlags, ui2d_order.rowRequested, ui2d_order.rowBox, ui2d_order.rowAt, ui2d_order.rowWorld);
    uint t = _gid.x;
    uint lanes = WaveGetLaneCount();
    uint lane = WaveGetLaneIndex();
    uint warp = t / lanes;
    uint warps = 256u / lanes;
    UiLevelParent lp = ui2d_order.levelParents[ui2d_order.levelStarts[0] + _wg.x];
    uint s = lp.range.x, start = lp.range.z, count = lp.range.w;
    uint pf = rows.flags[s];
    UiContainer c = uiUnpackContainer(lp.container);
    if ((pf & UiFlagIsContainer) == 0u || (c.flags & UiGrids) != 0u) {
        if (warp == 0u) uiArrangeParentWave(rows, lp, lane, lanes);
        return;
    }
    float4 parentBox = rows.box[s];
    UiWorld above = uiAboveOf(rows, s);
    bool hasScroll = (pf & UiFlagHasScroll) != 0u;
    UiScroll scroll = hasScroll ? get<UiScroll>(rows.id[s]) : (UiScroll)0;
    float2 inside = max(uiBoxSize(parentBox) - c.padding * 2.0, float2(0.0, 0.0));

    float used = 0.0;
    uint shown = 0u, grows = 0u;
    for (uint k = t; k < count; k += 256u) {
        uint f = rows.flags[start + k];
        if ((f & UiFlagOut) != 0u) continue;
        used += uiAlong(c, uiRoomOf(rows, start + k, f, c));
        if ((f & UiFlagFlexGrows) != 0u) grows = 1u;
        shown++;
    }
    used = WaveActiveSum(used);
    shown = WaveActiveSum(shown);
    grows = WaveActiveMax(grows);
    if (lane == 0u) { rootSum[warp] = used; rootGrow[warp] = float(grows); rootCount[warp] = shown; }
    GroupMemoryBarrierWithGroupSync();
    float baseTotal = 0.0, anyGrow = 0.0;
    uint totalShown = 0u;
    for (uint w = 0u; w < warps; w++) { baseTotal += rootSum[w]; anyGrow += rootGrow[w]; totalShown += rootCount[w]; }
    GroupMemoryBarrierWithGroupSync();
    if (anyGrow > 0.0) {
        if (t == 0u) uiArrangeParent(rows, lp);
        return;
    }
    if (totalShown > 1u) baseTotal += c.spacing * float(totalShown - 1u);
    float carry = uiStackStart(c, parentBox, baseTotal);
    uint visCarry = 0u;

    for (uint base = 0u; base < count; base += 256u) {
        uint k = base + t;
        bool active = k < count;
        uint f = active ? rows.flags[start + k] : UiFlagOut;
        bool takes = (f & UiFlagOut) == 0u;
        float2 finalSz = takes ? uiStackedSize(rows, start + k, f, c, inside, 0.0) : float2(0.0, 0.0);
        float step = takes ? uiAlong(c, finalSz) + c.spacing : 0.0;
        float lanePrefix = WavePrefixSum(step);
        uint laneVis = WavePrefixCountBits(takes);
        float warpSum = WaveActiveSum(step);
        uint warpVis = WaveActiveCountBits(takes);
        if (lane == 0u) { rootSum[warp] = warpSum; rootCount[warp] = warpVis; }
        GroupMemoryBarrierWithGroupSync();
        float warpPrefix = 0.0, chunk = 0.0;
        uint visPrefix = 0u, chunkVis = 0u;
        for (uint w = 0u; w < warps; w++) {
            if (w < warp) { warpPrefix += rootSum[w]; visPrefix += rootCount[w]; }
            chunk += rootSum[w];
            chunkVis += rootCount[w];
        }
        if (active && !takes)
            uiPlaceOwn(rows, above, parentBox, scroll, hasScroll, k, start + k, f);
        if (takes)
            uiPlaceStacked(rows, above, parentBox, scroll, hasScroll, c, k, start + k, f, finalSz,
                carry + warpPrefix + lanePrefix, visCarry + visPrefix + laneVis);
        carry += chunk;
        visCarry += chunkVis;
        GroupMemoryBarrierWithGroupSync();
    }
}

system ui2d_arrange_branches
    after ui2d_arrange_roots
    when ui2d_order.stats[0] > 0u && (ui2d_order.stats[0] > 512u || ui2d_order.stats[1] > 255u || ui2d_order.stats[2] >= 31u || ui2d_order.stats[3] != 0u)
        && (ui2d_order.stats[6] != 0u || ui2d_gather.sign[0] != ui2d_order.laid[0] || ui2d_gather.sign[1] != ui2d_order.laid[1])
    groups min((ui2d_order.stats[5] + 3u) / 4u, 65535u) of 128
{
    UiRows rows = uiRowsOf(ui2d_order.rowId, ui2d_order.rowFlags, ui2d_order.rowRequested, ui2d_order.rowBox, ui2d_order.rowAt, ui2d_order.rowWorld);
    uint lanes = WaveGetLaneCount();
    uint lane = WaveGetLaneIndex();
    uint per = 128u / lanes;
    uint stride = min((ui2d_order.stats[5] + 3u) / 4u, 65535u) * per;
    for (uint b = _wg.x * per + _gid.x / lanes; b < ui2d_order.stats[5]; b += stride) {
        uint2 br = ui2d_order.sortedBranches[b];
        for (uint l = 0u; l < br.y; l++) {
            for (uint at = ui2d_order.branchStarts[br.x + l]; at < ui2d_order.branchStarts[br.x + l + 1u]; at++)
                uiArrangeParentWave(rows, ui2d_order.branchParents[at], lane, lanes);
            AllMemoryBarrier();
        }
    }
}

// 3c. Each node's layout back into its UiLaid and UiLaidWorld (a node with no slot keeps its own box), then the
//     outboxes and the hit test.
public system ui2d_settle
    after ui2d_arrange_branches
    each entity e (in UiNode n, in UiOrder o)
{
    UiLaid l;
    UiLaidWorld lw;
    if (o.slot < UiMostNodes && ui2d_order.stats[0] > 0u) {
        l.box = ui2d_order.rowBox[o.slot];
        l.position = ui2d_order.rowAt[o.slot];
        // A frame layout skipped holds the gathered sizes, not the fitted: the last laid one stands.
        bool laidNow = (ui2d_order.stats[6] != 0u || ui2d_gather.sign[0] != ui2d_order.laid[0] || ui2d_gather.sign[1] != ui2d_order.laid[1]);
        l.requested = laidNow || !has<UiLaid>(e) ? ui2d_order.rowRequested[o.slot] : get<UiLaid>(e.id).requested;
        lw = ui2d_order.rowWorld[o.slot];
    } else {
        l.box = n.box;
        l.position = n.position;
        l.requested = uiBoxSize(n.box);
        lw = uiPackWorld(uiIdentityWorld());
    }
    set<UiLaid>(e, l);
    set<UiLaidWorld>(e, lw);

    // The outboxes hold the CPU's rows; a node spawned on the GPU (past them) is still hit-tested.
    bool sent = e.id < UiMaxOutRows;
    if (sent) laidBoxes[e.id] = l.box;
    if (n.owner >= UiMostTrees) return;
    if (!sent && (n.flags & UiFlagTakesInput) == 0u) {
        remove UiHovered from e;
        return;
    }

    // A world whose UI is spawned on the GPU has no CPU-mounted tree: tree 0 is the whole target, and the pointer comes
    // straight from the host's input inbox (engine.input), in target pixels.
    UiTreeMount tm;
    tm.basis = float4(1.0, 0.0, 0.0, 1.0);
    tm.origin = float4(0.0, 0.0, -1e9, -1e9);
    tm.tint = float4(1.0, 1.0, 1.0, 1.0);
    tm.clip = float4(0.0, 0.0, 1920.0, 1080.0);
    tm.bases = uint4(0u, 0u, 0u, 0u);
    tm.more = uint4(0u, 0u, 0u, 0u);
    tm.press = uint4(0u, 0u, 0u, 0u);
    if (uiTrees.count > 0u) {
        tm = uiTrees[n.owner];
    } else if (inputPointer.count > 0u) {
        tm.origin = float4(0.0, 0.0, inputPointer[0].at);
    }
    float2 p = tm.origin.zw;
    UiWorld w = uiUnpackWorld(lw);
    UiPointed at = uiPointedAt(w, p, uiBoxSize(l.box));
    UiPointerIn pin;
    pin.atAndPerX = float4((at.local - l.box.xy) / max(uiBoxSize(l.box), float2(1e-6, 1e-6)), at.perX);
    pin.perYAndCut = float4(at.perY, float(w.cut.state), (n.flags & UiFlagHidden) != 0u ? 1.0 : 0.0);
    pin.left = w.cut.rect;
    if (sent) pointerIns[e.id] = pin;

    bool inside = (n.flags & (UiFlagHidden | UiFlagTakesInput)) == UiFlagTakesInput
        && w.cut.keeps(p) && uiBoxHolds(l.box, at.local);
    if (inside) {
        add UiHovered to e;
        uint slot = e.id - tm.bases.x;
        uint bid = ((min(n.paintRank, 0xFFFEu) + 1u) << 16) | (slot & 0xFFFFu);
        uint prev;
        InterlockedMax(hits[n.owner].x, bid, prev);
    } else {
        remove UiHovered from e;
    }
}

// 4. Standalone Ui2D entities clamp non-negative extents and keep their Box in sync
system ui2d_layout
    after ui2d_settle
    each entity e (inout Ui2D u)
{
    u.rect.zw = max(u.rect.zw, float2(1.0, 1.0));
}
