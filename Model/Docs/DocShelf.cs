using System.Collections.Generic;

namespace Xanadu.Model.Docs;

/// <summary>
/// Every chapter the built-in docs hold, in tab order. Most are placeholder;
/// real pages will come from files through Storage, and this shelf is what
/// they will fill. Walkthroughs open their steps from <c>Assets/DocShaders</c>.
/// </summary>
public static class DocShelf
{
    private const string Paragraph =
        "Lorem ipsum dolor sit amet, consectetur adipiscing elit, sed do eiusmod tempor " +
        "incididunt ut labore et dolore magna aliqua. Ut enim ad minim veniam, quis nostrud " +
        "exercitation ullamco laboris nisi ut aliquip ex ea commodo consequat. Duis aute irure " +
        "dolor in reprehenderit in voluptate velit esse cillum dolore eu fugiat nulla pariatur.";

    private const string Lorem = Paragraph + "\n\n" + Paragraph;

    public static IReadOnlyList<DocChapter> Chapters { get; } =
    [
        new("SHADERS",
        [
            new DocPage("OVERVIEW", "Shaders")
                .Text(Paragraph)
                .Shader("Assets/Shaders/Learn/fire", 960, 360)
                .Text(Paragraph),
            FirstBox.Page,
            MeshShaders.Page,
            FirstParticles.Page,
            RememberingFrames.Page,
            Mirroring.Page,
            Caching.Page,
            Flares.Page,
            Beams.Page,
            MovingToTheBeat.Page,
            Filters.Page,
            LinesAndText.Page,
            MarbleGame.Page,
            GpuUi2D.Page,
            GpuUi3D.Page,
        ]),
        Placeholder("SONGS", "Songs"),
        Placeholder("UI", "UI"),
        Placeholder("PARTICLES", "Particles"),
        Placeholder("LEVELS", "Levels"),
        Placeholder("EDITOR", "Editor"),
    ];

    private static DocChapter Placeholder(string name, string title) => new(name, [new DocPage(name, title).Text(Lorem)]);
}
