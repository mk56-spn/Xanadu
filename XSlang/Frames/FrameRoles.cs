namespace XSlang.Frames;

/// <summary>
/// Sorts a program's functions (§5.1). A function is a <b>list</b> when it is a <c>Frame</c>, a <c>FixedStep</c>, a <c>Start</c> or an engine module's <c>BeforeFrame</c> or <c>BeforeStep</c>, or when
/// its body holds only calls, <c>if</c>, <c>switch</c> and <c>for</c>, it calls at least one of the program's functions
/// passing only what a list can, and it takes nothing (<see cref="Lists"/>). A function a list calls is a <b>system</b>, one with a <c>Pixel</c> a <b>look</b>, one with a <c>Meshlet</c>, <c>Corner</c> or <c>GridPoint</c> <b>geometry</b>, and
/// any other a <b>helper</b>; so is one a condition calls that only reads. Then each system's shape (<see cref="FrameShapes"/>) and each list's calls (<see cref="FrameCalls"/>).
/// </summary>
internal static class FrameRoles
{
    public static void Assign(FrameProgram program)
    {
        HashSet<FrameFunction> lists = Lists(program);
        foreach (FrameFunction list in lists)
            foreach (FrameFunction target in CalledInList(program, list))
                target.Overloads.ForEach(f => f.CalledByLists.Add(list));
        foreach (FrameFunction list in lists)
            foreach (FoundCall call in Conditions(list).SelectMany(c => c.Calls))
                if (program.Resolve(list.Module, call.Alias, call.Name) is { } target)
                {
                    bool system = call.Arguments == 0 && (lists.Contains(target) || target.CalledByLists.Count > 0 || RunsAlone(program, target));
                    target.Overloads.ForEach(f => (system ? f.CalledByLists : f.CalledByCode).Add(list));
                }

        foreach (FrameFunction code in program.Functions.Where(f => !lists.Contains(f)))
            foreach (FoundCall call in code.Item.Calls)
                if ((call.Alias is null || code.Module.IsAliasAt(call.Token - 2)) && program.Resolve(code.Module, call.Alias, call.Name) is { } target && !target.Overloads.Contains(code))
                    target.Overloads.ForEach(f => f.CalledByCode.Add(code));

        foreach (FrameFunction function in program.Functions)
            Sort(program, function, lists.Contains(function));
        foreach (FrameFunction function in program.Functions.Where(f => f.Overloads.Count > 1 && f != f.Overloads[0]))
            CheckOverload(program, function);
        Roots(program);
        foreach (FrameFunction function in program.Functions.Where(f => f.Role == FunctionRole.List))
            FrameCalls.Check(program, function);
    }

    /// <summary>
    /// The program's lists. A function that only calls others reads as a list and as code alike. It is code when code calls it, or
    /// calls a function it calls, unless one of those runs over entities or the like, which only a list can call.
    /// </summary>
    private static HashSet<FrameFunction> Lists(FrameProgram program)
    {
        HashSet<FrameFunction> lists = [.. program.Functions.Where(f => IsListRoot(f) || IsListShaped(program, f) || IsRoot(f) && f.Item.List is { Statements.Count: 0 })];
        bool Listed(FrameFunction f, HashSet<FrameFunction> seen) => lists.Contains(f) ? seen.Add(f) && CalledInList(program, f).Any(c => Listed(c, seen)) : RunsOver(program, f);
        while (true)
        {
            HashSet<FrameFunction> called = [.. program.Functions.Where(f => !lists.Contains(f))
                .SelectMany(f => f.Item.Calls.Where(c => c.Alias is null || f.Module.IsAliasAt(c.Token - 2)).Select(c => program.Resolve(f.Module, c.Alias, c.Name)).Where(c => c is not null && !c.Overloads.Contains(f))).SelectMany(c => c!.Overloads)];
            FrameFunction[] code = [.. lists.Where(l => !IsListRoot(l) && (called.Contains(l) || CalledInList(program, l).Any(called.Contains)) && !Listed(l, []))];
            if (code.Length == 0)
                return lists;
            lists.ExceptWith(code);
        }
    }

    /// <summary>The functions a list's statements call; not its conditions'.</summary>
    private static IEnumerable<FrameFunction> CalledInList(FrameProgram program, FrameFunction list) =>
        Statements(list.Item.List?.Statements ?? []).OfType<CallStatement>().Select(s => program.Resolve(list.Module, s.Call.Alias, s.Call.Name)).OfType<FrameFunction>();

    /// <summary>Whether a function's parameters or settings say it runs over something: entities, events, threads.</summary>
    private static bool RunsOver(FrameProgram program, FrameFunction function) => function.Item.AttributeList.Any(a => a.Name is "Threads" or "Groups")
        || function.Item.Params?.Any(p => program.Type(function.Module, p.Type)?.Kind
            is TypeKind.Component or TypeKind.Tag or TypeKind.Prefab or TypeKind.Event or TypeKind.Stream or TypeKind.Relation) == true;

