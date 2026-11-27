using System.Collections.Generic;
using System.Linq;
using Xanadu.Logic.Screens;
using Xanadu.Model.Docs;

namespace Xanadu.Logic.Docs;

/// <summary>
/// The docs overlay's entrances. Open takes a chapter's index on the shelf; Read
/// takes a page's index in <see cref="DocsLogic.Pages"/> (every chapter's pages in a row);
/// Step a step's index in <see cref="DocsLogic.Steps"/>; Reset a walkthrough's in <see cref="DocsLogic.Walkthroughs"/>.
/// </summary>
public enum DocsEntrance
{
    Close,
    Open,
    Read,
    Step,
    Reset,
}

/// <summary>
/// The built-in docs with no picture of them: the chapters and their pages,
/// which chapter is open and which page each one is on, which step each
/// walkthrough is on (and how often it was opened, so RESET opens it again), and
/// the entrances a layout binds. Closing is the overlay's business, so it hands that back
/// through <paramref name="close"/>.
/// </summary>
public sealed class DocsLogic : IScreenLogic<DocsEntrance>
{
    /// <summary>The key that drops the docs down and puts them away, from any screen.</summary>
    public const Key Toggle = Key.Quoteleft;

    private readonly Action _close;

    /// <summary>Per chapter, the page it shows (an index into <see cref="Pages"/>), kept while another chapter is open.</summary>
    private readonly int[] _reading;

    /// <summary>Per walkthrough, its step (an index into <see cref="Steps"/>) and how many times a step was opened.</summary>
    private readonly int[] _step, _opened;

    public DocsLogic(IReadOnlyList<DocChapter> chapters, Action close)
    {
        _close = close;
        Chapters = chapters;
        Pages = [.. chapters.SelectMany((chapter, c) => chapter.Pages.Select(page => (c, page)))];
        _reading = [.. Enumerable.Range(0, chapters.Count).Select(c => Pages.FindIndex(p => p.Chapter == c))];

        // A chapter with one page has no tabs of its own, so only pages in bigger chapters need a Read.
        int[] tabbed = [.. Enumerable.Range(0, Pages.Count).Where(i => chapters[Pages[i].Chapter].Pages.Count > 1)];
        Walkthroughs = [.. Pages.SelectMany(page => page.Page.Blocks.OfType<DocWalkthrough>())];
        Steps = [.. Walkthroughs.SelectMany((walkthrough, w) => walkthrough.Steps.Select(step => (w, step)))];
        _step = [.. Enumerable.Range(0, Walkthroughs.Count).Select(w => Steps.FindIndex(s => s.Walkthrough == w))];
        _opened = new int[Walkthroughs.Count];
        Contract = new ScreenContract<DocsEntrance>()
            .Mandatory(DocsEntrance.Close)
            .Mandatory(DocsEntrance.Open, Enumerable.Range(0, chapters.Count).ToArray(), i => chapters[i].Name)
            .Mandatory(DocsEntrance.Read, tabbed, i => Pages[i].Page.Name)
            .Mandatory(DocsEntrance.Step, Enumerable.Range(0, Steps.Count).ToArray(), i => $"step {i + 1}")
            .Mandatory(DocsEntrance.Reset, Enumerable.Range(0, Walkthroughs.Count).ToArray(), i => $"walkthrough {i + 1}");
    }

    public ScreenContract<DocsEntrance> Contract { get; }

    public IReadOnlyList<DocChapter> Chapters { get; }

    /// <summary>Every chapter's pages in a row, each with its chapter's index.</summary>
    public List<(int Chapter, DocPage Page)> Pages { get; }

    /// <summary>The index of the chapter showing.</summary>
    public int Current { get; private set; }

    /// <summary>The index in <see cref="Pages"/> of the page showing.</summary>
    public int Reading => _reading[Current];

    /// <summary>Every walkthrough on every page, in page order, then block order.</summary>
    public List<DocWalkthrough> Walkthroughs { get; }

    /// <summary>Every walkthrough's steps in a row, each with its walkthrough's index.</summary>
    public List<(int Walkthrough, DocStep Step)> Steps { get; }

    /// <summary>The index in <see cref="Steps"/> of the step a walkthrough is on.</summary>
    public int StepOf(int walkthrough) => _step[walkthrough];

    /// <summary>Moves each time a walkthrough's step is opened (picked, or put back by RESET): open it again when it does.</summary>
    public int Opened(int walkthrough) => _opened[walkthrough];

    public void Do(DocsEntrance entrance, int arg)
    {
        switch (entrance)
        {
            case DocsEntrance.Close:
                _close();
                break;
            case DocsEntrance.Open when arg >= 0 && arg < Chapters.Count:
                Current = arg;
                break;
            case DocsEntrance.Read when arg >= 0 && arg < Pages.Count:
                Current = Pages[arg].Chapter;
                _reading[Current] = arg;
                break;
            case DocsEntrance.Step when arg >= 0 && arg < Steps.Count:
                _step[Steps[arg].Walkthrough] = arg;
                _opened[Steps[arg].Walkthrough]++;
                break;
            case DocsEntrance.Reset when arg >= 0 && arg < Walkthroughs.Count:
                _opened[arg]++;
                break;
        }
    }
}
