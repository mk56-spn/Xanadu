// xanadu.tiling: patterns made of real triangles. A motif (a few filled shapes and strokes, in
// cell units) is built once into a mesh; a symmetry group (any of the 17 wallpaper groups, the 7
// friezes or a rosette) says where its copies go; the GPU lays out every copy the view can see
// and one mesh draw shows them all, each corner carried through its copy's move, a warp of the
// plane, and the framing.
//
//     [Cached] [Size(32)] Motif motif;                  // 32 pages of 42 triangles
//     [Size(60000)] Tiles tiles;                        // the copies drawn this frame
//
//     [Pass(over: 6)]                                    // a thread a piece of the motif
//     void make(uint k)
//     {
//         if (k == 0) motif.fill(paths.Star(6, 0.4, 0.5), Piece(0));
//         if (k == 1) motif.stroke(paths.Star(6, 0.4, 0.5), 0.04, Piece(1, 1));
//     }
//
//     Symmetry symmetry() => Symmetry.of(symmetry.P6M);
//     Framing framing() => Framing(float2(0), time * 0.1, 90);
//
//     [Pass(over: tiling.PLACES)]
//     void place(uint i) => tiles.place(i, symmetry(), motif, Warp().domain(framing(), float2(960, 540)));
//
//     uint2 sizes() => motif.counts(tiles[copy].page);
//     [MeshDraw(126, 42, shade: look, counts: sizes, copies: tiles)]
//     MeshPart shown(MeshPart m) => motif.placed(m, tiles[copy], Warp(), framing());
//
//     void graph() { motif.rebuild(make); tiles.lay(place); shown(frame); }
//
// Units: a motif is drawn in cell units (the lattice's first side is 1 long), the framing's zoom
// turns them into stage pixels. Layers: higher draws over lower, wherever the triangles land.
//
// Every move keeps the motif's shape (an isometry), so the motif's own space is where its
// shade can paint: i.world.xy is the point in the motif, before its copy was moved.
module tiling;
import xanadu.math;
import xanadu.stage;
import xanadu.store;
import xanadu.colour;
import xanadu.shape;
import xanadu.lines;
import xanadu.curve;

// ---- Affine: the moves of the plane ----------------------------------------------------------

/// A move of the plane that may stretch, shear or mirror it: where the x and y units go, and
/// where the origin goes. p goes to x * p.x + y * p.y + at.
public struct Affine
{
    public float2 x;
    public float2 y;
    public float2 at;

    /// Leaves every point where it is.
    public __init()
    {
        x = float2(1.0, 0.0);
        y = float2(0.0, 1.0);
        at = float2(0.0);
    }

    public __init(float2 x, float2 y, float2 at)
    {
        this.x = x;
        this.y = y;
        this.at = at;
    }

    /// Where point p goes.
    public float2 applied(float2 p) => x * p.x + y * p.y + at;

    /// Where direction v goes: turned, stretched and mirrored, never moved.
    public float2 carried(float2 v) => x * v.x + y * v.y;

    /// This after `first`: p goes through `first`, then through this.
    public Affine after(Affine first) => Affine(carried(first.x), carried(first.y), applied(first.at));

    /// Whether it turns the plane over (a mirror or a glide): its copies wind the other way.
    public property bool flips => x.x * y.y - x.y * y.x < 0.0;

    /// The most it stretches any length: a ball r round p lands inside a ball r * stretch round applied(p).
    public property float stretch => max(length(x), length(y));

    /// Moves every point by `by`.
    public static Affine moved(float2 by) => Affine(float2(1.0, 0.0), float2(0.0, 1.0), by);

    /// Turns by `angle` radians round `about` (clockwise, y down).
    public static Affine turned(float angle, float2 about = float2(0.0))
    {
        float2 x = rotate(float2(1.0, 0.0), angle), y = rotate(float2(0.0, 1.0), angle);
        return Affine(x, y, about - x * about.x - y * about.y);
    }

    /// Makes everything `factor` times bigger round `about`.
    public static Affine scaled(float factor, float2 about = float2(0.0))
    {
        return Affine(float2(factor, 0.0), float2(0.0, factor), about * (1.0 - factor));
    }

    /// Mirrors across the line through `through` heading `angle` radians.
    public static Affine mirrored(float angle, float2 through = float2(0.0))
    {
        float c = cos(2.0 * angle), s = sin(2.0 * angle);
        float2 x = float2(c, s), y = float2(s, -c);
        return Affine(x, y, through - x * through.x - y * through.y);
    }
};

// ---- Symmetry groups ------------------------------------------------------------------------
//
// A group is its moves inside one cell and its lattice (the cell's two sides, a and b). Every copy
// is a lattice step, then one of the moves. The wallpaper groups' moves are the International
// Tables' general positions, in the lattice's own coordinates (fractions of a and b), so one table
// serves every lattice shape; the hexagonal groups' b is a turned 120°.

namespace symmetry
{
    // Wallpaper groups (two lattice directions), by the short names the International Tables use.
    public static const uint P1 = 0;
    public static const uint P2 = 1;
    public static const uint PM = 2;
    public static const uint PG = 3;
    public static const uint CM = 4;
    public static const uint PMM = 5;
    public static const uint PMG = 6;
    public static const uint PGG = 7;
    public static const uint CMM = 8;
    public static const uint P4 = 9;
    public static const uint P4M = 10;
    public static const uint P4G = 11;
    public static const uint P3 = 12;
    public static const uint P3M1 = 13;
    public static const uint P31M = 14;
    public static const uint P6 = 15;
    public static const uint P6M = 16;
    // Friezes (one direction, a band along x), by Conway's names.
    public static const uint HOP = 17;
    public static const uint STEP = 18;
    public static const uint SIDLE = 19;
    public static const uint SPINNING_HOP = 20;
    public static const uint SPINNING_SIDLE = 21;
    public static const uint JUMP = 22;
    public static const uint SPINNING_JUMP = 23;
    // Rosettes (no lattice): n turns, then with mirrors.
    public static const uint CYCLIC = 24;
    public static const uint DIHEDRAL = 25;

    /// The most moves a lattice group has (p6m's): a cell's threads in tiles.place.
    public static const uint MOST = 12;

