using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Xanadu.Slang;

/// <summary>One dependency a stack declares via <c>use [singleton|stack] Path/To/Stack [as alias];</c>.</summary>
public readonly record struct StackDependency(string Path, string Alias, bool Singleton);

/// <summary>
/// One dependency instance present in a compiled stack's graph: which stack it came from, the alias it was imported
/// under, the symbol prefix its declarations carry, whether it is shared as a singleton, and its enclosing group (-1 for root).
/// </summary>
public sealed record GraphGroup(string StackPath, string Alias, string Prefix, bool Singleton, int Parent = -1);

/// <summary>
/// Resolves and lowers non-static stack dependencies (<c>use singleton Path/Stack as alias;</c> and
/// <c>use stack Path/Stack as alias;</c>). Any stack under <c>Assets/Shaders/</c> is importable: its <c>fixture.slang</c>
/// is excluded, its top-level symbols, resources, passes and uniforms are prefixed per instance (shared for
/// <c>singleton</c>, isolated for <c>stack</c>), and its <c>graph()</c> is available on demand via <c>alias.graph();</c>.
/// </summary>
public static partial class StackDependencies
{
    private const string ShadersPrefix = "Assets/Shaders/";

    /// <summary>Optional stack file resolver for tests; when null, resolves via <see cref="ShaderStacks"/> or <see cref="SlangShaders.LibraryPath"/>.</summary>
    public static Func<string, IReadOnlyList<StackFile>?>? Resolver { get; set; }

    [GeneratedRegex(@"^\s*use\s+(?:(?<kind>singleton|stack)\s+)?(?<path>[A-Za-z0-9_/-]+)(?:\s+as\s+(?<alias>[A-Za-z_]\w*))?\s*;", RegexOptions.Multiline)]
    private static partial Regex UseDirective();

    /// <summary>Every <c>use</c> dependency declared in <paramref name="source"/>, in declaration order.</summary>
    public static List<StackDependency> Declared(string source)
    {
        string blanked = BuildText.Blank(source);
        List<StackDependency> result = [];
        foreach (Match match in UseDirective().Matches(blanked))
        {
            string path = NormalizePath(match.Groups["path"].Value);
            bool singleton = !string.Equals(match.Groups["kind"].Value, "stack", StringComparison.Ordinal);
            string alias = match.Groups["alias"].Success ? match.Groups["alias"].Value : DefaultAlias(path);
            result.Add(new StackDependency(path, alias, singleton));
        }

        return result;
    }

    /// <summary>Strips a leading <c>Assets/Shaders/</c> so paths match canonically.</summary>
    public static string NormalizePath(string path) =>
        path.Trim('/').StartsWith(ShadersPrefix, StringComparison.OrdinalIgnoreCase)
            ? path.Trim('/')[ShadersPrefix.Length..].Trim('/')
            : path.Trim('/');

    /// <summary>The full game path (<c>Assets/Shaders/…</c>) for a dependency path.</summary>
    public static string FullPath(string path) => ShadersPrefix + NormalizePath(path);

    /// <summary>Finds the most specific group whose prefix matches <paramref name="name"/>, or -1 for the root stack.</summary>
    public static int GroupOf(string name, IReadOnlyList<GraphGroup> groups)
    {
        int best = -1, bestLen = 0;
        for (int i = 0; i < groups.Count; i++)
        {
            string prefix = groups[i].Prefix;
            if (prefix.Length > bestLen && name.StartsWith(prefix, StringComparison.Ordinal))
                (best, bestLen) = (i, prefix.Length);
        }

        return best;
    }

    /// <summary>The unqualified member name inside its owning group (e.g. <c>deferred__gAlbedo</c> → <c>gAlbedo</c>).</summary>
    public static string ShortName(string name, IReadOnlyList<GraphGroup> groups) =>
        GroupOf(name, groups) is var g and >= 0 ? name[groups[g].Prefix.Length..] : name;

    /// <summary>Human-readable dotted name across groups (e.g. <c>deferred__gAlbedo</c> → <c>deferred.gAlbedo</c>).</summary>
    public static string QualifiedName(string name, IReadOnlyList<GraphGroup> groups)
    {
        int g = GroupOf(name, groups);
        if (g < 0)
            return name;
        List<string> chain = [];
        for (int cur = g; cur >= 0; cur = groups[cur].Parent)
            chain.Add(groups[cur].Alias);
        chain.Reverse();
        return $"{string.Join('.', chain)}.{name[groups[g].Prefix.Length..]}";
    }

    /// <summary>Formats any prefixed identifier (<c>a__b__x</c> → <c>a.b.x</c>) for UI display without needing the group table.</summary>
    public static string DisplayName(string name) => name.Contains("__", StringComparison.Ordinal) ? name.Replace("__", ".") : name;

