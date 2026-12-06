using System.Collections.Generic;
using System.Linq;
using XSlang;

namespace Xanadu.Slang;

/// <summary>
/// XS005's fix: a shape worked out more than once is measured where it is made (<c>let ring = Circle(100).measured();</c>),
/// so every draw after reuses the number. Offered only when that changes nothing else: the name is given its value
/// once and never moved in place, and every use of it works on a Measured as well (a draw at the pixel, a join, a
/// paint, hollowed, grown, shrunk). A shape also drawn somewhere else (a position, a shadow) or handed to a helper
/// keeps the warning without a fix.
/// </summary>
public static class SlangMeasureFix
{
    /// <summary>Calls on a Measured that draw it at the pixel or make another Measured.</summary>
    private static readonly HashSet<string> OnMeasured =
        ["filled", "stroked", "outlined", "feathered", "haloed", "shadowed", "contoured", "shown", "distance", "measured",
         "and", "or", "minus", "melted", "meltedAnd", "meltedMinus", "hollowed", "grown", "shrunk"];

    /// <summary>Draws whose only argument would be a point; with one they'd be measured somewhere else.</summary>
    private static readonly HashSet<string> PointOnly = ["distance", "measured"];

    /// <summary>Calls that take a shape (or a Measured) as an argument and draw or join it at the pixel.</summary>
    private static readonly HashSet<string> TakesShape = ["paint", "painted", "erase", "erased", "and", "or", "minus", "melted", "meltedAnd", "meltedMinus"];

    private static readonly HashSet<string> Scalars = ["float", "int", "uint", "half"];

    /// <param name="line">The 0-based line of the repeat, the shape's last assignment before it being the one fixed.</param>
    public static SlangFix? For(IReadOnlyList<string> lines, string name, int line, int column)
    {
        Code text = Code.Of(lines);
        int at = text.Offset(line, column);

        // The declaration the repeat reads: the last local of that name given its value where declared before it.
        if (text.VariablesIn(0, Math.Max(0, at)).Where(local => local.Name == name && local.Declared < at && local.Type is not null)
                .LastOrDefault() is not { } declared || declared.Type == "Measured")
            return null;
        int equals = text.TokenAt(declared.Declared) + 1;
        if (equals >= text.Tokens.Count || !text.Tokens[equals].Is("="))
            return null;
        if (declared.Uses.Any(use => !Reuses(text, use)))
            return null;

        int end = ValueEnd(text.Blanked, text.Tokens[equals].End);
        if (end < 0)
            return null;
        (int endLine, int endColumn) = text.Place(end);
        var edits = new List<SlangEdit> { new(endLine, endColumn, endColumn, ".measured()") };
        if (declared.Type is not ("let" or "var"))
        {
            (int typeLine, int typeColumn) = text.Place(declared.TypeStart);
            edits.Add(new SlangEdit(typeLine, typeColumn, typeColumn + declared.Type.Length, "let"));
        }

        return new SlangFix($"measure {name} where it's made", edits);
    }

    /// <summary>Whether the use of the name at an offset works the same on a Measured.</summary>
    private static bool Reuses(Code text, int place)
    {
        IReadOnlyList<XSlang.Token> tokens = text.Tokens;
        int k = text.TokenAt(place);
        if (Is(tokens, k + 1, "."))
        {
            // name.method(…): a call a Measured has, at the pixel.
            if (k + 3 >= tokens.Count || !tokens[k + 2].IsWord || !tokens[k + 3].Is("(") || !OnMeasured.Contains(tokens[k + 2].Text))
                return false;
            List<(int From, int To)> args = Arguments(tokens, k + 3);
            string method = tokens[k + 2].Text;
            if (PointOnly.Contains(method))
                return args.Count == 0;
            // A draw's first argument is a number (soft, width…) unless a point is given first.
            bool draws = !TakesShape.Contains(method) && method is not ("hollowed" or "grown" or "shrunk");
            return !draws || args.Count == 0 || Number(tokens, args[0]) || Scalar(text, args[0]);
        }

        // A whole argument of a call that draws or joins a shape: paint(ring, …), dot.and(ring).
        if (!Is(tokens, k + 1, ",") && !Is(tokens, k + 1, ")") || !Is(tokens, k - 1, "(") && !Is(tokens, k - 1, ","))
            return false;
        int open = OpenBracket(tokens, k - 1);
        return open > 0 && tokens[open - 1].IsWord && TakesShape.Contains(tokens[open - 1].Text);
    }

