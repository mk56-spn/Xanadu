import xanadu;

static const uint POINTS = 12;
static const uint2 GRID = uint2(8, 6);
static const uint CELLS = 48;

// A task stage weighs every copy before any mesh workgroup runs. Here it launches
// none, one, two or three stars for a cell; launch says which of a copy's it is.
uint pick()
{
    float2 cell = float2(float(copy % GRID.x), float(copy / GRID.x));
    float wave = frac((time * 1.5 - cell.x - 0.5 * cell.y) / 10.0);
    return wave < 0.3 ? 0 : 1 + copy % 3;
}

[MeshDraw(13, 12, shade: look, task: pick, copies: 48)]
MeshPart star(MeshPart m)
{
    uint k = m.thread;
    float2 size = m.corner.rest.size;
    float2 cellSize = size / float2(GRID);
    float2 middle = (float2(float(copy % GRID.x), float(copy / GRID.x)) + 0.5) * cellSize;

    // Launch 0 sits in the cell's middle; the others ring round it, each a third on.
    float around = float(launch) * TAU / 3.0 + time;
    middle += launch == 0 ? float2(0) : 0.22 * min(cellSize.x, cellSize.y) * float2(cos(around), sin(around));
    float reach = (launch == 0 ? 0.3 : 0.16) * min(cellSize.x, cellSize.y) * (k % 2 == 1 ? 1.0 : 0.45);
    float turn = time + float(k) * TAU / POINTS;
    m.at((k == 0 ? middle : middle + reach * float2(cos(turn), sin(turn))) / size);
    m.corner.colour = float4(colours.hue(float(copy) / float(CELLS) + 0.1 * float(launch)).rgb, 1.0);
    m.triangle = uint3(0, 1 + k, 1 + (k + 1) % POINTS);
    return m;
}

float4 look(ItemInput i) { return i.colour; }

void graph() { star(frame); }
