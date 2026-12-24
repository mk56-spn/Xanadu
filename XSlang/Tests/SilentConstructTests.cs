using NUnit.Framework;
using XSlang.Compiler;
using XSlang.Frames;

namespace XSlang.Tests;

/// <summary>Constructs the parser accepts that the Spine lowering must refuse loudly (not drop without a word).</summary>
[TestFixture]
public sealed class SilentConstructTests
{
    private static XsError Refused(string src)
    {
        try
        {
            CompileResult result = FrameCompiler.CompileFrontEnd([("t.xs", src)], []);
            Assert.That(result.Success, Is.False, "it compiled");
            return result.Problems[0];
        }
        catch (XsError error)
        {
            return error;
        }
    }

    [TestCase("list uint xs[4];", "singleton's array field")]
    [TestCase("image float4 shown;", "image")]
    [TestCase("resource uint hits;", "resource")]
    [TestCase("query living = entity with Box max 4;", "query")]
    [TestCase("[Cached] block Gathered<Entity> living[4];", "block")]
    [TestCase("texture icon;", "texture")]
    [TestCase("present(shown);", "library's systems")]
    public void StackDeclarationsAreRefusedByTheSpine(string declaration, string names)
    {
        XsError error = Refused(declaration + "\n");
        Assert.That(error.Message, Does.Contain(names));
        Assert.That(error.Line, Is.EqualTo(1));
    }

    [TestCase("pool Surface s[1] { format: rgba16f, bogus: 1 };", "bogus")]
    [TestCase("pool Surface s[1] { format: rgb999 };", "format")]
    [TestCase("pool Surface s[1] { life: forever };", "life")]
    [TestCase("pool Surface s[1] { mips: 0 };", "mips")]
    [TestCase("pool Surface s[1] { size: big };", "size")]
    [TestCase("pool Surface s[1] { depthStencil: yes };", "depthStencil")]
    [TestCase("pool Surface s[0] { format: rgba16f };", "at least 1")]
    [TestCase("pool Buffer b[0] { type: float, rows: 4 };", "at least 1")]
    public void PoolOptionsAreChecked(string declaration, string names)
    {
        XsError error = Refused(declaration + "\n");
        Assert.That(error.Message, Does.Contain(names));
        Assert.That(error.Line, Is.EqualTo(1));
    }
}
