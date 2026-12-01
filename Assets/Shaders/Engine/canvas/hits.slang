// PointerIn output struct and reported list (written by layOutFast and hitLarge in layout.slang).

/// PointerIn (UI/Ecs/Ui/PointerIn.cs): the pointer as a fraction of a row's laid box ((0, 0) its top left, (1, 1) its
/// bottom right), how that fraction moves per unit the pointer moves along x and along y, then whether it draws and
/// what its ancestors leave of the tree's space. Read back with the layout, so a control asks it of its own entity.
struct PointerIn
{
    float4 atAndPerX;
    float4 perYAndCut;  // per y, then the cut's state (Uncut, Cutting, CutAway) and 1 when it draws nothing
    float4 left;        // what the cut leaves: min x, y, max x, y
};

[Reported] List<PointerIn> pointerIns;
