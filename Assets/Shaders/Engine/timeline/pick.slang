// What the pointer is on, on a timeline (UI/Systems/Timeline/TimelineInputSystem.cs reads it back): the parts of the
// panel it is in, the lane under it, and the item a press there takes, among the fixed items (event flags, loop ends)
// and among those on that lane. Markers in a group go to the nearest within reach, a span to its first in the group;
// the first group with anything in reach wins. And, while a box is dragged, every selectable item it touches.

/// Something a press can take: when it is, how far either side it still takes a press, and where.
struct Pickable
{
    float4 time;   // from ms, to ms, reach (pixels either side), size (half its drawn marker, which a box must touch)
    float4 area;   // a fixed one's: min x, y, max x, y
    uint4 what;    // its lane + 1 (0 fixed), its group's rank (first in the list first), SPAN | SELECTABLE, spare
};

static const uint SPAN = 1, SELECTABLE = 2;
static const uint NONE = 0xFFFFFFFF;

[Host] List<Pickable> pickables;
[Default(0)] uniform int pickableCount;

/// The pointer, and where the panel's parts are (min x, y, max x, y; empty for a part it hasn't).
uniform float2 pointer;
uniform float4 panel;
uniform float4 scrubBand;
uniform float4 timeBar;
uniform float4 rowBar;
uniform float4 body;
uniform float4 labels;
/// The rows: how tall one is, the first shown, how many fit, how many there are.
[Default(1, 0, 0, 0)] uniform float4 rows;
/// The box being dragged, in content space (as if nothing were scrolled); empty when none.
uniform float4 box;
/// Which of the host's sends this is, so it knows which items the answer names.
[Default(0)] uniform int stamp;

/// Read back (UI/Systems/Timeline/TimelinePicks.cs): the bands the pointer is in (bits: panel 1, scrub band 2, time
/// bar 4, row bar 8, body 16), the lane under it or NONE, and the fixed and lane winners' keys; their items and parts;
/// the box's far corner and the stamp; the pointer and the box's near corner.
[Reported] [Size(4)] List<uint4> picked;
/// How many items the box touches, then them.
[Reported] List<uint> covered;

static const uint PANEL = 1, SCRUB = 2, TIME_BAR = 4, ROW_BAR = 8, BODY = 16;

bool inRect(float2 p, float4 r) { return p.x >= r.x && p.y >= r.y && p.x < r.z && p.y < r.w; }

bool touches(float4 a, float4 b) { return a.x <= b.z && b.x <= a.z && a.y <= b.w && b.y <= a.w; }

/// The lane under the pointer, in the labels or the body (TimelineLanes.LaneAt), or NONE.
uint laneAt(float2 p)
{
    float height = max(rows.x, 1e-3);
    if (p.x < labels.x || p.x > body.z || p.y < body.y || p.y >= body.y + rows.z * height)
        return NONE;
    uint lane = uint(rows.y) + uint((p.y - body.y) / height);
    return lane < uint(rows.w) ? lane : NONE;
}

/// Whether a lane is on screen.
bool laneShown(uint lane) { return lane >= uint(rows.y) && lane < uint(rows.y + rows.z) && lane < uint(rows.w); }

/// Which of the winners' slots (0 fixed, 1 lane) an item competes in, and whether the pointer can take it there.
bool inPlay(Pickable it, out uint slot)
{
    slot = it.what.x == 0 ? 0 : 1;
    if (slot == 0)
        return inRect(pointer, it.area);
    uint lane = it.what.x - 1;
    return lane == laneAt(pointer) && laneShown(lane) && inRect(pointer, body);
}

/// How far the pointer is from an item, in 1/100 pixels plus one (0 for a span it is within reach of); NONE out of reach.
uint distanceTo(Pickable it)
{
    if ((it.what.z & SPAN) != 0)
    {
        float left = xOf(it.time.x), right = xOf(it.time.y);
        return pointer.x >= left - it.time.z && pointer.x <= right + it.time.z ? 0 : NONE;
    }
    float d = abs(pointer.x - xOf(it.time.x));
    return d <= it.time.z ? 1 + min(uint(d * 100), 0xFFFE) : NONE;
}

