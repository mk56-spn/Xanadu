using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Xanadu.Slang.Spine;

/// <summary>
/// Finds an entity once in a function that reads several of its components, and each component's row once however often it
/// is used. Entities move only in playback, so where one is holds for the whole step; written as it reads, twenty
/// uses of one label's text are twenty searches for it, each pasted whole and compiled by Slang and by the driver.
/// </summary>
internal static partial class SpineLookups
{
    /// <summary>A lookup by a handle that has a name of its own: a singleton tag's, or a variable.</summary>
    [GeneratedRegex(@"\b_spine(At|Has|Get)_(\w+)\((_spineSingle_(\w+)\[0\]|[A-Za-z_]\w*)\)")]
    private static partial Regex Lookup();

    /// <summary>A helper that may write an entity it is handed.</summary>
    [GeneratedRegex(@"\b(\w+)\s*\([^(){};]*\b(?:inout|out)\s+Entity\b")]
    private static partial Regex Writer();

    /// <summary>The names of the helpers in <paramref name="text"/> that may change a handle passed to them.</summary>
    public static IEnumerable<string> Writers(string text) => Writer().Matches(text).Select(m => m.Groups[1].Value);

    /// <summary>A helper's text, its lookups shared. Its <c>Entity</c> parameters are as good as variables.</summary>
    public static string ShareFunction(string function, IReadOnlySet<string> writers)
    {
        int open = function.IndexOf('{');
        int parameters = function.IndexOf('(');
        if (open < 0 || parameters < 0 || parameters > open)
            return function;
        HashSet<string> held = [.. Parameter().Matches(function[parameters..open]).Select(m => m.Groups[1].Value)];
        return function[..(open + 1)] + Share(function[(open + 1)..], held, writers);
    }

    [GeneratedRegex(@"[(,]\s*(?:in\s+)?Entity\s+(\w+)")]
    private static partial Regex Parameter();

    /// <summary>
    /// <paramref name="body"/> with its lookups shared, on the lines it had. <paramref name="held"/> are the entities that
    /// have a value where it starts.
    /// </summary>
    public static string Share(string body, IReadOnlySet<string> held, IReadOnlySet<string> writers)
    {
        List<Match> all = Lookup().Matches(body).ToList();
        if (all.Count < 2)
            return body;
        bool written = writers.Count > 0 && Word().Matches(body).Any(m => writers.Contains(m.Value));
        var edits = new List<(int At, int Length, string Text)>();
        foreach (IGrouping<string, Match> uses in all.GroupBy(m => m.Groups[3].Value).Where(g => g.Count() > 1))
        {
            string entity = uses.Key, single = uses.First().Groups[4].Value;
            int at = single.Length > 0 ? body.Contains(entity + " =", StringComparison.Ordinal) ? -1 : 0
                : written ? -1 : Known(body, entity, held);
            if (at < 0 || uses.Any(m => m.Index < at))
                continue;
            string place = $"_at_{(single.Length > 0 ? single : entity)}";
            var found = new StringBuilder($" SpinePlace {place} = _spinePlaceOf({entity});");
            foreach (IGrouping<(string Verb, string Kind), Match> same in uses.GroupBy(m => (Verb: m.Groups[1].Value, Kind: m.Groups[2].Value)))
            {
                string lookup = $"_spine{same.Key.Verb}_{same.Key.Kind}({place})";
                if (same.Count() > 1 && same.Key.Verb != "Get")
                {
                    string name = $"{place}_{same.Key.Verb}_{same.Key.Kind}";
                    found.Append($" {(same.Key.Verb == "At" ? same.Key.Kind + "*" : "bool")} {name} = {lookup};");
                    lookup = name;
                }
                edits.AddRange(same.Select(m => (m.Index, m.Length, lookup)));
            }
            edits.Add((at, 0, found.Append(' ').ToString()));
        }
        var shared = new StringBuilder(body);
        foreach ((int at, int length, string text) in edits.OrderByDescending(e => e.At).ThenByDescending(e => e.Length))
            shared.Remove(at, length).Insert(at, text);
        return shared.ToString();
    }

    [GeneratedRegex(@"\b[A-Za-z_]\w*\b")]
    private static partial Regex Word();

    /// <summary>From where in <paramref name="body"/> the variable <paramref name="entity"/> holds one entity to its end; -1 when it may change, or isn't an entity's.</summary>
    private static int Known(string body, string entity, IReadOnlySet<string> held)
    {
        int assigned = Regex.Count(body, $@"\b{entity}\s*(?:\.\w+\s*)?=(?!=)");
        MatchCollection declared = Regex.Matches(body, $@"\bEntity\s+{entity}\b");
        if (held.Contains(entity))
            return assigned == 0 && declared.Count == 0 ? 0 : -1;
        if (assigned != 1 || declared.Count != 1)
            return -1;
        // A statement of its own (not a loop's header, or what an if without braces guards), up to its end.
        int before = declared[0].Index - 1;
        while (before >= 0 && char.IsWhiteSpace(body[before]))
            before--;
        if (before >= 0 && body[before] is not (';' or '{' or '}'))
            return -1;
        int depth = 0;
        for (int i = declared[0].Index; i < body.Length; i++)
            switch (body[i])
            {
                case '(' or '[' or '{':
                    depth++;
                    break;
                case ')' or ']' or '}':
                    if (--depth < 0)
                        return -1;
                    break;
                case ';' when depth == 0:
                    return i + 1;
            }
        return -1;
    }
}
