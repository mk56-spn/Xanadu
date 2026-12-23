using System.Collections.Generic;
using System.Linq;
using XSlang;

namespace Xanadu.Slang;

/// <summary>
/// Completion for frame lists (Docs/xslang/frame-lists.md) at one place: the names the analysis says can be written there
/// (<see cref="Names.SpotAt"/>), with the types, functions and keywords that are Slang's own. It is read once for a place;
/// the letters typed there only narrow it (<see cref="At"/>), so the list keeps up with typing while the text is read again.
/// </summary>
public sealed class FrameCompletions
{
    private static readonly string[] ItemWords =
    [
        "using", "public", "component", "tag", "prefab", "singleton", "event", "relation", "struct", "enum", "const", "static", "uniform",
        "pool", "inbox", "outbox", "groupshared", "sound", "string", "scene", "void", "module",
    ];

    private static readonly string[] StatementWords =
        ["if", "else", "for", "while", "do", "switch", "case", "default", "break", "continue", "return", "discard", "let", "var", "const", "static"];

    private static readonly string[] ValueWords = ["true", "false"];
    private static readonly string[] ParameterWords = ["ref", "in", "out", "inout"];

    private static readonly string[] Numbers =
    [
        "float", "float2", "float3", "float4", "uint", "uint2", "uint3", "uint4", "int", "int2", "int3", "int4", "bool", "bool2", "bool3", "bool4",
        "half", "half2", "half3", "half4", "float2x2", "float3x3", "float4x4", "colour",
    ];

    /// <summary>The settings that go before a declaration, and those that go before a loop or a branch.</summary>
    private static readonly string[] ItemSettings =
        ["Threads", "Groups", "Where", "LastFrame", "Blend", "Opaque", "OrderDepth", "Meshlet", "Corners", "Grid", "Scratch", "Default"];

    private static readonly string[] StatementSettings = ["unroll", "loop", "branch", "flatten"];

    /// <summary>One thing offered: how it matches is worked out from its bare name and from how it is written.</summary>
    private readonly record struct Item(Completion Completion, Tier Tier, string Bare, int Order);

    private readonly List<Item> _items = [];
    private readonly Spot _spot;
    private readonly string _before;

    /// <summary>What follows the place on its line: brackets or a semicolon already there aren't written again.</summary>
    private readonly string _after;

    private readonly int _line;

    /// <summary>The column the typed part starts at.</summary>
    public int Start { get; }

    private FrameCompletions(Spot spot, string text, int line, int column, string root)
    {
        (_spot, _line, Start) = (spot, line, column - spot.Typed.Length);
        (_before, _after) = (text[..Start], text[column..].TrimStart());
        if (Takes(Want.Module))
            AddModules(root);
        else if (Takes(Want.Attribute))
            AddSettings();
        else
        {
            for (int k = 0; k < spot.Choices.Count; k++)
                Add(spot.Choices[k], k);
            if (!spot.Member)
                AddWords();
        }
    }

    /// <summary>What can be written at a place of the first text of <paramref name="names"/>; null where nothing can.</summary>
    /// <param name="text">The line's text.</param>
    /// <param name="root">The folder modules are named from.</param>
    public static FrameCompletions? Read(Names names, string text, int line, int column, string root) =>
        names.SpotAt(line, column) is { } spot ? new FrameCompletions(spot, text, line, column, root) : null;

    /// <summary>Whether a caret is still at the place this was read for: in the same word, with the same before it.</summary>
    public bool Holds(string text, int line, int column) => line == _line && column >= Start && column <= text.Length
        && text.StartsWith(_before, StringComparison.Ordinal) && text.AsSpan(Start..column) is var typed
        && (typed.IsEmpty || !char.IsAsciiDigit(typed[0])) && !typed.ContainsAnyExcept(WordLetters);

    private static readonly System.Buffers.SearchValues<char> WordLetters =
        System.Buffers.SearchValues.Create("abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789_");

    /// <summary>
    /// What to list for the letters typed at the place. With none, only what the place asks for: a member after a dot, a prefab to
    /// spawn, an entity where one goes; with <paramref name="all"/> (asked for by its key), everything that can stand there.
    /// </summary>
    public List<Completion>? At(string typed, bool all)
    {
        IEnumerable<Item> items = _items;
        if (typed.Length == 0 && !all && !_spot.Member)
        {
            if (!_spot.Asks || _spot.Expected == Want.Type)
                return null;
            items = items.Where(item => item.Tier == Tier.Fits || (item.Tier == Tier.Expected && !IsNumber(_spot.Type)));
        }

        List<Offer> offers = [.. items.Select(item => new Offer(item.Completion, item.Tier, Matching(item, typed), Order(item, typed)))];
        if (_spot.Member && SlangSwizzles.Of(_spot.Type == "colour" ? "float4" : _spot.Type ?? "") is { } vector)
        {
            offers.AddRange(vector.Members.Select(member => new Offer(member, Tier.Plain, CompletionRanking.Matching(member.Name, typed, 1), Order(member.Name))));
            offers.AddRange(vector.Typed(typed).Select(swizzle => new Offer(swizzle, Tier.Plain, Fit.Prefix)));
        }

        return CompletionRanking.Ranked(typed, offers);
    }

