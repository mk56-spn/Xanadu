using System.Collections.Generic;
using System.Runtime.InteropServices;
using Xanadu.Core.Items;
using Xanadu.Ui.Systems.Canvas;

namespace Xanadu.Model.Animation;

/// <summary>
/// A drawer's bridged parts on the GPU: every frame each bridged part drawn gets a run naming its kind, its bones and
/// its settings (and, for a pinned shape, its art's points and the pins that hold them); the rig stack's
/// <c>bridge</c> lays its shape out from the bones and triangulates it into room handed out here.
/// </summary>
internal sealed class XifRigBridges
{
    private const uint Pins = 0, Torso = 1, Tube = 2;

    private readonly List<GpuBridgeRun> _runs = [];
    private readonly List<GpuBridgePolygon> _polygons = [];
    private readonly List<GpuBridgeSource> _sources = [];
    private readonly List<GpuBridgePin> _pins = [];
    private readonly Dictionary<(int, int), (int First, int Count)> _held = [];

    /// <summary>Scratch points and made corners handed out this frame.</summary>
    private int _cage, _corners;

    public void Clear()
    {
        _runs.Clear();
        _polygons.Clear();
        _sources.Clear();
        _pins.Clear();
        _cage = 0;
        _corners = 0;
    }

    /// <summary>
    /// Part <paramref name="part"/> of <paramref name="instance"/> bridged by <paramref name="bridge"/>, its own art
    /// <paramref name="source"/>: where its triangles will sit in <c>bridgeCorners</c> and how many; null when it
    /// can't be bridged (a bone missing, no art to pin), so the part draws as it is; and its run's index.
    /// </summary>
    public (int First, int Triangles, int Run)? Run(RigPackage package, int instance, int part, RigBridge bridge, XifGeometry source)
    {
        var run = new GpuBridgeRun { Instance = (uint)instance, Part = (uint)part, FirstPolygon = (uint)_polygons.Count, Bone0 = -1, Bone1 = -1, Bone2 = -1, Bone3 = -1 };
        int first = _corners;
        switch (bridge.Kind)
        {
            case RigBridgeKind.TorsoQuad:
                int tl = RigRig.FindBone(package, bridge.TopLeftBone), tr = RigRig.FindBone(package, bridge.TopRightBone);
                int bl = RigRig.FindBone(package, bridge.BottomLeftBone), br = RigRig.FindBone(package, bridge.BottomRightBone);
                if (tl < 0 || tr < 0 || bl < 0 || br < 0)
                    return null;
                run.Kind = Torso;
                (run.Bone0, run.Bone1, run.Bone2, run.Bone3) = (tl, tr, bl, br);
                run.Shape0 = new Vector4(bridge.TopMargin, bridge.BottomMargin, bridge.WaistPinch, 0f);
                Polygon(8, true, bridge.Fill, 0);
                break;
            case RigBridgeKind.LimbTube:
                int a = RigRig.FindBone(package, bridge.BoneA);
                if (a < 0)
                    return null;
                Vector2 tip = package.Skeleton.Bones[a].Tip;
                run.Kind = Tube;
                (run.Bone0, run.Bone1) = (a, RigRig.FindBone(package, bridge.BoneB));
                run.Shape0 = new Vector4(bridge.StartWidth, bridge.MidWidth, bridge.EndWidth, bridge.CapRoundness);
                run.Shape1 = new Vector4(bridge.ElbowBulge, 0f, 0f, 0f);
                run.Tip = tip;
                run.HasTip = tip.LengthSquared() > 1e-3f ? 1u : 0u;
                Polygon(8, true, bridge.Fill, 0);
                break;
            default:
                if (!Pinned(package, bridge, source))
                    return null;
                run.Kind = Pins;
                break;
        }
        run.Polygons = (uint)_polygons.Count - run.FirstPolygon;
        if (_corners == first)
        {
            _polygons.RemoveRange((int)run.FirstPolygon, (int)run.Polygons);
            return null;
        }
        _runs.Add(run);
        return (first, (_corners - first) / 3, _runs.Count - 1);
    }

