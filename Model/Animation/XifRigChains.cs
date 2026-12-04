using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Xanadu.Ui.Systems.Canvas;

namespace Xanadu.Model.Animation;

/// <summary>
/// A drawer's chains on the GPU: each simulation it draws holds its chains' points in the rig stack's
/// <c>chainState</c>, which lives from frame to frame. Every frame each chain drawn gets one run (its settings, the
/// steps its simulation's clock spent since the drawer last took them, and whether to settle it from rest); the
/// stack swings it and places its art.
/// </summary>
internal sealed class XifRigChains
{
    private readonly List<GpuRigChainRun> _runs = [];
    private readonly ConditionalWeakTable<RigChainSimulation, Held> _held = [];

    /// <summary>Chain points handed out in <c>chainState</c>, and sheet rows this frame.</summary>
    private int _points, _rows;

    /// <summary>Counts the times the runs started again; a simulation's runs from before are gone.</summary>
    private long _generation;

    /// <summary>Starts the frame's runs again.</summary>
    public void Clear()
    {
        _runs.Clear();
        _rows = 0;
        _generation++;
    }

    /// <summary>
    /// The run of chain <paramref name="chain"/> of <paramref name="simulation"/> this frame, anchored on the bones
    /// of <paramref name="instance"/>; the art laid on it spans <paramref name="artAt"/> + <paramref name="artSize"/>.
    /// A chain drawn again in the same frame shares its first run.
    /// </summary>
    public int Run(RigPackage package, RigChainSimulation simulation, int chain, int instance, Vector2 artAt, Vector2 artSize)
    {
        Held held = _held.GetValue(simulation, static _ => new Held());
        held.Fit(package.Chains.Count);
        if (held.Generation != _generation)
        {
            held.Generation = _generation;
            Array.Fill(held.Runs, -1);
            // Each update's steps are taken once, by the first frame that draws after it.
            held.Steps = held.Updates != simulation.Updates ? simulation.Steps : 0;
            held.Updates = simulation.Updates;
        }
        if (held.Runs[chain] >= 0)
            return held.Runs[chain];

        RigChain c = package.Chains[chain];
        int points = Math.Max(1, c.Segments) + 1;
        long shape = simulation.ShapeOf(chain);
        bool settle = held.Shapes[chain] != shape || held.Counts[chain] != points;
        if (settle)
        {
            held.Shapes[chain] = shape;
            held.Counts[chain] = points;
            held.Firsts[chain] = _points;
            _points += points;
        }

        _runs.Add(new GpuRigChainRun
        {
            FirstPoint = (uint)held.Firsts[chain], Points = (uint)points, Instance = (uint)instance,
            Bone = RigRig.FindBone(package, c.BoneId), Offset = c.Offset,
            Gravity = new Vector2(c.Lean, c.Gravity), Damping = c.Damping, Length = Math.Max(0.001f, c.SegmentLength),
            Radius = c.HasCollider ? c.CollideRadius : 0f, ColliderBone = c.HasCollider ? RigRig.FindBone(package, c.CollideBoneId) : -1,
            ColliderOffset = c.CollideOffset, Steps = (uint)held.Steps, Settle = settle ? 1u : 0u, Blend = simulation.Blend,
            Step = RigChainSimulation.FixedStep, Width = c.Width, Sheet = c.Sheet ? 1u : 0u, FirstRow = (uint)_rows,
            ArtAt = artAt, ArtSize = artSize,
        });
        if (c.Sheet)
            _rows += (points - 1) * RigChainArt.SheetSteps + 1;
        held.Runs[chain] = _runs.Count - 1;
        return _runs.Count - 1;
    }

    /// <summary>Chain <paramref name="chain"/>'s run this frame, its instance and how many points it has; null when it wasn't drawn.</summary>
    public (int Run, int Instance, int Points)? Drawn(RigChainSimulation simulation, int chain) =>
        _held.TryGetValue(simulation, out Held? held) && held.Generation == _generation && chain >= 0 && chain < held.Runs.Length &&
        held.Runs[chain] >= 0
            ? (held.Runs[chain], (int)_runs[held.Runs[chain]].Instance, (int)_runs[held.Runs[chain]].Points)
            : null;

    /// <summary>A guide's line piece: a unit square round the origin, its length down Y.</summary>
    public static ArtMesh Line { get; } = new(
        [new(-0.5f, -0.5f), new(0.5f, -0.5f), new(0.5f, 0.5f), new(-0.5f, 0.5f)],
        [Colors.White, Colors.White, Colors.White, Colors.White], [0, 1, 2, 0, 2, 3], new Rect2(-0.5f, -0.5f, 1f, 1f));

    /// <summary>A guide's dot: a unit-wide circle round the origin.</summary>
    public static ArtMesh Dot { get; } = Circle(16);

    private static ArtMesh Circle(int sides)
    {
        var points = new Vector2[sides + 1];
        var colours = new Color[sides + 1];
        var triangles = new int[sides * 3];
        colours[0] = Colors.White;
        for (int i = 0; i < sides; i++)
        {
            float angle = MathF.Tau * i / sides;
            points[i + 1] = new Vector2(MathF.Cos(angle), MathF.Sin(angle)) * 0.5f;
            colours[i + 1] = Colors.White;
            (triangles[3 * i], triangles[3 * i + 1], triangles[3 * i + 2]) = (0, i + 1, (i + 1) % sides + 1);
        }
        return new ArtMesh(points, colours, triangles, new Rect2(-0.5f, -0.5f, 1f, 1f));
    }

    public void Send(CanvasMaterial material)
    {
        HostLists lists = material.Lists;
        lists.Size("chainRuns", Math.Max(1, _runs.Count));
        lists.Set<GpuRigChainRun>("chainRuns", CollectionsMarshal.AsSpan(_runs));
        lists.Size("chainState", Math.Max(1, _points));
        lists.Size("sheetRows", Math.Max(1, _rows));
        material.Set("chainCount", _runs.Count);
    }

    /// <summary>Where one simulation's chains sit in <c>chainState</c>, the shapes they were settled for, and this frame's runs.</summary>
    private sealed class Held
    {
        public int[] Runs = [], Firsts = [], Counts = [];
        public long[] Shapes = [];
        public long Generation = -1, Updates = -1;
        public int Steps;

        public void Fit(int chains)
        {
            if (Runs.Length == chains)
                return;
            Array.Resize(ref Runs, chains);
            Array.Resize(ref Firsts, chains);
            Array.Resize(ref Counts, chains);
            int was = Shapes.Length;
            Array.Resize(ref Shapes, chains);
            Array.Fill(Shapes, long.MinValue, Math.Min(was, chains), Math.Max(0, chains - was));
            Generation = -1;
        }
    }
}

[StructLayout(LayoutKind.Sequential)]
internal struct GpuRigChainRun
{
    public uint FirstPoint, Points, Instance;
    public int Bone;
    public Vector2 Offset, Gravity;
    public float Damping, Length, Radius;
    public int ColliderBone;
    public Vector2 ColliderOffset;
    public uint Steps, Settle;
    public float Blend, Step, Width;
    public uint Sheet, FirstRow;
    public float Pad;
    public Vector2 ArtAt, ArtSize;
}
