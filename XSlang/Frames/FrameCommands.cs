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
        ["Spawn"] = "cmd.Spawn([Prefab, ] Component(…), Tag, …)",
        ["Delete"] = "cmd.Delete(e)",
        ["Add"] = "cmd.Add(e, Component(…), Tag, …)",
        ["Remove"] = "cmd.Remove(e, Component, Tag, Relation(key), …)",
        ["AddChild"] = "cmd.AddChild(parent, child[, index])",
        ["RemoveChild"] = "cmd.RemoveChild(parent, child)",
    };

    public static void Check(FrameProgram program, FrameFunction function)
    {
        foreach (FrameCommand command in function.Commands)
            if (Problem(program, function, command) is { } problem)
                program.Problem(function.Module, command.Line, $"{function.Name}: {problem}");
        if (function.Role == FunctionRole.Look && FrameHelpers.Of(program, function).FirstOrDefault(h => h.Commands.Count > 0) is { } helper)
            program.Problem(function.Module, function.Item.Line, $"{function.Name}: a look only draws, but {helper.Name} gives cmd.{helper.Commands[0].Verb}");
    }

    private static string? Problem(FrameProgram program, FrameFunction function, FrameCommand command)
    {
        IReadOnlyList<FrameArgument> given = command.Arguments;
        if (!Forms.TryGetValue(command.Verb, out string? form))
            return $"there is no cmd.{command.Verb}: the commands are {string.Join(", ", Forms.Keys)}";
        if (function.Role == FunctionRole.Look)
            return $"a look only draws: cmd.{command.Verb} belongs in a system";
        string? wrong = Standing(function, command) is { } standing ? standing : command.Verb switch
        {
            "Emit" => given.Count == 1 && given[0].Open is not null && KindOf(program, function, given[0]) == TypeKind.Event ? null
                : $"cmd.Emit takes an event, as 'cmd.Emit(Hit(…))'{(given.Count == 1 && given[0].Type is { } t ? $": {t} is not one" : "")}",
            "Delete" => given.Count == 1 ? null : $"write '{form}'",
            "AddChild" => given.Count is 2 or 3 ? null : $"write '{form}'",
            "RemoveChild" => given.Count == 2 ? null : $"write '{form}'",
            "Add" or "Remove" when given.Count < 2 => $"write '{form}'",
            _ => null,
        };
        if (wrong is not null || command.Verb is not ("Spawn" or "Add" or "Remove"))
            return wrong;
        IEnumerable<FrameArgument> parts = command.Verb == "Spawn"
            ? given.Skip(given.Count > 0 && KindOf(program, function, given[0]) == TypeKind.Prefab ? 1 : 0)
            : given.Skip(1);
        if (command.Verb == "Spawn" && given.Count > 0 && KindOf(program, function, given[0]) == TypeKind.Prefab && given[0].Open is not null)
            return $"{given[0].Type} is made as written: give the components that differ after it, as 'cmd.Spawn({given[0].Type}, Position(…))'";
        return parts.Select(p => PartProblem(program, function, command.Verb, p)).FirstOrDefault(p => p is not null);
    }

    /// <summary>A command is a statement of its own; only a new entity is also a value, kept in a variable.</summary>
    private static string? Standing(FrameFunction function, FrameCommand command)
    {
        IReadOnlyList<Token> tokens = function.Module.File.Tokens;
        int body = function.Item.BodyTokens.Start.Value;
        Token before = tokens[command.At - 1];
        bool ends = tokens[command.Close + 1].Is(";");
        if (ends && Starts(before))
            return null;
        if (command.Verb != "Spawn")
            return $"cmd.{command.Verb} is a statement of its own: it has no value";
        int name = command.At - 2;
        if (ends && before.Is("=") && name >= body && tokens[name].IsWord
            && (tokens[name - 1].Is("Entity") || tokens[name - 1].Is(";") || tokens[name - 1].Is("{") || tokens[name - 1].Is("}")))
            return null;
        return "keep a new entity in a variable: 'Entity e = cmd.Spawn(…);'";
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
                return part.Open is not null ? null : verb == "Remove" ? $"a relation is removed by its key: {part.Type}(key)" : $"a relation holds values: {part.Type}(…)";
            case TypeKind.Prefab:
                return verb == "Spawn" ? $"an entity is made from one prefab, written first: {part.Type}" : $"{where} takes components, tags and relations: an entity is made from prefab {part.Type} when it spawns";
            default:
                return $"{where} takes components, tags and relations{(part.Type is null ? "" : $": {part.Type} is not one")}";
        }
    }

    private static TypeKind? KindOf(FrameProgram program, FrameFunction function, FrameArgument argument) => TypeOf(program, function, argument)?.Kind;

    public static FrameType? TypeOf(FrameProgram program, FrameFunction function, FrameArgument argument) =>
        argument.Type is null ? null : program.Type(function.Module, argument.Type) ?? (argument.Open is null ? Kept(program, function, argument) : program.Returned(function.Module, argument.Type));

    /// <summary>The component type of the variable or parameter an argument names: <c>cmd.Spawn(Words, t)</c> gives what <c>t</c> holds.</summary>
    private static FrameType? Kept(FrameProgram program, FrameFunction function, FrameArgument argument)
    {
        if (argument.Type!.Contains('.'))
            return null;
        IReadOnlyList<Token> tokens = function.Module.File.Tokens;
        string? written = function.Item.Params?.FirstOrDefault(p => p.Name == argument.Type)?.Type;
        for (int k = argument.From - 1; k > function.Item.BodyTokens.Start.Value; k--)
            if (tokens[k].Is(argument.Type) && Declared(tokens, k) is { } declared && declared != "return")
            {
                written = declared;
                break;
            }

        return written is not null && program.Type(function.Module, written) is { Kind: TypeKind.Component } type ? type : null;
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
        List<FrameType> types = [.. command.Arguments.Select(a => TypeOf(program, function, a)).OfType<FrameType>()
            .Where(t => t.Kind is TypeKind.Component or TypeKind.Tag or TypeKind.Relation or TypeKind.Prefab or TypeKind.Event)];
        switch (command.Verb)
        {
            case "Emit":
                return types.Where(t => t.Kind == TypeKind.Event).Select(key);
            case "Spawn":
                FrameType? prefab = types.FirstOrDefault(t => t.Kind == TypeKind.Prefab);
                IEnumerable<FrameType> made = prefab is null ? [] : [.. FramePrefabs.Chain(program, prefab), .. FramePrefabs.Parts(program, prefab).Select(p => p.Type)];
                return [.. made.Concat(types).Distinct().Select(t => Changed(t, "Added")), "Spawned"];
            case "Delete":
                return ["Deleted"];
            case "Add":
                return types.Select(t => Changed(t, "Added"));
            case "Remove":
                return types.Select(t => Changed(t, "Removed"));
            default:
                return [];
        }
    }

    /// <summary>
    /// A command and its <c>;</c> as the back end's statements, <paramref name="text"/> giving its arguments' tokens as
    /// the call reads them. A new entity kept in a variable is written into it, then made in the statements after.
    /// </summary>
    public static string Lower(FrameProgram program, FrameFunction function, FrameCommand command, Func<int, int, string> text)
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
        }

        FrameType? prefab = given.Count > 0 && TypeOf(program, function, given[0]) is { Kind: TypeKind.Prefab } first ? first : null;
        FrameArgument[] own = [.. given.Skip(prefab is null ? 0 : 1)];
        IReadOnlyList<string> parts = [.. prefab is null ? [] : Parts(program, prefab, [.. own.Select(a => TypeOf(program, function, a)!)]), .. own.Select(Made)];
        bool kept = tokens[command.At - 1].Is("=");
        string into = kept ? tokens[command.At - 2].Text : "_spineNew";
        string adds = Adds(parts, into);
        return kept ? $"spawn;{adds}" : $"{{ Entity {into} = spawn;{adds} }}";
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
