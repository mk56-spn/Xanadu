// The canvas each frame (rows.slang): on the fast path `layOutFast` runs layout, compose, place, hit-testing,
// pointer coordinates and hit/chunk clears in one shared-memory dispatch; larger or gridded trees fall back to
// `layOutLarge`, `compose`, `place`, `hitAndPoint`. Then `resolve` turns drawn rows into instances and chunks both
// CPU and resident instances, `expand` places every primitive, and `prepass` + `ordered` draw onto the frame.
void graph()
{
    if (rowCount <= 512 && parentCount <= 256 && rowLevels < 31 && maxChildren <= 32 && maxLevelParents <= 44 && hasGrids == 0)
    {
        layOutFast();
    }
    else
    {
        layOutLarge();
        compose();
        place();
        hitAndPoint();
    }
    resolve();
    expand();
    prepass(frame);
    ordered(frame);
}
