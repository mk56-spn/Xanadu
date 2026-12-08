using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using XSlang;

namespace Xanadu.Slang;

/// <summary>
/// A stack's <c>.xs</c> files on their way to the runner (Docs/xslang/migration.md, phase 2). A composed body carries
/// each file as written under its <c>#line 1 "stack/file.xs"</c> mark (<see cref="ShaderStack.Compose"/>); the compile
/// lowers those sections first (<see cref="StackLowering"/>): parsed and checked by XSlang, then each as plain Slang at
/// its own lines. Until the back end builds a construct, a section using it is refused with where and why.
/// </summary>
public static partial class XsStack
{
    /// <summary>XSlang's file extension (D3).</summary>
    public const string Extension = ".xs";

    /// <summary>Whether a stack file is XSlang.</summary>
    public static bool Is(string fileName) => fileName.EndsWith(Extension, System.StringComparison.OrdinalIgnoreCase);

    /// <summary>Whether a composed body holds an XSlang section.</summary>
    public static bool Holds(string body) => body.Contains(Extension + "\"\n", System.StringComparison.Ordinal);

    /// <summary>
    /// The body with every XSlang section as plain Slang, lines kept, and the plan those sections make (null when they
    /// declare and run nothing: a lone shade). Throws, worded as Slang's errors are, when a section can't be read or
    /// uses what the back end doesn't build yet. <paramref name="access"/> is what a compile before found each pass
    /// reads and writes, for the order (<see cref="XsAccess"/>); null orders by the headers alone.
    /// </summary>
    public static string Lower(string body, out StackBuild? build, out GraphGroup[] groups, XsAccess? access = null,
        IReadOnlySet<string>? screens = null)
    {
        build = null;
        groups = [];
        List<(int Start, int End, string Label)> sections = Holds(body) ? Sections(body) : [];
        if (sections.Count == 0)
            return body;
        try
        {
            XsProgram program = Parser.Parse(sections.Select(section => (section.Label, body[section.Start..section.End])));
            var lowered = new XsBuild(program, Owner(sections[0].Label), access, screens);
            int at = 0;
            foreach (((int start, int end, _), XsFile file) in sections.Zip(program.Files))
            {
                lowered.Out.Append(body, at, start - at);
                lowered.Append(file);
                at = end;
            }

            lowered.Out.Append(body, at, body.Length - at);
            if (!lowered.Graphs)
                return lowered.Out.ToString();
            try
            {
                lowered.Link();
                BuildParts parts = lowered.Finish();
                groups = lowered.Groups;
                string text = lowered.Out.ToString();
                build = StackBuild.From(text, parts);
                build.Order = lowered.Order;
                return text;
            }
            catch (BuildProblem problem)
            {
                throw new System.InvalidOperationException($"{SlangShaders.Where(sections[0].Label, lowered.Out.ToString(), problem.Index)}: error: {problem.Message}");
            }
        }
        catch (XsError problem)
        {
            throw new System.InvalidOperationException(problem.Message, problem);
        }
    }

    /// <summary>
    /// The plan a body's XSlang sections make, for the tools that add to a stack from what it runs (watches, probes);
    /// null when it makes none or can't be read (the compile then says why).
    /// </summary>
    public static StackBuild? Plan(string body)
    {
        try
        {
            Lower(body, out StackBuild? build, out _);
            return build;
        }
        catch (System.InvalidOperationException)
        {
            return null;
        }
    }

    /// <summary>The stack a section's label names, its folder: what makes its world kinds its own.</summary>
    private static string Owner(string label) => label.LastIndexOf('/') is var slash and > 0 ? label[..slash] : label;

    /// <summary>The XSlang sections: from just past each <c>#line 1 "….xs"</c> mark to the next mark or the end.</summary>
    internal static List<(int Start, int End, string Label)> Sections(string body)
    {
        MatchCollection marks = LineMark().Matches(body);
        List<(int, int, string)> sections = [];
        for (int k = 0; k < marks.Count; k++)
        {
            string label = marks[k].Groups["label"].Value;
            if (!Is(label))
                continue;
            int start = marks[k].Index + marks[k].Length;
            int end = k + 1 < marks.Count ? marks[k + 1].Index : body.Length;
            sections.Add((start, end, label));
        }

        return sections;
    }

    [GeneratedRegex("^#line 1 \"(?<label>[^\"\\n]*)\"\\n", RegexOptions.Multiline)]
    private static partial Regex LineMark();
}
