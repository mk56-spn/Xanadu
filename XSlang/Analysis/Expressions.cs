using Friflo.Engine.ECS;

namespace XSlang;

/// <summary>
/// The types of values as a file writes them, for the place being written, where the links the analysis makes stop: what
/// comes before a dot with nothing after it yet, a member of one of the engine's own types, a call of the engine's.
/// </summary>
internal sealed class Expressions(Entity file, Entity[] words, TokenSteps steps, TypeBodies types)
{
    /// <summary>What is before a dot: its type, whether it is many (an array, an entity's events), and the declaration itself when it is named as a type.</summary>
    public readonly record struct Value(Typed? Type, bool Many = false, Entity Itself = default);

    /// <summary>What the expression ending at a word is.</summary>
    public Value At(int end)
    {
        if (end < 0)
            return default;
        if (Is(end, "]"))
        {
            int open = steps.Opening(end);
            Value rows = At(open - 1);
            // One row: of an array, of the slice its type is written over; a vector's component is a number, which has nothing.
            // A pointer's too (Glyph* glyphs).
            return rows.Many || (rows.Type is { } row && !types.Struct(row).IsNull) ? new Value(rows.Type)
                : rows.Type?.Name == "FrameSlice" && Declared(open - 1) is { IsNull: false } slice ? new Value(Over(slice))
                : default;
        }

        if (Is(end, ")"))
            return Called(steps.Opening(end), end);
        if (!words[end].Tags.Has<Word.Name>())
            return default;
        Entity declared = Declared(end);
        if (declared.IsNull)
            return steps.IsDot(end - 1) ? Member(At(end - 2), Text(end)) : new Value(Engine(EngineNames.Named(Text(end))));
        // A part reached through a prefab's name is one there is: Handle.Position is a value, touch.Position the type.
        bool part = steps.IsDot(end - 1) && !(Declared(end - 2) is { IsNull: false } before && before.Tags.Has<Kind.Import>());
        if (declared.Tags.Has<Kind.Singleton>() || !TypeBodies.Body(declared).IsNull)
            return new Value(new Typed(declared.GetComponent<Named>().Value, TypeBodies.FileOf(declared)), Itself: part ? default : declared);
        Typed? type = TypeBodies.TypeOfDeclared(declared);
        if (type is { Name: "T" } && declared.Parent.Tags.Has<Scope.Struct>())
            return default;
        return new Value(type, Many(declared), declared.Tags.HasAny(Tags.Get<Kind.Inbox, Kind.Outbox, Kind.Pool, Kind.List>()) ? declared : default);
    }

    /// <summary>What a call gives: what the function returns, or the component or struct it makes.</summary>
    private Value Called(int open, int close)
    {
        int name = open - 1;
        if (name < 0)
            return default;
        if (Is(name, ">") && steps.Opening(name, "<", ">") is > 0 and var angle)
        {
            // get<Health>(e) and at<Health>(e) give what is in their angles; frameArena.alloc<Row>(n) rows of it.
            return Text(angle - 1) is "get" or "at" ? new Value(new Typed(Join(angle + 1, name), file))
                : Text(angle - 1) == "alloc" ? new Value(new Typed("FrameSlice", file)) : default;
        }

        if (!words[name].Tags.Has<Word.Name>())
            return At(close - 1);
        Entity declared = Declared(name);
        if (declared.IsNull)
            return steps.IsDot(name - 1) ? Member(At(name - 2), Text(name)) : new Value(Engine(EngineNames.Named(Text(name))) ?? new Typed(Text(name), file));
        return new Value(TypeBodies.Body(declared).IsNull ? TypeBodies.Returned(declared) : new Typed(Written(name), file));
    }

