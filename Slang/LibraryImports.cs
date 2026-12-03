using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace Xanadu.Slang;

/// <summary>
/// The library modules a body can see: what it imports, what those export on, and the stage every body has. Anything
/// that reads the library's text on a body's behalf reads only these, so one library's names never reach a body
/// that didn't import it.
/// </summary>
public static partial class LibraryImports
{
    private static readonly Dictionary<string, string?> Texts = new(StringComparer.Ordinal);
    private static (string? Library, List<(string Path, string Text)> Modules)? _all;

    /// <summary>
    /// Every library module's full path and text, in path order, read once until the library is written
    /// (<see cref="Forget"/>); none when the library isn't there.
    /// </summary>
    public static IReadOnlyList<(string Path, string Text)> All()
    {
        string? library = SlangShaders.LibraryPath;
        lock (Texts)
        {
            if (_all is { } known && known.Library == library)
                return known.Modules;
            List<(string Path, string Text)> modules = library is not null && Directory.Exists(library)
                ? [.. Directory.EnumerateFiles(library, "*.slang", SearchOption.AllDirectories).Order(StringComparer.Ordinal)
                    .Select(file => (file, File.ReadAllText(file)))]
                : [];
            _all = (library, modules);
            return modules;
        }
    }

    [GeneratedRegex(@"^\s*import\s+([\w.]+)\s*;", RegexOptions.Multiline)]
    private static partial Regex Imported();

    [GeneratedRegex(@"^\s*__exported\s+import\s+([\w.]+)\s*;", RegexOptions.Multiline)]
    private static partial Regex Exported();

    /// <summary>The text of every module <paramref name="body"/> sees.</summary>
    public static List<string> Of(string body)
    {
        var texts = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var waiting = new Queue<string>(Imported().Matches(body).Select(match => match.Groups[1].Value).Prepend("xanadu.stage"));
        lock (Texts)
        {
            while (waiting.TryDequeue(out string? module))
            {
                if (!seen.Add(module) || Text(module) is not { } text)
                    continue;
                texts.Add(text);
                foreach (Match match in Exported().Matches(text))
                    waiting.Enqueue(match.Groups[1].Value);
            }
        }

        return texts;
    }

    /// <summary>Which library declares <paramref name="name"/> (its folder: <c>ui</c>, <c>rhythm</c>); <c>xanadu</c> when none says so.</summary>
    public static string Declaring(string name)
    {
        var declared = new Regex($@"\bpublic\b[^;{{}}()=:]*?\b{Regex.Escape(name)}\s*(?:<[^<>;{{}}()]*>)?\s*[({{;=:]");
        foreach ((string path, string text) in SlangShaders.LibraryModules())
            if (declared.IsMatch(text))
                return Path.GetRelativePath(SlangShaders.LibraryPath!, path).Split(Path.DirectorySeparatorChar)[0].Replace(".slang", "");
        return "xanadu";
    }

    /// <summary>A module was written: read them again.</summary>
    public static void Forget()
    {
        lock (Texts)
        {
            Texts.Clear();
            _all = null;
        }
    }

    private static string? Text(string module)
    {
        if (Texts.TryGetValue(module, out string? text))
            return text;
        string? path = SlangShaders.LibraryPath is { } library ? Path.Combine(library, module.Replace('.', Path.DirectorySeparatorChar) + ".slang") : null;
        return Texts[module] = path is not null && File.Exists(path) ? File.ReadAllText(path) : null;
    }
}
