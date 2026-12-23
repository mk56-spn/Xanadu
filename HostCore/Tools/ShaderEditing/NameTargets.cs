using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Friflo.Engine.ECS;
using Xanadu.Slang;
using Xanadu.Slang.Spine;
using Xanadu.Ui.Editing;
using XSlang;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>
/// Where a name of the text shown leads, as places of the session: what the analysis links it to (<see cref="Definition"/>),
/// in the text, another of the stack's or a module's file, else where the shader library declares it.
/// </summary>
internal sealed partial class NameTargets(EditorAnalysis analysis, Func<Entity> shown, Func<EditorLibrary> library)
{
    /// <summary>A vector's parts, which no text declares.</summary>
    [GeneratedRegex("^(?:[xyzw]{1,4}|[rgba]{1,4})$")]
    private static partial Regex Swizzle();

    public EditorAnalysis Analysis => analysis;

    /// <summary>The name at a place of the text shown as it is now, and all it may mean; null when no name is there or the text is still being read.</summary>
    public (Definition Name, List<CodePlace> Places)? At(TextBuffer buffer, int line, int column)
    {
        if (analysis.NamesFor(buffer) is not { } names || names.DefinitionAt(0, line, column) is not { } found)
            return null;
        List<CodePlace> places = [.. found.Targets.Where(Shares).Select(PlaceOf)];
        return (found, places.Count > 0 ? places : InLibrary(buffer, found));
    }

    /// <summary>Whether a Ctrl+click on the name would go somewhere: to what it means, or, on a declaration, to a use of it.</summary>
    public bool Leads(Definition name, List<CodePlace> places) =>
        places.Count > 0 && (!name.Declares || analysis.NamedElsewhere.Contains(name.Name) || analysis.Names!.UsesOf(name.Targets[0]).Count > 0);

    /// <summary>What each place declares, for a box over the name: its signature and comment, and the file it is in when that is another.</summary>
    public List<Completion> Describe(Definition name)
    {
        var found = new List<Completion>();
        foreach (Place target in name.Targets.Where(Shares))
        {
            CodePlace place = PlaceOf(target);
            string text = target.File > analysis.Others.Count ? analysis.Modules[target.File - 1 - analysis.Others.Count].Text : Texts.Buffer(place.Text).Text;
            if (SlangQuickInfo.Of(text, target.Line, target.Column) is not { } info)
                continue;
            string at = target.File == 0 ? "" : $"{(info.Doc is null ? "" : "\n\n")}{LabelOf(place)}:{target.Line + 1}";
            found.Add(at.Length > 0 ? info with { Doc = info.Doc + at } : info);
        }

        return found;
    }

    /// <summary>What a name of a frame list that no text declares is, when it is the engine's (<c>cmd.Spawn</c>) or Slang's, and where it starts.</summary>
    public (List<Completion> Found, int Start)? DescribeEngine(TextBuffer buffer, int line, int column)
    {
        string text = buffer.Lines[line];
        if (analysis.Modules.Count == 0 || analysis.NamesFor(buffer) is not { } names || column >= text.Length || !IsWord(text[column]))
            return null;
        while (column > 0 && IsWord(text[column - 1]))
            column--;
        return FrameCompletions.DescribeAt(names, text, line, column) is { Count: > 0 } found ? (found, column) : null;

        static bool IsWord(char c) => char.IsLetterOrDigit(c) || c == '_';
    }

    /// <summary>A place's file as a reader knows it.</summary>
    public static string LabelOf(CodePlace place) => place.Path is { } path ? CodePlace.LabelOf(path) : place.Text.IsNull ? CodePlace.EngineLabel : Texts.Label(place.Text);

    /// <summary>The line a place is on, for a list of places.</summary>
    public string LineAt(Place target) => target.File > analysis.Others.Count
        ? analysis.Modules[target.File - 1 - analysis.Others.Count].Text.Split('\n')[target.Line].Trim()
        : Texts.Buffer(PlaceOf(target).Text).Lines is var lines && target.Line < lines.Count ? lines[target.Line].Trim() : "";

    /// <summary>The place of the session a place in the texts read is.</summary>
    public CodePlace PlaceOf(Place target)
    {
        int module = target.File - 1 - analysis.Others.Count;
        return module >= 0 ? new CodePlace(default, analysis.Modules[module].Path, target.Line, target.Column)
            : new CodePlace(target.File == 0 ? shown() : analysis.Others[target.File - 1], null, target.Line, target.Column);
    }

    /// <summary>A module of the shader library is read beside the stack's files, but none of its names are theirs.</summary>
    private bool Shares(Place target) => target.File == 0 || analysis.XSlang;

    private List<CodePlace> InLibrary(TextBuffer buffer, Definition name)
    {
        // In a frame list, a member nothing declares is the engine's (a pool's count, an entity's AddChild): the library's of that name is another.
        string line = buffer.Lines[name.At.Line];
        bool member = line[..name.At.Column].TrimEnd().EndsWith('.');
        if (member && (analysis.Modules.Count > 0 || Swizzle().IsMatch(name.Name)))
            return [];
        return [.. library().Declarations.FindAll(line, name.At.Column).Where(place => !SpineSources.Holds(place.Path))
            .Select(place => new CodePlace(default, place.Path, place.Line, place.Column))];
    }
}
