using System.Globalization;

namespace XSlang.Frames;

/// <summary>
/// Flattens <c>Frame</c>, <c>FixedStep</c> and each <c>Start</c> into a fixed row of calls and tests (§8): lists are written out where
/// they are called, <c>for</c> loops round by round with their counter's value passed on, and each call and test keeps
/// the branch it runs under. A list that reaches itself is an error naming the loop.
/// </summary>
internal sealed class FrameFlattener(FrameProgram program)
{
    private readonly List<FlatStep> _steps = [];
    private readonly List<FrameFunction> _open = [];

    /// <summary>The world's <c>Frame</c> row, the engine's <c>BeforeFrame</c>s at its head (null without a <c>Frame</c>), its <c>FixedStep</c> row alike with the row that runs ahead of the steps, and each <c>Start</c>, dependencies first (§7).</summary>
    public static (FlatRow? Frame, FlatRow? Ahead, FlatRow? Step, IReadOnlyList<FlatRow> Starts) Of(FrameProgram program)
    {
        List<FrameModule> order = UseOrder(program);
        FlatRow? frame = program.Frame is { } f
            ? new FlatRow(f, [.. program.Before.OrderBy(b => order.IndexOf(b.Module)).Append(f).SelectMany(root => new FrameFlattener(program).Row(root).Steps)]) : null;
        FlatRow? step = null, ahead = null;
        if (program.Step is { } fixedStep)
        {
            if (program.Aheads.Count > 0)
                ahead = new FlatRow(fixedStep, [.. program.Aheads.OrderBy(b => order.IndexOf(b.Module)).SelectMany(root => new FrameFlattener(program).Row(root).Steps)]);
            FlatTest due = FrameClock.Due(fixedStep);
            var open = new Gate(due, ["true"], false, null, 1u);
            step = new FlatRow(fixedStep, [due, .. program.BeforeSteps.OrderBy(b => order.IndexOf(b.Module)).Append(fixedStep).SelectMany(root => new FrameFlattener(program).Row(root, open).Steps)]);
        }

        List<FlatRow> starts = [];
        foreach (FrameModule module in order)
            if (program.Starts.FirstOrDefault(s => s.Module == module) is { } start)
                starts.Add(new FrameFlattener(program).Row(start));
        return (frame, ahead, step, starts);
    }

    /// <summary>The modules with each after every module it uses (§7: libraries' <c>Start</c>s run first, in <c>use</c> order).</summary>
    private static List<FrameModule> UseOrder(FrameProgram program)
    {
        List<FrameModule> order = [];
        HashSet<string> placed = [], visiting = [];
        Dictionary<string, FrameModule> byName = program.Modules.ToDictionary(m => m.Name);
        void Place(FrameModule module)
        {
            if (placed.Contains(module.Name) || !visiting.Add(module.Name))
                return;
            foreach (string used in module.File.Items.OfType<ImportItem>().Select(u => u.Module))
                if (byName.TryGetValue(used, out FrameModule? dependency))
                    Place(dependency);
            placed.Add(module.Name);
            order.Add(module);
        }

        foreach (FrameModule module in program.Modules)
            Place(module);
        return order;
    }

    private FlatRow Row(FrameFunction root, Gate? gate = null)
    {
        string path = root.Name is "BeforeFrame" or "BeforeStep" or "BeforeSteps" ? root.Path : root.Name;
        if (root.Role == FunctionRole.System)
            return new FlatRow(root, [new FlatCall(path, root, [], gate, root.Item.Line)]);
        List(root, path, gate, new Dictionary<string, uint>());
        return new FlatRow(root, [.. _steps]);
    }

    private void List(FrameFunction list, string path, Gate? gate, Dictionary<string, uint> counters)
    {
        if (_open.Contains(list))
        {
            string loop = string.Join(" → ", _open.SkipWhile(l => l != list).Append(list).Select(l => l.Name));
            program.Problem(list.Module, list.Item.Line, $"list {list.Name} reaches itself: {loop}");
            return;
        }

        if (list.Item.List is not { } body)
            return;
        _open.Add(list);
        foreach (ListStatement statement in body.Statements)
            Statement(list, statement, path, gate, counters);
        _open.RemoveAt(_open.Count - 1);
    }

