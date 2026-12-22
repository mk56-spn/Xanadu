using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;

namespace Xanadu.Slang.Tests;

/// <summary>The lint and the fading on frame-list code (Docs/xslang/frame-lists.md): what it says is right stays, what it isn't is quiet.</summary>
[TestFixture]
public sealed class FrameListLintTests
{
    private static readonly IReadOnlySet<string> Types = new HashSet<string>(SlangSyntax.BuiltInTypes);

    private static string[] Rules(string code) => [.. SlangLint.Check(code, Types).Select(problem => problem.Message[..5])];

    private static Dictionary<string, string> Faded(string code)
    {
        string[] lines = code.Split('\n');
        return SlangUnused.Find(lines).ToDictionary(f => lines[f.Line].Substring(f.Column, f.Length), f => f.Reason);
    }

    [Test]
    public void AGridOfPointsIsGeometryNotAGriddedDeform() =>
        Assert.That(Rules("void Frame() { Move(); }\n[Grid(24, 16)] float3 Place(GridPoint p, in Ball b) { return b.at; }"), Is.Empty);

    [Test]
    public void AGriddedDeformBesideAFrameIsStillFlagged() =>
        Assert.That(Rules("void Frame() { Move(); }\n[Grid(24, 16)] ItemVertex deform(ItemVertex v) { return v; }"), Is.EqualTo(new[] { "XS009" }));

    [Test]
    public void AnIfInAListHasNoReturnToLeaveBy() =>
        Assert.That(Rules("""
            void UpdatePlay()
            {
                MoveNotes();
                for (uint d = 0; d < 4; d++) { Count(d); }
                if (SongEnded()) {
                    ShowResults();
                    StopMusic();
                }
            }
            """), Is.Empty);

    [Test]
    public void AnIfInASystemThatRunsOnceStillIs() =>
        Assert.That(Rules("""
            void UpdatePlay()
            {
                if (Play.done) {
                    Play.done = false;
                    StopMusic();
                }
            }
            """), Is.EqualTo(new[] { "XS010" }));

    [TestCase("int2 a = int2(t.first + uint2(i % w, i / w));")]
    [TestCase("float2 a = float2(i % w, i / w) + 0.5;")]
    [TestCase("float2 a = float2(320 * (i / 2), 480 * (i & 1));")]
    [TestCase("t.cells = uint2(i, max(i / 2, 4));")]
    [TestCase("while (i / w >= 10) step();")]
    [TestCase("bool much = i > w / 4;")]
    [TestCase("add(t, i / w);")]
    [TestCase("text.textAdd(t, i / 1000, 3);")]
    public void ADivisionThatWantsAWholeNumberIsFine(string statement) =>
        Assert.That(Rules($$"""
            using engine.text as text;
            void add(inout Text t, uint n) { t.sum += n; }
            void Work(uint i, uint w, ref Text t) { {{statement}} }
            """), Is.Empty);

    [TestCase("float a = i / w;")]
    [TestCase("t.at = float2(i / w, 0);")]
    [TestCase("t.sum = uint(ceil(i / w));")]
    [TestCase("blend(t, i / w);")]
    public void ADivisionThatWantsAFractionIsFlagged(string statement) =>
        Assert.That(Rules($$"""
            void blend(inout Text t, float n) { t.sum += n; }
            void Work(uint i, uint w, ref Text t) { {{statement}} }
            """), Is.EqualTo(new[] { "XS002" }));

    [Test]
    public void AFieldUsedThroughAPointerIsUsed()
    {
        Dictionary<string, string> faded = Faded("""
            struct Shape { float radius; uint next; uint dead; };
            struct Contact { uint next; };
            pool Buffer shapes { type: Shape, rows: 64 };
            void File(Shape* a, uint i) { a->radius = 1; a->next = i; }
            float Read(uint i) { Shape* s = &shapes[i]; return s->radius + s->next; }
            """);
        Assert.That(faded.Keys, Does.Not.Contain("radius"));
        Assert.That(faded.GetValueOrDefault("dead"), Is.EqualTo(SlangUnused.NeverUsed));
        Assert.That(faded.GetValueOrDefault("next"), Is.EqualTo(SlangUnused.NeverUsed), "Contact's, not Shape's");
    }

    [Test]
    public void WhatOthersOrTheHostUseIsNotFaded() =>
        Assert.That(Faded("""
            public const uint KeyJ = 13;
            public void setLine(uint i) { asked[0].line = i; }
            public struct Row { uint first; };
            struct Head { uint number; };
            struct Seen { Head head; float time; };
            struct Ask { uint line; uint pad0; };
            inbox Seen seen[1];
            outbox Ask asked[1];
            uint Read() { return seen[0].head.number; }
            void Frame() { Read(); }
            """), Is.Empty);

    [Test]
    public void WhatMakesAFunctionWhatItIsIsNotFaded() =>
        Assert.That(Faded("""
            using engine.touch as touch;
            component Hue { float3 colour; }
            event Press { Entity lane; float at; }
            colour DotLook(in Hue h, Pixel px) { return float4(h.colour, 1); }
            void Light(ref Hue h, Press[] presses) { h.colour = 1; }
            void Count(Press p) { Seen.count++; }
            void CountStarts(touch.TouchStarted t) { Seen.count++; }
            [Groups(4, 32)] void Scan(uint group, uint thread) { Seen.count += thread; }
            singleton Seen { uint count; }
            void Frame() { Light(); Count(); CountStarts(); Scan(); Send(); }
            void Send() { cmd.Emit(Press(ENTITY_NONE, 1)); }
            uint When(Press p) { return uint(p.at); }
            void Later() { When(); }
            """).Keys, Does.Not.Contain("px").And.Not.Contain("presses").And.Not.Contain("p").And.Not.Contain("t").And.Not.Contain("group").And.Not.Contain("lane"));

    [Test]
    public void AnEntityASystemNeverNamesIsFaded() =>
        Assert.That(Faded("component Hue { float hue; }\nvoid Turn(Entity e, ref Hue h) { h.hue += 1; }\nvoid Frame() { Turn(); }").Keys,
            Is.EquivalentTo(new[] { "e" }));

    [Test]
    public void AComparisonOfAnIndexedNameDeclaresNothing() =>
        Assert.That(Faded("""
            static const float Windows[2] = { 1, 2 };
            public uint grade(float near) { uint g = 0; for (g = 0; g < 2 && near > Windows[g]; g++) { } return g; }
            """), Is.Empty);
}
