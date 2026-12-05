// The designs (made inside motif.rebuild, pattern.xs): one copy of the pattern, in cell units (a cell's first side is 1 long), a thread a
// piece. Bent views cut each triangle finer (detail), so the bends stay smooth.
import xanadu;

uint cut() { return bend == warps.FLAT ? 1u : uint(clamp(detail, 1, 6)); }

float wedgeHalf()
{
    uint g = uint(symmetryGroup);
    if (g >= symmetry.P3 && g <= symmetry.P6M)
        return PI / 6;
    if (g >= symmetry.CYCLIC)
        return PI / float(max(order, 3));
    return PI / 4;
}

/// Girih by Hankin's method: in each cell's polygon a woven strapwork ribbon leaves the middle of
/// an edge at `contact` and meets the mirror between two edges. Unmirrored copies lift over mirrored
/// ones at every edge crossing, with zellige tile fills and recessed inner star jewels underneath.
void girih(uint k)
{
    float half = wedgeHalf();
    float2 o = float2(0), m = float2(0.5, 0), v = float2(0.5, 0.5 * tan(half));
    float2 mirror = float2(cos(half), sin(half)), edge = float2(0, 1);
    float2 x = tiling.crossing(m, float2(-sin(contact), cos(contact)), o, mirror);
    float2 jm = m * 0.44, jx = x * 0.44;
    float2 km = lerp(v, m, 0.5), kx = lerp(v, x, 0.5);
    uint d = cut();
    switch (k)
    {
        case 0: motif.triangle(o, m, x, Piece(0, 0, d)); break;
        case 1: motif.triangle(m, v, x, Piece(1, 0, d)); break;
        case 2: motif.triangle(o, jm, jx, Piece(4, 0.6, d)); break;
        case 3: motif.strip(jm, jx, 0.026, float2(1, 0), mirror, Piece(3, 0.85, d)); break;
        case 4: motif.triangle(km, v, kx, Piece(5, 0.35, d)); break;
        case 5: motif.strip(km, kx, 0.022, edge, mirror, Piece(3, 0.5, d)); break;
        case 6: motif.strip(m, x, 0.122, edge, mirror, Piece(3, 1.8, d), 0.55, 0); break;
        case 7: motif.strip(m, x, 0.072, edge, mirror, Piece(2, 2.1, d), 0.55, 0); break;
        default: break;
    }
}

/// Woven Truchet tiles: hexagonal Celtic knotwork on hexagonal lattices (with one strand passing
/// cleanly over another inside each tile), and classic curved square Truchet on square/other lattices.
void truchet(uint k)
{
    uint g = uint(symmetryGroup);
    bool hex = g >= symmetry.P3 && g <= symmetry.P6M;
    uint d = cut();
    if (hex)
    {
        float r = 0.57735027;                        // 1 / sqrt(3): exact Voronoi hexagon circumradius
        float arcR = 0.28867513;                     // 0.5 / sqrt(3)
        float2 corner30 = float2(0.5, arcR);
        // Strand A: tight 120-degree arc around the 30-degree corner (midpoints 0 deg <-> 60 deg).
        let arcA = paths.Arc(arcR, PI * 5.0 / 6.0, PI * 1.5, 14).moved(corner30);
        // Strand B (UNDER): smooth S-arc connecting midpoints 120 deg <-> 240 deg.
        Bezier underB = Bezier(float2(-0.25, 0.4330127), float2(-0.07, 0.14), float2(-0.07, -0.14), float2(-0.25, -0.4330127));
        // Strand C (OVER): smooth curve connecting midpoints 180 deg <-> 300 deg, crossing over B.
        Bezier overC = Bezier(float2(-0.5, 0), float2(-0.14, 0), float2(0.07, -0.14), float2(0.25, -0.4330127));
        switch (k)
        {
            case 0: motif.fill(paths.Polygon(6, r).rotated(PI / 6), Piece(3, 0, d)); break;
            case 1: motif.fill(paths.Polygon(6, r * 0.945).rotated(PI / 6), Piece(0, 0.3, d)); break;
            case 2: motif.stroke(paths.Along<Bezier>(underB, 16), 0.195, Piece(3, 1.0, d), false); break;
            case 3: motif.stroke(paths.Along<Bezier>(underB, 16), 0.125, Piece(1, 1.35, d), false); break;
            case 4: motif.stroke(arcA, 0.195, Piece(3, 1.85, d), false); break;
            case 5: motif.stroke(arcA, 0.125, Piece(2, 2.2, d), false); break;
            case 6: motif.stroke(paths.Along<Bezier>(overC, 16), 0.195, Piece(3, 1.85, d), false); break;
            case 7: motif.stroke(paths.Along<Bezier>(overC, 16), 0.125, Piece(2, 2.2, d), false); break;
            default: break;
        }
        return;
    }

    let arc1 = paths.Arc(0.5, 0, PI / 2, 14).moved(float2(-0.5));
    let arc2 = paths.Arc(0.5, PI, PI * 1.5, 14).moved(float2(0.5));
    switch (k)
    {
        case 0: motif.fill(paths.Rect(float2(1)), Piece(3, 0, d)); break;
        case 1: motif.fill(paths.Rect(float2(0.94)), Piece(0, 0.3, d)); break;
        case 2: motif.stroke(arc1, 0.23, Piece(3, 1.1, d), false); break;
        case 3: motif.stroke(arc1, 0.145, Piece(2, 1.5, d), false); break;
        case 4: motif.stroke(arc2, 0.23, Piece(3, 1.1, d), false); break;
        case 5: motif.stroke(arc2, 0.145, Piece(1, 1.5, d), false); break;
        default: break;
    }
}

