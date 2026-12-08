module engine.world_view;
use ui2d;
use ui2d_draw;
use engine.text;

// The F3 GPU tab (Docs/xslang/spine.md §8.7): another world's entities, grouped by archetype, read where they live on
// the device. The CPU hands over that world's addresses and layout (SpineWorldView), the kind names, the pointer and
// the palette, never the world's contents, and nothing goes back. This plan's own world holds only the table: a ui2d
// tree spawned once and refilled every frame.

public const uint ViewSlots = 4096u;        // archetype table, open addressing
public const uint ViewMostKinds = 256u;     // kinds a signature holds
public const uint ViewRows = 28u;           // archetype rows shown
public const uint ViewIdLines = 6u;         // lines listing the picked archetype's ids
public const uint ViewMostIds = 96u;        // ids listed
public const uint ViewNodes = 5u + 2u * ViewRows + 1u + ViewIdLines;
public const float ViewEm = 17.0;

[Default(0, 0)] uniform uint2 viewMeta;         // the inspected world's meta block: its GPU spawn cursor first
[Default(0, 0)] uniform uint2 viewPresence;     // its presence bits, kind * viewWords + id / 32
[Default(0)] uniform uint viewEntities;          // ids it holds
[Default(0)] uniform uint viewWords;
[Default(0)] uniform uint viewComponents;        // kinds below are components, from it on tags
[Default(0)] uniform uint viewKinds;
[Default(0)] uniform uint viewCpuEnd;            // ids below are mirrored from the CPU
[Default(0)] uniform uint viewPresses;           // presses so far: a new one picks the hovered row
[Default(0)] uniform uint viewScroll;            // rows scrolled
[Default(1600, 900)] uniform float2 viewSize;   // this table's target, pixels
[Default(0.06, 0.06, 0.08, 0.94)] uniform float4 viewBack;
[Default(0.12, 0.12, 0.16, 1)] uniform float4 viewHead;
[Default(0.09, 0.09, 0.12, 1)] uniform float4 viewRow;
[Default(0.16, 0.18, 0.26, 1)] uniform float4 viewHover;
[Default(0.20, 0.36, 0.62, 1)] uniform float4 viewPicked;
[Default(0.92, 0.92, 0.95, 1)] uniform float4 viewText;
[Default(0.55, 0.56, 0.62, 1)] uniform float4 viewDim;
[Default(1, 0.75, 0.3, 1)] uniform float4 viewWarn;

inbox uint viewNameChars;       // every kind's name, four characters a uint, low byte first
inbox uint2 viewNameSpans;      // a kind's first character and length

/// One archetype: its presence bits (the first 256 kinds), how many ids wear it, how many of those the GPU spawned,
/// its lowest id and its key in the table.
public struct ViewGroup {
    uint4 sig0;
    uint4 sig1;
    uint count;
    uint gpu;
    uint first;
    uint key;
};

uint* viewBits() { return (uint*)(uint64_t(viewPresence.x) | (uint64_t(viewPresence.y) << 32)); }
bool viewOpen() { return viewPresence.x != 0u || viewPresence.y != 0u; }
uint viewGpuCursor() { return viewOpen() ? ((uint*)(uint64_t(viewMeta.x) | (uint64_t(viewMeta.y) << 32)))[0] : 0u; }
uint viewLiveEnd() { return viewOpen() ? min(max(viewCpuEnd, viewGpuCursor()), viewEntities) : 0u; }
bool viewHas(uint id, uint kind) { return ((viewBits()[kind * viewWords + (id >> 5)] >> (id & 31u)) & 1u) != 0u; }
uint viewSigWord(ViewGroup g, uint w) { return w < 4u ? g.sig0[w] : g.sig1[w - 4u]; }

void viewPutText(inout TextLine t, uint start, uint length)
{
    for (uint c = 0u; c < length; c++) {
        uint at = start + c;
        textPut(t, (viewNameChars[at >> 2] >> ((at & 3u) * 8u)) & 0xFFu);
    }
}

void viewPutName(inout TextLine t, uint kind)
{
    if (kind >= _spineCount_viewNameSpans()) { textPut(t, 63u); return; }
    uint2 span = viewNameSpans[kind];
    viewPutText(t, span.x, span.y);
}

/// The archetype's kinds, components first, then a bar and its tags.
void viewPutKinds(inout TextLine t, ViewGroup g)
{
    uint kinds = min(viewKinds, ViewMostKinds);
    bool bar = false;
    for (uint k = 0u; k < kinds; k++) {
        if (((viewSigWord(g, k >> 5) >> (k & 31u)) & 1u) == 0u) continue;
        if (k >= viewComponents && !bar) { textPut(t, 124u); textPut(t, 32u); bar = true; }
        viewPutName(t, k);
        textPut(t, 32u);
    }
}

