module ui2d;

// ── Constants & Flags ────────────────────────────────────────────────────────
public const uint UiNoParent     = 0xFFFFFFFFu;
public const uint UiMostTrees    = 64u;
public const uint UiMaxOutRows   = 8192u;

public const uint UiUncut        = 0u;
public const uint UiCutting      = 1u;
public const uint UiCutAway      = 2u;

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
        if (state == UiCutAway) return this;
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
    uint4 range;     // entity id, unused, orderStart, childCount (0 for a root that has none)
    float4 container;// unused: layout reads the parent's UiContainer
};

// ── GPU ECS Components & Tags ────────────────────────────────────────────────
public component Ui2D {
    float4 rect;
    float4 colour;
    float cornerRadius;
    uint parentId;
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
    uint parentId;
    uint owner;
    uint rank;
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
    float2 asked;
}

public component UiLaidWorld {
    float4 basis;
    float4 originFade;
    float4 cut;
    float4 inner;
}

public struct UiRowUpdate {
    uint entityId;
    uint parentId;
    uint owner;
    uint rank;
    uint flags;
    uint containerFlags;
    uint containerAlign;  // main | (cross << 8) | (columns << 16)
    uint flexFlags;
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
UiWorld uiUnpackWorld(UiLaidWorld lw) {
    uint states = asuint(lw.originFade.w);
    UiWorld w;
    w.place.basis = lw.basis;
    w.place.origin = lw.originFade.xy;
    w.fade = lw.originFade.z;
    w.cut.rect = lw.cut; w.cut.state = states & 3u;
    w.inner.rect = lw.inner; w.inner.state = states >> 2;
    return w;
}
float uiHeld(float v, float lo, float hi) {
    if (hi > 0.0 && v > hi) v = hi;
    return v < lo ? lo : v;
}
float2 uiClampFlex(UiFlex f, float2 sz) {
    return float2(uiHeld(sz.x, f.minSize.x, f.maxSize.x), uiHeld(sz.y, f.minSize.y, f.maxSize.y));
}
float4 uiCentred(float2 sz) { return float4(-sz * 0.5, sz * 0.5); }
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

float2 uiKeptEdges(UiNode n, float2 at, float4 box) {
    if ((n.flags & (UiFlagKeepsTop | UiFlagKeepsLeft)) == 0u) return at;
    if ((n.flags & UiFlagKeepsTop) != 0u) at.y += n.box.y - box.y;
    if ((n.flags & UiFlagKeepsLeft) != 0u) at.x += n.box.x - box.x;
    return at;
}

void uiSettleAndPlace(UiWorld above, uint row, UiNode n, float4 box, float2 at) {
    UiLaid laid = _spineComp_UiLaid()[row];
    laid.box = box;
    laid.position = at;
    _spineComp_UiLaid()[row] = laid;
    Entity e = { row, 1u };
    _spineSetBit(e, _spineCompBit_UiLaid);

    if ((n.flags & (UiFlagHasTransform | UiFlagClips)) == 0u) {
        UiLaidWorld lw;
        lw.basis = above.place.basis;
        lw.originFade = float4(above.place.apply(at), above.fade, asfloat(above.inner.state | (above.inner.state << 2)));
        lw.cut = above.inner.rect;
        lw.inner = above.inner.rect;
        _spineComp_UiLaidWorld()[row] = lw;
        _spineSetBit(e, _spineCompBit_UiLaidWorld);
        return;
    }

    UiWorld world;
    if ((n.flags & UiFlagHasTransform) == 0u) {
        world.place.basis = above.place.basis;
        world.place.origin = above.place.apply(at);
        world.fade = above.fade;
    } else {
        UiPose pose = _spineComp_UiPose()[row];
        UiAffine grp; grp.basis = pose.basis; grp.origin = pose.origin.xy;
        UiAffine tw = uiTweenAround(pose.offsetScale, pose.turnFade, uiBoxCentre(box));
        UiAffine localPlace = uiSlid(at).then(grp).then(uiTurned(n.turn)).then(tw);
        world.place = above.place.then(localPlace);
        world.fade = above.fade * (n.opacity * pose.turnFade.y);
    }
    world.cut = above.inner;
    world.inner = (n.flags & UiFlagClips) != 0u ? world.cut.meet(world.place.bounds(box)) : world.cut;
    _spineComp_UiLaidWorld()[row] = uiPackWorld(world);
    _spineSetBit(e, _spineCompBit_UiLaidWorld);
}

void uiPlaceChild(UiWorld above, float4 parentBox, UiScroll scroll, bool hasScroll, uint k, uint child, UiNode cn, float4 own, float2 at) {
    if (k == 0u && hasScroll) {
        float room = uiBoxSize(parentBox).y;
        float height = uiBoxSize(own).y;
        at.y = -room * 0.5 + height * 0.5 - clamp(scroll.offset, 0.0, max(0.0, height - room));
    }
    uiSettleAndPlace(above, child, cn, own, at);
}

void uiPlaceOwn(UiWorld above, float4 parentBox, UiScroll scroll, bool hasScroll, uint k, uint child, UiNode cn) {
    UiLaid cl = _spineComp_UiLaid()[child];
    float4 own = (cn.flags & UiFlagFits) != 0u ? uiCentred(cl.asked) : cn.box;
    float2 at;
    if ((cn.flags & UiFlagHasAnchor) != 0u)
        at = uiAnchored(_spineComp_UiAnchor()[child], own, parentBox);
    else
        at = uiKeptEdges(cn, cn.position, own);
    uiPlaceChild(above, parentBox, scroll, hasScroll, k, child, cn, own, at);
}

// ── Doll 1 Systems ───────────────────────────────────────────────────────────

// 1. Sparse CPU -> GPU entity delta ingest (Docs/xslang/spine.md §8.1)
system ui2d_ingest
    each i < uiRows.count
{
    UiRowUpdate r = uiRows[i];
    if (r.entityId >= SPINE_ENTITIES) return;
    Entity e = { r.entityId, 1u };
    if ((r.flags & UiFlagDespawn) != 0u) {
        despawn e;
        return;
    }

    add UiNode(
        box: r.box,
        position: r.posTurnOpacity.xy,
        turn: r.posTurnOpacity.z,
        opacity: r.posTurnOpacity.w,
        parentId: r.parentId,
        owner: r.owner,
        rank: r.rank,
        flags: r.flags
    ) to e;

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

// 2. Prep initial asked sizes from UiNode + UiFlex
system ui2d_prep
    after ui2d_ingest
    each entity e (in UiNode n, out UiLaid laid)
{
    float2 asked = uiBoxSize(n.box);
    if (_spineHasBit(e, _spineCompBit_UiFlex)) {
        UiFlex fl = _spineComp_UiFlex()[e.id];
        float2 nat = float2(fl.natural.x > 0.0 ? fl.natural.x : asked.x, fl.natural.y > 0.0 ? fl.natural.y : asked.y);
        asked = uiClampFlex(fl, nat);
    }
    laid.box = n.box;
    laid.position = n.position;
    laid.asked = asked;
}

// 2b. The tree's order, worked out on the GPU from each node's parent and rank, so a tree spawned on the GPU lays out
//     like one mirrored from the CPU, which sends only the nodes: parents by depth (levelStarts[d]..[d + 1]), the
//     roots after them (levelStarts[levels]..[levels + 1]), each parent's children in rank order (childOrder).
system ui2d_order
    after ui2d_prep
    groups 1 of 1024
{
    list uint depthOf[65536];          // a node's depth + 1; 0 for an entity that is no node
    list uint childCount[65536];
    list uint childStart[65536];
    list uint childFill[65536];
    list uint childOrder[65536];
    list UiLevelParent levelParents[65536];
    list uint levelStarts[40];
    list uint stats[4];                // rows (highest node + 1), parents, levels, grids
    groupshared uint perLevel[33];     // parents at each depth; the roots at 32
    groupshared uint cursor[33];
    groupshared uint gRows;
    groupshared uint gLevels;
    groupshared uint gGrids;
    groupshared uint gChildren;

    uint t = _gid.x;
    uint end = min(_spineLiveEnd(), SPINE_ENTITIES);
    if (t < 33u) { perLevel[t] = 0u; cursor[t] = 0u; }
    if (t == 0u) { gRows = 0u; gLevels = 0u; gGrids = 0u; gChildren = 0u; }
    AllMemoryBarrierWithGroupSync();

    uint prev;
    for (uint id = t; id < end; id += 1024u) {
        childCount[id] = 0u;
        childFill[id] = 0u;
        Entity e = { id, 1u };
        if (!_spineHasBit(e, _spineCompBit_UiNode)) { depthOf[id] = 0u; continue; }
        uint d = 0u;
        uint p = _spineComp_UiNode()[id].parentId;
        while (p < SPINE_ENTITIES && d < 31u) { d++; p = _spineComp_UiNode()[p].parentId; }
        depthOf[id] = d + 1u;
        InterlockedMax(gRows, id + 1u, prev);
        if (_spineHasBit(e, _spineCompBit_UiContainer) && (_spineComp_UiContainer()[id].flags & UiGrids) != 0u)
            InterlockedOr(gGrids, 1u, prev);
    }
    AllMemoryBarrierWithGroupSync();

    for (uint id = t; id < end; id += 1024u) {
        // A parent that is no node (stale or wrong id) takes no children.
        if (depthOf[id] > 1u && depthOf[_spineComp_UiNode()[id].parentId] != 0u)
            InterlockedAdd(childCount[_spineComp_UiNode()[id].parentId], 1u, prev);
    }
    AllMemoryBarrierWithGroupSync();

    for (uint id = t; id < end; id += 1024u) {
        uint d = depthOf[id];
        if (d == 0u) continue;
        uint n = childCount[id];
        if (n > 0u) {
            InterlockedAdd(perLevel[d - 1u], 1u, prev);
            InterlockedMax(gLevels, d, prev);
            uint s;
            InterlockedAdd(gChildren, n, s);
            childStart[id] = s;
        }
        if (d == 1u) InterlockedAdd(perLevel[32u], 1u, prev);
    }
    AllMemoryBarrierWithGroupSync();

    if (t == 0u) {
        uint run = 0u;
        for (uint l = 0u; l < gLevels; l++) { levelStarts[l] = run; cursor[l] = run; run += perLevel[l]; }
        levelStarts[gLevels] = run;
        cursor[32u] = run;
        levelStarts[gLevels + 1u] = run + perLevel[32u];
        stats[0] = gRows;
        stats[1] = run;
        stats[2] = gLevels;
        stats[3] = gGrids;
    }
    AllMemoryBarrierWithGroupSync();

    for (uint id = t; id < end; id += 1024u) {
        uint d = depthOf[id];
        if (d == 0u) continue;
        uint n = childCount[id];
        UiLevelParent lp;
        lp.range = uint4(id, 0u, n > 0u ? childStart[id] : 0u, n);
        lp.container = float4(0.0, 0.0, 0.0, 0.0);
        uint slot;
        if (n > 0u) { InterlockedAdd(cursor[d - 1u], 1u, slot); levelParents[slot] = lp; }
        if (d == 1u) { InterlockedAdd(cursor[32u], 1u, slot); levelParents[slot] = lp; }
        if (d > 1u && depthOf[_spineComp_UiNode()[id].parentId] != 0u) {
            uint p = _spineComp_UiNode()[id].parentId;
            uint k;
            InterlockedAdd(childFill[p], 1u, k);
            childOrder[childStart[p] + k] = id;
        }
    }
    AllMemoryBarrierWithGroupSync();

    // Rank order inside each run: insertion sort, runs are short. Ties go by id, so the order holds frame to frame.
    for (uint id = t; id < end; id += 1024u) {
        uint n = childCount[id];
        if (depthOf[id] == 0u || n < 2u) continue;
        uint s = childStart[id];
        for (uint i = 1u; i < n; i++) {
            uint c = childOrder[s + i];
            uint rank = _spineComp_UiNode()[c].rank;
            uint j = i;
            while (j > 0u) {
                uint o = childOrder[s + j - 1u];
                uint orank = _spineComp_UiNode()[o].rank;
                if (orank < rank || (orank == rank && o < c)) break;
                childOrder[s + j] = o;
                j--;
            }
            childOrder[s + j] = c;
        }
    }
}

// 3a. Fast single-workgroup path (<= 512 rows, <= 255 parents, < 31 levels, no grids)
system ui2d_layout_fast
    after ui2d_order
    when ui2d_order.stats[0] > 0u && ui2d_order.stats[0] <= 512u && ui2d_order.stats[1] <= 255u && ui2d_order.stats[2] < 31u && ui2d_order.stats[3] == 0u
    groups 1 of 512
{
    uint t = _gid.x;
    uint levels = ui2d_order.stats[2];
    uint rows = ui2d_order.stats[0];
    if (t < UiMostTrees)
        hits[t] = uint4(0u, UiNoParent, 0u, uiHitFrame);
    GroupMemoryBarrierWithGroupSync();

    // Bottom-up fit across levels
    for (uint up = 0u; up < levels; up++) {
        uint lvl = levels - 1u - up;
        uint lo = ui2d_order.levelStarts[lvl];
        uint hi = ui2d_order.levelStarts[lvl + 1u];
        for (uint at = lo + t; at < hi; at += 512u) {
            UiLevelParent lp = ui2d_order.levelParents[at];
            uint row = lp.range.x;
            uint orderStart = lp.range.z;
            uint count = lp.range.w;
            UiNode pn = _spineComp_UiNode()[row];
            if ((pn.flags & UiFlagFits) == 0u) continue;
            UiContainer c = _spineComp_UiContainer()[row];
            float along = 0.0, across = 0.0;
            uint shown = 0u;
            for (uint k = 0u; k < count; k++) {
                uint child = ui2d_order.childOrder[orderStart + k];
                UiNode cn = _spineComp_UiNode()[child];
                if ((cn.flags & (UiFlagHidden | UiFlagIgnores)) != 0u) continue;
                float2 sz = _spineComp_UiLaid()[child].asked;
                if ((cn.flags & UiFlagHasDropdown) != 0u)
                    sz = uiRoomForDropdown(_spineComp_UiDropdown()[child].size, sz, c);
                along += uiAlong(c, sz);
                across = max(across, uiAcross(c, sz));
                shown++;
            }
            if (shown > 1u) along += c.spacing * float(shown - 1u);
            float2 fittedSz = uiFitted(c, _spineComp_UiLaid()[row].asked, uiAxisSize(c, along, across));
            if (_spineHasBit(Entity(row, 1u), _spineCompBit_UiFlex))
                fittedSz = uiClampFlex(_spineComp_UiFlex()[row], fittedSz);
            _spineComp_UiLaid()[row].asked = fittedSz;
        }
        GroupMemoryBarrierWithGroupSync();
    }

    // Place top rows
    uint topLo = ui2d_order.levelStarts[levels];
    uint topHi = ui2d_order.levelStarts[levels + 1u];
    for (uint at = topLo + t; at < topHi; at += 512u) {
        uint row = ui2d_order.levelParents[at].range.x;
        UiNode n = _spineComp_UiNode()[row];
        UiLaid l = _spineComp_UiLaid()[row];
        float4 box = (n.flags & UiFlagFits) != 0u ? uiCentred(l.asked) : n.box;
        float2 pos = uiKeptEdges(n, n.position, box);
        uiSettleAndPlace(uiIdentityWorld(), row, n, box, pos);
    }
    GroupMemoryBarrierWithGroupSync();

    // Top-down arrange
    for (uint lvl = 0u; lvl < levels; lvl++) {
        uint lo = ui2d_order.levelStarts[lvl];
        uint hi = ui2d_order.levelStarts[lvl + 1u];
        for (uint at = lo + t; at < hi; at += 512u) {
            UiLevelParent lp = ui2d_order.levelParents[at];
            uint row = lp.range.x;
            uint orderStart = lp.range.z;
            uint count = lp.range.w;
            UiNode pn = _spineComp_UiNode()[row];
            float4 parentBox = _spineComp_UiLaid()[row].box;
            UiWorld above = uiUnpackWorld(_spineComp_UiLaidWorld()[row]);
            bool hasScroll = (pn.flags & UiFlagHasScroll) != 0u;
            UiScroll scroll = hasScroll ? _spineComp_UiScroll()[row] : (UiScroll)0;

            if ((pn.flags & UiFlagIsContainer) == 0u) {
                for (uint k = 0u; k < count; k++) {
                    uint child = ui2d_order.childOrder[orderStart + k];
                    uiPlaceOwn(above, parentBox, scroll, hasScroll, k, child, _spineComp_UiNode()[child]);
                }
                continue;
            }

            UiContainer c = _spineComp_UiContainer()[row];
            float2 inside = max(uiBoxSize(parentBox) - c.padding * 2.0, float2(0.0, 0.0));
            float baseTotal = 0.0, totalGrow = 0.0;
            uint shown = 0u;
            for (uint k = 0u; k < count; k++) {
                uint child = ui2d_order.childOrder[orderStart + k];
                UiNode cn = _spineComp_UiNode()[child];
                if ((cn.flags & (UiFlagHidden | UiFlagIgnores)) != 0u) continue;
                float2 sz = _spineComp_UiLaid()[child].asked;
                if ((cn.flags & UiFlagHasDropdown) != 0u)
                    sz = uiRoomForDropdown(_spineComp_UiDropdown()[child].size, sz, c);
                baseTotal += uiAlong(c, sz);
                if ((cn.flags & UiFlagFlexGrows) != 0u) totalGrow += _spineComp_UiFlex()[child].grow;
                shown++;
            }
            if (shown > 1u) baseTotal += c.spacing * float(shown - 1u);
            float leftover = max(uiAlong(c, inside) - baseTotal, 0.0);
            float totalPlaced = baseTotal + (totalGrow > 0.0 ? leftover : 0.0);
            float cursor = uiStackStart(c, parentBox, totalPlaced);
            uint visIdx = 0u;
            for (uint k = 0u; k < count; k++) {
                uint child = ui2d_order.childOrder[orderStart + k];
                UiNode cn = _spineComp_UiNode()[child];
                if ((cn.flags & UiFlagHidden) != 0u) {
                    uiPlaceOwn(above, parentBox, scroll, hasScroll, k, child, cn);
                    continue;
                }
                if ((cn.flags & UiFlagIgnores) != 0u) {
                    uiPlaceOwn(above, parentBox, scroll, hasScroll, k, child, cn);
                    continue;
                }
                float2 sz = _spineComp_UiLaid()[child].asked;
                float along = uiAlong(c, sz);
                float across = uiAcross(c, sz);
                if (totalGrow > 0.0 && (cn.flags & UiFlagFlexGrows) != 0u)
                    along += leftover * (_spineComp_UiFlex()[child].grow / totalGrow);
                if (c.cross == UiAlignStretch || (cn.flags & UiFlagFlexStretches) != 0u)
                    across = uiAcross(c, inside);
                float2 finalSz = uiAxisSize(c, along, across);
                if ((cn.flags & UiFlagHasFlex) != 0u)
                    finalSz = uiClampFlex(_spineComp_UiFlex()[child], finalSz);
                float4 own = uiCentred(finalSz);
                float stepAlong = uiAlong(c, finalSz);
                float stepAcross = uiAcross(c, finalSz);
                float mainPos = cursor + stepAlong * 0.5;
                float crossPos = uiCrossOffset(c, parentBox, stepAcross) + c.skew * float(visIdx);
                float2 pos = (c.flags & UiHorizontal) != 0u ? float2(mainPos, crossPos) : float2(crossPos, mainPos);
                uiPlaceChild(above, parentBox, scroll, hasScroll, k, child, cn, own, pos);
                cursor += stepAlong + c.spacing;
                visIdx++;
            }
        }
        GroupMemoryBarrierWithGroupSync();
    }

    // Write outboxes & hit-test in the same workgroup
    if (t < rows && t < UiMaxOutRows) {
        UiNode n = _spineComp_UiNode()[t];
        UiLaid l = _spineComp_UiLaid()[t];
        UiWorld w = uiUnpackWorld(_spineComp_UiLaidWorld()[t]);
        laidBoxes[t] = l.box;
        if (n.owner < UiMostTrees) {
            UiTreeMount tm = uiTrees[n.owner];
            float2 p = tm.origin.zw;
            UiPointed at = uiPointedAt(w, p, uiBoxSize(l.box));
            UiPointerIn pin;
            pin.atAndPerX = float4((at.local - l.box.xy) / max(uiBoxSize(l.box), float2(1e-6, 1e-6)), at.perX);
            pin.perYAndCut = float4(at.perY, float(w.cut.state), (n.flags & UiFlagHidden) != 0u ? 1.0 : 0.0);
            pin.left = w.cut.rect;
            pointerIns[t] = pin;

            bool inside = (n.flags & (UiFlagHidden | UiFlagTakesInput)) == UiFlagTakesInput
                && w.cut.keeps(p) && uiBoxHolds(l.box, at.local);
            Entity e = { t, 1u };
            if (inside) {
                add UiHovered to e;
                uint slot = t - tm.bases.x;
                uint bid = ((min(n.rank, 0xFFFEu) + 1u) << 16) | (slot & 0xFFFFu);
                uint prev;
                InterlockedMax(hits[n.owner].x, bid, prev);
            } else {
                remove UiHovered from e;
            }
        }
    }
}

// 3b. Level-spread path for big trees or grids (> 512 rows, > 255 parents, >= 31 levels, or hasGrids)
system ui2d_fit_level
    after ui2d_order
    repeat up < ui2d_order.stats[2]
    when ui2d_order.stats[0] > 0u && (ui2d_order.stats[0] > 512u || ui2d_order.stats[1] > 255u || ui2d_order.stats[2] >= 31u || ui2d_order.stats[3] != 0u)
    each i < 4096
{
    uint lvl = ui2d_order.stats[2] - 1u - up;
    uint lo = ui2d_order.levelStarts[lvl];
    uint hi = ui2d_order.levelStarts[lvl + 1u];
    uint at = lo + i;
    if (at >= hi) return;

    UiLevelParent lp = ui2d_order.levelParents[at];
    uint row = lp.range.x;
    uint orderStart = lp.range.z;
    uint count = lp.range.w;
    UiNode pn = _spineComp_UiNode()[row];
    if ((pn.flags & UiFlagFits) == 0u) return;
    UiContainer c = _spineComp_UiContainer()[row];

    float2 content = float2(0.0, 0.0);
    if ((c.flags & UiGrids) != 0u) {
        uint cols = max(c.columns, 1u);
        float totalW = 0.0, totalH = 0.0;
        uint rows = (count + cols - 1u) / cols;
        for (uint col = 0u; col < cols; col++) {
            float colW = 0.0;
            for (uint k = col; k < count; k += cols) {
                uint child = ui2d_order.childOrder[orderStart + k];
                UiNode cn = _spineComp_UiNode()[child];
                if ((cn.flags & (UiFlagHidden | UiFlagIgnores)) != 0u) continue;
                colW = max(colW, _spineComp_UiLaid()[child].asked.x);
            }
            totalW += colW;
        }
        if (cols > 1u) totalW += c.spacing * float(cols - 1u);
        for (uint r = 0u; r < rows; r++) {
            float rowH = 0.0;
            for (uint col = 0u; col < cols && r * cols + col < count; col++) {
                uint child = ui2d_order.childOrder[orderStart + r * cols + col];
                UiNode cn = _spineComp_UiNode()[child];
                if ((cn.flags & (UiFlagHidden | UiFlagIgnores)) != 0u) continue;
                rowH = max(rowH, _spineComp_UiLaid()[child].asked.y);
            }
            totalH += rowH;
        }
        if (rows > 1u) totalH += c.rowSpacing * float(rows - 1u);
        content = float2(totalW, totalH);
    } else {
        float along = 0.0, across = 0.0;
        uint shown = 0u;
        for (uint k = 0u; k < count; k++) {
            uint child = ui2d_order.childOrder[orderStart + k];
            UiNode cn = _spineComp_UiNode()[child];
            if ((cn.flags & (UiFlagHidden | UiFlagIgnores)) != 0u) continue;
            float2 sz = _spineComp_UiLaid()[child].asked;
            if ((cn.flags & UiFlagHasDropdown) != 0u)
                sz = uiRoomForDropdown(_spineComp_UiDropdown()[child].size, sz, c);
            along += uiAlong(c, sz);
            across = max(across, uiAcross(c, sz));
            shown++;
        }
        if (shown > 1u) along += c.spacing * float(shown - 1u);
        content = uiAxisSize(c, along, across);
    }

    float2 fittedSz = uiFitted(c, _spineComp_UiLaid()[row].asked, content);
    if (_spineHasBit(Entity(row, 1u), _spineCompBit_UiFlex))
        fittedSz = uiClampFlex(_spineComp_UiFlex()[row], fittedSz);
    _spineComp_UiLaid()[row].asked = fittedSz;
}

system ui2d_place_tops
    after ui2d_fit_level
    when ui2d_order.stats[0] > 0u && (ui2d_order.stats[0] > 512u || ui2d_order.stats[1] > 255u || ui2d_order.stats[2] >= 31u || ui2d_order.stats[3] != 0u)
    each i < 4096
{
    if (i < UiMostTrees)
        hits[i] = uint4(0u, UiNoParent, 0u, uiHitFrame);
    uint levels = ui2d_order.stats[2];
    uint lo = ui2d_order.levelStarts[levels];
    uint hi = ui2d_order.levelStarts[levels + 1u];
    uint at = lo + i;
    if (at >= hi) return;
    uint row = ui2d_order.levelParents[at].range.x;
    UiNode n = _spineComp_UiNode()[row];
    UiLaid l = _spineComp_UiLaid()[row];
    float4 box = (n.flags & UiFlagFits) != 0u ? uiCentred(l.asked) : n.box;
    float2 pos = uiKeptEdges(n, n.position, box);
    uiSettleAndPlace(uiIdentityWorld(), row, n, box, pos);
}

system ui2d_arrange_level
    after ui2d_place_tops
    repeat lvl < ui2d_order.stats[2]
    when ui2d_order.stats[0] > 0u && (ui2d_order.stats[0] > 512u || ui2d_order.stats[1] > 255u || ui2d_order.stats[2] >= 31u || ui2d_order.stats[3] != 0u)
    each i < 4096
{
    uint lo = ui2d_order.levelStarts[lvl];
    uint hi = ui2d_order.levelStarts[lvl + 1u];
    uint at = lo + i;
    if (at >= hi) return;

    UiLevelParent lp = ui2d_order.levelParents[at];
    uint row = lp.range.x;
    uint orderStart = lp.range.z;
    uint count = lp.range.w;
    UiNode pn = _spineComp_UiNode()[row];
    float4 parentBox = _spineComp_UiLaid()[row].box;
    UiWorld above = uiUnpackWorld(_spineComp_UiLaidWorld()[row]);
    bool hasScroll = (pn.flags & UiFlagHasScroll) != 0u;
    UiScroll scroll = hasScroll ? _spineComp_UiScroll()[row] : (UiScroll)0;

    if ((pn.flags & UiFlagIsContainer) == 0u) {
        for (uint k = 0u; k < count; k++) {
            uint child = ui2d_order.childOrder[orderStart + k];
            uiPlaceOwn(above, parentBox, scroll, hasScroll, k, child, _spineComp_UiNode()[child]);
        }
        return;
    }

    UiContainer c = _spineComp_UiContainer()[row];
    float2 inside = max(uiBoxSize(parentBox) - c.padding * 2.0, float2(0.0, 0.0));

    if ((c.flags & UiGrids) != 0u) {
        uint cols = max(c.columns, 1u);
        uint rows = (count + cols - 1u) / cols;
        float y = -uiBoxSize(parentBox).y * 0.5 + c.padding;
        for (uint r = 0u; r < rows; r++) {
            float rowH = 0.0;
            for (uint col = 0u; col < cols && r * cols + col < count; col++) {
                uint ch = ui2d_order.childOrder[orderStart + r * cols + col];
                UiNode cn = _spineComp_UiNode()[ch];
                if ((cn.flags & (UiFlagHidden | UiFlagIgnores)) == 0u)
                    rowH = max(rowH, _spineComp_UiLaid()[ch].asked.y);
            }
            float x = -uiBoxSize(parentBox).x * 0.5 + c.padding;
            for (uint col = 0u; col < cols && r * cols + col < count; col++) {
                uint k = r * cols + col;
                uint ch = ui2d_order.childOrder[orderStart + k];
                UiNode cn = _spineComp_UiNode()[ch];
                float colW = 0.0;
                for (uint m = col; m < count; m += cols) {
                    uint mc = ui2d_order.childOrder[orderStart + m];
                    UiNode mn = _spineComp_UiNode()[mc];
                    if ((mn.flags & (UiFlagHidden | UiFlagIgnores)) == 0u)
                        colW = max(colW, _spineComp_UiLaid()[mc].asked.x);
                }
                if ((cn.flags & (UiFlagHidden | UiFlagIgnores)) != 0u) {
                    uiPlaceOwn(above, parentBox, scroll, hasScroll, k, ch, cn);
                } else {
                    float2 sz = _spineComp_UiLaid()[ch].asked;
                    if (c.cross == UiAlignStretch || (cn.flags & UiFlagFlexStretches) != 0u)
                        sz = float2(colW, rowH);
                    uiPlaceChild(above, parentBox, scroll, hasScroll, k, ch, cn, uiCentred(sz), float2(x + colW * 0.5, y + rowH * 0.5));
                }
                x += colW + c.spacing;
            }
            y += rowH + c.rowSpacing;
        }
        return;
    }

    float baseTotal = 0.0, totalGrow = 0.0;
    uint shown = 0u;
    for (uint k = 0u; k < count; k++) {
        uint child = ui2d_order.childOrder[orderStart + k];
        UiNode cn = _spineComp_UiNode()[child];
        if ((cn.flags & (UiFlagHidden | UiFlagIgnores)) != 0u) continue;
        float2 sz = _spineComp_UiLaid()[child].asked;
        if ((cn.flags & UiFlagHasDropdown) != 0u)
            sz = uiRoomForDropdown(_spineComp_UiDropdown()[child].size, sz, c);
        baseTotal += uiAlong(c, sz);
        if ((cn.flags & UiFlagFlexGrows) != 0u) totalGrow += _spineComp_UiFlex()[child].grow;
        shown++;
    }
    if (shown > 1u) baseTotal += c.spacing * float(shown - 1u);
    float leftover = max(uiAlong(c, inside) - baseTotal, 0.0);
    float totalPlaced = baseTotal + (totalGrow > 0.0 ? leftover : 0.0);
    float cursor = uiStackStart(c, parentBox, totalPlaced);
    uint visIdx = 0u;
    for (uint k = 0u; k < count; k++) {
        uint child = ui2d_order.childOrder[orderStart + k];
        UiNode cn = _spineComp_UiNode()[child];
        if ((cn.flags & (UiFlagHidden | UiFlagIgnores)) != 0u) {
            uiPlaceOwn(above, parentBox, scroll, hasScroll, k, child, cn);
            continue;
        }
        float2 sz = _spineComp_UiLaid()[child].asked;
        float along = uiAlong(c, sz);
        float across = uiAcross(c, sz);
        if (totalGrow > 0.0 && (cn.flags & UiFlagFlexGrows) != 0u)
            along += leftover * (_spineComp_UiFlex()[child].grow / totalGrow);
        if (c.cross == UiAlignStretch || (cn.flags & UiFlagFlexStretches) != 0u)
            across = uiAcross(c, inside);
        float2 finalSz = uiAxisSize(c, along, across);
        if ((cn.flags & UiFlagHasFlex) != 0u)
            finalSz = uiClampFlex(_spineComp_UiFlex()[child], finalSz);
        float4 own = uiCentred(finalSz);
        float stepAlong = uiAlong(c, finalSz);
        float stepAcross = uiAcross(c, finalSz);
        float mainPos = cursor + stepAlong * 0.5;
        float crossPos = uiCrossOffset(c, parentBox, stepAcross) + c.skew * float(visIdx);
        float2 pos = (c.flags & UiHorizontal) != 0u ? float2(mainPos, crossPos) : float2(crossPos, mainPos);
        uiPlaceChild(above, parentBox, scroll, hasScroll, k, child, cn, own, pos);
        cursor += stepAlong + c.spacing;
        visIdx++;
    }
}

system ui2d_hit_large
    after ui2d_arrange_level
    when ui2d_order.stats[0] > 0u && (ui2d_order.stats[0] > 512u || ui2d_order.stats[1] > 255u || ui2d_order.stats[2] >= 31u || ui2d_order.stats[3] != 0u)
    each entity e (in UiNode n, in UiLaid l, in UiLaidWorld lw)
{
    // The outboxes hold the CPU's rows; a node spawned on the GPU (past them) is still hit-tested.
    bool sent = e.id < UiMaxOutRows;
    if (sent) laidBoxes[e.id] = l.box;
    if (n.owner >= UiMostTrees) return;

    UiTreeMount tm = uiTrees[n.owner];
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
        uint bid = ((min(n.rank, 0xFFFEu) + 1u) << 16) | (slot & 0xFFFFu);
        uint prev;
        InterlockedMax(hits[n.owner].x, bid, prev);
    } else {
        remove UiHovered from e;
    }
}

// 4. Standalone Ui2D entities clamp non-negative extents and keep their Box in sync
system ui2d_layout
    after ui2d_hit_large
    each entity e (inout Ui2D u)
{
    u.rect.zw = max(u.rect.zw, float2(1.0, 1.0));
}
