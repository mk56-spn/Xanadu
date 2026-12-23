using Friflo.Engine.ECS;
using XSlang.Frames;

namespace XSlang;

/// <summary>A type as written (<c>ui.Box</c>, <c>State</c>), and the file it is written in, whose uses say which module's it is.</summary>
internal readonly record struct Typed(string Name, Entity File);

/// <summary>
/// The structs types name: which of the declarations of a type's name it is (through its alias, else the file's own, else a
/// module's the file opens), the type of a value, of a call's result, and a type's members with those of what it is built from.
/// </summary>
internal sealed class TypeBodies(ComponentIndex<Named, string> named, Modules modules)
{
    /// <summary>The bases followed before a prefab that is its own base is given up on.</summary>
    private const int MaxBases = 16;

    /// <summary>A type without its module's alias: <c>Box</c> for <c>ui.Box</c>.</summary>
    internal static string Unaliased(string type) => type[(type.LastIndexOf('.') + 1)..];

    /// <summary>The type of what a word names, as written; null when it isn't known.</summary>
    public static Typed? TypeOf(Entity receiver) => receiver.IsNull ? null : TypeOfDeclared(receiver.GetComponent<Means>().Target);

    /// <summary>The type a declaration gives what it declares; null for one that says none (a <c>let</c>), a function or a type.</summary>
    public static Typed? TypeOfDeclared(Entity declared)
    {
        string? type = declared.HasComponent<TypeName>() ? Aliased(declared, declared.GetComponent<TypeName>().Value)
            : declared.HasComponent<Parsed>() ? declared.GetComponent<Parsed>().Item switch
            {
                PoolItem pool => pool.Options.GetValueOrDefault("type"),
                Declaration item => item.Type,
                UniformItem uniform => uniform.Type,
                SlangItem when !Calls(declared) => Before(declared),
                _ => null,
            }
            : null;
        return type is null ? null : new Typed(type, FileOf(declared));
    }

    /// <summary>
    /// The type of the call before a member's dot: the component <c>get&lt;TableView&gt;(e)</c> or <c>at&lt;TableView&gt;(e)</c>
    /// fetches, what a function of the texts returns, or the struct made. Null for a call of anything else.
    /// </summary>
    public Typed? Called(Entity member)
    {
        Entity at = Analysis.Beside(member, -2);
        if (Text(at) != ")")
            return null;
        for (int depth = 0; !at.IsNull; at = Analysis.Beside(at, -1))
        {
            depth += Text(at) == ")" ? 1 : Text(at) == "(" ? -1 : 0;
            if (depth == 0)
                break;
        }

        Entity before = at.IsNull ? default : Analysis.Beside(at, -1);
        if (Text(before) == ">")
            return Fetched(Analysis.Beside(before, -1));
        if (before.IsNull || !before.HasComponent<Means>())
            return null;
        Entity called = before.GetComponent<Means>().Target;
        Typed? type = Body(called).IsNull ? Returned(called) : new Typed(Text(before)!, FileOf(called));
        // A type that is none of the texts' and none of Slang's numbers (a type parameter, the library's) says nothing.
        return type is { } known && (!Struct(known).IsNull || Number(known.Name)) ? type : null;
    }

    /// <summary>The body of the struct or component a type names; null when the texts have none.</summary>
    public Entity Struct(Typed type) => Body(Item(type));

    /// <summary>The declaration a type names; null when the texts have none.</summary>
    public Entity Item(Typed type)
    {
        string name = Unaliased(type.Name);
        Entities found = named[name];
        if (name.Length < type.Name.Length && Modules.Alias(type.File, type.Name[..^(name.Length + 1)]) is { IsNull: false } alias
            && alias.GetComponent<Parsed>().Item is ImportItem import && modules.Public(import.Module, found) is { IsNull: false } exported)
            return exported;
        Entity best = default;
        int rank = -1;
        foreach (Entity item in found)
        {
            int of = !item.HasComponent<Parsed>() || Body(item).IsNull ? -1 : item.Parent == type.File ? 2 : modules.Sees(type.File, item) ? 1 : 0;
            if (of > rank)
                (best, rank) = (item, of);
        }

        return best;
    }

    /// <summary>
    /// A type's member of that name; of a prefab or a singleton built as one, its own part or a field of the first component of
    /// it that has one, its base's after its own (Docs/xslang/frame-lists.md §5.1).
    /// </summary>
    public Entity MemberOf(Entity body, string name, int depth = 0)
    {
        Entity own = Member(body, name);
        if (body.IsNull || !own.IsNull || depth > MaxBases)
            return own;
        foreach (string type in Parts(body))
        {
            (Entity part, Entity held) = Held(type, body);
            if (Unaliased(type) == name && !part.IsNull)
                return part;
            if (!held.IsNull && MemberOf(held, name, depth + 1) is { IsNull: false } found)
                return found;
        }

        return default;
    }

