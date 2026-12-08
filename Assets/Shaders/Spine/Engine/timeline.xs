module engine.timeline;

// GPU Timeline Marks & Pointer Picker on the 3-Doll Spine:
// Doll 1 runs atomic pointer hit-testing into `timelinePicked` outbox;
// Doll 2 meshlet places time-axis marks (lines, playheads, keys, bars, gradients);
// Doll 3 shades crisp SDF marks with outlines and playhead tabs.

public component TimelineMark {
    float4 place;   // fromMs/x0, toMs/x1, topPx, bottomPx
    float4 colour;  // primary rgba
    float4 other;   // secondary colour/tab/pad
    uint4 look;     // kind (0=line,1=playhead,2=keySq,3=keyDia,4=keyCir,7=bar,9=grad), dataIdx, flags, widthBits
}

public struct TimelineAxis {
    float4 axis;     // startMs, endMs, leftPx, rightPx
    float4 pointer;  // px, py, boxX, boxY
    float4 panel;    // minX, minY, maxX, maxY
    float4 body;     // minX, minY, maxX, maxY
    float4 rows;     // rowHeight, firstRow, visibleRows, totalRows
}

public struct Pickable {
    float4 timeRange; // fromMs, toMs, reachPx, halfMarker
    float4 area;      // minX, minY, maxX, maxY
    uint4 what;       // lane+1 (0=fixed), groupRank, flags (1=SPAN,2=SELECTABLE), spare
}

public struct TimelinePickOut {
    uint4 bandsAndWinners; // bands, lane, fixedBid, laneBid
    uint4 itemAndPart;     // fixedItem, laneItem, part, stamp
}

inbox TimelineAxis timelineAxis[1];
inbox Pickable timelinePickables[4096];
outbox TimelinePickOut timelinePicked[4];

float tlXOf(float ms)
{
    float4 ax = timelineAxis[0].axis;
    return ax.z + (ms - ax.x) / max(ax.y - ax.x, 1e-6) * (ax.w - ax.z);
}

bool tlInRect(float2 p, float4 r)
{
    return p.x >= r.x && p.y >= r.y && p.x < r.z && p.y < r.w;
}

system timeline_clear once
{
    float2 ptr = timelineAxis[0].pointer.xy;
    float4 panel = timelineAxis[0].panel;
    float4 body = timelineAxis[0].body;
    float4 rows = timelineAxis[0].rows;
    uint bands = (tlInRect(ptr, panel) ? 1u : 0u) | (tlInRect(ptr, body) ? 16u : 0u);

    uint lane = 0xFFFFFFFFu;
    if (tlInRect(ptr, body) && rows.x > 1e-3)
    {
        uint l = uint(rows.y) + uint((ptr.y - body.y) / rows.x);
        if (l < uint(rows.w)) lane = l;
    }

    timelinePicked[0].bandsAndWinners = uint4(bands, lane, 0xFFFFFFFFu, 0xFFFFFFFFu);
    timelinePicked[0].itemAndPart = uint4(0xFFFFFFFFu, 0xFFFFFFFFu, 0u, 0u);
}

system timeline_bid after timeline_clear
    each i < 4096
{
    Pickable it = timelinePickables[i];
    if (it.timeRange.z <= 0.0)
        return;

    float2 ptr = timelineAxis[0].pointer.xy;
    uint slot = it.what.x == 0u ? 0u : 1u;
    if (slot == 0u)
    {
        if (!tlInRect(ptr, it.area)) return;
    }
    else
    {
        if ((it.what.x - 1u) != timelinePicked[0].bandsAndWinners.y) return;
    }

    uint dist = 0xFFFFFFFFu;
    if ((it.what.z & 1u) != 0u)
    {
        float l = tlXOf(it.timeRange.x);
        float r = tlXOf(it.timeRange.y);
        if (ptr.x >= l - it.timeRange.z && ptr.x <= r + it.timeRange.z)
            dist = 0u;
    }
    else
    {
        float d = abs(ptr.x - tlXOf(it.timeRange.x));
        if (d <= it.timeRange.z)
            dist = 1u + min(uint(d * 100.0), 0xFFFEu);
    }

    if (dist == 0xFFFFFFFFu)
        return;

    uint bid = (it.what.y << 16u) | min(dist, 0xFFFFu);
    if (slot == 0u)
        InterlockedMin(timelinePicked[0].bandsAndWinners.z, bid);
    else
        InterlockedMin(timelinePicked[0].bandsAndWinners.w, bid);
}

system timeline_mark_mesh
    each meshlet m (4 corners, 2 triangles) of entity e (in TimelineMark mk)
{
    m.setCounts(4u, 2u);
    if (_tid.x == 0u)
    {
        float x0 = (mk.look.z & 2u) != 0u ? mk.place.x : tlXOf(mk.place.x);
        float x1 = (mk.look.z & 2u) != 0u ? mk.place.y : tlXOf(mk.place.y);
        float w = max(asfloat(mk.look.w), 1.0);
        if (mk.look.x <= 4u)
        {
            float cx = x0;
            x0 = cx - w * 0.5 - 1.0;
            x1 = cx + w * 0.5 + 1.0;
        }
        float y0 = mk.place.z;
        float y1 = mk.place.w;
        float2 invScreen = 2.0 / max(screenSize, float2(1.0, 1.0));
        float2 sz = max(float2(x1 - x0, y1 - y0), float2(1.0, 1.0));

        m.setCorner(0u, float4(x0 * invScreen.x - 1.0, 1.0 - y0 * invScreen.y, 0.0, 1.0), float2(0.0, 0.0), float2(0.0, 0.0), sz, float3(0, 0, 0), float3(0, 0, 1));
        m.setCorner(1u, float4(x1 * invScreen.x - 1.0, 1.0 - y0 * invScreen.y, 0.0, 1.0), float2(1.0, 0.0), float2(sz.x, 0.0), sz, float3(0, 0, 0), float3(0, 0, 1));
        m.setCorner(2u, float4(x1 * invScreen.x - 1.0, 1.0 - y1 * invScreen.y, 0.0, 1.0), float2(1.0, 1.0), sz, sz, float3(0, 0, 0), float3(0, 0, 1));
        m.setCorner(3u, float4(x0 * invScreen.x - 1.0, 1.0 - y1 * invScreen.y, 0.0, 1.0), float2(0.0, 1.0), float2(0.0, sz.y), sz, float3(0, 0, 0), float3(0, 0, 1));
        m.setTriangle(0u, 0u, 1u, 2u);
        m.setTriangle(1u, 0u, 2u, 3u);
    }
    raster m;
}

system timeline_mark_frag
    each fragment px of entity e (in TimelineMark mk)
{
    uint kind = mk.look.x;
    float2 centered = px.uv * 2.0 - 1.0;
    float alpha = 1.0;
    if (kind == 3u) // KEY_DIAMOND
        alpha = saturate((1.0 - (abs(centered.x) + abs(centered.y))) * 6.0);
    else if (kind == 4u) // KEY_CIRCLE
        alpha = saturate((1.0 - length(centered)) * 6.0);

    float4 col = kind == 9u ? lerp(mk.colour, mk.other, px.uv.y) : mk.colour;
    merge float4(col.rgb, col.a * alpha) into e.target with blend mix;
}
