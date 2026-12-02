using System.Collections.Generic;
using System.Linq;
using System.Globalization;

namespace Xanadu.Slang;

/// <summary>
/// One handle on the preview: what it changes (<see cref="Kind"/>, the constructor parameter or
/// placement method <see cref="Parameter"/>, the <see cref="Axis"/> of a size or corner: 0 x, 1 y, 2 both, or 0..3 per corner),
/// where it is (<see cref="At"/>, from the preview's centre) and where that is in the shape's own space. A step's own
/// parameter (stroked's width) names the <see cref="Step"/> it is in; the constructor's and the placement's have -1.
/// An angle, ratio, offset, span or line width keeps its direction (<see cref="Toward"/>); a relative radius, line width
/// or elongated step keeps its <see cref="Anchor"/>; a ratio its <see cref="Range"/>.
/// </summary>
public readonly record struct ChainHandle(HandleKind Kind, string Parameter, int Axis, Vector2 At, Vector2 Local, int Step = -1,
    Vector2 Toward = default, Vector2 Anchor = default, Vector2 Range = default, string? Hint = null)
{
    /// <summary>The value it drags among its chain's: the parameter, with its step's place in front for a step's own.</summary>
    public string Key => Step < 0 ? Parameter : $"{Step}.{Parameter}";
}

/// <summary>A chain's shape as the handles see it: its placement, half its size in its own space, and its handles.</summary>
public sealed record ChainHandles(ShapeChain Chain, Similarity Placement, Vector2 Extent, bool HasExtent, List<ChainHandle> Handles)
{
    public Vector2 Origin => Placement.Offset;
}

/// <summary>
/// The handles a chain gets, from the library's tags (<see cref="SlangHandleTags"/>): the
/// constructor's tagged parameters, and on every shape a move square at its centre, a turn dot at
/// the end of an arm over it and a scale square out on its diagonal. A handle bound to a value
/// that is worked out (not a literal or a tuned value) shows nothing, as nothing could be written;
/// one bound to a parameter or a placement step that isn't written yet is, and dragging it writes it.
/// </summary>
public static class SlangHandles
{
    /// <summary>How far past the shape's top the turn dot sits, and past its corner the scale square, in pixels.</summary>
    private const float ArmReach = 28, ScaleReach = 20;

