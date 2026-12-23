using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Xanadu.Slang;
using Xanadu.Slang.Spine;

namespace Xanadu.Host.Tools.ShaderEditing;

/// <summary>What the Manual shows beside its own pages: the reader's project, the declaration the caret is in, and what is wrong with it, and what the game takes.</summary>
internal sealed record ManualReader(IReadOnlyList<ManualFile> Project, ManualDeclaration? Caret, SlangProblem? Problem, Func<string, double?> PassMs, double BudgetMs);

/// <summary>What a row of the Manual can do when it is clicked.</summary>
internal sealed record ManualDoes(Action<string> Open, Action<string, int> GoTo, Action<LibraryName> OpenName, Action<string> Copy, Action<ManualProgram> PutIn, Action<string> Edit, Action Pause, Action Restart);

/// <summary>
/// The Manual as rows: the contents, the page (or what a search found, its answer first), and the same thing in the reader's own
/// code. Everything is made again when any of it changes.
/// </summary>
internal sealed class ManualView(ManualBook book, ManualDoes does)
{
    private const float ContentsWidth = 272, PageWidth = 880, YoursWidth = 552, PictureWidth = 380, PictureHeight = 300, CodePad = 16;
    private const string NamesPage = "names:";
    private readonly Dictionary<string, ManualProgram> _programs = [];

    public List<Action> Actions { get; } = [];
    public ManualRows[] Columns { get; private set; } = [];

    /// <summary>The example on the page and where it runs; no width without one.</summary>
    public ManualExample? Example { get; private set; }
    public Rect2 Picture { get; private set; }

    public ManualProgram Program(ManualExample example) =>
        _programs.TryGetValue(example.Name, out ManualProgram? program) ? program : _programs[example.Name] = new ManualProgram(example);

    public void Build(string page, string typed, ManualReader reader, float dragged, bool paused, string? problem)
    {
        Actions.Clear();
        (Example, Picture) = (null, default);
        Columns = [new(ContentsWidth, Actions), new(PageWidth, Actions), new(YoursWidth, Actions)];
        bool searching = ManualBook.Wanted(typed).Length > 0;
        BuildContents(Columns[0], searching ? "" : page);
        if (searching)
        {
            BuildFound(Columns[1], typed, dragged, paused, problem);
            BuildUses(Columns[2], typed, reader);
        }
        else if (page.StartsWith(NamesPage))
        {
            BuildNames(Columns[1], page[NamesPage.Length..]);
            BuildYours(Columns[2], null, reader);
        }
        else
        {
            BuildPage(Columns[1], book.Page(page), dragged, paused, problem);
            BuildYours(Columns[2], book.Page(page), reader);
        }
    }

    // The contents.

    private void BuildContents(ManualRows rows, string page)
    {
        foreach (IGrouping<string, ManualPage> shelf in book.Pages.GroupBy(p => p.Shelf))
        {
            rows.Heading(shelf.Key);
            rows.Gap(4);
            foreach (ManualPage entry in shelf)
                Entry(entry.Title, entry.Name, entry.Name == page);
            rows.Gap(18);
        }
        rows.Heading("Every name");
        rows.Gap(4);
        foreach (string package in new[] { "engine", "ui", "render" })
            Entry(package, NamesPage + package, page.StartsWith(NamesPage + package));

        void Entry(string title, string name, bool here) => rows.Row(27,
            [new(title, Ink: here ? ManualInk.Accent : ManualInk.Text, Face: here ? ManualFace.Semibold : ManualFace.Sans)], click: () => does.Open(name));
    }

    // A page.

    private void BuildPage(ManualRows rows, ManualPage page, float dragged, bool paused, string? problem)
    {
        rows.Row(68, [new(page.Title, 48, ManualInk.Bright, ManualFace.Light)]);
        ManualBlock? before = null;
        foreach (ManualBlock block in page.Blocks)
        {
            switch (block)
            {
                case ManualText text:
                    if (before is ManualText or ManualMeaning or ManualExample)
                        rows.Gap(before is ManualText ? 6 : 14);
                    // After a mistake's own words, what to do about it is said in the size of a note.
                    if (before is ManualMistake)
                        rows.Paragraph(text.Text, 15, 24);
                    else
                        rows.Paragraph(text.Text, ink: text.Dim ? ManualInk.Dim : ManualInk.Text);
                    break;
                case ManualHeading heading:
                    rows.Gap(22);
                    rows.Heading(heading.Text);
                    break;
                case ManualMeaning meaning:
                    rows.Meaning(meaning.Code, 260, meaning.Text);
                    break;
                case ManualExample example:
                    rows.Gap(16);
                    BuildExample(rows, example, dragged, paused, problem);
                    break;
                case ManualMistake mistake:
                    rows.Gap(10);
                    rows.Paragraph("“" + mistake.Message + "”", 15, 24, ManualInk.Accent, ManualFace.Semibold);
                    break;
            }
            before = block;
        }
        rows.Gap(40);
    }

