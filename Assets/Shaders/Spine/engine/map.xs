module engine.map;
using engine.scene as scene;

// Maps too big to be there all at once: a grid of cells, each a scene file of its own, of which only those around a point are in the world.
//
//   scene Ridge = "maps/ridge";                       // Assets/Scenes/maps/ridge/<column>_<row>.xscene
//   void Start() { map.open(Ridge, float2(1920, 1080), 1); }
//   void Follow(in place.Position p, Player) { map.follow(p.position.xy); }
//
// Cell 0, 0 goes from the world's origin right and down by one cell's size. A cell without a file is empty. Cells come in over a few frames
// each, the nearest first, so `near` must be wide enough for how fast the point moves: `isThere` says whether a place has come in yet.
// A cell unloaded and loaded again is as its file has it: what must be remembered belongs to an entity in no cell.

const uint CellBit = 0x40000000;
/// The table holds a cell at its column and row modulo this, so two that are kept never meet in it: 2 * (near + 1) + 1 at most.
const uint Side = 9;
/// Cells asked for in one frame, at most.
const uint AsksAFrame = 4;

/// The map that is open. A game may read it; the functions below set it.
public singleton Map { uint file; float2 size; int near; float2 point; bool on; }
/// The cell each place of the table holds, 0 for none, and how many loads of its place have been asked for and not been heard of.
singleton Cells { uint held[Side * Side]; int coming[Side * Side]; }

/// Opens a map: the cells within `near` (1 to 3) of the one `follow` was last told are loaded.
public void open(uint file, float2 size, int near) { Map.file = file; Map.size = size; Map.near = clamp(near, 1, 3); Map.on = true; }
/// Unloads all of the map that is there.
public void close() { Map.on = false; }
/// Where the player or the camera is.
public void follow(float2 point) { Map.point = point; }

public int2 cellAt(float2 point) { return int2(floor(point / Map.size)); }
/// A cell's number, both its file's and its scene's: an entity with SceneId(cellOf(Ridge, c)) is in the cell, and `save` writes it.
public uint cellOf(uint file, int2 cell) { return CellBit | ((file & 63) << 24) | ((uint(cell.x) & 0xFFF) << 12) | (uint(cell.y) & 0xFFF); }
public void save(uint file, int2 cell) { scene.save(cellOf(file, cell), cellOf(file, cell)); }

int2 cellOfNumber(uint number) { return int2(int(number << 8) >> 20, int(number << 20) >> 20); }
uint placeOf(int2 cell) { int2 at = ((cell % int(Side)) + int(Side)) % int(Side); return uint(at.y) * Side + uint(at.x); }

/// Whether the cell at a point is in the world, all of it.
public bool isThere(float2 point)
{
    int2 cell = cellAt(point);
    uint i = placeOf(cell);
    return Map.on && Cells.held[i] == cellOf(Map.file, cell) && Cells.coming[i] == 0;
}

void BeforeFrame() { Hear(); HearBad(); Stream(); }

bool isCell(uint file) { return !scene.isSlot(file) && (file & CellBit) != 0; }
void Hear(scene.Loaded l) { if (isCell(l.file)) Cells.coming[placeOf(cellOfNumber(l.file))] -= 1; }
/// A broken cell is as good as empty: the log says so, and nobody waits for it for ever.
void HearBad(scene.Failed f) { if (isCell(f.file)) Cells.coming[placeOf(cellOfNumber(f.file))] -= 1; }

/// Lets go of the cells further than one past `near`, then asks for those missing, the nearest first.
void Stream()
{
    int2 at = Map.on ? cellAt(Map.point) : int2(0, 0);
    uint asks = 0;
    for (uint i = 0; i < Side * Side; i++) {
        uint held = Cells.held[i];
        if (held == 0) continue;
        int2 away = abs(cellOfNumber(held) - at);
        if (Map.on && ((held >> 24) & 63) == Map.file && max(away.x, away.y) <= Map.near + 1) continue;
        if (asks++ >= AsksAFrame) return;
        scene.unload(held);
        Cells.held[i] = 0;
    }
    if (!Map.on) return;
    for (int far = 0; far <= Map.near; far++)
        for (int y = -far; y <= far; y++)
            for (int x = -far; x <= far; x++) {
                if (max(abs(x), abs(y)) != far) continue;
                int2 cell = at + int2(x, y);
                uint id = cellOf(Map.file, cell), i = placeOf(cell);
                if (Cells.held[i] == id) continue;
                if (asks++ >= AsksAFrame) return;
                scene.load(id, id);
                Cells.held[i] = id;
                Cells.coming[i] += 1;
            }
}