    /// <summary>
    /// The handles of a chain, placed as <paramref name="drawn"/> when the GPU reported it (<see cref="ShapeSites"/>; what
    /// comes after its first run worked out by the CPU), else by the CPU alone; null when it can't be placed.
    /// </summary>
    public static ChainHandles? Of(ShapeChain chain, SlangHandleTags tags, Func<string, int, IReadOnlyList<string>> parameterNames, Vector2 canvas,
        SitedShape? drawn = null)
    {
        Similarity? placed = drawn is { } shape
            ? ShapePlacement.AfterInlineFirstRun(chain, canvas) is { } after ? shape.On(after) : null
            : ShapePlacement.Of(chain, canvas);
        if (placed is not { } placement)
            return null;
        IReadOnlyList<HandleTag> own = tags.Of(chain.Shape);
        (Vector2 extent, bool hasExtent) = Extent(chain, own, tags, parameterNames);
        var handles = new List<ChainHandle>();

        foreach (HandleTag tag in own)
        {
            int index = IndexOf(chain.Shape, tag.Parameter, parameterNames);
            ChainArgument? argument = index >= 0 && index < chain.Arguments.Count ? chain.Arguments[index] : null;
            // Not written yet: only the next one, which an edit can add at the end (not on bare declarations with no `()`).
            bool missing = argument is null && chain.Close >= 0 && index == chain.Arguments.Count && tag.Kind != HandleKind.Ratio;
            if (argument is null && !missing)
                continue;
            if (!missing && !argument!.Writable)
                continue;
            float[] value = argument?.Value ?? [0f, 0f];
            string? hint = argument?.Target?.Label;
            void Add(int axis, Vector2 local, Vector2 toward = default, Vector2 anchor = default, Vector2 range = default) =>
                handles.Add(new ChainHandle(tag.Kind, tag.Parameter, axis, placement.Apply(local), local, Toward: toward, Anchor: anchor, Range: range, Hint: hint));
            switch (tag.Kind)
            {
                case HandleKind.Radius when tag.Reference is { } reference:
                    if (ReferenceAnchor(chain, own, reference, parameterNames) is { } center)
                        Add(0, center + new Vector2(0, -value[0]), anchor: center);
                    break;
                case HandleKind.Radius:
                    Add(0, new Vector2(value[0], 0));
                    break;
                case HandleKind.Size or HandleKind.Half when value.Length == 2:
                    var half = new Vector2(value[0], value[1]) * (tag.Kind == HandleKind.Size ? 0.5f : 1f);
                    Add(0, new Vector2(half.X, 0));
                    Add(1, new Vector2(0, half.Y));
                    Add(2, half);
                    break;
                case HandleKind.Corner when hasExtent && value.Length == 4:
                    Add(0, new Vector2(extent.X - value[0], extent.Y));
                    Add(1, new Vector2(extent.X - value[1], -extent.Y));
                    Add(2, new Vector2(-extent.X + value[2], extent.Y));
                    Add(3, new Vector2(-extent.X + value[3], -extent.Y));
                    break;
                case HandleKind.Corner when hasExtent:
                    Add(0, new Vector2(extent.X - value[0], -extent.Y));
                    break;
                case HandleKind.Point when value.Length == 2:
                    Add(0, new Vector2(value[0], value[1]));
                    break;
                case HandleKind.Angle when hasExtent:
                    Add(0, Similarity.Turn(tag.Toward, Side(tag.Toward) * value[0]) * extent.X, toward: tag.Toward);
                    break;
                case HandleKind.Width when tag.Points.Length > 0:
                    if (LineAnchor(chain, own, tag.Points, parameterNames) is var (anchor, perp))
                        Add(0, anchor + perp * (value[0] * 0.5f), toward: perp, anchor: anchor);
                    break;
                case HandleKind.Width or HandleKind.Reach when hasExtent:
                    Add(0, new Vector2(extent.X + value[0] * Out(tag.Kind), 0));
                    break;
                case HandleKind.Ratio when hasExtent:
                    Vector2 range = tag.Range;
                    float arm = tag.Toward.Y != 0 ? extent.Y : extent.X;
                    float t = Math.Clamp((value[0] - range.X) / (range.Y - range.X), 0, 1);
                    Add(0, tag.Toward * arm * t, toward: tag.Toward, range: range);
                    break;
                case HandleKind.Offset:
                    Add(0, tag.Toward * value[0] + EdgeOffset(tag.Edge, extent, hasExtent), toward: tag.Toward);
                    break;
                case HandleKind.Span:
                    Add(0, tag.Toward * value[0] * 0.5f + EdgeOffset(tag.Edge, extent, hasExtent), toward: tag.Toward);
                    break;
            }
        }

        SlangStepHandles.Add(chain, tags, parameterNames, placement, extent, hasExtent, canvas, handles);

        Placed(chain, tags, HandleKind.Move, placement.Offset, Vector2.Zero, handles);
        Vector2 up = Similarity.Turn(new Vector2(0, -1), placement.Angle);
        Placed(chain, tags, HandleKind.Turn, placement.Apply(new Vector2(0, -extent.Y)) + up * ArmReach, Vector2.Zero, handles);
        Vector2 corner = placement.Apply(extent);
        Vector2 diagonal = Vector2.Normalize(placement.Linear(extent) is { } d && d.LengthSquared() > 1e-6f ? d : Vector2.One);
        Placed(chain, tags, HandleKind.Scale, corner + diagonal * ScaleReach, Vector2.Zero, handles);
        return new ChainHandles(chain, placement, extent, hasExtent, handles);
    }

    /// <summary>
    /// The argument a step's <paramref name="parameter"/> is written as: the first unclaimed place the library's overloads
    /// have it at that holds one number, or two with <paramref name="pair"/> (stroked(3) and stroked(p, 3) both find the 3);
    /// null when none does.
    /// </summary>
    public static ChainArgument? StepArgument(ChainStep step, string parameter, Func<string, int, IReadOnlyList<string>> parameterNames,
        bool pair, HashSet<int>? taken = null)
    {
        for (int index = 0; index < step.Arguments.Count; index++)
        {
            ChainArgument arg = step.Arguments[index];
            if (taken is not null && taken.Contains(arg.Start))
                continue;
            if (parameterNames(step.Name, index).Contains(parameter) && arg.Value is { Length: var length } && (length == 1 || (pair && length == 2)))
                return arg;
        }

        return null;
    }

