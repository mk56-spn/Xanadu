using System.Linq;
using NUnit.Framework;

namespace Xanadu.Slang.Tests;

/// <summary>XSlang's <c>inbox</c> (rows the host hands in) and a draw's <c>raster grid(c, r) of f</c>, through the compile.</summary>
[TestFixture]
public sealed class XsInboxGridTests
{
    [OneTimeSetUp]
    public void UseTheLibrary() => ShippedLibrary.UseForCompiling();

    private static CompiledShader Compile(string source) =>
        SlangShaders.CompileEffectBody("xs", ShaderStack.Compose("xs", [new StackFile("graph.xs", source)]));

    private const string Notes = """
        import xanadu;

        struct Shown { float2 at; float4 colour; };
        inbox Shown looks[8];
        uniform int lookCount = 0;

        system placed each n < lookCount reads looks
        {
            ItemVertex corner(uint k)
            {
                ItemVertex v = item.corner(k);
                v.position += looks[n].at;
                return v;
            }
            raster grid(3, 2) of corner

            each fragment ItemInput f
            {
                merge looks[n].colour into frame;
            }
        }
        """;

    [Test]
    public void AnInboxIsAHostBufferOfItsRows()
    {
        BuildBuffer looks = Compile(Notes).Build!.Shape.Buffers.Single(buffer => buffer.Name == "looks");
        Assert.That((looks.Host, looks.Count, looks.Type), Is.EqualTo((true, 8L, "Shown")));
    }

    [Test]
    public void AnUnsizedInboxIsSizedByTheHost() =>
        Assert.That(Compile(Notes.Replace("looks[8];", "looks;")).Build!.Shape.Buffers.Single(buffer => buffer.Name == "looks").HostSized);

    [Test]
    public void ASystemWritingAnInboxIsRefused() =>
        Assert.That(() => Compile(Notes.Replace("reads looks", "writes looks")),
            Throws.InvalidOperationException.With.Message.Contains("looks is an inbox"));

    [Test]
    public void AGridRasterDrawsItsCells()
    {
        BuildPass placed = Compile(Notes).Build!.Shape.Passes.Single();
        Assert.That((placed.Draw!.Value.Across, placed.Draw!.Value.Down), Is.EqualTo((3, 2)));
    }

    [Test]
    public void AGridOfNoCellsIsRefused() =>
        Assert.That(() => Compile(Notes.Replace("grid(3, 2)", "grid(0, 2)")),
            Throws.InvalidOperationException.With.Message.Contains("cells a side"));
}