/// Asymmetric botanical flourish placed in the cell's roomiest spot, so every mirror, glide and
/// turn of any of the 17 wallpaper groups shows clearly. Two-tone sculpted leaf, sweeping vine
/// stem and gilded blossom over a subtle damask ground.
void leaf(uint k)
{
    float3 spot = rules().roomiest();
    float size = 2.45 * spot.z;
    float2 at = spot.xy;
    float turn = 0.42;

    Bezier spine = Bezier(float2(-0.5, 0.04), float2(-0.15, -0.1), float2(0.2, -0.08), float2(0.5, -0.02));
    Bezier spineBack = Bezier(float2(0.5, -0.02), float2(0.2, -0.08), float2(-0.15, -0.1), float2(-0.5, 0.04));
    Bezier upper = Bezier(float2(-0.5, 0.04), float2(-0.22, -0.46), float2(0.3, -0.36), float2(0.5, -0.02));
    Bezier lower = Bezier(float2(0.5, -0.02), float2(0.28, 0.18), float2(-0.18, 0.28), float2(-0.5, 0.04));
    // Sweeping vine arching from the leaf base towards the cell origin to weave the pattern together.
    float2 leafBase = at + rotate(float2(-0.48, 0.04), turn) * size;
    float2 stemEnd = at * 0.24;
    float2 stemPerp = float2(-at.y, at.x) * 0.35;
    Bezier vine = Bezier(leafBase, lerp(leafBase, stemEnd, 0.38) + stemPerp, lerp(leafBase, stemEnd, 0.72) - stemPerp * 0.4, stemEnd);
    float2 bud = at + rotate(float2(-0.1, 0.32), turn) * size;
    uint d = cut();
    switch (k)
    {
        case 0: motif.fill(paths.Joined<Bezier, Bezier>(upper, spineBack, 12).scaled(size).rotated(turn).moved(at), Piece(0, 0.9, d)); break;
        case 1: motif.fill(paths.Joined<Bezier, Bezier>(spine, lower, 12).scaled(size).rotated(turn).moved(at), Piece(1, 0.9, d)); break;
        case 2: motif.stroke(paths.Joined<Bezier, Bezier>(upper, lower, 12).scaled(size).rotated(turn).moved(at), 0.045 * size, Piece(3, 1.2, d)); break;
        case 3: motif.stroke(paths.Along<Bezier>(spine, 12).scaled(size).rotated(turn).moved(at), 0.036 * size, Piece(2, 1.5, d), false); break;
        case 4: motif.stroke(paths.Along<Bezier>(vine, 14), 0.065 * size, Piece(5, 0.4, d), false); break;
        case 5: motif.fill(paths.Star(6, 0.22 * size, 0.56).rotated(turn).moved(bud), Piece(3, 1.6, d)); break;
        case 6: motif.fill(paths.Star(6, 0.175 * size, 0.52).rotated(turn).moved(bud), Piece(2, 1.9, d)); break;
        case 7: motif.fill(paths.Polygon(8, 0.075 * size).moved(bud), Piece(4, 2.2, d)); break;
        default: break;
    }
}

/// Cathedral stained-glass rosette built inside the fundamental wedge (o, m, v) so copies never
/// overlap or z-fight: layered luminous lancet petals and corner jewels framed in dark lead came.
void petals(uint k)
{
    float half = wedgeHalf();
    float2 o = float2(0), m = float2(0.5, 0), v = float2(0.5, 0.5 * tan(half));
    float2 mirror = float2(cos(half), sin(half));
    float2 midM = m * 0.92;
    float2 tip = v * 0.86;
    float2 inner = lerp(m, v, 0.45) * 0.62;

    // Outer lancet petal along the wedge bisector.
    Bezier pOutA = Bezier(o, m * 0.42, lerp(m, v, 0.35) * 0.78, tip);
    Bezier pOutB = Bezier(tip, mirror * (length(tip) * 0.68), mirror * (length(tip) * 0.3), o);
    // Inner jewel petal hugging the o-m axis.
    Bezier pInA = Bezier(o, m * 0.32, m * 0.68, midM);
    Bezier pInB = Bezier(midM, inner * 1.15, inner * 0.45, o);
    uint d = cut();
    switch (k)
    {
        case 0: motif.triangle(o, m, v, Piece(0, 0, d)); break;
        case 1: motif.fill(paths.Joined<Bezier, Bezier>(pOutA, pOutB, 10), Piece(1, 0.5, d)); break;
        case 2: motif.fill(paths.Joined<Bezier, Bezier>(pInA, pInB, 10), Piece(2, 0.9, d)); break;
        case 3: motif.triangle(lerp(v, m, 0.42), v, lerp(v, o, 0.42), Piece(4, 0.7, d)); break;
        case 4: motif.stroke(paths.Joined<Bezier, Bezier>(pOutA, pOutB, 10), 0.026, Piece(3, 1.6, d)); break;
        case 5: motif.stroke(paths.Joined<Bezier, Bezier>(pInA, pInB, 10), 0.024, Piece(3, 1.8, d)); break;
        case 6: motif.strip(m, v, 0.032, float2(1, 0), mirror, Piece(3, 2.0, d)); break;
        case 7: motif.fill(paths.Polygon(8, 0.075), Piece(4, 2.2, d)); break;
        default: break;
    }
}

system make each k < 8 writes motif
{
    switch (design)
    {
        case 0: girih(k); break;
        case 1: truchet(k); break;
        case 2: leaf(k); break;
        default: petals(k); break;
    }
}
