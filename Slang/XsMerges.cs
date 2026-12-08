using System.Collections.Generic;
using System.Linq;
using System.Text;
using Xanadu.Core.Rendering;
using XSlang;

namespace Xanadu.Slang;

/// <summary>
/// A draw's <c>merge … into …;</c> statements, for quad draws (<see cref="XsDraws"/>) and mesh draws
/// (<see cref="XsMeshDraws"/>) alike: one colour into <c>frame</c>, or one value into each of several images of the
/// stack, all with one blend. Into images, the fragment fills a struct, a field an image, and returns it.
/// </summary>
internal sealed class XsMerges(XsFile file, SystemItem system)
{
    private readonly List<(string Target, string Value, Span At, string Written, int Line)> _merges = [];

    /// <summary>The one blend every merge says; null for none.</summary>
    public BlendMode? Blend { get; private set; }

    public bool Any => _merges.Count > 0;

    /// <summary>Into the frame, not images.</summary>
    public bool ToFrame => _merges.Count > 0 && _merges[0].Target == "frame";

    /// <summary>The distinct images merged into; empty when the frame is.</summary>
    public string[] Targets => ToFrame ? [] : [.. _merges.Select(merge => merge.Target).Distinct()];

    /// <summary>Reads one <c>merge</c> statement.</summary>
    public void Add(Statement statement)
    {
        XSlang.Token[] words = [.. file.Tokens.Where(token => token.Start >= statement.At.Start && token.End <= statement.At.End)];
        BlendMode? said = XsDraws.Merge(file, statement, words, out string target, out string value);
        if (said is not null && Blend is not null && said != Blend)
            throw new XsError(file.Label, statement.Line, $"a draw blends one way: every merge of {system.Name} says the same blend");
        Blend ??= said;
        _merges.Add((target, value, Relative(statement.At), statement.At.Of(file.Text), statement.Line));
    }

    /// <summary>
    /// Checks the merges, adds the swaps that turn them and the fragment block into a function <paramref name="look"/>
    /// (opening with <paramref name="prelude"/>), and returns the draw's outputs and, into images, the text of the
    /// struct <paramref name="outName"/> the function returns.
    /// </summary>
    public (DrawOutput[] Outputs, string OutStruct) Lower(Statement? fragment, IReadOnlyList<ImageItem> images, string look, string prelude, string outName,
        List<(Span, string)> swaps)
    {
        string label = file.Label;
        if (_merges.Count == 0 || fragment is null)
            throw new XsError(label, system.Line, $"{system.Name} merges nothing: its each fragment block says merge colour into frame;");
        if (system.Opaque && (!ToFrame || Blend is not null))
            throw new XsError(label, system.Line, $"an [Opaque] draw merges into frame with no blend: it writes the depth, overwrites and never discards");
        if (ToFrame && _merges.Exists(merge => merge.Target != "frame") || !ToFrame && _merges.Exists(merge => merge.Target == "frame"))
            throw new XsError(label, system.Line, $"{system.Name} merges one colour into frame, or into images of the stack, not both");

        if (ToFrame)
        {
            foreach ((_, string value, Span at, string written, _) in _merges)
                swaps.Add((at, $"return ({value});" + Emit.Blank(written)));
            swaps.Add(XsDraws.Fragment(file, system, fragment, look, prelude));
            return ([new DrawOutput(null, "float4")], "");
        }

        string[] targets = Targets;
        if (targets.Length > 1)
        {
            var seen = new HashSet<string>();
            foreach ((string target, _, _, _, int line) in _merges)
            {
                if (!seen.Add(target))
                    throw new XsError(label, line, $"{system.Name} merges into {target} twice; once a fragment");
            }
        }

        var outputs = new List<DrawOutput>();
        var fields = new StringBuilder();
        foreach (string target in targets)
        {
            ImageItem image = images.FirstOrDefault(declared => declared.Name == target)
                ?? throw new XsError(label, system.Line, $"{system.Name} merges into {target}, which isn't frame or an image of the stack");
            fields.Append($" {image.Type} {target};");
            outputs.Add(new DrawOutput(target, image.Type));
        }

        foreach ((string target, string value, Span at, string written, _) in _merges)
        {
            string body = targets.Length == 1
                ? $"{{ xanaduOut.{target} = ({value}); return xanaduOut; }}"
                : $"xanaduOut.{target} = ({value});";
            swaps.Add((at, body + Emit.Blank(written)));
        }

        swaps.Add(XsDraws.Fragment(file, system, fragment, look, $"{prelude} {outName} xanaduOut;", outName));
        Span inside = Inside(fragment);
        swaps.Add((new Span(inside.End - system.Body.Start, inside.End + 1 - system.Body.Start), "return xanaduOut; }"));
        return ([.. outputs], $"struct {outName} {{{fields} }};");
    }

    private Span Relative(Span at) => new(at.Start - system.Body.Start, at.End - system.Body.Start);

    /// <summary>Between the fragment block's braces.</summary>
    private Span Inside(Statement fragment)
    {
        int k = file.Tokens.Select((token, at) => (token, at)).First(entry => entry.token.Start >= fragment.At.End && entry.token.Is("{")).at;
        int open = k, depth = 0;
        for (; k < file.Tokens.Count; k++)
        {
            depth += file.Tokens[k].Is("{") ? 1 : file.Tokens[k].Is("}") ? -1 : 0;
            if (depth == 0)
                break;
        }

        return new Span(file.Tokens[open].End, file.Tokens[k].Start);
    }
}