    /// <summary>The example's code, with room at its right where it runs, and what can be done with it below.</summary>
    private void BuildExample(ManualRows rows, ManualExample example, float dragged, bool paused, string? problem)
    {
        ManualProgram program = Program(example);
        Example = example;
        float top = rows.Height, codeWidth = PageWidth - PictureWidth;
        Pad();
        bool found = false;
        foreach (string line in program.Shown)
        {
            int at = found ? -1 : program.DragAt(line);
            found |= at >= 0;
            rows.Code(line, CodePad, codeWidth, ManualInk.Inset, at < 0 ? null : (at, program.Drag!.Length, Shown(dragged, program.Drag)));
        }
        if (rows.Height - top < PictureHeight - 12)
            rows.Row(PictureHeight - 12 - (rows.Height - top), [], fill: ManualInk.Inset, rowWidth: codeWidth);
        Pad();
        Picture = new Rect2(codeWidth, top, PictureWidth, PictureHeight);
        rows.Gap(6);
        if (problem is not null)
            rows.Paragraph(problem.Split('\n')[0], 15, 24, ManualInk.Accent);
        else
            rows.Row(30, [new(example.Caption, Ink: ManualInk.Dim)]);
        // Three and then two: a row holds seven pieces, the gaps among them.
        rows.Choices(("Copy the code", () => does.Copy(string.Join('\n', [.. program.Usings, "", program.Whole]).Trim() + "\n")), ("Put it in the file you have open", () => does.PutIn(program)),
            ("Open it in the editor", () => does.Edit(ManualProgram.Folder + example.Name)));
        rows.Choices((paused ? "Go on" : "Pause", does.Pause), ("Start it again", does.Restart));

        void Pad() => rows.Row(12, [], fill: ManualInk.Inset, rowWidth: codeWidth);
    }

    /// <summary>A number as the example writes it: with as many decimals.</summary>
    public static string Shown(float value, string written)
    {
        int point = written.IndexOf('.');
        return value.ToString(point < 0 ? "0" : "0." + new string('0', written.Length - point - 1), CultureInfo.InvariantCulture);
    }

    private void BuildNames(ManualRows rows, string which)
    {
        rows.Row(68, [new(which, 48, ManualInk.Bright, ManualFace.Light)]);
        LibraryName[] names = [.. book.Names.Where(name => name.Module == which)];
        if (names.Length == 0)
        {
            foreach (IGrouping<string, LibraryName> module in book.Names.Where(name => name.Module.StartsWith(which + ".")).GroupBy(name => name.Module))
                rows.Row(32, [new(module.Key, 16, ManualInk.Bright, ManualFace.Semibold, 260), new(Several(module.Count(), "name"), Ink: ManualInk.Dim)],
                    ManualRow.Line, () => does.Open(NamesPage + module.Key));
            return;
        }
        rows.Paragraph("Write `using " + which + ";` at the top of a file to use these. Click one to see how it is made.", ink: ManualInk.Dim);
        rows.Gap(12);
        foreach (LibraryName name in names)
        {
            rows.Row(26, [ManualRows.CodeSpan(name.Declaration)], click: () => does.OpenName(name));
            foreach (string line in ManualRows.Wrapped(name.About.Length > 0 ? name.About : "Nothing is written about it yet.", PageWidth, 15))
                rows.Row(22, [new(line, Ink: ManualInk.Dim)]);
            rows.Row(8, [], ManualRow.Line);
            rows.Gap(8);
        }
    }

    // A search.