    /// <summary>A member of a value: of a type the texts declare, else of one of the engine's or a vector.</summary>
    private Value Member(Value of, string name)
    {
        if (PoolOf(of.Itself) is { } pool)
            return pool is "BufferPool" or "ListPool" && name is "slot" or "data" ? new Value(of.Type, Many: true) : new Value(Engine(EngineNames.Members(pool).Where(member => member.Name == name)));
        if (of.Type is not { } type)
            return default;
        if (types.MemberOf(types.Struct(type), name) is { IsNull: false } declared)
            return new Value(TypeBodies.TypeOfDeclared(declared), Many(declared));
        return EngineNames.Members(type.Name).Any() ? new Value(Engine(EngineNames.Members(type.Name).Where(member => member.Name == name)))
            : new Value(Swizzled(type, name));
    }

    /// <summary>What a pool's name has, as <see cref="EngineNames"/> calls it; null for anything else.</summary>
    public static string? PoolOf(Entity declared) => declared.IsNull || !declared.HasComponent<Parsed>() || declared.GetComponent<Parsed>().Item is not PoolItem pool ? null
        : pool.Kind == PoolKind.Surface ? "SurfacePool" : pool.Kind == PoolKind.List ? "ListPool" : "BufferPool";

    /// <summary>The type of some of a vector's components: <c>float2</c> for <c>xy</c>.</summary>
    private static Typed? Swizzled(Typed vector, string name)
    {
        string type = vector.Name == "colour" ? "float4" : vector.Name;
        return type.Length > 1 && type[^1] is >= '2' and <= '4' && name.Length <= 4 && name.All(c => "xyzwrgba".Contains(c))
            ? new Typed(name.Length == 1 ? type[..^1] : $"{type[..^1]}{name.Length}", vector.File) : null;
    }

    private Typed? Engine(IEnumerable<Offered> found) =>
        found.FirstOrDefault(offered => offered.Type is not (null or "T" or "void")) is { Type: { } type } ? new Typed(type.TrimEnd('*').Split('<')[0], file) : null;

    /// <summary>What a word is linked to, or declares.</summary>
    public Entity Declared(int word) => word < 0 || word >= words.Length ? default
        : words[word].HasComponent<Means>() ? words[word].GetComponent<Means>().Target
        : words[word].GetIncomingLinks<Declares>() is { Count: > 0 } own ? own[0].Entity : default;

    /// <summary>Whether a declaration is of many: <c>Press[] presses</c>, <c>uint counts[4]</c>.</summary>
    public static bool Many(Entity declared) => declared.HasComponent<Declares>() && declared.GetComponent<Declares>().Name is var name
        && (Is(Analysis.Beside(name, -1), "]") && Is(Analysis.Beside(name, -2), "[") || Is(Analysis.Beside(name, 1), "["));

    /// <summary>What a declaration's type is written over: <c>Row</c> in <c>FrameSlice&lt;Row&gt; rows</c>.</summary>
    private static Typed? Over(Entity declared)
    {
        Entity shut = Analysis.Beside(declared.GetComponent<Declares>().Name, -1);
        if (!Is(shut, ">"))
            return null;
        string type = "";
        for (Entity at = Analysis.Beside(shut, -1); !at.IsNull && !Is(at, "<"); at = Analysis.Beside(at, -1))
            type = at.GetComponent<Lexeme>().Token.Text + type;
        return new Typed(type, TypeBodies.FileOf(declared));
    }

    /// <summary>A name with the module's alias before it: <c>touch.Shape</c>.</summary>
    private string Written(int name) => steps.IsDot(name - 1) && words[name - 2].Tags.Has<Word.Name>() ? $"{Text(name - 2)}.{Text(name)}" : Text(name);

    private string Join(int from, int to) => string.Concat(Enumerable.Range(from, Math.Max(0, to - from)).Select(Text));

    public string Text(int word) => words[word].GetComponent<Lexeme>().Token.Text;

    private bool Is(int word, string text) => word >= 0 && word < words.Length && Is(words[word], text);

    private static bool Is(Entity word, string text) => !word.IsNull && word.GetComponent<Lexeme>().Token.Is(text);
}
