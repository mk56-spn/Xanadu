using System.Collections.Generic;
using System.Linq;

namespace Xanadu.Slang;

/// <summary>
/// The handles of a chain's steps' own tagged values. A width, reach or blend (stroked's width, grown's amount, melted's
/// blend) is a dot out from the shape's right edge (inward for shrunk), and soft out from the bottom edge, in the placed
/// shape's units. A ring (repeated's radius) is a dot on the first copy's centre, a spacing (tiled's) one on the next copy
/// over on the diagonal, an elongated size out from the corner (all in the step's space, <see cref="Frame"/>), and an
/// added point (Outline, Polyline) at its local place. Only a written literal or tuned value gets one.
/// </summary>
public static class SlangStepHandles
{
    public static void Add(ShapeChain chain, SlangHandleTags tags, Func<string, int, IReadOnlyList<string>> parameterNames,
        Similarity placement, Vector2 extent, bool hasExtent, Vector2 canvas, List<ChainHandle> handles)
    {
        Vector2 rightEdge = placement.Apply(new Vector2(extent.X, 0));
        Vector2 bottomEdge = placement.Apply(new Vector2(0, extent.Y));
        for (int step = 0; step < chain.Steps.Count; step++)
        {
            HashSet<int> seen = [];
            ChainStep current = chain.Steps[step];
            foreach (HandleTag tag in tags.Of(current.Name))
            {
                if (Argument(current, tag, parameterNames, seen) is not { Writable: true, Value: { } value } arg)
                    continue;
                seen.Add(arg.Start);
                int argIndex = IndexOf(current, arg);
                switch (tag.Kind)
                {
                    case HandleKind.Width or HandleKind.Reach or HandleKind.Blend when hasExtent:
                    {
                        Vector2 dir = tag.Label == "in" ? -Vector2.UnitX : Vector2.UnitX;
                        Vector2 outward = Similarity.Turn(dir, placement.Angle);
                        handles.Add(new ChainHandle(tag.Kind, tag.Parameter, argIndex, rightEdge + outward * value[0] * SlangHandles.Out(tag.Kind), Vector2.Zero, step, dir));
                        break;
                    }
                    case HandleKind.Soft when hasExtent:
                    {
                        Vector2 outward = Similarity.Turn(Vector2.UnitY, placement.Angle);
                        handles.Add(new ChainHandle(tag.Kind, tag.Parameter, argIndex, bottomEdge + outward * value[0] * SlangHandles.Out(tag.Kind), Vector2.Zero, step, Vector2.UnitY));
                        break;
                    }
                    case HandleKind.Ring when Frame(placement, chain, step, canvas) is { } frame:
                        Vector2 first = FirstCopy(current, tags, parameterNames);
                        handles.Add(new ChainHandle(tag.Kind, tag.Parameter, argIndex, frame.Apply(first * value[0]), first * value[0], step, first));
                        break;
                    case HandleKind.Spacing when Frame(placement, chain, step, canvas) is { } frame:
                        var cell = new Vector2(value[0], value[^1]);
                        handles.Add(new ChainHandle(tag.Kind, tag.Parameter, argIndex, frame.Apply(cell), cell, step));
                        break;
                    case HandleKind.Size when Frame(placement, chain, step, canvas) is { } frame:
                    {
                        Vector2 baseExtent = hasExtent ? extent : Vector2.Zero;
                        Vector2 at = baseExtent + new Vector2(value[0], value[^1]) * 0.5f;
                        handles.Add(new ChainHandle(tag.Kind, tag.Parameter, argIndex, frame.Apply(at), at, step, Anchor: baseExtent));
                        break;
                    }
                    case HandleKind.Point when value.Length == 2:
                    {
                        var point = new Vector2(value[0], value[1]);
                        handles.Add(new ChainHandle(tag.Kind, tag.Parameter, argIndex, placement.Apply(point), point, step));
                        break;
                    }
                }
            }
        }
    }

    private static int IndexOf(ChainStep step, ChainArgument arg)
    {
        for (int i = 0; i < step.Arguments.Count; i++)
        {
            if (ReferenceEquals(step.Arguments[i], arg))
                return i;
        }

        return 0;
    }

    /// <summary>
    /// The space the step at <paramref name="step"/> works in (a wrap: repeated, tiled, elongated): the shape's placement with
    /// the runs before it undone; null when one of them can't be worked out.
    /// </summary>
    public static Similarity? Frame(Similarity placement, ShapeChain chain, int step, Vector2 canvas) =>
        ShapePlacement.Through(chain, step, canvas) is { } before ? placement.After(before.Inverse) : null;

    /// <summary>The way to repeated's first copy: half a slice round from the right, its count known; else straight right.</summary>
    private static Vector2 FirstCopy(ChainStep step, SlangHandleTags tags, Func<string, int, IReadOnlyList<string>> parameterNames) =>
        tags.Of(step.Name).FirstOrDefault(tag => tag.Kind == HandleKind.Count) is { Parameter: { } count }
        && SlangHandles.StepArgument(step, count, parameterNames, pair: false) is { Value: [> 0 and var n] }
            ? new Vector2(MathF.Cos(MathF.PI / n), MathF.Sin(MathF.PI / n))
            : Vector2.UnitX;

    /// <summary>The argument a step's tagged value is written as: spacing, size and point may be two numbers, the rest one.</summary>
    public static ChainArgument? Argument(ChainStep step, HandleTag tag, Func<string, int, IReadOnlyList<string>> parameterNames,
        HashSet<int>? taken = null) =>
        tag.Kind is HandleKind.Width or HandleKind.Reach or HandleKind.Ring or HandleKind.Spacing
            or HandleKind.Blend or HandleKind.Soft or HandleKind.Size or HandleKind.Point
            ? SlangHandles.StepArgument(step, tag.Parameter, parameterNames, pair: tag.Kind is HandleKind.Spacing or HandleKind.Size or HandleKind.Point, taken)
            : null;
}
