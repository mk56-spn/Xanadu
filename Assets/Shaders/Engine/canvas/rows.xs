// The UI's drawn entities on the GPU (Docs/render-graph.md "UI layout and hits on the GPU"): a row per entity of every
// tree, a column per component. Each component is its own type, so a [System] names its columns by its parameters.
// The CPU owns what the UI says (UI/Systems/Canvas/ResidentColumns.cs, sent when it moves); the systems own what they
// work out (`laidBoxes`, `laidPositions`, `worlds`).

// ---- What the UI says -----------------------------------------------------------------------------------------

/// The box its recording was drawn against (the CPU's Laid, as last read back): its drawings follow the difference
/// from the box it has now.
typealias DrawnBox = Rectangle;

inbox Position positions;
inbox Rectangle boxes;
inbox DrawnBox drawnBoxes;
inbox Turn turns;
inbox GroupPose groupPoses;
inbox TweenPose tweenPoses;
inbox Opacity opacities;
inbox Clips clips;
inbox TakesInput takesInput;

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

inbox ParentSlot parents;
inbox Depth depths;
inbox ChildStart childStarts;
inbox ChildCount childCounts;
/// Not a row's own: every parent's children, back to back, in their order (rows of their tree).
inbox uint childOrder;
inbox Hidden hidden;
inbox ItemClips itemClips;
inbox Item items;
inbox Paint rowPaints;
inbox Rank ranks;
inbox Owner owners;

// ---- What the systems work out ----------------------------------------------------------------------------------

/// Its box, and its place in its parent, as layout leaves them (layout.xs): what it is drawn in, cuts its children to

outbox LaidBox laidBoxes[];
outbox LaidPosition laidPositions[];

/// A row in its parent's space, and its own fade.
struct Local
{
    Affine place;
    float fade;
};

list uint rowFlags[];
list LaidWorld worlds[];
