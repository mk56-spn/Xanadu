using System.IO;
using System.Linq;
using NUnit.Framework;

namespace Xanadu.Slang.Tests;

/// <summary>Every stack the game ships (Assets/Shaders, outside the library) compiles as the host builds it: its bricks composed, through the level shader wrapper.</summary>
[TestFixture]
[Parallelizable(ParallelScope.All)]
public sealed class ShippedEffectsTests
{
    [OneTimeSetUp]
    public void UseTheLibrary() => ShippedLibrary.UseForCompiling();

    /// <summary>Every shipped stack's folder.</summary>
    internal static string[] Stacks() =>
        [.. ShaderStack.Under(Path.GetDirectoryName(ShippedLibrary.Path)!, skip: ShippedLibrary.Path)
            .Where(folder => !folder.Replace('\\', '/').Contains("/Spine", System.StringComparison.Ordinal))];

    /// <summary>Every built-in docs walkthrough stack folder.</summary>
    internal static string[] DocStacks() =>
        [.. ShaderStack.Under(Path.GetFullPath(Path.Combine(ShippedLibrary.Path, "..", "..", "DocShaders")))];

    /// <summary>A stack compiled as the host compiles it: its files composed.</summary>
    internal static CompiledShader Compile(string folder) =>
        SlangShaders.CompileEffectBody(folder, ShaderStack.Compose(folder, ShaderStack.Read(folder)));

    [TestCaseSource(nameof(Stacks))]
    public void Compiles(string folder)
    {
        CompiledShader compiled = Compile(folder);

        Assert.That(compiled.Spirv.Length, Is.GreaterThan(20));
    }

    [TestCaseSource(nameof(DocStacks))]
    public void DocShadersCompile(string folder)
    {
        CompiledShader compiled = Compile(folder);

        Assert.That(compiled.Spirv.Length, Is.GreaterThan(20));
    }
}