    // Each group's first move in the table and how many it has.
    static const uint2 SPANS[24] = {
        uint2(0, 1), uint2(1, 2), uint2(3, 2), uint2(5, 2), uint2(7, 4), uint2(11, 4), uint2(15, 4), uint2(19, 4),
        uint2(23, 8), uint2(31, 4), uint2(35, 8), uint2(43, 8), uint2(51, 3), uint2(54, 6), uint2(60, 6), uint2(66, 6),
        uint2(72, 12),
        uint2(84, 1), uint2(85, 2), uint2(87, 2), uint2(89, 2), uint2(91, 4), uint2(95, 2), uint2(97, 4),
    };

    // A move's matrix, (m00, m01, m10, m11): x' = m00 x + m01 y, y' = m10 x + m11 y, in fractions of a and b.
    static const int4 TURNS[101] = {
        int4(1, 0, 0, 1),                                                                          // p1
        int4(1, 0, 0, 1), int4(-1, 0, 0, -1),                                                      // p2
        int4(1, 0, 0, 1), int4(-1, 0, 0, 1),                                                       // pm
        int4(1, 0, 0, 1), int4(-1, 0, 0, 1),                                                       // pg
        int4(1, 0, 0, 1), int4(-1, 0, 0, 1), int4(1, 0, 0, 1), int4(-1, 0, 0, 1),                  // cm
        int4(1, 0, 0, 1), int4(-1, 0, 0, -1), int4(-1, 0, 0, 1), int4(1, 0, 0, -1),                // pmm
        int4(1, 0, 0, 1), int4(-1, 0, 0, -1), int4(-1, 0, 0, 1), int4(1, 0, 0, -1),                // pmg
        int4(1, 0, 0, 1), int4(-1, 0, 0, -1), int4(-1, 0, 0, 1), int4(1, 0, 0, -1),                // pgg
        int4(1, 0, 0, 1), int4(-1, 0, 0, -1), int4(-1, 0, 0, 1), int4(1, 0, 0, -1),                // cmm
        int4(1, 0, 0, 1), int4(-1, 0, 0, -1), int4(-1, 0, 0, 1), int4(1, 0, 0, -1),
        int4(1, 0, 0, 1), int4(-1, 0, 0, -1), int4(0, -1, 1, 0), int4(0, 1, -1, 0),                // p4
        int4(1, 0, 0, 1), int4(-1, 0, 0, -1), int4(0, -1, 1, 0), int4(0, 1, -1, 0),                // p4m
        int4(-1, 0, 0, 1), int4(1, 0, 0, -1), int4(0, 1, 1, 0), int4(0, -1, -1, 0),
        int4(1, 0, 0, 1), int4(-1, 0, 0, -1), int4(0, -1, 1, 0), int4(0, 1, -1, 0),                // p4g
        int4(-1, 0, 0, 1), int4(1, 0, 0, -1), int4(0, 1, 1, 0), int4(0, -1, -1, 0),
        int4(1, 0, 0, 1), int4(0, -1, 1, -1), int4(-1, 1, -1, 0),                                  // p3
        int4(1, 0, 0, 1), int4(0, -1, 1, -1), int4(-1, 1, -1, 0),                                  // p3m1
        int4(0, -1, -1, 0), int4(-1, 1, 0, 1), int4(1, 0, 1, -1),
        int4(1, 0, 0, 1), int4(0, -1, 1, -1), int4(-1, 1, -1, 0),                                  // p31m
        int4(0, 1, 1, 0), int4(1, -1, 0, -1), int4(-1, 0, -1, 1),
        int4(1, 0, 0, 1), int4(0, -1, 1, -1), int4(-1, 1, -1, 0),                                  // p6
        int4(-1, 0, 0, -1), int4(0, 1, -1, 1), int4(1, -1, 1, 0),
        int4(1, 0, 0, 1), int4(0, -1, 1, -1), int4(-1, 1, -1, 0),                                  // p6m
        int4(-1, 0, 0, -1), int4(0, 1, -1, 1), int4(1, -1, 1, 0),
        int4(0, -1, -1, 0), int4(-1, 1, 0, 1), int4(1, 0, 1, -1),
        int4(0, 1, 1, 0), int4(1, -1, 0, -1), int4(-1, 0, -1, 1),
        int4(1, 0, 0, 1),                                                                          // hop
        int4(1, 0, 0, 1), int4(1, 0, 0, -1),                                                       // step
        int4(1, 0, 0, 1), int4(-1, 0, 0, 1),                                                       // sidle
        int4(1, 0, 0, 1), int4(-1, 0, 0, -1),                                                      // spinning hop
        int4(1, 0, 0, 1), int4(-1, 0, 0, -1), int4(-1, 0, 0, 1), int4(1, 0, 0, -1),                // spinning sidle
        int4(1, 0, 0, 1), int4(1, 0, 0, -1),                                                       // jump
        int4(1, 0, 0, 1), int4(-1, 0, 0, -1), int4(-1, 0, 0, 1), int4(1, 0, 0, -1),                // spinning jump
    };

    // A move's step after its matrix, in fractions of a and b (glides and centred cells).
    static const float2 STEPS[101] = {
        float2(0, 0),
        float2(0, 0), float2(0, 0),
        float2(0, 0), float2(0, 0),
        float2(0, 0), float2(0, 0.5),
        float2(0, 0), float2(0, 0), float2(0.5, 0.5), float2(0.5, 0.5),
        float2(0, 0), float2(0, 0), float2(0, 0), float2(0, 0),
        float2(0, 0), float2(0, 0), float2(0.5, 0), float2(0.5, 0),
        float2(0, 0), float2(0, 0), float2(0.5, 0.5), float2(0.5, 0.5),
        float2(0, 0), float2(0, 0), float2(0, 0), float2(0, 0),
        float2(0.5, 0.5), float2(0.5, 0.5), float2(0.5, 0.5), float2(0.5, 0.5),
        float2(0, 0), float2(0, 0), float2(0, 0), float2(0, 0),
        float2(0, 0), float2(0, 0), float2(0, 0), float2(0, 0),
        float2(0, 0), float2(0, 0), float2(0, 0), float2(0, 0),
        float2(0, 0), float2(0, 0), float2(0, 0), float2(0, 0),
        float2(0.5, 0.5), float2(0.5, 0.5), float2(0.5, 0.5), float2(0.5, 0.5),
        float2(0, 0), float2(0, 0), float2(0, 0),
        float2(0, 0), float2(0, 0), float2(0, 0), float2(0, 0), float2(0, 0), float2(0, 0),
        float2(0, 0), float2(0, 0), float2(0, 0), float2(0, 0), float2(0, 0), float2(0, 0),
        float2(0, 0), float2(0, 0), float2(0, 0), float2(0, 0), float2(0, 0), float2(0, 0),
        float2(0, 0), float2(0, 0), float2(0, 0), float2(0, 0), float2(0, 0), float2(0, 0),
        float2(0, 0), float2(0, 0), float2(0, 0), float2(0, 0), float2(0, 0), float2(0, 0),
        float2(0, 0),
        float2(0, 0), float2(0.5, 0),
        float2(0, 0), float2(0, 0),
        float2(0, 0), float2(0, 0),
        float2(0, 0), float2(0, 0), float2(0.5, 0), float2(0.5, 0),
        float2(0, 0), float2(0, 0),
        float2(0, 0), float2(0, 0), float2(0, 0), float2(0, 0),
    };
}

