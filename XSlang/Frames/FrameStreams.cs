namespace XSlang.Frames;

/// <summary>
/// One stream per event per frame (§5.5): in a flattened row, every call that sends an event runs before the first call
/// that reads it. A built-in stream (<c>Spawned</c>, <c>Added&lt;T&gt;</c>, …) counts every call whose commands can raise
/// it as a sender. A call sends what its system's body and the helpers it calls send.
/// </summary>
internal sealed class FrameStreams(FrameProgram program)
{
    /// <summary>Matches every built-in stream: a command whose verb the model doesn't know yet (§5.5, settled at step 4).</summary>
    private const string AnyBuiltIn = "*";

    private readonly Dictionary<FrameFunction, HashSet<string>> _sends = [];

    public void Check(FlatRow row)
    {
        Dictionary<string, (int At, FlatCall Call)> firstReader = [];
        List<(int At, FlatCall Call, string Raised)> sent = [];
        int at = 0;
        foreach (FlatStep step in row.Steps)
        {
            at++;
            if (step is not FlatCall call)
                continue;
            foreach (string read in Reads(call.System))
                firstReader.TryAdd(read, (at, call));
            foreach (string raised in Sends(call.System))
                sent.Add((at, call, raised));
        }

        HashSet<string> told = [];
        foreach ((string stream, (int readAt, FlatCall reader)) in firstReader)
        {
            (int At, FlatCall Call, string Raised) late = sent.LastOrDefault(s => s.At > readAt && Matches(s.Raised, stream));
            if (late.Call is null || !told.Add(stream))
                continue;
            program.Problem(reader.System.Module, reader.Line,
                $"{Shown(stream)}: {reader.Path} reads it before {late.Call.Path} sends it; every sender runs before the first reader (§5.5)");
        }
    }

    private static string Shown(string stream) => stream.Contains('.') && !stream.Contains('<') ? stream[(stream.IndexOf('.') + 1)..] : stream;

    private static bool Matches(string raised, string stream)
    {
        if (raised == stream)
            return true;
        bool builtIn = FrameTypes.BuiltIn(stream) == TypeKind.Stream;
        if (raised == AnyBuiltIn)
            return builtIn;
        // Added<*> raises every Added<T>.
        return raised.EndsWith("<*>") && stream.StartsWith(raised[..^2], StringComparison.Ordinal);
    }

    /// <summary>The streams a system reads: its event parameter, or its entities' event arrays.</summary>
    private static IEnumerable<string> Reads(FrameFunction system) =>
        system.Shape?.Params.Where(p => p.Role is ParamRole.Event or ParamRole.Events && p.Type is not null).Select(p => Key(p.Type!)) ?? [];

    private static string Key(FrameType type) => type.Kind == TypeKind.Stream ? type.Name.Replace(" ", "") : $"{type.Module}.{type.Name}";

    /// <summary>What a function's body, and the helpers it calls, send or raise.</summary>
    private HashSet<string> Sends(FrameFunction function)
    {
        if (_sends.TryGetValue(function, out HashSet<string>? known))
            return known;
        HashSet<string> sends = [];
        _sends[function] = sends;
        foreach (FrameCommand command in function.Commands)
            Raises(function, command, sends);
        foreach (FoundCall call in function.Item.Calls)
            if (program.Resolve(function.Module, call.Alias, call.Name) is { Role: FunctionRole.Helper } helper && helper != function)
                sends.UnionWith(Sends(helper));
        return sends;
    }

    private void Raises(FrameFunction function, FrameCommand command, HashSet<string> sends)
    {
        string subject = command.Subject ?? "*";
        switch (command.Verb)
        {
            case "Send":
                if (command.Subject is not null && program.Type(function.Module, command.Subject) is { Kind: TypeKind.Event } e)
                    sends.Add(Key(e));
                else
                    program.Problem(function.Module, command.Line, $"{function.Name}: cmd.Send takes an event, as 'cmd.Send(Hit(…))'{(command.Subject is null ? "" : $": {command.Subject} is not one")}");
                break;
            case "Spawn":
                sends.UnionWith(["Spawned", "Added<*>", "TagAdded<*>"]);
                break;
            case "Despawn":
                sends.Add("Despawned");
                break;
            case "Add":
                sends.UnionWith([$"Added<{subject}>", $"TagAdded<{subject}>", $"RelationAdded<{subject}>"]);
                break;
            case "Remove":
                sends.UnionWith([$"Removed<{subject}>", $"TagRemoved<{subject}>", $"RelationRemoved<{subject}>"]);
                break;
            default:
                sends.Add(AnyBuiltIn);
                break;
        }
    }
}
