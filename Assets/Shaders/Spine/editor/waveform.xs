module editor.waveform;
use engine.item;

// The song on the editor's timeline, drawn as one quad over the ruler (Systems/Editor/EditorWaveformDrawer.cs). The
// `sums` texture holds the three bands' running sums (WaveformData.RunningSums), one step a texel, R/G/B = low/mid/
// high, rows of data.z texels. Each pixel finds its column, a fixed multiple of time, averages each band over it from
// two sums apiece (as WaveformData.Average does), and shows the shortest band that reaches it, so the bands read as
// overlaid bars, tallest behind.
public component Waveform {
    /// The running sums, as a bindless texture index.
    uint sums;
    /// Window start and end (ms), ms per column, audio lag (ms).
    float4 window;
    /// Steps per ms, steps, texels per row of the sums texture.
    float3 data;
    /// Ruler height (px), tallest half-bar (px), mid scale, high scale.
    float4 box;
    float4 low;
    float4 mid;
    float4 high;
}

float3 waveSumsAt(Waveform w, int index, int row) { return loadTexture(w.sums, int2(index % row, index / row)).rgb; }

// The running sums at a time, between steps by how far into the step it is.
float3 waveRunningAt(Waveform w, float timeMs)
{
    float steps = w.data.y;
    int row = max(int(w.data.z), 1);
    float position = clamp(timeMs * w.data.x, 0.0, steps);
    int step = min(int(position), int(steps) - 1);
    float3 a = waveSumsAt(w, step, row);
    float3 b = waveSumsAt(w, step + 1, row);
    return a + (b - a) * (position - float(step));
}

system waveform_look
    each fragment px of entity e (in Waveform w, in Modulate m)
{
    float at = lerp(w.window.x, w.window.y, px.uv.x);
    float column = floor(at / w.window.z);
    float start = column * w.window.z + w.window.w;
    float end = start + w.window.z;

    float3 average = (waveRunningAt(w, end) - waveRunningAt(w, start)) / (w.window.z * w.data.x);
    float3 half = average * float3(1.0, w.box.z, w.box.w) * w.box.y;
    float y = abs((px.uv.y - 0.5) * w.box.x);

    // The shortest band covering the pixel is the one on top; on a tie the later band, as drawn last.
    float4 shown = float4(0.0, 0.0, 0.0, 0.0);
    float shortest = 1e30;
    if (half.x >= 0.5 && y <= half.x && half.x <= shortest) { shortest = half.x; shown = w.low; }
    if (half.y >= 0.5 && y <= half.y && half.y <= shortest) { shortest = half.y; shown = w.mid; }
    if (half.z >= 0.5 && y <= half.z && half.z <= shortest) { shortest = half.z; shown = w.high; }
    merge shown * m.colour into e.target with blend mix;
}
