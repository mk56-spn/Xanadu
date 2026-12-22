using Friflo.Engine.ECS;
using Friflo.Engine.ECS.Systems;

namespace XSlang;

/// <summary>
/// Bodies: a stack's fixtures (<c>fixture name { … }</c>, Docs/xslang/grammar.md), which the parser takes for plain Slang:
/// the words of theirs that are XSlang's own, their names, and what each system in one runs over
/// (<c>system lay each i &lt; 40 { … }</c>), declared in its body.
/// </summary>
internal sealed class ReadFixtures : QuerySystem<SourceText, Label>
{
    protected override void OnUpdate()
    {
        foreach (Entity file in Analysis.Each(Query))
        {
            foreach (Entity item in Analysis.Items(file))
            {
                if (!item.Tags.Has<Kind.Slang>())
                    continue;
                Entity[] words = Analysis.Words(file);
                Span at = item.GetComponent<Parsed>().Item.At;
                int from = Array.FindIndex(words, word => TokenOf(word).Start >= at.Start);
                if (from < 0 || from + 2 >= words.Length || !TokenOf(words[from]).Is("fixture") || !TokenOf(words[from + 1]).IsWord || !TokenOf(words[from + 2]).Is("{"))
                    continue;
                words[from].AddTag<Word.Keyword>();
                words[from + 1].AddComponent(new Role(WordRole.Value));
                for (int k = from + 3; k + 1 < words.Length && TokenOf(words[k]).Start < at.End; k++)
                {
                    if (TokenOf(words[k]).Is("system") && TokenOf(words[k + 1]).IsWord)
                        ReadHeader(item, words, k);
                }
            }
        }
    }

    /// <summary>A system's header, from its <c>system</c> to its body's <c>{</c>.</summary>
    private void ReadHeader(Entity item, Entity[] words, int system)
    {
        int open = system;
        while (open < words.Length && !TokenOf(words[open]).Is("{"))
            open++;
        if (open == words.Length)
            return;
        words[system].AddTag<Word.Keyword>();
        words[system + 1].AddComponent(new Role(WordRole.System));
        for (int k = system + 2; k < open; k++)
        {
            if (TokenOf(words[k]).Text is not ("each" or "once" or "after"))
                continue;
            words[k].AddTag<Word.Keyword>();
            if (TokenOf(words[k]).Is("each") && TokenOf(words[k + 1]).IsWord && BodyAt(item, TokenOf(words[open]).Start) is { IsNull: false } body)
            {
                Entity domain = Query.Store.CreateEntity(new Named(TokenOf(words[k + 1]).Text), new Declares(words[k + 1]));
                domain.AddTag<Kind.Domain>();
                body.AddChild(domain);
            }
        }
    }

    private static Entity BodyAt(Entity scope, int start)
    {
        foreach (Entity child in scope.ChildEntities)
        {
            if (!child.HasComponent<Reach>())
                continue;
            if (child.GetComponent<Reach>().Start == start)
                return child;
            if (BodyAt(child, start) is { IsNull: false } found)
                return found;
        }

        return default;
    }

    private static Token TokenOf(Entity word) => word.GetComponent<Lexeme>().Token;
}