    /// <summary>Lowers every <c>use</c> dependency in <paramref name="source"/>, returning the combined Slang body and its dependency groups.</summary>
    public static string Lower(string name, string source, out GraphGroup[] groups)
    {
        string blanked = BuildText.Blank(source);
        if (!UseDirective().IsMatch(blanked))
        {
            groups = [];
            return source;
        }

        var state = new LowerState();
        string lowered = ExpandCaller(name, source, parentGroup: -1, parentPrefix: "", state);
        groups = [.. state.Groups];
        if (state.Emitted.Length == 0)
            return lowered;

        string hostLine = lowered.TrimStart().StartsWith("#line ", StringComparison.Ordinal)
            ? ""
            : $"#line 1 \"{name.Replace("\"", "'")}\"\n";
        return state.Emitted + hostLine + lowered;
    }

    private sealed class LowerState
    {
        public readonly List<GraphGroup> Groups = [];
        public readonly Dictionary<string, GraphGroup> Singletons = new(StringComparer.Ordinal);
        public readonly Dictionary<string, string> GraphBodies = new(StringComparer.Ordinal);
        public readonly HashSet<string> Active = new(StringComparer.Ordinal);
        public readonly HashSet<string> UsedPrefixes = new(StringComparer.Ordinal);
        public readonly StringBuilder Emitted = new();
    }

    private static string ExpandCaller(string callerName, string source, int parentGroup, string parentPrefix, LowerState state)
    {
        string blanked = BuildText.Blank(source);
        MatchCollection matches = UseDirective().Matches(blanked);
        if (matches.Count == 0)
            return source;

        var aliases = new Dictionary<string, string>(StringComparer.Ordinal);
        List<(int Start, int End, string Replacement)> removals = [];

        foreach (Match match in matches)
        {
            string path = NormalizePath(match.Groups["path"].Value);
            bool singleton = !string.Equals(match.Groups["kind"].Value, "stack", StringComparison.Ordinal);
            string alias = match.Groups["alias"].Success ? match.Groups["alias"].Value : DefaultAlias(path);
            int line = 1 + blanked.AsSpan(0, match.Index).Count('\n');

            if (aliases.ContainsKey(alias))
                throw new InvalidOperationException($"{callerName}({line}): error: duplicate dependency alias '{alias}'.");
            if (state.Active.Contains(path))
                throw new InvalidOperationException($"{callerName}({line}): error: cyclic stack dependency on '{path}'.");

            string prefix;
            if (singleton && state.Singletons.TryGetValue(path, out GraphGroup? shared))
            {
                prefix = shared.Prefix;
            }
            else
            {
                IReadOnlyList<StackFile> files = ReadDependency(path)
                    ?? throw new InvalidOperationException($"{callerName}({line}): error: stack dependency '{path}' was not found.");
                prefix = AllocatePrefix(parentPrefix, alias, state.UsedPrefixes);
                int groupIndex = state.Groups.Count;
                var group = new GraphGroup(path, alias, prefix, singleton, parentGroup);
                state.Groups.Add(group);
                if (singleton)
                    state.Singletons[path] = group;

                state.Active.Add(path);
                try
                {
                    string depSource = JoinDependency(path, files);
                    string depExpanded = ExpandCaller(path, depSource, groupIndex, prefix, state);
                    (string prefixed, string graphBody) = StackDependencyRewrite.PrefixDependency(depExpanded, prefix);
                    state.GraphBodies[prefix] = graphBody;
                    state.Emitted.Append(prefixed);
                    if (!prefixed.EndsWith('\n'))
                        state.Emitted.Append('\n');
                }
                finally
                {
                    state.Active.Remove(path);
                }
            }

            aliases[alias] = prefix;
            removals.Add((match.Index, match.Index + match.Length, new string('\n', match.Value.Count(c => c == '\n'))));
        }

        string withoutUses = BuildText.Replaced(source, removals);
        return StackDependencyRewrite.RewriteCaller(withoutUses, aliases, state.GraphBodies);
    }

    private static string AllocatePrefix(string parentPrefix, string alias, HashSet<string> used)
    {
        string basePrefix = $"{parentPrefix}{alias}__";
        if (used.Add(basePrefix))
            return basePrefix;
        for (int n = 2; ; n++)
        {
            string candidate = $"{parentPrefix}{alias}_{n}__";
            if (used.Add(candidate))
                return candidate;
        }
    }

    private static string DefaultAlias(string path)
    {
        int slash = path.LastIndexOf('/');
        string last = slash >= 0 ? path[(slash + 1)..] : path;
        string clean = last.Replace('-', '_');
        return clean.Length > 0 && (char.IsLetter(clean[0]) || clean[0] == '_') ? clean : "_" + clean;
    }

    private static IReadOnlyList<StackFile>? ReadDependency(string canonicalPath)
    {
        if (Resolver is { } resolver)
            return resolver(canonicalPath);

        string full = FullPath(canonicalPath);
        try
        {
            if (ShaderStacks.Store.IsStack(full))
                return ShaderStacks.Store.Read(full);
        }
        catch (InvalidOperationException)
        {
            // ShaderStacks.Store not installed (e.g. unit tests); fall back to LibraryPath's parent.
        }

        if (SlangShaders.LibraryPath is { } lib)
        {
            string? shadersRoot = Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(Path.GetFullPath(lib)));
            if (shadersRoot is not null)
            {
                string folder = Path.Combine(shadersRoot, canonicalPath.Replace('/', Path.DirectorySeparatorChar));
                if (ShaderStack.IsStack(folder))
                    return ShaderStack.Read(folder);
            }
        }

        return null;
    }

    private static string JoinDependency(string path, IReadOnlyList<StackFile> files)
    {
        List<StackFile> kept = [.. files.Where(file => !IsFixtureFile(file.Name))];
        var joined = new StringBuilder();
        foreach (StackFile file in ShaderStack.Ordered(kept))
        {
            joined.Append("#line 1 \"").Append(ShaderStack.Label(path, file.Name)).Append("\"\n");
            joined.Append(SlangArrows.Lowered(file.Text.ReplaceLineEndings("\n")));
            if (!file.Text.EndsWith('\n'))
                joined.Append('\n');
        }

        return joined.ToString();
    }

    private static bool IsFixtureFile(string name) =>
        name.Equals("fixture.slang", StringComparison.OrdinalIgnoreCase)
        || name.EndsWith("/fixture.slang", StringComparison.OrdinalIgnoreCase);
}
