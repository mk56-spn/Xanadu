using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Xanadu.Ui.Systems.Canvas;

namespace Xanadu.Model.Animation;

/// <summary>
/// A drawer's cloths on the GPU: each simulation it draws holds its cloths' points in the rig stack's
/// <c>clothState</c>, from frame to frame, and each shape's rest points, links and triangles in lists kept while it
/// holds. Every frame each cloth drawn gets one run: the steps its clock spent, its settings, and this frame's pins,
/// tethers and leg capsules. What the GPU reports drawing goes back to the simulation, for picking points.
/// </summary>
internal sealed class XifRigCloths
{
    private readonly List<GpuClothRun> _runs = [];
    private readonly List<GpuClothHold> _pins = [], _tethers = [];
    private readonly List<GpuClothCapsule> _capsules = [];
    private readonly List<GpuClothRest> _rests = [];
    private readonly List<GpuClothLink> _links = [];
    private readonly List<GpuClothTriangle> _triangles = [];
    private readonly List<uint> _colours = [];
    private readonly ConditionalWeakTable<RigClothSimulation, Held> _held = [];
    private bool _shapesChanged = true;

    /// <summary>Cloth points and side memory handed out, which live on the GPU from frame to frame.</summary>
    private int _points, _sides;

    private long _generation;

    public void Clear()
    {
        _runs.Clear();
        _pins.Clear();
        _tethers.Clear();
        _capsules.Clear();
        _generation++;
    }

    /// <summary>The run of cloth <paramref name="cloth"/> of <paramref name="simulation"/> this frame, on the bones of <paramref name="instance"/>.</summary>
    public int Run(RigPackage package, RigClothSimulation simulation, int cloth, int instance, MaterialReports reports)
    {
        Held held = _held.GetValue(simulation, static _ => new Held());
        held.Fit(package.Cloths.Count);
        if (held.Generation != _generation)
        {
            held.Generation = _generation;
            Array.Fill(held.Runs, -1);
            held.Steps = held.Updates != simulation.Updates ? simulation.Steps : 0;
            held.Updates = simulation.Updates;
        }
        if (held.Runs[cloth] >= 0)
            return held.Runs[cloth];

        RigCloth c = package.Cloths[cloth];
        Kept kept = held.Cloths[cloth] ??= new Kept();
        long shape = simulation.ShapeOf(cloth);
        bool settle = kept.Shape != shape || kept.Rest is null;
        if (settle)
            Build(kept, RigClothShape.Of(package, c), shape);
        else if (reports.TryGet("clothState", out ReadOnlySpan<GpuClothPoint> state) && state.Length >= kept.FirstPoint + kept.Count)
            simulation.Seen(cloth, Drawn(state.Slice(kept.FirstPoint, kept.Count)));

        int capsules = _capsules.Count;
        foreach (RigClothCollider collider in c.Colliders)
        {
            int bone = RigRig.FindBone(package, collider.BoneId);
            if (collider.Radius > 0f && bone >= 0)
                _capsules.Add(new GpuClothCapsule(bone, collider.Radius, 0f, 0f));
        }
        int capsuleCount = _capsules.Count - capsules;
        bool clearSides = kept.Capsules != capsuleCount;
        if (clearSides)
        {
            kept.Capsules = capsuleCount;
            kept.FirstSide = _sides;
            _sides += c.Rows * 2 * capsuleCount;
        }

        int pins = _pins.Count, tethers = _tethers.Count;
        foreach (RigClothShape.Hold pin in kept.Rest!.Pins)
            _pins.Add(new GpuClothHold((uint)pin.Point, pin.Bone, pin.Offset, 0f));
        foreach (RigClothShape.Hold tether in kept.Rest.Tethers)
        {
            float radius = tether.Tether < c.Tethers.Count ? Math.Max(0f, c.Tethers[tether.Tether].Radius) : 0f;
            _tethers.Add(new GpuClothHold((uint)tether.Point, tether.Bone, tether.Offset, radius));
        }

        _runs.Add(new GpuClothRun
        {
            FirstPoint = (uint)kept.FirstPoint, Columns = (uint)c.Columns, Rows = (uint)c.Rows, Instance = (uint)instance,
            FirstRest = (uint)kept.FirstRest, FirstLink = (uint)kept.FirstLink, Links = (uint)kept.Rest.Links.Length,
            FirstTriangle = (uint)kept.FirstTriangle, Triangles = (uint)kept.Rest.LeastArea.Length,
            FirstPin = (uint)pins, Pins = (uint)(_pins.Count - pins), FirstTether = (uint)tethers, Tethers = (uint)(_tethers.Count - tethers),
            FirstCapsule = (uint)capsules, Capsules = (uint)capsuleCount, FirstSide = (uint)kept.FirstSide,
            Steps = (uint)held.Steps, Settle = settle ? 1u : 0u, ClearSides = clearSides ? 1u : 0u,
            Gravity = new Vector2(c.Lean, c.Gravity), Damping = Math.Clamp(c.Damping, 0f, 1f), Bend = Math.Clamp(c.Stiffness, 0f, 1f),
            Blend = simulation.Blend, Step = RigClothSimulation.FixedStep,
            FirstColour = (uint)kept.FirstColour, LinkColours = (uint)kept.Rest.LinkColours.Length - 1,
            TriangleColours = (uint)kept.Rest.TriangleColours.Length - 1,
        });
        held.Runs[cloth] = _runs.Count - 1;
        return _runs.Count - 1;
    }

