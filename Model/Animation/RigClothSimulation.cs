using System.Collections.Generic;

namespace Xanadu.Model.Animation;

/// <summary>
/// The clock and the shapes of a package's <see cref="RigCloth"/>s. The cloths themselves are simulated on the GPU
/// (the rig stack's <c>cloth.slang</c>) on a fixed timestep, as chains are: pinned points ride their bones, free points
/// fall and are held to their neighbours, and the side edges meet the leg colliders. This side counts the fixed steps
/// each update spends, notices when a cloth needs building again (a new grid, bone, pins or shape: see
/// <see cref="RigClothShape"/>), and keeps the points the GPU last reported, a few frames late, for picking.
/// </summary>
public sealed class RigClothSimulation
{
    public const float FixedStep = RigChainSimulation.FixedStep;

    /// <summary>Constraint passes per step; enough for the default grid to hang without stretching.</summary>
    public const int Iterations = 16;

    private static long _nextShape;

    private readonly List<(int Hash, long Number)> _shapes = [];
    private readonly List<Vector2[]> _seen = [];
    private RigFixedClock _clock;

    /// <summary>How many updates there have been; a drawer takes each update's steps once.</summary>
    public long Updates { get; private set; }

    /// <summary>Fixed steps the last update spent.</summary>
    public int Steps { get; private set; }

    /// <summary>How far past the last step the last update ended, 0 to 1.</summary>
    public float Blend => _clock.Blend;

    /// <summary>A number for cloth <paramref name="cloth"/>'s current shape, new whenever it is built again; -1 before the first update.</summary>
    public long ShapeOf(int cloth) => cloth >= 0 && cloth < _shapes.Count ? _shapes[cloth].Number : -1;

    /// <summary>
    /// The points as last drawn, row by row from the top edge, as the GPU reported them a few frames ago; empty before
    /// the first report or for a bad index.
    /// </summary>
    public IReadOnlyList<Vector2> Points(int cloth) => cloth >= 0 && cloth < _seen.Count ? _seen[cloth] : [];

    /// <summary>The points the GPU reported drawing for cloth <paramref name="cloth"/>.</summary>
    public void Seen(int cloth, ReadOnlySpan<Vector2> points)
    {
        while (_seen.Count <= cloth)
            _seen.Add([]);
        if (_seen[cloth].Length != points.Length)
            _seen[cloth] = new Vector2[points.Length];
        points.CopyTo(_seen[cloth]);
    }

    /// <summary>Drops all motion; the cloths hang from their bones again on the next update.</summary>
    public void Reset()
    {
        _shapes.Clear();
        _seen.Clear();
        _clock.Reset();
    }

    public void Update(RigPackage package, float delta)
    {
        if (_shapes.Count > package.Cloths.Count)
            _shapes.RemoveRange(package.Cloths.Count, _shapes.Count - package.Cloths.Count);
        for (int i = 0; i < package.Cloths.Count; i++)
        {
            int hash = RigClothShape.Hash(package, package.Cloths[i]);
            if (i < _shapes.Count && _shapes[i].Hash == hash)
                continue;
            (int, long) shape = (hash, ++_nextShape);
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
}
