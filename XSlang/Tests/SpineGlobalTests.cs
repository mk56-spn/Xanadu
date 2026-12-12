using NUnit.Framework;
using XSlang.Compiler;

namespace XSlang.Tests;

/// <summary>A module-level variable with a value is a uniform in Slang, its value dropped: the Spine refuses it.</summary>
[TestFixture]
public sealed class SpineGlobalTests
{
    [Test]
    public void InitialisedGlobalIsAnError()
    {
        var error = Assert.Throws<XsError>(() => Compile("uint Next[2] = { 1u, 2u };"));
        Assert.That(error!.Message, Does.Contain("write 'static const'"));
    }

    [TestCase("static const uint Next[2] = { 1u, 2u };")]
    [TestCase("const float A = 1.0;")]
    [TestCase("float twice(float x) { float y = x; return y * 2.0; }")]
    public void ConstantsAndHelpersCompile(string slang)
    {
        CompileResult res = Compile(slang);
        Assert.That(res.Success, Is.True, string.Join("\n", res.Problems));
    }

    private static CompileResult Compile(string slang) =>
        SpineCompiler.CompileFrontEnd([("world.xs", slang + "\ncomponent Box { float2 size; }\n")]);
}
