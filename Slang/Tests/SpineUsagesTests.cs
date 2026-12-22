using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using Xanadu.Slang.Spine;

namespace Xanadu.Slang.Tests;

/// <summary>The project's uses of a name, read from files nobody has open.</summary>
[TestFixture]
public sealed class SpineUsagesTests
{
    private const string Shapes = """
        module kit.shapes;

        /// A round thing.
        public component Ball { float size; }

        public float grow(float by) { float twice = by * 2; return twice; }
        """;

    private string _root = "";

    [OneTimeSetUp]
    public void Write()
    {
        _root = Directory.CreateTempSubdirectory("xanadu_usages_").FullName;
        Put("kit/shapes.xs", Shapes);
        Put("game/opens.xs", "module game.opens;\nusing kit.shapes;\nprefab Toy { Ball; }\nfloat two() { return grow(2); }\n");
        Put("game/alias.xs", "module game.alias;\nusing kit.shapes as shapes;\nprefab Toy { shapes.Ball; }\n");
        Put("game/own.xs", "module game.own;\ncomponent Ball { uint mine; }\nprefab Toy { Ball; }\n");
    }

    [OneTimeTearDown]
    public void Clear() => Directory.Delete(_root, true);

    [Test]
    public void OnlyFilesThatOpenTheModuleUseItsNames() =>
        Assert.That(Uses(3, 17, "Ball"), Is.EquivalentTo(new[] { ("opens.xs", 2, 13), ("alias.xs", 2, 20) }));

    [Test]
    public void AModulesUsesAreItsUsings() =>
        Assert.That(Uses(0, 11, "shapes").Select(use => (use.File, use.Line)).Distinct(), Is.EquivalentTo(new[] { ("opens.xs", 1), ("alias.xs", 1) }));

    [Test]
    public void ALocalHasNoUsesElsewhere() => Assert.That(Uses(5, 36, "twice"), Is.Empty);

    [Test]
    public void AnOpenTextIsReadInPlaceOfItsFile()
    {
        var open = new Dictionary<string, string> { [At("game/opens.xs")] = "module game.opens;\nusing kit.shapes;\n" };
        Assert.That(Uses(3, 17, "Ball", open).Select(use => use.File), Is.EqualTo(new[] { "alias.xs" }));
    }

    [Test]
    public void AFileAlreadyLookedThroughIsSkipped() =>
        Assert.That(Uses(3, 17, "Ball", skip: [At("game/alias.xs")]).Select(use => use.File), Is.EqualTo(new[] { "opens.xs" }));

    [Test]
    public void QuickInfoIsTheSignatureAndItsComment()
    {
        Completion? ball = SlangQuickInfo.Of(Shapes, 3, 17);
        Assert.That(ball?.Detail, Is.EqualTo("public component Ball { float size; }"));
        Assert.That(ball?.Doc, Is.EqualTo("A round thing."));
        Assert.That(SlangQuickInfo.Of(Shapes, 5, 13)?.Detail, Is.EqualTo("public float grow(float by)"));
        Assert.That(SlangQuickInfo.Of(Shapes, 90, 0), Is.Null);
    }

    [Test]
    public void AnExtensionDoesNotDeclareTheTypeItExtends()
    {
        SlangLibraryDeclarations library = SlangLibraryDeclarations.FromModules(
            [("mix.slang", "public extension float4 { public float4 mixed() { return this; } }\npublic float f(float a) { return a; }\npublic float f(int a) { return a; }")]);
        Assert.That(library.FindAll("float4 x", 2), Is.Empty);
        Assert.That(library.FindAll("f(1)", 0), Has.Count.EqualTo(2));
    }

    private List<(string File, int Line, int Column)> Uses(int line, int column, string name, Dictionary<string, string>? open = null, HashSet<string>? skip = null) =>
        [.. SpineUsages.Find(At("kit/shapes.xs"), line, column, name, _root, open ?? [], skip ?? []).Select(use => (Path.GetFileName(use.Path), use.Line, use.Column))];

    private string At(string file) => Path.Combine(_root, file.Replace('/', Path.DirectorySeparatorChar));

    private void Put(string file, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(At(file))!);
        File.WriteAllText(At(file), text);
    }
}
