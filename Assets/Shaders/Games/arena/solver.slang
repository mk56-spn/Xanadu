// Resident VRAM World Buffer & 4-Stage GPU Arena Layout Solver.
// Solves an entire 2560 x 2560 multi-tier arena into VRAM (`vramBoxes`, `arch`) once per map/biome load:
//   Stage 1: Structural zones (dais, spawn decks, central walkways/bridges, guaranteed lifts & catwalks)
//   Stage 2: Lane & corridor graph enforcement (keeps central cross-lanes, perimeter ring-road, and spawn sightlines clear)
//   Stage 3: 16-pass constraint relaxation (68-unit minimum strafing corridors, vertical clearance for overhanging bridges)
//   Stage 4: Vertical reachability solver (snaps orphan high ledges within jump distance of a lift, bridge, or step-block)

struct WorldBuffer
{
    uint loadedKey;         // (seed << 4) | (biome + 1) | (solveGen << 20); 0 forces initial solve
    uint archLoadedKey;     // matches loadedKey once walls & skyline are baked into VRAM
    uint solveGen;          // incremented by RE-SOLVE in menu
    uint activeBoxes;
    uint activeArch;
    uint reachableLedges;   // how many upper ledges/bridges passed vertical reachability
    uint solverIters;
    uint resolvedOverlaps;
    uint vramBytes;
    uint menuOpen;          // 1 when the interactive Arena Menu is open
    uint shadowsOff;        // 1 if toggled off from the Arena Menu
    uint aoOff;             // 1 if toggled off from the Arena Menu
    uint beatLightsOff;     // 1 if toggled off from the Arena Menu
    uint forceSolve;        // 1 to trigger a fresh constraint solve into VRAM
    uint hoveredBtn;        // currently hovered menu button id (0 = none)
    uint pad;
};

Stored<WorldBuffer> vramWorld;
[Size(MostBoxes)] List<Slab> vramBoxes;

uint wantedWorldKey() => ((mapSeed() & 0xFFFFu) << 4u) | (biomeNow() + 1u) | ((vramWorld.solveGen & 0xFFFu) << 20u);

bool effectiveShadows() => stencilShadows != 0 && vramWorld.shadowsOff == 0u;
float effectiveAo() => vramWorld.aoOff != 0u ? 0.0 : aoStrength;
float effectiveBeatLights() => vramWorld.beatLightsOff != 0u ? 0.0 : beatLights;

/// Horizontal edge-to-edge gap between two boxes in XZ (0 if overlapping).
float xzGap(Slab a, Slab b)
{
    float2 dx = max(max(a.lo.xz - b.hi.xz, b.lo.xz - a.hi.xz), float2(0.0));
    return length(dx);
}