    /// <summary>Cloth <paramref name="cloth"/>'s run this frame and its grid; null when it wasn't drawn.</summary>
    public (int Run, int Instance, int Columns, int Rows)? Drawn(RigClothSimulation simulation, int cloth) =>
        _held.TryGetValue(simulation, out Held? held) && held.Generation == _generation && cloth >= 0 && cloth < held.Runs.Length &&
        held.Runs[cloth] >= 0 && _runs[held.Runs[cloth]] is var run
            ? (held.Runs[cloth], (int)run.Instance, (int)run.Columns, (int)run.Rows)
            : null;

    /// <summary>Lays out a new shape's rest points, links and triangles, and a new place for its points.</summary>
    private void Build(Kept kept, RigClothShape shape, long number)
    {
        kept.Shape = number;
        kept.Rest = shape;
        kept.Count = shape.Rest.Length;
        kept.FirstPoint = _points;
        _points += shape.Rest.Length;
        kept.FirstRest = _rests.Count;
        for (int i = 0; i < shape.Rest.Length; i++)
            _rests.Add(new GpuClothRest(shape.Rest[i], shape.Pinned[i] ? 1u : 0u, 0u));
        kept.FirstLink = _links.Count;
        foreach (RigClothShape.Link link in shape.Links)
            _links.Add(new GpuClothLink { A = (uint)link.A, B = (uint)link.B, Rest = link.Rest, Strength = link.Strength, Slack = link.Slack ? 1u : 0u });
        kept.FirstTriangle = _triangles.Count;
        for (int t = 0; t < shape.LeastArea.Length; t++)
        {
            _triangles.Add(new GpuClothTriangle((uint)shape.Triangles[t * 3], (uint)shape.Triangles[t * 3 + 1],
                (uint)shape.Triangles[t * 3 + 2], shape.LeastArea[t]));
        }
        kept.FirstColour = _colours.Count;
        foreach (int start in shape.LinkColours)
            _colours.Add((uint)start);
        foreach (int start in shape.TriangleColours)
            _colours.Add((uint)start);
        kept.Capsules = -1;
        _shapesChanged = true;
    }

    private static Vector2[] Drawn(ReadOnlySpan<GpuClothPoint> points)
    {
        var drawn = new Vector2[points.Length];
        for (int i = 0; i < drawn.Length; i++)
            drawn[i] = points[i].Drawn;
        return drawn;
    }

    public void Send(CanvasMaterial material)
    {
        HostLists lists = material.Lists;
        XifRigCorners.Send(lists, "clothRuns", _runs);
        XifRigCorners.Send(lists, "clothPins", _pins);
        XifRigCorners.Send(lists, "clothTethers", _tethers);
        XifRigCorners.Send(lists, "clothCapsules", _capsules);
        if (_shapesChanged)
        {
            XifRigCorners.Send(lists, "clothRests", _rests);
            XifRigCorners.Send(lists, "clothLinks", _links);
            XifRigCorners.Send(lists, "clothTriangles", _triangles);
            XifRigCorners.Send(lists, "clothColours", _colours);
            _shapesChanged = false;
        }
        lists.Size("clothState", Math.Max(1, _points));
        lists.Size("clothSides", Math.Max(1, _sides));
        material.Set("clothCount", _runs.Count);
    }

    /// <summary>One simulation's cloths: where each sits on the GPU and the shape it was built for, and this frame's runs.</summary>
    private sealed class Held
    {
        public int[] Runs = [];
        public Kept?[] Cloths = [];
        public long Generation = -1, Updates = -1;
        public int Steps;

        public void Fit(int cloths)
        {
            if (Runs.Length == cloths)
                return;
            Array.Resize(ref Runs, cloths);
            Array.Resize(ref Cloths, cloths);
            Generation = -1;
        }
    }

    private sealed class Kept
    {
        public long Shape = long.MinValue;
        public RigClothShape? Rest;
        public int Count, FirstPoint, FirstRest, FirstLink, FirstTriangle, FirstColour, FirstSide, Capsules = -1;
    }
}

[StructLayout(LayoutKind.Sequential)]
internal struct GpuClothRun
{
    public uint FirstPoint, Columns, Rows, Instance;
    public uint FirstRest, FirstLink, Links, FirstTriangle;
    public uint Triangles, FirstPin, Pins, FirstTether;
    public uint Tethers, FirstCapsule, Capsules, FirstSide;
    public uint Steps, Settle, ClearSides, FirstColour;
    public Vector2 Gravity;
    public float Damping, Bend;
    public float Blend, Step;
    public uint LinkColours, TriangleColours;
}

[StructLayout(LayoutKind.Sequential)]
internal readonly record struct GpuClothRest(Vector2 At, uint Pinned, uint Pad);

[StructLayout(LayoutKind.Sequential)]
internal struct GpuClothLink
{
    public uint A, B;
    public float Rest, Strength;
    public uint Slack, Pad0, Pad1, Pad2;
}

[StructLayout(LayoutKind.Sequential)]
internal readonly record struct GpuClothTriangle(uint A, uint B, uint C, float Least);

[StructLayout(LayoutKind.Sequential)]
internal readonly record struct GpuClothHold(uint Point, int Bone, Vector2 Offset, float Radius)
{
    private readonly float _pad0, _pad1, _pad2;
}

[StructLayout(LayoutKind.Sequential)]
internal readonly record struct GpuClothCapsule(int Bone, float Radius, float Pad0, float Pad1);

[StructLayout(LayoutKind.Sequential)]
internal readonly record struct GpuClothPoint(Vector2 Now, Vector2 Previous, Vector2 Before, Vector2 Drawn);
