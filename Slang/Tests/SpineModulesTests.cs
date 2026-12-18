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
            ("look.xs", "module look;\nuse shared;\n"),
            ("shared.xs", "module shared;\ncomponent Edited { float a; }\n"),
        ];

        var files = SpineModules.ResolveImports(handed, _dir);

        Assert.That(files.Select(f => f.Label), Is.EqualTo(new[] { "look.xs", "shared.xs" }));
        Assert.That(files.Any(f => f.Text.Contains("OnDisk")), Is.False);
    }

    [Test]
    public void PackagesAreReadFromManifestsOnDisk()
    {
        Directory.CreateDirectory(Path.Combine(_dir, "a"));
        Directory.CreateDirectory(Path.Combine(_dir, "b"));
        File.WriteAllText(Path.Combine(_dir, "a", "package.xsp"), "package a;\n");
        File.WriteAllText(Path.Combine(_dir, "a", "m.xs"), "module a.m;\npublic component Thing { float x; }\n");
        File.WriteAllText(Path.Combine(_dir, "b", "package.xsp"), "package b;\nuses a;\n");
        File.WriteAllText(Path.Combine(_dir, "b", "n.xs"), "module b.n;\nuse a.m as am;\n");

        var (files, packages) = SpineModules.ResolveProgram([("app.xs", "use b.n;\n")], _dir);

        Assert.That(packages.Select(p => p.Name), Is.EquivalentTo(new[] { "a", "b" }));
        Assert.That(packages.Single(p => p.Name == "b").Uses, Is.EqualTo(new[] { "a" }));
        Assert.That(files.Select(f => f.Label), Does.Contain("b/n.xs").And.Contain("a/m.xs"));
    }

    [Test]
    public void AModulesFilesAreItselfThenWhatItUsesEachOnce()
    {
        Directory.CreateDirectory(Path.Combine(_dir, "game", "rules"));
        File.WriteAllText(Path.Combine(_dir, "base.xs"), "module base;\n");
        File.WriteAllText(Path.Combine(_dir, "game", "rules", "score.xs"), "module game.rules.score;\nuse base;\n");
        string entry = Path.Combine(_dir, "game", "rules", "board.xs");
        File.WriteAllText(entry, "module game.rules.board;\nuse game.rules.score;\nuse base;\nuse missing;\n");

        var files = SpineModules.Closure(entry, _dir);

        Assert.That(files.Select(f => Path.GetRelativePath(_dir, f).Replace('\\', '/')),
            Is.EqualTo(new[] { "game/rules/board.xs", "game/rules/score.xs", "base.xs" }));
    }
}
