using XSlang.Compiler;

namespace XSlang.Frames;

/// <summary>
/// Where lowering put generated text in a module's appendix, so a site an IDE build watches there (a loop guard, an
/// assert, a bounds check: <see cref="SpineIr.LoopSites"/>) names the author's line, not the appendix's. A call's body
/// keeps its lines, so a site in it moves by the body's offset; anything else generated names the line it was made for.
/// </summary>
internal sealed class FrameSites
{
    private readonly List<(string Label, Span At, int Line, bool KeepsLines)> _spans = [];

    /// <summary>Generated text at <paramref name="at"/> in <paramref name="module"/>'s appendix, made for <paramref name="line"/>.</summary>
    public void Add(FrameModule module, Span at, int line, bool keepsLines) => _spans.Add((module.File.Label, at, line, keepsLines));

    /// <summary><paramref name="ir"/> with every watched site in generated text moved to its author's line.</summary>
    public SpineIr Fix(SpineIr ir, IReadOnlyList<XsFile> files)
    {
        if (ir.LoopSites.Count + ir.AssertSites.Count + ir.BoundsSites.Count == 0)
            return ir;
        var spans = new List<(string Label, int First, int Last, int Line, bool KeepsLines)>();
        foreach ((string label, Span at, int line, bool keeps) in _spans)
        {
            string text = files.Last(f => f.Label == label).Text;
            int first = 1 + text.AsSpan(0, at.Start).Count('\n');
            spans.Add((label, first, first + text.AsSpan(at.Start, at.End - at.Start).Count('\n'), line, keeps));
        }

        SpineSite Moved(SpineSite site)
        {
            foreach ((string label, int first, int last, int line, bool keeps) in spans)
                if (site.Label == label && site.Line >= first && site.Line <= last)
                    return site with { Line = keeps ? line + site.Line - first : line };
            return site;
        }

        return ir with
        {
            LoopSites = [.. ir.LoopSites.Select(Moved)],
            AssertSites = [.. ir.AssertSites.Select(Moved)],
            BoundsSites = [.. ir.BoundsSites.Select(Moved)],
        };
    }
}
