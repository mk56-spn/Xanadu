// The canvas (Docs/host.md §5.3, Docs/render-graph.md "The resident UI on the graph"): everything plain the
// renderer draws, as one stack it runs itself. What it keeps: every recording's primitives in their own space
// (`pool`), the resident trees' records, and each frame the instances the CPU and the trees place them with.
// The renderer sizes every list and writes the [Host] ones (Rendering/Passes/CanvasStack.cs).
import xanadu.math;

/// One primitive: its shape, uv, clip, colours, kind, texture slot and depth (Rendering/Primitive.cs, GpuPrimitive).
struct Drawn
{
    float4 a;       // box: centre xy, half axis x; triangle: corner 0, corner 1
    float4 b;       // box: half axis y, corner radius, stroke; triangle: corner 2, uv 2
    float4 uv;
    float4 clip;    // pixels: min x, y, max x, y
    uint4 colours;  // colour 0 and 1 as half4 pairs
    uint4 more;     // colour 2 as a half4 pair; kind and flags; texture slot
    float4 extra;   // depth; in the pool, y holds its anchor's bits (CanvasAnchor)
};

/// One recording drawn: where it is placed, tinted and cut, where its primitives go, its run slots and depth.
struct Placing
{
    float4 basis;   // x axis, y axis
    float4 origin;  // origin xy, scale (for radii and strokes), unused
    float4 tint;
    float4 clip;    // pixels: min x, y, max x, y
    uint4 range;    // first in the pool, count, first out, first texture slot
    uint4 more;     // flags, first pre-pass slot, unused, depth base
    uint4 paint;    // theme, state, hover start, press start (float bits): ResidentPaint
    float4 drawn;   // the box its recording was drawn against: min x, y, max x, y (zero: as drawn)
    float4 box;     // the box it shows in; its primitives follow the difference (UI/Systems/Canvas/CanvasAnchor.cs)
};

/// A row's canvas item: its own place, tint and cut, and its primitives in the pool.
struct Item
{
    float4 basis;
    float4 origin;  // xy, unused
    float4 tint;    // modulate times self modulate
    float4 clip;    // its own cut, in its space (ItemClips)
    uint4 pool;     // first in the pool, count, unused
};

/// A drawn row in its tree's order: which row, where its primitives land in its piece, its run slots, its piece and tree.
struct TreeEntry
{
    uint slot;
    uint out;
    uint slotBase;
    uint piece;
    uint tree;
    uint pad0, pad1, pad2;
};

/// A segment's place in this frame: where its primitives go, its depth and its pre-pass slots.
struct TreePiece
{
    uint outBase;
    uint depthBase;
    uint opaqueBase;
    uint unused;
};

/// A tree this frame: the mount's place, tint and clip, and where its ranges sit in the shared lists.
struct TreeMount
{
    float4 basis;
    float4 origin;  // xy, then the pointer in the tree's own space
    float4 tint;
    float4 clip;    // pixels: min x, y, max x, y
    uint4 bases;    // first row, first entry, entries, first instance
    uint4 more;     // first piece, first run slot, drawn this frame, rows
    uint4 press;    // presses so far, unused
};

/// What a tree's pointer hovers and pressed, as resolve latches it (resolve.slang): rows plus one (0 for none).
struct Pointing
{
    uint hovered;
    uint left;          // the row hovered before, fading out
    uint pressed;
    uint presses;       // the tree's press count this was latched at
    float hoverAt;
    float pressAt;
};

[Host] List<Drawn> pool;
[Host] List<Placing> instances;
[Host] List<uint> slots;
[Host] List<TreeEntry> entries;
[Host] List<uint> runSlots;
[Host] List<TreePiece> pieces;
[Host] List<TreeMount> trees;
/// Every theme's paints (UI/Ecs/Ui/UiPaint.cs, Table): `paintStride` rows a theme, each its colour at rest, on a
/// picked node and on a greyed-out one; a theme's last row is its motion (hover lift, greyed-out darkening, hover
/// seconds, flash seconds).
[Host] List<float4> paints;

/// Trees the canvas reports a hit for: one `hits` row each.
static const uint MostTrees = 64;

/// What the pointer is over, a row per tree (Docs/render-graph.md "UI layout and hits on the GPU"): the topmost
/// input row's rank + 1 (0 for none), the row, unused, and the frame tested; read back by the host.
[Reported] [Size(MostTrees)] List<uint4> hits;

/// Each tree's pointing, this frame's half and the last's, turn about: written by one thread while all read the other.
[Size(2 * MostTrees)] List<Pointing> pointings;

/// The frame's primitives in pixels and draw order, and the pre-pass slots (a plain opaque rect cut to its clip, or a skip).
List<Drawn> placed;
List<Drawn> opaque;

/// `expand`'s work: an instance and where in it a group of 64 starts, and how many there are.
List<uint2> chunks;
[Size(1)] List<uint> chunkCount;

/// CPU instances plus resident entries: `resolve` runs over both and emits chunks for `expand`.
[Default(0)] uniform uint resolveCount;
/// Rows in use across every tree's range: the systems run over them (rows.slang).
[Default(0)] uniform uint rowCount;
/// The most levels any drawn tree has: the rounds a system running down the trees takes.
[Default(0)] uniform uint rowLevels;
/// Total entries in levelParents (all parents plus top rows), widest parent's child count, widest level, and grids.
[Default(0)] uniform uint parentCount;
[Default(0)] uniform uint maxChildren;
[Default(0)] uniform uint maxLevelParents;
[Default(0)] uniform uint hasGrids;
/// Bitmask of levels (0..30) containing at least one auto-sizing container.
[Default(0)] uniform uint fitLevelsMask;
/// Stamped into `hits`, so the host knows which frame a report tested.
[Default(0)] uniform uint hitFrame;
[Default(0)] uniform uint treeCount;
/// The CPU's instances at the start of `instances`.
[Default(0)] uniform uint cpuInstanceCount;
/// The most chunks the instances can make: one each, and one more for every 64 primitives placed.
[Default(0)] uniform uint chunkBound;
/// Rows of `paints` per theme.
[Default(1)] uniform uint paintStride;

static const uint NoParent = 0xFFFFFFFF;
static const uint NoSlot = 0xFFFFFFFF;
static const uint AllowOpaque = 1, ResidentSlots = 2;
/// Depth steps per primitive: room for four million in a frame before they share a depth (PlacedPrimitives.DepthStep).
static const float DepthStep = 1.0 / (1 << 22);
