using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;

namespace Xanadu.Slang.Tests;

/// <summary>Every preset "+ FILE" offers compiles as it comes, beside a plain shade and beside another file's system.</summary>
[TestFixture]
public sealed class StackPresetsTests
{
    private const string PlainShade = "import xanadu;\nfloat4 shade(ItemInput i) { return i.colour; }\n";

    [OneTimeSetUp]
    public void UseTheLibrary() => ShippedLibrary.UseForCompiling();

    private static IEnumerable<string> Names() => StackPresets.All.Select(preset => preset.Name);

    private static StackPreset Named(string name) => StackPresets.All.Single(preset => preset.Name == name);

    [TestCaseSource(nameof(Names))]
    public void CompilesBesideAShade(string name)
    {
        StackPreset preset = Named(name);
        List<StackFile> files = [new("added.xs", preset.Text("added.xs"))];
        if (preset.Role != StackRole.Shade)
            files.Add(new StackFile("shade.xs", PlainShade));

        Assert.That(SlangShaders.CompileEffectBody("s", ShaderStack.Compose("s", files)).Spirv.Length, Is.GreaterThan(20));
    }

    [TestCaseSource(nameof(Names))]
    public void CompilesBesideASystem(string name)
    {
        StackPreset preset = Named(name);
        List<StackFile> files =
        [
            new("added.xs", preset.Text("added.xs")),
            new("other.xs", "import xanadu;\nlist float other[4];\nsystem tick each row k (inout float t) in other { t = time; }\n"),
        ];
        if (preset.Role != StackRole.Shade)
            files.Add(new StackFile("shade.xs", PlainShade));

        Assert.That(SlangShaders.CompileEffectBody("s", ShaderStack.Compose("s", files)).Spirv.Length, Is.GreaterThan(20));
    }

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