    private void BuildFound(ManualRows rows, string typed, float dragged, bool paused, string? problem)
    {
        rows.Row(64, [new(typed, 40, ManualInk.Bright, ManualFace.Light)], ManualRow.Ink);
        rows.Gap(20);
        List<ManualPage> pages = book.Find(typed);
        if (pages.Count == 0)
        {
            rows.Paragraph("No page is about that yet. The engine's names that match it are below, if there are any.");
            rows.Gap(16);
        }
        else
        {
            ManualPage best = pages[0];
            rows.Row(34, [new(best.Title, 24, ManualInk.Bright, ManualFace.Semibold)], click: () => does.Open(best.Name));
            rows.Paragraph(best.About);
            rows.Gap(14);
            if (best.Example is { } example)
                BuildExample(rows, example, dragged, paused, problem);
            rows.Gap(20);
            rows.Heading("Pages");
            foreach (ManualPage page in pages.Take(6))
                rows.Row(38, [new(page.Title, 16, ManualInk.Bright, ManualFace.Semibold, 230), new(page.About, Flags: ManualPiece.Grow), new(page.Shelf, 13, ManualInk.Muted)],
                    ManualRow.Line, () => does.Open(page.Name));
        }
        LibraryName[] names = [.. book.FindNames(typed).Take(8)];
        if (names.Length == 0)
            return;
        rows.Gap(22);
        rows.Heading("Names");
        foreach (LibraryName name in names)
            rows.Meaning(name.Name, 230, name.About.Length > 0 ? name.About : "In " + name.Module, () => does.OpenName(name));
        rows.Gap(40);
    }

    /// <summary>Where the reader's own code has the words looked for: names it declares, and the systems that use them.</summary>
    private void BuildUses(ManualRows rows, string typed, ManualReader reader)
    {
        string[] wanted = ManualBook.Wanted(typed);
        var found = new List<(ManualFile File, OutlineEntry Entry)>();
        foreach (ManualFile file in reader.Project)
            found.AddRange(file.Outline.Where(entry => wanted.Any(word => entry.Name.Contains(word, StringComparison.OrdinalIgnoreCase))).Select(entry => (file, entry)));
        rows.Gap(34);
        rows.Heading("In your project");
        if (found.Count == 0)
            rows.Paragraph("Nothing you have made has a name like that.", 15, 34, ManualInk.Dim);
        foreach ((ManualFile file, OutlineEntry entry) in found.Take(8))
            Place(rows, entry.Name, "", file, entry.Line);
        foreach ((_, OutlineEntry entry) in found.Where(f => f.Entry.Kind is OutlineKind.Type or OutlineKind.Global).Take(2))
        {
            rows.Gap(24);
            rows.Heading($"Where {entry.Name} is used");
            var word = new System.Text.RegularExpressions.Regex($@"\b{entry.Name}\b");
            foreach ((ManualFile file, OutlineEntry by, int line) in reader.Project.SelectMany(file => file.Outline
                         .Where(by => by.Name != entry.Name)
                         .Select(by => (file, by, Array.FindIndex(file.Lines, by.FirstLine, Math.Min(by.LastLine + 1, file.Lines.Length) - by.FirstLine, word.IsMatch))))
                         .Where(use => use.Item3 >= 0).Take(8))
                Place(rows, by.Name, file.Lines[line].Trim(), file, line);
        }
    }

    // The reader's own code.

    private void BuildYours(ManualRows rows, ManualPage? page, ManualReader reader)
    {
        if (reader.Problem is { } problem)
        {
            rows.Heading("What the compiler says about it", $"line {problem.Line}");
            rows.Gap(8);
            rows.Paragraph(problem.Message.Split('\n')[0], 15, 24, ManualInk.Accent, ManualFace.Semibold);
            if (book.About(problem.Message) is { } explains && explains != page)
                rows.Choices(("What that means", () => does.Open(explains.Name)));
            rows.Gap(26);
        }
        if (reader.Caret is { } caret)
            BuildCaret(rows, caret, reader);
        else
        {
            rows.Heading("In your code");
            rows.Gap(10);
            rows.Paragraph("Put the caret in a function or a declaration, and this side explains it.", ink: ManualInk.Dim);
        }
        BuildLike(rows, page, reader);
        ManualNext[] next = [.. page?.Blocks.OfType<ManualNext>() ?? []];
        if (next.Length == 0)
            return;
        rows.Gap(26);
        rows.Heading("Read next");
        foreach (ManualNext link in next)
        {
            rows.Gap(8);
            rows.Row(27, [new(book.Page(link.Page).Title, 17, ManualInk.Bright, ManualFace.Semibold)], click: () => does.Open(link.Page));
            rows.Paragraph(link.Why, 15, 23, ManualInk.Dim);
        }
    }

