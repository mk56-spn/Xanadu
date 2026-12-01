// The shader IDE's PERF lanes (HostCore/Tools/ShaderEditing/PerfLanesView.cs): draws up to 8
// per-pass GPU timing lanes over the last HISTORY sixtieths of a second (10 s, whatever the frame rate) as filled sparklines.
// HISTORY is PerfTracker.HistoryLength.
import xanadu;

static const int HISTORY = 600;

[Host] [Size(4800)] List<float> history; // lane * HISTORY + ringIndex (ms)
[Host] [Size(8)] List<float4> colours;   // lane colour
[Host] [Size(8)] List<float> marks;      // per-lane ms line, a round value; the lane's top is twice it
[Default(0)] uniform float laneCount;
[Default(0)] uniform float head;         // newest ring index (0..HISTORY-1)
[Default(-1)] uniform float selected;    // selected lane index or -1

Image<float4> shown;

float sampleAt(int lane, int age)
{
    int idx = (int(round(head)) - (HISTORY - 1 - age) + HISTORY) % HISTORY;
    return history[lane * HISTORY + idx];
}

[Pixels]
void draw(ItemInput i, Canvas canvas)
{
    float2 size = max(canvas.size, float2(1));
    float2 uv = (canvas.centred / size) + 0.5;
    int lanes = clamp(int(round(laneCount)), 0, 8);
    if (lanes <= 0)
    {
        shown[group.pixel] = float4(0.08, 0.09, 0.11, 1);
        return;
    }

    float fy = uv.y * float(lanes);
    int lane = clamp(int(floor(fy)), 0, lanes - 1);
    float ly = frac(fy); // 0 top .. 1 bottom inside the lane
    float laneH = size.y / float(lanes);

    float3 col = (lane & 1) == 0 ? float3(0.08, 0.09, 0.11) : float3(0.10, 0.11, 0.14);
    if (abs(float(lane) - selected) < 0.25)
        col += float3(0.04, 0.06, 0.09);

    // Subtle divider between lanes.
    if (ly * laneH < 1.0)
        col = float3(0.18, 0.20, 0.25);

    float mark = max(marks[lane], 0.0001);
    float peak = mark * 2.0;
    float fx = uv.x * float(HISTORY - 1);
    int a0 = clamp(int(floor(fx)), 0, HISTORY - 2);
    float t = fx - float(a0);
    float v0 = saturate(sampleAt(lane, a0) / peak);
    float v1 = saturate(sampleAt(lane, a0 + 1) / peak);

    float y0 = (0.92 - v0 * 0.78) * laneH;
    float y1 = (0.92 - v1 * 0.78) * laneH;
    float py = ly * laneH;
    float yAt = lerp(y0, y1, t);
    float dx = max(size.x / float(HISTORY - 1), 1.0);
    float slope = abs(y1 - y0) / dx;
    float dist = abs(py - yAt) / sqrt(1.0 + slope * slope);

    float3 accent = colours[lane].rgb;
    if (py > yAt && py < laneH * 0.94)
        col = lerp(col, accent, 0.20);
    // The ms line, dashed, halfway up, with its value at its left end.
    float markY = (0.92 - 0.5 * 0.78) * laneH;
    float px = uv.x * size.x;
    if (abs(py - markY) < 0.5 && frac(px / 8.0) < 0.5)
        col = lerp(col, float3(0.55, 0.58, 0.66), 0.6);
    float labelHeight = clamp(laneH * 0.18, 10.0, 14.0);
    if (px < 90.0 && abs(py - (markY - labelHeight * 0.6)) < labelHeight)
    {
        uint decimals = uint(clamp(ceil(-log10(mark) - 1e-3), 0.0, 4.0));
        Text value = Text().appended(mark, decimals).appended(text(" ms"));
        float2 at = float2(px - 6.0 - float(value.count) * labelHeight * 0.28, py - (markY - labelHeight * 0.6));
        float edge = Label(value, labelHeight).distance(at);
        col = lerp(col, float3(0.62, 0.66, 0.74), saturate(0.5 - edge));
    }

    col = lerp(col, accent, smoothstep(1.8, 0.4, dist));

    shown[group.pixel] = float4(col, 1);
}

void graph()
{
    draw();
    present(shown);
}
