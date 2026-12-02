using System.Collections.Generic;

namespace Xanadu.Slang;

/// <summary>
/// What a drag writes: the text between two offsets replaced (equal for an insert), or, for a
/// value bound to a tuned uniform, that value set instead.
/// </summary>
public readonly record struct HandleEdit(int From, int To, string Text, string? Uniform, float[] Value);

/// <summary>
/// A handle being dragged: everything as it was when it was taken, so each pull works the new
/// value out from there and the pointer's way since (no error builds up as the text changes under it).
/// </summary>
public sealed class SlangHandleDrag
{
    private readonly ChainHandles _shape;
    private readonly Vector2 _taken;
    private readonly float[] _value;

    public ChainHandle Handle { get; }

    /// <summary>Where the dragged chain's shape name starts: how it is found again in the changed text.</summary>
    public int ChainStart => _shape.Chain.Start;

    private SlangHandleDrag(ChainHandles shape, ChainHandle handle, Vector2 pointer, float[] value)
    {
        _shape = shape;
        Handle = handle;
        _taken = pointer;
        _value = value;
    }

    /// <summary>Takes <paramref name="handle"/> of <paramref name="shape"/> with the pointer at <paramref name="pointer"/>, from the preview's centre.</summary>
    public static SlangHandleDrag Take(ChainHandles shape, ChainHandle handle, Vector2 pointer, Func<string, int, IReadOnlyList<string>> parameterNames) =>
        new(shape, handle, pointer, Current(shape.Chain, handle, parameterNames));

    /// <summary>The value with the pointer now at <paramref name="pointer"/>.</summary>
    public float[] Pull(Vector2 pointer, Vector2 canvas)
    {
        Vector2 delta = pointer - _taken;
        Vector2 origin = _shape.Origin;
        switch (Handle.Kind)
        {
            case HandleKind.Move:
            {
                Similarity after = ShapePlacement.AfterFirstRun(_shape.Chain, canvas) ?? Similarity.Identity;
                Vector2 moved = after.Unlinear(delta);
                return [_value[0] + moved.X, _value[1] + moved.Y];
            }
            case HandleKind.Turn:
            {
                float from = Angle(_taken - origin), to = Angle(pointer - origin);
                float turned = MathF.IEEERemainder(to - from, MathF.Tau);
                return [_value[0] + turned];
            }
            case HandleKind.Scale:
            {
                float from = MathF.Max(Vector2.Distance(_taken, origin), 1), to = MathF.Max(Vector2.Distance(pointer, origin), 1);
                return [MathF.Max(_value[0] * to / from, 0.01f)];
            }
        }

        if (Handle.Kind is HandleKind.Ring or HandleKind.Spacing || (Handle.Step >= 0 && Handle.Kind == HandleKind.Size))
        {
            // In the space of the step that makes the copies or elongates the shape.
            Similarity frame = SlangStepHandles.Frame(_shape.Placement, _shape.Chain, Handle.Step, canvas) ?? _shape.Placement;
            Vector2 moved = Handle.Local + frame.Unlinear(delta);
            if (Handle.Kind == HandleKind.Ring)
                return [MathF.Max(Vector2.Dot(moved, Handle.Toward), 0)];
            if (Handle.Kind == HandleKind.Size)
            {
                Vector2 stretch = (moved - Handle.Anchor) * 2;
                return _value.Length == 2 ? [MathF.Max(stretch.X, 0), MathF.Max(stretch.Y, 0)] : [MathF.Max((stretch.X + stretch.Y) * 0.5f, 0)];
            }

            Vector2 at = Vector2.Abs(moved);
            return _value.Length == 2 ? [MathF.Max(at.X, 1), MathF.Max(at.Y, 1)] : [MathF.Max((at.X + at.Y) * 0.5f, 1)];
        }

        if (Handle.Step >= 0)
        {
            if (Handle.Kind == HandleKind.Point)
            {
                Vector2 point = Handle.Local + _shape.Placement.Unlinear(delta);
                return [point.X, point.Y];
            }

            // A step's own value is in the placed shape's units: the pointer's way along its outward direction.
            Vector2 dir = Handle.Toward == Vector2.Zero ? Vector2.UnitX : Handle.Toward;
            Vector2 outward = Similarity.Turn(dir, _shape.Placement.Angle);
            return [MathF.Max(_value[0] + Vector2.Dot(delta, outward) / SlangHandles.Out(Handle.Kind), 0)];
        }

        Vector2 local = Handle.Local + _shape.Placement.Unlinear(delta);
        Vector2 extent = _shape.Extent;
        return Handle.Kind switch
        {
            HandleKind.Angle => [Opening(local)],
            HandleKind.Width when Handle.Toward != Vector2.Zero => [MathF.Max(2 * Vector2.Dot(local - Handle.Anchor, Handle.Toward), 0)],
            HandleKind.Width or HandleKind.Reach => [MathF.Max((local.Length() - extent.X) / SlangHandles.Out(Handle.Kind), 0)],
            HandleKind.Radius => [Vector2.Distance(local, Handle.Anchor)],
            HandleKind.Size or HandleKind.Half => Sized(local, Handle.Kind == HandleKind.Size ? 2 : 1),
            HandleKind.Corner when _value.Length == 4 => Corner4(local, extent),
            HandleKind.Corner => [Math.Clamp(extent.X - local.X, 0, MathF.Min(extent.X, extent.Y))],
            HandleKind.Point => [local.X, local.Y],
            HandleKind.Ratio => [RangedRatio(local, extent)],
            HandleKind.Offset => [Vector2.Dot(local, Handle.Toward)],
            HandleKind.Span => [MathF.Max(2 * Vector2.Dot(local, Handle.Toward), 0)],
            _ => _value,
        };
    }

