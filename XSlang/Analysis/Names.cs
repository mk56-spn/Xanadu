using Friflo.Engine.ECS;

namespace XSlang;

/// <summary>A place in one of the texts read: which text, and its line and column (both from 0).</summary>
public readonly record struct Place(int File, int Line, int Column);

/// <summary>A declaration's name and every place of it: where it is declared first, then each use in order.</summary>
public sealed record Symbol(string Name, Place Declaration, IReadOnlyList<Place> Uses)
{
    /// <summary>The declaration and the uses, in order.</summary>
    public IEnumerable<Place> Places => Uses.Prepend(Declaration);
}

/// <summary>A declaration that does nothing, for an editor to fade: where its name is, how long, and why.</summary>
public readonly record struct Unused(Place At, int Length, string Reason);

/// <summary>
/// What a set of texts' names mean, for an editor: the analysis read once (<see cref="Analysis"/>), then asked about
/// many places. Every answer is a link the analysis made: a use's <see cref="Means"/>, a declaration's
/// <see cref="Declares"/>, a fade tag.
/// </summary>
public sealed class Names
{
    public const string NeverUsed = "never used";
    public const string NeverGiven = "never given a value, so it is always 0";
    public const string NeverRead = "given values that nothing reads";

    private readonly Entity[] _files;
    private readonly int[][] _lineStarts;
    private readonly Entity[][] _words;

    private Names(Analysis analysis)
    {
        _files = [.. analysis.Files];
        _lineStarts = [.. _files.Select(file => LineStarts(file.GetComponent<SourceText>().Value))];
        _words = [.. _files.Select(Analysis.Words)];
    }

    /// <summary>These texts read together (a stack's files, or one file), each by its place in the list.</summary>
    public static Names Of(IEnumerable<string> texts) => new(Analysis.Of(texts.Select((text, k) => ($"{k}", text))));

    /// <summary>The name at a place (the caret inside it or just past it); null when there is none.</summary>
    public string? NameAt(int file, int line, int column) => WordAt(file, line, column) is { IsNull: false } word ? Text(word) : null;

    /// <summary>What the name at a place means, with all its places; null when there is no name there or the texts don't declare it.</summary>
    public Symbol? SymbolAt(int file, int line, int column) =>
        WordAt(file, line, column) is { IsNull: false } word && Meant(word) is { IsNull: false } declared ? SymbolOf(declared) : null;

    /// <summary>
    /// Every place of a name none of the texts declares (the library's, the host's), as named the same way (bare, or after
    /// a dot); empty when the name there is declared or there is none.
    /// </summary>
    public IReadOnlyList<Place> Undeclared(int file, int line, int column)
    {
        if (WordAt(file, line, column) is not { IsNull: false } word || !Meant(word).IsNull)
            return [];
        string name = Text(word);
        bool member = word.Tags.Has<Word.Member>();
        return [.. _words.SelectMany(words => words).Where(other => other.Tags.Has<Word.Name>() && !other.Tags.Has<Word.Keyword>() && Text(other) == name
            && other.Tags.Has<Word.Member>() == member && Meant(other).IsNull).Select(PlaceOf)];
    }

    /// <summary>What does nothing in one of the texts, and why.</summary>
    public IEnumerable<Unused> Unused(int file) => Declarations(file).Select(declared => (declared, Reason(declared.Tags)))
        .Where(found => found.Item2 is not null)
        .Select(found => new Unused(PlaceOf(found.declared.GetComponent<Declares>().Name), Text(found.declared.GetComponent<Declares>().Name).Length, found.Item2!));

    /// <summary>
    /// Every place in one of the texts that names a value the texts declare, at any scope: at their top level (a uniform, a
    /// constant, a list…), a local, a parameter, a domain's name, an enum's case; declarations included.
    /// </summary>
    public IEnumerable<Place> VariablePlaces(int file) => Places(file, declared => declared.HasComponent<Parsed>()
        ? IsValue(declared)
        : declared.Tags.HasAny(Tags.Get<Kind.Local, Kind.Parameter, Kind.Domain, Kind.Case>()));

    /// <summary>Every place in one of the texts that names a field of one of their structs, declarations included.</summary>
    public IEnumerable<Place> FieldPlaces(int file) => Places(file, declared => declared.Tags.Has<Kind.Field>());

    /// <summary>Each word of one of the texts that has a role (Paint), with its text.</summary>
    public IEnumerable<(Place At, string Text, WordRole Role)> Roles(int file) =>
        _words[file].Where(word => word.HasComponent<Role>()).Select(word => (PlaceOf(word), Text(word), word.GetComponent<Role>().Value));

