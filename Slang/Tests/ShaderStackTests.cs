using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;

namespace Xanadu.Slang.Tests;

/// <summary>A stack's files compose into one body, each under its own label; what each does comes from its entries, not its name.</summary>
[TestFixture]
public sealed class ShaderStackTests
{
    [OneTimeSetUp]
    public void UseTheLibrary() => ShippedLibrary.UseForCompiling();

    private const string Fragment = "import xanadu;\nfloat4 shade(Canvas canvas) { return float4(1, 0, 0, 1); }\n";
    private const string Vertex = "import xanadu;\nItemVertex deform(ItemVertex v) { return v; }\n";
    private const string Graph = "import xanadu;\nlist float heights[64];\nsystem grow each i < 64 out heights { heights[i] = i; }\n";

    [TestCase("look.xs", true)]
    [TestCase("Fragments/game/swarm.frag.xs", true)]
    [TestCase("a.b.c.xs", true)]
    [TestCase("a..xs", false)]
    [TestCase(".xs", false)]
    [TestCase("a b.xs", false)]
    [TestCase("look.slang", false)]
    public void AFileIsPlainNamesJoinedByDotsEndingInXs(string name, bool file) =>
        Assert.That(ShaderStack.IsFileName(name), Is.EqualTo(file));

    [Test]
    public void FilesComposeInTheOrderTheirRolesRunUnderTheirOwnLabels()
    {
        string body = ShaderStack.Compose("s", [new StackFile("look.xs", Fragment), new StackFile("bend.xs", Vertex)]);

        Assert.That(body.IndexOf("#line 1 \"s/bend.xs\"", StringComparison.Ordinal),
            Is.LessThan(body.IndexOf("#line 1 \"s/look.xs\"", StringComparison.Ordinal)));
    }

    [Test]
    public void AStackWithoutAShadeKeepsTheItemsColour()
    {
        CompiledShader compiled = SlangShaders.CompileEffectBody("s", ShaderStack.Compose("s", [new StackFile("bend.xs", Vertex)]));

        Assert.That(compiled.Vertex, Is.Not.Null);
    }

    [Test]
    public void AGraphInAnyFileWithoutAShadeDrawsOnlyWhatItDraws()
    {
        string body = ShaderStack.Compose("Lab/s", [new StackFile("heights.xs", Graph)]);

        CompiledShader compiled = SlangShaders.CompileEffectBody("Lab/s", body);

        Assert.That(compiled.Build!.Alone, Is.True);
    }

    [Test]
    public void ASystemMayUseAListDeclaredInAnotherFile()
    {
        const string declared = "import xanadu;\nlist float heights[64];\n";
        const string run = "import xanadu;\nsystem grow each i < 64 out heights { heights[i] = i; }\n";
        string body = ShaderStack.Compose("Lab/s", [new StackFile("heights.xs", declared), new StackFile("run.xs", run), new StackFile("look.xs", Fragment)]);

        CompiledShader compiled = SlangShaders.CompileEffectBody("Lab/s", body);

        Assert.That(compiled.Build!.Passes.Select(pass => pass.Name), Is.EqualTo(new[] { "grow" }));
    }

    [Test]
    public void AnEntryTwiceInTheStackIsRefusedOnTheSecondFile()
    {
        var error = Assert.Throws<InvalidOperationException>(() =>
            ShaderStack.Compose("s", [new StackFile("a.xs", Fragment), new StackFile("b.xs", Fragment)]))!;

        Assert.That(error.Message, Does.StartWith("s/b.xs(2): error:").And.Contain("a.xs"));
    }

    [TestCase("shade.txt")]
    [TestCase("shade.slang")]
    [TestCase("my shade.xs")]
    [TestCase("../shade.xs")]
    public void AFileNeedsAPlainSlangName(string name)
    {
        var error = Assert.Throws<InvalidOperationException>(() => ShaderStack.Compose("s", [new StackFile(name, Fragment)]))!;

        Assert.That(error.Message, Does.Contain("error: a stack's file is a plain name"));
    }

    [Test]
    public void SlangsErrorsLandOnTheFileThatHasThem()
    {
        string body = ShaderStack.Compose("s", [new StackFile("bend.xs", Vertex), new StackFile("look.xs", "import xanadu;\n\nfloat4 shade(Canvas canvas) { return nope; }\n")]);
        Exception error = Assert.Catch(() => SlangShaders.CompileEffectBody("s", body))!;

        List<SlangProblem> onFragment = SlangProblems.Parse(error.Message, ShaderStack.Label("s", "look.xs"));
        Assert.That(onFragment, Has.Count.GreaterThan(0));
        Assert.That(onFragment[0].Line, Is.EqualTo(3));
        Assert.That(SlangProblems.Parse(error.Message, ShaderStack.Label("s", "bend.xs")).Where(problem => problem.Line > 0), Is.Empty);
    }

    [Test]
    public void ANewStackCompiles() =>
        Assert.DoesNotThrow(() => SlangShaders.CompileEffectBody("s", ShaderStack.Compose("s", [ShaderStack.NewStack()])));

    [Test]
    public void AFreeNameSkipsTheTakenOnes() =>
        Assert.That(ShaderStack.FreeName(["part.xs", "PART2.xs"]), Is.EqualTo("part3.xs"));
}
