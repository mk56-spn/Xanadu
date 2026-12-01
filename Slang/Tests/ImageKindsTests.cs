using System.Linq;
using NUnit.Framework;

namespace Xanadu.Slang.Tests;

/// <summary>Mipmapped <c>Image&lt;T&gt;</c>, <c>Image3D&lt;T&gt;</c>, and <c>ImageArray&lt;T&gt;</c>.</summary>
[TestFixture]
public sealed class ImageKindsTests
{
    [OneTimeSetUp]
    public void UseTheLibrary() => ShippedLibrary.UseForCompiling();

    private static CompiledShader Compile(string source) =>
        SlangShaders.CompileEffectBody("imgkinds", ShaderStack.Compose("imgkinds", [new StackFile("graph.slang", source)]));

    [Test]
    public void MipmappedImageAndPerMipPixelsPassCompile()
    {
        CompiledShader compiled = Compile("""
            import xanadu;

            [Mips(4)] [Size(128, 128)] Image<float4> bloom;
            Image<float4> shown;

            [Pixels(8, 8, over: bloom)]
            void fillBase(ItemInput i) { bloom[group.pixel] = float4(i.uv, 0, 1); }

            [Pixels(8, 8, over: bloom, mip: 1)]
            void fillMip1(ItemInput i) { bloom[group.pixel] = float4(1, 0.5, 0, 1); }

            [Pixels(8, 8)]
            void compose(ItemInput i) { shown[group.pixel] = sampled(bloom, i.uv * 128.0, float2(128, 128), 1.0); }

            void graph()
            {
                fillBase();
                fillMip1();
                compose();
                present(shown);
            }
            """);

        CompiledBuild build = compiled.Build!;
        BuildImage bloom = build.Shape.Images.Single(img => img.Name == "bloom");
        Assert.That(bloom.Mips, Is.EqualTo(4));
        Assert.That(BuildImage.MipCount(bloom.Mips, 128, 128), Is.EqualTo(4u));
        Assert.That(BuildImage.MipCount(0, 128, 128), Is.EqualTo(8u));

        CompiledPass mip1 = build.Passes.Single(p => p.Name == "fillMip1");
        Assert.That(mip1.OverMip, Is.EqualTo(1));

        StackGraph graph = StackGraph.Of(compiled);
        Assert.That(graph.Resources.Single(r => r.Name == "bloom").Detail, Does.Contain("4 mips"));
    }

    [Test]
    public void Image3DVolumeCompilesAndShows3DDimensionsInGraph()
    {
        CompiledShader compiled = Compile("""
            import xanadu;

            [Size(16, 16, 8)] Image3D<float4> volume;
            Image<float4> shown;

            [Pass(64, over: 2048)]
            void fillVol(uint idx)
            {
                uint x = idx % 16;
                uint y = (idx / 16) % 16;
                uint z = idx / 256;
                volume[uint3(x, y, z)] = float4(float3(x, y, z) / float3(16, 16, 8), 1.0);
            }

            [Pixels(8, 8)]
            void compose(ItemInput i) { shown[group.pixel] = sampled(volume, float3(i.uv, 0.5), 0.0); }

            void graph()
            {
                fillVol();
                compose();
                present(shown);
            }
            """);

        BuildImage vol = compiled.Build!.Shape.Images.Single(img => img.Name == "volume");
        Assert.That(vol.Kind, Is.EqualTo(ImageKind.Texture3D));
        Assert.That((vol.Size.Width, vol.Size.Height, vol.DepthOrLayers), Is.EqualTo((16, 16, 8)));

        StackGraph graph = StackGraph.Of(compiled);
        Assert.That(graph.Resources.Single(r => r.Name == "volume").Detail, Does.Contain("16×16×8"));
    }

    [Test]
    public void ImageArrayCompilesWithLayerTargetAndSampledRead()
    {
        CompiledShader compiled = Compile("""
            import xanadu;

            [Size(64, 64)] [Layers(4)] ImageArray<float4> slices;
            Image<float4> shown;

            [Pixels(8, 8, over: slices, layer: 1)]
            void fillSlice(ItemInput i) { slices[uint3(group.pixel, 1)] = float4(i.uv, 1, 1); }

            [Pixels(8, 8)]
            void compose(ItemInput i) { shown[group.pixel] = sampled(slices, i.uv, 1.0, 0.0); }

            void graph()
            {
                fillSlice();
                compose();
                present(shown);
            }
            """);

        BuildImage slices = compiled.Build!.Shape.Images.Single(img => img.Name == "slices");
        Assert.That(slices.Kind, Is.EqualTo(ImageKind.Texture2DArray));
        Assert.That(slices.DepthOrLayers, Is.EqualTo(4));
        Assert.That(compiled.Build.Passes.Single(p => p.Name == "fillSlice").OverLayer, Is.EqualTo(1));

        StackGraph graph = StackGraph.Of(compiled);
        Assert.That(graph.Resources.Single(r => r.Name == "slices").Detail, Does.Contain("4 layers"));
    }

    [Test]
    public void Image3DWithoutThreeDimensionsIsRejected()
    {
        var problem = Assert.Throws<System.InvalidOperationException>(() => Compile("""
            import xanadu;

            [Size(32, 32)] Image3D<float4> bad;
            void graph() {}
            """));
        Assert.That(problem!.Message, Does.Contain("width, height and depth"));
    }

    [Test]
    public void ImageArrayWithoutLayersIsRejected()
    {
        var problem = Assert.Throws<System.InvalidOperationException>(() => Compile("""
            import xanadu;

            [Size(32, 32)] ImageArray<float4> bad;
            void graph() {}
            """));
        Assert.That(problem!.Message, Does.Contain("[Layers(n)]"));
    }
}
