using Friflo.Engine.ECS;
using NUnit.Framework;

namespace XSlang.Tests;

/// <summary>The Bodies, Resolve and Fade layers: scopes, what they declare, what each name means and what does nothing.</summary>
public sealed class BodyTests
{
    private static Analysis Of(params string[] texts) => Analysis.Of(texts.Select((text, k) => ($"{k}.xs", text)));

    /// <summary>Where each use of the name at (line, column) of the first file is, by (line, column) in its file; the declaration's own name first.</summary>
    private static (int Line, int Column)[] Places(Analysis analysis, int line, int column)
    {
        Entity file = analysis.Files.First();
        string text = file.GetComponent<SourceText>().Value;
        Entity word = Analysis.Words(file).First(word => Place(text, word) == (line, column));
        Entity meant = word.HasComponent<Means>() ? word.GetComponent<Means>().Target : word.GetIncomingLinks<Declares>()[0].Entity;
        return [.. new[] { meant.GetComponent<Declares>().Name }.Concat(meant.GetIncomingLinks<Means>().Select(link => link.Entity))
            .Select(use => Place(use.Parent.GetComponent<SourceText>().Value, use))];
    }

    private static (int Line, int Column) Place(string text, Entity word)
    {
        int start = word.GetComponent<Lexeme>().Token.Start;
        int line = text[..start].Count(c => c == '\n');
        return (line, start - (text.LastIndexOf('\n', Math.Max(0, start - 1)) + 1));
    }

    private static Dictionary<string, string> Faded(string text)
    {
        var found = new Dictionary<string, string>();
        Analysis analysis = Of(text);
        foreach (Entity declared in analysis.Store.Query<Named, Declares>().Entities)
        {
            string name = declared.GetComponent<Named>().Value;
            Tags tags = declared.Tags;
            if (tags.Has<Fade.NeverUsed>())
                found[name] = "never used";
            else if (tags.Has<Fade.NeverRead>())
                found[name] = "never read";
            else if (tags.Has<Fade.NeverGiven>())
                found[name] = "never given";
        }

        return found;
    }

    [Test]
    public void ALocalIsItsFunctionsAndShadowsTheUniform()
    {
        const string code = """
            uniform float speed;
            float a() { return speed; }
            float b() { float speed = 1; return speed; }
            """;

        Assert.That(Places(Of(code), 0, 14), Is.EqualTo(new[] { (0, 14), (1, 19) }));
        Assert.That(Places(Of(code), 2, 36), Is.EqualTo(new[] { (2, 18), (2, 36) }));
    }

    [Test]
    public void AFieldIsFoundThroughItsReceiversType()
    {
        const string code = """
            struct State { float2 light; float2 other; float2 sum() { return light + other; } };
            float a(State s) { return s.light.x; }
            """;

        Assert.That(Places(Of(code), 1, 28), Is.EqualTo(new[] { (0, 22), (0, 65), (1, 28) }));
    }

    [Test]
    public void AParameterAndALoopIndexAreTheirScopesOnly()
    {
        const string code = """
            float a(float k) { for (int k = 0; k < 4; k++) total += k; return k; }
            """;

        Assert.That(Places(Of(code), 0, 14), Is.EqualTo(new[] { (0, 14), (0, 66) }));
        Assert.That(Places(Of(code), 0, 28), Is.EqualTo(new[] { (0, 28), (0, 35), (0, 42), (0, 56) }));
    }

    [Test]
    public void AGenericFunctionsParameterIsItsOwn()
    {
        const string code = """
            float shape;
            float size<M : IShape>(M shape) { return shape.size; }
            """;

        Assert.That(Places(Of(code), 1, 41), Is.EqualTo(new[] { (1, 25), (1, 41) }));
    }

    [Test]
    public void ADomainsNameIsItsSystems()
    {
        const string code = """
            image float4 shown;
            system paint each pixel px in shown { shown[px] = 1; }
            """;

        Assert.That(Places(Of(code), 1, 24).Length, Is.EqualTo(2));
    }

    [Test]
    public void AFunctionInAnotherFileIsUsed()
    {
        Analysis analysis = Of("float4 look() { return 1; }", "image float4 shown;\nsystem a each pixel px in shown { shown[px] = look(); }");
        Assert.That(analysis.Store.Query<Named>().Entities.Where(named => named.Tags.Has<Fade.NeverUsed>()), Is.Empty);
    }