    /// <summary>Whether a function a condition calls with nothing is a step of its own: it runs over something, acts, or returns nothing. One that only reads is worked out in the condition.</summary>
    private static bool RunsAlone(FrameProgram program, FrameFunction function) =>
        RunsOver(program, function) || function.Item.Return == "void" || FrameHelpers.Acting(program, function) is not null;

    private static bool IsListRoot(FrameFunction function) => function.Name is "Frame" or "FixedStep";

    private static bool IsRoot(FrameFunction function) => function.Name is "Frame" or "FixedStep" or "Start" || IsBefore(function);

    /// <summary>
    /// What an engine module has ready before <c>Frame</c> (§6: input, the music's place): its <c>BeforeFrame</c>, before each step of a <c>FixedStep</c>:
    /// its <c>BeforeStep</c>, or once a frame before any of them: its <c>BeforeSteps</c>. Any other module's work has a place in <c>Frame</c>, so there it is a list like any other.
    /// </summary>
    private static bool IsBefore(FrameFunction function) => function.Name is "BeforeFrame" or "BeforeStep" or "BeforeSteps" && function.Module.Name.StartsWith("engine.", StringComparison.Ordinal)
        || function.Name.StartsWith(FrameDelayed.ListPrefix, StringComparison.Ordinal) || IsStepDue(function);

    private static bool IsStepDue(FrameFunction function) => function.Name.StartsWith(FrameDelayed.StepListPrefix, StringComparison.Ordinal);

    /// <summary>
    /// Only list statements, at least one call to the program's own functions, and no parameters. One that passes a call what
    /// no list can (a variable, a constant) is code: a system around a helper, as <c>playMusic(Song, …);</c>.
    /// </summary>
    private static bool IsListShaped(FrameProgram program, FrameFunction function) =>
        function.Item.List is { } body
        && body.Statements.Count > 0
        && Statements(body.Statements).OfType<CallStatement>().Any(s => program.Resolve(function.Module, s.Call.Alias, s.Call.Name) is not null)
        && function.Item.Params is { Count: 0 }
        && !PassesMore([.. Statements(body.Statements)]);

    private static bool PassesMore(ListStatement[] statements)
    {
        HashSet<string> counters = [.. statements.OfType<ForStatement>().Select(f => f.Counter)];
        return statements.OfType<CallStatement>().Any(s => s.Call.Arguments.Any(a => !FrameCalls.Passable(a, counters)));
    }

    /// <summary>The conditions of a list's <c>if</c>s and <c>switch</c>es.</summary>
    internal static IEnumerable<Condition> Conditions(FrameFunction list) => Statements(list.Item.List?.Statements ?? []).Select(s => s switch
    {
        IfStatement test => test.Condition,
        SwitchStatement test => test.Value,
        _ => null,
    }).OfType<Condition>();

    /// <summary>Every statement, nested ones included.</summary>
    internal static IEnumerable<ListStatement> Statements(IEnumerable<ListStatement> statements)
    {
        foreach (ListStatement statement in statements)
        {
            yield return statement;
            IEnumerable<ListStatement> inner = statement switch
            {
                IfStatement s => s.Else is null ? [s.Then] : [s.Then, s.Else],
                SwitchStatement s => s.Cases.SelectMany(c => c.Statements),
                ForStatement s => [s.Body],
                BlockStatement s => s.Statements,
                _ => [],
            };
            foreach (ListStatement nested in Statements(inner))
                yield return nested;
        }
    }

    /// <summary>Only helpers share a name, and all of them are public or none is: the rest are named alone, by lists and in DATA and PERF.</summary>
    private static void CheckOverload(FrameProgram program, FrameFunction function)
    {
        if (function.Overloads.FirstOrDefault(f => f.Role != FunctionRole.Helper) is { } named)
            program.Problem(function.Module, function.Item.Line,
                $"{function.Name} is declared twice in {function.Module.Name}: only helpers may share a name, and this is also a {named.Role.ToString().ToLowerInvariant()}");
        else if (function.Item.Exported != function.Overloads[0].Item.Exported)
            program.Problem(function.Module, function.Item.Line, $"{function.Name} is public in one place and not in another: helpers that share a name are all public or none is");
    }

