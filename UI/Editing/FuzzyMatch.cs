using System.Collections.Generic;

namespace Xanadu.Ui.Editing;

/// <summary>
/// How well a typed query fits a name, as IDE pickers rank them: every letter of the query in order, ignoring case,
/// counted higher where they start words (after <c>_</c>, <c>/</c>, <c>.</c>, a space, or a capital after a small
/// letter), run together, or begin the name; a name holding the query whole ranks above one that only spells it out.
/// <c>ssn</c> finds <c>shade_signature_names</c>, <c>cdraw</c> finds <c>canvas/draws.slang</c>.
/// </summary>
public static class FuzzyMatch
{
    /// <summary>The score of <paramref name="name"/> for <paramref name="query"/> (higher is better), or null when it doesn't fit.</summary>
    public static int? Score(string name, string query)
    {
        if (query.Length == 0)
            return 0;
        int score = 0, at = 0, run = 0;
        for (int q = 0; q < query.Length; q++)
        {
            char wanted = char.ToLowerInvariant(query[q]);
            if (wanted == ' ')
                continue;
            int found = -1;
            // A word start ahead wins over the next plain letter, so initials line up with words.
            for (int i = at; i < name.Length; i++)
            {
                if (char.ToLowerInvariant(name[i]) != wanted)
                    continue;
                if (found < 0)
                    found = i;
                if (i == at || StartsWord(name, i))
                {
                    found = i;
                    break;
                }
            }

            if (found < 0)
                return null;
            run = found == at && q > 0 ? run + 1 : 0;
            score += 1 + (StartsWord(name, found) ? 8 : 0) + run * 5 - Math.Min(found - at, 10);
            at = found + 1;
        }

        int whole = name.IndexOf(query, StringComparison.OrdinalIgnoreCase);
        if (whole == 0)
            score += 40;
        else if (whole > 0)
            score += 20 + (StartsWord(name, whole) ? 10 : 0);
        // Shorter names first among equals: less to read past the match.
        return score * 4 - name.Length / 8;
    }

    /// <summary>The items that fit <paramref name="query"/>, best first (ties keep their order); all of them for an empty query.</summary>
    public static List<T> Rank<T>(IEnumerable<T> items, Func<T, string> name, string query, int most = 200)
    {
        var scored = new List<(T Item, int Score, int Order)>();
        int order = 0;
        foreach (T item in items)
        {
            if (Score(name(item), query.Trim()) is { } score)
                scored.Add((item, score, order));
            order++;
        }

        scored.Sort((a, b) => a.Score != b.Score ? b.Score.CompareTo(a.Score) : a.Order.CompareTo(b.Order));
        var ranked = new List<T>(Math.Min(most, scored.Count));
        for (int i = 0; i < scored.Count && i < most; i++)
            ranked.Add(scored[i].Item);
        return ranked;
    }

    private static bool StartsWord(string name, int i) =>
        i == 0 || name[i - 1] is '_' or '/' or '.' or ' ' or '-' or ':' || (char.IsUpper(name[i]) && char.IsLower(name[i - 1]));
}