void viewPutWord(inout TextLine t, uint a, uint b, uint c, uint d)
{
    textPut(t, a); if (b != 0u) textPut(t, b); if (c != 0u) textPut(t, c); if (d != 0u) textPut(t, d);
}

// ── The table ────────────────────────────────────────────────────────────────

// Empties the archetype table; the picked archetype's id list starts again.
system view_clear
    each i < 4096
{
    list uint keys[4096];
    list ViewGroup groups[4096];
    list uint ids[96];
    list uint stats[4];             // live, live the GPU spawned, archetypes, picked ids found
    keys[i] = 0u;
    ViewGroup g;
    g.sig0 = uint4(0u, 0u, 0u, 0u);
    g.sig1 = uint4(0u, 0u, 0u, 0u);
    g.count = 0u;
    g.gpu = 0u;
    g.first = 0xFFFFFFFFu;
    g.key = 0u;
    groups[i] = g;
    if (i < 4u) stats[i] = 0u;
}

// Every live id of the other world: its signature, then its archetype's slot, claimed by key.
system view_scan
    after view_clear
    each i < viewLiveEnd()
{
    uint sig[8] = { 0u, 0u, 0u, 0u, 0u, 0u, 0u, 0u };
    uint kinds = min(viewKinds, ViewMostKinds);
    bool live = false;
    for (uint k = 0u; k < kinds; k++) {
        if (viewHas(i, k)) { sig[k >> 5] |= 1u << (k & 31u); live = true; }
    }
    if (!live) return;

    uint h = 2166136261u;
    for (uint w = 0u; w < 8u; w++) { h = (h ^ sig[w]) * 16777619u; h ^= h >> 13; }
    uint key = max(h, 1u);
    uint slot = key & (ViewSlots - 1u);
    for (uint probe = 0u; probe < ViewSlots; probe++) {
        uint seen;
        InterlockedCompareExchange(view_clear.keys[slot], 0u, key, seen);
        if (seen == 0u || seen == key) break;
        slot = (slot + 1u) & (ViewSlots - 1u);
    }

    // Every id of an archetype writes the same bits, so whichever lands last is right.
    view_clear.groups[slot].sig0 = uint4(sig[0], sig[1], sig[2], sig[3]);
    view_clear.groups[slot].sig1 = uint4(sig[4], sig[5], sig[6], sig[7]);
    view_clear.groups[slot].key = key;
    uint prev;
    InterlockedAdd(view_clear.groups[slot].count, 1u, prev);
    InterlockedMin(view_clear.groups[slot].first, i, prev);
    InterlockedAdd(view_clear.stats[0], 1u, prev);
    if (i >= viewCpuEnd) {
        InterlockedAdd(view_clear.groups[slot].gpu, 1u, prev);
        InterlockedAdd(view_clear.stats[1], 1u, prev);
    }

    if (key == view_pick.state[1]) {
        uint at;
        InterlockedAdd(view_clear.stats[3], 1u, at);
        if (at < ViewMostIds) view_clear.ids[at] = i;
    }
}

// Archetypes ranked by how many ids wear them (then lowest id), and the picked ids in order.
system view_rank
    after view_scan
    groups 1 of 1024
{
    list uint order[4096];          // slot at each rank
    list uint found[4096];
    groupshared uint gFound;
    uint t = _gid.x;
    if (t == 0u) gFound = 0u;
    AllMemoryBarrierWithGroupSync();
    for (uint s = t; s < ViewSlots; s += 1024u) {
        if (view_clear.groups[s].count == 0u) continue;
        uint at;
        InterlockedAdd(gFound, 1u, at);
        found[at] = s;
    }
    AllMemoryBarrierWithGroupSync();
    uint n = gFound;
    for (uint a = t; a < n; a += 1024u) {
        ViewGroup ga = view_clear.groups[found[a]];
        uint rank = 0u;
        for (uint b = 0u; b < n; b++) {
            ViewGroup gb = view_clear.groups[found[b]];
            if (gb.count > ga.count || (gb.count == ga.count && gb.first < ga.first)) rank++;
        }
        order[rank] = found[a];
    }
    if (t == 0u) {
        view_clear.stats[2] = n;
        uint ids = min(view_clear.stats[3], ViewMostIds);
        for (uint i = 1u; i < ids; i++) {
            uint v = view_clear.ids[i];
            uint j = i;
            while (j > 0u && view_clear.ids[j - 1u] > v) { view_clear.ids[j] = view_clear.ids[j - 1u]; j--; }
            view_clear.ids[j] = v;
        }
    }
}

