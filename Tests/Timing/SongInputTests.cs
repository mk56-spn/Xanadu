using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Numerics;
using MoonWorks.Input;
using NUnit.Framework;
using Xanadu.Host;
using Xanadu.Spine;

namespace Xanadu.Tests.Timing;

/// <summary>What the player does reaches a world with the song time and the place it was done at, however the frames fall.</summary>
[TestFixture]
public sealed class SongInputTests
{
    private const int KeyA = 4;
    private const double End = 3.0, LeadIn = 0.4;

    /// <summary>Something done to the song at a real time, in seconds.</summary>
    private sealed record Change(double At, Action<SongClock, long> Do);

    private static long Ticks(double seconds) => (long)Math.Round(seconds * Stopwatch.Frequency);

    /// <summary>A key held for 70 ms every 100, a click every 330 and a mouse that reports 1000 times a second along a line.</summary>
    private static List<TimedInput> Played()
    {
        var inputs = new List<TimedInput>();
        for (int ms = 1; ms < End * 1000 - 1; ms++)
        {
            Vector2 place = new(ms, 2 * ms);
            long at = Ticks(ms / 1000.0);
            inputs.Add(new TimedInput(InputDevice.Mouse, InputChange.Move, 0, at, place));
            if (ms % 100 is 13 or 83)
                inputs.Add(new TimedInput(InputDevice.Keyboard, ms % 100 == 13 ? InputChange.Down : InputChange.Up, KeyA, at, place));
            if (ms % 330 is 7 or 40)
                inputs.Add(new TimedInput(InputDevice.Mouse, ms % 330 == 7 ? InputChange.Down : InputChange.Up, 0, at, place));
        }
        return inputs;
    }

    /// <summary>The real times frames read the input at: evenly, but for a stall of <paramref name="stall"/> from one second on.</summary>
    private static IEnumerable<double> Reads(double rate, double stall)
    {
        for (double at = 1 / rate; at < End; at += 1 / rate)
        {
            if (at < 1 || at >= 1 + stall)
                yield return at;
        }
        yield return End;
    }

    /// <summary>Plays the same input to a song that starts at 0 with a lead-in, read at the given times.</summary>
    private static (SpineButtonRow[] Buttons, SpineMoveRow[] Moves) Play(double speed, IEnumerable<double> reads, params Change[] changes)
    {
        var song = new SongClock();
        var log = new SpineInputLog();
        song.Begin(0, -LeadIn, speed, 1);
        List<TimedInput> inputs = Played();
        var buttons = new List<SpineButtonRow>();
        var moves = new List<SpineMoveRow>();
        int next = 0, change = 0;
        foreach (double read in reads)
        {
            long at = Ticks(read);
            for (; change < changes.Length && changes[change].At <= read; change++)
                changes[change].Do(song, Ticks(changes[change].At));
            int first = next;
            while (next < inputs.Count && inputs[next].At <= at)
                next++;
            log.Take(inputs[first..next], at, place => place, keys: true, buttons: true);
            // As an audio device that says where it is: the song's place now, told anew each frame.
            song.Know(at, song.Now(at));
            (SpineButtonRow[] given, SpineMoveRow[] way) = log.Give(at, then => ((float)song.At(then).Seconds, song.At(then).Command));
            buttons.AddRange(given);
            moves.AddRange(way);
        }
        return ([.. buttons], [.. moves]);
    }

    private static Change Turn(double at, Func<double, double> seconds, double speed, uint command) =>
        new(at, (song, ticks) => song.Begin(ticks, seconds(song.Now(ticks)), speed, command));

    private static Change[] Changes(string what, double speed) => what switch
    {
        "a pause" => [Turn(1.05, s => s, 0, 2), Turn(1.25, s => s, speed, 3)],
        "a seek" => [Turn(1.15, _ => 40, speed, 2)],
        "a change of speed" => [Turn(1.15, s => s, 2 * speed, 1)],
        _ => [],
    };

