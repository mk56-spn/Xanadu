using System.Linq;
using NUnit.Framework;

namespace Xanadu.Slang.Tests;

/// <summary>GPU print: the calls compile into the reported ring when asked, to nothing otherwise, and read back filled.</summary>
[TestFixture]
public sealed class PrintNodeTests
{
    [OneTimeSetUp]
    public void UseTheLibrary() => ShippedLibrary.UseForCompiling();

    private const string Source = """
        import xanadu;
        import debug;
        [Size(8)] List<float> xs;
        [Pass(over: 8)]
        void fill(uint i)
        {
            xs[i] = float(i);
            if (i == 3)
                print("cell {} holds {}", i, xs[i]);
        }
        void graph() { fill(); }
        """;

    private static string Composed(string source) => ShaderStack.Compose("print", [new StackFile("graph.slang", source)]);

    [Test]
    public void AskedPrintsReportIntoTheRing()
    {
        string source = PrintNodes.Ask(Composed(Source));
        CompiledShader compiled = SlangShaders.CompileEffectBody("print", source);
        StackBuild build = compiled.Build!.Shape;
        Assert.That(build.Buffers.Single(b => b.Name == PrintNodes.Ring).Reported, Is.True);

        PrintSite site = PrintNodes.Sites(source).Single();
        Assert.That((site.Label, site.Line, site.Format, site.Values), Is.EqualTo(("print/graph.slang", 9, "cell {} holds {}", 2)));
    }

    [Test]
    public void UnaskedPrintsCompileToNothing()
    {
        CompiledShader compiled = SlangShaders.CompileEffectBody("print", Composed(Source));
        Assert.That(compiled.Build!.Shape.Buffers.Any(b => b.Name == PrintNodes.Ring), Is.False);
    }

    [Test]
    public void LinesStayPut()
    {
        string source = PrintNodes.Ask(Composed(Source));
        Assert.That(PrintNodes.Lower(source).Split('\n').Length, Is.GreaterThanOrEqualTo(source.Split('\n').Length));
        int printed = source.Split('\n').ToList().FindIndex(line => line.Contains("print("));
        Assert.That(PrintNodes.Lower(source).Split('\n')[printed], Does.Contain("debugPrint("));
    }

    [Test]
    public void ReadFillsTheFormat()
    {
        PrintSite[] sites = [new("s/a.slang", 1, "cell {} holds {}", 2)];
        uint[] ring = new uint[PrintNodes.Head + PrintNodes.Stride];
        ring[0] = 5;
        ring[PrintNodes.Head] = 0;
        ring[PrintNodes.Head + 1] = (2u | 16u) | ((0u | 16u) << 8);
        ring[PrintNodes.Head + 2] = 3;
        ring[PrintNodes.Head + 6] = BitConverter.SingleToUInt32Bits(1.5f);
        byte[] bytes = new byte[ring.Length * 4];
        Buffer.BlockCopy(ring, 0, bytes, 0, bytes.Length);

        var lines = PrintNodes.Read(bytes, sites, out int total);
        Assert.That(total, Is.EqualTo(5));
        Assert.That(lines.Single().Text, Is.EqualTo("cell 3 holds 1.5"));
    }
}