    private static bool Is(IReadOnlyList<XSlang.Token> tokens, int k, string text) => k >= 0 && k < tokens.Count && tokens[k].Is(text);

    /// <summary>Whether an argument is a number: one literal, a sign before it or not.</summary>
    private static bool Number(IReadOnlyList<XSlang.Token> tokens, (int From, int To) arg)
    {
        int k = arg.From + (tokens[arg.From].Is("-") || tokens[arg.From].Is("+") ? 1 : 0);
        return k == arg.To - 1 && tokens[k].Kind == XSlang.TokenKind.Number;
    }

    /// <summary>Whether an argument is one name declared a scalar (<c>float soft</c>), where it is or anywhere in the text.</summary>
    private static bool Scalar(Code text, (int From, int To) arg)
    {
        if (arg.To - arg.From != 1 || !text.Tokens[arg.From].IsWord)
            return false;
        XSlang.Token word = text.Tokens[arg.From];
        if (text.VariableAt(word.Start) is { } local)
            return local.Type is { } type && Scalars.Contains(type);
        return text.Tokens.Where((token, k) => k > 0 && token.IsWord && token.Text == word.Text && text.Tokens[k - 1].IsWord && Scalars.Contains(text.Tokens[k - 1].Text)).Any();
    }

    /// <summary>The '(' of the call an argument whose ( or , is at token <paramref name="from"/> sits in, or -1.</summary>
    private static int OpenBracket(IReadOnlyList<XSlang.Token> tokens, int from)
    {
        int depth = 0;
        for (int k = from; k >= 0; k--)
        {
            if (tokens[k].Is(")") || tokens[k].Is("]") || tokens[k].Is("}"))
                depth++;
            else if (tokens[k].Is("(") || tokens[k].Is("[") || tokens[k].Is("{"))
            {
                if (depth == 0)
                    return tokens[k].Is("(") ? k : -1;
                depth--;
            }
            else if (tokens[k].Is(";") && depth == 0)
                return -1;
        }

        return -1;
    }

    /// <summary>The top-level arguments of the call whose '(' is token <paramref name="open"/>, each as its tokens' range.</summary>
    private static List<(int From, int To)> Arguments(IReadOnlyList<XSlang.Token> tokens, int open)
    {
        var args = new List<(int, int)>();
        int depth = 0, start = open + 1;
        for (int k = open; k < tokens.Count; k++)
        {
            if (tokens[k].Is("(") || tokens[k].Is("[") || tokens[k].Is("{"))
                depth++;
            else if ((tokens[k].Is(")") || tokens[k].Is("]") || tokens[k].Is("}")) && --depth == 0)
            {
                if (k > start)
                    args.Add((start, k));
                break;
            }
            else if (tokens[k].Is(",") && depth == 1)
            {
                if (k > start)
                    args.Add((start, k));
                start = k + 1;
            }
        }

        return args;
    }

    /// <summary>The ';' ending the value that starts at <paramref name="from"/>; -1 when another declaration follows it (a ',').</summary>
    private static int ValueEnd(string code, int from)
    {
        int depth = 0;
        for (int i = from; i < code.Length; i++)
        {
            if (code[i] is '(' or '[' or '{')
                depth++;
            else if (code[i] is ')' or ']' or '}' && --depth < 0)
                return -1;
            else if (depth == 0 && code[i] == ',')
                return -1;
            else if (depth == 0 && code[i] == ';')
            {
                // Back over spaces, so the call sits against the value.
                int end = i;
                while (end > from && char.IsWhiteSpace(code[end - 1]))
                    end--;
                return end;
            }
        }

        return -1;
    }
}