/// A symmetry group laid on the plane: which group (symmetry.P6M, symmetry.STEP, symmetry.DIHEDRAL,
/// …), its lattice's two sides a and b in cell units (a is always (1, 0)), and a rosette's order.
public struct Symmetry
{
    public uint group;
    public uint order;
    public float2 a;
    public float2 b;

    /// Group `group` on the lattice its kind takes: an oblique one (p1, p2) `ratio` as tall as wide
    /// and leaning `angle` radians from a, a rectangular one (pm to cmm, the friezes) `ratio` tall,
    /// square ones square, hexagonal ones with b turned 120°. A rosette has `order` turns.
    public static Symmetry of(uint group, uint order = 6, float ratio = 1.0, float angle = 1.2)
    {
        Symmetry s;
        s.group = min(group, symmetry.DIHEDRAL);
        s.order = clamp(order, 1u, 48u);
        s.a = float2(1.0, 0.0);
        if (s.group <= symmetry.P2)
            s.b = ratio * float2(cos(angle), sin(angle));
        else if (s.group >= symmetry.P4 && s.group <= symmetry.P4G)
            s.b = float2(0.0, 1.0);
        else if (s.group >= symmetry.P3 && s.group <= symmetry.P6M)
            s.b = float2(-0.5, 0.8660254);
        else
            s.b = float2(0.0, max(ratio, 0.05));
        return s;
    }

    /// Whether it repeats at all (not a rosette).
    public property bool repeats => group < symmetry.CYCLIC;

    /// Whether it repeats along b too (a wallpaper group, not a frieze).
    public property bool rows => group < symmetry.HOP;

    /// How many moves a cell takes.
    public property uint moves
    {
        get
        {
            if (group == symmetry.CYCLIC)
                return order;
            if (group == symmetry.DIHEDRAL)
                return 2 * order;
            return symmetry.SPANS[group].y;
        }
    }

    /// A point in fractions of a and b.
    public float2 fractions(float2 p)
    {
        float det = a.x * b.y - a.y * b.x;
        return float2(b.y * p.x - b.x * p.y, a.x * p.y - a.y * p.x) / det;
    }

    /// The point at fractions f of a and b.
    public float2 from(float2 f) => a * f.x + b * f.y;

    /// Move k of a cell, in cell units: one of the group's moves round the origin.
    public Affine move(uint k)
    {
        if (!repeats)
        {
            // Rosettes: k turns of a full turn over order, then the mirrors between them.
            float step = TAU / float(order);
            return k < order ? Affine.turned(step * float(k)) : Affine.mirrored(0.5 * step * float(k - order));
        }
        uint at = symmetry.SPANS[group].x + min(k, symmetry.SPANS[group].y - 1);
        int4 m = symmetry.TURNS[at];
        // The move in fractions, carried into cell units: what it does to each unit, then its step.
        float2 ex = fractions(float2(1.0, 0.0)), ey = fractions(float2(0.0, 1.0));
        float2 fx = float2(m.x * ex.x + m.y * ex.y, m.z * ex.x + m.w * ex.y);
        float2 fy = float2(m.x * ey.x + m.y * ey.y, m.z * ey.x + m.w * ey.y);
        return Affine(from(fx), from(fy), from(symmetry.STEPS[at]));
    }

    /// Cell c's lattice step.
    public float2 cellAt(int2 c) => a * float(c.x) + b * float(c.y);

    /// How far point p is from the nearest of its own copies (lattice steps included).
    public float apart(float2 p)
    {
        float nearest = 1e30;
        for (uint k = 0; k < moves; k++)
        {
            float2 d = move(k).applied(p) - p;
            if (repeats)
            {
                // The nearest lattice step of the difference: rounded in fractions, then the steps round that.
                float2 f = fractions(d);
                f.x -= round(f.x);
                if (rows)
                    f.y -= round(f.y);
                for (int i = -1; i <= 1; i++)
                    for (int j = rows ? -1 : 0; j <= (rows ? 1 : 0); j++)
                    {
                        float2 step = from(f + float2(i, j));
                        if (k != 0 || i != 0 || j != 0 || length(step) > 1e-4)
                            nearest = min(nearest, length(step));
                    }
            }
            else if (k != 0)
                nearest = min(nearest, length(d));
        }
        return nearest;
    }

    /// The roomiest spot for a motif: the point of a cell farthest from its own copies (xy) and half
    /// the way to the nearest (z), so a motif inside that circle never meets a copy of itself in any
    /// group. Searched over `tries` × `tries` points; a rosette's is on the circle 1 out.
    public float3 roomiest(uint tries = 24)
    {
        if (!repeats)
        {
            float half = PI / float(order) * (group == symmetry.DIHEDRAL ? 0.5 : 1.0);
            float2 p = rotate(float2(1.0, 0.0), group == symmetry.DIHEDRAL ? half : 0.0);
            return float3(p, 0.5 * apart(p));
        }
        float3 best = float3(0.0);
        for (uint u = 0; u < tries; u++)
            for (uint v = 0; v < tries; v++)
            {
                float2 p = from((float2(u, v) + 0.5) / float(tries) * float2(1.0, rows ? 1.0 : 0.0) + float2(0.0, rows ? 0.0 : 0.25));
                float room = 0.5 * apart(p);
                if (room > best.z)
                    best = float3(p, room);
            }
        return best;
    }

