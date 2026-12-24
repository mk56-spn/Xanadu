using System;
using System.IO;
using System.Linq;
using NUnit.Framework;
using Xanadu.Host;
using Xanadu.Slang.Spine;

namespace Xanadu.Slang.Tests;

/// <summary><c>engine.settings</c>, and the binds that <c>engine.actions</c> keeps there: what a player changed is there again the next time.</summary>
public sealed class SettingsGpuTests
{
    private const string World = """
        module game;
        using engine.actions as actions;
        using engine.input;
        using engine.scene as scene;
        using engine.settings as settings;
        [Default(0)] uniform uint act;
        BLOCK
        [Saved] component Volume { float music; }
        singleton Probe { uint done; uint loads; uint jump; uint dash; uint second; uint volumes; float music; uint saves; }
        void Frame() { Heard(); Written(); if (act != Probe.done) Act(); if (act == 3) actions.Keep(); Look(); Sum(); }
        void Heard(settings.Loaded l) { Probe.loads++; }
        void Written(scene.Saved s) { Probe.saves++; }
        void Act() {
            Probe.done = act;
            if (act == 1) { actions.change(Moves.Jump, 0, actions.bindOf(KeyQ, actions.Ctrl)); actions.change(Moves.Dash, 1, KeyR); }
            if (act == 1) cmd.Spawn(Volume(0.25), scene.SceneId(settings.Kept));
            if (act == 4) actions.reset(Moves.Jump);
        }
        void Look() { Probe.jump = actions.bindAt(Moves.Jump, 0); Probe.dash = actions.bindAt(Moves.Dash, 0); Probe.second = actions.bindAt(Moves.Dash, 1); Probe.volumes = 0; }
        void Sum(in Volume v) { Probe.volumes += 1; Probe.music = v.music; }
        """;

    private const uint Q = 20 | 256u << 11, R = 21, A = 4, B = 5, C = 6;

    private readonly SceneMemory _scenes = new(), _saves = new();

    [SetUp]
    public void UseTheLibrary() => SpineBackend.LibraryPath = ShippedLibrary.Path;

    private void Play(string actions, Action<SceneGame> play)
    {
        SpinePlan plan = SpineBackend.CompileFrames(SpineModules.ResolveImports([("game.xs", World.Replace("BLOCK", actions))], Path.Combine(ShippedLibrary.Path, "..", "Spine")));
        FrameProbe.Play(plan, probe => play(new SceneGame(plan, probe, new SceneHostSession { Stores = (_scenes, _saves) })));
    }

    [Test]
    public void ChangedKeysAndOtherSettingsAreThereAgainAfterARestart()
    {
        const string first = "actions Moves { Jump: KeyA; Dash: KeyB; }";
        Play(first, game =>
        {
            uint[] start = game.Until(p => p[1] == 1);
            Assert.That(start[2..5], Is.EqualTo(new uint[] { A, B, 0 }), "nothing is kept yet, and that is no problem");
            game.Act(1, p => p[2] == Q && p[4] == R && p[5] == 1);
            game.Act(3, p => p[7] >= 1);
            game.Act(2, p => true, 20);
        });
        Assert.That(_saves.All.Keys, Is.EqualTo(new[] { "game/settings" }));

        // The game was changed since: another order, another key to start with, one more action.
        Play("actions Moves { Duck: KeyC; Dash: KeyC; Jump: KeyA; }", game =>
        {
            uint[] again = game.Until(p => p[1] == 1 && p[2] == Q);
            Assert.That(again[2..6], Is.EqualTo(new uint[] { Q, B, R, 1 }), "what the player chose stays, by the action's name");
            game.Act(4, p => p[2] == A);
            game.Act(3, p => p[7] >= 1);
            game.Act(2, p => true, 20);
        });
        Play(first, game => Assert.That(game.Until(p => p[1] == 1 && p[4] == R)[2..6], Is.EqualTo(new uint[] { A, B, R, 1 }), "a reset is kept as well"));
    }
}
