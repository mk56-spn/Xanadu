module editor.perf_lanes;
use engine.text;
import xanadu.art;

// The shader IDE's PERF lanes (HostCore/Tools/ShaderEditing/PerfLanesView.cs): up to 8 passes' GPU timings over the
// last PerfHistory sixtieths of a second (10 s, whatever the frame rate), each a filled sparkline in a lane of its own.
// The host sends every lane's ring (`perfHistory`, lane * PerfHistory + ring index, in ms), its colour (`perfColours`)
// and its ms line (`perfMarks`, a round value; the lane's top is twice it). PerfHistory is PerfTracker.HistoryLength.
public component PerfLanes {
    /// The lanes shown, of those sent.
    int laneCount;
    /// The ring's newest index, 0..PerfHistory-1.
    int head;
    /// The selected lane, or -1.
    int selected = -1;
}

public const int PerfHistory = 600;

inbox float perfHistory;
inbox float4 perfColours;
inbox float perfMarks;

/// Lane `lane`'s timing `age` slots after the oldest one shown.
float perfAt(PerfLanes p, int lane, int age)
{
    int at = (p.head - (PerfHistory - 1 - age) + PerfHistory) % PerfHistory;
    return perfHistory[lane * PerfHistory + at];
}

float3 perfShaded(PerfLanes p, int lanes, float2 uv, float2 size)
{
    float fy = uv.y * float(lanes);
    int lane = clamp(int(floor(fy)), 0, lanes - 1);
    float ly = frac(fy); // 0 top .. 1 bottom inside the lane
    float laneH = size.y / float(lanes);

    float3 col = (lane & 1) == 0 ? float3(0.08, 0.09, 0.11) : float3(0.10, 0.11, 0.14);
    if (lane == p.selected)
        col += float3(0.04, 0.06, 0.09);

    // Subtle divider between lanes.
    if (ly * laneH < 1.0)
        col = float3(0.18, 0.20, 0.25);

    float mark = max(perfMarks[lane], 0.0001);
    float peak = mark * 2.0;
    float fx = uv.x * float(PerfHistory - 1);
    int a0 = clamp(int(floor(fx)), 0, PerfHistory - 2);
    float t = fx - float(a0);
    float v0 = saturate(perfAt(p, lane, a0) / peak);
    float v1 = saturate(perfAt(p, lane, a0 + 1) / peak);

    float y0 = (0.92 - v0 * 0.78) * laneH;
    float y1 = (0.92 - v1 * 0.78) * laneH;
    float py = ly * laneH;
    float yAt = lerp(y0, y1, t);
    float dx = max(size.x / float(PerfHistory - 1), 1.0);
    float slope = (y1 - y0) / dx;

    float3 accent = perfColours[lane].rgb;
    if (py > yAt && py < laneH * 0.94)
        col = lerp(col, accent, 0.20);
    // The ms line, dashed, halfway up, with its value at its left end.
    float markY = (0.92 - 0.5 * 0.78) * laneH;
    float px = uv.x * size.x;
    if (abs(py - markY) < 0.5 && frac(px / 8.0) < 0.5)
        col = lerp(col, float3(0.55, 0.58, 0.66), 0.6);
    float labelHeight = clamp(laneH * 0.18, 10.0, 14.0);
    // The label's line is labelHeight tall, centred just over the ms line.
    float em = labelHeight * TextEm / TextLineHeight;
    float top = markY - labelHeight * 1.1;
    if (px < 90.0 && py >= top && py < top + labelHeight)
    {
        TextLine value;
        textClear(value);
        value.mono = 0u;
        textFixed(value, mark, uint(clamp(ceil(-log10(mark) - 1e-3), 0.0, 4.0)));
        textPut(value, 32u);
        textPut(value, 109u); // m
        textPut(value, 115u); // s
        float ink = textInk(value, float2(px - 6.0, py - top), em);
        col = lerp(col, float3(0.62, 0.66, 0.74), ink);
    }

    return lerp(col, accent, curveCoverage(py - yAt, slope, 1.1));
}

system perf_lanes_look
    each fragment px of entity e (in PerfLanes p)
{
    float2 size = max(px.rectSize, float2(1.0, 1.0));
    int lanes = clamp(p.laneCount, 0, min(8, int(perfMarks.count)));
    float3 col = lanes <= 0 ? float3(0.08, 0.09, 0.11) : perfShaded(p, lanes, px.uv, size);
    merge float4(col, 1.0) into e.target with blend mix;
}
