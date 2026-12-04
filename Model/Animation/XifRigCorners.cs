using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Xanadu.Ui.Systems.Canvas;

namespace Xanadu.Model.Animation;

/// <summary>
/// The triangles a drawer's rig stack draws from, kept on the GPU while their art lives: a part's art in its own
/// space, a bent part's skin points and weights, a cloth's art cut into its grid's cells. Each is added the first time
/// it is asked for and found again by the art it came from.
/// </summary>
internal sealed class XifRigCorners
{
    private readonly List<GpuRigCorner> _corners = [];
    private readonly List<GpuRigSkinPoint> _skinPoints = [];
    private readonly List<GpuRigInfluence> _influences = [];
    private ConditionalWeakTable<ArtMesh, RigKept> _meshes = [];
    private ConditionalWeakTable<float[][], RigKept> _skins = [];
    private ConditionalWeakTable<RigClothArt.Cut, RigKept> _cuts = [];
    private bool _changed = true;

    /// <summary>Drops everything kept, after art was edited in place.</summary>
    public void Forget()
    {
        _meshes = [];
        _skins = [];
        _cuts = [];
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
                    _influences.Add(new GpuRigInfluence((uint)bones[b], b == 0 ? 1u : 0u, weights[p][b], 0f));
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
