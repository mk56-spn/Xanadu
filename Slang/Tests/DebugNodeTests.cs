using System.Linq;
using NUnit.Framework;

namespace Xanadu.Slang.Tests;

/// <summary>GPU print: the calls compile into the reported ring when asked, to nothing otherwise, and read back filled.</summary>
[TestFixture]
public sealed class DebugNodeTests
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
        string source = DebugNodes.Ask(Composed(Source));
        CompiledShader compiled = SlangShaders.CompileEffectBody("print", source);
        StackBuild build = compiled.Build!.Shape;
        Assert.That(build.Buffers.Single(b => b.Name == DebugNodes.Ring).Reported, Is.True);

        DebugSite site = DebugNodes.Sites(source).Single();
        Assert.That((site.Label, site.Line, site.Format, site.Values, site.Check), Is.EqualTo(("print/graph.slang", 9, "cell {} holds {}", 2, false)));
    }

    [Test]
    public void UnaskedPrintsCompileToNothing()
    {
        CompiledShader compiled = SlangShaders.CompileEffectBody("print", Composed(Source));
        Assert.That(compiled.Build!.Shape.Buffers.Any(b => b.Name == DebugNodes.Ring), Is.False);
    }

    [Test]
    public void LinesStayPut()
    {
        string source = DebugNodes.Ask(Composed(Source));
        Assert.That(DebugNodes.Lower(source).Split('\n').Length, Is.GreaterThanOrEqualTo(source.Split('\n').Length));
        int printed = source.Split('\n').ToList().FindIndex(line => line.Contains("print("));
        Assert.That(DebugNodes.Lower(source).Split('\n')[printed], Does.Contain("debugPrint("));
    }

    [Test]
    public void ChecksCompileAndReadBackPerSite()
    {
        const string checking = """
            import xanadu;
            import debug;
            [Size(8)] List<float> xs;
            [Pass(over: 8)]
            void fill(uint i)
            {
                check(i < 4, "i {} past the half", i);
                xs[i] = float(i);
            }
            void graph() { fill(); }
            """;
        string source = DebugNodes.Ask(Composed(checking));
        CompiledShader compiled = SlangShaders.CompileEffectBody("print", source);
        Assert.That(compiled.Build!.Shape.Buffers.Single(b => b.Name == DebugNodes.Checks).Reported, Is.True);

        DebugSite site = DebugNodes.Sites(source).Single();
        Assert.That((site.Line, site.Format, site.Check), Is.EqualTo((7, "i {} past the half", true)));

        uint[] slots = new uint[DebugNodes.Stride];
        (slots[0], slots[1], slots[2]) = (4, 2u | 16u, 5);
        byte[] bytes = new byte[slots.Length * 4];
        Buffer.BlockCopy(slots, 0, bytes, 0, bytes.Length);
        FailedCheck failed = DebugNodes.ReadChecks(bytes, [site]).Single();
        Assert.That((failed.Threads, failed.Text), Is.EqualTo((4, "i 5 past the half")));
    }

    [Test]
    public void AStackWithoutAGraphGetsOneThatClears()
    {
        const string shading = """
            import xanadu;
            import debug;
            float4 shade(ItemInput i, Canvas canvas)
            {
                check(i.uv.x < 0.5, "left half, x {}", i.uv.x);
                return float4(i.uv, 0.0, 1.0);
            }
            """;
        string source = DebugNodes.Ask(ShaderStack.Compose("print", [new StackFile("shade.slang", shading)]));
        CompiledShader compiled = SlangShaders.CompileEffectBody("print", source);
        Assert.That(compiled.Build!.Shape.Buffers.Single(b => b.Name == DebugNodes.Checks).Reported, Is.True);
        Assert.That(DebugNodes.Sites(source).Single().Line, Is.EqualTo(5));
    }

    [Test]
    public void ReadFillsTheFormat()
    {
        DebugSite[] sites = [new("s/a.slang", 1, "cell {} holds {}", 2, false)];
        uint[] ring = new uint[DebugNodes.Head + DebugNodes.Stride];
        ring[0] = 5;
        ring[DebugNodes.Head] = 0;
        ring[DebugNodes.Head + 1] = (2u | 16u) | ((0u | 16u) << 8);
        ring[DebugNodes.Head + 2] = 3;
        ring[DebugNodes.Head + 6] = BitConverter.SingleToUInt32Bits(1.5f);
        byte[] bytes = new byte[ring.Length * 4];
        Buffer.BlockCopy(ring, 0, bytes, 0, bytes.Length);

        var lines = DebugNodes.Read(bytes, sites, out int total);
        Assert.That(total, Is.EqualTo(5));
        Assert.That(lines.Single().Text, Is.EqualTo("cell 3 holds 1.5"));
    }
}
