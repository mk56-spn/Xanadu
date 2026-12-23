using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Xanadu.Slang;
using Xanadu.Slang.Spine;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>
/// The Manual's pages and the engine's public names, and finding something in them by what the reader wants to do: a word
/// counts most in a page's title, then in its <c>find</c> line, then in its text, and matches by its start ("moving" finds "move").
/// </summary>
internal sealed class ManualBook
{
    private static readonly HashSet<string> Small =
    [
        "a", "an", "the", "to", "of", "in", "on", "is", "it", "my", "i", "do", "how", "make", "something", "some", "with", "when", "and", "for", "can", "me", "want", "that", "what", "why",
    ];

    public IReadOnlyList<ManualPage> Pages { get; } =
        [.. ShaderStacks.Store.ManualPages().Select(page => ManualPage.Read(page.Name, page.Text)).OrderBy(page => page.Order)];

    /// <summary>The engine's public names, by module, each with the comment over it.</summary>
    public IReadOnlyList<LibraryName> Names => _names ??= LibraryNameList.Read(Core.Storage.GamePaths.Full("Assets/Shaders/Spine"), ["engine", "render", "ui"]);

    private IReadOnlyList<LibraryName>? _names;

    public ManualPage Page(string name) => Pages.FirstOrDefault(page => page.Name == name) ?? Pages[0];

    /// <summary>The page that quotes what the compiler says in <paramref name="problem"/>, whatever the names in it; null when none does.</summary>
    public ManualPage? About(string problem) => Pages.FirstOrDefault(page => page.Blocks.OfType<ManualMistake>().Any(mistake => Nameless(mistake.Message) is { Length: > 15 } words && Nameless(problem).Contains(words, StringComparison.Ordinal)));

    /// <summary>What the compiler says with the names it says it about taken out: they come first, before a colon, and in quotes.</summary>
    private static string Nameless(string message) => Regex.Replace(Regex.Replace(message, @"(?:[\w./]+:\s+)+", ""), @"'[^']*'|\b[\w.]+(?= is (?:only|shaped|not one|reached))|[\w./]+(?= (?:reads|sends) it)|\bcmd\.\w+", "_").Trim();

    /// <summary>The words of a search that say something, by their stems.</summary>
    public static string[] Wanted(string typed)
    {
        string[] words = [.. Regex.Matches(typed.ToLowerInvariant(), @"[a-z_][a-z0-9_]*").Select(match => match.Value)];
        string[] telling = [.. words.Where(word => !Small.Contains(word))];
        return [.. (telling.Length > 0 ? telling : words).Select(Stem)];
    }

    /// <summary>The pages about it, the best first.</summary>
    public List<ManualPage> Find(string typed)
    {
        string[] wanted = Wanted(typed);
        return [.. Pages.Select(page => (Page: page, Score: wanted.Sum(word => 6 * Count(page.Title, word) + 4 * Count(page.Find, word) + 2 * Count(page.About, word) + Math.Min(2, Count(page.Words, word)))))
            .Where(found => found.Score > 0).OrderByDescending(found => found.Score).Select(found => found.Page)];
    }

    public List<LibraryName> FindNames(string typed)
    {
        string[] wanted = Wanted(typed);
        return [.. Names.Select(name => (Name: name, Score: wanted.Sum(word => (name.Name.Equals(word, StringComparison.OrdinalIgnoreCase) ? 12 : 0) + 4 * Count(Spaced(name.Name), word) + Math.Min(1, Count(name.About, word)))))
            .Where(found => found.Score >= 4).OrderByDescending(found => found.Score).ThenBy(found => found.Name.Name.Length).Select(found => found.Name)];
    }

    private static int Count(string text, string stem) => Regex.Matches(text, $@"(?<![a-z]){Regex.Escape(stem)}", RegexOptions.IgnoreCase).Count is var n && n > 0 ? 1 : 0;

    private static string Spaced(string name) => Regex.Replace(name, "(?<=[a-z])(?=[A-Z])", " ");

    private static string Stem(string word)
    {
        foreach (string end in new[] { "ing", "ed", "es", "s" })
            if (word.Length > end.Length + 3 && word.EndsWith(end))
                return word[..^end.Length];
        return word.Length > 4 && word.EndsWith('e') ? word[..^1] : word;
    }
}
