namespace XSlang;

/// <summary>An attribute written before a declaration or a system: <c>[Cached]</c>, <c>[Scale(0.5)]</c>.</summary>
/// <param name="Value">What is inside its parentheses, as written; null without them.</param>
public sealed record XsAttribute(string Name, string? Value, int Line);

/// <summary>
/// The attributes before a declaration or a system (grammar.md §2). They say how a thing is kept or drawn
/// (<c>[Cached]</c>, <c>[Shared]</c>, <c>[Scale(s)]</c>, <c>[OrderDepth]</c>), which is the library's business, not the
/// language's: XSlang's keywords are only the ECS (components, queries, systems and their order).
/// </summary>
internal sealed class Attributes(IReadOnlyList<XsAttribute> said, Cursor cursor, Token first)
{
    public IReadOnlyList<XsAttribute> Said => said;

    /// <summary>The attributes from here on, each <c>[Name]</c> or <c>[Name(value)]</c>; none when no <c>[</c> starts here.</summary>
    public static List<XsAttribute> Read(Cursor cursor)
    {
        List<XsAttribute> said = [];
        while (cursor.Peek().Is("[") && !cursor.Peek(1).Is("["))
        {
            Token open = cursor.Take();
            string name = cursor.Name();
            string? value = null;
            if (cursor.Accept("("))
            {
                int from = cursor.At, depth = 1;
                while (depth > 0)
                {
                    Token token = cursor.Take();
                    depth += token.Is("(") ? 1 : token.Is(")") ? -1 : 0;
                }

                value = cursor.Text(from, cursor.At - 1).Trim();
            }

            cursor.Expect("]");
            said.Add(new XsAttribute(name, value, open.Line));
        }

        return said;
    }

    /// <summary>The index past any attributes in brackets from <paramref name="k"/>.</summary>
    public static int Past(Cursor cursor, int k)
    {
        while (k < cursor.Tokens.Count && cursor.Tokens[k].Is("["))
        {
            int depth = 0;
            do
            {
                depth += cursor.Tokens[k].Is("[") ? 1 : cursor.Tokens[k].Is("]") ? -1 : 0;
                k++;
            }
            while (depth > 0 && k < cursor.Tokens.Count);
        }

        return k;
    }

    /// <summary>Refuses any attribute but these on <paramref name="what"/>.</summary>
    public Attributes Allow(string what, params string[] allowed)
    {
        if (said.FirstOrDefault(attribute => Array.IndexOf(allowed, attribute.Name) < 0) is { } other)
            throw cursor.Error(first, allowed.Length == 0
                ? $"{what} takes no attributes, not [{other.Name}]"
                : $"{what} takes {string.Join(", ", allowed.Select(name => $"[{name}]"))}; not [{other.Name}]");
        return this;
    }

    public bool Has(string name) => said.Any(attribute => attribute.Name == name);

    /// <summary>The value of <c>[name(value)]</c>; null when it isn't written.</summary>
    public string? Value(string name) => said.FirstOrDefault(attribute => attribute.Name == name) is { } attribute
        ? attribute.Value ?? throw cursor.Error(first, $"[{name}(…)] takes a value")
        : null;

    /// <summary>Refuses more than one of these together.</summary>
    public void One(string why, params string[] names)
    {
        if (names.Count(Has) > 1)
            throw cursor.Error(first, why);
    }
}
