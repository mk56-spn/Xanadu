using Friflo.Engine.ECS;

namespace XSlang;

/// <summary>What a place in the code takes, for what an editor offers there. A name may be several of them.</summary>
[Flags]
public enum Want
{
    None = 0,

    /// <summary>A value: a variable, a constant, a call, something made.</summary>
    Value = 1,

    /// <summary>The type of a field, a parameter or a variable.</summary>
    Type = 1 << 1,

    /// <summary>What an entity is made of: a component, a tag, a relation.</summary>
    Part = 1 << 2,
    Prefab = 1 << 3,
    Event = 1 << 4,
    Tag = 1 << 5,

    /// <summary>A module's path, after <c>using</c>.</summary>
    Module = 1 << 6,

    /// <summary>An attribute's name, after its <c>[</c>.</summary>
    Attribute = 1 << 7,

    /// <summary>One of a few words that are no names: how a look blends, a pool's settings.</summary>
    Word = 1 << 8,

    /// <summary>The start of a statement in a function.</summary>
    Statement = 1 << 9,

    /// <summary>The start of a declaration at a file's top level.</summary>
    Item = 1 << 10,

    /// <summary>The start of a parameter: <c>ref</c>, <c>in</c> or <c>out</c> may come before its type.</summary>
    Parameter = 1 << 11,
}

/// <summary>What an offered name is.</summary>
public enum OfferKind { Component, Tag, Prefab, Singleton, Event, Relation, Struct, Enum, Case, Field, Function, Value, Local, Alias, Argument }

/// <summary>A declared name as an editor offers and describes it.</summary>
/// <param name="Type">A value's type or what a function returns, as written (<c>ui.Box</c>); null for a type.</param>
/// <param name="Takes">What goes in its brackets, with them (<c>(float2 at, float radius)</c>): a function's parameters, a component's fields; null for what takes none.</param>
/// <param name="Text">The text it is declared in, and at <paramref name="At"/> where its name is: its comment is on the lines above.</param>
public sealed record Offered(string Name, OfferKind Kind, string? Type, string? Takes, string Text, int At)
{
    /// <summary>Whether a function runs over entities, events or threads: only a list calls it, with empty brackets.</summary>
    public bool Runs { get; init; }

    /// <summary>What the list that calls it passes: none, or the values after a <c>[Threads]</c> system's own number.</summary>
    public string? Passes { get; init; }

    /// <summary>Whether a function is a look or geometry, which no code calls.</summary>
    public bool Draws { get; init; }

    /// <summary>Whether a <c>&lt;type&gt;</c> comes before its brackets: <c>has&lt;Health&gt;(e)</c>.</summary>
    public bool Generic { get; init; }
}

/// <summary>A name offered at a place.</summary>
/// <param name="Written">How it is written there: <c>physics.Velocity</c> through its module's alias, <c>Kind.Meter</c> for an enum's case.</param>
/// <param name="Expected">Whether it is just what the place takes.</param>
/// <param name="Near">How near it is declared: 0 in the function, 1 in the file, 2 by the engine or in a module it opens, 3 in a module it names.</param>
public readonly record struct Choice(Offered What, string Written, bool Expected, int Near);

/// <summary>What may be written at a place.</summary>
/// <param name="Start">Where the word being typed starts, as an offset in the text; the place itself when none is.</param>
/// <param name="Expected">What the place takes; <paramref name="Also"/> is what it takes besides.</param>
/// <param name="Type">The type of the value that goes there, when it is known: <c>float3</c>, <c>touch.Shape</c>.</param>
/// <param name="Path">What is before a dot in a module's path: <c>engine.</c> in <c>using engine.text;</c>.</param>
/// <param name="Member">Whether a dot is right before: only what is offered here can follow.</param>
/// <param name="Makes">Whether a component written here is one being made, so its fields' values follow in brackets.</param>
/// <param name="Asks">Whether the place asks for something before a letter is typed: after a dot, a <c>(</c>, an <c>=</c>.</param>
public sealed record Spot(int Start, string Typed, Want Expected, Want Also, string? Type, string Path, bool Member, bool Makes, bool Asks, IReadOnlyList<Choice> Choices);

