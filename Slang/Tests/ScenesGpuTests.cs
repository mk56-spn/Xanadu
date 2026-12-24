using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using Xanadu.Host;
using Xanadu.Serialisation.Scenes;
using Xanadu.Slang.Spine;
using Xanadu.Spine;

namespace Xanadu.Slang.Tests;

/// <summary>
/// <c>engine.scene</c> on the GPU with the host's own session serving it: loads, unloads and saves asked for by the game, what it is
/// told, saved games in slots, files that are missing, broken or older than the program, and parts used many times.
/// </summary>
[TestFixture, FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
public sealed class ScenesGpuTests
{
    /// <summary>
    /// A world that does what <c>act</c> says when it goes up, and adds up what it holds: its things, a sum of their values that doesn't
    /// depend on their order or ids, and how many hang under another.
    /// </summary>
    private const string World = """
        module game;
        using engine.scene as scenes;
        scene Cave = "levels/cave";
        scene Gone = "levels/gone";
        uniform uint act;
        [Saved] component Health { uint hp; }
        [Saved] component Aim { Entity at; }
        [Saved] tag Marked;
        prefab Thing { scenes.SceneId; Health; }
        singleton Probe { uint done; uint loaded; uint entities; uint version; uint unloads; uint problem; uint saves; uint things; uint sum; uint under; uint pointing; uint slots; uint file; }
        void Frame() { Zero(); Heard(); Went(); Bad(); Kept(); if (act != Probe.done) { Act(); if (act == 1) Make(); } Add(); Hang(); Point(); }
        void Zero() { Probe.things = 0; Probe.sum = 0; Probe.under = 0; Probe.pointing = 0; Probe.slots = scenes.Slots.known ? uint(scenes.Slots.all[2].state) * 100 + scenes.Slots.all[2].version : 9999; }
        void Heard(scenes.Loaded l) { Probe.loaded++; Probe.entities = l.entities; Probe.version = l.version; Probe.file = l.file; }
        void Went(scenes.Unloaded u) { Probe.unloads++; }
        void Bad(scenes.Failed f) { Probe.problem = uint(f.problem); }
        void Kept(scenes.Saved s) { Probe.saves++; }
        void Act()
        {
            Probe.done = act;
            if (act == 2) scenes.saveGame(2, 5, 9);
            if (act == 3) { scenes.unload(5); scenes.loadGame(2, 5); }
            if (act == 4) scenes.load(Cave, 6);
            if (act == 5) scenes.load(Gone, 7);
            if (act == 6) { scenes.load(Cave, 6); scenes.unload(6); }
            if (act == 7) scenes.deleteGame(2);
        }
        [Threads(300)] void Make(uint i)
        {
            Entity top = cmd.Spawn(Thing, scenes.SceneId(5), Health(i + 1));
            Entity low = cmd.SpawnChild(top, Thing, scenes.SceneId(5), Health(1000 + i), Aim(top));
            if (i % 3 == 0) cmd.Add(low, Marked);
        }
        void Add(Entity e, in Health h) { InterlockedAdd(Probe.things, 1); InterlockedAdd(Probe.sum, h.hp * h.hp * (has<Marked>(e) ? 3 : 1)); }
        void Hang(Entity e, in Health h) { Entity up = parentOf(e); if (isAlive(up)) InterlockedAdd(Probe.under, get<Health>(up).hp * h.hp); }
        void Point(in Aim t, in Health h) { if (isAlive(t.at)) InterlockedAdd(Probe.pointing, get<Health>(t.at).hp * h.hp); }
        """;

    private const int Done = 0, Loads = 1, Entities = 2, Version = 3, Unloads = 4, Problem = 5, Saves = 6, Things = 7, Sum = 8, Under = 9, Pointing = 10, Slots = 11;

    private readonly Files _scenes = new(), _saves = new();

    [SetUp]
    public void UseTheLibrary() => SpineBackend.LibraryPath = ShippedLibrary.Path;

    [Test]
    public void ASavedGameComesBackTheSame() => Play(World, game =>
    {
        uint[] before = game.Act(1, p => p[Things] == 600);
        game.Act(2, p => p[Saves] == 1 && p[Slots] == 109);
        byte[] saved = _saves.All["game/slot2"];
        uint[] after = game.Act(3, p => p[Loads] == 1 && p[Things] == 600);
        Assert.That(after[Things..Slots], Is.EqualTo(before[Things..Slots]), "things, their values, who they hang under and point at");
        Assert.That((after[Version], after[Entities], after[Unloads]), Is.EqualTo((9u, 600u, 1u)));
        game.Act(2, p => p[Saves] == 2);
        Assert.That(SceneBinary.Read(_saves.All["game/slot2"]).Entities, Has.Count.EqualTo(SceneBinary.Read(saved).Entities.Count));
        game.Act(7, p => p[Slots] == 0);
        Assert.That(_saves.All, Is.Empty);
    });

    [Test]
    public void AMissingAndABrokenFileAreToldAndChangeNothing() => Play(World, game =>
    {
        uint[] before = game.Act(1, p => p[Things] == 600);
        Assert.That(game.Act(5, p => p[Problem] != 0)[Problem], Is.EqualTo((uint)SceneProblem.Missing));
        byte[] file = Cave(12);
        foreach (byte[] broken in new[] { file[..(file.Length / 2)], [1, 2, 3], [], [.. file[..40], .. Enumerable.Repeat((byte)0xEE, file.Length - 40)] })
        {
            _scenes.All["levels/cave"] = broken;
            game.Act(4, p => p[Problem] == (uint)SceneProblem.Broken);
            game.Act(5, p => p[Problem] == (uint)SceneProblem.Missing);
        }
        uint[] after = game.Run();
        Assert.That((after[Loads], after[Things], after[Sum]), Is.EqualTo((0u, before[Things], before[Sum])));
        _scenes.All["levels/cave"] = file;
        Assert.That(game.Act(4, p => p[Loads] == 1)[Things], Is.EqualTo(612u), "a good file still loads after the bad ones");
    });

    [Test]
    public void AnUnloadAskedForAfterALoadComesAfterIt() => Play(World, game =>
    {
        _scenes.All["levels/cave"] = Cave(5000);
        uint[] end = game.Act(6, p => p[Unloads] == 1 && p[Things] == 0);
        Assert.That((end[Loads], end[Entities], end[Things]), Is.EqualTo((1u, 5000u, 0u)));
    });

    /// <summary>The file has a field the program lost, one it made a float, and none for one it has now.</summary>
    [Test]
    public void AnOldSaveKeepsWhatStillHasItsNameAndType()
    {
        Play(World, game => { game.Act(1, p => p[Things] == 600); game.Act(2, p => p[Saves] == 1); });
        const string later = """
            module game;
            using engine.scene as scenes;
            [Saved] component Health { uint hp; uint most = 77; }
            [Saved] component Aim { float at = 0.5; }
            singleton Probe { uint frame; uint loaded; uint version; uint sum; uint most; uint halves; }
            void Frame() { if (Probe.frame == 0) Ask(); Next(); Heard(); Add(); Halves(); }
            void Ask() { scenes.loadGame(2, 1); }
            void Next() { Probe.frame++; Probe.sum = 0; Probe.most = 0; Probe.halves = 0; }
            void Heard(scenes.Loaded l) { Probe.loaded = l.entities; Probe.version = l.version; }
            void Add(in Health h) { InterlockedAdd(Probe.sum, h.hp); InterlockedAdd(Probe.most, h.most); }
            void Halves(in Aim t) { if (t.at == 0.5) InterlockedAdd(Probe.halves, 1); }
            """;
        Play(later, game =>
        {
            uint[] end = game.Until(p => p[1] != 0 && p[3] != 0);
            Assert.That(end[1..6], Is.EqualTo(new uint[] { 600, 9, 300 * 301 / 2 + 300 * 1000 + 299 * 300 / 2, 600 * 77, 300 }));
        });
    }

    /// <summary>A walk over a map of 40 by 3 cells, 20 things in each but one, which has no file: only what is near is there, and all of that.</summary>
    [Test]
    public void AMapHasOnlyTheCellsNearThePoint()
    {
        for (int x = -2; x < 38; x++)
            for (int y = 0; y < 3; y++)
                if ((x, y) != (4, 1))
                    _scenes.All[$"maps/long/{x}_{y}"] = Cave(20, (uint)(1000 * (x + 2)));
        const string map = """
            module game;
            using engine.scene as scenes;
            using engine.map as map;
            scene Long = "maps/long";
            uniform uint act;
            [Saved] component Health { uint hp; }
            singleton Probe { uint done; uint things; uint least; uint most; uint there; uint asks; }
            void Start() { Open(); }
            void Open() { map.open(Long, float2(10, 10), 1); map.follow(float2(5, 15)); }
            void Frame() { Zero(); if (act != Probe.done) Walk(); Add(); }
            void Zero() { Probe.things = 0; Probe.least = 0xFFFFFFFF; Probe.most = 0; Probe.asks = scenes.Loading.asks; Probe.there = map.isThere(map.Map.point) ? 1 : 0; }
            void Walk() { Probe.done = act; if (act == 99) map.close(); else map.follow(float2(5.0 + 10 * act, 15)); }
            void Add(in Health h) { InterlockedAdd(Probe.things, 1); InterlockedMin(Probe.least, h.hp / 1000); InterlockedMax(Probe.most, h.hp / 1000); }
            """;
        Play(map, game =>
        {
            Assert.That(game.Until(p => p[1] == 180 && p[4] == 1)[2..4], Is.EqualTo(new uint[] { 1, 3 }), "columns -1 to 1 round column 0");
            // One further each way is kept, so stepping back and forth loads nothing.
            Assert.That(game.Act(1, p => p[1] == 240)[2..4], Is.EqualTo(new uint[] { 1, 4 }));
            Assert.That(game.Act(3, p => p[1] == 220 && p[5] == 0)[2..4], Is.EqualTo(new uint[] { 3, 6 }), "column 4's middle cell has no file");
            Assert.That(game.Act(4, p => p[1] == 220 && p[2] == 4 && p[3] == 7 && p[5] == 0)[2..4], Is.EqualTo(new uint[] { 4, 7 }), "an empty cell is there too");
            for (uint x = 5; x < 36; x++)
                game.Act(x, p => p[4] == 1, still: 0);
            Assert.That(game.Act(30, p => p[1] == 180 && p[5] == 0)[2..4], Is.EqualTo(new uint[] { 31, 33 }));
            game.Act(99, p => p[1] == 0);
        });
    }

    /// <summary>A scene file of things with 1, 2, 3 … health.</summary>
    private static byte[] Cave(int things, uint from = 0) => SceneBinary.Write(new SceneDocument(1u, [.. Enumerable.Range(0, things).Select(i =>
        new SceneEntity(0u, 0u, [new SceneComponentData("Health", [new SceneFieldData("hp", "uint", [from + (uint)i + 1u])])], [], []))]));

    private void Play(string source, Action<Game> play)
    {
        SpinePlan plan = SpineBackend.CompileFrames(SpineModules.ResolveImports([("game.xs", source)], Path.Combine(ShippedLibrary.Path, "..", "Spine")));
        FrameProbe.Play(plan, probe => play(new Game(plan, probe, new SceneHostSession { Stores = (_scenes, _saves) })));
    }

    /// <summary>A world played as a host plays it: its session served before every frame.</summary>
    private sealed class Game
    {
        private readonly SpinePlan _plan;
        private readonly FrameProbe _probe;
        private readonly SceneHostSession _session;

        public Game(SpinePlan plan, FrameProbe probe, SceneHostSession session)
        {
            (_plan, _probe, _session) = (plan, probe, session);
            _session.Use(plan);
        }

        public uint[] Run()
        {
            _session.Frame(_plan, _probe.World);
            return _probe.Run();
        }

        public uint[] Act(uint what, Func<uint[], bool> until, int still = 4)
        {
            _probe.World.Bridge.SetScalar("act", in what);
            return Until(p => p[Done] == what && until(p), still);
        }

        /// <summary>Plays until <paramref name="until"/>, and <paramref name="still"/> frames more so a wrong second answer would show.</summary>
        public uint[] Until(Func<uint[], bool> until, int still = 4)
        {
            uint[] seen = Run();
            var time = System.Diagnostics.Stopwatch.StartNew();
            while (!until(seen))
            {
                Assert.That(time.Elapsed.TotalSeconds, Is.LessThan(8), $"never came; the world says {string.Join(" ", seen.Take(13))}; the host {string.Join(" / ", _session.TakeNotices().Select(n => n.Message))}");
                seen = Run();
            }
            for (int i = 0; i < still; i++)
                seen = Run();
            Assert.That(until(seen), "it stays so");
            return seen;
        }
    }

    /// <summary>A store in memory.</summary>
    private sealed class Files : ISceneStore
    {
        public readonly System.Collections.Concurrent.ConcurrentDictionary<string, byte[]> All = new();
        public bool Exists(string name) => All.ContainsKey(name);
        public byte[]? Read(string name) => All.GetValueOrDefault(name);
        public DateTime? Written(string name) => All.ContainsKey(name) ? DateTime.UtcNow : null;
        public string? Write(string name, byte[] bytes) { All[name] = bytes; return null; }
        public string? Delete(string name) { All.TryRemove(name, out _); return null; }
    }
}
