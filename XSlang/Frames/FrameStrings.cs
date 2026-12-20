using System.Text;

namespace XSlang.Frames;

/// <summary>A literal as written, quotes and all, and the constant it became.</summary>
internal sealed record NamedString(string Written, string Name, int Line, string Constant);

/// <summary>
/// Text in code (Docs/xslang/frame-lists.md §5.6): <c>textAdd(t, "COMBO ")</c>. Each literal in a function's body, or given to a prefab's or singleton's part, is a constant
/// <c>Characters</c>, its code points, under a name no longer than the literal, so it takes the literal's place in the
/// module's text and every span stays where it was.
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
        Dictionary<string, string> names = new(StringComparer.Ordinal);
        List<NamedString> constants = [];
        char[] named = text.ToCharArray();
        foreach (Token token in Literals(module))
        {
            if (!names.TryGetValue(token.Text, out string? name))
            {
                names[token.Text] = name = Name(token.Text.Length);
                uint[] points = Points(token).Points!;
                constants.Add(new NamedString(token.Text, name, token.Line, $"public static const Characters {name} = {{ {points.Length}u, {{ {string.Join(", ", points.Concat(new uint[Most - points.Length]).Select(p => $"{p}u"))} }} }};"));
            }

            Span<char> place = named.AsSpan(token.Start, token.End - token.Start);
            place.Fill(' ');
            name.CopyTo(place);
        }

        return (new string(named), constants);
    }

    /// <summary>A prefab's argument, read before its literals were named, with their names in it.</summary>
    public static string InArgument(FrameModule module, string argument)
    {
        if (module.Strings.Count == 0 || !argument.Contains('"'))
            return argument;
        var sb = new StringBuilder();
        int at = 0;
        foreach (Token token in Lexer.Read(argument, module.File.Label, []).Where(IsLiteral))
        {
            sb.Append(argument, at, token.Start - at).Append(module.Strings.First(s => s.Written == token.Text).Name);
            at = token.End;
        }

        return sb.Append(argument, at, argument.Length - at).ToString();
    }

    private static IEnumerable<Token> Literals(FrameModule module)
    {
        Span[] bundles = [.. module.File.Items.Where(i => i is PrefabItem or SingletonItem).Select(i => i.At)];
        return module.File.Items.OfType<FunctionItem>().SelectMany(f => module.File.Tokens.Take(f.BodyTokens))
            .Concat(module.File.Tokens.Where(t => bundles.Any(b => t.Start >= b.Start && t.End <= b.End))).Where(IsLiteral);
    }

    private static bool IsLiteral(Token token) => token.Kind == TokenKind.String && token.Text[0] == '"';

    private static (uint[]? Points, string? Problem) Points(Token token)
    {
        List<byte> bytes = [];
        if (StringLiterals.Decode(token.Text, bytes) is { } problem)
            return (null, $"{token.Text}: {problem}");
        uint[] points = [.. Encoding.UTF8.GetString([.. bytes]).EnumerateRunes().Select(r => (uint)r.Value)];
        return points.Length == 0 ? (null, "an empty string says nothing: leave it out")
            : points.Length > Most ? (null, $"a string holds {Most} characters, and this is {points.Length}") : (points, null);
    }

    /// <summary>A name nothing in the program has, of at most <paramref name="length"/> characters (three or more).</summary>
    private string Name(int length)
    {
        for (int n = 0; ; n++)
        {
            string digits = "";
            for (int rest = n; digits.Length == 0 || rest > 0; rest /= Digits.Length)
                digits = Digits[rest % Digits.Length] + digits;
            string name = "_" + digits;
            if (name.Length > length)
                throw new InvalidOperationException("frame strings: more short literals than short names");
            if (_taken.Add(name))
                return name;
        }
    }
}