    [Test]
    public void TheSameInputHasTheSameSongTimesAtAnyFrameRate(
        [Values(1.0, 0.75, 1.5)] double speed,
        [Values("nothing", "a pause", "a seek", "a change of speed")] string during,
        [Values(30, 60, 144, 1000)] double rate,
        [Values(0, 0.4)] double stall)
    {
        SpineButtonRow[] expected = Play(speed, Reads(240, 0), Changes(during, speed)).Buttons;
        SpineButtonRow[] played = Play(speed, Reads(rate, stall), Changes(during, speed)).Buttons;

        Assert.That(played.Select(b => (b.Code, b.Down, b.Pointer, b.SongCommand)), Is.EqualTo(expected.Select(b => (b.Code, b.Down, b.Pointer, b.SongCommand))));
        Assert.That(played.Select(b => b.SongTime), Is.EqualTo(expected.Select(b => b.SongTime)).Within(1e-5f));
    }

    [TestCase(1.0), TestCase(0.75), TestCase(1.5)]
    public void ASongTimeIsWhereTheSongWasThen(double speed)
    {
        SpineButtonRow[] keys = [.. Play(speed, Reads(60, 0.4)).Buttons.Where(b => b.Code == KeyA)];
        double[] times = [.. Enumerable.Range(0, keys.Length).Select(i => 0.013 + i / 2 * 0.1 + i % 2 * 0.07)];

        // The lead-in runs in real time, the song at its speed.
        Assert.That(keys.Select(b => (double)b.SongTime), Is.EqualTo(times.Select(t => t < LeadIn ? t - LeadIn : (t - LeadIn) * speed)).Within(1e-5));
    }

    [Test]
    public void WhatWasDoneBeforeASeekKeepsTheTimeAndCommandOfThen()
    {
        SpineButtonRow[] keys = [.. Play(1, Reads(60, 0.4), Changes("a seek", 1)).Buttons.Where(b => b.Code == KeyA && b.Down != 0)];

        Assert.That((keys[11].SongTime, keys[11].SongCommand), Is.EqualTo((1.113f - 0.4f, 1u)).Using<(float, uint)>(Same));
        Assert.That((keys[12].SongTime, keys[12].SongCommand), Is.EqualTo((40.063f, 2u)).Using<(float, uint)>(Same));

        static bool Same((float Time, uint Command) a, (float Time, uint Command) b) => Math.Abs(a.Time - b.Time) < 1e-5f && a.Command == b.Command;
    }

    [Test]
    public void NothingMovesTheSongTimeWhilePaused()
    {
        SpineButtonRow[] paused = [.. Play(1.5, Reads(60, 0), Changes("a pause", 1.5)).Buttons.Where(b => b.SongCommand == 2)];

        Assert.That(paused, Has.Length.GreaterThan(2));
        Assert.That(paused.Select(b => b.SongTime), Is.All.EqualTo((1.05f - 0.4f) * 1.5f).Within(1e-5f));
    }

    [Test]
    public void ThePointersWayIsTimedAndEndsWhereItIs()
    {
        SpineMoveRow[] all = Play(1, Reads(60, 0)).Moves;
        Assert.That(all, Has.Length.EqualTo(2998));
        Assert.That(all.Select(m => m.SongTime + 0.4f), Is.EqualTo(all.Select(m => m.To.X / 1000f)).Within(1e-5f));

        // 400 ms bring more than a frame can be told: it is thinned evenly, each place still at its own time.
        SpineMoveRow[] stalled = Play(1, Reads(60, 0.4)).Moves;
        Assert.That(stalled.Select(m => m.SongTime + 0.4f), Is.EqualTo(stalled.Select(m => m.To.X / 1000f)).Within(1e-5f));
        Assert.That(stalled.Zip(stalled.Skip(1), (a, b) => b.To.X - a.To.X), Is.All.InRange(1f, 2f));
        Assert.That(stalled[^1].To, Is.EqualTo(all[^1].To));
    }

