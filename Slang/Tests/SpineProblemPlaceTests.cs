using System;
using System.IO;
using NUnit.Framework;
using Xanadu.Slang.Spine;

namespace Xanadu.Slang.Tests;

/// <summary>Slang's problems in a Spine program land on the .xs file and line they are in (Docs/xslang/spine.md §12.6).</summary>
[TestFixture]
public sealed class SpineProblemPlaceTests
{
    [SetUp]
    public void UseTheLibrary() => SpineBackend.LibraryPath = ShippedLibrary.Path;

    private const string Heat = "module t.heat;\npublic component Heat { float h; }\n";

    private static string Problem(params (string Label, string Text)[] files)
    {
        try { SpineBackend.CompileFrames(files, watch: true); }
        catch (Exception e) { return e.Message; }
        Assert.Fail("it compiled");
        return "";
    }

    [Test]
    public void AProblemInASystemIsOnItsFilesLine()
    {
        const string cool = "module t.cool;\nusing t.heat;\n\nvoid Frame() { Cool(); }\nvoid Cool(ref Heat heat)\n{\n    heat.h = coolled(heat.h);\n}\n";
        Assert.That(SlangProblems.Parse(Problem(("t/heat.xs", Heat), ("t/cool.xs", cool)), "t/cool.xs"),
            Has.Some.Matches<SlangProblem>(p => p.Line == 7 && p.Message.Contains("coolled")));
    }

    [Test]
    public void AProblemInAHelperIsOnItsFilesLine()
    {
        const string warm = "module t.warm;\nusing t.heat;\n\nfloat warmed(float x)\n{\n    return x * twice;\n}\nvoid Frame() { Warm(); }\nvoid Warm(ref Heat h) { h.h = warmed(h.h); }\n";
        Assert.That(SlangProblems.Parse(Problem(("t/heat.xs", Heat), ("t/warm.xs", warm)), "t/warm.xs"),
            Has.Some.Matches<SlangProblem>(p => p.Line == 6 && p.Message.Contains("twice")));
    }

    [TestCase("component Cool\n{\n    float h;\n    flaot c;\n}\n", TestName = "AProblemInAComponentIsOnItsFilesLine")]
    [TestCase("event Cool\n{\n    float h;\n    flaot c;\n}\n", TestName = "AProblemInAnEventIsOnItsFilesLine")]
    [TestCase("struct Cool\n{\n    float h;\n    flaot c;\n};\n", TestName = "AProblemInAStructIsOnItsFilesLine")]
    [TestCase("relation Cool by to\n{\n    uint to;\n    flaot c;\n}\n", TestName = "AProblemInARelationIsOnItsFilesLine")]
    public void AProblemInADeclarationIsOnItsFilesLine(string declaration)
    {
        string text = "module t.cool;\nusing t.heat;\n\n" + declaration + "void Frame() { }\n";
        Assert.That(SlangProblems.Parse(Problem(("t/heat.xs", Heat), ("t/cool.xs", text)), "t/cool.xs"),
            Has.Some.Matches<SlangProblem>(p => p.Line == 7 && p.Message.Contains("flaot")));
    }

    [Test]
    public void AModuleUsedFromDiskIsLabelledByItsPath()
    {
        string root = Path.Combine(Path.GetTempPath(), "xanadu-spine-place-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(root, "t"));
        try
        {
            File.WriteAllText(Path.Combine(root, "t", "heat.xs"), Heat);
            var files = SpineModules.ResolveImports([("main.xs", "module t.main;\nusing t.heat;\n")], root);
            Assert.That(files[0].Label, Is.EqualTo("t/heat.xs"));
        }
        finally { Directory.Delete(root, recursive: true); }
    }
}
