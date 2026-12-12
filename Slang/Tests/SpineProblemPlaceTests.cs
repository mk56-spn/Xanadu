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

    private const string Heat = "module t.heat;\ncomponent Heat { float h; }\n";

    private static string Problem(params (string Label, string Text)[] files)
    {
        try { SpineBackend.Compile(files, guardLoops: true); }
        catch (Exception e) { return e.Message; }
        Assert.Fail("it compiled");
        return "";
    }

    [Test]
    public void AProblemInASystemIsOnItsFilesLine()
    {
        const string cool = "module t.cool;\nuse t.heat;\n\nsystem cool\n    each entity e (inout Heat heat)\n{\n    heat.h = coolled(heat.h);\n}\n";
        Assert.That(SlangProblems.Parse(Problem(("t/heat.xs", Heat), ("t/cool.xs", cool)), "t/cool.xs"),
            Has.Some.Matches<SlangProblem>(p => p.Line == 7 && p.Message.Contains("coolled")));
    }

    [Test]
    public void AProblemInAHelperIsOnItsFilesLine()
    {
        const string warm = "module t.warm;\nuse t.heat;\n\nfloat warmed(float x)\n{\n    return x * twice;\n}\n";
        Assert.That(SlangProblems.Parse(Problem(("t/heat.xs", Heat), ("t/warm.xs", warm)), "t/warm.xs"),
            Has.Some.Matches<SlangProblem>(p => p.Line == 6 && p.Message.Contains("twice")));
    }

    [Test]
    public void AModuleUsedFromDiskIsLabelledByItsPath()
    {
        string root = Path.Combine(Path.GetTempPath(), "xanadu-spine-place-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(root, "t"));
        try
        {
            File.WriteAllText(Path.Combine(root, "t", "heat.xs"), Heat);
            var files = SpineModules.ResolveImports([("main.xs", "module t.main;\nuse t.heat;\n")], root);
            Assert.That(files[0].Label, Is.EqualTo("t/heat.xs"));
        }
        finally { Directory.Delete(root, recursive: true); }
    }
}