    private void BuildCaret(ManualRows rows, ManualDeclaration caret, ManualReader reader)
    {
        ManualFile file = caret.File;
        rows.Heading("In your code", $"{file.ShortName}, line {caret.Entry.Line + 1}");
        rows.Gap(12);
        foreach (string line in ManualRows.Wrapped(caret.Header, YoursWidth * 0.95f, 17).Take(3))
            rows.Row(ManualRows.CodeHeight, [ManualRows.CodeSpan(line)], click: () => does.GoTo(file.Label, caret.Entry.Line));
        rows.Gap(8);
        if (caret.Kind is ManualKind.System or ManualKind.Look)
        {
            (string runs, string does_) = caret.Sentences();
            rows.Paragraph(runs, 17, 27);
            rows.Paragraph(caret.Kind == ManualKind.Look ? "work out the colour of each of its pixels." : does_, 17, 27);
            rows.Gap(12);
            foreach (ManualParameter p in caret.Parameters)
                rows.Meaning(p.Text.Length > 20 && p.Name.Length > 0 ? p.Text.Split(' ')[^1] : p.Text, 190, caret.Use(p, reader.Project));
        }
        else
            rows.Paragraph(caret.Kind switch
            {
                ManualKind.List => $"{caret.Entry.Name} is a list: it runs what it names, from top to bottom.",
                ManualKind.Component => "Something an entity can have. The systems below ask for it.",
                ManualKind.Prefab => "What a new entity of this kind is made with.",
                ManualKind.Singleton => "One of a kind. Any code reaches it by its name.",
                ManualKind.Event => "Something that happens. It lasts one frame.",
                ManualKind.Helper => "A function that other code calls, with what it needs.",
                _ => "A name of your own.",
            }, 17, 27);
        if (caret.Kind != ManualKind.System)
            return;
        rows.Gap(26);
        rows.Heading("Right now");
        if (reader.PassMs(caret.Entry.Name) is { } ms)
            Fact("Takes", $"{ms:0.000} ms of {reader.BudgetMs:0.00}");
        (ManualFile File, OutlineEntry Entry, int Line)? called = CalledBy(caret, reader);
        if (called is var (at, by, line_))
            Fact("Called by", $"{by.Name}, on line {line_ + 1} of {at.ShortName}", () => does.GoTo(at.Label, line_));
        else
            Fact("Called by", "nothing, so it never runs");

        void Fact(string name, string value, Action? click = null) => rows.Row(30, [new(name, Ink: ManualInk.Dim, Flags: ManualPiece.Grow), new(value)], ManualRow.Line, click);
    }

    private static (ManualFile File, OutlineEntry Entry, int Line)? CalledBy(ManualDeclaration caret, ManualReader reader)
    {
        var call = new System.Text.RegularExpressions.Regex($@"(?<!void )\b{caret.Entry.Name}\s*\(");
        foreach (ManualFile file in reader.Project)
            for (int line = 0; line < file.Lines.Length; line++)
                if (call.IsMatch(file.Lines[line].Split("//")[0]) && SlangOutline.At(file.Outline, line) is { } by && (by.Name != caret.Entry.Name || file.Label != caret.File.Label))
                    return (file, by, line);
        return null;
    }

    /// <summary>The project's other declarations like the one at the caret (that share a component with it), or like what the page is about.</summary>
    private void BuildLike(ManualRows rows, ManualPage? page, ManualReader reader)
    {
        string about = reader.Caret?.Page ?? page?.Name ?? "";
        HashSet<string> types = [.. reader.Caret is { Kind: ManualKind.Component } component ? [component.Entry.Name] : reader.Caret?.Types ?? []];
        ManualDeclaration[] all = [.. reader.Project.SelectMany(file => file.Outline.Select(entry => new ManualDeclaration(file, entry)))
            .Where(d => d.Entry != reader.Caret?.Entry || d.File.Label != reader.Caret.File.Label)];
        ManualDeclaration[] like = [.. all.Where(d => d.Kind is (ManualKind.System or ManualKind.Look) && d.Types.Any(types.Contains)).Take(7)];
        string title = "What uses the same things";
        if (like.Length == 0)
            (like, title) = ([.. all.Where(d => d.Page == about && about != "first").Take(7)], "Others like it in your project");
        if (like.Length == 0)
            return;
        rows.Gap(26);
        rows.Heading(title);
        foreach (ManualDeclaration d in like)
            Place(rows, d.Entry.Name, d.Types.Any() ? string.Join(", ", d.Types.Distinct()) : "", d.File, d.Entry.Line);
    }

    /// <summary>A place in the reader's project: a name, a word about it, and where it is. A click goes there.</summary>
    private void Place(ManualRows rows, string name, string what, ManualFile file, int line) => rows.Row(30,
        [new(name, Ink: ManualInk.Accent, Face: ManualFace.Semibold, Width: 190), new(what.Length > 44 ? what[..43] + "…" : what, Flags: ManualPiece.Grow), new($"{file.ShortName} {line + 1}", 13, ManualInk.Muted)],
        ManualRow.Line, () => does.GoTo(file.Label, line));

    private static string Several(int count, string what) => count == 1 ? $"1 {what}" : $"{count} {what}s";
}
