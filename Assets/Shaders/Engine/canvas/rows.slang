// The UI's drawn entities on the GPU (Docs/render-graph.md "UI layout and hits on the GPU"): a row per entity of every
// tree, a column per component. Each component is its own type, so a [System] names its columns by its parameters.
// The CPU owns what the UI says (UI/Systems/Canvas/ResidentColumns.cs, sent when it moves); the systems own what they
// work out (`laidBoxes`, `laidPositions`, `worlds`).

// ---- What the UI says -----------------------------------------------------------------------------------------

/// The box its recording was drawn against (the CPU's Laid, as last read back): its drawings follow the difference
/// from the box it has now.
typealias DrawnBox = Rectangle;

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
/// Cut to its item's own rect.
typealias ItemClips = uint;
/// Its place in its tree's paint order: z, then walk order.
typealias Rank = uint;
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

[Reported] List<LaidBox> laidBoxes;
[Reported] List<LaidPosition> laidPositions;

/// A row in its parent's space, and its own fade.
struct Local
{
    Affine place;
    float fade;
};

List<uint> rowFlags;
List<LaidWorld> worlds;
