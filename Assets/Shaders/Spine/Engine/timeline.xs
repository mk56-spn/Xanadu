module engine.timeline;

public struct Pickable {
    float4 timeRange; // fromMs, toMs, reach, halfMarker
    float4 area;      // minX, minY, maxX, maxY
    uint4 what;       // lane+1, groupRank, flags, spare
}

public struct TimelinePickOut {
    uint4 bandsAndWinners;
    uint4 itemAndPart;
}

inbox Pickable timelinePickables[4096];
outbox TimelinePickOut timelinePicked[4];

system timeline_clear once
{
    TimelinePickOut* dst = _spineOutbox_timelinePicked();
    dst[0].bandsAndWinners = uint4(0u, 0xFFFFFFFFu, 0xFFFFFFFFu, 0xFFFFFFFFu);
    dst[0].itemAndPart = uint4(0xFFFFFFFFu, 0xFFFFFFFFu, 0u, 0u);
}

system timeline_bid after timeline_clear
    each i < 4096
{
    Pickable* items = _spineInbox_timelinePickables();
    Pickable it = items[i];
    if (it.timeRange.z <= 0.0)
        return;
    TimelinePickOut* dst = _spineOutbox_timelinePicked();
    InterlockedMin(dst[0].bandsAndWinners.z, (it.what.y << 16) | (i & 0xFFFFu));
}
