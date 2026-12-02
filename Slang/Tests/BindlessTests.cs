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
}
