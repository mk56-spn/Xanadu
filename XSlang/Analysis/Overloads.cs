using Friflo.Engine.ECS;

namespace XSlang;

/// <summary>Functions of one name: which there are beside a declaration, and which of them a call may mean by how many arguments it gives.</summary>
internal static class Overloads
{
    /// <summary>The functions declared under a declaration's name where it is (its file, or its struct), itself among them; only itself when it isn't a function.</summary>
    public static IEnumerable<Entity> Of(Entity declared) => Function(declared).IsNull && !Calls(declared) || declared.Parent.IsNull ? [declared]
        : declared.Parent.ChildEntities.Where(other => other.HasComponent<Named>() && other.HasComponent<Declares>()
            && other.GetComponent<Named>().Value == declared.GetComponent<Named>().Value && Calls(other));

    /// <summary>The scope of the function a declaration is (its parameters are in it); null for anything else.</summary>
    public static Entity Function(Entity declared)
    {
        if (declared.ChildEntities.FirstOrDefault(child => child.Tags.Has<Scope.Function>()) is { IsNull: false } own)
            return own;
        if (!Calls(declared))
            return default;
        // A method's scope is beside it, from its (
        int open = Analysis.Beside(declared.GetComponent<Declares>().Name, 1).GetComponent<Lexeme>().Token.Start;
        return declared.Parent.ChildEntities.FirstOrDefault(child => child.Tags.Has<Scope.Function>() && child.GetComponent<Reach>().Start == open);
    }

    /// <summary>What a use of <paramref name="declared"/> may mean of its overloads: those that take as many arguments as it gives, all when none does.</summary>
    public static Entity[] For(Entity use, Entity declared)
    {
        Entity[] all = [.. Of(declared)];
        if (all.Length < 2 || Arguments(use) is not { } given)
            return all;
        Entity[] fit = [.. all.Where(overload => Takes(overload, given))];
        return fit.Length > 0 ? fit : all;
    }

    public static bool Calls(Entity declared) => declared.HasComponent<Declares>()
        && Analysis.Beside(declared.GetComponent<Declares>().Name, 1) is { IsNull: false } next && next.GetComponent<Lexeme>().Token.Is("(");

    private static bool Takes(Entity overload, int given)
    {
        int most = 0, least = 0;
        foreach (Entity child in Function(overload) is { IsNull: false } function ? function.ChildEntities : default)
        {
            if (!child.Tags.Has<Kind.Parameter>())
                continue;
            most++;
            for (Entity at = Analysis.Beside(child.GetComponent<Declares>().Name, 1); ; at = Analysis.Beside(at, 1))
            {
                string text = at.IsNull ? ")" : at.GetComponent<Lexeme>().Token.Text;
                if (text is "=")
                    break;
                if (text is not ("," or ")"))
                    continue;
                least++;
                break;
            }
        }

        return least <= given && given <= most;
    }

    /// <summary>How many arguments the call of <paramref name="use"/> gives; null when it isn't called.</summary>
    private static int? Arguments(Entity use)
    {
        int depth = 0, commas = 0;
        bool any = false;
        for (Entity at = Analysis.Beside(use, 1); !at.IsNull; at = Analysis.Beside(at, 1))
        {
            string text = at.GetComponent<Lexeme>().Token.Text;
            if (depth == 0 && text != "(")
                return null;
            if (text is ")" or "]" or "}" && --depth == 0)
                return any ? commas + 1 : 0;
            any |= depth > 0;
            depth += text is "(" or "[" or "{" ? 1 : 0;
            commas += depth == 1 && text == "," ? 1 : 0;
        }

        return null;
    }
}
