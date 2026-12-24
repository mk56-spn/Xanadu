using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Numerics;
using MoonWorks.Input;
using NUnit.Framework;
using Xanadu.Slang.Spine;
using Xanadu.Spine;

namespace Xanadu.Slang.Tests;

/// <summary>What a <c>FixedStep</c> sees of the player's input: each press, release and move in the step whose time it fell in, once, at any frame rate (Docs/xslang/frame-lists.md §7.1).</summary>
[TestFixture]
public sealed class StepInputGpuTests
{
    [SetUp]
    public void UseTheLibrary() => SpineBackend.LibraryPath = ShippedLibrary.Path;

    private const string Game = """
        using engine.input;
        singleton Probe { uint presses; uint pressSteps; uint releases; uint releaseSteps; uint heldSteps; uint events; uint clicks; uint way; uint framePresses; uint frameEvents; uint pauseAt; uint pauseFrames; }
        void FixedStep() { Steer(); Hear(); Ask(); }
        void Steer()
        {
            if (keyPressed(KeyA)) { Probe.presses++; Probe.pressSteps += GameClock.step; }
            if (keyReleased(KeyA)) { Probe.releases++; Probe.releaseSteps += GameClock.step; }
            if (keyHeld(KeyA)) Probe.heldSteps++;
            if ((Pointer.pressed & 2) != 0) Probe.clicks++;
            Probe.way = Probe.way * 31 + uint(Pointer.position.x);
        }
        void Hear(KeyPress p) { Probe.events += p.code; }
        void Ask() { if (GameClock.step == Probe.pauseAt) GameClock.paused = true; }
        void Frame() { Menu(); Told(); Wake(); }
        void Menu() { if (keyPressed(KeyA)) Probe.framePresses++; }
        void Told(KeyPress p) { Probe.frameEvents++; }
        void Wake() { if (GameClock.paused && ++Probe.pauseFrames == 24) GameClock.paused = false; }
        """;

    private enum Field { Presses, PressSteps, Releases, ReleaseSteps, HeldSteps, Events, Clicks, Way, FramePresses, FrameEvents }

    private static long Ticks(double seconds) => WorldRuns.Ticks(seconds);

    private static TimedInput Key(bool down, double at) => new(InputDevice.Keyboard, down ? InputChange.Down : InputChange.Up, 4, Ticks(at), new Vector2(3, 4));

    private static uint[] Play(string source, double[] ends, IEnumerable<TimedInput> inputs)
    {
        List<TimedInput> left = [.. inputs.OrderBy(i => i.At)];
        uint[] seen = [];
        FrameProbe.Play(SpineBackend.CompileFrames(SpineModules.ResolveImports([("game.xs", source)], Path.Combine(ShippedLibrary.Path, "..", "Spine"))), world =>
        {
            var log = new SpineInputLog();
            uint[] keys = new uint[8];
            double before = 0;
            foreach (double end in ends)
            {
                TimedInput[] now = [.. left.TakeWhile(i => i.At <= Ticks(end))];
                left.RemoveRange(0, now.Length);
                foreach (TimedInput i in now.Where(i => i.Device == InputDevice.Keyboard)) keys[0] = i.Change == InputChange.Down ? keys[0] | 1u << i.Index : keys[0] & ~(1u << i.Index);
                log.Take(now, Ticks(end), place => place, true, true);
                (SpineButtonRow[] buttons, SpineMoveRow[] moves) = log.Give(Ticks(end), then => ((float)(then / (double)Stopwatch.Frequency), 0));
                SpineInput.Send(world.World.Bridge, new SpineInputFrame([.. keys], default, [], buttons, moves, default, []));
                seen = world.Run([end], end - before);
                before = end;
            }
        });
        return seen;
    }

    /// <summary>Taps of A, some shorter than a step or a frame, a right click and the pointer on its way.</summary>
    private static IEnumerable<TimedInput> Taps()
    {
        for (int i = 0; i < 6; i++)
        {
            yield return Key(true, 0.0301 + i * 0.0707);
            yield return Key(false, 0.0301 + i * 0.0707 + (i % 2 == 0 ? 0.0011 : 0.0203));
        }
        yield return new TimedInput(InputDevice.Mouse, InputChange.Down, 2, Ticks(0.2003), new Vector2(50, 0));
        yield return new TimedInput(InputDevice.Mouse, InputChange.Up, 2, Ticks(0.2102), new Vector2(50, 0));
        for (int ms = 2; ms < 480; ms += 9)
            yield return new TimedInput(InputDevice.Mouse, InputChange.Move, 0, Ticks(ms / 1000.0 + 0.0003), new Vector2(ms, 0));
    }

    [Test]
    public void APressIsInTheStepItFellInAtAnyFrameRate()
    {
        uint[] fine = Play(Game, WorldRuns.Even(240, 0.5), Taps());
        // The step that ends at or after a time is the time's own, and the world's first ends as it begins.
        uint Step(double at) => (uint)Math.Ceiling(at * 240 - 1e-6) + 1;
        TimedInput[] keys = [.. Taps().Where(t => t.Device == InputDevice.Keyboard)];
        double At(TimedInput t) => t.At / (double)Stopwatch.Frequency;
        Assert.That(fine[(int)Field.Presses], Is.EqualTo(6u));
        Assert.That(fine[(int)Field.PressSteps], Is.EqualTo((uint)keys.Where(k => k.Change == InputChange.Down).Sum(k => Step(At(k)))));
        Assert.That(fine[(int)Field.Releases], Is.EqualTo(6u), "a tap within one step comes up too");
        Assert.That(fine[(int)Field.ReleaseSteps], Is.EqualTo((uint)keys.Where(k => k.Change == InputChange.Up).Sum(k => Step(At(k)))));
        Assert.That(fine[(int)Field.Events], Is.EqualTo(6u * 4u + 514u), "one event a press, in a step");
        Assert.That(fine[(int)Field.Clicks], Is.EqualTo(1u));
        Assert.That(fine[(int)Field.FrameEvents], Is.EqualTo(7u), "and one a press in the frame");
        foreach ((string text, double[] ends) in new[] { ("60", WorldRuns.Even(60, 0.5)), ("30", WorldRuns.Even(30, 0.5)), ("uneven", WorldRuns.Uneven(3, 0.5)), ("a stall", [.. WorldRuns.Even(60, 0.5).Where(e => e is < 0.1 or > 0.35)]) })
            Assert.That(Play(Game, ends, Taps())[..(int)Field.FramePresses], Is.EqualTo(fine[..(int)Field.FramePresses]), text);
    }

    [Test]
    public void AStandingGameHearsOnlyWhatItHoldsComeUp()
    {
        // It stands from step 48 (0.2 s) for 24 frames at 120 a second (to about 0.4 s).
        string source = Game.Replace("uint pauseAt;", "uint pauseAt = 48;");
        uint[] seen = Play(source, WorldRuns.Even(120, 0.6), [Key(true, 0.101), Key(false, 0.253), Key(true, 0.301), Key(false, 0.322), Key(true, 0.55), Key(false, 0.56)]);
        Assert.That(seen[(int)Field.Presses], Is.EqualTo(2u), "the press while it stood isn't the game's");
        Assert.That(seen[(int)Field.Releases], Is.EqualTo(2u), "what it held came up");
        Assert.That(seen[(int)Field.FramePresses], Is.EqualTo(3u), "a menu's frame saw all three");
    }
}
