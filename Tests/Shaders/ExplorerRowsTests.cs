using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using Xanadu.Host.Tools.ShaderEditing;
using Xanadu.Slang;

namespace Xanadu.Tests.Shaders;

/// <summary>
/// A row just made (<see cref="NameNew"/>) is sent once with <see cref="IdeFileRow.Rename"/> and the rows above it
/// opened, so the explorer's tree selects it and edits its name as it arrives (Docs/engine.md §2 step 7).
/// </summary>
[TestFixture]
public sealed class ExplorerRowsTests
{
    private static readonly IReadOnlyList<ShaderPlace> Places =
    [
        new("Assets/Shaders/Learn", false, false),
        new("Assets/Shaders/Learn/planet", true, false),
        new("Assets/Shaders/Learn/new_folder", false, false),
    ];

    private static readonly IReadOnlyList<FileLook> Files = [new("shade.xs", null, 0, 0), new("part.xs", null, 0, 0)];

    private static string NameOf(IdeFileRow row) =>
        new string([.. Enumerable.Range(0, 48).Select(i => (char)((row.Name[i >> 2] >> ((i & 3) * 8)) & 0xFF)).TakeWhile(c => c != 0)]);

    private static IdeFileRow[] Renaming(ExplorerRows rows) => [.. rows.Rows.Where(row => (row.Flags & IdeFileRow.Rename) != 0)];

    [Test]
    public void ANewPlaceIsSentOnceToBeNamed()
    {
        var rows = new ExplorerRows();
        rows.Show(Places, "Assets/Shaders/Learn/planet", Files, null, new HashSet<string>());
        Assert.That(Renaming(rows), Is.Empty);

        rows.Name(new NameNew("Assets/Shaders/Learn/new_folder"));
        Assert.That(rows.Show(Places, "Assets/Shaders/Learn/planet", Files, null, new HashSet<string>()), Is.True);
        IdeFileRow named = Renaming(rows).Single();
        Assert.That(NameOf(named), Is.EqualTo("new_folder/"));
        Assert.That(rows.Rows[named.Parent].Flags & IdeFileRow.Reveal, Is.Not.Zero);

        Assert.That(rows.Show(Places, "Assets/Shaders/Learn/planet", Files, null, new HashSet<string>()), Is.False);
    }

    [Test]
    public void ANewFileWaitsUntilItShows()
    {
        var rows = new ExplorerRows();
        rows.Name(new NameNew("Assets/Shaders/Learn/planet", "extra.xs"));
        rows.Show(Places, "Assets/Shaders/Learn/planet", Files, null, new HashSet<string>());
        Assert.That(Renaming(rows), Is.Empty);

        IReadOnlyList<FileLook> more = [.. Files, new("extra.xs", null, 0, 0)];
        rows.Show(Places, "Assets/Shaders/Learn/planet", more, null, new HashSet<string>());
        Assert.That(NameOf(Renaming(rows).Single()), Is.EqualTo("extra.xs"));
    }
}
