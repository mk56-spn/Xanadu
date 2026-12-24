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

    /// <summary>Its row, as code reads and writes it: of an <c>[EachClock]</c> one, the steps' in a step and the frame's elsewhere.</summary>
    private static string Row(FrameType type) => $"{Buffer(type.Name)}[{(type.Item is SingletonItem { EachClock: true } ? "_spineInStep() ? 1 : 0" : "0")}]";

    /// <summary>The rows a singleton has, as its first values are put in them.</summary>
    public static IEnumerable<string> Rows(SingletonItem singleton) => Enumerable.Range(0, singleton.EachClock ? 2 : 1).Select(row => $"{Buffer(singleton.Name)}[{row}]");

    /// <summary>The function that gives a singleton's first value: <c>Play {}</c>.</summary>
    public static string First(string singleton) => $"_spineFirst_{singleton}";

    /// <summary>A type's name without any module-disambiguating <c>_xsp_…__</c> prefix.</summary>
    private static string ShortName(string name) =>
        name.StartsWith("_xsp_", StringComparison.Ordinal) && name.IndexOf("__", StringComparison.Ordinal) is int sep and >= 0 ? name[(sep + 2)..] : name;

    /// <summary>The components that have a field, for a singleton built as a prefab.</summary>
    private static IEnumerable<FrameType> Holders(FrameProgram program, FrameType type, string field) =>
        FramePrefabs.Parts(program, type).Select(p => p.Type).Where(t => FrameFields.Of(program, t).Any(f => f.Name == field));

    /// <summary>The unique component that holds <paramref name="field"/> on an entity singleton, or null.</summary>
    public static FrameType? HolderOf(FrameProgram program, FrameType type, string field)
    {
        FrameType[] holders = [.. Holders(program, type, field)];
        return holders.Length == 1 ? holders[0] : null;
    }

    /// <summary>The components of an entity singleton whose short name matches <paramref name="name"/>.</summary>
    private static FrameType[] PartsNamed(FrameProgram program, FrameType type, string name) =>
        [.. FramePrefabs.Parts(program, type).Select(p => p.Type).Where(t => t.Kind == TypeKind.Component && ShortName(t.Name) == name)];

    /// <summary>The unique component of an entity singleton named <paramref name="name"/>, or null.</summary>
    public static FrameType? Part(FrameProgram program, FrameType type, string name)
    {
        FrameType[] parts = PartsNamed(program, type, name);
        return parts.Length == 1 ? parts[0] : null;
    }

    /// <summary>Every field code can name on it: its own, or its components'.</summary>
    public static IReadOnlyList<SingletonField> Fields(FrameProgram program, FrameType type) => type.Item is SingletonItem { Fields.Count: > 0 } own
        ? own.Fields : [.. FramePrefabs.Parts(program, type).SelectMany(p => FrameFields.Of(program, p.Type))];

    /// <summary>What <c>singleton.field</c> is in generated code, without an index.</summary>
    public static string Field(FrameProgram program, FrameType type, string field) => IsEntity(type)
        ? ComponentField(type, Holders(program, type, field).First(), field) : $"{Row(type)}.{field}";

    /// <summary>What <c>singleton.Component.field</c> is in generated code, without an index.</summary>
    public static string ComponentField(FrameType type, FrameType component, string field) => $"at<{component.Name}>({Row(type)})->{field}";

    /// <summary>What <c>singleton.Component</c> is in generated code: an lvalue reference to the component.</summary>
    public static string Component(FrameType type, FrameType component) => $"(*at<{component.Name}>({Row(type)}))";

    /// <summary>
    /// A singleton named at token <paramref name="k"/>, as generated code, and the last token it stands for: with its
    /// <c>.Component</c> or <c>.field</c> for an entity's component, else the name alone.
    /// </summary>
    public static (string Text, int Last) Access(FrameProgram program, FrameType type, IReadOnlyList<Token> tokens, int k, string label)
    {
        if (!IsEntity(type) || k + 2 >= tokens.Count || !tokens[k + 1].Is("."))
            return (Row(type), k);
        string member = tokens[k + 2].Text;
        if (IsHandle(program, type, member))
            return (Row(type), k);
        if (Part(program, type, member) is { } part)
            return (Component(type, part), k + 2);
        return Holders(program, type, member).Count() == 1 ? (Field(program, type, member), k + 2)
            : throw new XsError(label, tokens[k].Line, Unheld(program, type, member)!);
    }

    /// <summary>Whether <c>P.id</c> is the entity's own: no component of it has a field of that name.</summary>
    private static bool IsHandle(FrameProgram program, FrameType type, string field) => field is "id" or "gen" && !Holders(program, type, field).Any();

    private static string? Unheld(FrameProgram program, FrameType type, string field)
    {
        FrameType[] parts = PartsNamed(program, type, field);
        if (parts.Length == 1)
            return null;
        if (parts.Length > 1)
            return $"{string.Join(" and ", parts.Select(p => p.Name))} of singleton {type.Name} both match {field}";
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
            bool entity = IsEntity(use.Type), hasDot = tokens[use.At + 1].Is(".");
            string name = use.Type.Name;
            string? member = hasDot && use.At + 2 < tokens.Count ? tokens[use.At + 2].Text : null;
            FrameType? part = entity && member is not null ? Part(program, use.Type, member) : null;
            string? badSub = part is not null && use.At + 4 < tokens.Count && tokens[use.At + 3].Is(".") && FrameFields.Of(program, part).All(f => f.Name != tokens[use.At + 4].Text)
                ? $"component {part.Name} of singleton {name} has no field {tokens[use.At + 4].Text}" : null;
            string? unheld = hasDot && entity && member is not null ? Unheld(program, use.Type, member) : null;
            string? problem = badSub ?? unheld ?? (hasDot && !entity && member is not null && Fields(program, use.Type).All(f => f.Name != member) ? $"singleton {name} has no field {member}"
                : entity && (tokens[use.At + 1].Is("=") || hasDot && member is not null && IsHandle(program, use.Type, member) && ReadOnlyWrites.Written(tokens, use.From)) ? $"{name} is the singleton's entity, made once: write its fields, as '{name}.field = …'"
                : entity && function.Commands.Any(c => c.Verb == "Delete" && c.Arguments is [{ } given] && given.From == use.From && given.To == use.At + 1) ? $"singleton {name} is never deleted (§5.4)" : null);
            if (problem is not null)
                program.Problem(function.Module, tokens[use.At].Line, $"{function.Name}: {problem}");
        }
    }
}
