using Friflo.Engine.ECS;
using Friflo.Engine.ECS.Systems;

namespace XSlang;

/// <summary>
/// Bodies: each file's scopes, as entities in the tree (a system, a function from its parameters, a struct's body, a
/// loop from its header, any other block), each under the scope it is written in (one at the top under its item); every
/// name word linked to the
/// innermost scope round it (<see cref="Inside"/>). Words at a file's top level are inside none.
/// </summary>
internal sealed class ReadScopes : QuerySystem<SourceText, Label>
{
    private static readonly string[] Statements = ["for", "while", "if", "switch"];
    private static readonly string[] Types = ["struct", "component", "event", "relation", "prefab", "singleton", "extension", "interface", "enum"];

    protected override void OnUpdate()
    {
        foreach (Entity file in Analysis.Each(Query))
        {
            Entity[] words = Analysis.Words(file);
            Token[] tokens = [.. words.Select(word => word.GetComponent<Lexeme>().Token)];
            List<(Reach Reach, Tags Kind)> found = [];
            List<Span> blanks = [];
            foreach (Entity item in Analysis.Items(file))
            {
                Item parsed = item.GetComponent<Parsed>().Item;
                if (parsed is SystemItem system)
                    found.Add((new Reach(system.At.Start, system.Body.Start - 1, system.At.End), Tags.Get<Scope.System>()));
                else if (parsed is BlankItem blank)
                    blanks.Add(blank.At);
            }

            bool IsBlank(Token token) => blanks.Any(span => token.Start >= span.Start && token.End <= span.End);
            var open = new Stack<int>();
            for (int k = 0; k < tokens.Length; k++)
            {
                if (tokens[k].Is("{"))
                    open.Push(k);
                else if (tokens[k].Is("}") && open.Count > 0)
                {
                    int opened = open.Pop();
                    if (!IsBlank(tokens[opened]))
                        found.Add(Block(tokens, opened, k));
                }
                else if (tokens[k].Is("for") && Header(tokens, k + 1) is var (from, to) && !(to + 1 < tokens.Length && tokens[to + 1].Is("{")))
                    found.Add((new Reach(tokens[from].Start, tokens[to].End, tokens[Statement(tokens, to + 1)].End), Tags.Get<Scope.Block>()));
            }

            Nest(file, words, found);
        }
    }

    /// <summary>A block from <paramref name="open"/> to <paramref name="close"/>: a function's or a loop's from its header, a struct's body, or a plain block.</summary>
    private static (Reach, Tags) Block(Token[] tokens, int open, int close)
    {
        int before = open - 1;
        // Past a return's semantic: float4 main() : SV_Target {
        if (before >= 2 && tokens[before].IsWord && tokens[before - 1].Is(":") && tokens[before - 2].Is(")"))
            before -= 2;
        if (before >= 0 && tokens[before].Is(")") && Opening(tokens, before) is { } paren && Named(tokens, paren) is { } name)
        {
            Tags kind = Array.IndexOf(Statements, tokens[name].Text) >= 0 ? Tags.Get<Scope.Block>() : Tags.Get<Scope.Function>();
            return (new Reach(tokens[paren].Start, tokens[open].Start, tokens[close].End), kind);
        }

        for (int k = open - 1; k >= 0 && !tokens[k].Is(";") && !tokens[k].Is("{") && !tokens[k].Is("}"); k--)
        {
            // `each event h of Hit {` and `each relation r of Buff {` open a system's body, not a type's.
            if (tokens[k].IsWord && Array.IndexOf(Types, tokens[k].Text) >= 0 && !(k > 0 && tokens[k - 1].Is("each")))
                return (new Reach(tokens[open].Start, tokens[open].Start, tokens[close].End), Tags.Get<Scope.Struct>());
        }

        if (open >= 3 && tokens[open - 1].IsWord && tokens[open - 2].Is("fragment") && tokens[open - 3].Is("each"))
            return (new Reach(tokens[open - 1].Start, tokens[open].Start, tokens[close].End), Tags.Get<Scope.Block>());
        if (open >= 4 && tokens[open - 1].IsWord && tokens[open - 2].IsWord && tokens[open - 3].Is("fragment") && tokens[open - 4].Is("each"))
            return (new Reach(tokens[open - 2].Start, tokens[open].Start, tokens[close].End), Tags.Get<Scope.Block>());

        return (new Reach(tokens[open].Start, tokens[open].Start, tokens[close].End), Tags.Get<Scope.Block>());
    }

