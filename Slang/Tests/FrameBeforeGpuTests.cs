using System;
using NUnit.Framework;
using Xanadu.GpuBridge;
using Xanadu.Slang.Spine;
using Xanadu.Spine;

namespace Xanadu.Slang.Tests;

/// <summary>What an engine module has ready before <c>Frame</c> (Docs/xslang/frame-lists.md §6): run first, its events read in the same frame.</summary>
[TestFixture, NonParallelizable]
public sealed class FrameBeforeGpuTests
{
    [SetUp]
    public void UseTheLibrary() => SpineBackend.LibraryPath = ShippedLibrary.Path;

    private const string Keys = """
        module engine.keys;
        struct Sent { uint code; float ago; };
        inbox Sent inputPresses[64];
        public event Down { uint code; float ago; }
        public singleton Clock { uint frames; float heard; }
        void BeforeFrame() { Read(); }
        void Read(Clock c)
        {
            c.frames++;
            c.heard = 10.0 * float(c.frames);
            for (uint i = 0u; i < inputPresses.count; i++)
                cmd.Emit(Down(inputPresses[i].code, inputPresses[i].ago));
        }
        public float when(Clock c, float ago) { return c.heard - ago; }
        """;

    private const string Game = """
        module game;
        use engine.keys;
        singleton Probe { uint frames; uint presses; uint codes; uint time; uint first; }
        void Frame(Probe p) { Follow(); Take(); }
        void Follow(Clock c, Probe p) { p.frames = c.frames; p.presses = 0u; p.codes = 0u; p.time = 0u; }
        void Take(Down d, Clock c, Probe p) { p.presses++; p.codes += d.code; p.time += uint(when(c, d.ago) * 1000.0 + 0.5); }
        """;

    [Test]
    public void AnEngineModulesListRunsBeforeTheFrame() => FrameProbe.Play(SpineBackend.CompileFrames([("game.xs", Game), ("keys.xs", Keys)]), world =>
    {
        world.Run(1);
        world.World.Bridge.WriteInbox(new InboxId<SpinePressRow>("inputPresses"), 2)[0] = new SpinePressRow(4, 0.25f);
        world.World.Bridge.WriteInbox(new InboxId<SpinePressRow>("inputPresses"), 2)[1] = new SpinePressRow(44, 0.5f);
        Assert.That(world.Run()[..4], Is.EqualTo(new uint[] { 2, 2, 48, 19750 + 19500 }));
    });

    private const string Arriving = """
        struct Row { uint lane; uint time; };
        inbox Row rows[4];
        component Lane { uint index; }
        component Time { uint at; }
        prefab Note { Lane; Time; }
        singleton Probe { uint notes; uint lanes; uint times; uint sent; }
        void Frame(Probe p) { if (rows.count > 0u) Make(); Clear(); Count(); }
        [Threads(rows.count)] void Make(uint i) { cmd.Spawn(Note, Lane(rows[i].lane), Time(rows[i].time)); }
        void Clear(Probe p) { p.sent = rows.count; p.notes = 0u; p.lanes = 0u; p.times = 0u; }
        void Count(Note n, Probe p) { p.notes++; p.lanes += n.index; p.times += n.at; }
        """;

    [Test]
    public void RowsThatArriveSpawnEntitiesOnce() => FrameProbe.Play(SpineBackend.CompileFrames([("rows.xs", Arriving)]), world =>
    {
        world.Run(1);
        // Far more than the inbox says it holds: it grows to what is sent.
        Span<(uint Lane, uint Time)> rows = world.World.Bridge.WriteInbox(new InboxId<(uint, uint)>("rows"), 3000);
        for (int i = 0; i < rows.Length; i++)
            rows[i] = ((uint)i % 4, (uint)i);
        Assert.That(world.Run(), Is.EqualTo(new uint[] { 3000, 4500, 3000 * 2999 / 2, 3000 }));
        Assert.That(world.Run(3), Is.EqualTo(new uint[] { 3000, 4500, 3000 * 2999 / 2, 0 }));
    });
}
