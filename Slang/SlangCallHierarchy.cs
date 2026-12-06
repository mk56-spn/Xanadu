using System.Collections.Generic;
using System.Linq;
using XSlang;

namespace Xanadu.Slang;

/// <summary>One call of a function: the file (an index into the texts read), line and column of the called name, all from 0.</summary>
public readonly record struct CallSite(int File, int Line, int Column);

/// <summary>A function that calls another: its name, where that is declared, and each of its calls, in order.</summary>
public sealed record SlangCaller(string Name, int File, int Line, int Column, IReadOnlyList<CallSite> Calls);

/// <summary>
/// The call hierarchy of a set of texts (the stack's files and the library's modules): who calls a function, by name,
/// as signature help and inlay hints match calls. The functions and systems are the analysis's (<see cref="Code.Functions"/>);
/// a call is a name followed by <c>(</c> inside one's body. The texts are read once, so asking again for each level the
/// hierarchy is opened to costs only the lookup.
/// </summary>
public sealed class SlangCallHierarchy
{
    private static readonly HashSet<string> NotFunctions = ["if", "for", "while", "switch", "return", "catch"];

    private readonly List<Code> _texts;

    public SlangCallHierarchy(IReadOnlyList<IReadOnlyList<string>> files) => _texts = [.. files.AsParallel().AsOrdered().Select(Code.Scoped)];

    /// <summary>
    /// The function the hierarchy is asked of at a place in one of the texts: the name there when it is called or
    /// declared (a bracket follows it), else the function whose body holds the place; null for neither.
    /// </summary>
    public string? FunctionAt(int file, int line, int column)
    {
        Code text = _texts[file];
        int at = text.Offset(line, column);
        if (at < 0)
            return null;
        IReadOnlyList<XSlang.Token> tokens = text.Tokens;
        int k = text.TokenAt(at);
        if (!(k < tokens.Count && tokens[k].Start <= at && tokens[k].IsWord))
            k--;
        bool word = k >= 0 && k < tokens.Count && tokens[k].IsWord && tokens[k].Start <= at && at <= tokens[k].End;
        if (word && !(k > 0 && tokens[k - 1].Is("[")) && Calls(tokens, k) && !NotFunctions.Contains(tokens[k].Text))
            return tokens[k].Text;
        return text.Inside(at) is { } holding ? holding.Name : null;
    }

    /// <summary>Every function that calls <paramref name="name"/>, each once with all its calls, in the order of the texts.</summary>
    public List<SlangCaller> Callers(string name)
    {
        var callers = new List<SlangCaller>();
        for (int f = 0; f < _texts.Count; f++)
        {
            Code text = _texts[f];
            var byCaller = new Dictionary<int, (FunctionBody Caller, List<CallSite> Sites)>();
            for (int k = 0; k < text.Tokens.Count; k++)
            {
                XSlang.Token use = text.Tokens[k];
                if (!use.IsWord || use.Text != name || !Calls(text.Tokens, k) || text.Inside(use.Start) is not { } caller)
                    continue;
                (int line, int column) = text.Place(use.Start);
                if (!byCaller.TryGetValue(caller.At, out var found))
                    byCaller[caller.At] = found = (caller, []);
                found.Sites.Add(new CallSite(f, line, column));
            }

            foreach ((FunctionBody caller, List<CallSite> sites) in byCaller.Values.OrderBy(entry => entry.Caller.At))
            {
                (int line, int column) = text.Place(caller.At);
                callers.Add(new SlangCaller(caller.Name, f, line, column, sites));
            }
        }

        return callers;
    }

    /// <summary>Whether a bracket follows the name at token <paramref name="k"/> (a generic's <c>&lt;…&gt;</c> between).</summary>
    private static bool Calls(IReadOnlyList<XSlang.Token> tokens, int k)
    {
        int i = k + 1;
        if (i < tokens.Count && tokens[i].Is("<"))
        {
            while (i < tokens.Count && !tokens[i].Is(">"))
            {
                if (tokens[i].Is(";") || tokens[i].Is("{") || tokens[i].Is("("))
                    return false;
                i++;
            }

            i++;
        }

        return i < tokens.Count && tokens[i].Is("(");
    }
}
