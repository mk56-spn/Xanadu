using System.Collections.Generic;
using System.Linq;

namespace Xanadu.Slang;

/// <summary>A top-level declaration ready to move into a new stack file: its name, the file name, the file's text, and the edit that removes it from the current file.</summary>
public sealed record MoveToFilePlan(string Name, string FileName, string Content, SlangEdit Removal);

/// <summary>
/// Move a top-level function, fragment, system or type out of the current stack file into its own <c>.xs</c> file
/// named after it (keeping the current file's folder prefix). Because a stack's files are composed as one unit
/// (<see cref="ShaderStack.Compose"/>), callers need no new imports.
/// </summary>
public static class SlangMoveToFile
{
    public const string Title = "Move to own file";

    /// <summary>Works out the move for the declaration holding <paramref name="line"/> (from 0), or why it can't move.</summary>
    public static (MoveToFilePlan? Plan, string? Refused) For(
        IReadOnlyList<string> lines, int line, string currentFile, IEnumerable<string> existingFiles)
    {
        List<OutlineEntry> outline = SlangOutline.Find(string.Join('\n', lines));
        if (SlangOutline.At(outline, line) is not { } entry || entry.Kind == OutlineKind.Global)
            return (null, "Put the caret in a function, system, or type to move it to its own file");
        if (outline.Count <= 1)
            return (null, $"{entry.Name} is already the only declaration in this file");

        int prevEnd = outline.Where(other => other.LastLine < entry.FirstLine).Select(other => other.LastLine).DefaultIfEmpty(-1).Max();
        int first = LeadingComments(lines, entry.FirstLine, prevEnd);
        int last = entry.LastLine;
        string content = string.Join('\n', Enumerable.Range(first, last - first + 1).Select(i => lines[i])) + "\n";

        int slash = currentFile.LastIndexOf('/');
        string folder = slash >= 0 ? currentFile[..(slash + 1)] : "";
        string fileName = ShaderStack.FreeName(existingFiles, folder + entry.Name);

        return (new MoveToFilePlan(entry.Name, fileName, content, Removal(lines, first, last)), null);
    }

    /// <summary>Pulls contiguous doc/line comments immediately above <paramref name="first"/> into the moved text.</summary>
    private static int LeadingComments(IReadOnlyList<string> lines, int first, int prevEnd)
    {
        int start = first;
        while (start - 1 > prevEnd && lines[start - 1].TrimStart().StartsWith("//", StringComparison.Ordinal))
            start--;
        return start;
    }

    /// <summary>Removes lines <paramref name="first"/>..<paramref name="last"/> along with one adjacent blank line so no double gap stays behind.</summary>
    private static SlangEdit Removal(IReadOnlyList<string> lines, int first, int last)
    {
        int start = first, end = last;
        if (end + 1 < lines.Count && lines[end + 1].Trim().Length == 0)
            end++;
        while (start == 0 && end + 1 < lines.Count && lines[end + 1].Trim().Length == 0)
            end++;

        if (end + 1 < lines.Count)
            return new SlangEdit(start, 0, 0, "", end + 1);

        while (start > 0 && lines[start - 1].Trim().Length == 0)
            start--;
        return start > 0
            ? new SlangEdit(start - 1, lines[start - 1].Length, lines[end].Length, "", end)
            : new SlangEdit(0, 0, lines[end].Length, "", end);
    }
}
