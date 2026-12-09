module game.swarm.grid;
use game.swarm.swarm;

// ── The grid ────────────────────────────────────────────────────────────────────────────────────────────────────────

/// A thread a cell: empty it.
system swarm_grid_clear
    after swarm_start
    each c < SwarmCells
{
    list uint fill[SwarmCells];
    fill[c] = 0u;
}

/// A thread a foe: counted, and filed in its cell with its place, size and id, its hits this frame zeroed.
system swarm_grid_fill
    after swarm_grid_clear
    each entity e (in Motion m, in Radius r, inout Bucket b) with SwarmFoe
{
    list float4 foes[32640];   // SwarmCells * SwarmPerCell: x, y, radius, id (as bits)
    list uint hits[32640];     // damage dealt to it this frame

    InterlockedAdd(swarm_start.state[11], 1u);
    uint2 cell = swarmCellAt(m.at);
    uint c = cell.y * SwarmColumns + cell.x;
    uint slot;
    InterlockedAdd(swarm_grid_clear.fill[c], 1u, slot);
    if (slot >= SwarmPerCell) {
        b.slot = SwarmNoSlot;
        return;
    }
    uint i = c * SwarmPerCell + slot;
    foes[i] = float4(m.at, r.r, asfloat(e.id));
    hits[i] = 0u;
    b.slot = i;
}
