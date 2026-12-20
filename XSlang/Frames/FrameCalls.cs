using System.Text.RegularExpressions;

namespace XSlang.Frames;

/// <summary>
/// Checks each call a list makes (§5.2–§5.3): it names a system or a list; a system gets one argument for each number it
/// takes from its list, each a literal or a counter of an enclosing <c>for</c>; a list gets none; and a condition calls at
/// most one system, which returns something to test, and any helpers that only read.
/// </summary>
internal static partial class FrameCalls
{
    [GeneratedRegex(@"^-?(0[xX][0-9a-fA-F_]+|[0-9][0-9_]*(\.[0-9]*)?([eE][-+]?[0-9]+)?)[uUlLfFhH]*$")]
    private static partial Regex Literal();

    /// <summary>Whether a list may pass <paramref name="argument"/> (§5.1): a literal, or a loop's counter.</summary>
    public static bool Passable(string argument, IReadOnlySet<string> counters) => counters.Contains(argument) || Literal().IsMatch(argument) || argument is "true" or "false";

    public static void Check(FrameProgram program, FrameFunction list)
    {
        if (list.Item.List is { } body)
            Statements(program, list, body.Statements, []);
    }

    private static void Statements(FrameProgram program, FrameFunction list, IEnumerable<ListStatement> statements, HashSet<string> counters)
    {
        foreach (ListStatement statement in statements)
            Statement(program, list, statement, counters);
    }

    private static void Statement(FrameProgram program, FrameFunction list, ListStatement statement, HashSet<string> counters)
    {
        switch (statement)
        {
            case CallStatement s:
                Call(program, list, s.Call, counters);
                break;
            case IfStatement s:
                Condition(program, list, s.Condition, enumAllowed: false);
                Statement(program, list, s.Then, counters);
                if (s.Else is not null)
                    Statement(program, list, s.Else, counters);
                break;
            case SwitchStatement s:
                Condition(program, list, s.Value, enumAllowed: true);
                foreach (SwitchCase c in s.Cases)
                    Statements(program, list, c.Statements, counters);
                break;
            case ForStatement s:
                if (counters.Contains(s.Counter))
                    program.Problem(list.Module, s.Line, $"{list.Name}: an outer for already counts with {s.Counter}");
                if (!Literal().IsMatch(s.From))
                    program.Problem(list.Module, s.Line, $"{list.Name}: a list's for starts at a literal, not {s.From}");
                Statement(program, list, s.Body, [.. counters, s.Counter]);
                break;
            case BlockStatement s:
                Statements(program, list, s.Statements, counters);
                break;
        }
    }

    private static void Call(FrameProgram program, FrameFunction list, ListCall call, HashSet<string> counters)
    {
        void Problem(string message) => program.Problem(list.Module, call.Line, $"{list.Name}: {message}");
        if (program.Resolve(list.Module, call.Alias, call.Name) is not { } target)
        {
            Problem(call.Alias is not null && !list.Module.Aliases.ContainsKey(call.Alias)
                ? $"{call.Alias} is not a module this one uses"
                : $"{call.Written} is not a system or list{(call.Alias is null ? "" : $" that {call.Alias} makes public")}");
            return;
        }

        if (call.Alias is null && target.Module != list.Module && target.Role is FunctionRole.List or FunctionRole.System)
            Problem($"{call.Name} is {target.Module.Name}'s: a list names another module's lists through its alias, as 'using {target.Module.Name} as x;' then 'x.{call.Name}();' (§6)");
        if (target.Role == FunctionRole.List)
        {
            if (call.Arguments.Count > 0)
                Problem($"list {call.Written} takes nothing");
            return;
        }

        if (target.Role != FunctionRole.System || target.Shape is not { } shape)
            return;
        int passed = shape.Passed.Count();
        if (call.Arguments.Count != passed)
            Problem(passed == 0 ? $"the compiler fills all of {call.Written}'s parameters: call it with nothing"
                : $"{call.Written} takes {passed} number{(passed == 1 ? "" : "s")} from its list ({string.Join(", ", shape.Passed.Select(p => p.Param.Name))}), not {call.Arguments.Count}");
        foreach (string argument in call.Arguments)
            if (!Passable(argument, counters))
                Problem($"a list passes a system only a loop counter or a literal, not '{argument}'");
    }

    /// <summary>At most one system call (§5.3), none to a list, and one that returns a bool (or, for a switch, an enum).</summary>
    private static void Condition(FrameProgram program, FrameFunction list, Condition condition, bool enumAllowed)
    {
        void Problem(string message) => program.Problem(list.Module, condition.Line, $"{list.Name}: {message}");
        List<FrameFunction> called = [];
        foreach (ListCall call in condition.Systems)
            if (program.Resolve(list.Module, call.Alias, call.Name) is { } target)
                called.Add(target);
        foreach (FoundCall call in condition.Helpers)
            if (program.Resolve(list.Module, call.Alias, call.Name) is { Role: FunctionRole.Helper } helper
                && FrameHelpers.Of(program, helper).Prepend(helper).FirstOrDefault(h => h.Commands.Count > 0) is { } commanding)
                Problem($"a condition only reads, but {commanding.Name} gives cmd.{commanding.Commands[0].Verb}");
        if (called.Count > 1)
            Problem($"'{condition.Text}' calls {string.Join(" and ", called.Select(c => c.Name))}: a condition calls at most one system, which runs whenever the condition is reached");
        foreach (FrameFunction target in called)
        {
            if (target.Role == FunctionRole.List)
                Problem($"list {target.Name} returns nothing to test");
            else if (target.Role == FunctionRole.System && target.Item.Return == "void")
                Problem($"system {target.Name} returns nothing to test: it returns bool{(enumAllowed ? " or an enum" : "")}");
            else if (target.Role == FunctionRole.System && !enumAllowed && target.Item.Return != "bool")
                Problem($"'if' tests a bool: {target.Name} returns {target.Item.Return}; switch on it instead");
        }
    }
}
