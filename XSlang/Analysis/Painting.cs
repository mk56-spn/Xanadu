using Friflo.Engine.ECS;
using Friflo.Engine.ECS.Systems;
using XSlang.Frames;

namespace XSlang;

/// <summary>
/// Paint: each word's <see cref="Role"/>. A keyword is one; a name is what it means (its <see cref="Means"/> target), and a
/// declaration's own name is what it declares. A value at any scope (a global, a local, a parameter, a domain's name, an
/// enum's case) is a <see cref="WordRole.Value"/>. A module's name, a pool's options, a named argument and an attribute have
/// theirs by where they stand. Words neither read as keywords nor linked (the library's names, Slang's own words) get none:
/// the editor knows those itself, or they are mistakes (<see cref="Names.Unresolved"/>).
/// </summary>
internal sealed class PaintWords : QuerySystem<Lexeme>
{
    /// <summary>What a pool is of, and what its options may say (<see cref="Compiler.SpinePoolLowering"/>).</summary>
    private static readonly string[] PoolWords = ["Buffer", "List", "Surface", "screen", "one_frame", "multi_frame", .. Compiler.SpinePoolLowering.Formats];

    /// <summary>The attributes whose arguments are words of their own.</summary>
    private static readonly string[] Saying = ["Words", "Typeset", "Block", "Pass", "__AttributeUsage"];

    public PaintWords() => Filter.AllTags(Tags.Get<Word.Name>());

    protected override void OnUpdate()
    {
        HashSet<Entity> fragments = FragmentFunctions();
        PaintPlaces();
        foreach (Entity word in Analysis.Each(Query))
        {
            if (word.HasComponent<Role>())
                continue;
            WordRole? role = word.Tags.Has<Word.Keyword>()
                ? (word.GetComponent<Lexeme>().Token.Text == "fragment" ? WordRole.Fragment : WordRole.Keyword)
                : word.HasComponent<Means>() ? RoleOf(word.GetComponent<Means>().Target, fragments)
                : word.GetIncomingLinks<Declares>() is { Count: > 0 } declared ? RoleOf(declared[0].Entity, fragments)
                : null;
            if (role is { } shown)
                word.AddComponent(new Role(shown));
        }
    }

    /// <summary>The words that are what they are by where they stand: a module's name where it is declared and used, a pool's options, attributes.</summary>
    private void PaintPlaces()
    {
        foreach (Entity file in Analysis.Each(Query.Store.Query<SourceText, Label>()))
        {
            Entity[] words = Analysis.Words(file);
            int k = 0;
            foreach (Entity item in Analysis.Items(file))
            {
                Item parsed = item.GetComponent<Parsed>().Item;
                while (k < words.Length && Token(words[k]).Start < parsed.At.Start)
                    k++;
                for (; k < words.Length && Token(words[k]).Start < parsed.At.End; k++)
                {
                    if (parsed is ModuleItem or ImportItem && words[k].Tags.Has<Word.Name>())
                        words[k].AddComponent(new Role(words[k].Tags.Has<Word.Keyword>() || Token(words[k]).Text is "as" ? WordRole.Keyword : WordRole.Namespace));
                    else if (parsed is PoolItem && words[k].Tags.Has<Word.Unknown>()
                        && ((k + 1 < words.Length && Token(words[k + 1]).Is(":")) || Array.IndexOf(PoolWords, Token(words[k]).Text) >= 0))
                        words[k].AddComponent(new Role(WordRole.Keyword));
                    else if (parsed is SlangItem && Token(words[k]).Is("import") && (k == 0 || Token(words[k - 1]).Is("__exported") || Token(words[k - 1]).Line < Token(words[k]).Line))
                    {
                        while (++k < words.Length && !Token(words[k]).Is(";"))
                        {
                            if (words[k].Tags.Has<Word.Name>())
                                words[k].AddComponent(new Role(WordRole.Namespace));
                        }
                    }
                }
            }

            PaintAttributes(words);
            for (int w = 1; w < words.Length; w++)
            {
                if (!words[w].Tags.Has<Word.Unknown>() || !words[w - 1].Tags.Has<Word.Keyword>())
                    continue;
                // How a merge blends, and the passes a library's use runs: "after tree_run" is tree.run()'s.
                if (Token(words[w - 1]).Is("blend"))
                    words[w].AddComponent(new Role(WordRole.Keyword));
                else if (Token(words[w - 1]).Is("after") && Token(words[w]).Text.Split('_') is [var alias, var run] && Uses(words, alias, run))
                    words[w].AddComponent(new Role(WordRole.System));
            }
        }
    }

    /// <summary>Whether <c>alias.run(</c> is written somewhere in a file.</summary>
    private static bool Uses(Entity[] words, string alias, string run)
    {
        for (int k = 0; k + 3 < words.Length; k++)
        {
            if (Token(words[k]).Is(alias) && Token(words[k + 1]).Is(".") && Token(words[k + 2]).Is(run) && Token(words[k + 3]).Is("("))
                return true;
        }

        return false;
    }

