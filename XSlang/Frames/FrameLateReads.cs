namespace XSlang.Frames;

/// <summary>
/// Late-read warnings (Docs/xslang/frame-lists.md §1.2): in <c>Frame</c>, a call reading a singleton field or component
/// that only a later call writes this frame sees last frame's value. <c>[LastFrame]</c> on the reading system says that is meant.
/// </summary>
internal sealed class FrameLateReads(FrameProgram program)
{
    private readonly record struct Datum(string Key, string Label);

    private readonly Dictionary<FrameFunction, (List<Datum> Reads, List<Datum> Writes)> _effects = [];

    public void Check(FlatRow row)
    {
        List<(int At, FlatCall Call, List<Datum> Reads)> reads = [];
        List<(int At, FlatCall Call, List<Datum> Writes)> writes = [];
        int at = 0;
        foreach (FlatStep step in row.Steps)
        {
            at++;
            if (step is not FlatCall call)
                continue;
            (List<Datum> r, List<Datum> w) = Effects(call.System);
            if (r.Count > 0)
                reads.Add((at, call, r));
            if (w.Count > 0)
                writes.Add((at, call, w));
        }

        HashSet<(string System, string Key)> told = [];
        foreach ((int readAt, FlatCall reader, List<Datum> readList) in reads)
        {
            if (reader.System.Setting("LastFrame") is not null)
                continue;
            foreach (Datum datum in readList)
            {
                bool writtenByOrBefore = writes.Any(w => w.At <= readAt && w.Writes.Any(wd => Conflicts(datum.Key, wd.Key)));
                if (writtenByOrBefore)
                    continue;
                (int At, FlatCall Call, List<Datum> Writes) later = writes.FirstOrDefault(w => w.At > readAt && w.Writes.Any(wd => Conflicts(datum.Key, wd.Key)));
                if (later.Call is null || !told.Add((reader.Path, datum.Key)))
                    continue;
                program.Warn(reader.System.Module, reader.Line,
                    $"{datum.Label}: {reader.Path} reads it before {later.Call.Path} writes it, so it sees last frame's value; add [LastFrame] on {reader.System.Name} if that is meant");
            }
        }
    }

    private (List<Datum> Reads, List<Datum> Writes) Effects(FrameFunction system)
    {
        if (_effects.TryGetValue(system, out var known))
            return known;
        List<Datum> reads = [], writes = [];
        HashSet<string> seenReads = [], seenWrites = [];
        foreach (FrameFunction code in FrameHelpers.Of(program, system).Prepend(system))
        {
            foreach ((FrameType type, string? key, bool write, string written) in SingletonWrites.Accesses(program, code))
            {
                string full = key is null ? $"{type.Module}.{type.Name}" : $"{type.Module}.{type.Name}.{key}";
                Datum datum = new(full, written);
                if (write)
                {
                    if (seenWrites.Add(full))
                        writes.Add(datum);
                }
                else if (seenReads.Add(full))
                    reads.Add(datum);
            }
        }
        if (system.Shape is { } shape)
        {
            foreach (ParamUse param in shape.Params)
            {
                if (param.Type is not { Kind: TypeKind.Component } type)
                    continue;
                string key = $"comp:{type.Module}.{type.Name}";
                Datum datum = new(key, type.Name);
                if (param.Role == ParamRole.Write && seenWrites.Add(key))
                    writes.Add(datum);
                else if (param.Role == ParamRole.Read && seenReads.Add(key))
                    reads.Add(datum);
            }
        }
        return _effects[system] = (reads, writes);
    }

    private static bool Conflicts(string a, string b) =>
        a == b || a.StartsWith(b + ".", StringComparison.Ordinal) || b.StartsWith(a + ".", StringComparison.Ordinal);
}
