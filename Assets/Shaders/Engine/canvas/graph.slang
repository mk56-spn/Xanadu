// The canvas each frame (rows.slang). Trees that fit layout_fast.slang's groupshared arrays (rows, parents, levels,
// parents a level, no grids) run `layOutFast`: layout, place, pointer coordinates and hit-testing in one workgroup, one
// thread a child, a level per barrier. Larger or gridded trees run `prepLarge` (all SMs: asked + packed rowFlags),
// `layOutLarge` (flag-gated fused layout + compose + place) and `hitLarge` (all SMs: coalesced PointerIn +
// hit-testing). Then `resolve` turns drawn rows into instances and chunks both CPU and resident instances, `expand`
// places every primitive (opaque rects front-to-back), and `prepass` + `ordered` draw onto the frame.
void graph()
{
    if (rowCount <= 512 && parentCount <= 256 && rowLevels < 31 && maxLevelParents <= 44 && hasGrids == 0)
    {
        layOutFast();
    }
    else
    {
        prepLarge();
        layOutLarge();
        hitLarge();
    }
    resolve();
    expand();
    prepass(frame);
    ordered(frame);
}