    /// <summary>Each attribute's name, and <c>Blend</c>'s mode: a <c>[</c> that no value or type stands before.</summary>
    private static void PaintAttributes(Entity[] words)
    {
        for (int k = 0; k + 1 < words.Length; k++)
        {
            if (!Token(words[k]).Is("[") || !Token(words[k + 1]).IsWord || (k > 0 && (Token(words[k - 1]) is { IsWord: true } or { Text: "]" or ")" or ">" or "*" } && !Attributed(words, k - 1))))
                continue;
            Paint(words[k + 1]);
            if (Token(words[k + 1]).Is("Blend") && k + 3 < words.Length && Token(words[k + 3]).IsWord)
                Paint(words[k + 3]);
            // How [Words("CLICK ME", 22, bold)] writes them, and what a library pass covers ([Block(n)]).
            for (int a = k + 3; Array.IndexOf(Saying, Token(words[k + 1]).Text) >= 0 && a < words.Length && !Token(words[a]).Is(")"); a++)
            {
                if (words[a].Tags.Has<Word.Unknown>())
                    Paint(words[a]);
            }
        }

        static void Paint(Entity word)
        {
            word.RemoveTag<Word.Unknown>();
            word.AddComponent(new Role(WordRole.Attribute));
        }
    }

    /// <summary>Whether the <c>]</c> at <paramref name="close"/> ends an attribute, so another may follow it: its <c>[</c> starts a statement.</summary>
    private static bool Attributed(Entity[] words, int close)
    {
        while (close >= 0 && Token(words[close]).Is("]"))
        {
            int depth = 0;
            for (; close >= 0; close--)
            {
                depth += Token(words[close]).Is("]") ? 1 : Token(words[close]).Is("[") ? -1 : 0;
                if (depth == 0)
                    break;
            }

            close--;
        }

        return close < 0 || Token(words[close]).Text is ";" or "{" or "}" || Token(words[close]).Kind == TokenKind.Directive;
    }

    private static Token Token(Entity word) => word.GetComponent<Lexeme>().Token;

    private HashSet<Entity> FragmentFunctions()
    {
        HashSet<Entity> found = [];
        foreach (Entity item in Analysis.Each(Query.Store.Query<Parsed>().AllTags(Tags.Get<Kind.System>())))
        {
            var system = (SystemItem)item.GetComponent<Parsed>().Item;
            if (!system.Statements.Any(statement => statement.Kind == StatementKind.Fragment))
                continue;
            Entity[] words = Analysis.Words(item.Parent);
            foreach (Statement fragment in system.Statements.Where(statement => statement.Kind == StatementKind.Fragment))
            {
                (int from, int to) = FragmentBlock(words, fragment.At.Start);
                for (int k = from; k < to; k++)
                {
                    if (words[k].HasComponent<Means>() && words[k].GetComponent<Means>().Target is var target
                        && target.Tags.Has<Kind.Slang>() && IsCalled(target))
                        found.Add(target);
                }
            }
        }

        return found;
    }

    private static (int From, int To) FragmentBlock(Entity[] words, int start)
    {
        int k = 0;
        while (k < words.Length && words[k].GetComponent<Lexeme>().Token.Start < start)
            k++;
        while (k < words.Length && !words[k].GetComponent<Lexeme>().Token.Is("{"))
            k++;
        int open = k, depth = 0;
        for (int at = k; at < words.Length; at++)
        {
            Token token = words[at].GetComponent<Lexeme>().Token;
            depth += token.Is("{") ? 1 : token.Is("}") ? -1 : 0;
            if (depth == 0)
                return (open, at);
        }

        return (open, words.Length);
    }

    private static WordRole? RoleOf(Entity item, HashSet<Entity> fragments) => item.Tags switch
    {
        var tags when tags.Has<Kind.System>() => WordRole.System,
        var tags when tags.HasAny(Tags.Get<Kind.Component, Kind.Event, Kind.Relation, Kind.Tag, Kind.Prefab>()) => WordRole.Type,
        var tags when tags.Has<Kind.Slang>() => IsStruct(item) ? WordRole.Type
            : !IsCalled(item) ? WordRole.Value
            : fragments.Contains(item) || (item.HasComponent<Named>() && item.GetComponent<Named>().Value == "shade") ? WordRole.Fragment
            : WordRole.Function,
        var tags when tags.Has<Kind.Function>() => WordRole.Function,
        var tags when tags.Has<Kind.Field>() => WordRole.Member,
        var tags when tags.HasAny(Tags.Get<Kind.TypeParameter, Kind.Placed>()) => WordRole.Type,
        var tags when tags.Has<Kind.Import>() => WordRole.Namespace,
        var tags when tags.Has<Kind.Use>() => null,
        _ => WordRole.Value,
    };

    /// <summary>Whether a plain Slang item is a function: its name is followed by <c>(</c>, or by the types it is written over.</summary>
    private static bool IsCalled(Entity item) =>
        item.HasComponent<Declares>() && Analysis.Beside(item.GetComponent<Declares>().Name, 1) is { IsNull: false } next
        && next.GetComponent<Lexeme>().Token.Text is "(" or "<";

    /// <summary>Whether a plain Slang item declares a type: its name follows <c>struct</c>, <c>enum</c> or <c>interface</c>.</summary>
    private static bool IsStruct(Entity item) =>
        item.HasComponent<Declares>() && Analysis.Beside(item.GetComponent<Declares>().Name, -1) is { IsNull: false } before
        && before.GetComponent<Lexeme>().Token.Text is "struct" or "enum" or "interface" or "extension";
}
