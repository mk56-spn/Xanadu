using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace Xanadu.Slang.Spine;

/// <summary>A public name of a Spine library module: its declaration without its body, the first words of the comment over it, and its line (from 0).</summary>
public sealed record LibraryName(string Module, string Name, string Declaration, string About, string Path, int Line);

/// <summary>The public declarations of the Spine's library packages, read from their files: what the Manual lists as every name.</summary>
public static partial class LibraryNameList
{
    [GeneratedRegex(@"^(?:\[[^\]]*\]\s*)*public\s+(?:(?:component|tag|event|prefab|singleton|struct|enum|relation)\s+(\w+)|pool\s+\w+\s+(\w+)|const\s+\w+\s+(\w+)|[\w.<>]+\s+(\w+)\s*\()")]
    private static partial Regex Public();

    public static List<LibraryName> Read(string root, IReadOnlyList<string> packages)
    {
        var names = new List<LibraryName>();
        foreach (string file in packages.SelectMany(package => Directory.GetFiles(Path.Combine(root, package), "*.xs", SearchOption.AllDirectories)).Order(StringComparer.Ordinal))
        {
            string[] lines = File.ReadAllLines(file);
            string module = Path.ChangeExtension(Path.GetRelativePath(root, file), null).Replace('\\', '/').Replace('/', '.');
            for (int i = 0; i < lines.Length; i++)
            {
                if (Public().Match(lines[i]) is not { Success: true } match)
                    continue;
                string name = match.Groups.Values.Skip(1).First(group => group.Success).Value;
                int from = i;
                while (from > 0 && lines[from - 1].StartsWith("///"))
                    from--;
                string about = string.Join(' ', lines[from..i].Select(line => line[3..].Trim()));
                string declaration = lines[i].Split(" {")[0].Split(" =>")[0].TrimEnd(';', ' ').Replace("public ", "");
                names.Add(new LibraryName(module, name, declaration, about, file, i));
            }
        }
        return names;
    }
}
