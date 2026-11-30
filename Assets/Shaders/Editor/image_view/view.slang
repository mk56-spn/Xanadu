// The shader IDE's image viewer (HostCore/Tools/ShaderEditing/DataImageView.cs): reads the frame's
// [Shared] watched image (Slang/WatchNodes.cs), latches it into a [Kept] image so it holds when the
// watched stack is paused, measures its range and the texel under the pointer, and presents it with
// channel isolation, auto range remap, false colour for uint ids, and zoom.
import xanadu;

static const uint MAX_W = 1280;
static const uint MAX_H = 720;

[Shared] [Size(MAX_W, MAX_H)] Image<float4> xanaduWatchImage;
[Shared] Stored<uint4> xanaduWatchImageInfo;

[Kept] [Size(MAX_W, MAX_H)] Image<float4> held;
Stored<uint4> heldInfo;         // (width, height, kind: 0 rgba / 1 uint / 2 float, lastFrame)
[Reported] Stored<float4> probe; // texel under cursor
[Reported] Stored<float4> stats; // (minVal, maxVal, width, height)
Image<float4> shown;

/// 0 RGBA, 1 R, 2 G, 3 B, 4 A, 5 false colour.
[Default(0)] uniform float mode;
/// 1 remaps [min..max] to [0..1]; 0 shows raw values.
[Default(0)] uniform float autoRange;
/// 0 fits the box; >0 scales by that factor around the centre.
[Default(0)] uniform float zoom;
/// Pointer UV in the viewer box (0..1); negative when outside.
[Default(-1, -1)] uniform float2 cursor;

/// Latches the shared watched image into `held` mid-frame (after the watched stack drew) whenever a new frame arrived.
[Pixels(over: held)]
void latch(ItemInput i, Canvas canvas)
{
    uint4 info = xanaduWatchImageInfo;
    // Reading sampleScreen keeps latch in the mid-frame stage so it always runs after screen-reading stacks (like dual_kawase).
    if (info.x == 0xFFFFFFFF)
        held[uint2(0)] = sampleScreen(i.screenUv);
    if (info.x == 0 || info.y == 0 || info.w == heldInfo.w)
        return;
    uint2 p = group.pixel;
    if (p.x < info.x && p.y < info.y)
        held[p] = xanaduWatchImage[p];
}

[Pixels]
void measure(ItemInput i, Canvas canvas)
{
    if (group.pixel.x != 0 || group.pixel.y != 0)
        return;
    uint4 info = xanaduWatchImageInfo;
    if (info.x > 0 && info.y > 0 && info.w != heldInfo.w)
        heldInfo = info;
    info = heldInfo;
    if (info.x == 0 || info.y == 0)
    {
        stats = float4(0, 1, 0, 0);
        probe = float4(0);
        return;
    }

    float lo = 1e30;
    float hi = -1e30;
    for (uint y = 0; y < 32; y++)
    {
        uint py = min((y * info.y) / 32, info.y - 1);
        for (uint x = 0; x < 32; x++)
        {
            uint px = min((x * info.x) / 32, info.x - 1);
            float4 t = held[uint2(px, py)];
            float v = mode == 2 ? t.g : mode == 3 ? t.b : mode == 4 ? t.a : t.r;
            lo = min(lo, v);
            hi = max(hi, v);
        }
    }
    stats = float4(lo, hi, float(info.x), float(info.y));

    if (cursor.x >= 0 && cursor.x <= 1 && cursor.y >= 0 && cursor.y <= 1)
    {
        uint2 tp = uint2(clamp(cursor * float2(info.xy), float2(0), float2(info.xy) - 1));
        probe = held[tp];
    }
}

/// Hash-based false colour for integer IDs or scalar heatmaps.
float3 falseColour(float v, uint kind, float lo, float hi)
{
    if (kind == 1)
    {
        uint id = uint(max(v, 0.0));
        if (id == 0)
            return float3(0.06, 0.07, 0.09);
        float h = frac(float(id * 2654435761u) / 4294967296.0);
        return colours.hotPink.hueShifted(h).rgb;
    }
    float t = saturate((v - lo) / max(hi - lo, 1e-5));
    float3 a = lerp(float3(0.05, 0.08, 0.22), float3(0.15, 0.72, 0.85), saturate(t * 2.0));
    return lerp(a, float3(1.0, 0.92, 0.45), saturate(t * 2.0 - 1.0));
}

[Pixels]
void draw(ItemInput i, Canvas canvas)
{
    uint4 info = heldInfo;
    float2 uv = (canvas.centred / max(canvas.size, float2(1))) + 0.5;
    float3 bg = float3(0.08, 0.09, 0.11);
    if (info.x == 0 || info.y == 0)
    {
        shown[group.pixel] = float4(bg, 1);
        return;
    }

    float2 imgSize = float2(info.xy);
    float fit = min(canvas.size.x / imgSize.x, canvas.size.y / imgSize.y);
    float scale = zoom > 0.5 ? zoom : fit;
    float2 drawn = imgSize * scale;
    float2 local = (canvas.centred + drawn * 0.5) / max(drawn, float2(1));
    if (local.x < 0 || local.x > 1 || local.y < 0 || local.y > 1)
    {
        shown[group.pixel] = float4(bg, 1);
        return;
    }

    uint2 tp = uint2(clamp(floor(local * imgSize), float2(0), imgSize - 1));
    float4 t = held[tp];
    float lo = stats.x, hi = stats.y;
    float span = max(hi - lo, 1e-5);

    float3 rgb;
    float alpha = 1.0;
    int m = int(round(mode));
    if (m == 5 || (m == 0 && info.z == 1))
        rgb = falseColour(t.r, info.z, lo, hi);
    else if (m == 1)
        rgb = float3(autoRange > 0.5 ? saturate((t.r - lo) / span) : saturate(t.r));
    else if (m == 2)
        rgb = float3(autoRange > 0.5 ? saturate((t.g - lo) / span) : saturate(t.g));
    else if (m == 3)
        rgb = float3(autoRange > 0.5 ? saturate((t.b - lo) / span) : saturate(t.b));
    else if (m == 4)
        rgb = float3(autoRange > 0.5 ? saturate((t.a - lo) / span) : saturate(t.a));
    else
    {
        rgb = autoRange > 0.5 ? saturate((t.rgb - lo) / span) : saturate(t.rgb);
        alpha = saturate(t.a);
    }

    // Checkerboard behind transparency.
    uint2 cell = uint2(floor(i.pixel / 8.0));
    float3 checker = ((cell.x + cell.y) & 1) == 0 ? float3(0.14, 0.15, 0.18) : float3(0.10, 0.11, 0.13);
    float3 finalRgb = lerp(checker, rgb, alpha);
    shown[group.pixel] = float4(finalRgb, 1);
}

void graph()
{
    latch();
    measure();
    draw();
    present(shown);
}
