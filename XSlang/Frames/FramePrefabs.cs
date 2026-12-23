namespace XSlang.Frames;

/// <summary>A component or tag a prefab gives what it makes, the arguments it is made with, and what its type names.</summary>
/// <param name="Maker">The function that returns the component, when the member calls one: <c>makeText("Reset")</c>.</param>
public sealed record PrefabPart(PrefabMember Member, FrameType Type, string? Maker = null)
{
    /// <summary>As the back end's statements give it: <c>Frozen</c>, <c>Lane(0)</c>, <c>Text(= makeText(…))</c>.</summary>
    internal string Given
    {
        get
        {
            string arguments = string.Join(", ", Member.Arguments ?? []);
            return Maker is not null ? $"{Type.Name}(= {Maker}({arguments}))" : Member.Arguments is null ? Type.Name : $"{Type.Name}({arguments})";
        }
    }
}

/// <summary>A component a system reads through a prefab's name (<c>n.time</c>), and the column it is read from.</summary>
internal sealed record PrefabRead(FrameType Component, string Column);

/// <summary>
/// Prefabs (§5.1): what each makes an entity of, its base's parts first, its own in their place; and the fields a system
/// reads through the name of a prefab it runs over. A prefab is a tag of its own name on what it makes, its bases' too,
/// so <c>Note</c> matches everything made from <c>Note</c> or a prefab built on it. A singleton built as a prefab is one.
/// </summary>
public static class FramePrefabs
{
    /// <summary>The prefab and every prefab it is built on, itself first.</summary>
    public static IReadOnlyList<FrameType> Chain(FrameProgram program, FrameType prefab)
    {
        List<FrameType> chain = [prefab];
        while (Base(program, chain[^1]) is { } next && !chain.Contains(next))
            chain.Add(next);
        return chain;
    }

    /// <summary>How many prefabs <paramref name="item"/> is built on, counting itself: 1 for one with no base. The more, the more exactly its tag names an entity.</summary>
    public static int Depth(FrameProgram program, FrameModule module, Item item) =>
        FrameTypes.Name(item, "") is { } name && program.Type(module, name) is { } type ? Chain(program, type).Count : 1;

    private static FrameType? Base(FrameProgram program, FrameType prefab) =>
        (prefab.Item is PrefabItem p ? p.Base : (prefab.Item as SingletonItem)?.Base) is { } written && program.Type(Module(program, prefab), written) is { Kind: TypeKind.Prefab } found ? found : null;

    private static FrameModule Module(FrameProgram program, FrameType type) => program.ModuleOf(type);

    /// <summary>Everything a prefab makes an entity of, its bases' parts first; one it lists again is its own.</summary>
    public static IReadOnlyList<PrefabPart> Parts(FrameProgram program, FrameType prefab)
    {
        List<PrefabPart> parts = [];
        foreach (FrameType level in Chain(program, prefab).Reverse())
            foreach (PrefabMember member in level.Item is PrefabItem p ? p.Members : ((SingletonItem)level.Item!).Members)
            {
                FrameModule written = Module(program, level);
                FrameType? made = program.Type(written, member.Type) is null ? program.Returned(written, member.Type) : null;
                if ((made ?? program.Type(written, member.Type)) is not { Kind: TypeKind.Component or TypeKind.Tag } type)
                    continue;
                int at = parts.FindIndex(p => p.Type == type);
                var part = new PrefabPart(member with { Arguments = member.Arguments?.Select(a => FrameStrings.InArgument(written, FrameAliases.Blanked(written, a))).ToList() }, type,
                    made is null ? null : member.Type[(member.Type.IndexOf('.') + 1)..]);
                if (at < 0)
                    parts.Add(part);
                else
                    parts[at] = part;
            }

        return parts;
    }

    /// <summary>Each prefab's base and members, and each singleton's built as one.</summary>
    internal static void Check(FrameProgram program)
    {
        foreach (FrameModule module in program.Modules)
            foreach (Item item in module.File.Items)
            {
                if (item is PrefabItem prefab)
                {
                    Check(program, module, item.Line, $"prefab {prefab.Name}", prefab.Base, prefab.Members);
                    Loop(program, module, prefab);
                }
                else if (item is SingletonItem { Fields.Count: 0 } singleton)
                    Check(program, module, item.Line, $"singleton {singleton.Name}", singleton.Base, singleton.Members);
            }
    }

