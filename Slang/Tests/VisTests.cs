using System.IO;
using System.Linq;
using NUnit.Framework;

namespace Xanadu.Slang.Tests;

/// <summary>The visibility buffer (xanadu.vis): geometry kinds a stack exports to the library, drawn into Visibility, shaded per material.</summary>
[TestFixture]
public sealed class VisTests
{
    [OneTimeSetUp]
    public void UseTheLibrary() => ShippedLibrary.UseForCompiling();

    [Test]
    public void TheLabCompiles()
    {
        string folder = Path.Combine(Path.GetDirectoryName(ShippedLibrary.Path)!, "Lab/vis");
        CompiledShader compiled = SlangShaders.CompileEffectBody("Lab/vis", ShaderStack.Compose(folder, ShaderStack.Read(folder)));

        string[] passes = [.. compiled.Build!.Passes.Select(p => p.Name)];
        Assert.That(passes, Does.Contain("slabDrawn").And.Contain("leafDrawn").And.Contain("stone").And.Contain("paint"));
        Assert.That(passes, Does.Contain("slabs.listed").And.Contain("leaves.listed").And.Contain("classified").And.Contain("tiles.queued"));
    }

    [Test]
    public void TheWorldDrawsItsRocksThroughIt()
    {
        string folder = Path.Combine(Path.GetDirectoryName(ShippedLibrary.Path)!, "Games/world");
        CompiledShader compiled = SlangShaders.CompileEffectBody("Games/world", ShaderStack.Compose(folder, ShaderStack.Read(folder)));

        string[] passes = [.. compiled.Build!.Passes.Select(p => p.Name)];
        Assert.That(passes, Does.Contain("boulderDrawn").And.Contain("rocky").And.Contain("boulders.listed"));
    }
}
