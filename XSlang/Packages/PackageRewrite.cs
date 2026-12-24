using System.Text;
using Friflo.Engine.ECS;

namespace XSlang;

/// <summary>
/// The second half of the front end: after package resolution, rewrites every declaration and reference in the source
/// to its package-mangled Slang name, so the ordinary single-namespace compiler lowers a program where same-named
/// internals of different packages coexist. Returns the readable-name table for the CPU and IDE.
/// </summary>
public static class PackageRewrite
{
    /// <summary>
    /// Whether the word at <paramref name="k"/> is a call to a library function that happens to share a component, tag,
    /// event or relation's name (<c>Spike(70.0, 80.0)</c>): those are not XSlang constructors, which only follow
    /// <c>add</c>, <c>remove</c> or <c>emit</c>.
    /// </summary>
    private static bool LibraryCall(Token[] tokens, int k, string kind) =>
        kind is "component" or "tag" or "event" or "relation"
        && k + 2 < tokens.Length && tokens[k + 1].Is("(") && !tokens[k + 2].Is(")")
        && !(k > 0 && tokens[k - 1].IsWord && tokens[k - 1].Text is "add" or "remove" or "emit");

    /// <summary>The emitted Slang name of <paramref name="readable"/> in <paramref name="module"/>; itself when packages are off or it isn't declared.</summary>
    public static string Emitted(IReadOnlyDictionary<string, PackageNameRef>? names, string module, string readable)
    {
        if (names is null)
            return readable;
        foreach ((string emitted, PackageNameRef info) in names)
            if (info.Module == module && info.Name == readable)
                return emitted;
        return readable;
    }

    /// <summary><paramref name="text"/> with every package-mangled identifier replaced by its readable name.</summary>
    public static string Demangle(string text, IReadOnlyDictionary<string, PackageNameRef> names)
    {
        if (names.Count == 0 || !text.Contains("_xsp_", StringComparison.Ordinal))
            return text;
        var built = new StringBuilder(text.Length);
        int i = 0;
        while (i < text.Length)
        {
            int at = text.IndexOf("_xsp_", i, StringComparison.Ordinal);
            if (at < 0)
            {
                built.Append(text.AsSpan(i));
                break;
            }
            built.Append(text.AsSpan(i, at - i));
            int end = at;
            while (end < text.Length && (char.IsLetterOrDigit(text[end]) || text[end] == '_'))
                end++;
            string token = text[at..end];
            built.Append(names.TryGetValue(token, out PackageNameRef? known) ? known.Name : token);
            i = end;
        }
        return built.ToString();
    }
}
