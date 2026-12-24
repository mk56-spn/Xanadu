using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Numerics;
using MoonWorks.Input;
using NUnit.Framework;
using Xanadu.Slang.Spine;
using Xanadu.Spine;

namespace Xanadu.Slang.Tests;

/// <summary>Keys, buttons and the pointer's way reach a world on the GPU with their times, and it judges them the same at any frame rate.</summary>
[TestFixture]
public sealed class TimedInputGpuTests
{
    [SetUp]
    public void UseTheLibrary() => SpineBackend.LibraryPath = ShippedLibrary.Path;

    // Notes every quarter second. A press is judged by its song time, in whole ms from the nearest; a hold by when it ended.
    private const string Game = """
        module game;
        struct ButtonChange { float2 pointer; uint code; uint down; float secondsAgo; float songTime; uint songCommand; };
        struct PointerMove { float2 position; float secondsAgo; float songTime; uint songCommand; };
        inbox ButtonChange buttonChanges[64];
        inbox PointerMove pointerMoves[256];
        singleton Probe { uint presses; uint releases; uint off; uint held; uint pointers; uint moves; uint way; uint commands; }
        uint ms(float seconds) { return uint(seconds * 1000 + 0.5); }
        void Frame() { Judge(); }
        void Judge()
        {
            for (uint i = 0; i < buttonChanges.count; i++) {
                ButtonChange b = buttonChanges[i];
                uint at = ms(b.songTime);
                Probe.commands += b.songCommand;
                Probe.pointers += uint(b.pointer.x + b.pointer.y);
                if (b.down != 0) { Probe.presses += b.code; Probe.off += min(at % 250, 250 - at % 250); Probe.held -= at; }
                else { Probe.releases += b.code; Probe.held += at; }
            }
            for (uint i = 0; i < pointerMoves.count; i++) {
                Probe.moves++;
                Probe.way += ms(pointerMoves[i].songTime) + uint(pointerMoves[i].position.y) + pointerMoves[i].songCommand;
            }
        }
        """;

    private static long Ticks(double seconds) => (long)Math.Round(seconds * Stopwatch.Frequency);

    /// <summary>The probe once a second of input has been played, read at <paramref name="reads"/>.</summary>
    private static uint[] Play(double speed, double[] reads)
    {
        var inputs = new List<TimedInput>();
        for (int ms = 1; ms < 1000; ms += 7)
            inputs.Add(new TimedInput(InputDevice.Mouse, InputChange.Move, 0, Ticks(ms / 1000.0), new Vector2(ms, 3 * ms)));
        for (int i = 0; i < 8; i++)
        {
            inputs.Add(new TimedInput(InputDevice.Keyboard, InputChange.Down, 7, Ticks(0.04 + i * 0.12), new Vector2(100 + i, 5)));
            inputs.Add(new TimedInput(InputDevice.Keyboard, InputChange.Up, 7, Ticks(0.092 + i * 0.12), new Vector2(200 + i, 6)));
        }
        inputs.Sort((a, b) => a.At.CompareTo(b.At));

        uint[] seen = [];
        FrameProbe.Play(SpineBackend.CompileFrames([("game.xs", Game)]), world =>
        {
            var log = new SpineInputLog();
            foreach (double read in reads)
            {
                long at = Ticks(read);
                TimedInput[] now = [.. inputs.TakeWhile(input => input.At <= at)];
                inputs.RemoveRange(0, now.Length);
                log.Take(now, at, place => place, true, true);
                (SpineButtonRow[] buttons, SpineMoveRow[] moves) = log.Give(at, then => ((float)(then * speed / Stopwatch.Frequency), 3));
                SpineInput.Send(world.World.Bridge, new SpineInputFrame(new uint[8], default, [], buttons, moves, default, []));
                seen = world.Run();
            }
        });
        return seen;
    }

    [TestCase(1.0), TestCase(0.75), TestCase(1.5)]
    public void AWorldJudgesTheSameInputTheSameAtAnyFrameRate(double speed)
    {
        double[] even = [.. Enumerable.Range(1, 60).Select(f => f / 60.0)];
        uint[] expected = Play(speed, even);

        Assert.That(expected[..2], Is.EqualTo(new uint[] { 56, 56 }));
        Assert.That(expected[3], Is.EqualTo(8 * 52 * speed).Within(8), "the time the key was held");
        Assert.That(expected[5], Is.EqualTo(143u));
        Assert.That(expected[7], Is.EqualTo(48u));
        Assert.That(Play(speed, [.. Enumerable.Range(1, 23).Select(f => f / 23.0)]), Is.EqualTo(expected), "23 frames a second");
        Assert.That(Play(speed, [.. even.Where(at => at is < 0.3 or > 0.8)]), Is.EqualTo(expected), "half a second's stall");
    }
}