    /// <summary>The names of the values the texts declare at their top level.</summary>
    public IEnumerable<string> Globals => TopLevel.Where(IsValue).Select(item => item.GetComponent<Named>().Value);

    /// <summary>The names of the types the texts declare: structs, enums, interfaces, typedefs, components, tags.</summary>
    public IEnumerable<string> Types => TopLevel.Where(IsType).Select(item => item.GetComponent<Named>().Value);

    private IEnumerable<Entity> TopLevel => _files.SelectMany(Analysis.Items).Where(item => item.HasComponent<Named>() && item.HasComponent<Declares>());

    private IEnumerable<Place> Places(int file, Func<Entity, bool> meaning) => _words[file]
        .Where(word => Meant(word) is { IsNull: false } declared && declared.HasComponent<Declares>() && meaning(declared))
        .Select(PlaceOf);

    /// <summary>The declarations whose names are in one of the texts.</summary>
    private IEnumerable<Entity> Declarations(int file) => _words[file]
        .Where(word => word.Tags.Has<Word.Name>())
        .SelectMany(word => word.GetIncomingLinks<Declares>().Select(link => link.Entity));

    private static string? Reason(Tags tags) => tags.Has<Fade.NeverUsed>() ? NeverUsed
        : tags.Has<Fade.NeverGiven>() ? NeverGiven
        : tags.Has<Fade.NeverRead>() ? NeverRead
        : null;

    private static bool IsType(Entity item) => item.Tags.HasAny(Tags.Get<Kind.Component, Kind.Event, Kind.Relation, Kind.Tag, Kind.Prefab>())
        || (item.Tags.Has<Kind.Slang>() && item.GetComponent<Declares>().Name is { IsNull: false } name
            && Analysis.Beside(name, -1) is { IsNull: false } before && before.GetComponent<Lexeme>().Token.Text is "struct" or "enum" or "interface")
        || (item.Tags.Has<Kind.Slang>() && item.GetComponent<Parsed>().Item.At.Start is var start
            && Analysis.Words(item.Parent).FirstOrDefault(word => word.GetComponent<Lexeme>().Token.Start == start) is { IsNull: false } first
            && first.GetComponent<Lexeme>().Token.Text is "typedef" or "typealias");

    /// <summary>Whether a top-level item is a value: not a function, a type, a system or a use.</summary>
    private static bool IsValue(Entity item) =>
        !item.Tags.HasAny(Tags.Get<Kind.System, Kind.Use, Kind.Component, Kind.Event, Kind.Relation, Kind.Tag>()) && !IsType(item)
        && !(item.Tags.Has<Kind.Slang>() && Analysis.Beside(item.GetComponent<Declares>().Name, 1) is { IsNull: false } next
             && next.GetComponent<Lexeme>().Token.Is("("));

    private Symbol SymbolOf(Entity declared) => new(
        Text(declared.GetComponent<Declares>().Name),
        PlaceOf(declared.GetComponent<Declares>().Name),
        [.. declared.GetIncomingLinks<Means>().Select(link => link.Entity).OrderBy(use => use.Id).Select(PlaceOf)]);

    /// <summary>What a word means: the declaration it is the name of, or the one it names; null (<c>IsNull</c>) for neither (a library system's use isn't a declaration).</summary>
    private static Entity Meant(Entity word)
    {
        Entity meant = word.GetIncomingLinks<Declares>() is { Count: > 0 } declares ? declares[0].Entity
            : word.HasComponent<Means>() ? word.GetComponent<Means>().Target
            : default;
        return meant.IsNull || meant.Tags.Has<Kind.Use>() ? default : meant;
    }

    private Entity WordAt(int file, int line, int column)
    {
        if (file < 0 || file >= _files.Length || line < 0 || line >= _lineStarts[file].Length)
            return default;
        int at = _lineStarts[file][line] + column;
        foreach (Entity word in _words[file])
        {
            Token token = word.GetComponent<Lexeme>().Token;
            if (token.Start > at)
                break;
            if (word.Tags.Has<Word.Name>() && at <= token.End)
                return word;
        }

        return default;
    }

    private Place PlaceOf(Entity word)
    {
        int file = Array.IndexOf(_files, word.Parent);
        int start = word.GetComponent<Lexeme>().Token.Start;
        int line = Array.BinarySearch(_lineStarts[file], start);
        line = line < 0 ? ~line - 1 : line;
        return new Place(file, line, start - _lineStarts[file][line]);
    }

    private static string Text(Entity word) => word.GetComponent<Lexeme>().Token.Text;

    private static int[] LineStarts(string text)
    {
        List<int> starts = [0];
        for (int i = 0; i < text.Length; i++)
        {
            if (text[i] == '\n')
                starts.Add(i + 1);
        }

        return [.. starts];
    }
}
