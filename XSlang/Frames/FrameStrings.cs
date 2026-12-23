using System.Globalization;
using System.Text;

namespace XSlang.Frames;

/// <summary>A literal as written, quotes and all, and the constant it became.</summary>
internal sealed record NamedString(string Written, string Name, int Line, string Constant);

/// <summary>
/// Text in code (Docs/xslang/frame-lists.md §5.6): <c>textAdd(t, "COMBO ")</c> and character literals <c>'a'</c>.
/// Each double-quoted literal is a constant <c>Characters</c>, its code points, under a name no longer than the literal;
/// each single-quoted literal is its code point, written in place or as a constant when its digits don't fit.
/// Every span stays where it was.
/// </summary>
internal sealed class FrameStrings(FrameProgram program)
{
    /// <summary>Characters a literal holds, as the header's <c>Characters</c> says again (SpineAbi).</summary>
    private const int Most = 64;

    private const string Digits = "0123456789abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ";

    private readonly HashSet<string> _taken = [.. program.Modules.SelectMany(m => m.File.Tokens).Where(t => t.IsWord).Select(t => t.Text)];

    /// <summary>Every problem a module's literals have.</summary>
    public static void Check(FrameProgram program, FrameModule module)
    {
        foreach (Token token in Literals(module))
            if (Points(token) is (_, { } problem))
                program.Problem(module, token.Line, problem);
    }

    /// <summary><paramref name="text"/>, the module's, with its literals named; and each name with the constant it stands for.</summary>
    public (string Text, IReadOnlyList<NamedString> Constants) Named(FrameModule module, string text)
    {
        Token[] literals = [.. Literals(module)];
        Dictionary<string, string> names = new(StringComparer.Ordinal);
        List<NamedString> constants = [];
        // Assign shortest literals first so "" (length 2) always fits a 2-character name even in large modules.
        foreach (Token token in literals.Where(IsString).DistinctBy(t => t.Text).OrderBy(t => t.Text.Length).ThenBy(t => t.Start))
        {
            string name = Name(token.Text.Length);
            names[token.Text] = name;
            uint[] points = Points(token).Points!;
            constants.Add(new NamedString(token.Text, name, token.Line, $"public static const Characters {name} = {{ {points.Length}u, {{ {string.Join(", ", points.Concat(new uint[Most - points.Length]).Select(p => $"{p}u"))} }} }};"));
        }

        char[] named = text.ToCharArray();
        foreach (Token token in literals)
        {
            string replacement;
            if (IsString(token))
            {
                replacement = names[token.Text];
            }
            else
            {
                uint point = Points(token).Points![0];
                string digits = point.ToString(CultureInfo.InvariantCulture);
                if (digits.Length <= token.End - token.Start)
                    replacement = digits;
                else if (!names.TryGetValue(token.Text, out replacement!))
                {
                    replacement = names[token.Text] = Name(token.End - token.Start);
                    constants.Add(new NamedString(token.Text, replacement, token.Line, $"public static const uint {replacement} = {point}u;"));
                }
            }

            Span<char> place = named.AsSpan(token.Start, token.End - token.Start);
            place.Fill(' ');
            replacement.CopyTo(place);
        }

        return (new string(named), constants);
    }

    /// <summary>A prefab's argument, read before its literals were named, with their names or code points in it.</summary>
    public static string InArgument(FrameModule module, string argument)
    {
        if (!argument.Contains('"') && !argument.Contains('\''))
            return argument;
        var sb = new StringBuilder();
        int at = 0;
        foreach (Token token in Lexer.Read(argument, module.File.Label, []).Where(IsLiteral))
        {
            string? with = module.Strings.FirstOrDefault(s => s.Written == token.Text)?.Name
                ?? (IsChar(token) && Points(token).Points is [var cp] ? $"{cp}u" : null);
            if (with is null)
                continue;
            sb.Append(argument, at, token.Start - at).Append(with);
            at = token.End;
        }

        return sb.Append(argument, at, argument.Length - at).ToString();
    }

    private static IEnumerable<Token> Literals(FrameModule module)
    {
        Span[] bundles = [.. module.File.Items.Where(i => i is PrefabItem or SingletonItem).Select(i => i.At)];
        // A constant may hold words, such as a table of buttons.
        bundles = [.. bundles, .. module.File.Items.OfType<SlangItem>().Where(i => IsConstant(module, i)).Select(i => i.At)];
        Span[] charScopes = [.. module.File.Items.Where(i => i is ComponentItem or EventItem or RelationItem or SlangItem).Select(i => i.At)];
        return module.File.Items.OfType<FunctionItem>().SelectMany(f => module.File.Tokens.Take(f.BodyTokens)).Where(IsLiteral)
            .Concat(module.File.Tokens.Where(t => IsLiteral(t) && bundles.Any(b => t.Start >= b.Start && t.End <= b.End)))
            .Concat(module.File.Tokens.Where(t => IsChar(t) && charScopes.Any(s => t.Start >= s.Start && t.End <= s.End)))
            .DistinctBy(t => t.Start);
    }

    /// <summary>Whether an item is <c>const T name = …;</c>, with <c>public</c> or <c>static</c> before it or not.</summary>
    private static bool IsConstant(FrameModule module, SlangItem item) =>
        module.File.Tokens.SkipWhile(t => t.Start < item.At.Start).SkipWhile(t => t.Is("public") || t.Is("static")).FirstOrDefault().Is("const");

    private static bool IsString(Token token) => token.Kind == TokenKind.String && token.Text[0] == '"';

    private static bool IsChar(Token token) => token.Kind == TokenKind.String && token.Text[0] == '\'';

    private static bool IsLiteral(Token token) => token.Kind == TokenKind.String && token.Text[0] is '"' or '\'';

    private static (uint[]? Points, string? Problem) Points(Token token)
    {
        List<byte> bytes = [];
        if (StringLiterals.Decode(token.Text, bytes) is { } problem)
            return (null, $"{token.Text}: {problem}");
        uint[] points = [.. Encoding.UTF8.GetString([.. bytes]).EnumerateRunes().Select(r => (uint)r.Value)];
        if (IsChar(token))
            return points.Length == 0 ? (null, "an empty character literal holds nothing")
                : points.Length > 1 ? (null, $"a character literal holds one character, and this is {points.Length}") : (points, null);
        return points.Length > Most ? (null, $"a string holds {Most} characters, and this is {points.Length}") : (points, null);
    }

    /// <summary>A name nothing in the program has, of at most <paramref name="length"/> characters (two or more).</summary>
    private string Name(int length)
    {
        for (int width = Math.Min(length - 1, 3); width >= 1; width--)
        {
            long lo = width == 1 ? 0 : Pow(Digits.Length, width - 1);
            long hi = Pow(Digits.Length, width);
            for (long n = lo; n < hi; n++)
            {
                string digits = "";
                for (long rest = n; digits.Length == 0 || rest > 0; rest /= Digits.Length)
                    digits = Digits[(int)(rest % Digits.Length)] + digits;
                string name = "_" + digits;
                if (_taken.Add(name))
                    return name;
            }
        }

        throw new InvalidOperationException("frame strings: more short literals than short names");
    }

    private static long Pow(int b, int e)
    {
        long r = 1;
        for (int i = 0; i < e; i++) r *= b;
        return r;
    }
}
