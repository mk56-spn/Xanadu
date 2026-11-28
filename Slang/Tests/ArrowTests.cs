using NUnit.Framework;

namespace Xanadu.Slang.Tests;

/// <summary>C# arrow bodies in stacks and the library, lowered to braces before Slang reads them (<see cref="SlangArrows"/>).</summary>
[TestFixture]
public sealed class ArrowTests
{
    [OneTimeSetUp]
    public void UseTheLibrary() => ShippedLibrary.UseForCompiling();

    [TestCase("float twice(float x) => x * 2;", "float twice(float x) { return x * 2; }")]
    [TestCase("[mutating] public void grow(float by) => size += by;", "[mutating] public void grow(float by) { size += by; }")]
    [TestCase("__init(float r) => radius = r;", "__init(float r) { radius = r; }")]
    [TestCase("public Lumpy<S> lumpy<T : ISurface>(T t) => make(t, f(1, 2));", "public Lumpy<S> lumpy<T : ISurface>(T t) { return make(t, f(1, 2)); }")]
    [TestCase("property float h { get => x; set => x = newValue; }", "property float h { get { return x; } set { x = newValue; } }")]
    [TestCase("public property float half => size / 2;", "public property float half { get { return size / 2; } }")]
    [TestCase("[Pass(over: N)] void move(uint i) => xs[i] += 1;", "[Pass(over: N)] void move(uint i) { xs[i] += 1; }")]
    [TestCase("float f(float x) // => not this\n    => x;", "float f(float x) // => not this\n    { return x; }")]
    public void ArrowBodiesBecomeBraces(string written, string lowered) =>
        Assert.That(SlangArrows.Lowered(written), Is.EqualTo(lowered));

    [Test]
    public void LinesStayWhereTheyWereWritten() =>
        Assert.That(SlangArrows.Lowered("float f(float x) =>\n    x\n    * 2;\nfloat g;").Split('\n'), Has.Length.EqualTo(4));

    [Test]
    public void CodeWithoutArrowBodiesIsLeftAlone()
    {
        const string code = "float f() { return 1; }\nlet g = (float x) => x;";
        Assert.That(SlangArrows.Lowered(code), Is.EqualTo(code));
    }

    [Test]
    public void AStackWrittenWithArrowsCompiles()
    {
        const string shade = """
            import xanadu;

            struct Ring
            {
                float radius;
                __init(float r) => radius = r;
                property float across => radius * 2;
                [mutating] void grow(float by) => radius += by;
            };

            float pulse() => 0.5 + 0.5 * sin(time);

            float4 shade(ItemInput i, Canvas canvas)
            {
                Ring r = Ring(20);
                r.grow(10 * pulse());
                return colour(1, 1, 1, Circle(r.across / 2).filled());
            }
            """;
        Assert.That(() => SlangShaders.CompileEffectBody("arrows", ShaderStack.Compose("arrows", [new StackFile("shade.slang", shade)])), Throws.Nothing);
    }
}
