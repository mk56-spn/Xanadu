namespace XSlang.Frames;

/// <summary>
/// The commands a system gives (§5.5): the verbs, what each takes, and where one may stand; and each as the recording
/// statement the Spine's back end plays back when the call ends.
/// </summary>
internal static class FrameCommands
{
    /// <summary>The verbs, as errors show them.</summary>
    private static readonly Dictionary<string, string> Forms = new(StringComparer.Ordinal)
    {
        ["Emit"] = "cmd.Emit(Hit(…))",
        [FrameDelayed.Verb] = "cmd.EmitAfter(seconds, Hit(…))",
        ["Spawn"] = "cmd.Spawn([Prefab, ] Component(…), Tag, …)",
        ["SpawnChild"] = "cmd.SpawnChild(parent, [Prefab, ] Component(…), Tag, …)",
        ["Delete"] = "cmd.Delete(e)",
        ["Add"] = "cmd.Add(e, Component(…), Tag, …)",
        ["Remove"] = "cmd.Remove(e, Component, Tag, Relation(key), …)",
        ["Set"] = "cmd.Set(e, Tag, condition)",
        ["AddChild"] = "cmd.AddChild(parent, child[, index])",
        ["RemoveChild"] = "cmd.RemoveChild(parent, child)",
    };

    public static void Check(FrameProgram program, FrameFunction function)
    {
        foreach (FrameCommand command in function.Commands)
            if (Problem(program, function, command) is { } problem)
                program.Problem(function.Module, command.Line, $"{function.Name}: {problem}");
        if (function.Draws && FrameHelpers.Of(program, function).FirstOrDefault(h => h.Commands.Count > 0) is { } helper)
            program.Problem(function.Module, function.Item.Line, $"{function.Name}: {function.Noun} only draws, but {helper.Name} gives cmd.{helper.Commands[0].Verb}");
    }

    private static string? Problem(FrameProgram program, FrameFunction function, FrameCommand command)
    {
        IReadOnlyList<FrameArgument> given = command.Arguments;
        if (!Forms.TryGetValue(command.Verb, out string? form))
            return $"there is no cmd.{command.Verb}: the commands are {string.Join(", ", Forms.Keys)}";
        if (function.Draws)
            return $"{function.Noun} only draws: cmd.{command.Verb} belongs in a system";
        string? wrong = Standing(function, command) is { } standing ? standing : command.Verb switch
        {
            "Emit" => given.Count == 1 && given[0].Open is not null && KindOf(program, function, given[0]) == TypeKind.Event ? null
                : $"cmd.Emit takes an event, as 'cmd.Emit(Hit(…))'{(given.Count == 1 && given[0].Type is { } t ? $": {t} is not one" : "")}",
            FrameDelayed.Verb => given.Count == 2 && given[1].Open is not null && KindOf(program, function, given[1]) == TypeKind.Event ? null
                : $"write '{form}'",
            "Delete" => given.Count == 1 ? null : $"write '{form}'",
            "AddChild" => given.Count is 2 or 3 ? null : $"write '{form}'",
            "RemoveChild" => given.Count == 2 ? null : $"write '{form}'",
            "SpawnChild" when given.Count < 1 => $"write '{form}'",
            "Set" => given.Count == 3 && given[1].Open is null && KindOf(program, function, given[1]) == TypeKind.Tag ? null
                : "cmd.Set turns a tag on or off: 'cmd.Set(e, Tag, condition)'",
            "Add" or "Remove" when given.Count < 2 => $"write '{form}'",
            _ => null,
        };
        if (wrong is not null || command.Verb is not ("Spawn" or "SpawnChild" or "Add" or "Remove"))
            return wrong;
        int first = command.Verb == "Spawn" ? 0 : 1;
        bool hasPrefab = given.Count > first && KindOf(program, function, given[first]) == TypeKind.Prefab;
        IEnumerable<FrameArgument> parts = given.Skip(first + (command.Verb is "Spawn" or "SpawnChild" && hasPrefab ? 1 : 0));
        if (command.Verb is "Spawn" or "SpawnChild" && hasPrefab && given[first].Open is not null)
            return $"{given[first].Type} is made as written: give the components that differ after it, as 'cmd.{command.Verb}({(first == 1 ? "parent, " : "")}{given[first].Type}, Position(…))'";
        return parts.Select(p => PartProblem(program, function, command.Verb, p)).FirstOrDefault(p => p is not null);
    }

