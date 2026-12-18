namespace XSlang.Compiler;

/// <summary>The fragment system's <c>merge</c> targets and <c>[Stencil(...)]</c> mode, checked as they are read.</summary>
internal static class SpineFragmentLowering
{
    private static readonly (string Name, MergeBlend Blend)[] Blends =
    [
        ("replace", MergeBlend.Replace), ("mix", MergeBlend.Mix), ("premultiplied", MergeBlend.Premultiplied),
        ("add", MergeBlend.Add), ("multiply", MergeBlend.Multiply), ("max", MergeBlend.Max),
    ];

    public static List<SpineMergeTarget> Merges(SystemItem sys, string text, string label)
    {
        List<SpineMergeTarget> merges = [];
        int slot = 0;
        foreach (Statement stmt in sys.Statements)
        {
            if (stmt.Kind != StatementKind.Merge)
                continue;
            string raw = stmt.At.Of(text).Trim().TrimEnd(';');
            int intoIdx = raw.IndexOf(" into ", StringComparison.Ordinal);
            if (intoIdx < 0)
                throw new XsError(label, stmt.Line, "merge hands a colour to a target: merge expr into e.target [with blend mix]");
            string rest = raw[(intoIdx + 6)..].Trim();
            MergeBlend blend = MergeBlend.Replace;
            int withIdx = rest.IndexOf(" with ", StringComparison.Ordinal);
            string target = (withIdx >= 0 ? rest[..withIdx] : rest).Trim();
            if (target != "e.target")
                throw new XsError(label, stmt.Line, $"merge into {target}: the Spine merges into e.target (each merge is the next target)");
            if (withIdx >= 0)
            {
                string clause = rest[(withIdx + 6)..].Trim();
                if (clause.StartsWith("blend ", StringComparison.Ordinal))
                    clause = clause[6..].Trim();
                (string Name, MergeBlend Blend) match = Array.Find(Blends, b => b.Name == clause);
                if (match.Name is null)
                    throw new XsError(label, stmt.Line, $"merge blend '{clause}': a blend is {string.Join(", ", Blends.Select(b => b.Name))}");
                blend = match.Blend;
            }
            merges.Add(new SpineMergeTarget(target, blend, slot++));
        }
        return merges;
    }

    public static SpineStencilMode Stencil(SystemItem sys, string label) => sys.Stencil?.Trim() switch
    {
        null => SpineStencilMode.None,
        "Volume" => SpineStencilMode.Volume,
        "Equal" => SpineStencilMode.Equal,
        "NotEqual" => SpineStencilMode.NotEqual,
        "Clear" => SpineStencilMode.Clear,
        var other => throw new XsError(label, sys.Line, $"[Stencil({other})]: a stencil mode is Volume, Equal, NotEqual or Clear"),
    };
}
