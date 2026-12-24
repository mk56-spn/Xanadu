using System.IO;
using System.Linq;
using NUnit.Framework;
using Xanadu.Slang.Spine;

namespace Xanadu.Slang.Tests;

/// <summary>How a Spine module finds the modules it uses: in files on disk, or in the files it is handed.</summary>
[TestFixture]
[Parallelizable(ParallelScope.Self)]
public sealed class SpineModulesTests
{
    private string _dir = "";

    [SetUp]
    public void MakeFolder() => Directory.CreateDirectory(_dir = Path.Combine(Path.GetTempPath(), $"spine-modules-{System.Guid.NewGuid():N}"));

    [TearDown]
    public void DeleteFolder() => Directory.Delete(_dir, recursive: true);

    [Test]
    public void AHandedFileStandsInForTheModuleOnDisk()
    {
        File.WriteAllText(Path.Combine(_dir, "shared.xs"), "module shared;\ncomponent OnDisk { float a; }\n");
        (string, string)[] handed =
        [
            ("look.xs", "module look;\nusing shared;\n"),
            ("shared.xs", "module shared;\ncomponent Edited { float a; }\n"),
        ];

        var files = SpineModules.ResolveImports(handed, _dir);

        Assert.That(files.Select(f => f.Label), Is.EqualTo(new[] { "look.xs", "shared.xs" }));
        Assert.That(files.Any(f => f.Text.Contains("OnDisk")), Is.False);
    }

    [Test]
    public void AModulesFilesAreItselfThenWhatItUsesEachOnce()
    {
        Directory.CreateDirectory(Path.Combine(_dir, "game", "rules"));
        File.WriteAllText(Path.Combine(_dir, "base.xs"), "module base;\n");
        File.WriteAllText(Path.Combine(_dir, "game", "rules", "score.xs"), "module game.rules.score;\nusing base;\n");
        string entry = Path.Combine(_dir, "game", "rules", "board.xs");
        File.WriteAllText(entry, "module game.rules.board;\nusing game.rules.score;\nusing base;\nusing missing;\n");

        var files = SpineModules.Closure(entry, _dir);

        Assert.That(files.Select(f => Path.GetRelativePath(_dir, f).Replace('\\', '/')),
            Is.EqualTo(new[] { "game/rules/board.xs", "game/rules/score.xs", "base.xs" }));
    }
}
