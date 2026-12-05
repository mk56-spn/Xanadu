// A task stage before a mesh draw: 48 cells in an 8 x 6 grid are weighed in task workgroups (32 a
// workgroup), each cell asking `pick` how many mesh workgroups it launches. A wave sweeps the grid:
// cells it is under launch none, the rest one to three stars (`m.nth` tells them apart). The
// device layer runs `pick` as a real task stage in front of the mesh stage (HostCore/Native/device_layer.c).
import xanadu;

/// How fast the wave crosses, in cells a second.
uniform float sweep = 1.5;
/// Most stars a cell launches.
uniform int most = 3;

/// How many stars cell c launches: none under the wave, else 1 to `most`.
uint pick(Cell c)
{
    float wave = frac((time * sweep - float(c.at.x) - 0.5 * float(c.at.y)) / 10.0);
    return wave < 0.3 ? 0 : 1 + c.index % uint(max(most, 1));
}

system star launch grid(8, 6) cell c count pick(c) each meshlet m (13 corners, 12 triangles)
{
    uint k = m.thread;
    float2 size = m.corner.rest.size;
    float2 cellSize = size / float2(8, 6);
    // Launch n of a cell: round its middle, each a third of the way round from the last.
    float2 middle = (float2(c.at) + 0.5) * cellSize;
    float turnAround = float(m.nth) * TAU / 3.0 + time;
    middle += (m.nth == 0 ? 0.0 : 0.22) * min(cellSize.x, cellSize.y) * float2(cos(turnAround), sin(turnAround));
    float reach = (m.nth == 0 ? 0.3 : 0.16) * min(cellSize.x, cellSize.y) * (k % 2 == 1 ? 1.0 : 0.45);
    float turn = time + float(k) * PI / 6.0;
    m.place((middle + reach * float2(cos(turn), sin(turn))) / size);
    if (k == 0)
        m.place(middle / size);
    m.corner.colour = float4(colours.hue(float(c.index) / 48 + 0.1 * float(m.nth)).rgb, 1);
    m.triangle = uint3(0, 1 + k, 1 + (k + 1) % 12);
    raster m

    each fragment ItemInput f
    {
        merge f.colour into frame;
    }
}
