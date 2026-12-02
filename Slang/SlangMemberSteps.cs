using System.Linq;
using System.Text.RegularExpressions;

namespace Xanadu.Slang;

/// <summary>
/// The order a family's members come in after a dot, the way a chain is written: first what changes it (moved,
/// hollowed: it comes back, or a shape built on it), then what joins another to it (and, minus: it takes
/// <c>T other</c>), then the rest (measuring it, changing it in place, its fields), and last what draws it (filled,
/// stroked: a number or a colour comes back). Only within how well the typed text matches.
/// </summary>
internal static class SlangMemberSteps
{
    public static int Of(Completion member, string scope)
    {
        if (member.Kind != CompletionKind.Method)
            return 2;
        int arrow = member.Detail.LastIndexOf('→');
        string returns = arrow < 0 ? "" : member.Detail[(arrow + 1)..].Trim();
        string own = scope[(scope.LastIndexOf('.') + 1)..];
        if (Regex.IsMatch(returns, $@"\b{Regex.Escape(own)}\b"))
            return Regex.IsMatch(member.Detail, @"\bT\s+other\b") ? 1 : 0;
        return returns == "colour" || SlangSyntax.BuiltInTypes.Contains(returns) ? 3 : 2;
    }
}
