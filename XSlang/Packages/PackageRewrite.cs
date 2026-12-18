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
        var names = new Dictionary<string, PackageNameRef>(StringComparer.Ordinal);
        foreach (Entity item in Analysis.Each(analysis.Store.Query<Parsed, PackageDecl>()))
        {
            PackageDecl decl = item.GetComponent<PackageDecl>();
            if (decl.Package.Length > 0)
                names.TryAdd(decl.Emitted, new PackageNameRef(decl.Name, decl.Package, decl.Module, decl.Kind));
        }

        List<(string Label, string Text)> files = [];
        foreach (Entity file in analysis.Files)
        {
            string text = file.GetComponent<SourceText>().Value;
            var edits = new List<(int Start, int End, string With)>();
            foreach (Entity word in Analysis.Words(file))
            {
                Token token = word.GetComponent<Lexeme>().Token;
                if (!token.IsWord)
                    continue;
                if (word.HasComponent<QualifiedSpan>() && word.GetComponent<Means>().Target is var qualified
                    && qualified.HasComponent<PackageDecl>())
                {
                    QualifiedSpan span = word.GetComponent<QualifiedSpan>();
                    edits.Add((span.Start, span.End, qualified.GetComponent<PackageDecl>().Emitted));
                }
                else if (word.GetIncomingLinks<Declares>() is { Count: > 0 } declares && declares[0].Entity.HasComponent<PackageDecl>())
                {
                    PackageDecl decl = declares[0].Entity.GetComponent<PackageDecl>();
                    if (decl.Emitted != token.Text)
                        edits.Add((token.Start, token.End, decl.Emitted));
                }
                else if (word.HasComponent<Means>() && word.GetComponent<Means>().Target is var target
                    && target.HasComponent<PackageDecl>())
                {
                    PackageDecl decl = target.GetComponent<PackageDecl>();
                    if (decl.Emitted != token.Text)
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
