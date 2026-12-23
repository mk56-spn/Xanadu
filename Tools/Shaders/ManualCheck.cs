using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Xanadu.Host.Tools.ShaderEditing;

namespace Xanadu.Tools.Shaders;

/// <summary>
/// <c>--check-manual</c>: compiles every example in the Manual, and makes each mistake its pages quote to see that the compiler
/// still says that. It prints what is wrong and returns how many things are.
/// </summary>
internal static class ManualCheck
{
    /// <summary>Letters a line of an example has room for beside its picture.</summary>
    private const int MostCode = 57;

    /// <summary>Letters a piece of text holds (<c>engine.text</c>), which a page's line in the search's list is one of.</summary>
    private const int MostAbout = 64;

    public static int Run()
    {
        var book = new ManualBook();
        List<string>[] wrong = [.. book.Pages.Select(_ => new List<string>())];
        Parallel.For(0, book.Pages.Count, new ParallelOptions { MaxDegreeOfParallelism = 4 }, i => Check(book, book.Pages[i], wrong[i]));
        string[] all = [.. wrong.SelectMany(of => of)];
        foreach (string line in all)
            Console.WriteLine(line);
        Console.WriteLine($"Manual: {book.Pages.Count} pages, {book.Pages.Count(page => page.Example is not null)} examples, {book.Names.Count} names, {all.Length} wrong");
        return all.Length;
    }

    private static void Check(ManualBook book, ManualPage page, List<string> wrong)
    {
        void Wrong(string what) => wrong.Add($"Assets/Manual/{page.Name}.md: {what}");
        foreach (ManualNext next in page.Blocks.OfType<ManualNext>().Where(next => book.Pages.All(other => other.Name != next.Page)))
            Wrong($"there is no page '{next.Page}' to read next");
        if (page.About.Length > MostAbout)
            Wrong($"its about line is over {MostAbout} letters, so the search's list would cut it");
        if (page.Example is not { } example)
            return;
        var program = new ManualProgram(example);
        try
        {
            if (program.Compile().Warnings is { Count: > 0 } warnings)
                Wrong($"its example has a warning: {warnings[0]}");
        }
        catch (Exception error)
        {
            Wrong($"its example doesn't compile: {error.Message}");
            return;
        }
        if (example.Drag is not null && program.Shown.All(line => program.DragAt(line) < 0))
            Wrong($"the number to drag, {example.Drag}, isn't in the code it shows");
        if (program.Shown.FirstOrDefault(line => line.Length > MostCode) is { } wide)
            Wrong($"this line runs under the picture, being over {MostCode} letters: {wide}");
        foreach (ManualMistake mistake in page.Blocks.OfType<ManualMistake>())
            if (program.Try(mistake) is var said && said?.Contains(mistake.Message, StringComparison.Ordinal) != true)
                Wrong($"'{mistake.From}' => '{mistake.To}' says: {said ?? "nothing"}");
    }
}
