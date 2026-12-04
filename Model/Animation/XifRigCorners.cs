using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Xanadu.Ui.Systems.Canvas;

namespace Xanadu.Model.Animation;

/// <summary>
/// The triangles a drawer's rig stack draws from, kept on the GPU while their art lives: a part's art in its own
/// space, a bent part's skin points and weights (or, for a grid, its covered cells for the GPU to weigh it by), a
/// cloth's art cut into its grid's cells. Each is added the first time it is asked for and found again by the art it
/// came from.
/// </summary>
internal sealed class XifRigCorners
{
    private readonly List<GpuRigCorner> _corners = [];
    private readonly List<GpuRigSkinPoint> _skinPoints = [];
    private readonly List<GpuRigInfluence> _influences = [];
    private ConditionalWeakTable<ArtMesh, RigKept> _meshes = [];
    private ConditionalWeakTable<float[][], RigKept> _skins = [];
    private ConditionalWeakTable<RigClothArt.Cut, RigKept> _cuts = [];
    private ConditionalWeakTable<object, RigGridKept> _grids = [];
    private readonly List<uint> _cells = [];
    private int _gridSlots;

    /// <summary>Names the rest each grid skin is weighed for; never starts again, so a stamp the GPU still holds is never reused.</summary>
    private uint _stamp;

    private bool _changed = true;

    /// <summary>Drops everything kept, after art was edited in place.</summary>
    public void Forget()
    {
        _meshes = [];
        _skins = [];
        _cuts = [];
        _grids = [];
        _cells.Clear();
        _gridSlots = 0;
        _corners.Clear();
        _skinPoints.Clear();
        _influences.Clear();
        _changed = true;
    }

    /// <summary>Where a mesh's triangles sit, in its own space.</summary>
    public RigKept Of(ArtMesh mesh)
    {
        if (_meshes.TryGetValue(mesh, out RigKept? kept))
            return kept;
        kept = new RigKept(_corners.Count, mesh.Triangles.Length / 3);
        for (int k = 0; k < kept.Triangles * 3; k++)
        {
            int index = mesh.Triangles[k];
            _corners.Add(new GpuRigCorner
            {
                Point = mesh.Points[index], Art = mesh.Points[index], Colour = Of(mesh.Colors[index]), Curve = mesh.CurveAt(k), Skin = GpuRigCorner.NoSkin,
            });
        }
        _meshes.Add(mesh, kept);
        _changed = true;
        return kept;
    }

    /// <summary>
    /// A bent mesh's triangles: <paramref name="triangles"/> over skin points resting at <paramref name="restPoints"/>,
    /// each following <paramref name="bones"/> (the part's own bone first) by its <paramref name="weights"/>, and
    /// sitting at <paramref name="local"/> in the part's art.
    /// </summary>
    public RigKept Skin(IReadOnlyList<int> bones, float[][] weights, Vector2[] restPoints, Vector2[] local, int[] triangles, Color[] colours)
    {
        if (_skins.TryGetValue(weights, out RigKept? kept))
            return kept;
        int firstPoint = _skinPoints.Count;
        for (int p = 0; p < restPoints.Length; p++)
        {
            int first = _influences.Count;
            for (int b = 0; b < bones.Count && b < weights[p].Length; b++)
            {
                if (weights[p][b] > 0f)
                    _influences.Add(new GpuRigInfluence((uint)bones[b], b == 0 ? 1u : 0u, weights[p][b], 0u));
            }
            _skinPoints.Add(new GpuRigSkinPoint(restPoints[p], (uint)first, (uint)(_influences.Count - first)));
        }
        kept = new RigKept(_corners.Count, triangles.Length / 3);
        for (int k = 0; k < kept.Triangles * 3; k++)
            _corners.Add(new GpuRigCorner { Art = local[triangles[k]], Colour = Of(colours[triangles[k]]), Skin = (uint)(firstPoint + triangles[k]) });
        _skins.Add(weights, kept);
        _changed = true;
        return kept;
    }

    /// <summary>
    /// A bent grid's triangles, its weights left for the GPU to work out (weigh.slang): every point follows every one of
    /// the grid's bones. Found again by <paramref name="owner"/>; when <paramref name="rest"/> is not the one it was
    /// weighed for, its points move to their new rests and it takes a new stamp, so the GPU weighs it again.
    /// </summary>
    public RigGridKept Grid(object owner, object rest, RigGrid grid)
    {
        if (_grids.TryGetValue(owner, out RigGridKept? kept) && kept.Bones.SequenceEqual(grid.Bones) &&
            kept.Columns == grid.Columns && kept.Rows == grid.Rows)
        {
            if (!ReferenceEquals(kept.Rest, rest))
            {
                for (int p = 0; p < grid.RestPoints.Length; p++)
                    _skinPoints[kept.FirstPoint + p] = _skinPoints[kept.FirstPoint + p] with { Rest = grid.RestPoints[p] };
                (kept.Rest, kept.Blend, kept.Stamp) = (rest, grid.Blend, ++_stamp);
                _changed = true;
            }
            return kept;
        }

        int firstPoint = _skinPoints.Count, firstInfluence = _influences.Count, firstCell = _cells.Count;
        int count = grid.Bones.Count;
        for (int p = 0; p < grid.RestPoints.Length; p++)
        {
            _skinPoints.Add(new GpuRigSkinPoint(grid.RestPoints[p], (uint)_influences.Count, (uint)count));
            for (int b = 0; b < count; b++)
                _influences.Add(new GpuRigInfluence((uint)grid.Bones[b], b == 0 ? 1u : 0u, 0f, 1u));
        }
        foreach (bool covered in grid.Covered)
            _cells.Add(covered ? 1u : 0u);
        var corners = new RigKept(_corners.Count, grid.Triangles.Length / 3);
        for (int k = 0; k < corners.Triangles * 3; k++)
        {
            int index = grid.Triangles[k];
            _corners.Add(new GpuRigCorner { Art = grid.Local[index], Colour = Of(grid.Colours[index]), Skin = (uint)(firstPoint + index) });
        }
        kept = new RigGridKept(corners, firstPoint, firstInfluence, firstCell, _gridSlots++, grid.Columns, grid.Rows, [.. grid.Bones])
        {
            Rest = rest, Blend = grid.Blend, Stamp = ++_stamp,
        };
        _grids.AddOrUpdate(owner, kept);
        _changed = true;
        return kept;
    }

