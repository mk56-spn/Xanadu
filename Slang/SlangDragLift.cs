using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace Xanadu.Slang;

/// <summary>One number a drag can change, as a uniform: which chain (its place in <see cref="SlangShapeChains.Find"/>) and which of its parameters, placement steps or steps' own parameters it is (<see cref="ChainHandle.Key"/>), and its value in the text.</summary>
public sealed record LiftedValue(string Uniform, int Chain, string Parameter, float[] Value);

/// <summary>
/// The shader's text with every number a handle could drag read from a uniform instead, so one
/// compile serves a whole drag: only values change. Steps and arguments a drag would add
/// (<c>.moved(…)</c>, a box's radius) are there already, at their defaults, so the first pull
/// needs nothing new. The text is only ever compiled for the preview, never shown or saved.
/// </summary>
public sealed record SlangDragLift(string Text, IReadOnlyList<LiftedValue> Values)
{
    private const string Prefix = "xanaduDrag";

    public static SlangDragLift Of(string text, SlangHandleTags tags, Func<string, int, IReadOnlyList<string>> parameterNames, Func<string, float[]?> values)
    {
        var lifted = new List<LiftedValue>();
        var edits = new List<(int From, int To, string Text)>();
        var liftedSpans = new Dictionary<(int Start, int End), string>();
        List<ShapeChain> chains = SlangShapeChains.Find(text, tags, values);
        for (int index = 0; index < chains.Count; index++)
        {
            ShapeChain chain = chains[index];
            string Uniform(string parameter, float[] value)
            {
                string name = $"{Prefix}{lifted.Count}";
                lifted.Add(new LiftedValue(name, index, parameter, value));
                return name;
            }

            void LiftArgument(ChainArgument argument, string key)
            {
                if (argument is { Literal: true, Value: { } own })
                {
                    if (!liftedSpans.ContainsKey((argument.Start, argument.End)))
                    {
                        string name = Uniform(key, own);
                        liftedSpans[(argument.Start, argument.End)] = name;
                        edits.Add((argument.Start, argument.End, name));
                    }
                    else
                        lifted.Add(new LiftedValue(liftedSpans[(argument.Start, argument.End)], index, key, own));
                }
                else if (argument.Target is { Uniform: null } target)
                {
                    if (!liftedSpans.TryGetValue((target.Start, target.End), out string? name))
                    {
                        name = Uniform(key, target.Value);
                        liftedSpans[(target.Start, target.End)] = name;
                        edits.Add((target.Start, target.End, name));
                    }
                    else
                        lifted.Add(new LiftedValue(name, index, key, target.Value));
                }
            }

            foreach (HandleTag tag in tags.Of(chain.Shape))
            {
                if (tag.Kind is HandleKind.Move or HandleKind.Turn or HandleKind.Scale or HandleKind.Flag or HandleKind.Count)
                    continue;
                int at = SlangHandles.IndexOf(chain.Shape, tag.Parameter, parameterNames);
                if (at >= 0 && at < chain.Arguments.Count)
                    LiftArgument(chain.Arguments[at], tag.Parameter);
                else if (chain.Close >= 0 && at == chain.Arguments.Count && tag.Kind is HandleKind.Corner or HandleKind.Angle or HandleKind.Width)
                    edits.Add((chain.Close, chain.Close, (at > 0 ? ", " : "") + Uniform(tag.Parameter, [0])));
            }

            for (int step = 0; step < chain.Steps.Count; step++)
            {
                HashSet<int> seen = [];
                foreach (HandleTag tag in tags.Of(chain.Steps[step].Name))
                {
                    if (SlangStepHandles.Argument(chain.Steps[step], tag, parameterNames, seen) is { } argument)
                    {
                        seen.Add(argument.Start);
                        LiftArgument(argument, $"{step}.{tag.Parameter}");
                    }
                }
            }

            var added = new StringBuilder();
            foreach ((HandleKind kind, float[] none) in (ReadOnlySpan<(HandleKind, float[])>)[(HandleKind.Move, [0, 0]), (HandleKind.Turn, [0]), (HandleKind.Scale, [1])])
            {
                if (tags.MethodFor(kind) is not { } method)
                    continue;
                if (ShapePlacement.FirstRunStep(chain, kind) is not { } step)
                {
                    if (chain.Close >= 0)
                        added.Append($".{method}({Uniform(method, none)})");
                }
                else if (step.Arguments is [var argument])
                    LiftArgument(argument, method);
            }

            if (added.Length > 0)
                edits.Add((chain.Close + 1, chain.Close + 1, added.ToString()));
        }

        var result = new StringBuilder(text);
        foreach ((int from, int to, string with) in edits.OrderByDescending(edit => edit.From))
            result.Remove(from, to - from).Insert(from, with);
        HashSet<string> declared = [];
        foreach (LiftedValue value in lifted)
        {
            if (!declared.Add(value.Uniform))
                continue;
            string type = value.Value.Length switch { 2 => "float2", 4 => "float4", _ => "float" };
            result.Append($"\nuniform {type} {value.Uniform};");
        }
        return new SlangDragLift(result.ToString(), lifted);
    }
}
