namespace XSlang.Frames;

/// <summary>Helpers that give commands (§5.5): a helper's commands are those of every system that calls it, however deep.</summary>
internal static class FrameHelpers
{
    /// <summary>The helpers a function's code calls, and those they call.</summary>
    public static IReadOnlyCollection<FrameFunction> Of(FrameProgram program, FrameFunction function)
    {
        HashSet<FrameFunction> reached = [];
        void Reach(FrameFunction from)
        {
            foreach (FoundCall call in from.Item.Calls)
                if (program.Resolve(from.Module, call.Alias, call.Name) is { Role: FunctionRole.Helper } named)
                    foreach (FrameFunction helper in named.Overloads.Where(h => h != function && reached.Add(h)))
                        Reach(helper);
        }

        Reach(function);
        return reached;
    }

    /// <summary>The events a system's helpers send.</summary>
    public static IReadOnlyList<string> Sends(FrameProgram program, FrameFunction system) =>
    [
        .. Of(program, system).SelectMany(h => h.Commands.Where(c => c.Verb == "Emit").Select(c => FrameCommands.TypeOf(program, h, c.Arguments[0])!.Name)).Distinct(),
    ];

    /// <summary>A helper as written, each command its recording statements; every line stays where it was.</summary>
    public static string Text(FrameProgram program, FrameFunction helper)
    {
        (string text, IReadOnlyList<Token> tokens) = (helper.Module.File.Text, helper.Module.File.Tokens);
        var sb = new System.Text.StringBuilder();
        int at = helper.Item.At.Start;
        foreach (FrameCommand command in helper.Commands)
        {
            (int start, int end) = (tokens[command.At].Start, tokens[command.Close + 1].End);
            sb.Append(text, at, start - at)
                .Append(FrameCommands.Lower(program, helper, command, (f, t) => text[tokens[f].Start..tokens[t - 1].End]))
                .Append('\n', text.AsSpan(start, end - start).Count('\n'));
            at = end;
        }

        return sb.Append(text, at, helper.Item.At.End - at).ToString();
    }
}
