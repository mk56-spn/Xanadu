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
    /// <summary>The rewritten files and the emitted-name-to-readable table.</summary>
    public static (List<(string Label, string Text)> Files, IReadOnlyDictionary<string, PackageNameRef> Names) Apply(Analysis analysis)
    {
        PackageState state = analysis.PackageState ?? throw new System.InvalidOperationException("PackageRewrite needs a package analysis");
        var names = new Dictionary<string, PackageNameRef>(StringComparer.Ordinal);
        foreach (PackageState.DeclInfo decl in state.Decls.Values)
            if (decl.Package.Length > 0)
                names.TryAdd(decl.Emitted, new PackageNameRef(decl.Name, decl.Package, decl.Module, decl.Kind));

        List<(string Label, string Text)> files = [];
        foreach (Entity file in analysis.Files)
        {
            string text = file.GetComponent<SourceText>().Value;
            var edits = new List<(int Start, int End, string With)>();
            Entity[] words = Analysis.Words(file);
            Token[] tokens = [.. words.Select(word => word.GetComponent<Lexeme>().Token)];
            for (int k = 0; k < words.Length; k++)
            {
                Entity word = words[k];
                Token token = tokens[k];
                if (!token.IsWord)
                    continue;
                if (state.Qualified.TryGetValue(word.Id, out (int Start, int End, string Suffix) span)
                    && word.HasComponent<Means>() && state.Decls.TryGetValue(word.GetComponent<Means>().Target.Id, out PackageState.DeclInfo? qualified))
                {
                    edits.Add((span.Start, span.End, qualified.Emitted + span.Suffix));
                }
                else if (word.GetIncomingLinks<Declares>() is { Count: > 0 } declares
                    && state.Decls.TryGetValue(declares[0].Entity.Id, out PackageState.DeclInfo? declared))
                {
                    if (declared.Emitted != token.Text)
                        edits.Add((token.Start, token.End, declared.Emitted));
                }
                else if (word.HasComponent<Means>() && state.Decls.TryGetValue(word.GetComponent<Means>().Target.Id, out PackageState.DeclInfo? decl))
                {
                    if (decl.Emitted != token.Text && !LibraryCall(tokens, k, decl.Kind))
                        edits.Add((token.Start, token.End, decl.Emitted));
                }
            }
            edits.Sort((a, b) => a.Start.CompareTo(b.Start));
            var built = new StringBuilder(text.Length + edits.Count * 12);
            int pos = 0;
            foreach ((int start, int end, string with) in edits)
            {
                if (start < pos)
                    continue;
                built.Append(text.AsSpan(pos, start - pos)).Append(with);
                pos = end;
            }
            built.Append(text.AsSpan(pos));
            files.Add((file.GetComponent<Label>().Value, built.ToString()));
        }

        return (files, names);
    }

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
