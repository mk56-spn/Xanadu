using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace Xanadu.Slang;

/// <summary>
/// The graph resources a stack declares, in any of its files: lists, images, kept values and gathered lists
/// (<c>[Size(n)] List&lt;Particle&gt; pool;</c>), and blocks made from a code struct (<c>[Size(64)] Trails trails;</c>).
/// Completion offers them where a resource is wanted: inside an attribute's brackets (<c>[Each(|)]</c>) and for a
/// call's parameter that takes one.
/// </summary>
internal static partial class SlangResources
{
    /// <summary>The generic types a resource is made with.</summary>
    public static readonly string[] Kinds = ["List", "Image", "Stored", "Lives", "Gathered"];

    [GeneratedRegex(@"\b((?:List|Image|Stored|Lives|Gathered)\s*<[^<>;]*>)\s+([A-Za-z_]\w*)\s*[;=]")]
    private static partial Regex Generic();

    [GeneratedRegex(@"\[\s*Size\s*\([^\]]*\)\s*\]\s*([A-Z]\w*)\s+([A-Za-z_]\w*)\s*;")]
    private static partial Regex Block();

    /// <summary>Each resource the code declares, as a variable whose detail is its type; comments left out.</summary>
    public static List<Completion> Of(IReadOnlyList<string> code)
    {
        var found = new List<Completion>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (string line in code)
        {
            int comment = line.IndexOf("//", StringComparison.Ordinal);
            string text = comment >= 0 ? line[..comment] : line;
            foreach (Match match in Generic().Matches(text))
                Add(Regex.Replace(match.Groups[1].Value, @"\s+", ""), match.Groups[2].Value);
            foreach (Match match in Block().Matches(text))
            {
                if (Array.IndexOf(Kinds, match.Groups[1].Value) < 0)
                    Add(match.Groups[1].Value, match.Groups[2].Value);
            }
        }

        return found;

        void Add(string type, string name)
        {
            if (seen.Add(name))
                found.Add(new Completion(name, CompletionKind.Variable, type, Doc: $"A {type} the stack declares."));
        }
    }

    /// <summary>Whether a parameter type takes a resource (List&lt;T&gt;, Image&lt;float4&gt;…).</summary>
    public static bool Takes(string type) => Array.Exists(Kinds, kind => type.StartsWith(kind + "<", StringComparison.Ordinal));
}
