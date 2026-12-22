using System.Linq;
using NUnit.Framework;
using XSlang.Compiler;
using XSlang.Frames;

namespace XSlang.Tests;

/// <summary>Which loops of spawns run as threads (Docs/xslang/frame-lists.md §5.5): only those whose rounds are sure to be apart.</summary>
public sealed class SpawnLoopTests
{
    private static bool Threaded(string start)
    {
        CompileResult result = FrameCompiler.CompileFrontEnd([("loop.xs", $$"""
            const uint Many = 100; const int Plain = 8; const float Half = 0.5;
            component Place { float2 at; }
            tag Lit;
            singleton Game { uint made; uint wanted; }
            float2 spot(uint i) { float2 p = i; p.x *= 2; return p; }
            void bump(inout float2 p) { p.x += 1; }
            void note(uint by) { Game.made += by; }
            void Frame() { Move(); }
            void Move(ref Place p) { p.at.x += 1; }
            void Start() { {{start}} }
            """)], []);
        Assert.That(result.Problems.Select(e => e.Problem), Is.Empty);
        return result.Ir!.Doll1Systems.Single(s => s.Name.StartsWith("Start__", System.StringComparison.Ordinal)).Domain is IndexDomain;
    }

    [TestCase("for (uint i = 0; i < Many; i++) { cmd.Spawn(Place(spot(i))); }")]
    [TestCase("for (int i = 0; i < Plain * 2; ++i) cmd.Spawn(Place(spot(i)));")]
    [TestCase("float2 step = 3; for (uint i = 0; i < 10u; i++) { float2 p = step * i; p.y += 1; bump(p); cmd.Spawn(Place(p), Lit); }")]
    [TestCase("for (uint i = 0; i < Many; i++) { Entity e = cmd.Spawn(Lit); cmd.SpawnChild(e, Place(spot(i))); }")]
    [TestCase("for (uint i = 0; i < Many; i++) { float2 p = 0; for (uint k = 0; k < i; k++) { p.x += k; } cmd.Spawn(Place(p)); }")]
    [TestCase("for (uint i = 0; i < Many; i++) { cmd.Spawn(Place(float2(Game.wanted, i))); }")]
    public void RoundsApartAreThreads(string start) => Assert.That(Threaded(start), Is.True);

    [TestCase("float2 p = 0; for (uint i = 0; i < Many; i++) { p.x += 1; cmd.Spawn(Place(p)); }", TestName = "A running total")]
    [TestCase("float2 p = 0; for (uint i = 0; i < Many; i++) { bump(p); cmd.Spawn(Place(p)); }", TestName = "A running total a helper keeps")]
    [TestCase("for (uint i = 0; i < Many; i++) { if (i % 2 == 0) cmd.Spawn(Lit); }", TestName = "A spawn under a condition")]
    [TestCase("for (uint i = 0; i < Many; i++) { if (i == 5) break; cmd.Spawn(Lit); }", TestName = "A loop that stops early")]
    [TestCase("for (uint i = 0; i < Many; i++) { Game.made += 1; cmd.Spawn(Lit); }", TestName = "A singleton written")]
    [TestCase("for (uint i = 0; i < Many; i++) { note(1u); cmd.Spawn(Lit); }", TestName = "A singleton a helper writes")]
    [TestCase("for (uint i = 0; i < Game.wanted; i++) { cmd.Spawn(Lit); }", TestName = "A count only the frame knows")]
    [TestCase("for (uint i = 1; i < Many; i++) { cmd.Spawn(Lit); }", TestName = "A loop not from 0")]
    [TestCase("for (uint i = 0; i < Many; i++) { cmd.Spawn(Lit); i++; }", TestName = "A counter written")]
    [TestCase("Entity e = cmd.Spawn(Lit); for (uint i = 0; i < Many; i++) { cmd.SpawnChild(e, Lit); }", TestName = "Children of one parent")]
    [TestCase("for (uint i = 0; i < Many; i++) { cmd.Spawn(Lit); } Game.made = 1;", TestName = "Code after the loop")]
    public void AnyOtherLoopIsOneThreads(string start) => Assert.That(Threaded(start), Is.False);
}
