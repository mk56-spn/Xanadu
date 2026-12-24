using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using Xanadu.Slang.Spine;

namespace Xanadu.Slang.Tests;

/// <summary><c>engine.debug</c> (Docs/xslang/frame-lists.md §7.10): how many marks a frame shows.</summary>
public sealed class DebugMarksGpuTests
{
    private const string Game = """
        module game;
        using engine.debug as debug;
        singleton Probe { uint shown; uint dropped; uint frame; }
        void Note() { Probe.shown = debug.Drawing.shown; Probe.dropped = debug.Drawing.dropped; Probe.frame++; }

        """;

    [SetUp]
    public void UseTheLibrary() => SpineBackend.LibraryPath = ShippedLibrary.Path;

    /// <summary>The marks shown and dropped in each of <paramref name="frames"/> frames.</summary>
    private static List<(uint Shown, uint Dropped)> Play(string game, int frames, double rate = 60)
    {
        var seen = new List<(uint, uint)>();
        List<(string, string)> files = SpineModules.ResolveImports([("game.xs", Game + game)], Path.Combine(ShippedLibrary.Path, "..", "Spine"));
        FrameProbe.Play(SpineBackend.CompileFrames(files), world =>
        {
            for (int i = 1; i <= frames; i++)
            {
                uint[] p = world.Run([i / rate], 1 / rate);
                seen.Add((p[0], p[1]));
            }
        });
        return seen;
    }

    [Test]
    public void AFramesMarksLastOneFrame()
    {
        const string Every = "void Frame() { if (Probe.frame % 2 == 0) Mark(); debug.Draw(); Note(); }\n[Threads(10)] void Mark(uint i) { debug.line(float3(0, i, 0), float3(9, i, 0), float3(1, 1, 1)); }";
        Assert.That(Play(Every, 4).Select(s => s.Shown), Is.EqualTo(new[] { 10u, 0u, 10u, 0u }));
    }

    [Test]
    public void MoreMarksThanThereIsRoomForAreShownInTheNextFrame()
    {
        List<(uint Shown, uint Dropped)> seen = Play("void Frame() { Mark(); debug.Draw(); Note(); }\n[Threads(5000)] void Mark(uint i) { debug.spot(float3(i, 0, 0), float3(1, 1, 1)); }", 6);
        Assert.That(seen[0].Shown + seen[0].Dropped, Is.EqualTo(5000));
        Assert.That(seen[0].Dropped, Is.Positive);
        Assert.That(seen[^1], Is.EqualTo((5000u, 0u)));
    }

    [Test]
    public void AStepsMarksStayUntilTheNextStep()
    {
        const string Steps = "void FixedStep() { Mark(); }\nvoid Frame() { debug.Draw(); Note(); }\nvoid Mark() { debug.line(float3(0, 0, 0), float3(9, 0, 0), float3(1, 1, 1)); }";
        // Four steps a frame, then four frames a step.
        Assert.That(Play(Steps, 6).Skip(2).Select(s => s.Shown), Is.All.EqualTo(1));
        Assert.That(Play(Steps, 24, 960).Skip(8).Select(s => s.Shown), Is.All.EqualTo(1));
    }

    [Test]
    public void NothingIsKeptWhileItIsOff()
    {
        const string Off = "void Frame() { Turn(); Mark(); debug.Draw(); Note(); }\nvoid Turn() { debug.Drawing.on = Probe.frame >= 2; }\n"
            + "void Mark() { debug.label(float3(0, 0, 0), \"ab c\"); debug.circle(float3(0, 0, 0), 5, float3(1, 1, 1), 2, 100); }";
        Assert.That(Play(Off, 4).Select(s => s.Shown), Is.EqualTo(new[] { 0u, 0u, 4u, 5u }));
    }
}