    /// <summary>All a type has, as <see cref="MemberOf"/> finds them: its own fields and methods, then of a prefab or a singleton built as one each part and what that has.</summary>
    public IEnumerable<Entity> MembersOf(Entity body, int depth = 0)
    {
        if (body.IsNull || depth > MaxBases)
            yield break;
        foreach (Entity child in body.ChildEntities)
        {
            if (child.HasComponent<Named>() && child.HasComponent<Declares>())
                yield return child;
        }

        foreach (string type in Parts(body))
        {
            (Entity part, Entity held) = Held(type, body);
            if (!part.IsNull && part.HasComponent<Declares>())
                yield return part;
            foreach (Entity member in MembersOf(held, depth + 1))
                yield return member;
        }
    }

    /// <summary>What a prefab or a singleton built as one is made of, as written, its base last; none for any other type.</summary>
    private static IEnumerable<string> Parts(Entity body)
    {
        (IReadOnlyList<PrefabMember> members, string? from) = body.Parent.HasComponent<Parsed>() ? body.Parent.GetComponent<Parsed>().Item switch
        {
            PrefabItem prefab => (prefab.Members, prefab.Base),
            SingletonItem singleton => (singleton.Members, singleton.Base),
            _ => ([], null),
        } : ([], null);
        return members.Select(m => m.Type).Append(from).OfType<string>();
    }

    /// <summary>What a part written in a prefab is, and the body it brings: a type's own, or that of what a function returns.</summary>
    private (Entity Part, Entity Held) Held(string type, Entity body)
    {
        var written = new Typed(type, FileOf(body));
        Entity part = Item(written);
        return part.IsNull ? (Callable(written), Returned(Callable(written)) is { } made ? Struct(made) : default) : (part, Body(part));
    }

    /// <summary>What a prefab's part is made with when it is no type: a tag, or a function that returns the component.</summary>
    private Entity Callable(Typed type)
    {
        Entities found = named[Unaliased(type.Name)];
        Entity best = default;
        foreach (Entity item in found)
        {
            if (item.HasComponent<Parsed>() && !item.Tags.Has<Kind.Import>() && (best.IsNull || item.Parent == type.File || (best.Parent != type.File && modules.Sees(type.File, item))))
                best = item;
        }

        return best;
    }

    private static Entity Member(Entity body, string name) =>
        body.IsNull ? default : body.ChildEntities.FirstOrDefault(child => child.HasComponent<Named>() && child.GetComponent<Named>().Value == name);

    /// <summary>What a function returns; null for anything else, and when its type isn't a plain name.</summary>
    internal static Typed? Returned(Entity function) =>
        function.IsNull || !Calls(function) ? null
        : (function.HasComponent<TypeName>() ? Aliased(function, function.GetComponent<TypeName>().Value) : Before(function)) is { } type ? new Typed(type, FileOf(function)) : null;

    private static Typed? Fetched(Entity type)
    {
        if (type.IsNull || !type.Tags.Has<Word.Name>())
            return null;
        Entity open = Analysis.Beside(type, -1);
        while (Text(open) == ".")
            open = Analysis.Beside(open, -2);
        return Text(open) == "<" && Text(Analysis.Beside(open, -1)) is "get" or "at" ? new Typed(Written(type), type.Parent) : null;
    }

    /// <summary>The body of a struct, component or other type declared; null for anything else.</summary>
    internal static Entity Body(Entity declared) =>
        declared.IsNull ? default : declared.ChildEntities.FirstOrDefault(child => child.Tags.Has<Scope.Struct>());

    private static bool Calls(Entity declared) =>
        declared.HasComponent<Declares>() && Text(Analysis.Beside(declared.GetComponent<Declares>().Name, 1)) == "(";

    /// <summary>The type before a declaration's name; null when it isn't a plain word (<c>float4[2]</c>, a generic).</summary>
    private static string? Before(Entity declared) => TypeWord(declared) is { IsNull: false } word ? Written(word) : null;

    /// <summary><paramref name="type"/> with the alias it is written with, when it stands right before the name.</summary>
    private static string Aliased(Entity declared, string type) => TypeWord(declared) is { IsNull: false } word && Text(word) == type ? Written(word) : type;

    private static Entity TypeWord(Entity declared)
    {
        Entity word = declared.HasComponent<Declares>() ? Analysis.Beside(declared.GetComponent<Declares>().Name, -1) : default;
        while (Text(word) == "*")
            word = Analysis.Beside(word, -1);
        return !word.IsNull && word.Tags.Has<Word.Name>() ? word : default;
    }

    private static string Written(Entity type) =>
        Text(Analysis.Beside(type, -1)) == "." && Analysis.Beside(type, -2) is { IsNull: false } alias && alias.Tags.Has<Word.Name>() ? $"{Text(alias)}.{Text(type)}" : Text(type)!;

    internal static Entity FileOf(Entity declared)
    {
        while (!declared.Parent.IsNull && !declared.HasComponent<SourceText>())
            declared = declared.Parent;
        return declared;
    }

    /// <summary>Whether a type is one of Slang's numbers, vectors or matrices.</summary>
    private static bool Number(string type) => type.TrimEnd('1', '2', '3', '4', 'x') is "float" or "int" or "uint" or "bool" or "half" or "double";

    private static string? Text(Entity word) => word.IsNull ? null : word.GetComponent<Lexeme>().Token.Text;
}