    private float RangedRatio(Vector2 local, Vector2 extent)
    {
        float arm = MathF.Max(Handle.Toward.Y != 0 ? extent.Y : extent.X, 1);
        float t = Math.Clamp(Vector2.Dot(local, Handle.Toward) / arm, 0, 1);
        Vector2 range = Handle.Range.Y > Handle.Range.X ? Handle.Range : new Vector2(0, 1);
        return range.X + t * (range.Y - range.X);
    }

    private float[] Corner4(Vector2 local, Vector2 extent)
    {
        float[] next = [.. _value];
        float inset = Handle.Axis < 2 ? extent.X - local.X : extent.X + local.X;
        next[Handle.Axis] = Math.Clamp(inset, 0, MathF.Min(extent.X, extent.Y));
        return next;
    }

    /// <summary>The angle between <paramref name="local"/> and the way the dragged angle is measured from, 0 to π.</summary>
    private float Opening(Vector2 local) =>
        local.LengthSquared() < 1e-6f ? _value[0] : MathF.Acos(Math.Clamp(Vector2.Dot(Vector2.Normalize(local), Handle.Toward), -1, 1));

    /// <summary>A size from a dragged grip: only its axis changes, both for the corner.</summary>
    private float[] Sized(Vector2 local, float factor) => Handle.Axis switch
    {
        0 => [MathF.Abs(local.X) * factor, _value[1]],
        1 => [_value[0], MathF.Abs(local.Y) * factor],
        _ => [MathF.Abs(local.X) * factor, MathF.Abs(local.Y) * factor],
    };

    /// <summary>
    /// The edit that gives the handle's value <paramref name="value"/> in <paramref name="chain"/> (the
    /// dragged chain found again in the text as it is now); null when it can't be written there.
    /// </summary>
    public HandleEdit? Edit(ShapeChain chain, float[] value, Func<string, int, IReadOnlyList<string>> parameterNames)
    {
        if (Handle.Kind is HandleKind.Move or HandleKind.Turn or HandleKind.Scale)
        {
            if (ShapePlacement.FirstRunStep(chain, Handle.Kind) is not { } step)
                return chain.Close >= 0 ? new HandleEdit(chain.Close + 1, chain.Close + 1, $".{Handle.Parameter}({SlangHandles.Text(Handle.Kind, value)})", null, value) : null;
            return step.Arguments is [{ Writable: true } argument] ? Write(argument, value) : null;
        }

        if (Handle.Step >= 0)
            return Handle.Step < chain.Steps.Count && Handle.Axis >= 0 && Handle.Axis < chain.Steps[Handle.Step].Arguments.Count
                && chain.Steps[Handle.Step].Arguments[Handle.Axis] is { Writable: true } own
                ? Write(own, value)
                : null;

        int index = SlangHandles.IndexOf(chain.Shape, Handle.Parameter, parameterNames);
        if (index >= 0 && index < chain.Arguments.Count)
            return chain.Arguments[index].Writable ? Write(chain.Arguments[index], value) : null;
        if (chain.Close >= 0 && index == chain.Arguments.Count)
            return new HandleEdit(chain.Close, chain.Close, (index > 0 ? ", " : "") + SlangHandles.Text(Handle.Kind, value), null, value);
        return null;
    }

    private HandleEdit? Write(ChainArgument argument, float[] value)
    {
        if (argument.Target is { } target)
        {
            if (target.Solve(value) is not { } solved)
                return null;
            return new HandleEdit(target.Start, target.End, SlangHandles.Text(Handle.Kind, solved), target.Uniform, solved);
        }

        return new HandleEdit(argument.Start, argument.End, SlangHandles.Text(Handle.Kind, value), argument.Uniform, value);
    }

    /// <summary>The value the handle is bound to now; the library's default for one not written (no move, no turn, scale 1, 0).</summary>
    private static float[] Current(ShapeChain chain, ChainHandle handle, Func<string, int, IReadOnlyList<string>> parameterNames)
    {
        if (handle.Kind is HandleKind.Move or HandleKind.Turn or HandleKind.Scale)
        {
            float[] none = handle.Kind switch { HandleKind.Move => [0, 0], HandleKind.Turn => [0], _ => [1] };
            return ShapePlacement.FirstRunStep(chain, handle.Kind) is { Arguments: [{ Value: { } value }] } ? value : none;
        }

        if (handle.Step >= 0)
            return handle.Step < chain.Steps.Count && handle.Axis >= 0 && handle.Axis < chain.Steps[handle.Step].Arguments.Count
                ? chain.Steps[handle.Step].Arguments[handle.Axis].Value ?? [0]
                : [0];

        int index = SlangHandles.IndexOf(chain.Shape, handle.Parameter, parameterNames);
        return index >= 0 && index < chain.Arguments.Count && chain.Arguments[index].Value is { } own ? own : [0, 0];
    }

    private static float Angle(Vector2 v) => MathF.Atan2(v.Y, v.X);
}
