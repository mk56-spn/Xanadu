using System.Collections.Generic;
using System.Linq;

namespace Xanadu.Slang;

/// <summary>One call of a function: the file (an index into the texts read), line and column of the called name, all from 0.</summary>
public readonly record struct CallSite(int File, int Line, int Column);

/// <summary>A function that calls another: its name, where that is declared, and each of its calls, in order.</summary>
public sealed record SlangCaller(string Name, int File, int Line, int Column, IReadOnlyList<CallSite> Calls);

/// <summary>
/// The call hierarchy of a set of texts (the stack's files and the library's modules): who calls a function, by name,
/// as signature help and inlay hints match calls. A function is anything with a body after a bracketed head, at the
/// top, in a namespace or in a struct; a call is its name followed by <c>(</c> inside another's body. The texts are
/// read once, so asking again for each level the hierarchy is opened to costs only the lookup.
/// </summary>
public sealed class SlangCallHierarchy
{
    /// <summary>A function's name, where it is, and its body's braces.</summary>
    private readonly record struct Function(string Name, int At, int Open, int End);

    private static readonly HashSet<string> NotFunctions = ["if", "for", "while", "switch", "return", "catch"];

    private readonly List<SlangNames> _texts;
    private readonly List<List<Function>> _functions;

    public SlangCallHierarchy(IReadOnlyList<IReadOnlyList<string>> files)
    {
        _texts = [.. files.Select(lines => new SlangNames(lines))];
        _functions = [.. _texts.Select(text => Functions(text.Code))];
    }

    /// <summary>
    /// The function the hierarchy is asked of at a place in one of the texts: the name there when it is called or
    /// declared (a bracket follows it), else the function whose body holds the place; null for neither.
    /// </summary>
    public string? FunctionAt(int file, int line, int column)
    {
        SlangNames text = _texts[file];
        string code = text.Code;
        int at = text.Offset(line, column);
        if (at < 0)
            return null;
        int start = at, end = at;
        while (start > 0 && Word(code[start - 1]))
            start--;
        while (end < code.Length && Word(code[end]))
            end++;
        int before = start - 1;
        while (before >= 0 && char.IsWhiteSpace(code[before]))
            before--;
        bool attribute = before >= 0 && code[before] == '[';
        if (end > start && !char.IsDigit(code[start]) && !attribute && Calls(code, end) && !NotFunctions.Contains(code[start..end]))
            return code[start..end];
        return Inside(file, at) is { } holding ? holding.Name : null;
    }

    /// <summary>Every function that calls <paramref name="name"/>, each once with all its calls, in the order of the texts.</summary>
    public List<SlangCaller> Callers(string name)
    {
        var callers = new List<SlangCaller>();
        for (int f = 0; f < _texts.Count; f++)
        {
            SlangNames text = _texts[f];
            var byCaller = new Dictionary<int, (Function Caller, List<CallSite> Sites)>();
            foreach (int use in text.Uses(name))
            {
                if (!Calls(text.Code, use + name.Length) || Inside(f, use) is not { } caller)
                    continue;
                (int line, int column) = text.Place(use);
                if (!byCaller.TryGetValue(caller.At, out var found))
                    byCaller[caller.At] = found = (caller, []);
                found.Sites.Add(new CallSite(f, line, column));
            }

            foreach ((Function caller, List<CallSite> sites) in byCaller.Values.OrderBy(entry => entry.Caller.At))
            {
                (int line, int column) = text.Place(caller.At);
                callers.Add(new SlangCaller(caller.Name, f, line, column, sites));
            }
        }

        return callers;
    }

    /// <summary>The innermost function whose body holds an offset.</summary>
    private Function? Inside(int file, int at)
    {
        Function? holding = null;
        foreach (Function function in _functions[file])
        {
            if (function.Open < at && at < function.End && (holding is not { } inner || function.Open > inner.Open))
                holding = function;
        }

        return holding;
    }

    private static bool Word(char c) => char.IsLetterOrDigit(c) || c == '_';

    /// <summary>Whether a bracket follows a name ending at <paramref name="end"/> (spaces and a generic's <c>&lt;…&gt;</c> between).</summary>
    private static bool Calls(string code, int end)
    {
        int i = SlangRefactors.Skip(code, end);
        if (i < code.Length && code[i] == '<')
        {
            int close = code.IndexOfAny(['>', ';', '{', '('], i);
            if (close < 0 || code[close] != '>')
                return false;
            i = SlangRefactors.Skip(code, close + 1);
        }

        return i < code.Length && code[i] == '(';
    }

    /// <summary>Every function in the code: a body whose head has a bracket; any other body (a struct, a namespace) is looked into.</summary>
    private static List<Function> Functions(string code)
    {
        var found = new List<Function>();
        Scan(code, 0, code.Length, found);
        return found;
    }

    private static void Scan(string code, int from, int to, List<Function> into)
    {
        int segment = from;
        for (int i = from; i < to; i++)
        {
            char c = code[i];
            if (c == ';' || c == '}')
                segment = i + 1;
            if (c != '{')
                continue;
            int close = Close(code, i, to);
            if (Head(code, segment, i) is { } name)
                into.Add(new Function(code[name..NameEnd(code, name)], name, i, close));
            else
                Scan(code, i + 1, close, into);
            i = close;
            segment = close + 1;
        }
    }

    /// <summary>Where the name of a function's head starts: the word before its first bracket outside attributes; null when it has none.</summary>
    private static int? Head(string code, int from, int to)
    {
        int squares = 0;
        for (int i = from; i < to; i++)
        {
            char c = code[i];
            squares += c == '[' ? 1 : c == ']' ? -1 : 0;
            if (c != '(' || squares > 0)
                continue;
            int end = i;
            while (end > from && char.IsWhiteSpace(code[end - 1]))
                end--;
            if (end > from && code[end - 1] == '>' && code.LastIndexOf('<', end - 1, end - from) is var angle and >= 0)
                for (end = angle; end > from && char.IsWhiteSpace(code[end - 1]); end--) { }
            int start = end;
            while (start > from && Word(code[start - 1]))
                start--;
            return start < end && !char.IsDigit(code[start]) && !NotFunctions.Contains(code[start..end]) ? start : null;
        }

        return null;
    }

    private static int NameEnd(string code, int start)
    {
        while (start < code.Length && Word(code[start]))
            start++;
        return start;
    }

    /// <summary>The brace closing the one at <paramref name="open"/>, or the end of the range when it never does.</summary>
    private static int Close(string code, int open, int to)
    {
        int depth = 0;
        for (int i = open; i < to; i++)
        {
            depth += code[i] == '{' ? 1 : code[i] == '}' ? -1 : 0;
            if (depth == 0)
                return i;
        }

        return to;
    }
}
