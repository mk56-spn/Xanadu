using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using XSlang;
using XsKind = XSlang.TokenKind;
using XsToken = XSlang.Token;

namespace Xanadu.Slang.Spine;

/// <summary>
/// The values of components written many times over, each kind of writing once: a loop goes over a table of parts and a
/// <c>switch</c> writes the one a row says. Two values are one kind when they differ only in the numbers and the strings
/// written in them; those are the row's arguments, in a table too. A scene of a hundred entities takes the driver as long
/// as the dozen kinds of part it is made of.
/// </summary>
/// <param name="words">The names of the plan's string literals (<see cref="SpineNames.Words"/>).</param>
internal sealed class SpinePartCases(IReadOnlySet<string> words)
{
    /// <summary>What a hole is read as: a whole number, an unsigned one, a fraction, or a string literal.</summary>
    private enum Hole { Int, Uint, Float, Words }

    private sealed class Kind(string component, List<string> pieces, List<string> letters, int line)
    {
        public string Component => component;
        /// <summary>The text around its holes: one more than there are holes.</summary>
        public List<string> Pieces => pieces;
        public List<string> Letters => letters;
        public int Line => line;
        /// <summary>Each value's holes, as written.</summary>
        public List<string[]> Values { get; } = [];
        /// <summary>The holes that differ from one value to another, in order.</summary>
        public int[] Differing => [.. Enumerable.Range(0, letters.Count).Where(h => Values.Any(v => v[h] != Values[0][h]))];
    }

    /// <summary>One component's value: its kind and which of the kind's values it is.</summary>
    public readonly record struct Value(int Case, int Row);

    private readonly List<Kind> _kinds = [];
    private readonly Dictionary<string, int> _byText = [];
    private readonly List<string> _words = [];
    private readonly List<uint> _arguments = [];

    /// <summary>The words table's and the arguments table's declarations, once every value's arguments have been asked for.</summary>
    public string Tables =>
        $"static const uint _args[{_arguments.Count + 1}] = {{ {string.Concat(_arguments.Select(a => $"0x{a:X}u, "))}0u }}; " +
        (_words.Count == 0 ? "" : $"static const Characters _words[{_words.Count}] = {{ {string.Join(", ", _words)} }}; ");

    /// <param name="line">The line it is written on, for the errors in it.</param>
    public Value Add(string component, string arguments, int line)
    {
        List<XsToken> tokens = Lexer.Read(arguments, "<spine-part>");
        // A comparison can't be told from a generic's arguments, whose numbers must stay as they are.
        bool whole = tokens.Any(t => t.Is("<") || t.Is("["));
        List<string> pieces = [], letters = [], holes = [];
        int from = 0;
        Stack<string> callers = new([""]);
        for (int k = 0; k < tokens.Count; k++)
        {
            XsToken token = tokens[k];
            if (token.Is("(") || token.Is("{"))
                callers.Push(k > 0 && token.Is("(") ? tokens[k - 1].Text : "(");
            else if ((token.Is(")") || token.Is("}")) && callers.Count > 1)
                callers.Pop();
            if (whole)
                continue;

            // An argument all by itself: nothing before it but what starts one, nothing after it but what ends one.
            bool signed = token.Is("-") && k + 1 < tokens.Count && tokens[k + 1].Kind == XsKind.Number && Starts(tokens, k);
            int at = signed ? k + 1 : k;
            string? letter = tokens[at].Kind == XsKind.Number && NumberOf(tokens[at].Text) is { } number
                ? Starts(tokens, k) && Ends(tokens, at) && number.Hole != Hole.Uint && callers.Peek() is "" or "float2" or "float3" or "float4" ? "n" : number.Hole.ToString()
                : words.Contains(token.Text) ? nameof(Hole.Words) : null;
            if (letter is null)
                continue;
            pieces.Add(arguments[from..token.Start]);
            letters.Add(letter);
            holes.Add((signed ? "-" : "") + tokens[at].Text);
            from = tokens[at].End;
            k = at;
        }

        pieces.Add(arguments[from..]);
        string text = $"{component}({string.Join('\u0001', pieces.Zip([.. letters, ""], (p, l) => string.Join(' ', p.Split((char[]?)null, System.StringSplitOptions.RemoveEmptyEntries)) + "\u0002" + l))}";
        if (!_byText.TryGetValue(text, out int index))
        {
            _byText[text] = index = _kinds.Count;
            _kinds.Add(new Kind(component, pieces, letters, line));
        }

        _kinds[index].Values.Add([.. holes]);
        return new Value(index, _kinds[index].Values.Count - 1);
    }