    /// The cells whose copies may reach `domain`, given copies reaching `reach` from their cell's
    /// origin: x0, y0, x1, y1, inclusive. A frieze keeps row 0, a rosette cell (0, 0).
    public int4 cellsIn(Domain domain, float reach)
    {
        if (!repeats)
            return int4(0);
        float2 f0 = fractions(domain.low), f1 = fractions(float2(domain.high.x, domain.low.y));
        float2 f2 = fractions(float2(domain.low.x, domain.high.y)), f3 = fractions(domain.high);
        float2 low = min(min(f0, f1), min(f2, f3)), high = max(max(f0, f1), max(f2, f3));
        // How far `reach` goes in fractions: the rows of the inverse lattice, by length.
        float det = abs(a.x * b.y - a.y * b.x);
        float2 pad = reach * float2(length(b), length(a)) / det + 1.0;
        int4 cells = int4(int2(floor(low - pad)), int2(ceil(high + pad)));
        if (!rows)
            cells.yw = int2(0);
        return cells;
    }
};

// ---- Warps, framing and the domain the view needs ----------------------------------------

/// Where the pattern sits on the stage: turned by `angle`, `zoom` stage pixels a cell unit, and
/// moved by `centre` stage pixels from the stage's middle.
public struct Framing
{
    public float2 centre;
    public float angle;
    public float zoom;

    public __init(float2 centre, float angle, float zoom)
    {
        this.centre = centre;
        this.angle = angle;
        this.zoom = max(zoom, 1e-3);
    }

    /// A point of the (warped) pattern on the stage, pixels from its middle.
    public float2 staged(float2 p) => rotate(p * zoom, angle) + centre;

    /// The pattern's point under stage point s.
    public float2 unstaged(float2 s) => rotate(s - centre, -angle) / zoom;
};

/// A box of the pattern, before its warp: the copies a view needs, low and high corners. With
/// `wrap` above 0 its x repeats every `wrap` units, so only copies whose middle lies in 0..wrap count.
public struct Domain
{
    public float2 low;
    public float2 high;
    public float wrap;

    /// Whether a ball `radius` round `centre` reaches it.
    public bool holds(float2 centre, float radius)
    {
        bool across = wrap > 0.0 ? centre.x >= 0.0 && centre.x < wrap
            : centre.x + radius >= low.x && centre.x - radius <= high.x;
        return across && centre.y + radius >= low.y && centre.y - radius <= high.y;
    }
};

namespace warps
{
    /// The plane as it is.
    public static const uint FLAT = 0;
    /// x round a circle `period` units long, y outwards from it: a band becomes a ring.
    public static const uint POLAR = 1;
    /// Round as POLAR but growing as it goes out (the complex exponential): every copy keeps its
    /// shape, smaller and smaller towards the middle, as Escher's.
    public static const uint SPIRAL = 2;
    /// Both axes swaying by `amount` units, `period` units a wave.
    public static const uint WAVE = 3;
}

/// A bend of the whole plane after the copies are laid out, corner by corner (a mesh can bend
/// where a fragment shader would have to undo it): warps.FLAT, POLAR, SPIRAL or WAVE. Bent copies
/// stay smooth only where their triangles are small: build the motif with more detail.
public struct Warp
{
    public uint kind;
    /// POLAR and SPIRAL: the units round the circle (whole lattice steps, or the seam shows). WAVE: a wave's length.
    public float period;
    /// POLAR and SPIRAL: how far a unit up leans round (a spiral); WAVE: how far it sways.
    public float amount;
    /// WAVE: where the waves are, in radians (time, to make them run).
    public float phase;

    /// The flat plane.
    public __init()
    {
        kind = warps.FLAT;
        period = 1.0;
        amount = 0.0;
        phase = 0.0;
    }

    public __init(uint kind, float period, float amount = 0.0, float phase = 0.0)
    {
        this.kind = kind;
        this.period = max(period, 1e-3);
        this.amount = amount;
        this.phase = phase;
    }

    /// The radius POLAR's band starts on: where a unit across is a unit round.
    public property float ring => period / TAU;

    /// Where pattern point p goes.
    public float2 warped(float2 p)
    {
        switch (kind)
        {
            case warps.POLAR:
            {
                float turn = TAU * (p.x + amount * p.y) / period;
                return max(ring + p.y, 0.0) * float2(cos(turn), sin(turn));
            }
            case warps.SPIRAL:
            {
                float turn = TAU * (p.x + amount * p.y) / period;
                return ring * exp(p.y / ring) * float2(cos(turn), sin(turn));
            }
            case warps.WAVE:
            {
                float k = TAU / period;
                return p + amount * float2(sin(p.y * k + phase), sin(p.x * k + phase * 1.3));
            }
            default:
                return p;
        }
    }

    /// The part of the pattern `framing` shows in a view `halfView` stage pixels each way from the
    /// middle (the 1920 x 1080 stage: 960, 540).
    public Domain domain(Framing framing, float2 halfView)
    {
        float2 c0 = framing.unstaged(-halfView), c1 = framing.unstaged(halfView);
        float2 c2 = framing.unstaged(float2(halfView.x, -halfView.y)), c3 = framing.unstaged(float2(-halfView.x, halfView.y));
        Domain d;
        d.low = min(min(c0, c1), min(c2, c3));
        d.high = max(max(c0, c1), max(c2, c3));
        d.wrap = 0.0;
        float far = max(max(length(c0), length(c1)), max(length(c2), length(c3)));
        switch (kind)
        {
            case warps.POLAR:
                d.low = float2(0.0, -ring);
                d.high = float2(period, far - ring);
                d.wrap = period;
                break;
            case warps.SPIRAL:
            {
                float near = 0.5 / framing.zoom;               // half a stage pixel out: smaller shows nothing
                d.low = float2(0.0, ring * log(near / ring));
                d.high = float2(period, ring * log(max(far, near * 2.0) / ring));
                d.wrap = period;
                break;
            }
            case warps.WAVE:
                d.low -= abs(amount);
                d.high += abs(amount);
                break;
            default:
                break;
        }
        return d;
    }
};

// ---- Paths: the outlines a motif fills and strokes ----------------------------------------

/// Any outline of corners, in cell units: what motif.fill and motif.stroke take. xanadu.lines'
/// Outline is one (up to 32 corners added with add), so are the paths.* shapes.
public interface IPath
{
    /// How many corners it has (motifs use the first 64).
    public uint points();
    /// Corner k, placed.
    public float2 point(uint k);
};

