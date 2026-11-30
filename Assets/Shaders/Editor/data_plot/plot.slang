// The shader IDE's numeric plot (HostCore/Tools/ShaderEditing/DataPlotView.cs): draws a line or bar
// plot of up to 64 numeric samples fed by the host from a watched buffer's reported window.
import xanadu;

[Host] [Size(64)] List<float4> samples; // x = value
[Default(0)] uniform float count;
[Default(0)] uniform float lo;
[Default(1)] uniform float hi;
/// 0 = line, 1 = bars.
[Default(0)] uniform float kind;

Image<float4> shown;

float normY(float v, float lo, float span) { return 1.0 - saturate((v - lo) / span) * 0.86 - 0.07; }

[Pixels]
void draw(ItemInput i, Canvas canvas)
{
    float2 size = max(canvas.size, float2(1));
    float2 uv = (canvas.centred / size) + 0.5;
    float3 col = float3(0.08, 0.09, 0.11);

    // Subtle horizontal grid lines at 25%, 50%, 75%.
    float g = min(min(abs(uv.y - 0.25), abs(uv.y - 0.5)), abs(uv.y - 0.75)) * size.y;
    col = lerp(col, float3(0.15, 0.17, 0.21), smoothstep(1.2, 0.0, g));

    int n = int(round(count));
    if (n <= 0)
    {
        shown[group.pixel] = float4(col, 1);
        return;
    }

    float span = max(hi - lo, 1e-5);

    // Zero line when 0 is in range.
    if (lo < 0.0 && hi > 0.0)
    {
        float zy = abs(uv.y - normY(0.0, lo, span)) * size.y;
        col = lerp(col, float3(0.28, 0.32, 0.40), smoothstep(1.4, 0.0, zy));
    }

    float3 accent = float3(0.35, 0.74, 1.0);
    if (kind > 0.5)
    {
        int idx = clamp(int(floor(uv.x * float(n))), 0, n - 1);
        float barY = normY(samples[idx].x, lo, span);
        float baseY = lo < 0.0 && hi > 0.0 ? normY(0.0, lo, span) : 0.93;
        float top = min(barY, baseY), bot = max(barY, baseY);
        float cellX = frac(uv.x * float(n));
        if (uv.y >= top && uv.y <= bot && cellX > 0.12 && cellX < 0.88)
            col = lerp(col, accent, 0.78);
    }
    else if (n >= 2)
    {
        float fx = uv.x * float(n - 1);
        int i0 = clamp(int(floor(fx)), 0, n - 2);
        float t = fx - float(i0);
        float y0 = normY(samples[i0].x, lo, span) * size.y;
        float y1 = normY(samples[i0 + 1].x, lo, span) * size.y;
        float py = uv.y * size.y;
        float yAt = lerp(y0, y1, t);
        float slope = abs(y1 - y0) / max(size.x / float(n - 1), 1.0);
        float dist = abs(py - yAt) / sqrt(1.0 + slope * slope);
        col = lerp(col, accent, smoothstep(2.0, 0.5, dist));
        // Subtle fill under curve.
        if (py > yAt && py < size.y * 0.93)
            col = lerp(col, accent, 0.12);
    }

    shown[group.pixel] = float4(col, 1);
}

void graph()
{
    draw();
    present(shown);
}
