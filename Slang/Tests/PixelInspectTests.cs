using System.Linq;
using NUnit.Framework;

namespace Xanadu.Slang.Tests;

/// <summary>The pixel inspector: a pixel function's locals printed on their own lines at one pixel, compiling as Slang.</summary>
[TestFixture]
public sealed class PixelInspectTests
{
    [OneTimeSetUp]
    public void UseTheLibrary() => ShippedLibrary.UseForCompiling();

    private const string Source = """
        import xanadu;
        Image<float4> shown;

        float twice(float v) { return v * 2.0; }

        [Pixels]
        void draw(ItemInput i, Canvas canvas)
        {
            float2 uv = i.uv;
            float3 col = float3(uv, 0.5);
            if (uv.x > 0.5)
                col *= 0.5;
            int n = 3;
            for (int k = 0; k < n; k++)
                col.r += 0.1;
            shown[group.pixel] = float4(col, 1.0);
        }

        void graph() { draw(); present(shown); }
        """;

    [Test]
    public void EveryLocalIsPrintedOnItsOwnLine()
    {
        string text = PixelInspect.Instrument(Source, out var lines);
        string[] before = Source.Split('\n'), after = text.Split('\n');
        Assert.That(lines, Is.EqualTo(new[] { 8, 9, 11, 12, 14 }));
        foreach (int line in lines)
            Assert.That(after[line], Does.StartWith(before[line].TrimEnd().Split(';')[0]).Or.Contain("{ col"), $"line {line} keeps its code");
        Assert.That(after[3], Is.EqualTo(before[3]), "a function without an ItemInput is left alone");
        Assert.That(after[11], Does.Contain("{ col *= 0.5;"), "the body of a braceless if takes its print inside braces");
    }

    [Test]
    public void TheInstrumentedStackCompilesWithItsPrints()
    {
        string text = PixelInspect.Instrument(Source, out _);
        string source = DebugNodes.Ask(ShaderStack.Compose("inspect", [new StackFile("draw.slang", text)]));
        CompiledShader compiled = SlangShaders.CompileEffectBody("inspect", source);
        Assert.That(compiled.Build, Is.Not.Null);
        var sites = DebugNodes.Sites(source);
        Assert.That(sites.Select(site => site.Line), Is.EqualTo(new[] { 9, 10, 12, 13, 15 }));
        Assert.That(sites.All(site => site.Format.StartsWith(PixelInspect.Mark, StringComparison.Ordinal)));
    }

    [Test]
    public void AFileWithoutPixelFunctionsIsUnchanged()
    {
        const string plain = "float twice(float v) { return v * 2.0; }";
        Assert.That(PixelInspect.Instrument(plain, out var lines), Is.EqualTo(plain));
        Assert.That(lines, Is.Empty);
    }
}