public extension Outline : IPath
{
    public uint points() => uint(max(count, 0));
    public float2 point(uint k) => placement.fromLocal(corners[k]);
};

namespace paths
{
    /// A regular polygon of `sides` sides, `radius` to its corners, the first at angle 0 (along +x).
    public struct Polygon : IPath, IPlaced
    {
        public Placement placement = Placement();
        public uint sides;
        public float radius;

        public __init(uint sides, float radius) { this.sides = clamp(sides, 3u, 64u); this.radius = radius; }
        public uint points() => sides;
        public float2 point(uint k) => placement.fromLocal(radius * float2(cos(TAU * k / sides), sin(TAU * k / sides)));
    };

    /// A star of `tips` tips, `radius` to them and `inner` of that between them, the first tip along +x.
    public struct Star : IPath, IPlaced
    {
        public Placement placement = Placement();
        public uint tips;
        public float radius;
        public float inner;

        public __init(uint tips, float radius, float inner = 0.5) { this.tips = clamp(tips, 2u, 32u); this.radius = radius; this.inner = inner; }
        public uint points() => 2 * tips;
        public float2 point(uint k)
        {
            float turn = PI * float(k) / float(tips);
            return placement.fromLocal((k % 2 == 0 ? radius : radius * inner) * float2(cos(turn), sin(turn)));
        }
    };

    /// A rectangle `size` wide and high round its middle.
    public struct Rect : IPath, IPlaced
    {
        public Placement placement = Placement();
        public float2 size;

        public __init(float2 size) => this.size = size;
        public uint points() => 4;
        public float2 point(uint k)
        {
            float2 corner = float2(k == 1 || k == 2 ? 0.5 : -0.5, k >= 2 ? 0.5 : -0.5);
            return placement.fromLocal(corner * size);
        }
    };

    /// Part of a circle `radius` round its middle, from angle `from` to `to` (radians) in `steps`
    /// straight pieces: open, for stroking (a Truchet arc).
    public struct Arc : IPath, IPlaced
    {
        public Placement placement = Placement();
        public float radius;
        public float from;
        public float to;
        public uint steps;

        public __init(float radius, float from, float to, uint steps = 16)
        {
            this.radius = radius;
            this.from = from;
            this.to = to;
            this.steps = clamp(steps, 1u, 63u);
        }
        public uint points() => steps + 1;
        public float2 point(uint k)
        {
            float turn = lerp(from, to, float(k) / float(steps));
            return placement.fromLocal(radius * float2(cos(turn), sin(turn)));
        }
    };

    /// Any curve (a Bezier, …) in `steps` straight pieces, from its start to its end.
    public struct Along<C : ICurve2> : IPath, IPlaced
    {
        public Placement placement = Placement();
        public C curve;
        public uint steps;

        public __init(C curve, uint steps = 24) { this.curve = curve; this.steps = clamp(steps, 1u, 63u); }
        public uint points() => steps + 1;
        public float2 point(uint k) => placement.fromLocal(curve.at(float(k) / float(steps)));
    };

    /// Two curves joined into one outline: `first` start to end, then `second` start to end. Two
    /// Beziers sharing their ends (the second running back) make a leaf or a petal to fill.
    public struct Joined<A : ICurve2, B : ICurve2> : IPath, IPlaced
    {
        public Placement placement = Placement();
        public A first;
        public B second;
        public uint steps;

        public __init(A first, B second, uint steps = 16) { this.first = first; this.second = second; this.steps = clamp(steps, 1u, 31u); }
        public uint points() => 2 * steps;
        public float2 point(uint k)
        {
            float2 p = k < steps ? first.at(float(k) / float(steps)) : second.at(float(k - steps) / float(steps));
            return placement.fromLocal(p);
        }
    };
}

// ---- The motif: what one copy is made of ---------------------------------------------------

/// One corner of a motif's triangles: where it is in cell units, its layer (higher draws over
/// lower), which part of the motif it belongs to, its uv on its piece, and how far across a stroke
/// it is (0 one edge, 1 the other; -1 on a fill).
public struct MotifCorner
{
    public float2 at;
    public float layer;
    public uint part;
    public float2 uv;
    public float across;
    public float weave;
};

/// How a piece of a motif is laid: which part it is (the shade colours by it), its layer, and its
/// detail: each triangle cut into detail × detail smaller ones, so warps bend it smoothly.
public struct Piece
{
    public uint part;
    public float layer;
    public uint detail;

    public __init(uint part, float layer = 0.0, uint detail = 1)
    {
        this.part = part;
        this.layer = layer;
        this.detail = detail;
    }
};

namespace tiling
{
    /// Triangles a page of a motif holds, three corners each: a mesh draw's workgroup,
    /// [MeshDraw(126, 42, …)].
    public static const uint PAGE = 42;

    /// Cells across and down tiles.place lays out at most: a view needing more is cut at the edges.
    public static const uint WINDOW = 64;

    /// Threads tiles.place takes: [Pass(over: tiling.PLACES)], a cell's moves each.
    public static const uint PLACES = 64 * 64 * 12;

    MotifCorner cornerAt(float2 at, float2 uv, float across, Piece piece, float weave = 0.0)
    {
        MotifCorner c;
        c.at = at;
        c.layer = piece.layer;
        c.part = piece.part;
        c.uv = uv;
        c.across = across;
        c.weave = weave;
        return c;
    }

    MotifCorner mixed(MotifCorner a, MotifCorner b, MotifCorner c, float wb, float wc)
    {
        float wa = 1.0 - wb - wc;
        MotifCorner m = a;
        m.at = a.at * wa + b.at * wb + c.at * wc;
        m.layer = a.layer * wa + b.layer * wb + c.layer * wc;
        m.uv = a.uv * wa + b.uv * wb + c.uv * wc;
        m.across = a.across * wa + b.across * wb + c.across * wc;
        m.weave = a.weave * wa + b.weave * wb + c.weave * wc;
        return m;
    }

    /// Where the lines a + s·da and b + t·db cross (a when they run side by side).
    public float2 crossing(float2 a, float2 da, float2 b, float2 db)
    {
        float det = da.x * db.y - da.y * db.x;
        if (abs(det) < 1e-8)
            return a;
        float s = ((b.x - a.x) * db.y - (b.y - a.y) * db.x) / det;
        return a + da * s;
    }
}