    /// <summary>The word naming what the <c>(</c> at <paramref name="paren"/> opens, past a generic's <c>&lt;…&gt;</c> (<c>paint&lt;M : IShape&gt;(</c>); null for none.</summary>
    private static int? Named(Token[] tokens, int paren)
    {
        int k = paren - 1;
        if (k > 0 && tokens[k].Is(">"))
        {
            for (int depth = 0; k >= 0; k--)
            {
                depth += tokens[k].Is(">") ? 1 : tokens[k].Is("<") ? -1 : 0;
                if (depth == 0)
                    break;
                if (tokens[k].Is(";") || tokens[k].Is("{") || tokens[k].Is("}"))
                    return null;
            }

            k--;
        }

        return k >= 0 && tokens[k].IsWord ? k : null;
    }

    /// <summary>The <c>(</c> that the <c>)</c> at <paramref name="close"/> closes; null when none does.</summary>
    private static int? Opening(Token[] tokens, int close)
    {
        int depth = 0;
        for (int k = close; k >= 0; k--)
        {
            depth += tokens[k].Is(")") ? 1 : tokens[k].Is("(") ? -1 : 0;
            if (depth == 0)
                return k;
        }

        return null;
    }

    /// <summary>A header in brackets starting at <paramref name="from"/>: its <c>(</c> and its <c>)</c>; null when none starts there or it never closes.</summary>
    private static (int From, int To)? Header(Token[] tokens, int from)
    {
        if (from >= tokens.Length || !tokens[from].Is("("))
            return null;
        int depth = 0;
        for (int k = from; k < tokens.Length; k++)
        {
            depth += tokens[k].Is("(") ? 1 : tokens[k].Is(")") ? -1 : 0;
            if (depth == 0)
                return (from, k);
        }

        return null;
    }

    /// <summary>The <c>;</c> ending the one statement from <paramref name="from"/> (a loop's body without braces).</summary>
    private static int Statement(Token[] tokens, int from)
    {
        int depth = 0;
        for (int k = from; k < tokens.Length; k++)
        {
            depth += tokens[k].Is("(") || tokens[k].Is("{") ? 1 : tokens[k].Is(")") || tokens[k].Is("}") ? -1 : 0;
            if (depth == 0 && (tokens[k].Is(";") || tokens[k].Is("}")))
                return k;
        }

        return tokens.Length - 1;
    }

    /// <summary>The scopes as entities, each under the innermost one round it (or the file); each name word linked to its innermost.</summary>
    private void Nest(Entity file, Entity[] words, List<(Reach Reach, Tags Kind)> found)
    {
        Entity[] items = Analysis.Items(file);
        var open = new Stack<(Entity Scope, int End)>();
        int w = 0, itemIdx = 0;
        foreach (var (reach, kind) in found.OrderBy(scope => scope.Reach.Start).ThenByDescending(scope => scope.Reach.End))
        {
            w = Link(words, w, reach.Start, open);
            Entity scope = Query.Store.CreateEntity(reach);
            scope.AddTags(kind);
            (open.Count > 0 ? open.Peek().Scope : ItemAt(file, items, ref itemIdx, reach.Start)).AddChild(scope);
            open.Push((scope, reach.End));
        }

        Link(words, w, int.MaxValue, open);
    }

    /// <summary>The item of the file round an offset; the file itself when none is.</summary>
    private static Entity ItemAt(Entity file, Entity[] items, ref int itemIdx, int offset)
    {
        while (itemIdx < items.Length && items[itemIdx].GetComponent<Parsed>().Item.At.End <= offset)
            itemIdx++;
        if (itemIdx < items.Length)
        {
            Span at = items[itemIdx].GetComponent<Parsed>().Item.At;
            if (at.Start <= offset && offset < at.End)
                return items[itemIdx];
        }
        return file;
    }

    /// <summary>Links the name words from <paramref name="w"/> that start before <paramref name="until"/> to the scope round them.</summary>
    private static int Link(Entity[] words, int w, int until, Stack<(Entity Scope, int End)> open)
    {
        for (; w < words.Length; w++)
        {
            int start = words[w].GetComponent<Lexeme>().Token.Start;
            if (start >= until)
                break;
            while (open.Count > 0 && open.Peek().End <= start)
                open.Pop();
            if (open.Count > 0 && words[w].Tags.Has<Word.Name>())
                words[w].AddComponent(new Inside(open.Peek().Scope));
        }

        while (open.Count > 0 && open.Peek().End <= until && until != int.MaxValue)
            open.Pop();
        return w;
    }
}

