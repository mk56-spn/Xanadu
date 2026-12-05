using System.Linq;
using NUnit.Framework;

namespace Xanadu.Slang.Tests;

/// <summary>Global bindless textures and storage images (descriptor set 4) in <c>xanadu.stage</c>.</summary>
[TestFixture]
public sealed class BindlessTests
{
    [OneTimeSetUp]
    public void UseTheLibrary() => ShippedLibrary.UseForCompiling();

    [Test]
    public void FragmentSamplesBindlessInSet4()
    {
        const string body = """
            uniform uint texId;
            float4 shade(ItemInput i)
            {
                TextureHandle h;
                h.index = texId;
                return sampleBindless(h, i.uv, SamplerLinearRepeat);
            }
            """;

        CompiledShader compiled = SlangShaders.CompileEffectBody("bindless-frag", body);

        Assert.That(SpirvScan.BindsSet(compiled.Spirv, 4), Is.True);
        Assert.That(SpirvScan.Binds(compiled.Spirv, 4, 0), Is.True);
        Assert.That(SpirvScan.Binds(compiled.Spirv, 4, 1), Is.True);
        Assert.That(compiled.Samplers.Length, Is.LessThanOrEqualTo(3));
    }

    /// <summary>A stack of one XSlang file.</summary>
    private static CompiledShader Stack(string name, string graph) =>
        SlangShaders.CompileEffectBody(name, ShaderStack.Compose(name, [new StackFile("graph.xs", graph)]));

    [Test]
    public void APixelSystemReadsAndWritesBindlessStorageAndSampledInSet4()
    {
        CompiledShader compiled = Stack("bindless-compute", """
            import xanadu;

            uniform uint srcId;
            uniform uint dstId;
            image float4 shown;

            system copyTex each pixel px in shown
            {
                TextureHandle src; src.index = srcId;
                TextureHandle dst; dst.index = dstId;
                float4 c = sampleBindlessLevel(src, px.uv, 0.0, SamplerLinearClamp);
                float4 prev = loadBindless(dst, px.at);
                storeBindless(dst, px.at, c + prev * 0.5);
                px.value = c;
            }

            present(shown);
            """);
        CompiledPass pass = compiled.Build!.Passes[0];

        Assert.That(SpirvScan.BindsSet(pass.Shader.Spirv, 4), Is.True);
        Assert.That(SpirvScan.Binds(pass.Shader.Spirv, 4, 0), Is.True);
        Assert.That(SpirvScan.Binds(pass.Shader.Spirv, 4, 1), Is.True);
        Assert.That(SpirvScan.Binds(pass.Shader.Spirv, 4, 2), Is.True);
        Assert.That(pass.Images, Has.Length.EqualTo(1)); // its own pixels, nothing it reaches bindlessly
    }

    [Test]
    public void AssetAttributeReflectsTextureHandlePath()
    {
        const string body = """
            [Asset("Assets/Textures/test.png")] uniform TextureHandle icon;
            float4 shade(ItemInput i)
            {
                return sampleBindless(icon, i.uv, SamplerLinearClamp);
            }
            """;

        CompiledShader compiled = SlangShaders.CompileEffectBody("bindless-asset", body);

        Assert.That(compiled.Params.Length, Is.EqualTo(1));
        Assert.That(compiled.Params[0].Name, Is.EqualTo("icon"));
        Assert.That(compiled.Params[0].Asset, Is.EqualTo("Assets/Textures/test.png"));
        Assert.That(compiled.Params[0].IsUnsigned, Is.True);
        Assert.That(compiled.UsesBindlessSampled, Is.True);
    }

    [Test]
    public void GraphImagesReachableWithoutPerPassBinding()
    {
        CompiledShader compiled = Stack("bindless-graph-images", """
            import xanadu;

            image float4 src;
            image float4 dst;

            system fill each pixel px in src { px.value = float4(px.uv, 0.5, 1.0); }

            system copyBindless after fill each pixel px in dst reads src
            {
                float4 c = sampleBindlessLevel(bindlessSampled(src), px.uv, 0.0, SamplerLinearClamp);
                px.value = c;
            }

            present(dst);
            """);
        CompiledPass copy = compiled.Build!.Passes.Single(pass => pass.Name == "copyBindless");

        Assert.That(copy.Shader.Reached, Is.True);
        Assert.That(copy.Shader.UsesBindlessSampled, Is.True);
        Assert.That(copy.Sampled, Is.Empty);
    }
}
