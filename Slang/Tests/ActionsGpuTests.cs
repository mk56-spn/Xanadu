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

/// <summary><c>actions</c> blocks and <c>engine.actions</c> (Docs/xslang/frame-lists.md §7.7): what a game hears of a player's keys, whatever they are bound to.</summary>
public sealed class ActionsGpuTests
{
    private const int A = 4, B = 5, C = 6, S = 22, Escape = 41, Delete = 76, LeftCtrl = 224, RightCtrl = 228;

    [SetUp]
    public void UseTheLibrary() => SpineBackend.LibraryPath = ShippedLibrary.Path;

    /// <summary>A key that goes down or up at a time in seconds.</summary>
    private static (double At, int Key, bool Down) Down(double at, int key) => (at, key, true);
    private static (double At, int Key, bool Down) Up(double at, int key) => (at, key, false);

    /// <summary>Runs a game at 60 frames a second; its probe after each frame.</summary>
    private static List<uint[]> Play(string game, double seconds, IEnumerable<(double At, int Key, bool Down)> keys, Func<double, float>? stick = null, (double At, Vector2 Where)[]? clicks = null)
    {
        var seen = new List<uint[]>();
        List<(double At, int Key, bool Down)> left = [.. keys.OrderBy(k => k.At)];
        string source = "module game;\nusing engine.actions as actions;\nusing engine.input;\n" + game;
        FrameProbe.Play(SpineBackend.CompileFrames(SpineModules.ResolveImports([("game.xs", source)], Path.Combine(ShippedLibrary.Path, "..", "Spine"))), 1024, world =>
        {
            var log = new SpineInputLog();
            uint[] held = new uint[8];
            bool mouse = false;
            for (int i = 1; i <= (int)Math.Round(seconds * 60); i++)
            {
                double end = i / 60.0;
                TimedInput[] now = [.. left.TakeWhile(k => k.At <= end).Select(k => new TimedInput(InputDevice.Keyboard, k.Down ? InputChange.Down : InputChange.Up, k.Key, WorldRuns.Ticks(k.At), default))];
                left.RemoveRange(0, now.Length);
                foreach (TimedInput k in now.Where(k => k.Device == InputDevice.Keyboard))
                    held[k.Index / 32] = k.Change == InputChange.Down ? held[k.Index / 32] | 1u << k.Index % 32 : held[k.Index / 32] & ~(1u << k.Index % 32);
                // A click is a tenth of a second long.
                (double At, Vector2 Where) click = (clicks ?? []).LastOrDefault(c => c.At <= end);
                bool pressed = clicks is not null && click.At > 0 && end < click.At + 0.1;
                if (clicks is not null && pressed != mouse)
                    now = [.. now, new TimedInput(InputDevice.Mouse, pressed ? InputChange.Down : InputChange.Up, 0, WorldRuns.Ticks(end), click.Where)];
                mouse = pressed;
                log.Take(now, WorldRuns.Ticks(end), place => place, true, true);
                (SpineButtonRow[] buttons, SpineMoveRow[] moves) = log.Give(WorldRuns.Ticks(end), then => ((float)(then / (double)Stopwatch.Frequency), 0));
                SpineGamepadRow[] pads = stick is null ? [] : [new SpineGamepadRow(new Vector4(stick(end), 0, 0, 0), default, 0, 0)];
                SpineInput.Send(world.World.Bridge, new SpineInputFrame([.. held], new SpinePointerRow(click.Where, mouse ? 1u : 0u, 0), pads, buttons, moves, default, []));
                seen.Add(world.Run([end], 1 / 60.0));
            }
        });
        return seen;
    }

    [Test]
    public void EachPressOfTwoKeysIsAPressWithItsOwnTimeAndTheReleaseComesWithTheLast()
    {
        const string game = """
            actions Moves { Tap: KeyA, KeyB; Other: KeyC; }
            singleton Probe { uint downs; uint ups; uint held; float first; float second; uint wrong; }
            void Frame() { Hear(); }
            void Hear() {
                for (uint i = 0; i < actions.Changes.count; i++) {
                    actions.Change c = actions.Changes.rows[i];
                    if (c.action != Moves.Tap) { Probe.wrong++; continue; }
                    if (c.down == 0) { Probe.ups++; continue; }
                    if (Probe.downs++ == 0) Probe.first = time - c.secondsAgo; else Probe.second = time - c.secondsAgo;
                }
                Probe.held += actions.held(Moves.Tap) ? 1 : 0;
            }
            """;
        List<uint[]> seen = Play(game, 1, [Down(0.302, A), Down(0.308, B), Up(0.5, A), Up(0.6, B)]);
        Assert.That(seen[^1][..2], Is.EqualTo(new uint[] { 2, 1 }));
        Assert.That(seen[^1][2], Is.EqualTo(17u).Within(1u), "held 0.3 s, until the last was up");
        Assert.That(BitConverter.UInt32BitsToSingle(seen[^1][3]), Is.EqualTo(0.302f).Within(1e-4));
        Assert.That(BitConverter.UInt32BitsToSingle(seen[^1][4]), Is.EqualTo(0.308f).Within(1e-4), "both in one frame");
        Assert.That(seen[^1][5], Is.Zero);
    }