    /// <summary>How far out from the edge a width, soft, reach or blend dot sits for each unit of it: half a band centred on the edge.</summary>
    public static float Out(HandleKind kind) => kind is HandleKind.Width or HandleKind.Soft ? 0.5f : 1f;

    /// <summary>Which way an angle from <paramref name="toward"/> turns: clockwise from up or left, the other way from down or right, so the dot sits on the right.</summary>
    public static float Side(Vector2 toward) => toward.Y > 0 || toward.X > 0 ? -1 : 1;

    private static Vector2 EdgeOffset(Vector2 edge, Vector2 extent, bool hasExtent) =>
        hasExtent ? new Vector2(edge.X * extent.X, edge.Y * extent.Y) : Vector2.Zero;

    /// <summary>Where a relative radius (<c>@handle bite radius offset</c>) is centred: its reference offset's position in local space.</summary>
    private static Vector2? ReferenceAnchor(ShapeChain chain, IReadOnlyList<HandleTag> own, string reference,
        Func<string, int, IReadOnlyList<string>> parameterNames)
    {
        HandleTag? target = own.FirstOrDefault(tag => tag.Parameter == reference);
        int index = IndexOf(chain.Shape, reference, parameterNames);
        if (index < 0 || index >= chain.Arguments.Count || chain.Arguments[index].Value is not { } value)
            return null;
        return value.Length == 2 ? new Vector2(value[0], value[1]) : (target?.Toward ?? Vector2.UnitX) * value[0];
    }

    /// <summary>The anchor and perpendicular unit direction for a line-relative width (<c>@handle width width a b</c>).</summary>
    private static (Vector2 Anchor, Vector2 Perp)? LineAnchor(ShapeChain chain, IReadOnlyList<HandleTag> own, string[] names,
        Func<string, int, IReadOnlyList<string>> parameterNames)
    {
        Vector2? PointOf(string name)
        {
            int index = IndexOf(chain.Shape, name, parameterNames);
            return index >= 0 && index < chain.Arguments.Count && chain.Arguments[index].Value is [float x, float y] ? new Vector2(x, y) : null;
        }

        Vector2[] pts = new Vector2[names.Length];
        for (int i = 0; i < names.Length; i++)
        {
            if (PointOf(names[i]) is not { } p)
                return null;
            pts[i] = p;
        }

        Vector2 anchor = pts.Length switch
        {
            1 => pts[0],
            2 => (pts[0] + pts[1]) * 0.5f,
            _ => 0.25f * pts[0] + 0.5f * pts[1] + 0.25f * pts[2],
        };
        Vector2 tangent;
        if (pts.Length >= 2)
            tangent = pts[^1] - pts[0];
        else
        {
            Vector2[] shapePts = [.. own.Where(tag => tag.Kind == HandleKind.Point).Select(tag => PointOf(tag.Parameter)).Where(p => p is not null).Select(p => p!.Value)];
            tangent = shapePts.Length >= 2 ? shapePts[^1] - shapePts[0] : Vector2.UnitX;
        }

        Vector2 dir = tangent.LengthSquared() > 1e-6f ? Vector2.Normalize(tangent) : Vector2.UnitX;
        return (anchor, new Vector2(-dir.Y, dir.X));
    }

    /// <summary>A placement handle, writable when its first-run step is writable, or isn't written yet (on a constructor call).</summary>
    private static void Placed(ShapeChain chain, SlangHandleTags tags, HandleKind kind, Vector2 at, Vector2 local, List<ChainHandle> handles)
    {
        if (tags.MethodFor(kind) is not { } method)
            return;
        ChainStep? step = ShapePlacement.FirstRunStep(chain, kind);
        bool writable = step is null ? chain.Close >= 0 : step.Arguments is [{ Writable: true }];
        if (writable)
            handles.Add(new ChainHandle(kind, method, 0, at, local, Hint: step?.Arguments is [{ Target: { } t }] ? t.Label : null));
    }

