// Where each tower stands in the world, every frame from its laid size: along a spiral round where you start, a slot
// each, most upright on the floor facing the middle, some hung overhead and tipped down at you like signs, some laid
// flat on the floor like mats. A tower wider than its slot is shrunk to fit. Everything that puts a row in the world
// (materials.xs's quads, hit.xs's aim) goes through its tower's `UiPlane` (ui.spatial).

const float Slot = 1800;        // spiral length a tower takes
const float Inner = 2500;       // where the spiral starts, from the middle
const float RingGap = 2200;     // between one turn of it and the next

const uint MostPages = MostNodes / 32 + MostTowers;

list UiPlane placed[MostTowers];
list uint visPageCount[Looks];
list uint2 visPages[Looks * MostPages];

QuadPages wallPages()
{
    QuadPages q;
    q.counts = visPageCount;
    q.pages = visPages;
    q.rows = lookRows;
    q.maxPages = MostPages;
    q.rowStride = MostNodes;
    return q;
}

/// How far out of its tower's face a row at `depth` stands.
float depthOut(uint depth) => float(depth) * max(rise, 0.25);

/// One thread: clears visible meshlet page counts before placeTowers culls the spiral.
system clearPages after walk once
{
    wallPages().clear(Looks);
}

/// A thread a tower: its frame, from where its slot falls on the spiral and how it was laid out this frame,
/// plus conservative frustum culling into per-material meshlet page lists.
system placeTowers after clearPages each t in towerCullPages groups of 64
{
    if (t >= census[1])
        return;
    uint top = towerStart[t];
    Rectangle box = laidBoxes[top];
    float2 size = box.size();
    float scale = min(1, Slot * 0.85 / max(size.x, 1));
    float2 standing = size * scale;
    float2 topLeft = worlds[top].world().place.apply(box.min);

    // The slot's middle along an Archimedean spiral (r = Inner + b θ, its length near enough Inner θ + b θ² / 2).
    float b = RingGap / 6.2831853, along = (float(t) + 0.5) * Slot;
    float turned = (-Inner + sqrt(Inner * Inner + 2 * b * along)) / b;
    float r = Inner + b * turned;
    float3 at = float3(cos(turned) * r, 0, sin(turned) * r);
    float3 inward = float3(-cos(turned), 0, -sin(turned));

    UiPlane p;
    uint how = rolled(t, 20, 10);
    if (how < 6)
        p = UiPlane.upright(at, inward, size, scale, topLeft);
    else if (how < 8)
    {
        float tip = 0.3 + 0.35 * random(uint3(uint(max(seed, 0)) + 1u, t, 21));
        float3 middle = at - float3(0, 700 + float(rolled(t, 22, 900)) + standing.y * 0.5, 0);
        p = UiPlane.tilted(middle, inward, tip, size, scale, topLeft);
    }
    else
        p = UiPlane.flat(at - float3(0, 1, 0), inward, size, scale, topLeft);
    placed[t] = p;

    float2 screenSize = view[0].size;
    if (!p.visibleTo(eyeOn(screenSize), screenSize, standing, depthOut(branches[t].y + 2)))
        return;

    QuadPages qp = wallPages();
    for (uint m = 0; m < Looks; m++)
    {
        uint2 rng = towerLooks[t * Looks + m];
        qp.emit(m, rng.x, rng.y);
    }
}
