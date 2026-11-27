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
    float4 extra;   // depth, then the CPU's own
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
};

// ---- The UI's drawn entities, mirrored: a row per entity of every tree, a column per component (Docs/render-graph.md
// "UI layout and hits on the GPU"). The host writes the rows of a column that changed; the systems (place, resolve,
// hits) each read the columns they need and write their own, as ECS systems do on the CPU.

/// A row's place in its parent's space: x axis, y axis, then its origin (Transform2D).
struct Place
{
    float4 basis;
    float4 origin;  // xy, then a fade where `locals` keeps one
};

/// A row's canvas item: its own place, tint and cut, and its primitives in the pool.
struct Item
{
    float4 basis;
    float4 origin;  // xy, unused
    float4 tint;    // modulate times self modulate
    float4 clip;    // its own cut, in its space (RowItemClips)
    uint4 pool;     // first in the pool, count, unused
};

/// Tweens played out: offset and scale, then turn and fade (ResidentTween).
struct TweenPose
{
    float4 offsetScale;
    float4 turnFade;
};

/// Written by `place`: a row placed in its tree's space by its ancestors.
struct WorldPlace
{
    float4 basis;
    float4 origin;  // xy, alpha (its fade and its ancestors'), unused
    float4 cut;     // what its ancestors leave of the tree's space: min x, y, max x, y (WorldCut)
    uint4 flags;    // WorldCut, WorldGone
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
};

[Host] List<Drawn> pool;
[Host] List<Placing> instances;
[Host] List<uint> slots;
/// The row it hangs under, in its tree (NoParent: under the mount).
[Host] List<uint> parents;
/// RowItemClips, RowHidden.
[Host] List<uint> rowTags;
[Host] List<Item> items;
/// Theme, state, hover start, press start (float bits): ResidentPaint.
[Host] List<uint4> rowPaints;

// The UI's components, mirrored (UI/Systems/Canvas/ResidentColumns.cs): the CPU owns them, the systems compose them.

/// Position: where it sits in its parent.
[Host] List<float2> positions;
/// Rectangle, in its own space: min x, y, max x, y. What it cuts its children to and where the pointer lands on it.
[Host] List<float4> boxes;
/// UiRotation: its own turn, about its origin.
[Host] List<float> turns;
/// UiPose: a group's pose, between its slide and its turn.
[Host] List<Place> groupPoses;
/// UiTweens played out: their pose about its box's centre, and their fade.
[Host] List<TweenPose> tweenPoses;
/// Opacity: multiplies its alpha and its subtree's.
[Host] List<float> opacities;
/// UiContainer.Clip: 1 when it cuts its children to its box.
[Host] List<uint> clips;
/// The TakesInput tag, unless greyed out: 1 when the pointer can land on it.
[Host] List<uint> takesInput;

/// Its place in its tree's paint order: z, then walk order.
[Host] List<uint> ranks;
/// Its tree.
[Host] List<uint> owners;
/// Written by `compose`: each row in its parent's space, its fade in origin.z.
List<Place> locals;
List<WorldPlace> worldPlaces;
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

/// The frame's primitives in pixels and draw order, and the pre-pass slots (a plain opaque rect cut to its clip, or a skip).
List<Drawn> placed;
List<Drawn> opaque;

/// Entries in use across every tree; the trees not drawn this frame skip theirs.
[Default(0)] uniform uint entryCount;
/// Rows in use across every tree's range: the place and hit systems run over them.
[Default(0)] uniform uint rowCount;
/// Stamped into `hits`, so the host knows which frame a report tested.
[Default(0)] uniform uint hitFrame;
[Default(0)] uniform uint treeCount;
/// The CPU's instances and the drawn trees' after them.
[Default(0)] uniform uint instanceCount;
/// Rows of `paints` per theme.
[Default(1)] uniform uint paintStride;

static const uint NoParent = 0xFFFFFFFF;
static const uint RowItemClips = 2, RowHidden = 4;
static const uint WorldCut = 1, WorldGone = 2;
static const uint NoSlot = 0xFFFFFFFF;
static const uint AllowOpaque = 1, ResidentSlots = 2;
/// Depth steps per primitive: room for four million in a frame before they share a depth (PlacedPrimitives.DepthStep).
static const float DepthStep = 1.0 / (1 << 22);
