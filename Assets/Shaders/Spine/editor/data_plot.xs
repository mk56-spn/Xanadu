module editor.data_plot;
import xanadu.art;

// The shader IDE's numeric plot (HostCore/Tools/ShaderEditing/DataPlotView.cs): a line or bar plot of up to 64 numeric
// samples the host sends from a watched buffer's reported window (`plotSamples`, x = value).
public component DataPlot {
    /// The samples shown, of those sent.
    float count;
    float lo;
    float hi = 1;
    /// 0 = line, 1 = bars.
    float kind;
}

inbox float4 plotSamples;

float plotY(float v, float lo, float span) { return 1.0 - saturate((v - lo) / span) * 0.86 - 0.07; }

float3 plotted(DataPlot p, uint sent, float2 uv, float2 size)
{
    float3 col = float3(0.08, 0.09, 0.11);

    // Subtle horizontal grid lines at 25%, 50%, 75%.
    float g = min(min(abs(uv.y - 0.25), abs(uv.y - 0.5)), abs(uv.y - 0.75)) * size.y;
    col = lerp(col, float3(0.15, 0.17, 0.21), smoothstep(1.2, 0.0, g));

    int n = min(int(round(p.count)), int(sent));
    if (n <= 0)
        return col;

    float span = max(p.hi - p.lo, 1e-5);

    // Zero line when 0 is in range.
    if (p.lo < 0.0 && p.hi > 0.0)
    {
        float zy = abs(uv.y - plotY(0.0, p.lo, span)) * size.y;
        col = lerp(col, float3(0.28, 0.32, 0.40), smoothstep(1.4, 0.0, zy));
    }

    float3 accent = float3(0.35, 0.74, 1.0);
    if (p.kind > 0.5)
    {
        int idx = clamp(int(floor(uv.x * float(n))), 0, n - 1);
        float barY = plotY(plotSamples[idx].x, p.lo, span);
        float baseY = p.lo < 0.0 && p.hi > 0.0 ? plotY(0.0, p.lo, span) : 0.93;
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
        float y0 = plotY(plotSamples[i0].x, p.lo, span) * size.y;
        float y1 = plotY(plotSamples[i0 + 1].x, p.lo, span) * size.y;
        float py = uv.y * size.y;
        float yAt = lerp(y0, y1, t);
        float slope = (y1 - y0) / max(size.x / float(n - 1), 1.0);
        col = lerp(col, accent, curveCoverage(py - yAt, slope, 1.25));
        // Subtle fill under curve.
        if (py > yAt && py < size.y * 0.93)
            col = lerp(col, accent, 0.12);
    }
    return col;
}

system data_plot_look
    each fragment px of entity e (in DataPlot p)
{
    merge float4(plotted(p, plotSamples.count, px.uv, max(px.rectSize, float2(1.0, 1.0))), 1.0) into e.target with blend mix;
}
