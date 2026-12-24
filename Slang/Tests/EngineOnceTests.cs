using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using Xanadu.Slang.Spine;

namespace Xanadu.Slang.Tests;

/// <summary>The engine is compiled once: whatever a game has, the engine's programs are the same to the last word (<see cref="SpineTables"/>).</summary>
public sealed class EngineOnceTests
{
    private const string Engine = """
        module engine.beat;
        public component Beat { uint n; }
        public tag Loud;
        public event Struck { uint n; }
        public singleton Drum { uint total; uint heard; }
        public prefab Stick { Beat(3u); }
        public void Update() { Count(); if (Drum.total > 2u) { if (Drum.heard < 9u) Strike(); } Hear(); }
        void Count(ref Beat b) { b.n++; Drum.total += b.n; }
        void Strike(Entity e, in Beat b, !Loud) { cmd.Emit(Struck(b.n)); cmd.Add(e, Loud); if (b.n == 7u) cmd.Spawn(Stick); }
        void Hear(Struck s) { Drum.heard += s.n; }
        """;

    private const string Small = "module small;\nusing engine.beat as beat;\nvoid Start() { cmd.Spawn(beat.Stick); }\nvoid Frame() { beat.Update(); }";

    private const string Large = """
        module large;
        using engine.beat as beat;
        component Health { float now; float most; }
        component Armour { uint plates; }
        tag Boss;
        event Hurt { float by; }
        singleton Score { uint points; }
        prefab Foe { Health(5.0, 5.0); }
        prefab Chief : Foe { Armour(2u); Boss; }
        void Start() { cmd.Spawn(beat.Stick); cmd.Spawn(Chief); }
        void Frame() { if (Score.points < 5u) Hit(); beat.Update(); if (Score.points > 3u) Win(); Take(); }
        void Hit(Entity e, in Health h) { cmd.Emit(Hurt(h.now)); }
        void Take(Hurt h) { Score.points++; }
        void Win() { Score.points = 0u; }
        """;

    [OneTimeSetUp]
    public void UseTheLibrary() => SpineBackend.LibraryPath = ShippedLibrary.Path;

    [Test]
    public void TheEnginesStepsAreTheSameProgramsInEveryGame()
    {
        Dictionary<string, Doll1Step> small = Steps("small.xs", Small), large = Steps("large.xs", Large);
        string[] engine = [.. small.Keys.Where(name => name.Contains("engine_beat", StringComparison.Ordinal))];

        Assert.That(engine, Has.Length.GreaterThanOrEqualTo(5), "its systems and its list's tests");
        Assert.That(engine.Where(name => !large[name].Shader.Spirv.SequenceEqual(small[name].Shader.Spirv)), Is.Empty);
        Assert.That(engine.Where(name => small[name].Args is { } args && !large[name].Args!.Spirv.SequenceEqual(args.Spirv)), Is.Empty);
    }

    private static Dictionary<string, Doll1Step> Steps(string label, string game) =>
        SpineBackend.CompileFrames([(label, game), ("engine/beat.xs", Engine)]).Doll1Steps.DistinctBy(s => s.Name).ToDictionary(s => s.Name);
}
