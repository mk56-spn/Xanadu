using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace Xanadu.Slang;

/// <summary>
/// XS002: a division of two whole numbers (<c>1 / trail</c> with <c>int trail</c>) where a float is wanted: the
/// fraction is dropped before it becomes one, so <c>1 / 30</c> is 0. Not where an int is wanted: an index
/// (<c>[n / 2]</c>), a for's header, an int being given a value, an int returned. Runs on the code
/// <see cref="SlangLint"/> has blanked (comments and strings as spaces).
/// </summary>
public static partial class SlangWholeDivision
{
    /// <summary>
    /// A name declared with a type (<c>int count</c>, <c>static const int trail</c>, <c>for (int i …</c>,
    /// <c>float l = …</c>, <c>uint state[1]</c>): the type, then the name.
    /// </summary>
    [GeneratedRegex(@"\b([A-Za-z_]\w*)\s+([A-Za-z_]\w*)\s*(?=[=;,)\[:])")]
    private static partial Regex Declaration();

    /// <summary>Words that come before a name without being its type (<c>return l;</c>, <c>add Bolt to b;</c>).</summary>
    private static readonly HashSet<string> NotTypes = ["return", "else", "case", "goto", "to", "in", "out", "inout", "of", "with", "after"];

    /// <summary>A function returning int or uint, up to its body's brace.</summary>
    [GeneratedRegex(@"\b(?:int|uint)\s+[A-Za-z_]\w*\s*\([^)]*\)\s*\{")]
    private static partial Regex IntFunction();

    /// <summary>A whole-number literal (<c>2</c>, <c>2u</c>), not part of a float (<c>2.5</c>, <c>.5</c>, <c>2e3</c>).</summary>
    private static bool WholeLiteral(string word) => Regex.IsMatch(word, @"^\d+[uU]?$");

    /// <summary>XS002: each whole-number division where a float is wanted.</summary>
    public static IEnumerable<SlangProblem> Check(string code)
    {
        var declared = new Dictionary<string, List<(int At, bool Whole)>>(StringComparer.Ordinal);
        foreach (Match match in Declaration().Matches(code))
        {
            string type = match.Groups[1].Value;
            if (NotTypes.Contains(type))
                continue;
            string name = match.Groups[2].Value;
            if (!declared.TryGetValue(name, out List<(int At, bool Whole)>? places))
                declared[name] = places = [];
            places.Add((match.Index, type is "int" or "uint"));
        }

        // A name is whole where its nearest declaration before that point says int or uint: a float l in one
        // function isn't the uint l of another.
        bool WholeName(string word, int at)
        {
            if (!declared.TryGetValue(word, out List<(int At, bool Whole)>? places))
                return false;
            bool whole = false;
            foreach ((int place, bool isWhole) in places)
            {
                if (place > at)
                    break;
                whole = isWhole;
            }
            return whole;
        }
        var intBodies = new List<(int Start, int End)>();
        foreach (Match match in IntFunction().Matches(code))
            intBodies.Add((match.Index + match.Length, SlangLint.ScopeEnd(code, match.Index + match.Length)));


        for (int at = 0; at < code.Length; at++)
        {
            if (code[at] != '/' || (at + 1 < code.Length && code[at + 1] is '=' or '/') || (at > 0 && code[at - 1] == '/'))
                continue;

            // The operand just before: a word not after a dot (a.b / 2 is a field, unknown here).
            int leftEnd = at;
            while (leftEnd > 0 && code[leftEnd - 1] is ' ' or '\t')
                leftEnd--;
            int leftStart = leftEnd;
            while (leftStart > 0 && (char.IsLetterOrDigit(code[leftStart - 1]) || code[leftStart - 1] == '_'))
                leftStart--;
            if (leftStart == leftEnd || (leftStart > 0 && code[leftStart - 1] == '.'))
                continue;

            // The operand just after: a word not followed by a call, a field or an index.
            int rightStart = at + 1;
            while (rightStart < code.Length && code[rightStart] is ' ' or '\t')
                rightStart++;
            int rightEnd = rightStart;
            while (rightEnd < code.Length && (char.IsLetterOrDigit(code[rightEnd]) || code[rightEnd] == '_'))
                rightEnd++;
            if (rightStart == rightEnd || (rightEnd < code.Length && code[rightEnd] is '.' or '(' or '['))
                continue;

            string left = code[leftStart..leftEnd], right = code[rightStart..rightEnd];
            bool Whole(string word) => WholeLiteral(word) || WholeName(word, leftStart);
            if (!Whole(left) || !Whole(right) || !WholeProduct(code, leftStart, Whole) || WantsInt(code, leftStart, w => WholeName(w, leftStart), intBodies))
                continue;

            (int line, int column) = SlangLint.Place(code, leftStart);
            string fix = WholeLiteral(left) ? $"{left.TrimEnd('u', 'U')}.0 / {right}" : $"float({left}) / {right}";
            yield return new SlangProblem(
                line, column,
                $"XS002 · {left} / {right} divides whole numbers, so the fraction is dropped; write {fix}",
                SlangSeverity.Warning, Rule: SlangRule.WholeDivision);
        }
    }

    /// <summary>
    /// Whether the factors before a division's left word (<c>2.0 * extent * k / n</c>: the
    /// <c>/</c> divides the whole product) are all whole numbers too; one that isn't a plain
    /// whole word (a float, a call, a bracket) makes the product unknown, so it's let be.
    /// </summary>
    private static bool WholeProduct(string code, int leftStart, Func<string, bool> whole)
    {
        int at = leftStart;
        while (true)
        {
            int op = at;
            while (op > 0 && code[op - 1] is ' ' or '\t')
                op--;
            if (op == 0 || code[op - 1] is not ('*' or '/' or '%') || (op > 1 && code[op - 2] == '/'))
                return true;
            int end = op - 1;
            while (end > 0 && code[end - 1] is ' ' or '\t')
                end--;
            int start = end;
            while (start > 0 && (char.IsLetterOrDigit(code[start - 1]) || code[start - 1] is '_' or '.'))
                start--;
            if (start == end || !whole(code[start..end]))
                return false;
            at = start;
        }
    }

    /// <summary>
    /// Whether the expression at an offset gives an int: inside an index's brackets or a for's
    /// header, the value of an int being declared or assigned, or what an int function returns.
    /// </summary>
    private static bool WantsInt(string code, int at, Func<string, bool> wholeName, List<(int Start, int End)> intBodies)
    {
        int square = 0, round = 0;
        int i = at - 1;
        for (; i >= 0 && code[i] is not (';' or '{' or '}'); i--)
        {
            if (code[i] == ']')
                square--;
            else if (code[i] == '[' && ++square > 0)
                return true;
            else if (code[i] == ')')
                round--;
            else if (code[i] == '(' && ++round > 0 && Regex.IsMatch(code[..i], @"\bfor\s*$"))
                return true;
        }

        // A for's header has ;s of its own: its condition and step sit after one.
        if (i >= 0 && code[i] == ';' && Regex.IsMatch(code[..(i + 1)], @"\bfor\s*\([^)]*$"))
            return true;

        string statement = code[(i + 1)..at].TrimStart();
        Match target = Regex.Match(statement, @"^(?:(?:static|const)\s+)*(?:(int|uint)\s+\w+|(\w+)(?:\s*\[[^\]]*\])?)\s*[+\-*%]?=(?!=)");
        if (target.Success && (target.Groups[1].Success || wholeName(target.Groups[2].Value)))
            return true;
        return statement.StartsWith("return", StringComparison.Ordinal) && intBodies.Exists(b => b.Start <= at && at < b.End);
    }
}
