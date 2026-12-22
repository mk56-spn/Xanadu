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
                else if (tokens[k].Is("=>") && k > 0 && tokens[k - 1].Is(")") && Opening(tokens, k - 1) is { } paren && Named(tokens, paren) is not null && !IsBlank(tokens[k]))
                    found.Add((new Reach(tokens[paren].Start, tokens[k].Start, tokens[Statement(tokens, k)].End), Tags.Get<Scope.Function>()));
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

    /// <summary>The <c>;</c> ending the one statement from <paramref name="from"/> (a loop's body without braces), an if's else with it.</summary>
    private static int Statement(Token[] tokens, int from)
    {
        int depth = 0;
        for (int k = from; k < tokens.Length; k++)
        {
            depth += tokens[k].Is("(") || tokens[k].Is("{") ? 1 : tokens[k].Is(")") || tokens[k].Is("}") ? -1 : 0;
            if (depth == 0 && (tokens[k].Is(";") || tokens[k].Is("}")) && !(k + 1 < tokens.Length && tokens[k + 1].Is("else")))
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
