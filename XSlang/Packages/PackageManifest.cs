namespace XSlang;

/// <summary>A package manifest (<c>package.xsp</c>): its name (<c>game.swarm</c>) and the packages it depends on.</summary>
/// <param name="Label">Where it was read, for errors.</param>
/// <param name="Line">The line its package is declared on.</param>
public sealed record PackageManifest(string Name, IReadOnlyList<string> Uses, string Label = "package.xsp", int Line = 1);

/// <summary>
/// The manifest's syntax: <c>package game.swarm; uses engine, ui;</c> (comments and white space ignored; more than one
/// <c>uses</c> line is allowed). A package is a folder under <c>Assets/Shaders/Spine</c> holding <c>package.xsp</c>;
/// the modules in it are those whose module path starts with its name.
/// </summary>
public static class PackageManifests
{
    public const string FileName = "package.xsp";

    /// <summary>Reads one manifest.</summary>
    public static PackageManifest Parse(string text, string label = FileName)
    {
        IReadOnlyList<Token> tokens = Lexer.Read(text, label);
        int at = 0;
        XsError Error(string message) => new(label, at < tokens.Count ? tokens[at].Line : (tokens.Count > 0 ? tokens[^1].Line : 1), message);
        void Expect(string word)
        {
            if (at >= tokens.Count || !tokens[at].Is(word))
                throw Error($"expected '{word}'");
            at++;
        }

        string Dotted()
        {
            string name = "";
            while (true)
            {
                if (at >= tokens.Count || !tokens[at].IsWord)
                    throw Error("expected a package name");
                name += tokens[at++].Text;
                if (at < tokens.Count && tokens[at].Is(".")) { at++; name += "."; continue; }
                return name;
            }
        }

        Expect("package");
        string package = Dotted();
        if (package.EndsWith('.'))
            throw Error("a package name can't end in '.'");
        Expect(";");
        List<string> uses = [];
        while (at < tokens.Count)
        {
            if (tokens[at].Is("package"))
                throw Error("a manifest declares one package");
            Expect("uses");
            while (true)
            {
                string dep = Dotted();
                if (dep.EndsWith('.'))
                    throw Error("a package name can't end in '.'");
                if (!uses.Contains(dep))
                    uses.Add(dep);
                if (at < tokens.Count && tokens[at].Is(",")) { at++; continue; }
                Expect(";");
                break;
            }
        }

        return new PackageManifest(package, uses, label, 1);
    }

    /// <summary>Whether <paramref name="module"/> is one of package <paramref name="package"/>'s: equal to it or under it.</summary>
    public static bool Owns(string package, string module) =>
        package.Length > 0 && (module == package || module.StartsWith(package + ".", StringComparison.Ordinal));

    /// <summary>
    /// The name a package's declaration goes by in the emitted Slang (unique to the package), e.g.
    /// <c>_xsp_game_dswarm__Ship</c>. Dots encode as <c>_d</c> and underscores as <c>_u</c>, so it can't collide with
    /// another package's.
    /// </summary>
    public static string Mangle(string package, string name) => $"_xsp_{Encode(package)}__{name}";

    /// <summary>A name as people read it: a mangled one (and what follows it) as its package and name, <c>game.swarm.Ship</c>; any other as it is.</summary>
    public static string Readable(string name)
    {
        const string mark = "_xsp_";
        if (!name.StartsWith(mark, StringComparison.Ordinal) || name.IndexOf("__", mark.Length, StringComparison.Ordinal) is var end && end < 0)
            return name;
        return $"{name[mark.Length..end].Replace("_d", ".").Replace("_u", "_")}.{name[(end + 2)..]}";
    }

    private static string Encode(string package)
    {
        var built = new System.Text.StringBuilder(package.Length + 8);
        foreach (char c in package)
            built.Append(c is '.' ? "_d" : c == '_' ? "_u" : c);
        return built.ToString();
    }
}
