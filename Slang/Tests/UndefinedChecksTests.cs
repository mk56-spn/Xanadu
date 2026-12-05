using System.Linq;
using NUnit.Framework;

namespace Xanadu.Slang.Tests;

/// <summary>The undefined-behaviour map: risky calls checked on their own lines, pixels painted, and all of it compiling.</summary>
[TestFixture]
public sealed class UndefinedChecksTests
{
    [OneTimeSetUp]
    public void UseTheLibrary() => ShippedLibrary.UseForCompiling();

    private const string Label = "ub/draw.slang";

    private const string Source = """
        import xanadu;
        Image<float4> shown;
        [Size(8)] List<float> xs;

        float soft(float v) { return sqrt(v) + pow(v, 2.0); }

        [Pass(over: 8)]
        void fill(uint i)
        {
            uint u = clamp(i, 0, 3);
            int k = clamp(int(i) - 4, -2, 2);
            xs[i] = log2(float(u + 1)) + float(k) + atan2(1.0, float(i)) + fmod(float(i), 3.0);
        }

        [Pixels]
        void draw(ItemInput i, Canvas canvas)
        {
            float3 n = normalize(float3(i.uv - 0.5, 1.0));
            float3 col = clamp(n, 0.0, 1.0) * smoothstep(0.0, 1.0, i.uv.x) + acos(i.uv.y) + asin(0.5) + rsqrt(2.0) + log(2) + log10(3.0);
            shown[group.pixel] = float4(col * soft(i.uv.x - 0.5), 1.0); // sqrt(in a comment)
        }

        void graph() { fill(); draw(); present(shown); }
        """;

    [Test]
    public void EveryRiskyCallIsCheckedOnItsOwnLine()
    {
        string text = UndefinedChecks.Instrument(Source, Label, out int sites);
        Assert.That(sites, Is.EqualTo(15));
        string[] before = Source.Split('\n'), after = text.Split('\n');
        for (int line = 0; line < before.Length; line++)
            Assert.That(after[line].Contains("sqrt(") && !after[line].Contains("//"), Is.False, $"line {line + 1} calls through its wrapper");

        string source = DebugNodes.Ask(ShaderStack.Compose("ub", [new StackFile("draw.slang", text)]));
        var checks = DebugNodes.Sites(source).Where(site => site.Format.StartsWith(UndefinedChecks.Mark, StringComparison.Ordinal)).ToList();
        Assert.That(checks.All(site => site.Label == Label));
        Assert.That(checks.Select(site => site.Line).Distinct(), Is.EquivalentTo(new[] { 5, 10, 11, 12, 18, 19 }));
    }

    [Test]
    public void TheInstrumentedStackCompiles()
    {
        string text = UndefinedChecks.Instrument(Source, Label, out _);
        string source = DebugNodes.Ask(ShaderStack.Compose("ub", [new StackFile("draw.slang", text)]));
        CompiledShader compiled = SlangShaders.CompileEffectBody("ub", source);
        Assert.That(compiled.Build, Is.Not.Null);
    }

    [Test]
    public void PixelFunctionsPaintWhatTheySendOut()
    {
        string text = UndefinedChecks.Instrument(Source, Label, out _);
        Assert.That(text.Split('\n')[19], Does.Contain("shown[group.pixel] = xanaduUndefinedub_draw_slang_paint(float4("));
        Assert.That(text.Split('\n')[4], Does.Not.Contain("Paint"), "a function without an ItemInput sends nothing out");
    }

    /// <summary>Every shipped stack, each of its files checked at once, still compiles with the checks asked for.</summary>
    [TestCaseSource(typeof(ShippedEffectsTests), nameof(ShippedEffectsTests.Stacks))]
    [Parallelizable(ParallelScope.All)]
    public void EveryShippedStackCompilesChecked(string folder)
    {
        Assume.That(ShaderStack.Read(folder).Any(file => System.Text.RegularExpressions.Regex.IsMatch(file.Text, @"\b(?:void|bool)\s+(?:check|print)\s*\(")), Is.False,
            "a stack with its own check or print can't take the debug library's");
        StackFile[] files = [.. ShaderStack.Read(folder).Select(file => file with { Text = UndefinedChecks.Instrument(file.Text, ShaderStack.Label(folder, file.Name), out _) })];
        CompiledShader compiled = SlangShaders.CompileEffectBody(folder, DebugNodes.Ask(ShaderStack.Compose(folder, files)));
        Assert.That(compiled.Spirv.Length, Is.GreaterThan(20));
    }

    [Test]
    public void AFileWithoutRiskyCallsIsUnchanged()
    {
        const string plain = "float twice(float v) { return v * 2.0; }\n";
        Assert.That(UndefinedChecks.Instrument(plain, Label, out int sites), Is.EqualTo(plain));
        Assert.That(sites, Is.Zero);
    }
}
