using System.Text;
using System.Text.RegularExpressions;

namespace Xanadu.Slang;

/// <summary>
/// C#'s arrow bodies, which Slang lacks, lowered to braces before anything reads the code:
/// <c>float twice(float x) => x * 2;</c> is <c>{ return x * 2; }</c>, a <c>void</c> function or an
/// <c>__init</c> runs its expression (<c>{ x += 1; }</c>), <c>get => x;</c> returns it and
/// <c>property float half => size / 2;</c> is a property with that getter. Lines stay where they
/// were written; only the columns after an arrow on its own line move.
/// </summary>
public static partial class SlangArrows
{
    /// <summary>Attributes before a declaration (<c>[Pass(over: n)]</c>), dropped when reading what it declares.</summary>
    [GeneratedRegex(@"\[[^\[\]]*\]")]
    private static partial Regex Attribute();

    /// <summary>A function's head up to its parameters: words, generics and namespaces, at least a type and a name.</summary>
    [GeneratedRegex(@"^[\w\s<>:,.]*\b\w+\s*(?:<[\w\s<>:,]*>)?\s*$")]
    private static partial Regex FunctionHead();

    [GeneratedRegex(@"(?:^|\s)void\s+\w+\s*(?:<[\w\s<>:,]*>)?\s*$|\b__init\s*$")]
    private static partial Regex RunsOnly();

    [GeneratedRegex(@"\bproperty\b[\w\s<>:,.]+\b\w+\s*$")]
    private static partial Regex PropertyHead();

    /// <summary>The source with every arrow body written with braces; the source itself when it has none.</summary>
    public static string Lowered(string source)
    {
        if (!source.Contains("=>", System.StringComparison.Ordinal))
            return source;
        string blank = BuildText.Blank(source);
        var lowered = new StringBuilder();
        int at = 0;
        for (int arrow = blank.IndexOf("=>", System.StringComparison.Ordinal); arrow >= 0; arrow = blank.IndexOf("=>", arrow + 2, System.StringComparison.Ordinal))
        {
            if (arrow < at || Kind(blank, arrow) is not { } kind || End(blank, arrow + 2) is not { } end)
                continue;
            // A body starting on the next line keeps its line break, so what follows stays on its line.
            string expression = source[(arrow + 2)..end].TrimEnd();
            if (!expression.TrimStart(' ', '\t').StartsWith('\n'))
                expression = expression.TrimStart();
            lowered.Append(source, at, arrow - at);
            lowered.Append(kind switch
            {
                Body.Returns => $"{{ return {expression}; }}",
                Body.Runs => $"{{ {expression}; }}",
                _ => $"{{ get {{ return {expression}; }} }}",
            });
            at = end + 1;
        }

        lowered.Append(source, at, source.Length - at);
        return lowered.ToString();
    }

    private enum Body { Returns, Runs, Property }

    /// <summary>What the arrow at <paramref name="arrow"/> is the body of; null when it isn't one we lower (a lambda, say).</summary>
    private static Body? Kind(string blank, int arrow)
    {
        int last = arrow - 1;
        while (last >= 0 && char.IsWhiteSpace(blank[last]))
            last--;
        if (last < 0)
            return null;
        int start = DeclarationStart(blank, last);
        if (blank[last] == ')')
        {
            int open = Opening(blank, last);
            if (open < 0)
                return null;
            string head = Attribute().Replace(blank[start..open], " ");
            while (Attribute().IsMatch(head))
                head = Attribute().Replace(head, " ");
            if (!FunctionHead().IsMatch(head) || !head.Contains("__init") && Regex.Matches(head, @"\w+").Count < 2)
                return null;
            return RunsOnly().IsMatch(head) ? Body.Runs : Body.Returns;
        }

        string before = blank[start..(last + 1)];
        if (Regex.IsMatch(before, @"(?:^|[\s\]])get$"))
            return Body.Returns;
        if (Regex.IsMatch(before, @"(?:^|[\s\]])set$"))
            return Body.Runs;
        return PropertyHead().IsMatch(before) ? Body.Property : null;
    }

    /// <summary>Where the declaration ending at <paramref name="last"/> starts: just after the ';', '{' or '}' before it.</summary>
    private static int DeclarationStart(string blank, int last)
    {
        int depth = 0;
        for (int i = last; i >= 0; i--)
        {
            char c = blank[i];
            if (c is ')' or ']')
                depth++;
            else if (c is '(' or '[')
                depth--;
            else if (depth == 0 && c is ';' or '{' or '}')
                return i + 1;
        }

        return 0;
    }

    /// <summary>The '(' opening the ')' at <paramref name="close"/>, or -1.</summary>
    private static int Opening(string blank, int close)
    {
        int depth = 0;
        for (int i = close; i >= 0; i--)
        {
            if (blank[i] == ')')
                depth++;
            else if (blank[i] == '(' && --depth == 0)
                return i;
        }

        return -1;
    }

    /// <summary>The ';' ending the expression that starts at <paramref name="from"/>, outside brackets; null when a block closes first.</summary>
    private static int? End(string blank, int from)
    {
        int depth = 0;
        for (int i = from; i < blank.Length; i++)
        {
            char c = blank[i];
            if (c is '(' or '[' or '{')
                depth++;
            else if (c is ')' or ']' or '}' && --depth < 0)
                return null;
            else if (c == ';' && depth == 0)
                return i;
        }

        return null;
    }
}
