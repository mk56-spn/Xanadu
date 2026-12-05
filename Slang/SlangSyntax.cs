using System.Collections.Generic;

namespace Xanadu.Slang;

/// <summary>What a piece of a line is, for its colour.</summary>
public enum TokenKind
{
    Plain,
    Keyword,
    Type,

    /// <summary>The width digits of a vector or matrix type (<c>float</c><b>3</b>, <c>float</c><b>4x4</b>), brighter as it grows.</summary>
    Width2,
    Width3,
    Width4,
    LibraryType,
    Namespace,
    Function,
    Number,
    Text,
    Attribute,

    /// <summary>An attribute the library declares (<c>[Default]</c>, <c>[Global]</c>), apart from Slang's own.</summary>
    LibraryAttribute,
    Comment,

    /// <summary>A type the code declares itself (<c>struct Death</c>), apart from the library's.</summary>
    CodeType,

    /// <summary>
    /// A name the code declares outside any body: a constant, a uniform, a stack's state. Never from <see cref="SlangSyntax.Tokens"/>:
    /// which places mean the global is a question of scope, answered by <see cref="SlangDeclared.Mark"/>.
    /// </summary>
    Global,

    /// <summary>A constant the library declares (<c>PI</c>, <c>particles.LINE</c>).</summary>
    LibraryConstant,

    /// <summary>A name right after a dot: a field, or a namespace's value (<c>d.position</c>, <c>particles.LINE</c>).</summary>
    Member,
}

/// <summary>A run of one kind in a line: columns [Start, End).</summary>
public readonly record struct Token(int Start, int End, TokenKind Kind);

/// <summary>
/// Splits one line of Slang into coloured runs. Line by line and forgiving: a
/// block comment is only recognised when it closes on its own line, and
/// anything it doesn't know is plain. Library types and namespaces come from
/// the library itself (<see cref="SlangHints"/>).
/// </summary>
public static class SlangSyntax
{
    private static readonly HashSet<string> Keywords =
    [
        "if", "else", "for", "while", "do", "return", "break", "continue", "discard", "switch", "case", "default",
        "let", "var", "const", "static", "uniform", "in", "out", "inout", "import", "module", "struct", "interface",
        "extension", "namespace", "public", "internal", "private", "true", "false", "this", "This", "enum", "typedef",
        "__init", "__exported",
    ];

    /// <summary>Whether <paramref name="word"/> is a Slang language keyword.</summary>
    public static bool IsKeyword(string word) => Keywords.Contains(word);

    /// <summary>Slang's own types (and the stage's), which completion offers too.</summary>
    public static IReadOnlySet<string> BuiltInTypes => Types;

    private static readonly HashSet<string> Types =
    [
        "void", "bool", "int", "uint", "half", "float", "double",
        "bool2", "bool3", "bool4", "int2", "int3", "int4", "uint2", "uint3", "uint4",
        "half2", "half3", "half4", "float2", "float3", "float4",
        "float2x2", "float3x3", "float4x4", "Sampler2D", "Texture2D", "SamplerState", "ConstantBuffer",
        "ItemInput", "ItemVaryings",
    ];

    public static List<Token> Tokens(
        string line, IReadOnlySet<string> libraryTypes, IReadOnlySet<string> namespaces, IReadOnlySet<string>? aliases = null,
        IReadOnlySet<string>? attributes = null, SlangDeclared? code = null, SlangHints? hints = null, bool xslang = false)
    {
        var tokens = new List<Token>();
        List<(int Start, int End)>? names = xslang ? XsWords.Names(line) : null;
        int i = 0;
        while (i < line.Length)
        {
            char c = line[i];
            int start = i;

            if (c == '/' && i + 1 < line.Length && line[i + 1] == '/')
            {
                tokens.Add(new Token(i, line.Length, TokenKind.Comment));
                break;
            }

            if (c == '/' && i + 1 < line.Length && line[i + 1] == '*')
            {
                int close = line.IndexOf("*/", i + 2, StringComparison.Ordinal);
                i = close < 0 ? line.Length : close + 2;
                tokens.Add(new Token(start, i, TokenKind.Comment));
                continue;
            }

            if (c == '"')
            {
                i++;
                while (i < line.Length && line[i] != '"')
                    i += line[i] == '\\' ? 2 : 1;
                i = Math.Min(line.Length, i + 1);
                tokens.Add(new Token(start, i, TokenKind.Text));
                continue;
            }

            // [Default(1)] and friends: the attribute's name in brackets, the library's apart from Slang's. A bracket
            // right after a name or a closing bracket is an index or a size (keys[n], live[CAP]), not an attribute.
            if (c == '[' && i + 1 < line.Length && char.IsLetter(line[i + 1]) && !Indexes(line, i))
            {
                int name = i + 1;
                while (name < line.Length && (char.IsLetterOrDigit(line[name]) || line[name] == '_'))
                    name++;
                bool ours = attributes is not null && attributes.Contains(line[(i + 1)..name]);
                tokens.Add(new Token(start, name, ours ? TokenKind.LibraryAttribute : TokenKind.Attribute));
                i = name;
                continue;
            }

            if (char.IsDigit(c) || (c == '.' && i + 1 < line.Length && char.IsDigit(line[i + 1])))
            {
                while (i < line.Length && (char.IsLetterOrDigit(line[i]) || line[i] == '.'))
                    i++;
                tokens.Add(new Token(start, i, TokenKind.Number));
                continue;
            }

            if (char.IsLetter(c) || c == '_')
            {
                while (i < line.Length && (char.IsLetterOrDigit(line[i]) || line[i] == '_'))
                    i++;
                string word = line[start..i];
                TokenKind kind = (names is null ? null : Xs(line, word, start, i, names))
                    ?? Classify(word, line, start, i, libraryTypes, namespaces, aliases, code ?? SlangDeclared.None, hints);
                int digits = kind == TokenKind.Type ? WidthStart(word) : -1;
                if (digits > 0)
                {
                    // float4: "float" as a type, "4" stepped by width, so 2, 3 and 4 tell apart at a glance.
                    tokens.Add(new Token(start, start + digits, TokenKind.Type));
                    tokens.Add(new Token(start + digits, i, Width(word[digits])));
                }
                else
                    tokens.Add(new Token(start, i, kind));
                continue;
            }

            i++;
        }

        return tokens;
    }

