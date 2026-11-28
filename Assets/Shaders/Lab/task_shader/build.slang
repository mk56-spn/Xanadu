// A task stage before a mesh draw: 48 cells in an 8 x 6 grid are weighed in task workgroups (32 a
// workgroup), each cell asking `pick` how many mesh workgroups it launches. A wave sweeps the grid:
// cells it is under launch none, the rest one to three stars (`launch` tells them apart). The
// device layer runs `pick` as a real task stage in front of the mesh stage (HostCore/Native/device_layer.c).
import xanadu;

static const uint2 GRID = uint2(8, 6);
static const uint CELLS = 48;

/// How fast the wave crosses, in cells a second.
[Default(1.5)] uniform float sweep;
/// Most stars a cell launches.
[Default(3)] uniform int most;

uint2 cellOf(uint c) { return uint2(c % GRID.x, c / GRID.x); }

/// How many stars cell `copy` launches: none under the wave, else 1 to `most`.
uint pick()
{
    uint2 cell = cellOf(copy);
    float wave = frac((time * sweep - float(cell.x) - 0.5 * float(cell.y)) / 10.0);
    return wave < 0.3 ? 0 : 1 + copy % uint(max(most, 1));
}

[MeshDraw(13, 12, shade: look, task: pick, copies: CELLS)]
MeshPart star(MeshPart m)
{
    uint k = m.thread;
    float2 size = m.corner.rest.size;
    float2 cellSize = size / float2(GRID);
    // Launch n of a cell: round its middle, each a third of the way round from the last.
    float2 middle = (float2(cellOf(copy)) + 0.5) * cellSize;
    float turnAround = float(launch) * TAU / 3.0 + time;
    middle += (launch == 0 ? 0.0 : 0.22) * min(cellSize.x, cellSize.y) * float2(cos(turnAround), sin(turnAround));
    float reach = (launch == 0 ? 0.3 : 0.16) * min(cellSize.x, cellSize.y) * (k % 2 == 1 ? 1.0 : 0.45);
    float turn = time + float(k) * PI / 6.0;
    m.place((middle + reach * float2(cos(turn), sin(turn))) / size);
    if (k == 0)
        m.place(middle / size);
    m.corner.colour = float4(colours.hue(float(copy) / CELLS + 0.1 * float(launch)).rgb, 1);
    m.triangle = uint3(0, 1 + k, 1 + (k + 1) % 12);
    return m;
}

float4 look(ItemInput i) { return i.colour; }

void graph() { star(frame); }
