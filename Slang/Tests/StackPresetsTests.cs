using System.Linq;
using NUnit.Framework;

namespace Xanadu.Slang.Tests;

/// <summary>Stack creation and preset role refusal.</summary>
[TestFixture]
public sealed class StackPresetsTests
{
    [OneTimeSetUp]
    public void UseTheLibrary() => ShippedLibrary.UseForCompiling();

    private static StackPreset Named(string name) => StackPresets.All.Single(preset => preset.Name == name);

    [Test]
    public void ANewStackIsXSlang()
    {
        StackFile made = ShaderStack.NewStack();
        Assert.That(made.Name, Is.EqualTo("shade.xs"));
        Assert.That(SlangShaders.CompileEffectBody("s", ShaderStack.Compose("s", [made])).Spirv.Length, Is.GreaterThan(20));
        Assert.That(ShaderStack.FreeName(["part.xs"]), Is.EqualTo("part2.xs"));
    }

    [Test]
    public void ARoleTheStackHasIsRefused()
    {
        Assert.That(Named("Shade").Refused([StackRole.Shade]), Does.Contain("shade()"));
        Assert.That(Named("Mesh").Refused([StackRole.Shade, StackRole.Graph]), Is.Null);
    }
}