    private void Statement(FrameFunction list, ListStatement statement, string path, Gate? gate, Dictionary<string, uint> counters)
    {
        switch (statement)
        {
            case CallStatement s:
                Call(list, s.Call, path, gate, counters);
                break;
            case IfStatement s:
            {
                FlatTest test = Test(list, s.Condition, false, path, gate, counters);
                Statement(list, s.Then, path, new Gate(test, ["true"], false, gate, 1u), counters);
                if (s.Else is not null)
                    Statement(list, s.Else, path, new Gate(test, ["false"], false, gate, 0u), counters);
                break;
            }
            case SwitchStatement s:
            {
                FlatTest test = Test(list, s.Value, true, path, gate, counters, s.Cases);
                foreach ((int i, SwitchCase c) in s.Cases.Index())
                    foreach (ListStatement inner in c.Statements)
                        Statement(list, inner, path, new Gate(test, c.Labels, c.Default, gate, (uint)i + 1u), counters);
                break;
            }
            case ForStatement s:
                For(list, s, path, gate, counters);
                break;
            case BlockStatement s:
                foreach (ListStatement inner in s.Statements)
                    Statement(list, inner, path, gate, counters);
                break;
        }
    }

    /// <summary>Round by round, the counter's value in each round's calls (§8.7).</summary>
    private void For(FrameFunction list, ForStatement loop, string path, Gate? gate, Dictionary<string, uint> counters)
    {
        if (Number(loop.From) is not { } from || Number(loop.Limit) is not { } limit)
        {
            program.Problem(list.Module, loop.Line, $"{list.Name}: a list's for runs from one number to another, not {loop.From} to {loop.Limit}");
            return;
        }

        for (uint round = from; round < limit; round++)
        {
            Dictionary<string, uint> inner = new(counters) { [loop.Counter] = round };
            Statement(list, loop.Body, path, gate, inner);
        }
    }

    private static uint? Number(string written)
    {
        string digits = written.TrimEnd('u', 'U');
        if (digits.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
            return uint.TryParse(digits[2..], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint hex) ? hex : null;
        return uint.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out uint value) ? value : null;
    }

    /// <summary>The rounds a call's path is in: <c>[d=2]</c>, outermost first.</summary>
    private static string Rounds(Dictionary<string, uint> counters) =>
        counters.Count == 0 ? "" : $"[{string.Join(",", counters.Select(c => $"{c.Key}={c.Value}"))}]";

    private void Call(FrameFunction list, ListCall call, string path, Gate? gate, Dictionary<string, uint> counters)
    {
        if (program.Resolve(list.Module, call.Alias, call.Name) is not { } target)
            return;
        string here = $"{path}/{call.Written}{Rounds(counters)}";
        if (target.Role == FunctionRole.List)
        {
            List(target, here, gate, []);
            return;
        }

        if (target.Role != FunctionRole.System)
            return;
        string[] arguments = [.. call.Arguments.Select(a => counters.TryGetValue(a, out uint round) ? round.ToString(CultureInfo.InvariantCulture) : a)];
        if (FrameChanges.Due(program, target, list, here, gate, call.Line) is { } changed)
        {
            _steps.Add(changed.Test);
            gate = changed;
        }
        _steps.Add(new FlatCall(here, target, arguments, gate, call.Line));
    }

    /// <summary>A condition's call first (§8.5: the test is the step after it), then the test.</summary>
    private FlatTest Test(FrameFunction list, Condition condition, bool isSwitch, string path, Gate? gate, Dictionary<string, uint> counters,
        IReadOnlyList<SwitchCase>? cases = null)
    {
        FlatCall? result = null;
        foreach (ListCall call in condition.Systems)
        {
            if (program.Resolve(list.Module, call.Alias, call.Name) is { Role: FunctionRole.System } target)
            {
                result = new FlatCall($"{path}/{call.Written}{Rounds(counters)}", target, [], gate, call.Line);
                _steps.Add(result);
                break;
            }
        }

        var test = new FlatTest($"{path}/{(isSwitch ? "switch" : "if")}@{condition.Line}{Rounds(counters)}", condition, isSwitch, result,
            new Dictionary<string, uint>(counters), gate, condition.Line, list) { Cases = cases ?? [] };
        _steps.Add(test);
        return test;
    }
}
