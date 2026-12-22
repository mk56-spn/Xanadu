using Friflo.Engine.ECS;
using Friflo.Engine.ECS.Systems;

namespace XSlang;

/// <summary>
/// Resolve: an argument's name (<c>size</c> in <c>text.Text(size: 12)</c>) linked to what it gives a value: the called
/// function's parameter, or the field of the component or struct made. One neither has is <see cref="Word.Unknown"/>; of a
/// call the texts don't declare it is taken as right.
/// </summary>
internal sealed class NamedArguments : QuerySystem<Lexeme>
{
    public NamedArguments() => Filter.AllTags(Tags.Get<Word.Name>()).WithoutAnyTags(Tags.Get<Word.Member, Word.Keyword>());

    protected override void OnUpdate()
    {
        var types = new TypeBodies(Query.Store.ComponentIndex<Named, string>(), new Modules(Query.Store));
        foreach (Entity word in Analysis.Each(Query))
        {
            if (Called(word) is not { IsNull: false } callee)
                continue;
            if (!callee.HasComponent<Means>())
            {
                word.AddComponent(new Role(WordRole.Member));
                continue;
            }

            string name = Text(word)!;
            Entity target = callee.GetComponent<Means>().Target;
            Entity meant = target.ChildEntities.FirstOrDefault(child => child.Tags.Has<Scope.Struct>()) is { IsNull: false } body
                ? types.MemberOf(body, name)
                : Overloads.Of(target).Select(Overloads.Function).Where(function => !function.IsNull).SelectMany(function => function.ChildEntities)
                    .FirstOrDefault(child => child.Tags.Has<Kind.Parameter>() && child.GetComponent<Named>().Value == name);
            if (meant.IsNull)
                word.AddTag<Word.Unknown>();
            else
                word.AddComponent(new Means(meant));
        }
    }

    /// <summary>Whether a word names an argument: <c>(</c> or <c>,</c> before it, a <c>:</c> after, in a call's brackets.</summary>
    public static bool Is(Entity word) => !Called(word).IsNull;

    /// <summary>The word called by the brackets an argument's name is in; null when it isn't one.</summary>
    private static Entity Called(Entity word)
    {
        if (Text(Analysis.Beside(word, 1)) != ":" || Text(Analysis.Beside(word, -1)) is not ("(" or ","))
            return default;
        int depth = 0;
        for (Entity at = Analysis.Beside(word, -1); !at.IsNull; at = Analysis.Beside(at, -1))
        {
            string text = Text(at)!;
            if (text is ")" or "]" or "}")
                depth++;
            else if (text is "(" or "[" or "{" && depth-- == 0)
                return text == "(" && Analysis.Beside(at, -1) is { IsNull: false } callee && callee.Tags.Has<Word.Name>() ? callee : default;
            else if (text == ";" && depth == 0)
                return default;
        }

        return default;
    }

    private static string? Text(Entity word) => word.IsNull ? null : word.GetComponent<Lexeme>().Token.Text;
}