    /// <summary>The grid kept for <paramref name="owner"/>, if any.</summary>
    public RigGridKept? GridOf(object owner) => _grids.TryGetValue(owner, out RigGridKept? kept) ? kept : null;

    /// <summary>
    /// A cloth's art cut into its grid: each corner its cell (in <c>skin</c>), its place in it (in <c>point</c>) and
    /// where it sat in the art (in <c>art</c>).
    /// </summary>
    public RigKept Cut(RigClothArt.Cut cut)
    {
        if (_cuts.TryGetValue(cut, out RigKept? kept))
            return kept;
        kept = new RigKept(_corners.Count, cut.Triangles.Length / 3);
        Vector2 size = Vector2.Max(cut.Bounds.Size, new Vector2(1e-3f));
        foreach (int index in cut.Triangles)
            _corners.Add(new GpuRigCorner { Point = cut.InCell[index], Art = cut.Bounds.Position + cut.Uvs[index] * size, Colour = Of(cut.Colors[index]), Skin = (uint)cut.Cells[index] });
        _cuts.Add(cut, kept);
        _changed = true;
        return kept;
    }

    public void Send(HostLists lists)
    {
        if (!_changed)
            return;
        Send(lists, "corners", _corners);
        Send(lists, "skinPoints", _skinPoints);
        Send(lists, "influences", _influences);
        Send(lists, "skinCells", _cells);
        lists.Size("skinShares", Math.Max(1, _influences.Count));
        lists.Size("skinStamps", Math.Max(1, _gridSlots));
        _changed = false;
    }

    public static void Send<T>(HostLists lists, string name, List<T> items) where T : unmanaged
    {
        lists.Size(name, Math.Max(1, items.Count));
        lists.Set<T>(name, CollectionsMarshal.AsSpan(items));
    }

    public static Vector4 Of(Color c) => new(c.R, c.G, c.B, c.A);
}

/// <summary>Where some triangles sit in the kept corners.</summary>
internal sealed record RigKept(int First, int Triangles);

/// <summary>
/// A bent grid as the drawer hands it over: the bones its points follow (the part's own first), its points at rest
/// (rig space) and in its art, its triangles and colours, its size in points, which cells its art covers, and how
/// wide a joint's blend runs.
/// </summary>
internal sealed record RigGrid(IReadOnlyList<int> Bones, Vector2[] RestPoints, Vector2[] Local, int[] Triangles,
    Color[] Colours, int Columns, int Rows, bool[] Covered, float Blend);

/// <summary>
/// Where a bent grid sits in the kept lists (its corners, points, influences, a point's <see cref="Bones"/> apart, and
/// covered cells), its slot in <c>skinStamps</c>, and the rest, blend and stamp it is weighed for.
/// </summary>
internal sealed record RigGridKept(RigKept Corners, int FirstPoint, int FirstInfluence, int FirstCell, int Slot,
    int Columns, int Rows, int[] Bones)
{
    public object? Rest { get; set; }
    public float Blend { get; set; }
    public uint Stamp { get; set; }

    /// <summary>The job that has the GPU weigh it, at instance <paramref name="instance"/>'s rest.</summary>
    public GpuSkinWeigh Weigh(int instance) => new()
    {
        FirstPoint = (uint)FirstPoint, Columns = (uint)Columns, Rows = (uint)Rows, FirstCell = (uint)FirstCell,
        FirstInfluence = (uint)FirstInfluence, Bones = (uint)Bones.Length, Instance = (uint)instance, Stamp = Stamp,
        Blend = Blend, Slot = (uint)Slot,
    };

    /// <summary>Its weights as the GPU last reported them, a row a point; null before any report has them.</summary>
    public float[][]? Weights(MaterialReports reports)
    {
        int points = Columns * Rows;
        if (!reports.TryGet("skinShares", out ReadOnlySpan<float> shares) || shares.Length < FirstInfluence + points * Bones.Length)
            return null;
        var rows = new float[points][];
        for (int p = 0; p < points; p++)
            rows[p] = shares.Slice(FirstInfluence + p * Bones.Length, Bones.Length).ToArray();
        return rows;
    }
}