/// A motif built into pages of triangles: [Cached] [Size(pages)] Motif motif; (42 triangles a page).
/// Build it in a pass of the stack's own, a thread a piece (motif.fill, motif.stroke, motif.strip),
/// run by motif.rebuild(make) so it starts empty and its bounds are worked out after.
[Block(pages)]
public struct Motif
{
    public uint pages;
    [Size(pages * 126)] List<MotifCorner> corners;
    [Size(pages + 1)] List<float4> balls;        // each page's ball (middle, radius), then the whole motif's
    Stored<uint> tally;                          // triangles taken (may run past the room; what's past it is dropped)

    /// Empties it: run alone before the pieces (motif.restart() is that pass).
    public void clear() => tally = 0;

    /// The most triangles it holds.
    public property uint room => pages * tiling.PAGE;

    /// The triangles it holds.
    public property uint triangles => min(tally, room);

    /// The pages it fills.
    public property uint used => (triangles + tiling.PAGE - 1) / tiling.PAGE;

    /// Page p's ball: its middle (xy) and radius (z), in cell units.
    public float4 ball(uint p) => balls[p];

    /// The whole motif's ball.
    public property float4 whole => balls[pages];

    /// Takes room for `count` triangles and returns the first.
    uint take(uint count)
    {
        uint first;
        InterlockedAdd(tally, count, first);
        return first;
    }

    void put(uint t, MotifCorner a, MotifCorner b, MotifCorner c)
    {
        if (t >= room)
            return;
        corners[t * 3] = a;
        corners[t * 3 + 1] = b;
        corners[t * 3 + 2] = c;
    }

    /// Adds triangle a, b, c cut into detail × detail.
    public void add(MotifCorner a, MotifCorner b, MotifCorner c, uint detail = 1)
    {
        uint r = clamp(detail, 1u, 16u);
        uint t = take(r * r);
        float step = 1.0 / float(r);
        for (uint i = 0; i < r; i++)
        {
            for (uint j = 0; j + i < r; j++)
            {
                float bi = float(i) * step, cj = float(j) * step;
                put(t++, tiling.mixed(a, b, c, bi, cj), tiling.mixed(a, b, c, bi + step, cj), tiling.mixed(a, b, c, bi, cj + step));
                if (j + i + 1 < r)
                    put(t++, tiling.mixed(a, b, c, bi + step, cj), tiling.mixed(a, b, c, bi + step, cj + step),
                        tiling.mixed(a, b, c, bi, cj + step));
            }
        }
    }

    /// Fills the triangle a, b, c, uv 0 at a, (1, 0) at b and 1 at c.
    public void triangle(float2 a, float2 b, float2 c, Piece piece)
    {
        add(tiling.cornerAt(a, float2(0.0), -1.0, piece), tiling.cornerAt(b, float2(1.0, 0.0), -1.0, piece),
            tiling.cornerAt(c, float2(1.0), -1.0, piece), piece.detail);
    }

    /// Adds the quad a, b, c, d (in order round it) as two triangles, uv 0 to 1 round it and
    /// across 0 on a and b's side, 1 on c and d's: a strip of a stroke. `weave0` and `weave1`
    /// shift the layer at the two ends (+ on unmirrored copies, - on mirrored ones) for over-under interlacing.
    public void quad(float2 a, float2 b, float2 c, float2 d, Piece piece, float u0 = 0.0, float u1 = 1.0, float weave0 = 0.0, float weave1 = 0.0)
    {
        MotifCorner ca = tiling.cornerAt(a, float2(u0, 0.0), 0.0, piece, weave0);
        MotifCorner cb = tiling.cornerAt(b, float2(u1, 0.0), 0.0, piece, weave1);
        MotifCorner cc = tiling.cornerAt(c, float2(u1, 1.0), 1.0, piece, weave1);
        MotifCorner cd = tiling.cornerAt(d, float2(u0, 1.0), 1.0, piece, weave0);
        add(ca, cb, cc, piece.detail);
        add(ca, cc, cd, piece.detail);
    }

    /// Fills path's outline (any simple polygon, hollows and all, up to 64 corners) by cutting
    /// off its ears; uv runs 0 to 1 over its box.
    public void fill<P : IPath>(P path, Piece piece)
    {
        uint n = min(path.points(), 64u);
        if (n < 3)
            return;
        float2 p[64];
        uint left[64];
        float2 low = float2(1e30), high = float2(-1e30);
        float area = 0.0;
        for (uint k = 0; k < n; k++)
        {
            p[k] = path.point(k);
            left[k] = k;
            low = min(low, p[k]);
            high = max(high, p[k]);
        }
        for (uint k = 0; k < n; k++)
        {
            float2 a = p[k], b = p[(k + 1) % n];
            area += a.x * b.y - b.x * a.y;
        }
        float turn = area >= 0.0 ? 1.0 : -1.0;
        float2 size = max(high - low, float2(1e-6));

        uint count = n, at = 0, missed = 0;
        while (count > 3)
        {
            uint i0 = left[(at + count - 1) % count], i1 = left[at % count], i2 = left[(at + 1) % count];
            float2 a = p[i0], b = p[i1], c = p[i2];
            float cornerTurn = ((b.x - a.x) * (c.y - a.y) - (b.y - a.y) * (c.x - a.x)) * turn;
            bool ear = cornerTurn > 0.0;
            for (uint k = 0; k < count && ear; k++)
            {
                uint o = left[k];
                if (o == i0 || o == i1 || o == i2)
                    continue;
                float2 q = p[o];
                float s0 = ((b.x - a.x) * (q.y - a.y) - (b.y - a.y) * (q.x - a.x)) * turn;
                float s1 = ((c.x - b.x) * (q.y - b.y) - (c.y - b.y) * (q.x - b.x)) * turn;
                float s2 = ((a.x - c.x) * (q.y - c.y) - (a.y - c.y) * (q.x - c.x)) * turn;
                if (s0 >= 0.0 && s1 >= 0.0 && s2 >= 0.0)
                    ear = false;
            }
            // A shape with no ear left (it crosses itself) is cut anyway, so it always ends.
            if (ear || missed > count)
            {
                add(tiling.cornerAt(a, (a - low) / size, -1.0, piece), tiling.cornerAt(b, (b - low) / size, -1.0, piece),
                    tiling.cornerAt(c, (c - low) / size, -1.0, piece), piece.detail);
                uint gone = at % count;
                for (uint k = gone; k + 1 < count; k++)
                    left[k] = left[k + 1];
                count--;
                at = gone % count;
                missed = 0;
            }
            else
            {
                at = (at + 1) % count;
                missed++;
            }
        }
        float2 a = p[left[0]], b = p[left[1]], c = p[left[2]];
        add(tiling.cornerAt(a, (a - low) / size, -1.0, piece), tiling.cornerAt(b, (b - low) / size, -1.0, piece),
            tiling.cornerAt(c, (c - low) / size, -1.0, piece), piece.detail);
    }

