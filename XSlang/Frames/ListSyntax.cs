namespace XSlang.Frames;

/// <summary>A list's body (§5.2): its statements, which are only calls, <c>if</c>/<c>else</c>, <c>switch</c> and <c>for</c>.</summary>
public sealed record ListBody(IReadOnlyList<ListStatement> Statements)
{
    /// <summary>Every system and list its statements call, in order, conditions' included.</summary>
    public IEnumerable<ListCall> Calls => Statements.SelectMany(statement => statement.Calls);
}

/// <summary>One statement of a list.</summary>
public abstract record ListStatement(int Line)
{
    /// <summary>The systems and lists it calls, in order: a condition's before its blocks'.</summary>
    public abstract IEnumerable<ListCall> Calls { get; }
}

/// <summary>A call a list makes: <c>Name(arguments)</c> or <c>alias.Name(arguments)</c>; a list passes only a loop counter or a literal.</summary>
public sealed record ListCall(string? Alias, string Name, IReadOnlyList<string> Arguments, int Line)
{
    /// <summary>As written: <c>text.Layout</c>.</summary>
    public string Written => Alias is null ? Name : $"{Alias}.{Name}";
}

/// <summary><c>Name(arguments);</c> on a line of its own.</summary>
public sealed record CallStatement(ListCall Call, int Line) : ListStatement(Line)
{
    public override IEnumerable<ListCall> Calls => [Call];
}

/// <summary>
/// A condition as written, and the calls inside it (§5.3): one that passes nothing is a system's, whose parameters the
/// compiler fills; one that passes arguments is a helper's, as it is in code.
/// </summary>
public sealed record Condition(string Text, IReadOnlyList<FoundCall> Calls, int Line)
{
    public IEnumerable<ListCall> Systems => Calls.Where(c => c.Arguments == 0).Select(c => new ListCall(c.Alias, c.Name, [], c.Line));

    public IEnumerable<FoundCall> Helpers => Calls.Where(c => c.Arguments > 0);
}

/// <summary><c>if (condition) then [else otherwise]</c>.</summary>
public sealed record IfStatement(Condition Condition, ListStatement Then, ListStatement? Else, int Line) : ListStatement(Line)
{
    public override IEnumerable<ListCall> Calls =>
        Condition.Systems.Concat(Then.Calls).Concat(Else?.Calls ?? []);
}

/// <summary>One <c>case A: case B:</c> run of a switch, or <c>default:</c> (<see cref="Labels"/> empty), and its statements.</summary>
public sealed record SwitchCase(IReadOnlyList<string> Labels, bool Default, IReadOnlyList<ListStatement> Statements, int Line);

/// <summary><c>switch (value) { case …: … break; default: … }</c>.</summary>
public sealed record SwitchStatement(Condition Value, IReadOnlyList<SwitchCase> Cases, int Line) : ListStatement(Line)
{
    public override IEnumerable<ListCall> Calls =>
        Value.Systems.Concat(Cases.SelectMany(c => c.Statements.SelectMany(s => s.Calls)));
}

/// <summary><c>for (uint d = from; d &lt; limit; d++) body</c>: the limit is a literal (§5.2).</summary>
public sealed record ForStatement(string Counter, string From, string Limit, ListStatement Body, int Line) : ListStatement(Line)
{
    public override IEnumerable<ListCall> Calls => Body.Calls;
}

/// <summary><c>{ statements }</c>.</summary>
public sealed record BlockStatement(IReadOnlyList<ListStatement> Statements, int Line) : ListStatement(Line)
{
    public override IEnumerable<ListCall> Calls => Statements.SelectMany(statement => statement.Calls);
}