    /// <summary>How many arguments a value of the case takes, once every value is added.</summary>
    public int Width(int of) => _kinds[of].Differing.Length;

    /// <summary>Puts a value's arguments at the arguments table's end.</summary>
    public void Write(Value value)
    {
        Kind kind = _kinds[value.Case];
        foreach (int hole in kind.Differing)
            _arguments.Add(Bits(kind.Values[value.Row][hole], TypeOf(kind, hole)));
    }

    /// <summary>Where the arguments table ends now.</summary>
    public uint ArgumentsAt => (uint)_arguments.Count;

    /// <summary>
    /// The <c>switch</c> over <paramref name="on"/>: a case writes its value to <c>_to</c>, reading its arguments from
    /// <c>_args[_a]</c> on. Each stands on the line its first value was written on, <paramref name="line"/> being the one it starts on.
    /// </summary>
    public string Switch(string on, ref int line)
    {
        var sb = new StringBuilder($"switch ({on}) {{ default: break; ");
        for (int i = 0; i < _kinds.Count; i++)
        {
            Kind kind = _kinds[i];
            int[] differing = kind.Differing;
            var arguments = new StringBuilder(kind.Pieces[0]);
            for (int h = 0; h < kind.Letters.Count; h++)
            {
                int at = System.Array.IndexOf(differing, h);
                arguments.Append(at < 0 ? kind.Values[0][h] : Read(TypeOf(kind, h), at)).Append(kind.Pieces[h + 1]);
            }

            string value = $"case {i}u: {{ {SpineStructInit.Lower(kind.Component, arguments.ToString().Trim())} *({kind.Component}*)_to = _av; break; }} ";
            if (kind.Line > line)
                sb.Append('\n', kind.Line - line);
            line = System.Math.Max(line, kind.Line) + value.Count(c => c == '\n');
            sb.Append(value);
        }

        return sb.Append("} ").ToString();
    }

    private static bool Starts(List<XsToken> tokens, int k) => k == 0 || tokens[k - 1].Text is "(" or "," or ":" or "{" or "=";

    private static bool Ends(List<XsToken> tokens, int k) => k + 1 == tokens.Count || tokens[k + 1].Text is ")" or "," or "}";

    private static Hole TypeOf(Kind kind, int hole) => kind.Letters[hole] != "n" ? System.Enum.Parse<Hole>(kind.Letters[hole])
        : kind.Values.Any(v => NumberOf(v[hole].TrimStart('-'))!.Value.Hole == Hole.Float) ? Hole.Float : Hole.Int;

    private static string Read(Hole type, int at) => type switch
    {
        Hole.Float => $"asfloat(_args[_a + {at}u])",
        Hole.Int => $"int(_args[_a + {at}u])",
        Hole.Words => $"_words[_args[_a + {at}u]]",
        _ => $"_args[_a + {at}u]",
    };

    private uint Bits(string text, Hole type)
    {
        if (type == Hole.Words)
        {
            if (!_words.Contains(text))
                _words.Add(text);
            return (uint)_words.IndexOf(text);
        }

        bool negative = text.StartsWith('-');
        double number = NumberOf(text.TrimStart('-'))!.Value.Is;
        number = negative ? -number : number;
        return type == Hole.Float ? System.BitConverter.SingleToUInt32Bits((float)number) : unchecked((uint)(long)number);
    }

    /// <summary>What a number literal is; null for one kept as it is written (a half, a 64-bit one).</summary>
    private static (Hole Hole, double Is)? NumberOf(string text)
    {
        string lower = text.ToLowerInvariant();
        bool hex = lower.StartsWith("0x", System.StringComparison.Ordinal);
        bool unsigned = lower.EndsWith('u');
        string digits = unsigned ? lower[..^1] : lower;
        if (hex)
            return uint.TryParse(digits.AsSpan(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint bits)
                ? (unsigned || bits > int.MaxValue ? Hole.Uint : Hole.Int, bits) : null;
        if (uint.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out uint number) && (digits.Length == 1 || digits[0] != '0'))
            return (unsigned || number > int.MaxValue ? Hole.Uint : Hole.Int, number);
        string fraction = lower.EndsWith('f') ? lower[..^1] : lower;
        return !unsigned && lower.AsSpan().IndexOfAny('.', 'e', 'f') >= 0
            && float.TryParse(fraction, NumberStyles.AllowDecimalPoint | NumberStyles.AllowExponent, CultureInfo.InvariantCulture, out float real) ? (Hole.Float, real) : null;
    }
}