/// <summary>Reads a declaration as what an editor says of it (<see cref="Offered"/>).</summary>
internal static class Offering
{
    /// <summary>The parameter types that make a function one that draws.</summary>
    private static readonly string[] Drawn = ["Pixel", "Meshlet", "Corner", "GridPoint"];

    /// <summary>The engine's method over a type: a struct's methods are read without theirs.</summary>
    private const string Allocate = "alloc";

    public static Offered Of(Entity declared)
    {
        Entity name = declared.GetComponent<Declares>().Name;
        Token token = name.GetComponent<Lexeme>().Token;
        string text = TypeBodies.FileOf(declared).GetComponent<SourceText>().Value;
        OfferKind kind = KindOf(declared, name);
        Offered offered = new(token.Text, kind, null, null, text, token.Start);
        switch (kind)
        {
            case OfferKind.Function:
                List<Entity> inside = Brackets(name);
                string? takes = inside.Count == 0 ? null : Flat(text[inside[0].GetComponent<Lexeme>().Token.Start..inside[^1].GetComponent<Lexeme>().Token.End]);
                int own = Numbered(name);
                // A helper may take components too; only a system's name starts with a capital (frame-lists.md §2).
                bool runs = char.IsUpper(token.Text[0]) && (own > 0 || inside.Any(OverMany));
                return offered with
                {
                    Type = Written(name, text),
                    Takes = takes,
                    Generic = token.Text == Allocate || Is(Analysis.Beside(name, 1), "<"),
                    Draws = inside.Any(word => Array.IndexOf(Drawn, word.GetComponent<Lexeme>().Token.Text) >= 0),
                    Runs = runs,
                    Passes = !runs ? null : own == 0 ? "()" : $"({string.Join(", ", Parameter.Of(takes).Skip(own).Select(passed => $"{passed.Type} {passed.Name}"))})",
                };
            case OfferKind.Component or OfferKind.Event or OfferKind.Relation or OfferKind.Struct:
                return offered with { Takes = Fields(TypeBodies.Body(declared)) };
            case OfferKind.Prefab or OfferKind.Tag or OfferKind.Enum or OfferKind.Alias or OfferKind.Singleton or OfferKind.Case:
                return offered;
            default:
                return offered with { Type = Written(name, text) };
        }
    }

    private static OfferKind KindOf(Entity declared, Entity name)
    {
        Tags tags = declared.Tags;
        return tags.Has<Kind.Component>() ? OfferKind.Component
            : tags.HasAny(Tags.Get<Kind.Tag, Kind.Placed>()) ? OfferKind.Tag
            : tags.Has<Kind.Prefab>() ? OfferKind.Prefab
            : tags.Has<Kind.Singleton>() ? OfferKind.Singleton
            : tags.Has<Kind.Event>() ? OfferKind.Event
            : tags.Has<Kind.Relation>() ? OfferKind.Relation
            : tags.Has<Kind.Import>() ? OfferKind.Alias
            : tags.Has<Kind.Case>() ? OfferKind.Case
            : tags.Has<Kind.Field>() ? OfferKind.Field
            : tags.HasAny(Tags.Get<Kind.Local, Kind.Parameter, Kind.Domain>()) ? OfferKind.Local
            : Analysis.Beside(name, -1) is { IsNull: false } before && before.GetComponent<Lexeme>().Token.Text is "struct" or "interface" ? OfferKind.Struct
            : Is(Analysis.Beside(name, -1), "enum") ? OfferKind.Enum
            : tags.Has<Kind.Function>() || Is(Past(name), "(") ? OfferKind.Function
            : OfferKind.Value;
    }

    /// <summary>The word after a name, and after its <c>&lt;…&gt;</c>.</summary>
    private static Entity Past(Entity name)
    {
        Entity at = Analysis.Beside(name, 1);
        if (!Is(at, "<"))
            return at;
        for (int depth = 0; !at.IsNull; at = Analysis.Beside(at, 1))
        {
            depth += Is(at, "<") ? 1 : Is(at, ">") ? -1 : 0;
            if (depth == 0)
                return Analysis.Beside(at, 1);
        }

        return at;
    }

