using System.Text;
using System.Text.RegularExpressions;

namespace Xanadu.Slang;

/// <summary>
/// A <c>uniform colour</c> is a colour without saying so: <c>colour</c> is only an alias of <c>float4</c>, which
/// reflection can't tell apart, so the lowering writes the <c>[Colour]</c> (<c>xanadu.attributes</c>) it implies, on
/// the same line, and every editor shows the value with the colour picker.
/// </summary>
internal static partial class ColourUniforms
{
    public static string Lower(string source)
    {
        MatchCollection found = Declared().Matches(BuildText.Blank(source));
        if (found.Count == 0)
            return source;
        var marked = new StringBuilder(source);
        for (int k = found.Count - 1; k >= 0; k--)
            marked.Insert(found[k].Index, "[Colour] ");
        return marked.ToString();
    }

    [GeneratedRegex(@"(?<![\w.])uniform\s+colour\b")]
    private static partial Regex Declared();
}
