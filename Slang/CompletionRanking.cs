using System.Collections.Generic;
using System.Linq;

namespace Xanadu.Slang;

/// <summary>How strongly a rule offers something; lower comes first, whatever the match.</summary>
internal enum Tier
{
    /// <summary>A whole statement or function for the line being started.</summary>
    Snippet,

    /// <summary>Makes the type the caret's value wants (a named colour for a colour, a shape for an IShape).</summary>
    Expected,

    /// <summary>A family that can make the wanted type through a method (a gradient's coloured() for a colour).</summary>
    Fits,

    /// <summary>A member of the family the typed word names (grad → the gradients).</summary>
    Family,

    /// <summary>Anything else whose name matches.</summary>
    Plain,
}

/// <summary>How well the typed text matches a name; lower comes first within a tier.</summary>
internal enum Fit
{
    Prefix,
    /// <summary>The typed letters start the name's humps in order (oB → outBounce).</summary>
    Humps,
    /// <summary>Somewhere inside the name, from three letters on.</summary>
    Inside,
    None,
}

/// <summary>One candidate a rule offers, with how strongly; <see cref="Order"/> places it among the same tier and fit (lower first).</summary>
internal readonly record struct Offer(Completion Completion, Tier Tier, Fit Fit, int Order = 0);

/// <summary>What completion matches the typed letters by and the order it lists what matches in, whichever language's rules made the offers.</summary>
internal static class CompletionRanking
{
    /// <summary>
    /// The one ordering: by tier, then fit, then the code's and the host's names before the
    /// library's, then alphabetically. A name offered twice keeps its best place (snippets may share
    /// a name). Too much beats nothing: the list only goes once the typed word is complete as
    /// written and nothing longer starts with it (then Enter must stay a new line); snippets,
    /// which add more than the word, always stay.
    /// </summary>
    public static List<Completion>? Ranked(string typed, List<Offer> offers)
    {
        if (typed.Length > 0
            && offers.Exists(o => o.Completion.Kind != CompletionKind.Snippet && Complete(o.Completion, typed))
            && !offers.Exists(o => o.Fit != Fit.None && o.Completion.Name.Length > typed.Length))
            offers.RemoveAll(o => o.Completion.Kind != CompletionKind.Snippet);

        var found = new List<Completion>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var snippets = new HashSet<string>(StringComparer.Ordinal);
        IEnumerable<Offer> ordered = offers
            .Where(o => o.Fit != Fit.None)
            .OrderBy(o => o.Tier)
            .ThenBy(o => o.Fit)
            .ThenBy(o => o.Order)
            .ThenBy(o => o.Completion.Kind == CompletionKind.Variable ? 0 : 1)
            .ThenBy(o => o.Completion.Name, StringComparer.OrdinalIgnoreCase);
        foreach (Offer offer in ordered)
        {
            Completion completion = offer.Completion;
            bool snippet = completion.Kind == CompletionKind.Snippet;
            if (snippet ? snippets.Add(completion.Name + "\0" + completion.Text) : !seen.Contains(completion.Name))
                found.Add(completion);
            seen.Add(completion.Name);
        }

        return found.Count == 0 ? null : found;
    }

    /// <summary>Whether taking the completion would leave the typed word as it is (or only add its brackets).</summary>
    private static bool Complete(Completion completion, string typed) =>
        completion.Name == typed && (completion.Text is null || completion.Text == typed || completion.Text.StartsWith(typed + "(", StringComparison.Ordinal));

    /// <summary>
    /// How <paramref name="typed"/> matches <paramref name="name"/>: its start, the starts of its
    /// humps in order (oB → outBounce, inOQ → inOutQuad), or anywhere inside once
    /// <paramref name="insideFrom"/> letters are typed. Nothing typed matches everything.
    /// </summary>
    public static Fit Matching(string name, string typed, int insideFrom)
    {
        if (name.StartsWith(typed, StringComparison.OrdinalIgnoreCase))
            return Fit.Prefix;
        if (typed.Length >= 2 && HumpsMatch(Humps(name), 0, typed, 0))
            return Fit.Humps;
        if (typed.Length >= insideFrom && name.Contains(typed, StringComparison.OrdinalIgnoreCase))
            return Fit.Inside;
        return Fit.None;
    }

    /// <summary>A name cut where a capital, a digit run or an underscore starts a new part: inOutQuad → in, Out, Quad.</summary>
    private static List<string> Humps(string name)
    {
        var humps = new List<string>();
        int from = 0;
        for (int i = 1; i <= name.Length; i++)
        {
            bool cut = i == name.Length || char.IsUpper(name[i]) || name[i] == '_'
                       || (char.IsDigit(name[i]) && !char.IsDigit(name[i - 1]));
            if (!cut)
                continue;
            string hump = name[from..i].TrimStart('_');
            if (hump.Length > 0)
                humps.Add(hump);
            from = i;
        }

        return humps;
    }

    /// <summary>Whether typed[at..] is made of starts of humps from <paramref name="hump"/> on, the first hump never skipped.</summary>
    private static bool HumpsMatch(List<string> humps, int hump, string typed, int at)
    {
        if (at == typed.Length)
            return true;
        for (int h = hump; h < humps.Count; h++)
        {
            if (hump == 0 && h > 0)
                return false;
            int longest = 0;
            while (longest < humps[h].Length && at + longest < typed.Length
                   && char.ToLowerInvariant(humps[h][longest]) == char.ToLowerInvariant(typed[at + longest]))
                longest++;
            for (int take = longest; take >= 1; take--)
            {
                if (HumpsMatch(humps, h + 1, typed, at + take))
                    return true;
            }
        }

        return false;
    }
}