    private const string Trail = """
        import xanadu;

        const int refreshSpeed;

        uniform colour circleColour;

        static const int trail = 10;

        struct State
        {
            float2[trail] prevPoints;
            float[trail] prevTime;
            int pointer = 0;
            float2 moved(float dt) { float2 step = prevPoints[0] * dt; return step; }
        };

        void update(inout State s, float dt)
        {
            if (s.prevTime[s.pointer] + 2 < time)
            {
                s.prevPoints[s.pointer] = mouse;
                s.pointer += 1;
            }
        }

        float4 shade(ItemInput i)
        {
            colour col = colours.transparent;
            for (int k = 0; k < trail; k++)
                col.paint(Circle(9).moved(state.prevPoints[k]), colours.red);
            return col;
        }
        """;

    [Test]
    public void WhatDoesNothingIsFadedAndWhy()
    {
        Dictionary<string, string> faded = Faded(Trail);
        Assert.That(faded.GetValueOrDefault("refreshSpeed"), Is.EqualTo("never used"));
        Assert.That(faded.GetValueOrDefault("circleColour"), Is.EqualTo("never used"));
        Assert.That(faded.GetValueOrDefault("prevTime"), Is.EqualTo("never given"));
        Assert.That(faded.Keys, Has.None.AnyOf("prevPoints", "pointer", "trail", "col", "s", "k", "shade", "update", "step", "State"));
    }

    [Test]
    public void AnInterfacesMembersAreTheLibrarys()
    {
        Assert.That(Faded("struct Bent : ISurface\n{\n    float3 local(float2 uv) { return 0; }\n};"), Does.Not.ContainKey("local"));
        Assert.That(Faded("struct Bent\n{\n    float3 local(float2 uv) { return 0; }\n};").GetValueOrDefault("local"), Is.EqualTo("never used"));
    }

    [Test]
    public void ALocalGivenValuesNobodyReadsIsFaded()
    {
        Assert.That(Faded("float4 shade()\n{\n    float x = 1;\n    x = 2;\n    return 1;\n}").GetValueOrDefault("x"), Is.EqualTo("never read"));
        Assert.That(Faded("struct S\n{\n    colour tint;\n};\nfloat4 shade(S s)\n{\n    s.tint.paint(Circle(4), colours.red);\n    return s.tint;\n}"), Does.Not.ContainKey("tint"));
    }

    [Test]
    public void FragmentShorthandDeclaresItsParameterInItsBlock()
    {
        const string code = """
            system draw each i < 4
            {
                raster item
                each fragment i
                {
                    merge i.colour into frame;
                }
            }
            """;
        Analysis analysis = Of(code);
        // Header i (line 0, col 17) is separate from fragment i (line 3, col 18) and its use (line 5, col 14).
        Assert.That(Places(analysis, 0, 17), Is.EqualTo(new[] { (0, 17) }));
        Assert.That(Places(analysis, 5, 14), Is.EqualTo(new[] { (3, 18), (5, 14) }));
    }

    [Test]
    public void LaunchWithoutCellOrRowAndUseAfterResolveCleanly()
    {
        const string code = """
            list uint rows[4];
            system setup once { rows[0] = 1; }
            system a launch grid(2, 2) each meshlet m (3 corners, 1 triangle) { raster m each fragment f { merge f.colour into frame; } }
            system b launch in rows each meshlet m (3 corners, 1 triangle) { raster m each fragment f { merge f.colour into frame; } }
            tree.run() after setup;
            """;
        Analysis analysis = Of(code);
        Assert.That(analysis.Problems, Is.Empty);
        // rows in `launch in rows` resolves to list rows; setup in `after setup` resolves to system setup.
        Assert.That(Places(analysis, 3, 19), Contains.Item((0, 10)));
        Assert.That(Places(analysis, 4, 17), Is.EqualTo(new[] { (1, 7), (4, 17) }));
    }

    [Test]
    public void ScopedWhenKeepsSystemsTopLevelAndMarksConditionUsed()
    {
        const string code = """
            uniform int mode;
            when (mode == 1)
            {
                system a once { float x = 1; }
            }
            else
            {
                system b once { float y = 2; }
            }
            """;
        Dictionary<string, string> faded = Faded(code);
        Assert.That(faded, Does.Not.ContainKey("mode"));
        Assert.That(faded.GetValueOrDefault("x"), Is.EqualTo("never used"));
        Assert.That(faded.GetValueOrDefault("y"), Is.EqualTo("never used"));
        Code parsed = Code.Of(code.Split('\n'));
        Assert.That(parsed.Functions.Select(f => (f.Name, f.TopLevel)), Is.EqualTo(new[] { ("a", true), ("b", true) }));
    }
}