    [Test]
    public void TheBindWithTheMostKeysHeldGoesFirst()
    {
        const string game = """
            actions Edit { Save: Ctrl + KeyS; Down: KeyS; Quit: KeyA + KeyB + KeyC; }
            singleton Probe { uint saves; uint downs; uint quits; uint heldSaves; }
            void Frame() { Count(); }
            void Count() {
                if (actions.pressed(Edit.Save)) Probe.saves++;
                if (actions.pressed(Edit.Down)) Probe.downs++;
                if (actions.pressed(Edit.Quit)) Probe.quits++;
                if (actions.held(Edit.Save)) Probe.heldSaves++;
            }
            """;
        List<uint[]> seen = Play(game, 2, [
            Down(0.2, S), Up(0.3, S),                                                                // down
            Down(0.4, RightCtrl), Down(0.5, S), Up(0.6, RightCtrl), Up(0.9, S),                      // saves, until Ctrl is up
            Down(1.0, S), Down(1.1, LeftCtrl), Up(1.2, LeftCtrl), Up(1.3, S),                        // down: Ctrl came later
            Down(1.4, A), Down(1.45, B), Down(1.5, C), Up(1.6, A), Up(1.6, B), Up(1.6, C)]);         // quits
        Assert.That(seen[^1][..3], Is.EqualTo(new uint[] { 1, 2, 1 }));
        Assert.That(seen[^1][3], Is.EqualTo(6u).Within(1u));
    }

    [Test]
    public void WhileThePlayerTypesOnlyKeysWithCtrlAreActions()
    {
        const string game = """
            actions Edit { Save: Ctrl + KeyS; Down: KeyS; }
            singleton Probe { uint saves; uint downs; uint held; uint pad; }
            void Frame() { Write(); Count(); }
            void Write() { TextFocus.typing = gameTime > 0.95 && gameTime < 1.95; }
            void Count() {
                if (actions.pressed(Edit.Save)) Probe.saves++;
                if (actions.pressed(Edit.Down)) Probe.downs++;
                Probe.held = actions.held(Edit.Down) ? 1 : 0;
            }
            """;
        List<uint[]> seen = Play(game, 3, [
            Down(0.4, S), Up(0.6, S),
            Down(1.2, S), Up(1.4, S), Down(1.5, LeftCtrl), Down(1.6, S), Up(1.7, S), Up(1.75, LeftCtrl),
            Down(2.4, S)]);
        Assert.That(seen[80][2], Is.Zero, "held while typing");
        Assert.That(seen[^1][..3], Is.EqualTo(new uint[] { 1, 2, 1 }));
    }

    [Test]
    public void OnlyTheActionsOfTheStateTheGameIsInAreHeard()
    {
        const string game = """
            state Screen { Menu, Playing }
            actions Menu in Screen.Menu { Go: KeyA; }
            actions Moves in Screen.Playing { Jump: KeyA; Run: KeyB; }
            actions Always { Help: KeyC; }
            singleton Probe { uint goes; uint jumps; uint runs; uint helps; uint held; uint clashes; uint running; uint ups; }
            void Frame() { Count(); }
            void Count() {
                if (actions.pressed(Menu.Go)) { Probe.goes++; Screen.next = Screen.Playing; }
                if (actions.pressed(Moves.Jump)) Probe.jumps++;
                if (actions.pressed(Moves.Run)) Probe.runs++;
                if (actions.pressed(Always.Help)) { Probe.helps++; Screen.next = Screen.Menu; }
                Probe.held = actions.held(Moves.Jump) ? 1 : 0;
                Probe.running = actions.held(Moves.Run) ? 1 : 0;
                if (actions.released(Moves.Run)) Probe.ups++;
                Probe.clashes = actions.clash(Menu.Go, 0) + actions.clash(Moves.Jump, 0);
            }
            """;
        List<uint[]> seen = Play(game, 1.5, [
            Down(0.1, B), Down(0.2, A), Up(0.5, A), Down(0.6, A), Up(0.7, A), Down(0.9, C), Up(1, C)]);
        uint[] At(double time) => seen[(int)Math.Round(time * 60) - 1];
        Assert.That(At(0.4)[..5], Is.EqualTo(new uint[] { 1, 0, 0, 0, 1 }), "the press that opened the level isn't a jump in it, though its key is held");
        Assert.That(At(0.4)[6], Is.EqualTo(1u), "a run held since the menu goes on");
        Assert.That(seen[^1][..4], Is.EqualTo(new uint[] { 1, 1, 0, 1 }));
        Assert.That(seen[^1][5], Is.Zero, "the same key in two screens is no clash");
        Assert.That(seen[^1][6..8], Is.EqualTo(new uint[] { 0, 1 }), "leaving the level lets go of what is held");
    }

