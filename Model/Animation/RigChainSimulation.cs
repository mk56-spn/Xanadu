using System.Collections.Generic;

namespace Xanadu.Model.Animation;

/// <summary>
/// The clock and the shapes of a package's <see cref="RigChain"/>s. The chains themselves swing on the GPU (the rig
/// stack's <c>chain.slang</c>): each chain's first point follows its bone and the rest swing on a fixed timestep, so
/// they move the same at any frame rate, resting on a collider when the chain has one. This side counts the fixed
/// steps each update spends and notices when a chain needs building again (a new bone, segment count or length);
/// every other setting is read live, every frame.
/// </summary>
public sealed class RigChainSimulation
{
    public const float FixedStep = RigFixedClock.Step;

    private static long _nextShape;

    private readonly List<Shape> _shapes = [];
    private RigFixedClock _clock;

    /// <summary>How many updates there have been; a drawer takes each update's steps once.</summary>
    public long Updates { get; private set; }

    /// <summary>Fixed steps the last update spent.</summary>
    public int Steps { get; private set; }

    /// <summary>How far past the last step the last update ended, 0 to 1: what is drawn sits between the last two steps.</summary>
    public float Blend => _clock.Blend;

    /// <summary>
    /// A number for chain <paramref name="chain"/>'s current shape, new whenever it is built again (or after
    /// <see cref="Reset"/>); a drawer settles the chain from rest when it changes. -1 before the first update.
    /// </summary>
    public long ShapeOf(int chain) => chain >= 0 && chain < _shapes.Count ? _shapes[chain].Number : -1;

    /// <summary>Drops all motion; the chains hang from their bones again on the next update.</summary>
    public void Reset()
    {
        _shapes.Clear();
        _clock.Reset();
    }

    public void Update(RigPackage package, float delta)
    {
        if (_shapes.Count > package.Chains.Count)
            _shapes.RemoveRange(package.Chains.Count, _shapes.Count - package.Chains.Count);
        for (int i = 0; i < package.Chains.Count; i++)
        {
            RigChain chain = package.Chains[i];
            if (i < _shapes.Count && _shapes[i].Matches(chain))
                continue;
            var shape = new Shape(chain.Id, chain.BoneId, chain.Segments, chain.SegmentLength, ++_nextShape);
            if (i < _shapes.Count)
                _shapes[i] = shape;
            else
                _shapes.Add(shape);
        }

        _clock.Add(delta);
        Steps = 0;
        while (_clock.TryStep())
            Steps++;
        Updates++;
    }

    /// <summary>The world position of a chain's first point, or null when its bone is missing.</summary>
    public static Vector2? Anchor(RigPackage package, RigChain chain, Transform2D[] worldBones)
    {
        int bone = RigRig.FindBone(package, chain.BoneId);
        return bone >= 0 && bone < worldBones.Length
            ? worldBones[bone] * chain.Offset
            : null;
    }

    /// <summary>The world position of a chain's collider, or null when it has none or its bone is missing.</summary>
    public static Vector2? Collider(RigPackage package, RigChain chain, Transform2D[] worldBones)
    {
        int bone = RigRig.FindBone(package, chain.CollideBoneId);
        return chain.HasCollider && bone >= 0 && bone < worldBones.Length
            ? worldBones[bone] * chain.CollideOffset
            : null;
    }

    /// <summary>What a chain was built for: changing any of it builds it again.</summary>
    private readonly record struct Shape(string Id, string Bone, int Segments, float Length, long Number)
    {
        public bool Matches(RigChain chain) =>
            chain.Id == Id && chain.BoneId == Bone && chain.Segments == Segments && chain.SegmentLength == Length;
    }
}
