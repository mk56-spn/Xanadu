using System.Collections.Generic;
using System.Globalization;

namespace Xanadu.Slang;

/// <summary>
/// One whole number of a shape a stepper changes: its name on the strip, the constructor's (<see cref="Step"/> -1) or
/// a step's parameter, what it is, the least it may be, and the argument it is written as.
/// </summary>
public sealed record ShapeCount(string Label, int Step, string Parameter, int Value, int Least, ChainArgument Argument)
{
    /// <summary>The edit that makes it one more (<paramref name="by"/> 1) or one less (-1), never below its least; null when it is there already.</summary>
    public HandleEdit? By(int by)
    {
        int value = Math.Max(Value + by, Least);
        return value == Value
            ? null
            : new HandleEdit(Argument.Start, Argument.End, value.ToString(CultureInfo.InvariantCulture), null, [value]);
    }
}

/// <summary>
/// A shape's counts, from the library's count tags: <c>/// @handle sides count 3</c> on <c>Polygon</c> (the last word
/// the least it may be, else 1), <c>count</c> on <c>repeated</c>. Only one written as a whole-number literal is one:
/// a count worked out or tuned is left to the code.
/// </summary>
public static class SlangShapeCounts
{
    public static List<ShapeCount> Of(ShapeChain chain, SlangHandleTags tags, Func<string, int, IReadOnlyList<string>> parameterNames)
    {
        List<ShapeCount> counts = [];
        foreach (HandleTag tag in tags.Of(chain.Shape))
        {
            int index = SlangHandles.IndexOf(chain.Shape, tag.Parameter, parameterNames);
            if (tag.Kind == HandleKind.Count && index >= 0 && index < chain.Arguments.Count)
                Add(counts, tag.Parameter.ToUpperInvariant(), -1, tag, chain.Arguments[index]);
        }

        for (int step = 0; step < chain.Steps.Count; step++)
        {
            ChainStep written = chain.Steps[step];
            foreach (HandleTag tag in tags.Of(written.Name))
            {
                if (tag.Kind == HandleKind.Count && SlangHandles.StepArgument(written, tag.Parameter, parameterNames, pair: false) is { } argument)
                    Add(counts, $"{written.Name} {tag.Parameter}".ToUpperInvariant(), step, tag, argument);
            }
        }

        return counts;
    }

    private static void Add(List<ShapeCount> counts, string label, int step, HandleTag tag, ChainArgument argument)
    {
        if (argument is not { Literal: true, Value: [var value] } || value != MathF.Round(value))
            return;
        int least = int.TryParse(tag.Label, NumberStyles.Integer, CultureInfo.InvariantCulture, out int given) ? given : 1;
        counts.Add(new ShapeCount(label, step, tag.Parameter, (int)value, least, argument));
    }
}
