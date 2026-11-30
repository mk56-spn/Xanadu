using System.Collections.Generic;
using System.Linq;
using Xanadu.Slang;
using Xanadu.Ui.Editing;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>A text in the joined whole: its line 1 is the whole's line <c>Start + 1</c>, and it has <c>Count</c> lines.</summary>
internal readonly record struct Placed(Tab Tab, int Start, int Count);

/// <summary>A stack's texts together: joined as the compile reads them, and what the others say to the one being edited.</summary>
internal static class StackTexts
{
    /// <summary>The texts as one (<see cref="ShaderStack.Join"/>; a lone text as it is) and where each one is in it.</summary>
    public static (string Text, List<Placed> Places) Join(string? stack, List<Tab> files, List<StackFile> texts, Func<Tab, string> labelOf)
    {
        if (stack is null)
        {
            TextBuffer only = files[0].Buffer;
            return (only.Text, [new Placed(files[0], 0, only.Lines.Count)]);
        }

        string joined = ShaderStack.Join(stack, texts);
        var places = new List<Placed>();
        foreach ((string label, int line) in SlangShaders.LineMarks(joined))
        {
            if (files.Find(file => labelOf(file) == label) is { } tab)
                places.Add(new Placed(tab, line - 1, tab.Buffer.Lines.Count));
        }

        return (joined, places);
    }

    /// <summary>The text a 1-based line of the whole is on, and its own 1-based line there; null on none (a mark between them).</summary>
    public static (Tab Tab, int Line)? Unjoin(List<Placed> places, int line)
    {
        foreach (Placed place in places)
        {
            if (line > place.Start && line <= place.Start + place.Count)
                return (place.Tab, line - place.Start);
        }

        return null;
    }

    /// <summary>Where another of the texts declares the name at <paramref name="buffer"/>'s caret; null when none does.</summary>
    public static (Tab Tab, int Line, int Column)? Elsewhere(List<Tab> files, TextBuffer buffer)
    {
        string line = buffer.Lines[buffer.Line];
        int from = Math.Min(buffer.Column, line.Length), to = from;
        while (from > 0 && (char.IsLetterOrDigit(line[from - 1]) || line[from - 1] == '_'))
            from--;
        while (to < line.Length && (char.IsLetterOrDigit(line[to]) || line[to] == '_'))
            to++;
        foreach (Tab tab in files.Where(file => file.Buffer != buffer))
        {
            if (to > from && Declaration(tab.Buffer.Text, line[from..to]) is { } at)
                return (tab, at.Line, at.Column);
        }

        return null;
    }

    /// <summary>
    /// The open text's lines, then the other files': what completion and hover read, so a struct or function of any file
    /// is known. The open text's line numbers stay its own.
    /// </summary>
    public static IReadOnlyList<string> With(IReadOnlyList<string> lines, Func<IEnumerable<string>>? others) =>
        others is null ? lines : [.. lines, .. others().SelectMany(text => text.ReplaceLineEndings("\n").Split('\n'))];

    /// <summary>Where the stack's texts first declare <paramref name="name"/> at their top; null when none does.</summary>
    public static (Tab Tab, int Line, int Column)? Declared(List<Tab> files, string name)
    {
        foreach (Tab tab in files)
        {
            if (Declaration(tab.Buffer.Text, name) is { } at)
                return (tab, at.Line, at.Column);
        }

        return null;
    }

    /// <summary>Where a text declares <paramref name="name"/> at its top (<see cref="SlangOutline"/>); line and column from 0, null when it doesn't.</summary>
    private static (int Line, int Column)? Declaration(string text, string name) =>
        SlangOutline.Find(text).Find(entry => entry.Name == name) is { Name: not null } found ? (found.Line, found.Column) : null;
}