    /// <summary>Half the shape's size in its own space, from its radius, size, spans or points; a small default when it has none.</summary>
    private static (Vector2, bool) Extent(ShapeChain chain, IReadOnlyList<HandleTag> own, SlangHandleTags tags,
        Func<string, int, IReadOnlyList<string>> parameterNames)
    {
        Vector2 points = Vector2.Zero, spans = Vector2.Zero;
        float referencedRadius = 0;
        foreach (HandleTag tag in own)
        {
            int index = IndexOf(chain.Shape, tag.Parameter, parameterNames);
            if (index < 0 || index >= chain.Arguments.Count || chain.Arguments[index].Value is not { } value)
                continue;
            switch (tag.Kind)
            {
                case HandleKind.Radius when tag.Reference is null:
                    return (new Vector2(MathF.Abs(value[0])), true);
                case HandleKind.Radius:
                    referencedRadius = MathF.Max(referencedRadius, MathF.Abs(value[0]));
                    break;
                case HandleKind.Size when value.Length == 2:
                    return (Vector2.Abs(new Vector2(value[0], value[1])) * 0.5f, true);
                case HandleKind.Half when value.Length == 2:
                    return (Vector2.Abs(new Vector2(value[0], value[1])), true);
                case HandleKind.Point when value.Length == 2:
                    points = Vector2.Max(points, Vector2.Abs(new Vector2(value[0], value[1])));
                    break;
                case HandleKind.Span:
                    spans = Vector2.Max(spans, Vector2.Abs(tag.Toward * value[0] * 0.5f));
                    break;
            }
        }

        foreach (ChainStep step in chain.Steps)
        {
            foreach (HandleTag tag in tags.Of(step.Name))
            {
                if (tag.Kind == HandleKind.Point && SlangStepHandles.Argument(step, tag, parameterNames) is { Value: [float x, float y] })
                    points = Vector2.Max(points, Vector2.Abs(new Vector2(x, y)));
            }
        }

        if (spans != Vector2.Zero)
            return (new Vector2(spans.X > 0 ? spans.X : spans.Y, spans.Y > 0 ? spans.Y : spans.X), true);
        if (referencedRadius > 0)
            return (new Vector2(referencedRadius), true);
        return points != Vector2.Zero ? (points, false) : (new Vector2(24), false);
    }

    /// <summary>Which argument of <paramref name="shape"/>'s constructor <paramref name="parameter"/> is; -1 when none is.</summary>
    public static int IndexOf(string shape, string parameter, Func<string, int, IReadOnlyList<string>> parameterNames)
    {
        for (int index = 0; index < 12; index++)
        {
            IReadOnlyList<string> names = parameterNames(shape, index);
            if (names.Count == 0)
                return -1;
            if (names.Contains(parameter))
                return index;
        }

        return -1;
    }

    /// <summary>
    /// A value as precise as the code writes it: whole pixels for places and sizes, half pixels for widths and reaches
    /// (a 1.5 stroke), two decimals for angles, turns and scales.
    /// </summary>
    public static float[] Rounded(HandleKind kind, float[] value) => [.. value.Select(v => kind switch
    {
        HandleKind.Turn or HandleKind.Scale or HandleKind.Angle or HandleKind.Ratio => MathF.Round(v, 2),
        HandleKind.Width or HandleKind.Reach or HandleKind.Soft => MathF.Round(v * 2) / 2,
        _ => MathF.Round(v),
    })];

    /// <summary>A value as the code writes it (<see cref="Rounded"/>).</summary>
    public static string Text(HandleKind kind, float[] value)
    {
        value = Rounded(kind, value);
        string One(float v) => kind switch
        {
            HandleKind.Turn or HandleKind.Scale or HandleKind.Angle or HandleKind.Ratio => v.ToString("0.0#", CultureInfo.InvariantCulture),
            HandleKind.Width or HandleKind.Reach or HandleKind.Soft => v.ToString("0.#", CultureInfo.InvariantCulture),
            _ => ((int)v).ToString(CultureInfo.InvariantCulture),
        };
        return value.Length switch
        {
            2 => $"float2({One(value[0])}, {One(value[1])})",
            4 => $"float4({One(value[0])}, {One(value[1])}, {One(value[2])}, {One(value[3])})",
            _ => One(value[0]),
        };
    }
}