    private static void Sort(FrameProgram program, FrameFunction function, bool isList)
    {
        FunctionItem item = function.Item;
        bool geometry = item.Params?.Any(p => p.Type is "Meshlet" or "Corner" or "GridPoint") == true;
        bool draws = geometry || item.Params?.Any(p => p.Type == "Pixel") == true;
        if (!draws && function.CalledByLists.Count == 0)
            foreach (Param p in item.Params?.Where(p => program.Type(function.Module, p.Type)?.Kind == TypeKind.Singleton) ?? [])
                program.Problem(function.Module, p.Line, $"{function.Name}: {FrameSingletons.NoParameter(p.Type)}");
        string Callers(List<FrameFunction> callers) => string.Join(", ", callers.Select(c => c.Path).Distinct());
        if (isList)
        {
            function.Role = FunctionRole.List;
            if (function.CalledByCode.Count > 0)
                program.Problem(function.Module, item.Line,
                    $"{function.Name} is a list (it only calls), but {Callers(function.CalledByCode)} calls it as code: a list runs only from a list");
            if (!IsRoot(function) && function.CalledByLists.Count == 0 && !item.Exported)
                program.Problem(function.Module, item.Line, $"list {function.Name} never runs: no list calls it, and it isn't public");
            return;
        }

        if (draws)
        {
            function.Role = geometry ? FunctionRole.Geometry : FunctionRole.Look;
            if (function.CalledByLists.Count > 0 || function.CalledByCode.Count > 0)
                program.Problem(function.Module, item.Line,
                    $"{(geometry ? "geometry" : "look")} {function.Name} is called by {Callers([.. function.CalledByLists, .. function.CalledByCode])}: {function.Noun} isn't called, it draws after the frame");
            function.Shape = FrameShapes.Of(program, function);
            return;
        }

        if (function.CalledByLists.Count > 0 || IsRoot(function))
        {
            function.Role = FunctionRole.System;
            if (function.CalledByCode.Count > 0)
                program.Problem(function.Module, item.Line,
                    $"{function.Name} is a system to {Callers(function.CalledByLists)} and a helper to {Callers(function.CalledByCode)}: a function is one or the other");
            if (item.Params is null)
                program.Problem(function.Module, item.Line, $"system {function.Name} takes a parameter no system can (§5.1)");
            else
                function.Shape = FrameShapes.Of(program, function);
            return;
        }

        function.Role = FunctionRole.Helper;
        if (function.CalledByCode.Count > 0 && item.AttributeList.FirstOrDefault(a => a.Name is "Threads" or "Groups") is { } threads)
            program.Problem(function.Module, item.Line, $"{function.Name} runs on [{threads.Name}] of its own, so only a list can call it, and {Callers(function.CalledByCode)} "
                + "is code (it does more than call): put that work in a system, and call both from a list");
        if (!item.Exported && function.CalledByCode.Count == 0 && FrameShapes.IsSystemShaped(program, function))
            program.Problem(function.Module, item.Line, $"{function.Name} is shaped like a system but no list calls it, so it would never run");
    }

    /// <summary>One <c>Frame</c> and at most one <c>FixedStep</c> in the program, at most one <c>Start</c> a module, what the engine has before them, and each a list.</summary>
    private static void Roots(FrameProgram program)
    {
        FrameFunction? frame = null, step = null;
        List<FrameFunction> starts = [], before = [], beforeSteps = [], aheads = [];
        foreach (FrameFunction root in program.Functions.Where(IsRoot))
        {
            if (IsListRoot(root) && root.Item.List is null)
            {
                ListParser.Read(root.Module.File.Tokens, root.Item.BodyTokens, out (int Line, string Why)? fault);
                program.Problem(root.Module, fault?.Line ?? root.Item.Line, $"{root.Name} is a list: {fault?.Why}");
            }

            if (root.Item.Return != "void")
                program.Problem(root.Module, root.Item.Line, $"{root.Name} returns nothing: it is a list");
            if (root.Item.Params is not { Count: 0 })
                program.Problem(root.Module, root.Item.Line, $"{root.Name} takes nothing: it {(root.Name == "Start" ? "runs when its module's state is new (§7)" : "is a list, whose conditions read singletons by name (§5.3)")}");
            if (!IsListRoot(root))
            {
                (root.Name switch { "Start" => starts, _ when IsStepDue(root) => beforeSteps, "BeforeStep" => beforeSteps, "BeforeSteps" => aheads, _ => before }).Add(root);
                continue;
            }

            if (root.Name == "FixedStep")
            {
                if (step is not null)
                    program.Problem(root.Module, root.Item.Line, $"{step.Module.Name} already has the world's FixedStep: a world has one, and a library's part of it is a list it calls (§7.1)");
                step ??= root;
                continue;
            }

            if (frame is null)
                frame = root;
            else
                program.Problem(root.Module, root.Item.Line, $"{frame.Module.Name} already has the world's Frame: a world has one, in its entry module (§6)");
        }

        program.SetRoots(frame, starts, before, step, beforeSteps, aheads);
    }
}
