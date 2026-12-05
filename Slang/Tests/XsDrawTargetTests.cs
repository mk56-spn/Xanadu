using System.Linq;
using NUnit.Framework;

namespace Xanadu.Slang.Tests;

/// <summary>XSlang draws that merge into images of the stack, one or several from one fragment, through the compile.</summary>
[TestFixture]
public sealed class XsDrawTargetTests
{
    [OneTimeSetUp]
    public void UseTheLibrary() => ShippedLibrary.UseForCompiling();

    private static CompiledShader Compile(string source) =>
        SlangShaders.CompileEffectBody("xs", ShaderStack.Compose("xs", [new StackFile("graph.xs", source)]));

    private const string Split = """
        import xanadu;

        [Scale(0.5)] image float4 albedo;
        [Scale(0.5)] image float mask;
        image float4 shown;

        system gather once writes albedo, mask
        {
            ItemVertex corner(uint k) { return item.corner(k); }
            raster 4 corners of corner as strip

            each fragment ItemInput f
            {
                merge float4(f.uv, 0, 1) into albedo;
                merge f.uv.x into mask;
            }
        }

        system compose each pixel px in shown reads albedo, mask
        {
            px.value = albedo[px.at / 2] * mask[px.at / 2];
        }

        present(shown);
        """;

    [Test]
    public void AFragmentFillsEachImageItMergesInto()
    {
        StackBuild plan = Compile(Split).Build!.Shape;
        BuildPass gather = plan.Passes.Single(pass => pass.Name == "gather");
        Assert.That(gather.Draw!.Value.Outputs.Select(output => (output.Field, output.Type)), Is.EqualTo(new[] { ("albedo", "float4"), ("mask", "float") }));
        BuildDraw drawn = plan.Schedule.OfType<BuildDraw>().Single(step => plan.Passes[step.Pass] == gather);
        Assert.That(drawn.Targets.Select(image => plan.Images[image].Name), Is.EqualTo(new[] { "albedo", "mask" }));
    }

    [Test]
    public void TheDrawRunsBeforeWhatReadsItsImages()
    {
        StackBuild plan = Compile(Split).Build!.Shape;
        string[] order = [.. plan.Schedule.Select(step => step switch
        {
            BuildDraw draw => plan.Passes[draw.Pass].Name,
            BuildCall call => plan.Passes[call.Pass].Name,
            _ => "",
        })];
        Assert.That(System.Array.IndexOf(order, "gather"), Is.LessThan(System.Array.IndexOf(order, "compose")));
    }

    [Test]
    public void FrameAndImagesTogetherAreRefused() =>
        Assert.That(() => Compile(Split.Replace("merge f.uv.x into mask;", "merge f.uv.x into frame;")),
            Throws.InvalidOperationException.With.Message.Contains("not both"));

    [Test]
    public void AnUndeclaredTargetIsRefused() =>
        Assert.That(() => Compile(Split.Replace("into mask;", "into masks;").Replace("writes albedo, mask", "writes albedo")),
            Throws.InvalidOperationException.With.Message.Contains("masks"));

    [Test]
    public void AnOpaqueOrderedDrawSaysSo()
    {
        StackBuild plan = Compile("""
            import xanadu;
            [Opaque] [OrderDepth]
            system back once
            {
                ItemVertex corner(uint k) { ItemVertex v = item.corner(k); v.depth = 0.9; return v; }
                raster 4 corners of corner as strip
                each fragment ItemInput f { merge float4(f.uv, 0, 1) into frame; }
            }
            """).Build!.Shape;
        BuildPass back = plan.Passes.Single(pass => pass.Name == "back");
        Assert.That((back.Opaque, back.OrderDepth, back.Translucent), Is.EqualTo((true, true, false)));
    }

    [Test]
    public void AnOpaqueMergeIsIntoTheFrame() =>
        Assert.That(() => Compile(Split.Replace("system gather", "[Opaque] system gather")),
            Throws.InvalidOperationException.With.Message.Contains("an [Opaque] draw merges into frame"));
}