[Pass(1, groups: 1)]
void solveWorld(uint i)
{
    WorldBuffer w = vramWorld;
    uint key = wantedWorldKey();
    if (w.loadedKey == key && w.forceSolve == 0u)
        return;

    uint bi = biomeNow();
    w.forceSolve = 0u;

    // Stage 1: Structural zones (Floor, Roof, 4 Walls, 2 SpawnPads, Dais, Walkways).
    uint active = 0u;
    for (uint k = 0; k < FirstPiece; k++)
    {
        Slab s = boxAt(k, 0.0);
        vramBoxes[k] = s;
        if (s.look != Gone)
            active++;
    }

    // Generate all 37 pieces in the +x +z quarter.
    Slab q[Pieces];
    uint qKind[Pieces];
    for (uint p = 0; p < Pieces; p++)
    {
        q[p] = piece(p, bi, 0.0);
        qKind[p] = pieceKind(p);
    }

    // Stage 2 & 3: 16-pass constraint relaxation + lane preservation.
    //   - Minimum 68-unit strafe corridor between ground-level obstacles
    //   - Keep central cross-lanes (x < 120 or z < 120) and spawn sightline corridor clear
    //   - Keep an open perimeter ring-road inside the walls (64 units from Inside)
    uint overlapsFixed = 0u;
    static const float MinCorridor = 68.0;
    for (uint iter = 0; iter < 16; iter++)
    {
        for (uint a = 0; a < Pieces; a++)
        {
            if (q[a].look == Gone)
                continue;
            float2 aMid = (q[a].lo.xz + q[a].hi.xz) * 0.5;
            float2 aHalf = (q[a].hi.xz - q[a].lo.xz) * 0.5;
            bool aHigh = q[a].hi.y <= -90.0;

            for (uint b = a + 1; b < Pieces; b++)
            {
                if (q[b].look == Gone)
                    continue;
                // Allow upper bridges/ledges to pass cleanly over lower ground cover with >= 64 units headroom.
                bool verticalClear = q[a].hi.y <= q[b].lo.y - 64.0 || q[b].hi.y <= q[a].lo.y - 64.0;
                if (verticalClear)
                    continue;
                float2 bMid = (q[b].lo.xz + q[b].hi.xz) * 0.5;
                float2 bHalf = (q[b].hi.xz - q[b].lo.xz) * 0.5;
                float2 delta = bMid - aMid;
                float2 need = aHalf + bHalf + float2(aHigh ? 36.0 : MinCorridor);
                float2 pen = need - abs(delta);
                if (pen.x > 0.0 && pen.y > 0.0)
                {
                    overlapsFixed++;
                    float2 push = pen.x < pen.y
                        ? float2((delta.x >= 0.0 ? 1.0 : -1.0) * pen.x * 0.52, 0.0)
                        : float2(0.0, (delta.y >= 0.0 ? 1.0 : -1.0) * pen.y * 0.52);
                    bool pinA = a < 6u;
                    bool pinB = b < 6u;
                    if (!pinA && !pinB)
                    {
                        q[a].lo.xz -= push * 0.5; q[a].hi.xz -= push * 0.5;
                        q[b].lo.xz += push * 0.5; q[b].hi.xz += push * 0.5;
                    }
                    else if (!pinB)
                    {
                        q[b].lo.xz += push; q[b].hi.xz += push;
                    }
                    else if (!pinA)
                    {
                        q[a].lo.xz -= push; q[a].hi.xz -= push;
                    }
                    aMid = (q[a].lo.xz + q[a].hi.xz) * 0.5;
                }
            }

            // Enforce quarter bounds: clear of central cross-walkways, dais, spawn lane, and wall ring-road.
            float2 loBound = aHalf + float2(118.0);
            float2 hiBound = float2(Inside - 68.0) - aHalf;
            float2 clampedMid = clamp(aMid, loBound, hiBound);
            // Keep spawn sightline corridor open along +Z near the spawn deck (z > 820).
            if (clampedMid.y > 820.0)
                clampedMid.x = max(clampedMid.x, aHalf.x + 290.0);
            // Keep central dais clear.
            if (clampedMid.x < 280.0 && clampedMid.y < 280.0)
            {
                if (clampedMid.x > clampedMid.y)
                    clampedMid.x = max(clampedMid.x, aHalf.x + 280.0);
                else
                    clampedMid.y = max(clampedMid.y, aHalf.y + 280.0);
            }
            float2 shift = clampedMid - aMid;
            q[a].lo.xz += shift;
            q[a].hi.xz += shift;
        }
    }

    // Stage 4: Vertical reachability solver — ensure every upper ledge/bridge is reachable from a lift, slider,
    // or another upper deck/tall block within 170 units (snapping orphan ledges gently toward the nearest access point).
    uint reachable = 0u;
    for (uint a = 0; a < Pieces; a++)
    {
        if (q[a].look == Gone || (qKind[a] != Ledge && qKind[a] != Bridge))
            continue;
        float bestGap = 1e9;
        uint bestB = a;
        for (uint b = 0; b < Pieces; b++)
        {
            if (b == a || q[b].look == Gone)
                continue;
            bool access = qKind[b] == Riser || qKind[b] == Slider || qKind[b] == Ledge || qKind[b] == Bridge || (qKind[b] == Block && q[b].lo.y <= -70.0);
            if (!access)
                continue;
            float g = xzGap(q[a], q[b]);
            if (g < bestGap)
            {
                bestGap = g;
                bestB = b;
            }
        }
        if (bestGap > 165.0 && bestB != a && a >= 6u)
        {
            // Pull the orphan ledge closer to its nearest access point so the player can jump onto it!
            float2 aMid = (q[a].lo.xz + q[a].hi.xz) * 0.5;
            float2 bMid = (q[bestB].lo.xz + q[bestB].hi.xz) * 0.5;
            float2 pull = normalize(bMid - aMid + float2(1e-4, 0)) * (bestGap - 135.0);
            q[a].lo.xz += pull;
            q[a].hi.xz += pull;
            bestGap = xzGap(q[a], q[bestB]);
        }
        if (bestGap <= 180.0)
            reachable++;
    }

    // Mirror solved quarter into all 4 quarters in resident VRAM `vramBoxes`.
    for (uint n = 0; n < MostBoxes - FirstPiece; n++)
    {
        uint p = n / 4u, quarter = n % 4u;
        if (p >= Pieces)
        {
            vramBoxes[FirstPiece + n] = gone();
            continue;
        }
        Slab box = q[p];
        float3 flip = float3((quarter & 1u) != 0u ? -1 : 1, 1, (quarter & 2u) != 0u ? -1 : 1);
        float3 a = box.lo * flip, c = box.hi * flip;
        box.lo = min(a, c);
        box.hi = max(a, c);
        vramBoxes[FirstPiece + n] = box;
        if (box.look != Gone)
            active++;
    }

    w.loadedKey = key;
    w.activeBoxes = active;
    w.reachableLedges = reachable * 4u;
    w.solverIters = 16u;
    w.resolvedOverlaps = overlapsFixed;
    w.vramBytes = MostBoxes * 96u + MostArch * 48u + MostCasters * 32u;
    vramWorld = w;
}
