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

    [Test]
    public void ComputePassReadsAndWritesBindlessStorageAndSampledInSet4()
    {
        const string body = """
            uniform uint srcId;
            uniform uint dstId;

            [Pixels]
            void copyTex(ItemInput i)
            {
                TextureHandle src; src.index = srcId;
                TextureHandle dst; dst.index = dstId;
                float4 c = sampleBindlessLevel(src, i.uv, 0.0, SamplerLinearClamp);
                float4 prev = loadBindless(dst, group.pixel);
                storeBindless(dst, group.pixel, c + prev * 0.5);
            }

            void graph() { copyTex(); }

            float4 shade(ItemInput i) { return i.colour; }
            """;

        CompiledShader compiled = SlangShaders.CompileEffectBody("bindless-compute", body);
        CompiledPass pass = compiled.Build!.Passes[0];

        Assert.That(SpirvScan.BindsSet(pass.Shader.Spirv, 4), Is.True);
        Assert.That(SpirvScan.Binds(pass.Shader.Spirv, 4, 0), Is.True);
        Assert.That(SpirvScan.Binds(pass.Shader.Spirv, 4, 1), Is.True);
        Assert.That(SpirvScan.Binds(pass.Shader.Spirv, 4, 2), Is.True);
        Assert.That(pass.Images, Is.Empty);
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
        const string body = """
            Image<float4> src;
            Image<float4> dst;

            [Pixels]
            void fill(ItemInput i)
            {
                src[group.pixel] = float4(i.uv, 0.5, 1.0);
            }

            [Pixels]
            void copyBindless(ItemInput i)
            {
                float4 c = sampleBindlessLevel(bindlessSampled(src), i.uv, 0.0, SamplerLinearClamp);
                storeBindless(bindlessStorage(dst), group.pixel, c);
            }

            void graph()
            {
                fill();
                copyBindless();
            }

            float4 shade(ItemInput i) { return i.colour; }
            """;

        CompiledShader compiled = SlangShaders.CompileEffectBody("bindless-graph-images", body);
        CompiledPass copy = compiled.Build!.Passes[1];

        Assert.That(copy.Name, Is.EqualTo("copyBindless"));
        Assert.That(copy.Shader.Reached, Is.True);
        Assert.That(copy.Shader.UsesBindlessSampled, Is.True);
        Assert.That(copy.Shader.UsesBindlessStorage, Is.True);
        Assert.That(copy.Images, Is.Empty);
        Assert.That(copy.Sampled, Is.Empty);
    }
}