/// <summary>
/// Bodies: what each scope declares, an entity under it, its name indexed (<see cref="Named"/>) and linked to the word that
/// declares it: a function's parameters, a body's locals (<c>float x</c>, <c>let x</c>, a for's index), a struct's fields
/// and methods, a function written in a body, and what a system's domain names (<c>px</c>, <c>e</c>, a fragment's input).
/// A name given its value where it is declared is a <see cref="Word.Given"/> use.
/// </summary>
internal sealed class ReadLocals : QuerySystem<SourceText, Label>
{
    /// <summary>Words that stand before a name without being its type: <c>return x;</c>.</summary>
    private static readonly HashSet<string> NotTypes =
    [
        "return", "if", "else", "for", "while", "case", "break", "continue", "discard", "import", "module", "in", "out", "inout", "ref",
        "uniform", "static", "const", "public", "private", "internal", "typedef", "using", "new", "do", "switch", "default",
        "let", "var", "struct", "enum", "interface", "extension", "namespace", "typealias", "throw", "goto",
        "groupshared", "precise", "nointerpolation", "override", "mutating", "inline", "export", "extern", "row_major", "column_major",
    ];

    private static readonly string[] Ends = ["=", ";", ",", ")", "(", "[", ":"];

    protected override void OnUpdate()
    {
        foreach (Entity file in Analysis.Each(Query))
        {
            Entity[] words = Analysis.Words(file);
            Token[] tokens = [.. words.Select(word => word.GetComponent<Lexeme>().Token)];
            for (int k = 0; k < tokens.Length; k++)
            {
                if (Declared(words, tokens, k) is not var (name, type))
                    continue;
                if (!words[name].HasComponent<Inside>())
                    continue;
                Entity scope = words[name].GetComponent<Inside>().Scope;
                Declare(scope, words[name], KindOf(scope, tokens, name), type);
                if (name + 1 < tokens.Length && tokens[name + 1].Is("="))
                    words[name].AddTag<Word.Given>();
            }

            foreach (Entity item in Analysis.Items(file))
            {
                if (item.GetComponent<Parsed>().Item is SystemItem system)
                    DeclareDomain(system, words, tokens);
            }

            for (int k = 0; k + 1 < tokens.Length; k++)
            {
                if (tokens[k].Is("enum") && tokens[k + 1].IsWord)
                    DeclareCases(words, tokens, k + 2);
            }
        }
    }

    /// <summary>The name and type word of a declaration whose type starts at <paramref name="k"/>: <c>T name</c>, <c>T&lt;…&gt;[n] name</c> before one of <see cref="Ends"/>, or <c>let name</c>.</summary>
    private static (int Name, string? Type)? Declared(Entity[] words, Token[] tokens, int k)
    {
        if (tokens[k].Is("fragment") && words[k].Tags.Has<Word.Keyword>()
            && k + 2 < tokens.Length && tokens[k + 1].IsWord && !words[k + 1].Tags.Has<Word.Keyword>() && tokens[k + 2].Is("{"))
            return (k + 1, null);
        if (!tokens[k].IsWord || words[k].Tags.HasAny(Tags.Get<Word.Member, Word.Keyword>()))
            return null;
        if (tokens[k].Is("let") || tokens[k].Is("var"))
            return k + 1 < tokens.Length && tokens[k + 1].IsWord ? (k + 1, null) : null;
        if (NotTypes.Contains(tokens[k].Text) || (k > 0 && (tokens[k - 1].IsWord && !words[k - 1].Tags.Has<Word.Keyword>() && !NotTypes.Contains(tokens[k - 1].Text))))
            return null;
        int j = k + 1;
        if (j < tokens.Length && tokens[j].Is("<"))
            j = Past(tokens, j, "<", ">");
        while (j < tokens.Length && tokens[j].Is("["))
            j = Past(tokens, j, "[", "]");
        if (j + 1 >= tokens.Length || !tokens[j].IsWord || NotTypes.Contains(tokens[j].Text) || words[j].Tags.Has<Word.Keyword>())
            return null;
        bool fragment = k > 0 && tokens[k - 1].Is("fragment") && tokens[j + 1].Is("{");
        return fragment || Ends.Any(tokens[j + 1].Is) ? (j, tokens[k].Text) : null;
    }

    /// <summary>Past the bracket closing the one at <paramref name="at"/>; the end when it never closes, or a <c>; { }</c> comes first.</summary>
    private static int Past(Token[] tokens, int at, string open, string close)
    {
        int depth = 0;
        for (int k = at; k < tokens.Length; k++)
        {
            if (tokens[k].Is(";") || tokens[k].Is("{") || tokens[k].Is("}"))
                return tokens.Length;
            depth += tokens[k].Is(open) ? 1 : tokens[k].Is(close) ? -1 : 0;
            if (depth == 0)
                return k + 1;
        }

        return tokens.Length;
    }