    [Test]
    public void AKeyChosenWhileOthersAreHeldIsTheActionsFromItsNextPressOn()
    {
        const string game = """
            actions Moves { Jump: KeyA; Dash: KeyB; }
            singleton Probe { uint jumps; uint dashes; uint held; uint keys; uint listening; uint ups; uint clash; }
            void Frame() { Ask(); Count(); }
            void Ask() { if (GameClock.frame == 30) actions.listen(Moves.Jump, 0); if (GameClock.frame == 90) actions.listen(Moves.Dash, 0); if (GameClock.frame == 100) actions.listen(Moves.Dash, 1); }
            void Count() {
                if (actions.pressed(Moves.Jump)) Probe.jumps++;
                if (actions.pressed(Moves.Dash)) Probe.dashes++;
                if (actions.released(Moves.Jump)) Probe.ups++;
                Probe.held = (actions.held(Moves.Jump) ? 1 : 0) + (actions.held(Moves.Dash) ? 2 : 0);
                Probe.keys = actions.bindAt(Moves.Jump, 0);
                Probe.listening = actions.Listening.on ? 1 : 0;
                Probe.clash = actions.clash(Moves.Jump, 0);
            }
            """;
        List<uint[]> seen = Play(game.Replace("GameClock.frame", "uint(round(time * 60))"), 2.5, [
            Down(0.3, A),                                   // held when the player begins to choose
            Down(0.8, S), Up(1, S), Up(1.05, A),
            Down(1.2, S), Up(1.3, S), Down(1.35, A), Up(1.4, A),
            Down(1.55, Escape), Up(1.6, Escape), Down(1.8, S), Up(1.9, S)]);
        uint[] At(double time) => seen[(int)Math.Round(time * 60) - 1];
        Assert.That(At(0.45)[..3], Is.EqualTo(new uint[] { 1, 0, 1 }));
        Assert.That(At(0.7), Is.EqualTo(new uint[] { 1, 0, 0, A, 1, 1, 0 }), "nothing is held while a key is chosen, and what was is released");
        Assert.That(At(0.95), Is.EqualTo(new uint[] { 1, 0, 0, S, 0, 1, 0 }), "the key that was chosen is down, and no press");
        Assert.That(At(1.45), Is.EqualTo(new uint[] { 2, 0, 0, S, 0, 2, 0 }), "then it jumps, and the old key doesn't");
        Assert.That(seen[^1][4], Is.Zero);
        Assert.That(seen[^1][6], Is.EqualTo(2u), "Escape left Dash's first bind, and its second is Jump's key now: a clash with action 1");
    }