    /// <summary>Whether the bracket at <paramref name="at"/> sits right after a name, a ] or a ): an index, not an attribute.</summary>
    private static bool Indexes(string line, int at) =>
        at > 0 && (char.IsLetterOrDigit(line[at - 1]) || line[at - 1] is '_' or ']' or ')');

    /// <summary>What an XSlang word is where it stands (<see cref="XsWords.Kind"/>), or null for an ordinary name.</summary>
    private static TokenKind? Xs(string line, string word, int start, int end, List<(int Start, int End)> names)
    {
        int at = names.FindIndex(name => name.Start == start);
        if (at < 0)
            return null;
        string Text(int k) => line[names[k].Start..names[k].End];
        int next = end;
        while (next < line.Length && line[next] == ' ')
            next++;
        // after a, b: the systems named, back over the commas to the after.
        int back = at;
        while (back > 0 && line[names[back - 1].End..names[back].Start].Trim() == ",")
            back--;
        if (back > 0 && Text(back - 1) == "after")
            return TokenKind.Function;
        return XsWords.Kind(word, at > 0 ? Text(at - 1) : null, at + 1 < names.Count ? Text(at + 1) : null,
            next < line.Length ? line[next] : '\0', Text(0), w => names.Exists(name => line[name.Start..name.End] == w));
    }

    /// <summary>Where a vector or matrix type's width starts (5 in <c>float4</c>), or -1 for a type without one.</summary>
    private static int WidthStart(string type)
    {
        int digits = type.Length;
        while (digits > 0 && (char.IsDigit(type[digits - 1]) || type[digits - 1] == 'x'))
            digits--;
        return digits > 0 && digits < type.Length && char.IsDigit(type[digits]) ? digits : -1;
    }

    private static TokenKind Width(char first) => first switch
    {
        '2' => TokenKind.Width2,
        '3' => TokenKind.Width3,
        _ => TokenKind.Width4,
    };

    private static TokenKind Classify(
        string word, string line, int start, int end, IReadOnlySet<string> libraryTypes, IReadOnlySet<string> namespaces, IReadOnlySet<string>? aliases,
        SlangDeclared code, SlangHints? hints)
    {
        if (Keywords.Contains(word))
            return TokenKind.Keyword;
        // An alias (colour) is another name for a built-in type, so it looks like one.
        if (Types.Contains(word) || aliases?.Contains(word) == true)
            return TokenKind.Type;
        if (libraryTypes.Contains(word))
            return TokenKind.LibraryType;
        if (code.Types.Contains(word))
            return TokenKind.CodeType;

        int next = end;
        while (next < line.Length && line[next] == ' ')
            next++;
        if (next < line.Length && line[next] == '.' && namespaces.Contains(word))
            return TokenKind.Namespace;
        if (next < line.Length && line[next] == '(')
            return TokenKind.Function;

        int before = start - 1;
        while (before >= 0 && line[before] == ' ')
            before--;
        bool member = before >= 0 && line[before] == '.';
        if (hints is not null && (member ? hints.MemberConstants : hints.Constants).Contains(word))
            return TokenKind.LibraryConstant;
        if (member)
            return TokenKind.Member;
        return TokenKind.Plain;
    }
}
