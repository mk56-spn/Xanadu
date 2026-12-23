using System.Collections.Generic;
using XSlang;
using XSlang.Compiler;
using XsToken = XSlang.Token;

namespace Xanadu.Slang.Spine;

/// <summary>
/// Whole-number constant expressions a plan needs on the CPU (a list's capacity, an outbox's rows): integer literals,
/// <c>const</c> names from the plan's helpers, <c>+ - * / &lt;&lt;</c> and parentheses.
/// </summary>
internal sealed class SpineConstants
{
    private readonly Dictionary<string, long> _known = new(StringComparer.Ordinal);
    private readonly List<(string Name, string Expression)> _waiting = [];

    public SpineConstants(IEnumerable<SpineHelper> helpers)
    {
        foreach (SpineHelper helper in helpers)
            Collect(helper.Text);
        // Modules that use each other can each name the other's constants, so there is no order that has them all.
        while (_waiting.RemoveAll(one => Evaluate(one.Expression) is { } value && _known.TryAdd(one.Name, value)) > 0) { }
    }

    /// <summary>The expression's value; null when it names something unknown or isn't whole.</summary>
    public long? Evaluate(string? expression)
    {
        if (string.IsNullOrWhiteSpace(expression))
            return null;
        List<XsToken> tokens = Lexer.Read(expression, "<const>");
        int at = 0;
        long? value = BitOr(tokens, ref at);
        return at == tokens.Count ? value : null;
    }

    /// <summary><c>[static] const uint Name = expr[, Name2 = expr2];</c> anywhere in a helper's text, in order. One that uses a name not known yet waits.</summary>
    private void Collect(string text)
    {
        List<XsToken> tokens = Lexer.Read(text, "<helpers>");
        for (int k = 0; k + 3 < tokens.Count; k++)
        {
            if (!tokens[k].Is("const") || !tokens[k + 1].IsWord)
                continue;
            int i = k + 2;
            while (i < tokens.Count && tokens[i].IsWord)
            {
                string name = tokens[i].Text;
                i++;
                int exprStart = -1;
                if (i < tokens.Count && tokens[i].Is("="))
                    exprStart = ++i;
                int depth = 0;
                while (i < tokens.Count && (depth > 0 || !tokens[i].Is(",") && !tokens[i].Is(";")))
                {
                    if (tokens[i].Is("(") || tokens[i].Is("[") || tokens[i].Is("{")) depth++;
                    else if (tokens[i].Is(")") || tokens[i].Is("]") || tokens[i].Is("}")) depth = Math.Max(0, depth - 1);
                    i++;
                }
                if (exprStart >= 0 && exprStart < i && i < tokens.Count)
                {
                    string expression = text[tokens[exprStart].Start..tokens[i].Start];
                    if (Evaluate(expression) is { } value)
                        _known[name] = value;
                    else
                        _waiting.Add((name, expression));
                }

                if (i >= tokens.Count || tokens[i].Is(";"))
                    break;
                i++;
            }
            k = i;
        }
    }

    private long? BitOr(List<XsToken> t, ref int at)
    {
        long? left = BitXor(t, ref at);
        while (left is not null && at < t.Count && t[at].Is("|"))
        {
            at++;
            long? right = BitXor(t, ref at);
            left = right is null ? null : left | right;
        }
        return left;
    }

    private long? BitXor(List<XsToken> t, ref int at)
    {
        long? left = BitAnd(t, ref at);
        while (left is not null && at < t.Count && t[at].Is("^"))
        {
            at++;
            long? right = BitAnd(t, ref at);
            left = right is null ? null : left ^ right;
        }
        return left;
    }

    private long? BitAnd(List<XsToken> t, ref int at)
    {
        long? left = Sum(t, ref at);
        while (left is not null && at < t.Count && t[at].Is("&"))
        {
            at++;
            long? right = Sum(t, ref at);
            left = right is null ? null : left & right;
        }
        return left;
    }

    private long? Sum(List<XsToken> t, ref int at)
    {
        long? left = Shift(t, ref at);
        while (left is not null && at < t.Count && (t[at].Is("+") || t[at].Is("-")))
        {
            bool plus = t[at++].Is("+");
            long? right = Shift(t, ref at);
            left = right is null ? null : plus ? left + right : left - right;
        }

        return left;
    }

    private long? Shift(List<XsToken> t, ref int at)
    {
        long? left = Product(t, ref at);
        while (left is not null && at < t.Count)
        {
            if (t[at].Is("<<") || (at + 1 < t.Count && t[at].Is("<") && t[at + 1].Is("<")))
            {
                at += t[at].Is("<<") ? 1 : 2;
                long? right = Product(t, ref at);
                left = right is null ? null : left << (int)right;
            }
            else if (t[at].Is(">>") || (at + 1 < t.Count && t[at].Is(">") && t[at + 1].Is(">")))
            {
                at += t[at].Is(">>") ? 1 : 2;
                long? right = Product(t, ref at);
                left = right is null ? null : left >> (int)right;
            }
            else
            {
                break;
            }
        }

        return left;
    }

    private long? Product(List<XsToken> t, ref int at)
    {
        long? left = Atom(t, ref at);
        while (left is not null && at < t.Count && (t[at].Is("*") || t[at].Is("/") || t[at].Is("%")))
        {
            string op = t[at++].Text;
            long? right = Atom(t, ref at);
            left = right is null || (op is "/" or "%" && right == 0) ? null
                : op == "*" ? left * right : op == "/" ? left / right : left % right;
        }

        return left;
    }

    private long? Atom(List<XsToken> t, ref int at)
    {
        if (at >= t.Count)
            return null;
        XsToken token = t[at++];
        if (token.Is("-"))
            return Atom(t, ref at) is { } neg ? -neg : null;
        if (token.Is("+"))
            return Atom(t, ref at);
        if (token.Is("~"))
            return Atom(t, ref at) is { } inv ? ~inv : null;
        if (token.Is("("))
        {
            long? inner = BitOr(t, ref at);
            if (at >= t.Count || !t[at].Is(")"))
                return null;
            at++;
            return inner;
        }

        if (token.IsWord && at < t.Count && t[at].Is("("))
            return Call(token.Text, t, ref at);

        string text = token.Text.TrimEnd('u', 'U');
        if (text.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
            && long.TryParse(text[2..], System.Globalization.NumberStyles.HexNumber, null, out long hex))
            return hex;
        if (long.TryParse(text, out long literal))
            return literal;
        return _known.TryGetValue(token.Text, out long known) ? known : null;
    }

    private long? Call(string name, List<XsToken> t, ref int at)
    {
        at++; // '('
        List<long> args = [];
        while (at < t.Count && !t[at].Is(")"))
        {
            long? arg = BitOr(t, ref at);
            if (arg is null)
                return null;
            args.Add(arg.Value);
            if (at < t.Count && t[at].Is(","))
                at++;
            else
                break;
        }

        if (at >= t.Count || !t[at].Is(")"))
            return null;
        at++;
        return name switch
        {
            "max" when args.Count == 2 => Math.Max(args[0], args[1]),
            "min" when args.Count == 2 => Math.Min(args[0], args[1]),
            "clamp" when args.Count == 3 => Math.Clamp(args[0], args[1], args[2]),
            "abs" when args.Count == 1 => Math.Abs(args[0]),
            _ => null,
        };
    }
}