    /// <summary>A pinned shape's polygons: each point of the art, held by the pins on it, each point's pins together.</summary>
    private bool Pinned(RigPackage package, RigBridge bridge, XifGeometry source)
    {
        if (source.Polygons.Count == 0)
            return false;
        _held.Clear();
        foreach (RigVertexPin pin in bridge.Pins)
        {
            if (pin.Weight > 0f && pin.PolygonIndex >= 0 && pin.PolygonIndex < source.Polygons.Count && pin.PointIndex >= 0 &&
                pin.PointIndex < source.Polygons[pin.PolygonIndex].Points.Count && RigRig.FindBone(package, pin.BoneId) >= 0)
            {
                _held.TryAdd((pin.PolygonIndex, pin.PointIndex), (0, 0));
            }
        }
        foreach ((int Poly, int Point) key in new List<(int, int)>(_held.Keys))
        {
            int first = _pins.Count;
            foreach (RigVertexPin pin in bridge.Pins)
            {
                int bone = RigRig.FindBone(package, pin.BoneId);
                if (pin.Weight > 0f && bone >= 0 && pin.PolygonIndex == key.Poly && pin.PointIndex == key.Point)
                    _pins.Add(new GpuBridgePin(bone, pin.Weight, pin.LocalOffset));
            }
            _held[key] = (first, _pins.Count - first);
        }
        for (int p = 0; p < source.Polygons.Count; p++)
        {
            XifPolygon polygon = source.Polygons[p];
            int firstSource = _sources.Count;
            for (int k = 0; k < polygon.Points.Count; k++)
            {
                (int First, int Count) pins = _held.TryGetValue((p, k), out var held) ? held : (0, 0);
                _sources.Add(new GpuBridgeSource(polygon.Points[k], (uint)pins.First, (uint)pins.Count));
            }
            Polygon(polygon.Points.Count, polygon.Kind == XifShapeKind.Curve, polygon.Fill, firstSource);
        }
        return true;
    }

    /// <summary>Room for one polygon of <paramref name="count"/> cage points: its scratch, and as many triangles as it can make.</summary>
    private void Polygon(int count, bool curve, Color fill, int firstSource)
    {
        int triangles = curve ? (count >= 4 && count % 2 == 0 ? count - 2 + count / 2 : 0) : Math.Max(0, count - 2);
        if (triangles == 0)
            return;
        _polygons.Add(new GpuBridgePolygon
        {
            FirstSource = (uint)firstSource, Count = (uint)count, Curve = curve ? 1u : 0u, FirstCage = (uint)_cage,
            FirstOut = (uint)_corners, Capacity = (uint)triangles, Fill = XifRigCorners.Of(fill),
        });
        _cage += count;
        _corners += triangles * 3;
    }

    public void Send(CanvasMaterial material)
    {
        HostLists lists = material.Lists;
        XifRigCorners.Send(lists, "bridgeRuns", _runs);
        XifRigCorners.Send(lists, "bridgePolygons", _polygons);
        XifRigCorners.Send(lists, "bridgeSources", _sources);
        XifRigCorners.Send(lists, "bridgePins", _pins);
        lists.Size("bridgeCage", Math.Max(1, _cage));
        lists.Size("bridgeHull", Math.Max(1, _cage));
        lists.Size("bridgeLeft", Math.Max(1, _cage));
        lists.Size("bridgeCorners", Math.Max(1, _corners));
        lists.Size("bridgeBoxes", Math.Max(1, _runs.Count));
        material.Set("bridgeCount", _runs.Count);
    }
}

[StructLayout(LayoutKind.Sequential)]
internal struct GpuBridgeRun
{
    public uint Kind, Instance, Part, FirstPolygon;
    public uint Polygons, Pad0, Pad1, Pad2;
    public int Bone0, Bone1, Bone2, Bone3;
    public Vector4 Shape0, Shape1;
    public Vector2 Tip;
    public uint HasTip, Pad3;
}

[StructLayout(LayoutKind.Sequential)]
internal struct GpuBridgePolygon
{
    public uint FirstSource, Count, Curve, FirstCage;
    public uint FirstOut, Capacity, Pad0, Pad1;
    public Vector4 Fill;
}

[StructLayout(LayoutKind.Sequential)]
internal readonly record struct GpuBridgeSource(Vector2 At, uint FirstPin, uint Pins);

[StructLayout(LayoutKind.Sequential)]
internal readonly record struct GpuBridgePin(int Bone, float Weight, Vector2 Offset);
