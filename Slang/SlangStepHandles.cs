using System.Collections.Generic;
using System.Linq;

namespace Xanadu.Slang;

/// <summary>
/// The handles of a chain's steps' own tagged values. A width or a reach (stroked's width, grown's amount) is a dot out
/// from the shape's right edge, in the placed shape's units, as the step measures them. A ring (repeated's radius) is a
/// dot on the first copy's centre and a spacing (tiled's) one on the next copy over on the diagonal, both in the space
/// of the step that makes the copies (<see cref="Frame"/>). Only a written literal or tuned value gets one.
/// </summary>
public static class SlangStepHandles
{
    public static void Add(ShapeChain chain, SlangHandleTags tags, Func<string, int, IReadOnlyList<string>> parameterNames,
        Similarity placement, Vector2 extent, Vector2 canvas, List<ChainHandle> handles)
    {
        Vector2 edge = placement.Apply(new Vector2(extent.X, 0)), outward = Similarity.Turn(Vector2.UnitX, placement.Angle);
        for (int step = 0; step < chain.Steps.Count; step++)
        {
            foreach (HandleTag tag in tags.Of(chain.Steps[step].Name))
            {
                if (Argument(chain.Steps[step], tag, parameterNames) is not { Writable: true, Value: { } value })
                    continue;
                switch (tag.Kind)
                {
                    case HandleKind.Width or HandleKind.Reach:
                        handles.Add(new ChainHandle(tag.Kind, tag.Parameter, 0, edge + outward * value[0] * SlangHandles.Out(tag.Kind), Vector2.Zero, step));
                        break;
                    case HandleKind.Ring when Frame(placement, chain, step, canvas) is { } frame:
                        Vector2 first = FirstCopy(chain.Steps[step], tags, parameterNames);
                        handles.Add(new ChainHandle(tag.Kind, tag.Parameter, 0, frame.Apply(first * value[0]), first * value[0], step, first));
                        break;
                    case HandleKind.Spacing when Frame(placement, chain, step, canvas) is { } frame:
                        var cell = new Vector2(value[0], value[^1]);
                        handles.Add(new ChainHandle(tag.Kind, tag.Parameter, 0, frame.Apply(cell), cell, step));
                        break;
                }
            }
        }
    }

    /// <summary>
    /// The space the step at <paramref name="step"/> works in (a wrap: repeated, tiled): the shape's placement with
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

    /// <summary>The argument a step's tagged value is written as: a spacing may be one number or two, the rest one.</summary>
    public static ChainArgument? Argument(ChainStep step, HandleTag tag, Func<string, int, IReadOnlyList<string>> parameterNames) =>
        tag.Kind is HandleKind.Width or HandleKind.Reach or HandleKind.Ring or HandleKind.Spacing
            ? SlangHandles.StepArgument(step, tag.Parameter, parameterNames, pair: tag.Kind == HandleKind.Spacing)
            : null;
}
