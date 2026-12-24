using System.Linq;
using NUnit.Framework;
using XSlang.Frames;

namespace XSlang.Tests;

/// <summary>What a <c>motion</c> says when it is written wrong, and that it leaves every line on its number.</summary>
public sealed class MotionTests
{
    private const string Anim = """
        module engine.anim;
        public struct Motion { uint id; float length; uint flags; };
        public component Player { uint moves; }
        public void Play() { Advance(); }
        public void Advance() { Step(); }
        void Step(ref Player p) { p.moves++; }
        """;

    private static string[] Problems(string motion, string frame = "anim.Play();") =>
        [.. FrameCompiler.CompileFrontEnd([("game.xs", $"module game;\nusing engine.anim as anim;\ncomponent Turn {{ float angle; }}\n{motion}\nvoid Frame() {{ {frame} }}\n"), ("engine/anim.xs", Anim)], [])
            .Problems.Select(e => $"{e.Line}: {e.Problem}")];

    [TestCase("motion Go { }", "4: motion Go moves nothing")]
    [TestCase("motion Go {\n Turn.angle { 1: 0; 0.5: 1; } }", "5: motion Go: the key at 0.5 comes after the one at 1.0")]
    [TestCase("motion Go 1 { Turn.angle { 0: 0; 2: 1; } }", "4: motion Go lasts 1.0, and it has a key or mark at 2.0")]
    [TestCase("motion Go { Turn.angle { 0: 0; }\n Turn.angle { 0: 1; } }", "5: motion Go has Turn.angle of the same part twice")]
    [TestCase("motion Go { Turn { 0: 0; } }", "4: motion Go: write what it moves as")]
    [TestCase("motion Go { Turn.angle { start: 0; } }", "4: a time is a number")]
    [TestCase("motion Go { Turn.angle { } }", "4: motion Go: Turn.angle has no keys")]
    public void AMotionWrittenWrongSaysWhereAndHow(string motion, string problem) =>
        Assert.That(Problems(motion).FirstOrDefault(), Does.StartWith(problem));

    [Test]
    public void AMotionThatNothingPlaysIsAnError() =>
        Assert.That(Problems("motion Go { Turn.angle { 0: 0; } }", "Idle();").FirstOrDefault(), Does.StartWith("4: nothing plays the motions: call 'anim.Play();'"));
}