    /// <summary>A command is a statement of its own; only a new entity is also a value, kept in a variable or field.</summary>
    private static string? Standing(FrameFunction function, FrameCommand command)
    {
        IReadOnlyList<Token> tokens = function.Module.File.Tokens;
        int body = function.Item.BodyTokens.Start.Value;
        Token before = tokens[command.At - 1];
        bool ends = tokens[command.Close + 1].Is(";");
        if (ends && Starts(before))
            return null;
        if (command.Verb is not ("Spawn" or "SpawnChild"))
            return $"cmd.{command.Verb} is a statement of its own: it has no value";
        if (ends && before.Is("return"))
            return function.Role == FunctionRole.Helper ? null : $"only a helper returns a new entity: 'Entity e = cmd.{command.Verb}(…);'";
        if (ends && before.Is("=") && AssignStart(tokens, body, command.At - 1) >= 0)
            return null;
        return $"keep a new entity in a variable or field: 'Entity e = cmd.{command.Verb}(…);'";
    }

    /// <summary>First token of the declaration or lvalue before <c>=</c> in <c>lhs = cmd.Spawn…;</c>, or -1 when invalid.</summary>
    internal static int AssignStart(IReadOnlyList<Token> tokens, int bodyStart, int equalsAt)
    {
        int start = equalsAt - 1, depth = 0;
        while (start >= bodyStart && (depth > 0 || !Starts(tokens[start])))
        {
            if (tokens[start].Is("]") || tokens[start].Is(")")) depth++;
            else if (tokens[start].Is("[") || tokens[start].Is("(")) depth = Math.Max(0, depth - 1);
            start--;
        }
        start++;
        if (start >= equalsAt || !tokens[start].IsWord)
            return -1;
        if (tokens[start].Is("Entity") && start + 2 == equalsAt && tokens[start + 1].IsWord)
            return start;
        int k = start + 1;
        while (k < equalsAt)
        {
            if ((tokens[k].Is(".") || tokens[k].Is("->")) && k + 1 < equalsAt && tokens[k + 1].IsWord)
                k += 2;
            else if (tokens[k].Is("["))
            {
                int d = 1;
                for (k++; k < equalsAt && d > 0; k++)
                    d += tokens[k].Is("[") ? 1 : tokens[k].Is("]") ? -1 : 0;
                if (d != 0)
                    return -1;
            }
            else
                return -1;
        }
        return start;
    }

    private static bool Starts(Token before) => before.Is(";") || before.Is("{") || before.Is("}") || before.Is(")") || before.Is("else") || before.Is(":");

    private static string? PartProblem(FrameProgram program, FrameFunction function, string verb, FrameArgument part)
    {
        string where = $"cmd.{verb}";
        TypeKind? kind = KindOf(program, function, part);
        switch (kind)
        {
            case TypeKind.Component:
                return verb == "Remove" && (part.Open is not null || program.Type(function.Module, part.Type!) is null) ? $"{where} takes a component by its name: {TypeOf(program, function, part)!.Name}" : null;
            case TypeKind.Tag:
                return part.Open is null ? null : $"tag {part.Type} holds nothing: write it bare";
            case TypeKind.Relation:
                return part.Open is not null || verb != "Remove" && program.Type(function.Module, part.Type!) is null ? null : verb == "Remove" ? $"a relation is removed by its key: {part.Type}(key)" : $"a relation holds values: {part.Type}(…)";
            case TypeKind.Prefab:
                return verb is "Spawn" or "SpawnChild" ? $"an entity is made from one prefab, written first: {part.Type}" : $"{where} takes components, tags and relations: an entity is made from prefab {part.Type} when it spawns";
            default:
                return $"{where} takes components, tags and relations{(part.Type is null ? "" : $": {part.Type} is not one")}";
        }
    }

    private static TypeKind? KindOf(FrameProgram program, FrameFunction function, FrameArgument argument) => TypeOf(program, function, argument)?.Kind;

    public static FrameType? TypeOf(FrameProgram program, FrameFunction function, FrameArgument argument)
    {
        if (argument.Type is null)
            return null;
        if (argument.Type.Contains('.') && !FrameAliases.At(function.Module, function.Module.File.Tokens, argument.From))
            return null;
        return program.Type(function.Module, argument.Type) ?? (argument.Open is null ? Kept(program, function, argument) : program.Returned(function.Module, argument.Type));
    }

