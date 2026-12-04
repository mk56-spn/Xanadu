// The canvas each frame (rows.slang). Trees that fit layout_fast.slang's groupshared arrays (rows, parents, levels, no
// grids) run `layOutFast`: layout, place, pointer coordinates and hit-testing in one workgroup, one thread a child.
// Larger or gridded trees run `prepLarge` (all SMs: asked + packed rowFlags), then the layout (flag-gated fused fit +
// compose + place: `layOutLarge` in one group, or above LargeSpread rows `fitLarge`/`topLarge`/`arrangeLarge` a level a
// dispatch over the whole GPU), and `hitLarge` (all SMs: coalesced PointerIn +
// hit-testing). Then `resolve` turns drawn rows into instances and chunks both CPU and resident instances, `expand`
// places every primitive (opaque rects front-to-back), and `prepass` + `ordered` draw onto the frame.

/// Rows above which the large path spreads over the whole GPU, a dispatch a level, rather than walking the levels in
/// one group (RTX 4060, locked clocks: 576 rows over 14 levels took 143k cycles in one group and 287k spread; 1,000
/// rows over 31 levels 871k and 695k; 16,000 rows 8.3M and 0.83M).
static const uint LargeSpread = 1024;

void graph()
{
    if (rowCount <= 512 && parentCount <= 255 && rowLevels < 31 && hasGrids == 0)
    {
        layOutFast();
    }
    else
    {
        prepLarge();
        if (rowCount <= LargeSpread)
            layOutLarge();
        else
        {
            for (uint d = rowLevels; d > 0; d--)
                if ((fitLevelsMask & (1u << (d - 1))) != 0 || d > 31)
                    fitLarge(d - 1);
            topLarge();
            for (uint d = 0; d < rowLevels; d++)
                arrangeLarge(d);
        }
        hitLarge();
    }
    resolve();
    expand();
    prepass(frame);
    ordered(frame);
}
