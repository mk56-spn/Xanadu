using System.Linq;
using NUnit.Framework;

namespace Xanadu.Slang.Tests;

/// <summary>The value and cost maps: what they add stays off the file's lines, and the stacks they touch still compile.</summary>
[TestFixture]
public sealed class PixelMapsTests
{
    [OneTimeSetUp]
    public void UseTheLibrary() => ShippedLibrary.UseForCompiling();

    private const string Label = "maps/shade.slang";

    private const string Source = """
        import xanadu;

        float soft(float v)
        {
            float s = v * v;
            return s;
        }

        float4 shade(ItemInput i)
        {
            float2 p = i.uv - 0.5;
            float d = length(p);
            if (d > 0.4)
                d = soft(d);
            colour c = float4(d, p, 1.0);
            c.rgb *= 2.0;
            return c;
        }
        """;

    private static CompiledShader Compiled(string text) =>
        SlangShaders.CompileEffectBody("maps", ShaderStack.Compose("maps", [new StackFile("shade.slang", text)]));

    [TestCase(5, "s")]
    [TestCase(11, "p")]
    [TestCase(12, "d")]
    [TestCase(14, "d")]
    [TestCase(15, "c")]
    [TestCase(16, "c")]
    public void ALineThatSetsAVariableIsShown(int line, string name)
    {
        string text = ValueMap.Instrument(Source, Label, line, out string? shown);
        Assert.That(shown, Is.EqualTo(name));
        string[] before = Source.Split('\n'), after = text.Split('\n');
        Assert.That(after[line - 1], Does.Contain($"_set({name});"));
        for (int k = 0; k < before.Length; k++)
            Assert.That(after[k], Does.Contain(before[k].Trim().Split(' ')[0]), $"line {k + 1} stays put");
        Assert.That(Compiled(text).Spirv.Length, Is.GreaterThan(20));
    }

    [TestCase(1)]
    [TestCase(9)]
    [TestCase(13)]
    [TestCase(17)]
    public void ALineThatSetsNothingIsLeftAlone(int line)
    {
        Assert.That(ValueMap.Instrument(Source, Label, line, out string? shown), Is.EqualTo(Source));
        Assert.That(shown, Is.Null);
    }

    [Test]
    public void TheCostMapTimesEachPixelFunctionFromItsHead()
    {
        string text = CostMap.Instrument(Source, Label, out var heads);
        Assert.That(heads, Is.EqualTo(new[] { 9 }));
        Assert.That(text.Split('\n')[9], Does.Contain("cycleCount()"));
        Assert.That(text.Split('\n')[16], Does.Contain("xanaduCostmaps_shade_slang_paint(c)"));
        Assert.That(Compiled(text).Build!.Shape.Buffers.Single(b => b.Name == FrameRanges.List).Reported, Is.True);
    }

    [Test]
    public void RangesReadBackAsFloats()
    {
        uint[] words = new uint[FrameRanges.Slots * FrameRanges.Words];
        (words[6], words[7]) = (FrameRanges.Key(-2.5f), FrameRanges.Key(40f));
        byte[] bytes = new byte[words.Length * 4];
        Buffer.BlockCopy(words, 0, bytes, 0, bytes.Length);
        Assert.That(FrameRanges.Read(bytes, 1), Is.EqualTo((-2.5f, 40f)));
        Assert.That(FrameRanges.Read(bytes, 0), Is.Null);
        Assert.That(FrameRanges.Key(-1f), Is.LessThan(FrameRanges.Key(-0.5f)));
        Assert.That(FrameRanges.Key(0.5f), Is.LessThan(FrameRanges.Key(1f)));
    }

    /// <summary>Every shipped stack, each of its files timed at once, still compiles.</summary>
    [TestCaseSource(typeof(ShippedEffectsTests), nameof(ShippedEffectsTests.Stacks))]
    [Parallelizable(ParallelScope.All)]
    public void EveryShippedStackCompilesTimed(string folder)
    {
        StackFile[] files = [.. ShaderStack.Read(folder).Select(file => file with { Text = CostMap.Instrument(file.Text, ShaderStack.Label(folder, file.Name), out _) })];
        CompiledShader compiled = SlangShaders.CompileEffectBody(folder, ShaderStack.Compose(folder, files));
        Assert.That(compiled.Spirv.Length, Is.GreaterThan(20));
    }
}