    /// <summary>The component or relation type of the variable or parameter an argument names: <c>cmd.Spawn(Words, t)</c> gives what <c>t</c> holds.</summary>
    private static FrameType? Kept(FrameProgram program, FrameFunction function, FrameArgument argument)
    {
        if (argument.Type!.Contains('.'))
            return null;
        IReadOnlyList<Token> tokens = function.Module.File.Tokens;
        string? written = function.Item.Params?.FirstOrDefault(p => p.Name == argument.Type)?.Type;
        for (int k = argument.From - 1; k > function.Item.BodyTokens.Start.Value; k--)
            if (tokens[k].Is(argument.Type) && Declared(tokens, k) is { } declared && declared is not ("return" or "else"))
            {
                written = declared;
                break;
            }

        return written is not null && program.Type(function.Module, written) is { Kind: TypeKind.Component or TypeKind.Relation } type ? type : null;
    }

    /// <summary>The type a name is declared with at token <paramref name="at"/>, first in its declaration or after a comma: null when it isn't declared there.</summary>
    internal static string? Declared(IReadOnlyList<Token> tokens, int at)
    {
        int first = at - 1, depth = 0;
        for (; depth > 0 || !(tokens[first].Is(";") || tokens[first].Is("{") || tokens[first].Is("}") && !tokens[first + 1].Is(",")); first--)
            if (tokens[first].Is(")") || tokens[first].Is("}") || tokens[first].Is("]"))
                depth++;
            else if ((tokens[first].Is("(") || tokens[first].Is("{") || tokens[first].Is("[")) && depth-- == 0)
                break;

        int type = first + (tokens[first + 1].Is("const") ? 2 : 1), name = tokens[type + 1].Is(".") ? type + 3 : type + 1;
        bool declares = name <= at && tokens[name - 1].IsWord && tokens[name].IsWord && (at == name || tokens[at - 1].Is(","));
        return !declares ? null : name == type + 1 ? tokens[type].Text : $"{tokens[type].Text}.{tokens[type + 2].Text}";
    }

    /// <summary>The built-in streams and events a command's playback can raise, as <see cref="FrameStreams"/> keys them.</summary>
    public static IEnumerable<string> Raises(FrameProgram program, FrameFunction function, FrameCommand command, Func<FrameType, string> key)
    {
        string Changed(FrameType type, string change) => $"{(type.Kind switch { TypeKind.Component => "", TypeKind.Relation => "Relation", _ => "Tag" })}{change}<{type.Name}>";
        List<FrameType> types = [.. command.Arguments.Skip(command.Verb == "SpawnChild" ? 1 : 0).Select(a => TypeOf(program, function, a)).OfType<FrameType>()
            .Where(t => t.Kind is TypeKind.Component or TypeKind.Tag or TypeKind.Relation or TypeKind.Prefab or TypeKind.Event)];
        switch (command.Verb)
        {
            case "Emit":
                return types.Where(t => t.Kind == TypeKind.Event).Select(key);
            case FrameDelayed.Verb:
                return ["Spawned"];
            case "Spawn" or "SpawnChild":
                FrameType? prefab = types.FirstOrDefault(t => t.Kind == TypeKind.Prefab);
                IEnumerable<FrameType> made = prefab is null ? [] : [.. FramePrefabs.Chain(program, prefab), .. FramePrefabs.Parts(program, prefab).Select(p => p.Type)];
                return [.. made.Concat(types).Distinct().Select(t => Changed(t, "Added")), "Spawned"];
            case "Delete":
                return ["Deleted"];
            case "Add":
                return types.Select(t => Changed(t, "Added"));
            case "Remove":
                return types.Select(t => Changed(t, "Removed"));
            case "Set":
                return command.Arguments.Count >= 2 && TypeOf(program, function, command.Arguments[1]) is { Kind: TypeKind.Tag } tag
                    ? [Changed(tag, "Added"), Changed(tag, "Removed")] : [];
            default:
                return [];
        }
    }

