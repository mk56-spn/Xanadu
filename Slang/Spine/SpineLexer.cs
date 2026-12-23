using System;
using System.Collections.Generic;

namespace Xanadu.Slang.Spine;

/// <summary>Just enough of Slang to cut a generated source into its declarations and words (<see cref="SpineParts"/>).</summary>
internal static class SpineLexer
{
    /// <summary>
    /// The declaration at <paramref name="at"/>, which moves past it: from its first character to its last, and where the
    /// <c>#line</c> over it starts, or -1. <paramref name="line"/> is the <c>#line</c> that holds there.
    /// </summary>
    public static (int Line, int Start, int End)? Next(string text, ref int at, ref int line)
    {
        int start = at, depth = 0;
        bool begun = false;
        for (int i = at; i < text.Length;)
        {
            char c = text[i];
            if (Skip(text, i) is var past && past > i)
            {
                begun |= c is '"' or '\'';
                i = past;
                continue;
            }
            if (c == '#' && !begun)
            {
                int end = text.IndexOf('\n', i);
                end = end < 0 ? text.Length : end + 1;
                line = text.AsSpan(i, end - i).Contains("line default", StringComparison.Ordinal) ? -1 : i;
                start = i = end;
                continue;
            }
            begun |= !char.IsWhiteSpace(c);
            if (c is '{' or '(' or '[')
                depth++;
            else if (c is '}' or ')' or ']')
                depth--;
            i++;
            if (depth > 0 || c is not ('}' or ';'))
                continue;
            // A struct's own semicolon is its last character.
            int after = i;
            while (c == '}' && after < text.Length && char.IsWhiteSpace(text[after]))
                after++;
            at = c == '}' && after < text.Length && text[after] == ';' ? after + 1 : i;
            return (line, start, at);
        }
        at = text.Length;
        return null;
    }

    /// <summary>The names a declaration gives, into <paramref name="names"/>; false when it is needed without being named.</summary>
    public static bool Names(ReadOnlySpan<char> part, List<string> names)
    {
        string text = part.ToString();
        int depth = 0;
        bool body = text.EndsWith('}'), kind = false, value = false;
        string last = "", beforeAngle = "";
        int angle = 0;
        foreach ((int start, int end, bool word) in Tokens(text))
        {
            if (start == end)
                continue;
            if (word)
            {
                if (depth > 0)
                    continue;
                string s = text[start..end];
                if (kind)
                {
                    names.Add(s);
                    return true;
                }
                if (s == "operator")
                    return false;
                kind = s is "struct" or "enum" or "interface" or "extension" or "namespace" or "class" or "cbuffer";
                last = s;
                continue;
            }
            char c = text[start];
            if (kind && c == '<')
                return false; // an extension of every type that fits
            if (depth == 0 && !value && c == '<' && angle++ == 0)
                beforeAngle = last;
            else if (depth == 0 && !value && c == '>' && angle > 0 && --angle == 0 && body)
                last = beforeAngle;
            else if (depth == 0 && angle == 0)
            {
                // A function or property is the word before its brackets; the rest, each word before what may follow a name.
                if (body ? c is '(' or '{' : !value && c is '=' or ',' or ';' or '[' or ':' or '(')
                {
                    if (last.Length > 0)
                        names.Add(last);
                    if (body && last.Length > 0)
                        return true;
                    last = "";
                }
                value = c == '=' || (value && c != ',');
            }
            if (c is '{' or '(' or '[')
                depth++;
            else if (c is '}' or ')' or ']')
                depth--;
        }
        return names.Count > 0;
    }

    /// <summary>
    /// A text's tokens: words (numbers among them), other characters one by one, strings whole, and an empty one for a
    /// run of space; no comments and no <c>#line</c>s.
    /// </summary>
    public static IEnumerable<(int Start, int End, bool Word)> Tokens(string text)
    {
        for (int i = 0; i < text.Length;)
        {
            char c = text[i];
            int start = i;
            if (char.IsAsciiLetterOrDigit(c) || c == '_')
            {
                while (i < text.Length && (char.IsAsciiLetterOrDigit(text[i]) || text[i] == '_'))
                    i++;
                yield return (start, i, true);
                continue;
            }
            int past = Skip(text, i);
            if (past > i && c != '/')
            {
                yield return (i, past, false);
                i = past;
                continue;
            }
            if (past > i || char.IsWhiteSpace(c) || c == '#')
            {
                // Comments, space and directives together are one space.
                while (i < text.Length && (char.IsWhiteSpace(text[i]) || text[i] is '/' or '#'))
                {
                    if (text[i] == '#')
                        i = text.IndexOf('\n', i) is var end && end < 0 ? text.Length : end;
                    else if (text[i] == '/' && Skip(text, i) is var comment)
                    {
                        if (comment == i)
                            break;
                        i = comment;
                    }
                    else
                        i++;
                }
                yield return (start, start, false);
                continue;
            }
            yield return (i, ++i, false);
        }
    }

    /// <summary>Past the comment, string or character at <paramref name="i"/>; <paramref name="i"/> itself where there is none.</summary>
    private static int Skip(string text, int i)
    {
        char c = text[i];
        if (c == '/' && i + 1 < text.Length && text[i + 1] is '/' or '*')
        {
            int end = text[i + 1] == '/' ? text.IndexOf('\n', i) : text.IndexOf("*/", i + 2, StringComparison.Ordinal);
            return end < 0 ? text.Length : text[i + 1] == '/' ? end : end + 2;
        }
        if (c is not ('"' or '\''))
            return i;
        int at = i + 1;
        while (at < text.Length && text[at] != c)
            at += text[at] == '\\' ? 2 : 1;
        return Math.Min(at + 1, text.Length);
    }
}