    /// <summary>A vector's components first, x to w, then the longer ones; as colours after as places.</summary>
    private static int Order(string swizzle) => ("rgba".Contains(swizzle[0]) ? 100 : 0) + swizzle.Length * 10 + "xyzwrgba".IndexOf(swizzle[0]);

    /// <summary>What the name at a place is, for a box over it or for a call's parameters: each overload of a function, the engine's names and Slang's own functions too.</summary>
    public static List<Completion> DescribeAt(Names names, string text, int line, int column)
    {
        List<Completion> found = [.. names.OfferedAt(line, column).Select(Described)];
        int end = column;
        while (end < text.Length && (char.IsLetterOrDigit(text[end]) || text[end] == '_'))
            end++;
        if (found.Count == 0 && !text[..column].TrimEnd().EndsWith('.') && !text[..column].Contains("//"))
            found.AddRange(SlangCompletions.Intrinsics.Where(own => own.Name == text[column..end])
                .Select(own => new Completion(own.Name, CompletionKind.Function, own.Detail, Doc: own.Doc)));
        return found;
    }

    /// <summary>A name as it is used: a system with only what its list passes, a component with its fields, a value with its type.</summary>
    private static Completion Described(Offered what)
    {
        (CompletionKind kind, string detail) = what.Kind switch
        {
            OfferKind.Function => (CompletionKind.Function, (what.Passes ?? what.Takes) + Returned(what)),
            OfferKind.Value or OfferKind.Local or OfferKind.Field => (CompletionKind.Variable, what.Type ?? "let"),
            _ => (CompletionKind.Type, what.Takes ?? what.Kind.ToString().ToLowerInvariant()),
        };
        return new Completion(what.Name, kind, detail, Doc: SlangCompletions.DocAbove(what.Text, what.At));
    }

    private static string Returned(Offered what) => what.Type is null or "void" ? "" : " → " + what.Type;

    private bool Takes(Want want) => ((_spot.Expected | _spot.Also) & want) != 0;

    private static bool IsNumber(string? type) => type is not null && Array.IndexOf(Numbers, type) >= 0;

    private static Fit Matching(Item item, string typed)
    {
        Fit bare = CompletionRanking.Matching(item.Bare, typed, 3);
        return item.Completion.Name.StartsWith(typed, StringComparison.OrdinalIgnoreCase) ? Fit.Prefix : bare;
    }

    /// <summary>What is nearer comes first; of two as near, the one spelled as typed (hel: helper before Held).</summary>
    private static int Order(Item item, string typed) => item.Order * 2 + (item.Bare.StartsWith(typed, StringComparison.Ordinal) ? 0 : 1);

    private void Add(Choice choice, int index)
    {
        Offered what = choice.What;
        CompletionKind kind = what.Kind switch
        {
            OfferKind.Function => CompletionKind.Function,
            OfferKind.Field => CompletionKind.Field,
            OfferKind.Case => CompletionKind.EnumValue,
            OfferKind.Value => CompletionKind.Constant,
            OfferKind.Local or OfferKind.Argument => CompletionKind.Variable,
            OfferKind.Alias => CompletionKind.Namespace,
            _ => CompletionKind.Type,
        };
        string detail = what.Kind switch
        {
            OfferKind.Function => what.Takes + Returned(what),
            OfferKind.Component or OfferKind.Event or OfferKind.Relation or OfferKind.Struct => $"{what.Kind.ToString().ToLowerInvariant()} {what.Takes}",
            OfferKind.Alias => "module",
            OfferKind.Case => "value",
            _ => what.Type ?? what.Kind.ToString().ToLowerInvariant(),
        };
        // Any number fits where a number goes: only those at hand are worth putting first.
        bool expected = choice.Expected && (choice.Near <= 1 || !IsNumber(_spot.Type));
        Tier tier = expected ? Tier.Expected : what.Kind == OfferKind.Argument ? Tier.Fits : Tier.Plain;
        string? text = what.Kind == OfferKind.Alias ? null : Written(what, choice.Written);
        // After a dot a type's own come in the order it has them, a module's by what they are.
        int order = !_spot.Member ? choice.Near : choice.Near == 3 ? Rank(what.Kind) : index;
        _items.Add(new Item(new Completion(choice.Written.TrimEnd(' ', ':'), kind, detail, Text: text), tier, what.Name, order));
    }

