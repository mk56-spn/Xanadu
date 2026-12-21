namespace XSlang.Frames;

/// <summary>What a system's helpers do is the system's own (§5.4–§5.5): their commands and their writes to singletons, however deep.</summary>
internal static class FrameHelpers
{
    /// <summary>The helpers a function's code calls, and those they call.</summary>
    public static IReadOnlyCollection<FrameFunction> Of(FrameProgram program, FrameFunction function)
    {
        HashSet<FrameFunction> reached = [];
        void Reach(FrameFunction from)
        {
            foreach (FoundCall call in from.Item.Calls)
                if ((call.Alias is null || from.Module.IsAliasAt(call.Token - 2)) && program.Resolve(from.Module, call.Alias, call.Name) is { Role: FunctionRole.Helper } named)
                    foreach (FrameFunction helper in named.Overloads.Where(h => h != function && reached.Add(h)))
                        Reach(helper);
        }

        Reach(function);
        return reached;
    }

    /// <summary>The first of a function and its helpers that does more than read, and what it does; null when all only read.</summary>
    public static (FrameFunction Code, string What)? Acting(FrameProgram program, FrameFunction function)
    {
        foreach (FrameFunction code in Of(program, function).Prepend(function))
            if (code.Commands.Count > 0)
                return (code, $"gives cmd.{code.Commands[0].Verb}");
            else if (SingletonWrites.Written(program, code) is { } written)
                return (code, $"writes {written}");
        return null;
    }

    /// <summary>The events a system's helpers send.</summary>
    public static IReadOnlyList<string> Sends(FrameProgram program, FrameFunction system) =>
    [
        .. Of(program, system).SelectMany(h => h.Commands.Where(c => c.Verb == "Emit").Select(c => FrameCommands.TypeOf(program, h, c.Arguments[0])!.Name)).Distinct(),
    ];

    private static bool Counts(FrameFunction helper) => Enumerable.Range(helper.Item.BodyTokens.Start.Value, helper.Item.BodyTokens.End.Value - helper.Item.BodyTokens.Start.Value)
        .Any(k => FrameConditionText.IsCount(helper.Module.File.Tokens, k));

    /// <summary>A helper with its body as generated code (<see cref="CallBodyRewrite"/>); null when that is as written. Every line stays where it was.</summary>
    public static string? Text(FrameProgram program, FrameFunction helper, Action<FrameType, FrameType?, SingletonField, string> atomic)
    {
        if (helper.Commands.Count + helper.Singletons.Count == 0 && !Counts(helper))
            return null;
        (string text, FunctionItem item) = (helper.Module.File.Text, helper.Item);
        var body = new CallBodyRewrite(program, helper, null, atomic);
        return text[item.At.Start..item.Body.Start]
            + body.Text(item.BodyTokens.Start.Value, item.BodyTokens.End.Value, item.Body.Start, item.Body.End) + text[item.Body.End..item.At.End];
    }
}
