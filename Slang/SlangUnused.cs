using System.Collections.Generic;
using System.Linq;
using XSlang;

namespace Xanadu.Slang;

/// <summary>A name the editor shows faded, where it is declared, and why.</summary>
public readonly record struct Faded(int Line, int Column, int Length, string Reason);

/// <summary>
/// Names the code declares that do nothing, for the editor to fade: the analysis's Fade layer (never used, never given a
/// value, never read), read through <see cref="Names"/>. A name the stack's other files use is used.
/// </summary>
public static class SlangUnused
{
    public const string NeverUsed = Names.NeverUsed;
    public const string NeverGiven = Names.NeverGiven;
    public const string NeverRead = Names.NeverRead;

    /// <param name="elsewhere">The stack's other files: a name declared here and named there is used.</param>
    public static List<Faded> Find(IReadOnlyList<string> lines, IEnumerable<string>? elsewhere = null) =>
        Find(Names.Of([string.Join('\n', lines), .. elsewhere ?? []]));

    /// <summary>The same of texts already read, the first being the one shown.</summary>
    /// <param name="named">What the files that open this one name (<see cref="Spine.SpineOutlines.NamedByOpeners"/>): a top-level name among them is used.</param>
    public static List<Faded> Find(Names names, string text, IReadOnlySet<string> named)
    {
        string[] lines = text.Split('\n');
        HashSet<(int, int)> used = [.. names.Unused(0).Where(unused => unused.Top && named.Contains(lines[unused.At.Line].Substring(unused.At.Column, unused.Length)))
            .Select(unused => (unused.At.Line, unused.At.Column))];
        return Find(names).FindAll(faded => !used.Contains((faded.Line, faded.Column)));
    }

    /// <summary>The same with no other file to ask.</summary>
    public static List<Faded> Find(Names names) =>
        [.. names.Unused(0).Select(unused => new Faded(unused.At.Line, unused.At.Column, unused.Length, unused.Reason)).OrderBy(f => (f.Line, f.Column))];
}
