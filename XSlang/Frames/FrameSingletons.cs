namespace XSlang.Frames;

/// <summary>
/// The two ways a singleton is held (§5.4), read and written alike. One with fields is a struct in a buffer of one row;
/// one built as a prefab is an entity, its handle in a buffer of one row: <c>P.field</c> is the field of whichever of its
/// components has it, and <c>P</c> alone is the entity, whose <c>id</c> is <c>P.id</c>.
/// </summary>
internal static class FrameSingletons
{
    public static bool IsEntity(FrameType type) => type.Item is SingletonItem { Fields.Count: 0 };

    /// <summary>The buffer a singleton, or its entity's handle, lives in.</summary>
    public static string Buffer(string singleton) => FrameCompiler.SingletonPrefix + singleton;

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
        if (IsHandle(program, type, field))
            return (Row(type.Name), k);
        return Holders(program, type, field).Count() == 1 ? (Field(program, type, field), k + 2)
            : throw new XsError(label, tokens[k].Line, Unheld(program, type, field)!);
    }

    /// <summary>Whether <c>P.id</c> is the entity's own: no component of it has a field of that name.</summary>
    private static bool IsHandle(FrameProgram program, FrameType type, string field) => field is "id" or "gen" && !Holders(program, type, field).Any();

    private static string? Unheld(FrameProgram program, FrameType type, string field)
    {
        FrameType[] holders = [.. Holders(program, type, field)];
        return holders.Length == 1 || IsHandle(program, type, field) ? null : holders.Length == 0 ? $"no component of singleton {type.Name} has a field {field}"
            : $"{string.Join(" and ", holders.Select(h => h.Name))} of singleton {type.Name} both have a field {field}";
    }

    /// <summary>Why a function can't take a singleton as a parameter.</summary>
    public static string NoParameter(string type) => $"singleton {type} is reached by its name: write '{type}.field' in the code, and take no parameter for it";

    /// <summary>A function's uses of singletons: each field is one it has, and a singleton that is an entity stays the one it is.</summary>
    public static void Check(FrameProgram program, FrameFunction function)
    {
        IReadOnlyList<Token> tokens = function.Module.File.Tokens;
        foreach (SingletonUse use in function.Singletons.Where(u => !u.First))
        {
            bool entity = IsEntity(use.Type), field = tokens[use.At + 1].Is(".");
            string name = use.Type.Name;
            string? unheld = field && entity ? Unheld(program, use.Type, tokens[use.At + 2].Text) : null;
            string? problem = unheld ?? (field && !entity && Fields(program, use.Type).All(f => f.Name != tokens[use.At + 2].Text) ? $"singleton {name} has no field {tokens[use.At + 2].Text}"
                : entity && (tokens[use.At + 1].Is("=") || field && IsHandle(program, use.Type, tokens[use.At + 2].Text) && ReadOnlyWrites.Written(tokens, use.From)) ? $"{name} is the singleton's entity, made once: write its fields, as '{name}.field = …'"
                : entity && function.Commands.Any(c => c.Verb == "Delete" && c.Arguments is [{ } given] && given.From == use.From && given.To == use.At + 1) ? $"singleton {name} is never deleted (§5.4)" : null);
            if (problem is not null)
                program.Problem(function.Module, tokens[use.At].Line, $"{function.Name}: {problem}");
        }
    }
}