    /// Strokes path's outline `width` units wide (closed round to its first corner unless `closed`
    /// is false), each corner mitred: u runs 0 to 1 along it, across 0 to 1 over it. Open ends
    /// reach 5% of the width past their corners.
    public void stroke<P : IPath>(P path, float width, Piece piece, bool closed = true)
    {
        uint n = min(path.points(), 64u);
        if (n < 2)
            return;
        float2 p[64];
        float along[65];
        along[0] = 0.0;
        for (uint k = 0; k < n; k++)
            p[k] = path.point(k);
        if (!closed)
        {
            // Open ends reach a hair past their corners, so copies meeting end to end (Truchet arcs)
            // overlap rather than leave a crack where their corners round differently.
            p[0] -= normalize(p[1] - p[0] + 1e-9) * (0.05 * width);
            p[n - 1] += normalize(p[n - 1] - p[n - 2] + 1e-9) * (0.05 * width);
        }
        uint pieces = closed ? n : n - 1;
        for (uint k = 0; k < pieces; k++)
            along[k + 1] = along[k] + length(p[(k + 1) % n] - p[k]);
        float total = max(along[pieces], 1e-6);
        for (uint k = 0; k < pieces; k++)
        {
            uint k1 = (k + 1) % n;
            float2 s0 = mitre(p, n, k, closed) * (0.5 * width), s1 = mitre(p, n, k1, closed) * (0.5 * width);
            quad(p[k] + s0, p[k1] + s1, p[k1] - s1, p[k] - s0, piece, along[k] / total, along[k + 1] / total);
        }
    }

    /// The way out from corner k of an outline to its stroke's left edge, a unit stroke wide: the
    /// mitre, kept within 4 so sharp corners don't spike.
    float2 mitre(float2 p[64], uint n, uint k, bool closed)
    {
        bool hasIn = closed || k > 0, hasOut = closed || k + 1 < n;
        float2 dIn = hasIn ? normalize(p[k] - p[(k + n - 1) % n] + 1e-9) : float2(0.0);
        float2 dOut = hasOut ? normalize(p[(k + 1) % n] - p[k] + 1e-9) : dIn;
        if (!hasIn)
            dIn = dOut;
        float2 nIn = float2(-dIn.y, dIn.x), nOut = float2(-dOut.y, dOut.x);
        float2 m = normalize(nIn + nOut + 1e-9);
        return m / max(dot(m, nIn), 0.25);
    }

    /// A band `width` wide along the straight line from `from` to `to`, its ends cut along the lines
    /// heading `cutFrom` and `cutTo` through them (a strand of a star pattern, cut where a mirror or
    /// a turn of the group meets its copy, so the copies join without a seam).
    public void strip(float2 from, float2 to, float width, float2 cutFrom, float2 cutTo, Piece piece, float weaveFrom = 0.0, float weaveTo = 0.0)
    {
        float2 d = normalize(to - from + 1e-9);
        float2 side = float2(-d.y, d.x) * (0.5 * width);
        float2 a = tiling.crossing(from + side, d, from, cutFrom), b = tiling.crossing(from + side, d, to, cutTo);
        float2 c = tiling.crossing(from - side, d, to, cutTo), e = tiling.crossing(from - side, d, from, cutFrom);
        quad(a, b, c, e, piece, 0.0, 1.0, weaveFrom, weaveTo);
    }

    /// Works out page p's ball, or (p = pages) the whole motif's: run it after building
    /// (motif.bounds() is that pass).
    public void bound(uint p)
    {
        uint first = p < pages ? p * tiling.PAGE * 3 : 0;
        uint last = p < pages ? min((p + 1) * tiling.PAGE, triangles) * 3 : triangles * 3;
        float2 low = float2(1e30), high = float2(-1e30);
        for (uint k = first; k < last; k++)
        {
            low = min(low, corners[k].at);
            high = max(high, corners[k].at);
        }
        float2 middle = (low + high) * 0.5;
        float radius = 0.0;
        for (uint k = first; k < last; k++)
            radius = max(radius, length(corners[k].at - middle));
        balls[p] = last > first ? float4(middle, radius, 0.0) : float4(0.0);
    }

    /// How many corners and triangles page p holds: the mesh draw's counts:.
    public uint2 counts(uint p)
    {
        uint start = p * tiling.PAGE;
        uint here = start < triangles ? min(triangles - start, tiling.PAGE) : 0;
        return uint2(here * 3, here);
    }

    /// A mesh draw of copy `at` ([MeshDraw(126, 42, counts: …, copies: tiles)], a workgroup a copy):
    /// thread m.thread's corner moved by the copy, bent by `warp` and placed on the stage by
    /// `framing` (the stage's 1080 pixels high fill the item's height), and its triangle. The
    /// shade gets the corner's uv, i.world (its point in the motif, and layer) and, through tiling.part
    /// and tiling.across, its part and place across a stroke.
    public MeshPart placed(MeshPart m, Instance at, Warp warp, Framing framing)
    {
        uint k = min(m.thread, tiling.PAGE * 3 - 1);
        MotifCorner c = corners[at.page * tiling.PAGE * 3 + k];
        float2 staged = framing.staged(warp.warped(at.place.applied(c.at)));
        float unit = m.corner.rest.size.y / 1080.0;
        m.corner.position = m.corner.rest.position + staged * unit;
        m.corner.local = staged;
        m.corner.uv = c.uv;
        // Higher layers nearer; weave lifts unmirrored copies over mirrored ones at crossings.
        float height = c.layer + c.weave * (at.place.flips ? -1.0 : 1.0);
        m.corner.depth = -height * 8.0 - frac(float(at.move) * 0.618) * 0.05;
        m.corner.world = float3(c.at, height);
        m.corner.normal = float3(float(c.part), c.across, at.place.flips ? -1.0 : 1.0);
        uint t = min(m.thread, tiling.PAGE - 1);
        m.triangle = uint3(t * 3, t * 3 + 1, t * 3 + 2);
        return m;
    }
};

