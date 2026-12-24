using System;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using Xanadu.GpuBridge;
using Xanadu.Slang.Spine;

namespace Xanadu.Slang.Tests;

/// <summary><c>engine.songs</c>: a chart's rows as seconds, and seconds as beats, over tempo changes, stops, delays and warps.</summary>
public sealed class SongBeatsGpuTests
{
    [SetUp]
    public void UseTheLibrary() => SpineBackend.LibraryPath = ShippedLibrary.Path;

    private const uint Bpm = 0, Delay = 1, Stop = 2, Warp = 3;

    /// <summary>120 beats a minute, 60 from beat 4, a second's stop on beat 6, half a second's delay on beat 8 and beats 10 to 12 left out.</summary>
    private static readonly Segment[] Tempo = [new(0, Bpm, 120), new(192, Bpm, 60), new(288, Stop, 1), new(384, Delay, 0.5f), new(480, Warp, 96)];

    private readonly record struct Segment(int Row, uint Kind, float Value);

    [TestCase(0.5f, 1.0f)]
    [TestCase(2f, 4f)]
    [TestCase(3f, 5f)]
    [TestCase(4f, 6f)]
    [TestCase(4.75f, 6f)]
    [TestCase(6f, 7f)]
    [TestCase(7.25f, 8f)]
    [TestCase(8.5f, 9f)]
    [TestCase(10.5f, 13f)]
    [TestCase(-0.5f, -1f)]
    public void AStopHoldsTheBeatAndAWarpSkipsIt(float seconds, float beat)
    {
        const float offset = 0.125f;
        string game = $$"""
            module game;
            using engine.songs as songs;
            singleton Probe { float beat; float back; }
            void Frame() { Look(); }
            void Look() {
                Probe.beat = songs.beatAt({{FormattableString.Invariant($"{seconds - offset}")}}, {{offset}});
                Probe.back = songs.rowToSeconds(int(round(Probe.beat * 48)), {{offset}});
            }
            """;
        List<(string, string)> files = SpineModules.ResolveImports([("game.xs", game)], Path.Combine(ShippedLibrary.Path, "..", "Spine"));
        FrameProbe.Play(SpineBackend.CompileFrames(files), world =>
        {
            Tempo.CopyTo(world.World.Bridge.WriteInbox(new InboxId<Segment>("segmentRows"), Tempo.Length));
            uint[] seen = world.Run();
            Assert.That(BitConverter.UInt32BitsToSingle(seen[0]), Is.EqualTo(beat).Within(1e-3));
            // A stop comes after its row's notes and a delay before them, so there the way back is one end of it. No row is before 0.
            if (beat is not (6 or 8 or < 0))
                Assert.That(BitConverter.UInt32BitsToSingle(seen[1]) + offset, Is.EqualTo(seconds).Within(1e-3));
        });
    }
}
