using System.Linq;
using NUnit.Framework;

namespace Xanadu.Slang.Tests;

/// <summary>The pixel inspector: a pixel function's locals printed on their own lines at one pixel, in pixel systems, draws' fragment blocks and functions taking an ItemInput.</summary>
[TestFixture]
public sealed class PixelInspectTests
{
    [OneTimeSetUp]
    public void UseTheLibrary() => ShippedLibrary.UseForCompiling();

    private const string Source = """
        import xanadu;
        image float4 shown;

        float twice(float v) { return v * 2.0; }

        system draw each pixel px in shown
        {
            float2 uv = px.uv;
            float3 col = float3(uv, 0.5);
            if (uv.x > 0.5)
                col *= 0.5;
            int n = 3;
            for (int k = 0; k < n; k++)
                col.r += 0.1;
            px.value = float4(col, 1.0);
        }

        present(shown);
        """;

    [Test]
    public void EveryLocalIsPrintedOnItsOwnLine()
    {
        string text = PixelInspect.Instrument(Source, out var lines);
        string[] before = Source.Split('\n'), after = text.Split('\n');
        Assert.That(lines, Is.EqualTo(new[] { 7, 8, 10, 11, 13 }));
        foreach (int line in lines)
            Assert.That(after[line], Does.StartWith(before[line].TrimEnd().Split(';')[0]).Or.Contain("{ col"), $"line {line} keeps its code");
        Assert.That(after[3], Is.EqualTo(before[3]), "a function without an ItemInput is left alone");
        Assert.That(after[10], Does.Contain("{ col *= 0.5;"), "the body of a braceless if takes its print inside braces");
    }

    [Test]
    public void TheInstrumentedStackCompilesWithItsPrints()
    {
        string text = PixelInspect.Instrument(Source, out _);
        string source = DebugNodes.Request(ShaderStack.Compose("inspect", [new StackFile("draw.xs", text)]));
        CompiledShader compiled = SlangShaders.CompileEffectBody("inspect", source);
        Assert.That(compiled.Build, Is.Not.Null);
        var sites = DebugNodes.Sites(source);
        Assert.That(sites.Select(site => site.Line), Is.EqualTo(new[] { 8, 9, 11, 12, 14 }));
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