// A new press picks the archetype under the pointer (ui2d's hover, from the last layout).
system view_pick
    after view_rank
    once
{
    list uint state[4];             // presses seen, picked key, picked rank + 1
    if (viewPresses == state[0]) return;
    state[0] = viewPresses;
    for (uint r = 0u; r < ViewRows; r++) {
        Entity row = { view_build.ui[5u + 2u * r], 1u };
        if (!_spineHasBit(row, _spineTagBit_UiHovered)) continue;
        uint rank = viewScroll + r;
        if (rank < view_clear.stats[2]) {
            state[1] = view_clear.groups[view_rank.order[rank]].key;
            state[2] = rank + 1u;
        }
        return;
    }
}

// The tree, once: a column over the whole target holding the title, the summary, a header row, the archetype rows
// (each a fill with a line of text in it), and the picked archetype's ids. ui[]: 0 root, 1 title, 2 summary,
// 3 header fill, 4 header text, then each row's fill and text, then the ids title and its lines.
system view_build
    once
{
    list uint ui[80];
    list uint built[1];
    if (built[0] != 0u) return;
    built[0] = 1u;

    let root = spawn;
    add UiNode(box: float4(-viewSize * 0.5, viewSize * 0.5), position: viewSize * 0.5, turn: 0.0, opacity: 1.0,
        parentId: UiNoParent, owner: 0u, rank: 0u, flags: UiFlagIsContainer) to root;
    add UiContainer(flags: UiIsContainer, main: UiAlignStart, cross: UiAlignStretch, columns: 0u,
        padding: 14.0, spacing: 2.0, rowSpacing: 0.0, skew: 0.0) to root;
    add UiFill(colour: viewBack, radius: 6.0) to root;
    add DrawOrder(1u) to root;
    ui[0] = root.id;

    for (uint n = 1u; n < ViewNodes; n++) {
        uint rowAt = n >= 5u && n < 5u + 2u * ViewRows ? (n - 5u) : 0xFFFFFFFFu;
        bool fill = n == 3u || (rowAt != 0xFFFFFFFFu && (rowAt & 1u) == 0u);
        bool inRow = n == 4u || (rowAt != 0xFFFFFFFFu && (rowAt & 1u) == 1u);
        let e = spawn;
        uint parent = inRow ? ui[n - 1u] : root.id;
        uint rank = inRow ? 0u : n;
        if (fill) {
            add UiNode(box: float4(0.0, 0.0, 0.0, 0.0), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0,
                parentId: parent, owner: 0u, rank: rank,
                flags: UiFlagIsContainer | UiFlagFits | (n == 3u ? 0u : UiFlagTakesInput)) to e;
            add UiContainer(flags: UiIsContainer | UiHorizontal | UiAutoWidth | UiAutoHeight, main: UiAlignStart,
                cross: UiAlignCenter, columns: 0u, padding: 3.0, spacing: 0.0, rowSpacing: 0.0, skew: 0.0) to e;
            add UiFill(colour: viewRow, radius: 3.0) to e;
            add DrawOrder(2u) to e;
            if (n != 3u) add UiTakesInput to e;
        } else {
            add UiNode(box: float4(0.0, 0.0, 0.0, 0.0), position: float2(0.0, 0.0), turn: 0.0, opacity: 1.0,
                parentId: parent, owner: 0u, rank: rank, flags: 0u) to e;
            add TextLine(count: 0u, size: ViewEm, colour: viewText) to e;
            add DrawOrder(3u) to e;
        }
        ui[n] = e.id;
    }
}