/// Each row of `picked` before the bids: the bands and lane, no winners yet, and what was asked about.
[Pass(over: 4)]
void clearPick(uint i)
{
    uint bands = (inRect(pointer, panel) ? PANEL : 0) | (inRect(pointer, scrubBand) ? SCRUB : 0) |
        (inRect(pointer, timeBar) ? TIME_BAR : 0) | (inRect(pointer, rowBar) ? ROW_BAR : 0) | (inRect(pointer, body) ? BODY : 0);
    if (i == 0)
        picked[0] = uint4(bands, laneAt(pointer), NONE, NONE);
    else if (i == 1)
        picked[1] = uint4(NONE, NONE, 0, 0);
    else if (i == 2)
        picked[2] = uint4(asuint(box.z), asuint(box.w), uint(stamp), 0);
    else
        picked[3] = uint4(asuint(pointer.x), asuint(pointer.y), asuint(box.x), asuint(box.y));
    if (i == 0)
        covered[0] = 0;
}

/// Each item in play bids its group's rank, then how near it is: the lowest wins its slot.
[Pass(over: pickableCount)]
void bid(uint i)
{
    Pickable it = pickables[i];
    uint slot, d = distanceTo(it);
    if (d == NONE || !inPlay(it, slot))
        return;
    InterlockedMin(picked[0][2 + slot], it.what.y << 16 | min(d, 0xFFFF));
}

/// Among the items whose bid won, a span's first and a marker's last take it.
[Pass(over: pickableCount)]
void name(uint i)
{
    Pickable it = pickables[i];
    uint slot, d = distanceTo(it);
    if (d == NONE || !inPlay(it, slot) || (it.what.y << 16 | min(d, 0xFFFF)) != picked[0][2 + slot])
        return;
    InterlockedMin(picked[1][slot], (it.what.z & SPAN) != 0 ? i : 0x7FFFFFFF - i);
}

/// Each winner's item, and the part of a span it took: 0 its body, 1 its start, 2 its end (TimelineGrab.Span).
[Pass(over: 2)]
void part(uint slot)
{
    uint tie = picked[1][slot];
    if (tie == NONE)
        return;
    uint i = tie >= 0x40000000 ? 0x7FFFFFFF - tie : tie;
    picked[1][slot] = i;
    Pickable it = pickables[i];
    uint grabbed = 0;
    if ((it.what.z & SPAN) != 0)
    {
        float left = xOf(it.time.x), right = xOf(it.time.y);
        float toLeft = abs(pointer.x - left), toRight = abs(pointer.x - right);
        if (min(toLeft, toRight) <= it.time.z)
            grabbed = toLeft <= toRight ? 1 : 2;
    }
    picked[1][2 + slot] = grabbed;
}

/// Every selectable item in the window whose marker the box touches: a lane item's sits in the middle of its row,
/// a fixed one's in the middle of its area, both as if nothing were scrolled (TimelineInputSystem.Covered).
[Pass(over: pickableCount)]
void cover(uint i)
{
    Pickable it = pickables[i];
    if (box.z <= box.x || (it.what.z & SELECTABLE) == 0 || !shows(it.time.x))
        return;
    float middle;
    if (it.what.x > 0)
    {
        float4 row = float4(body.x, body.y + (it.what.x - 1) * rows.x, body.z, body.y + it.what.x * rows.x);
        if (!touches(box, row))
            return;
        middle = (row.y + row.w) * 0.5;
    }
    else
    {
        middle = (it.area.y + it.area.w) * 0.5 + rows.y * rows.x;
    }
    float2 c = float2(xOf(it.time.x), middle);
    if (!touches(box, float4(c - it.time.w, c + it.time.w)))
        return;
    uint at;
    InterlockedAdd(covered[0], 1, at);
    covered[1 + at] = i;
}

void graph()
{
    clearPick();
    bid();
    name();
    part();
    cover();
    marked(frame);
}
