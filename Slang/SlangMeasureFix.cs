using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace Xanadu.Slang;

/// <summary>
/// XS005's fix: a shape worked out more than once is measured where it is made (<c>let ring = Circle(100).measured();</c>),
/// so every draw after reuses the number. Offered only when that changes nothing else: the name is given its value
/// once and never moved in place, and every use of it works on a Measured as well (a draw at the pixel, a join, a
/// paint, hollowed, grown, shrunk). A shape also drawn somewhere else (a position, a shadow) or handed to a helper
/// keeps the warning without a fix.
/// </summary>
public static partial class SlangMeasureFix
{
    /// <summary>Calls on a Measured that draw it at the pixel or make another Measured.</summary>
    private static readonly HashSet<string> OnMeasured =
        ["filled", "stroked", "outlined", "feathered", "haloed", "shadowed", "contoured", "shown", "distance", "measured",
         "and", "or", "minus", "melted", "meltedAnd", "meltedMinus", "hollowed", "grown", "shrunk"];

    /// <summary>Draws whose only argument would be a point; with one they'd be measured somewhere else.</summary>
    private static readonly HashSet<string> PointOnly = ["distance", "measured"];

    /// <summary>Calls that take a shape (or a Measured) as an argument and draw or join it at the pixel.</summary>
    private static readonly HashSet<string> TakesShape = ["paint", "painted", "erase", "erased", "and", "or", "minus", "melted", "meltedAnd", "meltedMinus"];

    [GeneratedRegex(@"^\s*[-+]?(\d+\.?\d*|\.\d+)([eE][-+]?\d+)?[fF]?\s*$")]
    private static partial Regex Number();

    /// <param name="line">The 0-based line of the repeat, the shape's last assignment before it being the one fixed.</param>
    public static SlangFix? For(IReadOnlyList<string> lines, string name, int line, int column)
    {
        var text = new SlangNames(lines);
        string code = text.Code;
        int at = text.Offset(line, column);
        string escaped = Regex.Escape(name);

        // The declaration the repeat reads: the last `type name =` before it.
        Match? declared = Regex.Matches(code[..Math.Max(0, at)], $@"\b([A-Za-z_]\w*)\s+({escaped})\s*=(?!=)").LastOrDefault();
        if (declared is null || declared.Groups[1].Value is "Measured" or "return" or "const" or "static" or "uniform")
            return null;
        (int declLine, int declColumn) = text.Place(declared.Groups[2].Index);
        if (SlangRename.Find(lines, declLine, declColumn) is not { } found)
            return null;

        var places = found.Places.Select(place => text.Offset(place.Line, place.Column)).ToList();
        foreach (int place in places.Where(place => place != declared.Groups[2].Index))
        {
            if (!Reuses(code, place, name.Length))
                return null;
        }

        int end = ValueEnd(code, declared.Index + declared.Length);
        if (end < 0)
            return null;
        (int endLine, int endColumn) = text.Place(end);
        var edits = new List<SlangEdit> { new(endLine, endColumn, endColumn, ".measured()") };
        Group type = declared.Groups[1];
        if (type.Value is not ("let" or "var"))
        {
            (int typeLine, int typeColumn) = text.Place(type.Index);
            edits.Add(new SlangEdit(typeLine, typeColumn, typeColumn + type.Length, "let"));
        }

        return new SlangFix($"measure {name} where it's made", edits);
    }

    /// <summary>Whether the use of the name at an offset works the same on a Measured.</summary>
    private static bool Reuses(string code, int place, int length)
    {
        int after = Skip(code, place + length);
        if (after < code.Length && code[after] == '.')
        {
            // name.method(…): a call a Measured has, at the pixel.
            Match call = Regex.Match(code[(after + 1)..], @"^\s*([A-Za-z_]\w*)\s*\(");
            if (!call.Success || !OnMeasured.Contains(call.Groups[1].Value))
                return false;
            List<string> args = Arguments(code, after + 1 + call.Length - 1);
            string method = call.Groups[1].Value;
            if (PointOnly.Contains(method))
                return args.Count == 0;
            // A draw's first argument is a number (soft, width…) unless a point is given first.
            bool draws = !TakesShape.Contains(method) && method is not ("hollowed" or "grown" or "shrunk");
            return !draws || args.Count == 0 || Number().IsMatch(args[0]) || Regex.IsMatch(code, $@"\b(?:float|int|uint|half)\s+{Regex.Escape(args[0].Trim())}\b");
        }

        // A whole argument of a call that draws or joins a shape: paint(ring, …), dot.and(ring).
        if (after >= code.Length || code[after] is not (',' or ')'))
            return false;
        int before = place - 1;
        while (before >= 0 && char.IsWhiteSpace(code[before]))
            before--;
        if (before < 0 || code[before] is not ('(' or ','))
            return false;
        int open = OpenBracket(code, before);
        if (open < 0)
            return false;
        int nameEnd = open;
        while (nameEnd > 0 && char.IsWhiteSpace(code[nameEnd - 1]))
            nameEnd--;
        int nameStart = nameEnd;
        while (nameStart > 0 && (char.IsLetterOrDigit(code[nameStart - 1]) || code[nameStart - 1] == '_'))
            nameStart--;
        return TakesShape.Contains(code[nameStart..nameEnd]);
    }

    /// <summary>The '(' of the call an argument at <paramref name="from"/> sits in, or -1.</summary>
    private static int OpenBracket(string code, int from)
    {
        int depth = 0;
        for (int i = from; i >= 0; i--)
        {
            if (code[i] is ')' or ']' or '}')
                depth++;
            else if (code[i] is '(' or '[' or '{')
            {
                if (depth == 0)
                    return code[i] == '(' ? i : -1;
                depth--;
            }
            else if (code[i] == ';' && depth == 0)
                return -1;
        }

        return -1;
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

    /// <summary>The top-level arguments of the call whose '(' is at <paramref name="open"/>.</summary>
    private static List<string> Arguments(string code, int open)
    {
        var args = new List<string>();
        int depth = 0, start = open + 1;
        for (int i = open; i < code.Length; i++)
        {
            if (code[i] is '(' or '[' or '{')
                depth++;
            else if (code[i] is ')' or ']' or '}' && --depth == 0)
            {
                args.Add(code[start..i]);
                break;
            }
            else if (code[i] == ',' && depth == 1)
            {
                args.Add(code[start..i]);
                start = i + 1;
            }
        }

        return [.. args.Where(a => a.Trim().Length > 0)];
    }

    private static int Skip(string code, int i)
    {
        while (i < code.Length && char.IsWhiteSpace(code[i]))
            i++;
        return i;
    }
}