// Every line of text, refilled each frame, and every row's fill coloured by hover and pick.
system view_fill
    after view_pick
    each n < 80
{
    if (view_build.built[0] == 0u || n >= ViewNodes || n == 0u) return;
    uint id = view_build.ui[n];
    uint archetypes = view_clear.stats[2];
    uint first = min(viewScroll, archetypes > ViewRows ? archetypes - ViewRows : 0u);
    uint rowAt = n >= 5u && n < 5u + 2u * ViewRows ? (n - 5u) : 0xFFFFFFFFu;

    if (n == 3u || (rowAt != 0xFFFFFFFFu && (rowAt & 1u) == 0u)) {
        uint rank = first + rowAt / 2u;
        bool shown = n == 3u || rank < archetypes;
        float4 colour = n == 3u ? viewHead : viewRow;
        if (n != 3u && view_pick.state[2] == rank + 1u) colour = viewPicked;
        else if (n != 3u && _spineHasBit(Entity(id, 1u), _spineTagBit_UiHovered)) colour = viewHover;
        _spineComp_UiFill()[id].colour = shown ? colour : float4(0.0, 0.0, 0.0, 0.0);
        return;
    }

    TextLine t = _spineComp_TextLine()[id];
    textClear(t);
    t.colour = viewText;
    if (n == 1u) {
        viewPutWord(t, 71u, 80u, 85u, 32u); viewPutWord(t, 119u, 111u, 114u, 108u); viewPutWord(t, 100u, 0u, 0u, 0u);  // "GPU world"
        if (!viewOpen()) { viewPutWord(t, 32u, 45u, 32u, 110u); viewPutWord(t, 111u, 110u, 101u, 0u); t.colour = viewWarn; }
    } else if (n == 2u) {
        t.colour = viewDim;
        viewPutWord(t, 108u, 105u, 118u, 101u); textPut(t, 32u); textUint(t, view_clear.stats[0]);              // live
        textPad(t, 16u); viewPutWord(t, 99u, 112u, 117u, 32u); textUint(t, view_clear.stats[0] - view_clear.stats[1]); // cpu
        textPad(t, 28u); viewPutWord(t, 103u, 112u, 117u, 32u); textUint(t, view_clear.stats[1]);              // gpu
        textPad(t, 40u); viewPutWord(t, 99u, 117u, 114u, 115u); viewPutWord(t, 111u, 114u, 32u, 0u);           // cursor
        textUint(t, viewGpuCursor()); textPut(t, 47u); textUint(t, viewEntities);
        textPad(t, 64u); viewPutWord(t, 107u, 105u, 110u, 100u); viewPutWord(t, 115u, 32u, 0u, 0u); textUint(t, viewKinds);  // kinds
        textPad(t, 76u); viewPutWord(t, 97u, 114u, 99u, 104u); viewPutWord(t, 101u, 116u, 121u, 112u);       // archetypes
        viewPutWord(t, 101u, 115u, 32u, 0u); textUint(t, archetypes);
    } else if (n == 4u) {
        t.colour = viewDim;
        viewPutWord(t, 99u, 111u, 117u, 110u); textPut(t, 116u);          // count
        textPad(t, 9u); viewPutWord(t, 103u, 112u, 117u, 0u);             // gpu
        textPad(t, 16u); viewPutWord(t, 102u, 105u, 114u, 115u); textPut(t, 116u);    // first
        textPad(t, 24u); viewPutWord(t, 99u, 111u, 109u, 112u); viewPutWord(t, 111u, 110u, 101u, 110u);
        viewPutWord(t, 116u, 115u, 32u, 124u); viewPutWord(t, 32u, 116u, 97u, 103u); textPut(t, 115u);   // components | tags
    } else if (rowAt != 0xFFFFFFFFu) {
        uint rank = first + rowAt / 2u;
        if (rank < archetypes) {
            ViewGroup g = view_clear.groups[view_rank.order[rank]];
            textUint(t, g.count);
            textPad(t, 9u);
            if (g.gpu > 0u) textUint(t, g.gpu); else textPut(t, 45u);
            textPad(t, 16u);
            textUint(t, g.first);
            textPad(t, 24u);
            viewPutKinds(t, g);
        }
    } else if (n == 5u + 2u * ViewRows) {
        t.colour = viewDim;
        if (view_pick.state[2] != 0u) {
            viewPutWord(t, 105u, 100u, 115u, 32u); viewPutWord(t, 111u, 102u, 32u, 35u); textUint(t, view_pick.state[2]);  // ids of #n
            textPut(t, 32u); textPut(t, 40u); textUint(t, view_clear.stats[3]); textPut(t, 41u);
        } else {
            viewPutWord(t, 99u, 108u, 105u, 99u); viewPutWord(t, 107u, 32u, 97u, 32u); viewPutWord(t, 114u, 111u, 119u, 0u);  // click a row
        }
    } else {
        uint line = n - (6u + 2u * ViewRows);
        uint per = ViewMostIds / ViewIdLines;
        uint shown = min(view_clear.stats[3], ViewMostIds);
        for (uint k = line * per; k < min((line + 1u) * per, shown); k++) {
            textUint(t, view_clear.ids[k]);
            textPut(t, 32u);
        }
    }
    _spineComp_TextLine()[id] = t;
    _spineComp_UiNode()[id].box = uiTextBox(t.count, t.size);
}