    private static void Loop(FrameProgram program, FrameModule module, PrefabItem prefab)
    {
        if (program.Type(module, prefab.Name) is not { Kind: TypeKind.Prefab } type)
            return;
        IReadOnlyList<FrameType> chain = Chain(program, type);
        if (Base(program, chain[^1]) == type)
            program.Problem(module, prefab.Line, $"prefab {prefab.Name} is built on itself: {string.Join(" : ", chain.Select(c => c.Name).Append(prefab.Name))}");
    }

    private static void Check(FrameProgram program, FrameModule module, int line, string what, string? written, IReadOnlyList<PrefabMember> members)
    {
        if (written is not null && program.Type(module, written)?.Kind != TypeKind.Prefab)
            program.Problem(module, line, $"{what} is built on {written}, which is not a prefab");
        HashSet<string> seen = [];
        foreach (PrefabMember member in members)
        {
            FrameType? type = program.Type(module, member.Type) ?? (member.Arguments is null ? null : program.Returned(module, member.Type));
            TypeKind? kind = type?.Kind;
            if (kind is not (TypeKind.Component or TypeKind.Tag))
                program.Problem(module, member.Line, $"{what} holds components and tags: {member.Type} is neither");
            else if (kind == TypeKind.Tag && member.Arguments is not null)
                program.Problem(module, member.Line, $"{what}: tag {member.Type} holds nothing, write it bare");
            if (!seen.Add(type?.Name ?? member.Type))
                program.Problem(module, member.Line, $"{what} lists {type?.Name ?? member.Type} twice");
        }
    }

    /// <summary>
    /// Each field a system reads through a prefab's name: one of the prefab's components has it, and it is only read. The
    /// name alone stands for nothing.
    /// </summary>
    internal static void Check(FrameProgram program, FrameFunction system)
    {
        IReadOnlyList<Token> tokens = system.Module.File.Tokens;
        foreach (ParamUse use in Named(system))
            foreach (int k in system.Uses(use))
            {
                string name = use.Param.Name!, prefab = use.Param.Type;
                void Problem(string message) => program.Problem(system.Module, tokens[k].Line, $"{system.Name}: {message}");
                if (!tokens[k + 1].Is("."))
                {
                    Problem($"{name} names the fields of what {prefab} makes, not the entity: take an 'Entity e' for that");
                    continue;
                }

                string field = tokens[k + 2].Text;
                FrameType[] holders = [.. Holders(program, use.Type!, field)];
                if (holders.Length == 0)
                    Problem($"no component of {prefab} has a field {field}");
                else if (holders.Length > 1)
                    Problem($"{string.Join(" and ", holders.Select(h => h.Name))} both have a field {field}: take the one meant as a parameter of its own");
                else if (ReadOnlyWrites.Written(tokens, k))
                    Problem($"{name}.{field} is read through {prefab}: to write it, take 'ref {holders[0].Name}' as a parameter");
            }
    }

    /// <summary>The component read at a prefab's name (token <paramref name="k"/>, before its <c>.field</c>), as the column it comes from.</summary>
    internal static string Column(FrameProgram program, FrameFunction system, ParamUse use, int k) =>
        ColumnOf(system, use, Holders(program, use.Type!, system.Module.File.Tokens[k + 2].Text).First());

    /// <summary>The columns a system's prefab parameters add to the ones it names: one for each component it reads a field of.</summary>
    internal static IReadOnlyList<PrefabRead> Reads(FrameProgram program, FrameFunction system)
    {
        List<PrefabRead> reads = [];
        foreach (ParamUse use in Named(system))
            foreach (int k in system.Uses(use))
            {
                FrameType component = Holders(program, use.Type!, system.Module.File.Tokens[k + 2].Text).First();
                var read = new PrefabRead(component, ColumnOf(system, use, component));
                if (Own(system, component) is null && !reads.Contains(read))
                    reads.Add(read);
            }

        return reads;
    }

    private static IEnumerable<ParamUse> Named(FrameFunction system) =>
        system.Shape?.Params.Where(p => p is { Role: ParamRole.MadeFrom, Param.Name: not null }) ?? [];

    /// <summary>The system's own parameter for a component, when it takes one: a field read through the prefab is that one's.</summary>
    private static string? Own(FrameFunction system, FrameType component) =>
        system.Shape!.Params.FirstOrDefault(p => p.Role is ParamRole.Read or ParamRole.Write && p.Type == component)?.Param.Name;

    private static string ColumnOf(FrameFunction system, ParamUse use, FrameType component) => Own(system, component) ?? $"_{use.Param.Name}_{component.Name}";

    private static IEnumerable<FrameType> Holders(FrameProgram program, FrameType prefab, string field) =>
        Parts(program, prefab).Select(p => p.Type).Where(t => FrameFields.Of(program, t).Any(f => f.Name == field));
}