    /// <summary>Where a module's names of a kind come in its list: what holds and does things before the numbers they are given.</summary>
    private static int Rank(OfferKind kind) => kind switch
    {
        OfferKind.Singleton => 0,
        OfferKind.Prefab => 1,
        OfferKind.Component or OfferKind.Tag or OfferKind.Relation => 2,
        OfferKind.Function => 3,
        OfferKind.Event => 4,
        OfferKind.Value => 6,
        _ => 5,
    };

    /// <summary>What is written in: a call with its brackets, the caret between them when it takes something, and a whole statement's semicolon.</summary>
    private string Written(Offered what, string name)
    {
        bool call = what.Kind == OfferKind.Function;
        string type = !what.Generic ? "" : what.Name is "alloc" or "FrameSlice" ? "<$Row$>" : "<$Part$>";
        if (!call && what.Generic && !_after.StartsWith('<'))
            return $"{name}{type}$END$";
        if (_after.StartsWith('(') || _after.StartsWith('<') || (!call && (what.Takes is null || !_spot.Makes || !IsMade(what.Kind))))
            return name;
        bool empty = (what.Passes ?? what.Takes) == "()";
        // With nothing to fill in, a call that gives nothing is a statement of its own.
        bool whole = empty && call && what.Type is "void" && _after.Length == 0 && Takes(Want.Statement);
        return empty ? $"{name}{type}(){(whole ? ";" : "")}$END$" : $"{name}{type}{Completion.CallText}";
    }

    private static bool IsMade(OfferKind kind) => kind is OfferKind.Component or OfferKind.Event or OfferKind.Relation or OfferKind.Struct;

    /// <summary>What Slang itself has for the place: number types, functions and the words of the grammar.</summary>
    private void AddWords()
    {
        void Words(Want want, string[] words)
        {
            foreach (string word in Takes(want) ? words : [])
                _items.Add(new Item(new Completion(word, CompletionKind.Keyword, "keyword"), Tier.Plain, word, 1));
        }

        Words(Want.Item, ItemWords);
        Words(Want.Statement, StatementWords);
        Words(Want.Value, ValueWords);
        Words(Want.Parameter, ParameterWords);
        if (_spot.Expected == Want.Type)
            _items.Add(new Item(new Completion("const", CompletionKind.Keyword, "keyword"), Tier.Plain, "const", 1));
        foreach (string number in Takes(Want.Type | Want.Value) ? Numbers : [])
        {
            bool expected = _spot.Expected.HasFlag(Want.Type) || number == _spot.Type;
            string? made = _spot.Makes && !_after.StartsWith('(') ? number + Completion.CallText : null;
            _items.Add(new Item(new Completion(number, CompletionKind.Type, "type", Text: made), expected ? Tier.Expected : Tier.Plain, number, _spot.Expected.HasFlag(Want.Type) ? 0 : 1));
        }

        if (Takes(Want.Value))
        {
            string brackets = _after.StartsWith('(') ? "" : Completion.CallText;
            // The common ones, with what they take; then the rest by name, which the ones above hide their doubles in.
            foreach ((string name, string detail, string doc) in SlangCompletions.Intrinsics)
                _items.Add(new Item(new Completion(name, CompletionKind.Function, detail, Doc: doc, Text: name + brackets), Tier.Plain, name, 4));
            foreach (string name in SlangBuiltIns.Functions)
                _items.Add(new Item(new Completion(name, CompletionKind.Function, "Slang's own", Text: name + brackets), Tier.Plain, name, 5));
        }

        foreach (CodeTemplate template in Takes(Want.Statement) ? CodeTemplates.All : [])
        {
            if (template.Scope == TemplateScope.Body)
                _items.Add(new Item(new Completion(template.Name, CompletionKind.Snippet, template.Header, Doc: template.Doc, Text: template.Body), Tier.Snippet, template.Name, 0));
        }
    }

    private void AddSettings()
    {
        foreach (string name in _spot.Also.HasFlag(Want.Item) ? ItemSettings : StatementSettings)
        {
            (string detail, string doc) = name == "Default" ? ("value", "On a uniform: what it is until it is given.") : SlangAttributes.BuiltIns[name];
            string text = detail.Length > 0 && !_after.StartsWith('(') ? name + Completion.CallText : name;
            _items.Add(new Item(new Completion(name, CompletionKind.Attribute, detail, Doc: doc, Text: text), Tier.Expected, name, 0));
        }
    }

    /// <summary>The modules under the path typed so far, each by the rest of its path.</summary>
    private void AddModules(string root)
    {
        foreach (string module in Spine.SpineOutlines.Modules(root))
        {
            if (!module.StartsWith(_spot.Path, StringComparison.Ordinal))
                continue;
            string rest = module[_spot.Path.Length..];
            _items.Add(new Item(new Completion(rest, CompletionKind.Namespace, "module", Text: rest), Tier.Expected, rest[(rest.LastIndexOf('.') + 1)..], rest.Count(c => c == '.')));
        }
    }
}