// ---- Tiles: the copies laid out this frame ---------------------------------------------------

/// One copy of one page of the motif: where it was moved to, its cell and which of the group's
/// moves made it.
public struct Instance
{
    public Affine place;
    public int2 cell;
    public uint move;
    public uint page;
};

/// Changes how copies are laid: which are kept, and each one's move after the group's. tiles.place
/// takes one; tiling.Plain keeps every copy as the group lays it.
public interface IArrangement
{
    /// Whether move `move` of cell `cell` is laid at all.
    public bool kept(int2 cell, uint move);
    /// The copy's move, changed as it likes: `middle` is where the motif's middle lands.
    public Affine arranged(Affine place, int2 cell, uint move, float2 middle);
};

namespace tiling
{
    /// Every copy, as the group lays it.
    public struct Plain : IArrangement
    {
        public bool kept(int2 cell, uint move) => true;
        public Affine arranged(Affine place, int2 cell, uint move, float2 middle) => place;
    };

    /// One of the group's `moves` a cell, picked at random by `seed`: Truchet tiles, when the
    /// motif sits round the cell's origin and the group turns it there (p4, p6, a rosette).
    public struct Picked : IArrangement
    {
        public uint moves;
        public float seed;

        public __init(uint moves, float seed = 0.0) { this.moves = max(moves, 1u); this.seed = seed; }
        public bool kept(int2 cell, uint move) => move == min(uint(random(float3(float2(cell), seed)) * moves), moves - 1);
        public Affine arranged(Affine place, int2 cell, uint move, float2 middle) => place;
    };

    /// The part of the motif an ItemInput of a tiles draw is on (Piece.part).
    public uint part(ItemInput i) => uint(i.normal.x + 0.5);

    /// How far across a stroke the pixel is, 0 to 1; -1 on a fill.
    public float across(ItemInput i) => i.normal.y;

    /// Whether the pixel's copy is mirrored (made by a mirror or a glide).
    public bool mirrored(ItemInput i) => i.normal.z < 0.0;

    /// How much of the pixel a stroke covers, its edges softened over `soft` pixels: 1 on fills.
    public float edge(ItemInput i, float soft = 1.0)
    {
        float a = i.normal.y;
        if (a < 0.0)
            return 1.0;
        float w = max(fwidth(a), 1e-5) * soft;
        return smoothstep(0.0, w, a) * smoothstep(0.0, w, 1.0 - a);
    }
}

/// The copies drawn this frame, a page of the motif each: [Size(n)] Tiles tiles; (n at most 65,535,
/// a draw's workgroups down). Laid out by tiles.lay(place) in graph(), with the stack's place pass
/// calling tiles.place; drawn by copies: tiles.
[Block(n)]
public struct Tiles
{
    public uint n;
    [Size(n)] List<Instance> items;
    [Copies] Stored<uint> tally;

    /// Empties it: run alone before the placing (tiles.begin() is that pass).
    public void clear() => tally = 0;

    /// How many copies it holds.
    public property uint count => min(tally, n);

    /// Copy i.
    public __subscript(uint i) -> Instance { get => items[i]; }

    /// Adds a copy; false when it was full.
    public bool add(Instance copy)
    {
        uint at;
        InterlockedAdd(tally, 1, at);
        if (at >= n)
        {
            InterlockedAdd(tally, 0u - 1u);
            return false;
        }
        items[at] = copy;
        return true;
    }

    /// Thread i of laying out `group`'s copies of `motif` that reach `domain`, changed by
    /// `arrangement`: a cell's moves a thread each, every page whose ball reaches the domain added.
    /// Run it over tiling.PLACES threads.
    public void place<A : IArrangement>(uint i, Symmetry group, Motif motif, Domain domain, A arrangement)
    {
        uint moves = group.moves;
        uint move, cell;
        if (group.repeats)
        {
            move = i % symmetry.MOST;
            cell = i / symmetry.MOST;
        }
        else
        {
            move = i;
            cell = 0;
        }
        if (move >= moves || cell >= tiling.WINDOW * tiling.WINDOW)
            return;
        float4 whole = motif.whole;
        int4 cells = group.cellsIn(domain, length(whole.xy) + whole.z);
        int2 c = cells.xy + int2(cell % tiling.WINDOW, cell / tiling.WINDOW);
        if (any(c > cells.zw) || !arrangement.kept(c, move))
            return;
        Affine place = Affine.moved(group.cellAt(c)).after(group.move(move));
        place = arrangement.arranged(place, c, move, place.applied(whole.xy));
        float stretch = place.stretch;
        for (uint p = 0; p < motif.used; p++)
        {
            float4 ball = motif.ball(p);
            if (!domain.holds(place.applied(ball.xy), ball.z * stretch))
                continue;
            Instance copy;
            copy.place = place;
            copy.cell = c;
            copy.move = move;
            copy.page = p;
            if (!add(copy))
                return;
        }
    }

    /// Every copy as the group lays it.
    public void place(uint i, Symmetry group, Motif motif, Domain domain) => place(i, group, motif, domain, tiling.Plain());
};

namespace tiling
{
    /// The motif's passes, called on it: motif.restart() empties it before the pieces; motif.bounds()
    /// works out each page's ball and the whole motif's after.
    [Pass(1, over: 1)]
    public void restart(uint i, Motif motif) => motif.clear();

    [Pass(over: pages + 1)]
    public void bounds(uint i, Motif motif)
    {
        if (i < motif.used || i == motif.pages)
            motif.bound(i);
    }

    /// The motif built again from nothing by the stack's own pass: motif.rebuild(make).
    [Schedule]
    public void rebuild(Motif motif, pass make)
    {
        motif.restart();
        make();
        motif.bounds();
    }

    /// Tiles' pass: tiles.begin() empties them before the placing.
    [Pass(1, over: 1)]
    public void begin(uint i, Tiles tiles) => tiles.clear();

    /// This frame's copies laid out by the stack's own pass (which calls tiles.place): tiles.lay(place).
    [Schedule]
    public void lay(Tiles tiles, pass place)
    {
        tiles.begin();
        place();
    }
}
