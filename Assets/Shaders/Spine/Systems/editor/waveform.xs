module editor.waveform;
use look;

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