    [Test]
    public void DirectionsAddUpWhicheverCameFirstAndASticksGoesPartOfTheWay()
    {
        const string game = """
            actions Moves { Left: KeyA, LeftStickLeft; Right: KeyB, LeftStickRight; Up: KeyC; Down: KeyS; }
            singleton Probe { float x; float y; uint presses; }
            void Frame() { Look(); }
            void Look() {
                float2 way = actions.direction(Moves.Left, Moves.Right, Moves.Up, Moves.Down);
                Probe.x = way.x; Probe.y = way.y;
                if (actions.pressed(Moves.Right)) Probe.presses++;
            }
            """;
        (float X, float Y) At(List<uint[]> seen, double time) => (BitConverter.UInt32BitsToSingle(seen[(int)Math.Round(time * 60) - 1][0]), BitConverter.UInt32BitsToSingle(seen[(int)Math.Round(time * 60) - 1][1]));
        List<uint[]> keys = Play(game, 1, [Down(0.1, A), Down(0.3, B), Down(0.5, C), Up(0.7, A)]);
        Assert.That(At(keys, 0.2), Is.EqualTo((-1f, 0f)));
        Assert.That(At(keys, 0.4), Is.EqualTo((0f, 0f)), "left and right");
        Assert.That(At(keys, 0.6), Is.EqualTo((0f, -1f)));
        Assert.That(At(keys, 0.9).X, Is.EqualTo(MathF.Sqrt(0.5f)).Within(1e-4), "no faster on the slant");
        List<uint[]> stick = Play(game, 1, [], time => time < 0.3 ? 0.5f : time < 0.6 ? 1f : 0f);
        Assert.That(At(stick, 0.2).X, Is.EqualTo(0.375f).Within(1e-3), "half way, less the dead zone");
        Assert.That(At(stick, 0.5).X, Is.EqualTo(1f).Within(1e-3));
        Assert.That(At(stick, 0.9).X, Is.Zero);
        Assert.That(stick[^1][2], Is.EqualTo(1u), "one press, half way there");
    }

    [Test]
    public void AStepHearsEachPressOnce()
    {
        const string game = """
            actions Moves { Jump: KeyA; }
            singleton Probe { uint steps; uint at; uint frames; uint held; }
            void FixedStep() { Step(); }
            void Step() { if (actions.pressed(Moves.Jump)) { Probe.steps++; Probe.at = GameClock.step; } if (actions.held(Moves.Jump)) Probe.held++; }
            void Frame() { Count(); }
            void Count() { if (actions.pressed(Moves.Jump)) Probe.frames++; }
            """;
        uint[] end = Play(game, 1, [Down(0.501, A), Up(0.601, A)])[^1];
        Assert.That(end[0], Is.EqualTo(1u));
        Assert.That(end[1], Is.EqualTo(121u).Within(1u), "the step its time fell in, at 240 a second");
        Assert.That(end[2], Is.EqualTo(1u));
        Assert.That(end[3], Is.EqualTo(24u).Within(1u));
    }

    [Test]
    public void AClickOnAKeyInTheListChoosesItsNextOne()
    {
        const string game = """
            using ui.ui2d as ui;
            using ui.key_rows as keys;
            actions Moves { Jump: KeyA; Dash: KeyB; }
            singleton Probe { uint jump; uint dash; uint listening; uint presses; uint changed; }
            singleton Window : ui.Column { ui.Box(float2(900, 400)); }
            void Start() { cmd.SpawnChild(Window, keys.KeyList); }
            void Frame() { ui.HandleInput(); keys.HandleInput(); Look(); ui.Layout(); }
            void Look() {
                Probe.jump = actions.bindAt(Moves.Jump, 0); Probe.dash = actions.bindAt(Moves.Dash, 0);
                Probe.listening = actions.Listening.on ? actions.Listening.action + 1 : 0;
                Probe.presses += actions.pressed(Moves.Jump) || actions.pressed(Moves.Dash) ? 1 : 0;
                Probe.changed = actions.isChanged(Moves.Dash) ? 1 : 0;
            }
            """;
        const uint Return = 40;
        Vector2 dash = new(430, 107), reset = new(860, 107), dashSecond = new(590, 107);
        List<uint[]> seen = Play(game, 3, [Down(0.6, S), Up(0.7, S), Down(1.2, (int)Return), Up(1.3, (int)Return)],
            clicks: [(0.3, dash), (1.0, dash), (1.6, reset), (2.0, dashSecond), (2.3, dash)]);
        uint[] At(double time) => seen[(int)Math.Round(time * 60) - 1];
        Assert.That(At(0.5), Is.EqualTo(new uint[] { A, B, 2, 0, 0 }), "it waits for a key");
        Assert.That(At(0.9), Is.EqualTo(new uint[] { A, S, 0, 0, 1 }), "and takes it, which is no press");
        Assert.That(At(1.5)[..3], Is.EqualTo(new uint[] { A, Return, 0 }), "Enter is a key like others, and no click on the button that has the focus");
        Assert.That(At(1.9)[..3], Is.EqualTo(new uint[] { A, B, 0 }), "reset");
        Assert.That(At(2.2)[2], Is.EqualTo(2u));
        Assert.That(seen[^1][..3], Is.EqualTo(new uint[] { A, B, 0 }), "a click is taken as the second bind, and is no click on the button under it");
    }
}