    /// <summary>The words of a function's brackets, with them; none when they never close.</summary>
    private static List<Entity> Brackets(Entity name)
    {
        List<Entity> inside = [];
        int depth = 0;
        for (Entity at = Past(name); !at.IsNull; at = Analysis.Beside(at, 1))
        {
            inside.Add(at);
            depth += Is(at, "(") ? 1 : Is(at, ")") ? -1 : 0;
            if (depth == 0)
                return inside;
        }

        return [];
    }

    /// <summary>Whether a parameter's word names what a system runs over: a component, a tag, a prefab, an event, a relation.</summary>
    private static bool OverMany(Entity word) => ChangeEvents.KindOf(word.GetComponent<Lexeme>().Token.Text) is not null
        || (word.HasComponent<Means>() && word.GetComponent<Means>().Target.Tags.HasAny(
            Tags.Get<Kind.Component, Kind.Tag, Kind.Prefab, Kind.Event, Kind.Relation>()));

    /// <summary>A type's fields as its constructor takes them.</summary>
    private static string Fields(Entity body) => body.IsNull ? "()"
        : $"({string.Join(", ", body.ChildEntities.Where(child => child.Tags.Has<Kind.Field>()).Select(field => $"{Written(field.GetComponent<Declares>().Name, TypeBodies.FileOf(field).GetComponent<SourceText>().Value)} {field.GetComponent<Named>().Value}"))})";

    /// <summary>The type written before a name (<c>float4</c>, <c>ui.Box</c>, <c>FrameSlice&lt;Row&gt;</c>), its array size after the name included; null for none (<c>let</c>).</summary>
    private static string? Written(Entity name, string text)
    {
        Entity last = Analysis.Beside(name, -1), first = default;
        // A name after another in one statement has the first one's type: float a, b;
        while (Is(last, ",") && Analysis.Beside(last, -1) is { IsNull: false } earlier && earlier.Tags.Has<Word.Name>())
            last = Analysis.Beside(earlier, -1);
        for (Entity at = last; !at.IsNull; at = Analysis.Beside(at, -1))
        {
            Token token = at.GetComponent<Lexeme>().Token;
            if (token.Text is "public" or "const" or "static" or "in" or "ref" or "out" or "inout" or "uniform" or "inbox" or "outbox" or "let" or "var" or "return")
                break;
            bool joins = token.Text is "." or "<" or ">" or "*" or "[" or "]" || token.Kind == TokenKind.Number;
            if (!joins && !token.IsWord || (token.IsWord && !first.IsNull && first.GetComponent<Lexeme>().Token is { IsWord: true }))
                break;
            // An attribute's bracket before the type isn't its.
            if (token.Is("]") && !first.IsNull)
                break;
            first = at;
        }

        if (first.IsNull)
            return null;
        string type = Flat(text[first.GetComponent<Lexeme>().Token.Start..last.GetComponent<Lexeme>().Token.End]);
        return Is(Analysis.Beside(name, 1), "[") ? type + "[]" : type;
    }

    /// <summary>How many of a function's parameters are its thread's own numbers: one with <c>[Threads(…)]</c>, two with <c>[Groups(…)]</c>, else none.</summary>
    private static int Numbered(Entity name)
    {
        for (Entity at = Analysis.Beside(name, -1); !at.IsNull && !(at.GetComponent<Lexeme>().Token.Text is ";" or "{" or "}"); at = Analysis.Beside(at, -1))
        {
            if (at.GetComponent<Lexeme>().Token.Text is "Threads" or "Groups" && Is(Analysis.Beside(at, -1), "["))
                return Is(at, "Threads") ? 1 : 2;
        }

        return 0;
    }

    private static string Flat(string text) => string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    private static bool Is(Entity word, string text) => !word.IsNull && word.GetComponent<Lexeme>().Token.Is(text);
}