    private static Tags KindOf(Entity scope, Token[] tokens, int name)
    {
        bool call = name + 1 < tokens.Length && tokens[name + 1].Is("(");
        Reach reach = scope.GetComponent<Reach>();
        return call ? Tags.Get<Kind.Function>()
            : scope.Tags.Has<Scope.Struct>() ? Tags.Get<Kind.Field>()
            : scope.Tags.Has<Scope.System>() ? Tags.Get<Kind.Domain>()
            : scope.Tags.Has<Scope.Function>() && tokens[name].Start < reach.Open ? Tags.Get<Kind.Parameter>()
            : (name >= 2 && tokens[name - 2].Is("fragment")) || (name >= 1 && tokens[name - 1].Is("fragment")) ? Tags.Get<Kind.Domain>()
            : Tags.Get<Kind.Local>();
    }

    private void Declare(Entity scope, Entity word, Tags kind, string? type)
    {
        Entity declared = Query.Store.CreateEntity(new Named(word.GetComponent<Lexeme>().Token.Text), new Declares(word));
        declared.AddTags(kind);
        if (type is not null)
            declared.AddComponent(new TypeName(type));
        scope.AddChild(declared);
    }

    /// <summary>An enum's cases, from past its name (<paramref name="from"/>): each name after its body's <c>{</c> or a <c>,</c> at the top of it.</summary>
    private void DeclareCases(Entity[] words, Token[] tokens, int from)
    {
        int open = from;
        while (open < tokens.Length && !tokens[open].Is("{") && !tokens[open].Is(";"))
            open++;
        int depth = 0;
        for (int k = open; k < tokens.Length; k++)
        {
            depth += tokens[k].Is("{") || tokens[k].Is("(") ? 1 : tokens[k].Is("}") || tokens[k].Is(")") ? -1 : 0;
            if (depth == 0)
                return;
            if (depth == 1 && (tokens[k].Is("{") || tokens[k].Is(",")) && k + 1 < tokens.Length && tokens[k + 1].IsWord
                && words[k + 1].HasComponent<Inside>() && words[k + 1].GetIncomingLinks<Declares>().Count == 0)
                Declare(words[k + 1].GetComponent<Inside>().Scope, words[k + 1], Tags.Get<Kind.Case>(), null);
        }
    }

    /// <summary>What a system's header names for its body: its domain's index, pixel, entity, row or part, its launch's cell or row, its repeat's round.</summary>
    private void DeclareDomain(SystemItem system, Entity[] words, Token[] tokens)
    {
        List<string?> names =
        [
            system.Domain switch
            {
                IndexDomain index => index.Index,
                HostCopiesDomain copies => copies.Index,
                EntityDomain entity => entity.Entity,
                RowDomain row => row.Row,
                EventDomain evt => evt.Row,
                ChangeEventDomain evt => evt.Row,
                RelationDomain relation => relation.Row,
                PixelDomain pixel => pixel.Pixel,
                MeshletDomain meshlet => meshlet.Part,
                FragmentDomain frag => frag.Pixel,
                CornerDomain corner => corner.Corner,
                _ => null,
            },
            system.Domain switch
            {
                FragmentDomain frag => frag.Entity,
                MeshletDomain meshlet => meshlet.Entity,
                CornerDomain corner => corner.Entity,
                RelationDomain relation => relation.Owner,
                _ => null,
            },
            (system.Domain as CornerDomain)?.Primitive,
            system.Launch switch { Launch grid => grid.Cell, RowLaunch row => row.Row, _ => null },
            system.Repeat?.Round,
        ];
        int open = system.Body.Start - 1;
        int lo = 0, hi = tokens.Length;
        while (lo < hi)
        {
            int mid = lo + ((hi - lo) >> 1);
            if (tokens[mid].Start < system.At.Start) lo = mid + 1;
            else hi = mid;
        }
        int first = lo;
        (string? Row, string? Type) typed = system.Domain switch
        {
            EventDomain evt => (evt.Row, evt.Type),
            RelationDomain relation => (relation.Row, relation.Type),
            _ => (null, null),
        };
        foreach (string? name in names)
        {
            if (name is null)
                continue;
            for (int k = first; k < tokens.Length && tokens[k].Start < open; k++)
            {
                if (!tokens[k].IsWord || tokens[k].Text != name)
                    continue;
                if (!words[k].HasComponent<Inside>() || words[k].Tags.Has<Word.Keyword>() || words[k].GetIncomingLinks<Declares>().Count > 0)
                    continue;
                Declare(words[k].GetComponent<Inside>().Scope, words[k], Tags.Get<Kind.Domain>(), name == typed.Row ? typed.Type : null);
                break;
            }
        }
    }
}