    [Test]
    public void MoreButtonsThanAFrameHoldsWaitForTheNext()
    {
        var log = new SpineInputLog();
        TimedInput[] many = [.. Enumerable.Range(0, 100).Select(i => new TimedInput(InputDevice.Keyboard, i % 2 == 0 ? InputChange.Down : InputChange.Up, KeyA, Ticks(i * 0.001), default))];
        log.Take(many, Ticks(0.1), place => place, true, true);

        SpineButtonRow[] first = log.Give(Ticks(0.1), _ => default).Buttons, second = log.Give(Ticks(0.2), _ => default).Buttons;

        Assert.That((first.Length, second.Length), Is.EqualTo((64, 36)));
        Assert.That(second[0].Ago, Is.EqualTo(0.2f - 0.064f).Within(1e-5f));
    }

    [Test]
    public void AWorldThatLosesTheKeyboardHearsTheKeyComeUpOnce()
    {
        var log = new SpineInputLog();
        TimedInput Key(InputChange change, double at) => new(InputDevice.Keyboard, change, KeyA, Ticks(at), default);
        SpineButtonRow[] Frame(double at, bool keys, params TimedInput[] inputs)
        {
            log.Take(inputs, Ticks(at), place => place, keys, true);
            return log.Give(Ticks(at), _ => default).Buttons;
        }

        Assert.That(Frame(0.1, true, Key(InputChange.Down, 0.05)).Select(b => b.Down), Is.EqualTo(new[] { 1u }));
        Assert.That(Frame(0.2, false).Select(b => b.Down), Is.EqualTo(new[] { 0u }));
        Assert.That(Frame(0.3, false, Key(InputChange.Up, 0.25), Key(InputChange.Down, 0.28)), Is.Empty);
        Assert.That(Frame(0.4, true, Key(InputChange.Up, 0.35)), Is.Empty, "it never heard that one go down");
    }

    [Test]
    public void AHeldWorldForgetsWhatWaitedButNotTheKeyItSawGoDown()
    {
        var log = new SpineInputLog();
        TimedInput Key(int code, InputChange change, double at) => new(InputDevice.Keyboard, change, code, Ticks(at), default);
        log.Take([Key(KeyA, InputChange.Down, 0.01)], Ticks(0.1), place => place, true, true);
        log.Give(Ticks(0.1), _ => default);

        log.Take([Key(KeyA, InputChange.Up, 0.11), Key(5, InputChange.Down, 0.12)], Ticks(0.2), place => place, true, true);
        log.Drop();
        log.Take([Key(5, InputChange.Up, 0.21)], Ticks(0.3), place => place, true, true);

        Assert.That(log.Give(Ticks(0.3), _ => default).Buttons.Select(b => (b.Code, b.Down)), Is.EqualTo(new[] { ((uint)KeyA, 0u) }));
    }

    [Test]
    public void ATapeGivesBackTheVeryFrames()
    {
        (SpineButtonRow[] buttons, SpineMoveRow[] moves) = Play(0.75, Reads(60, 0.4), Changes("a seek", 0.75));
        var recorded = new InputTape();
        SpineFrame[] live = [.. Enumerable.Range(0, 20).Select(f => new SpineFrame(
            new SpineInputFrame(new uint[8], default, [], [.. buttons.Skip(3 * f).Take(3)], [.. moves.Skip(100 * f).Take(100)], new SpineMusicRow(f / 7f, 1, 2), []),
            f / 60f, 1 / 60f, 0, [], []))];
        foreach (SpineFrame frame in live)
            recorded.Next(frame);

        string name = $"song-input-test-{Guid.NewGuid():N}";
        var played = new InputTape();
        try
        {
            Assert.That(recorded.Save(name).Problem, Is.Null);
            Assert.That(played.Load(name), Is.True);
        }
        finally
        {
            System.IO.File.Delete(InputTape.PathOf(name));
        }

        foreach (SpineFrame frame in live)
        {
            SpineFrame replayed = played.Next(live[0] with { Time = -1 });
            Assert.That(replayed.Time, Is.EqualTo(frame.Time));
            Assert.That(replayed.Input.Buttons, Is.EqualTo(frame.Input.Buttons));
            Assert.That(replayed.Input.Moves, Is.EqualTo(frame.Input.Moves));
            Assert.That(replayed.Input.Music, Is.EqualTo(frame.Input.Music));
        }
    }
}
