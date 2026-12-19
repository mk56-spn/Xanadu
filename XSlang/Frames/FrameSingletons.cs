namespace XSlang.Frames;

/// <summary>
/// The two ways a singleton is held (§5.4), read and written alike. One with fields is a struct in a buffer of one row;
/// one built as a prefab is an entity, its handle in a buffer of one row: <c>p.field</c> is the field of whichever of its
/// components has it, and <c>p</c> alone is the entity.
/// </summary>
internal static class FrameSingletons
{
    public static bool IsEntity(FrameType type) => type.Item is SingletonItem { Fields.Count: 0 };

    /// <summary>The buffer a singleton, or its entity's handle, lives in.</summary>
    public static string Buffer(string singleton) => $"_spineSingle_{singleton}";

    /// <summary>Its one row, as code reads and writes it.</summary>
    public static string Row(string singleton) => $"{Buffer(singleton)}.slot(0u)[0]";

    /// <summary>The function that gives a singleton's first value: <c>Play {}</c>.</summary>
    public static string First(string singleton) => $"_spineFirst_{singleton}";

    /// <summary>The components that have a field, for a singleton built as a prefab.</summary>
    private static IEnumerable<FrameType> Holders(FrameProgram program, FrameType type, string field) =>
        FramePrefabs.Parts(program, type).Select(p => p.Type).Where(t => FrameFields.Of(program, t).Any(f => f.Name == field));

    /// <summary>Every field code can name on it: its own, or its components'.</summary>
    public static IReadOnlyList<SingletonField> Fields(FrameProgram program, FrameType type) => type.Item is SingletonItem { Fields.Count: > 0 } own
        ? own.Fields : [.. FramePrefabs.Parts(program, type).SelectMany(p => FrameFields.Of(program, p.Type))];

    /// <summary>What <c>singleton.field</c> is in generated code, without an index.</summary>
    public static string Field(FrameProgram program, FrameType type, string field) => IsEntity(type)
        ? $"at<{Holders(program, type, field).First().Name}>({Row(type.Name)})->{field}" : $"{Row(type.Name)}.{field}";

    /// <summary>
    /// A singleton named at token <paramref name="k"/>, as generated code, and the last token it stands for: with its
    /// <c>.field</c> for an entity's component, else the name alone.
    /// </summary>
    public static (string Text, int Last) Access(FrameProgram program, FrameType type, IReadOnlyList<Token> tokens, int k, string label)
    {
        if (!IsEntity(type) || k + 2 >= tokens.Count || !tokens[k + 1].Is("."))
            return (Row(type.Name), k);
        string field = tokens[k + 2].Text;
        return Holders(program, type, field).Count() == 1 ? (Field(program, type, field), k + 2)
            : throw new XsError(label, tokens[k].Line, Unheld(program, type, field)!);
    }

    private static string? Unheld(FrameProgram program, FrameType type, string field)
    {
        FrameType[] holders = [.. Holders(program, type, field)];
        return holders.Length == 1 ? null : holders.Length == 0 ? $"no component of singleton {type.Name} has a field {field}"
            : $"{string.Join(" and ", holders.Select(h => h.Name))} of singleton {type.Name} both have a field {field}";
    }

    /// <summary>A system's uses of singletons that are entities: each field is one component's, and the entity itself stays.</summary>
    public static void Check(FrameProgram program, FrameFunction system)
    {
        IReadOnlyList<Token> tokens = system.Module.File.Tokens;
        foreach (ParamUse use in system.Shape?.Params.Where(p => p is { Role: ParamRole.Singleton, Param.Name: not null } && IsEntity(p.Type!)) ?? [])
        {
            string name = use.Param.Name!;
            foreach (int k in system.Uses(use))
            {
                string? problem = tokens[k + 1].Is(".") ? Unheld(program, use.Type!, tokens[k + 2].Text)
                    : tokens[k + 1].Is("=") ? $"{name} is singleton {use.Type!.Name}'s entity, made once: write its fields, as '{name}.field = …'" : null;
                if (problem is not null)
                    program.Problem(system.Module, tokens[k].Line, $"{system.Name}: {problem}");
            }

            foreach (FrameCommand command in system.Commands.Where(c => c.Verb == "Delete" && c.Arguments is [{ Type: { } named }] && named == name))
                program.Problem(system.Module, command.Line, $"{system.Name}: singleton {use.Type!.Name} is never deleted (§5.4)");
        }
    }

    /// <summary>The statements that make a singleton's entity and keep its handle, run on a new world before any <c>Start</c>.</summary>
    public static string Make(FrameProgram program, FrameType type) =>
        $" {{ Entity _s = spawn;{FrameCommands.Adds(FrameCommands.Parts(program, type, []), "_s")} {Row(type.Name)} = _s; }}";
}
