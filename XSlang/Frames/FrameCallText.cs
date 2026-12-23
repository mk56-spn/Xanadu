namespace XSlang.Frames;

/// <summary>
/// One call of a system as the old IR's system takes it (Docs/xslang/frame-lists.md §8): what it runs over, and its body
/// with the numbers its list passes as constants, the singletons it names as their buffer's row and its <c>return</c> written into
/// the call's result word. The text keeps the body's lines, so errors point at what was written.
/// </summary>
internal static class FrameCallText
{
    /// <summary>The domain a system's shape runs over.</summary>
    public static Domain Domain(FrameProgram program, FrameFunction system)
    {
        SystemShape shape = system.Shape!;
        IEnumerable<ParamUse> Of(ParamRole role) => shape.Params.Where(p => p.Role == role);
        string NameOf(ParamRole role) => Of(role).Single().Param.Name!;
        switch (shape.Runs)
        {
            case Runs.Once:
                return new OnceDomain();
            case Runs.Threads:
                return new IndexDomain(NameOf(ParamRole.Thread), FrameConditionText.Count(program, system, shape.Count!), null);
            case Runs.Groups:
                return new GroupsDomain(FrameConditionText.Count(program, system, shape.Count!), shape.GroupSize!);
            case Runs.Entities:
                List<Column> columns = [.. shape.Params.Where(p => p.Role is ParamRole.Read or ParamRole.Write)
                    .Select(p => new Column(p.Param.Mode switch { ParamMode.Ref => Access.InOut, ParamMode.Out => Access.Out, _ => Access.In }, p.Type!.Name, p.Param.Name!)),
                    .. FramePrefabs.Reads(program, system).Select(r => new Column(Access.In, r.Component.Name, r.Column))];
                return new EntityDomain(EntityName(system), columns,
                    [.. Of(ParamRole.With).Concat(Of(ParamRole.MadeFrom)).Select(p => p.Type!.Name)], [.. Of(ParamRole.Without).Select(p => p.Type!.Name)], null, Where(system, shape.Where));
            case Runs.Events:
                ParamUse e = Of(ParamRole.Event).Single();
                if (FrameTypes.Subject(e.Param.Type) is { } subject)
                    return new ChangeEventDomain(e.Param.Name!, ChangeEvents.KindOf(subject.Stream)!.Value, Plain(subject.Subject));
                // The back end's name for what cmd.Delete raises is the old syntax's.
                if (ChangeEvents.KindOf(e.Param.Type == "Deleted" ? "Despawned" : e.Param.Type) is { } plain)
                    return new ChangeEventDomain(e.Param.Name!, plain);
                return new EventDomain(e.Param.Name!, e.Type!.Name);
            case Runs.Relations:
                ParamUse r = Of(ParamRole.Relation).Single();
                return new RelationDomain(r.Param.Name!, r.Type!.Name, Of(ParamRole.Owner).FirstOrDefault()?.Param.Name);
            default:
                throw new InvalidOperationException($"{system.Path} is a look, which no list calls");
        }
    }

    /// <summary>A type's own name, without the alias it was reached through.</summary>
    private static string Plain(string written) => written[(written.LastIndexOf('.') + 1)..];

    /// <summary>The entity a system over entities runs on, as its body names it.</summary>
    public static string EntityName(FrameFunction system) => system.Shape!.Params.FirstOrDefault(p => p.Role == ParamRole.Entity)?.Param.Name ?? "_e";

    /// <summary><c>[Where(Layer == 3)]</c> as the old filter.</summary>
    private static ValueFilter? Where(FrameFunction system, string? where)
    {
        if (where is null)
            return null;
        int equals = where.IndexOf("==", StringComparison.Ordinal);
        if (equals < 0)
            throw new XsError(system.Module.File.Label, system.Item.Line, $"{system.Name}: [Where] takes 'Component == value'");
        return new ValueFilter(Plain(where[..equals].Trim()), where[(equals + 2)..].Trim());
    }

    /// <summary>
    /// The body of one call: the passed numbers (and a groups system's group and thread) declared on its first line, then its
    /// code (<see cref="CallBodyRewrite"/>), each helper for an atomic made by <paramref name="atomic"/>. With
    /// <paramref name="firstFromStep"/> the first passed number is read from the step instead, so that every call has the
    /// same code (<see cref="SpineDoll1System.FirstRound"/>).
    /// </summary>
    public static string Body(FrameProgram program, FlatCall call, string? resultWord, Action<FrameType, FrameType?, SingletonField, string> atomic,
        bool firstFromStep = false)
    {
        FrameFunction system = call.System;
        FunctionItem item = system.Item;
        SystemShape shape = system.Shape!;
        XsFile file = system.Module.File;

        var prefix = new System.Text.StringBuilder();
        ParamUse[] passed = [.. shape.Passed];
        for (int k = 0; k < passed.Length; k++)
            prefix.Append($" const {passed[k].Param.Type} {passed[k].Param.Name} = {passed[k].Param.Type}({(k == 0 && firstFromStep ? "_spineRound" : call.Arguments[k])});");
        if (shape.Runs == Runs.Groups)
        {
            ParamUse[] counters = [.. shape.Params.Where(p => p.Role is ParamRole.Group or ParamRole.Thread)];
            prefix.Append($" const {counters[0].Param.Type} {counters[0].Param.Name} = {counters[0].Param.Type}(_wg.x);");
            prefix.Append($" const {counters[1].Param.Type} {counters[1].Param.Name} = {counters[1].Param.Type}(_gid.x);");
        }

        prefix.Append(FrameEvents.Prefix(system, EntityName(system)));
        var rewrite = new CallBodyRewrite(program, system, resultWord, atomic);
        return prefix + rewrite.Text(item.BodyTokens.Start.Value, item.BodyTokens.End.Value, item.Body.Start, item.Body.End);
    }
}
