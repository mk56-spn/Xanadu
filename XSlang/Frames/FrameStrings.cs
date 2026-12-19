using System.Text;

namespace XSlang.Frames;

/// <summary>
/// Text in code (Docs/xslang/frame-lists.md §5.6): <c>textPut(t, "COMBO ")</c>. Each literal in a function's body is a constant
/// <c>Characters</c>, its code points, under a name no longer than the literal, so it takes the literal's place in the
/// module's text and every span stays where it was.
/// </summary>
internal sealed class FrameStrings(FrameProgram program)
{
    /// <summary>Characters a literal holds, as the header's <c>Characters</c> says again (SpineAbi).</summary>
    private const int Most = 64;

    private const string Digits = "0123456789abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ";

    private readonly HashSet<string> _taken = [.. program.Modules.SelectMany(m => m.File.Tokens).Where(t => t.IsWord).Select(t => t.Text)];

    /// <summary>Every problem a literal of a function's body has.</summary>
    public static void Check(FrameProgram program, FrameModule module)
    {
        foreach (Token token in Literals(module))
            if (Points(token) is (_, { } problem))
                program.Problem(module, token.Line, problem);
    }

    /// <summary><paramref name="text"/>, the module's, with its literals named; and each name with the constant it stands for.</summary>
    public (string Text, IReadOnlyList<(string Name, int Line, string Constant)> Constants) Named(FrameModule module, string text)
    {
        Dictionary<string, string> names = new(StringComparer.Ordinal);
        List<(string, int, string)> constants = [];
        char[] named = text.ToCharArray();
        foreach (Token token in Literals(module))
        {
            if (!names.TryGetValue(token.Text, out string? name))
            {
                names[token.Text] = name = Name(token.Text.Length);
                uint[] points = Points(token).Points!;
                constants.Add((name, token.Line, $"static const Characters {name} = {{ {points.Length}u, {{ {string.Join(", ", points.Concat(new uint[Most - points.Length]).Select(p => $"{p}u"))} }} }};"));
            }

            Span<char> place = named.AsSpan(token.Start, token.End - token.Start);
            place.Fill(' ');
            name.CopyTo(place);
        }

        return (new string(named), constants);
    }

    private static IEnumerable<Token> Literals(FrameModule module) => module.File.Items.OfType<FunctionItem>()
        .SelectMany(f => module.File.Tokens.Take(f.BodyTokens)).Where(t => t.Kind == TokenKind.String && t.Text[0] == '"');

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