    /// <summary>
    /// A command and its <c>;</c> as the back end's statements, <paramref name="text"/> giving its arguments' tokens as
    /// the call reads them. A new entity kept in a variable is written into it, then made in the statements after.
    /// </summary>
    public static string Lower(FrameProgram program, FrameFunction function, FrameCommand command, Func<int, int, string> text, string? assignTo = null)
    {
        IReadOnlyList<Token> tokens = function.Module.File.Tokens;
        IReadOnlyList<FrameArgument> given = command.Arguments;
        string Arg(int k) => text(given[k].From, given[k].To);
        string Name(FrameArgument a) => TypeOf(program, function, a)!.Name;
        string Inner(FrameArgument a) => a.Open is { } open && open + 1 < a.To - 1 ? text(open + 1, a.To - 1) : "";
        // A variable, or a function's value, is copied whole.
        string Made(FrameArgument a) => program.Type(function.Module, a.Type!) is null ? $"{Name(a)}(= {text(a.From, a.To)})"
            : a.Open is not null ? $"{Name(a)}({Inner(a)})" : Name(a);
        switch (command.Verb)
        {
            case "Emit":
                return $"emit {Made(given[0])};";
            case FrameDelayed.Verb:
                FrameType sent = TypeOf(program, function, given[1])!;
                string row = program.Type(function.Module, given[1].Type!) is null ? text(given[1].From, given[1].To) : $"{{ {Inner(given[1])} }}";
                return $"{{ {sent.Name} _spineRow = {row}; float _spineDue = time + ({Arg(0)}); Entity _spineNew = spawn; add {FrameDelayed.Component(sent)}(_spineDue, _spineRow) to _spineNew; }}";
            case "Delete":
                return $"despawn {Arg(0)};";
            case "AddChild":
                return $"add child {Arg(1)} to {Arg(0)}{(given.Count == 3 ? $" at {Arg(2)}" : "")};";
            case "RemoveChild":
                return $"remove child {Arg(1)} from {Arg(0)};";
            case "Add":
                return Each(Arg(0), [.. given.Skip(1).Select(Made)], "add", "to");
            case "Remove":
                return Each(Arg(0), [.. given.Skip(1).Select(a => a.Open is null ? Name(a) : $"{Name(a)}[{Inner(a)}]")], "remove", "from");
            case "Set":
                return $"{{ Entity _spineOn = {Arg(0)}; if ({Arg(2)}) add {Name(given[1])} to _spineOn; else remove {Name(given[1])} from _spineOn; }}";
        }

        bool child = command.Verb == "SpawnChild";
        int firstPart = child ? 1 : 0;
        FrameType? prefab = given.Count > firstPart && TypeOf(program, function, given[firstPart]) is { Kind: TypeKind.Prefab } first ? first : null;
        FrameArgument[] own = [.. given.Skip(firstPart + (prefab is null ? 0 : 1))];
        IReadOnlyList<string> parts = [.. prefab is null ? [] : Parts(program, prefab, [.. own.Select(a => TypeOf(program, function, a)!)]), .. own.Select(Made)];
        bool returned = tokens[command.At - 1].Is("return");
        bool kept = !returned && assignTo is null && tokens[command.At - 1].Is("=");
        string into = kept ? tokens[command.At - 2].Text : "_spineNew";
        string adds = Adds(parts, into);
        if (returned)
            return child ? $"{{ Entity _spineParent = {Arg(0)}; Entity {into} = spawn;{adds} add child {into} to _spineParent; return {into}; }}" : $"{{ Entity {into} = spawn;{adds} return {into}; }}";
        if (assignTo is not null)
            return child ? $"{{ Entity _spineParent = {Arg(0)}; Entity {into} = spawn;{adds} add child {into} to _spineParent; {assignTo} = {into}; }}" : $"{{ Entity {into} = spawn;{adds} {assignTo} = {into}; }}";
        if (kept)
            return child ? $"spawn;{adds} add child {into} to {Arg(0)};" : $"spawn;{adds}";
        return child ? $"{{ Entity _spineParent = {Arg(0)}; Entity {into} = spawn;{adds} add child {into} to _spineParent; }}" : $"{{ Entity {into} = spawn;{adds} }}";
    }

    /// <summary>What a prefab (or a singleton built as one) makes an entity of, as written: a tag for it and each it is built on, and its parts but the <paramref name="replaced"/>.</summary>
    public static IReadOnlyList<string> Parts(FrameProgram program, FrameType prefab, HashSet<FrameType> replaced) =>
    [
        .. FramePrefabs.Chain(program, prefab).Select(p => p.Name),
        .. FramePrefabs.Parts(program, prefab).Where(p => !replaced.Contains(p.Type)).Select(p => p.Given),
    ];

    public static string Adds(IEnumerable<string> parts, string entity) => string.Concat(parts.Select(p => $" add {p} to {entity};"));

    /// <summary>One statement a part, the entity worked out once.</summary>
    private static string Each(string entity, IReadOnlyList<string> parts, string verb, string joint) => parts.Count == 1
        ? $"{verb} {parts[0]} {joint} {entity};"
        : $"{{ Entity _spineOn = {entity};{string.Concat(parts.Select(p => $" {verb} {p} {joint} _spineOn;"))} }}";
}
