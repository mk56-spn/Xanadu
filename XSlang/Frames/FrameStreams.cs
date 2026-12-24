namespace XSlang.Frames;

/// <summary>
/// One stream per event per frame (§5.5): in a flattened row, every call that sends an event runs before the first call
/// that reads it. A built-in stream (<c>Spawned</c>, <c>Added&lt;T&gt;</c>, …) counts every call whose commands can raise
/// it as a sender. A call sends what its system's body and the helpers it calls send.
/// </summary>
internal sealed class FrameStreams(FrameProgram program)
{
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
            (int At, FlatCall Call, string Raised) late = sent.LastOrDefault(s => s.At > readAt && s.Raised == stream);
            if (late.Call is null || !told.Add(stream))
                continue;
            program.Problem(reader.System.Module, reader.Line,
                $"{Shown(stream)}: {reader.Path} reads it before {late.Call.Path} sends it; every sender runs before the first reader (§5.5)");
        }
    }

    /// <summary>A step reads only what is sent before it (§7.1): in its own round, or by a <c>Start</c>. What <c>Frame</c> sends comes after every step of its frame.</summary>
    public void CheckSteps()
    {
        if (program.StepRow is not { } steps || program.FrameRow is not { } frame)
            return;
        HashSet<string> eachClock = [.. program.Modules.SelectMany(m => m.File.Items.OfType<EventItem>()
            .Where(e => e.AttributeList.Any(a => a.Name == "EachClock")).Select(e => $"{m.Name}.{e.Name}"))];
        Dictionary<string, FlatCall> readers = [];
        foreach (FlatCall call in steps.Calls)
            foreach (string read in Reads(call.System))
                readers.TryAdd(read, call);
        // A delayed event waits by the clock it was sent by, so the frame's delivery isn't the steps' (FrameDelayed).
        foreach (FlatCall call in frame.Calls.Where(c => !c.Path.StartsWith(FrameDelayed.ListPrefix, StringComparison.Ordinal)))
            foreach (string raised in Sends(call.System).Where(s => !eachClock.Contains(s)))
                if (readers.Remove(raised, out FlatCall? reader))
                    program.Problem(reader.System.Module, reader.Line,
                        $"{Shown(raised)}: {reader.Path} reads it in a step, and {call.Path} sends it in the frame, after every step: send it in a step too (§7.1)");
    }

    private static string Shown(string stream) => stream.Contains('.') && !stream.Contains('<') ? stream[(stream.IndexOf('.') + 1)..] : stream;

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
        foreach (FrameFunction code in FrameHelpers.Of(program, function).Prepend(function))
            foreach (FrameCommand command in code.Commands)
                sends.UnionWith(FrameCommands.Raises(program, code, command, Key));
        _sends[function] = sends;
        return sends;
    }
}
