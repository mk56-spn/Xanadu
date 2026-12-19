using System;
using System.Linq;
using System.Runtime.InteropServices;
using MoonWorks.Graphics;
using NUnit.Framework;
using Xanadu.Slang.Spine;
using Xanadu.Spine;
using XSlang.Frames;

namespace Xanadu.Slang.Tests;

/// <summary>
/// Commands, prefabs and singletons' first values on the GPU (Docs/xslang/frame-lists.md §9 step 4): what a call records
/// is there for the next call, an entity is made of its prefab's parts and the call's own, and a singleton starts (and
/// starts again) at its first values.
/// </summary>
[TestFixture, NonParallelizable]
public sealed class FrameCommandGpuTests
{
    [SetUp]
    public void UseTheLibrary() => SpineBackend.LibraryPath = ShippedLibrary.Path;

    private const string Source = """
        component Lane { uint index; }
        component NoteTime { uint time; }
        component Health { uint hp; }
        tag Frozen;
        relation Buff by key { uint key; uint left; }
        event Hit { Entity target; uint damage; }
        prefab Sprite { Lane(7u); }
        prefab Note : Sprite { NoteTime(5u); Frozen; }
        singleton Score { uint combo = 3u; uint table[3] = { 4u, 5u, 6u }; uint bare; }
        singleton Probe {
            uint sprites; uint notes; uint lanes; uint times; uint frozen; uint damage; uint others;
            uint hurt; uint buffs; uint gone; uint children; uint first; uint again; uint table; uint gated; uint deaths;
        }

        void Start() { See(); Break(); }
        void Frame(Probe p)
        {
            if (p.notes == 0u) { Make(); CountSprites(); CountNotes(); CountOthers(); Change(); Tell(); Buffs(); Parents(); Clear(); Gone(); Deaths(); }
            Again();
            if (p.gated == 1u) Make();
        }

        void See(Score s, Probe p) { p.first = s.combo; p.table = s.table[0] * 100u + s.table[1] * 10u + s.table[2] + s.bare; }
        void Break(Score s) { s.combo = 9u; s.bare = 9u; }
        void Again(Score s, Probe p) { if (s.bare == 9u) { s = Score {}; p.again = s.combo + s.bare; } }

        [Threads(100)] void Make(uint i)
        {
            Entity parent = cmd.Spawn(Note, Lane(i));
            Entity child;
            child = cmd.Spawn(Sprite);
            cmd.AddChild(parent, child);
            cmd.Spawn(Health(i + 1u),
                Frozen);
        }
        void CountSprites(Sprite s, Probe p) { p.sprites++; }
        void CountNotes(Note n, Probe p) { p.notes++; p.lanes += n.index; p.times += n.time; }
        void CountOthers(in Health h, Frozen, !Note, Probe p) { p.others++; p.hurt += h.hp; }

        void Change(Entity e, Note n, Probe p)
        {
            if (n.index < 10u) cmd.Emit(Hit(e, n.time + 1u)); else cmd.Remove(e, Frozen);
            if (n.index == 0u) cmd.Add(e, Buff(1u, p.frozen++ + 20u), Buff(2u, 30u), Health(1u));
        }
        void Tell(Hit h, Probe p) { p.damage += h.damage; }
        void Buffs(ref Buff b, Probe p) { p.buffs += b.left; }
        void Parents(Entity e, Note, Frozen, Probe p) { p.children += childCount(e); }
        void Clear(Entity e, Note, Frozen) { cmd.Delete(e); }
        void Gone(Entity e, Note, Probe p) { p.gone++; }
        void Deaths(Deleted d, Probe p) { p.deaths++; }
        """;

    private enum Field { Sprites, Notes, Lanes, Times, Frozen, Damage, Others, Hurt, Buffs, Gone, Children, First, Again, Table, Gated, Deaths }

    [Test]
    public void WhatACallRecordsIsThereForTheNext()
    {
        uint[] probe = Run(SpineBackend.CompileFrames([("commands.xs", Source)]), frames: 3);
        uint At(Field f) => probe[(int)f];

        Assert.That((At(Field.First), At(Field.Table)), Is.EqualTo((3u, 456u)), "first values are there before Start");
        Assert.That(At(Field.Again), Is.EqualTo(3u), "Score {} is its first values again");
        Assert.That(At(Field.Sprites), Is.EqualTo(200u), "a Note is a Sprite too");
        Assert.That(At(Field.Notes), Is.EqualTo(100u));
        Assert.That(At(Field.Lanes), Is.EqualTo(4950u), "what the spawn gives replaces the prefab's");
        Assert.That(At(Field.Times), Is.EqualTo(500u), "what it doesn't is the prefab's");
        Assert.That((At(Field.Others), At(Field.Hurt)), Is.EqualTo((100u, 5050u)), "an entity made from no prefab");
        Assert.That(At(Field.Damage), Is.EqualTo(60u));
        Assert.That(At(Field.Buffs), Is.EqualTo(50u));
        Assert.That(At(Field.Children), Is.EqualTo(10u));
        Assert.That(At(Field.Gone), Is.EqualTo(90u), "the ten still Frozen were deleted");
        Assert.That(At(Field.Deaths), Is.EqualTo(10u), "each raised Deleted");
    }

    private static uint[] Run(SpinePlan plan, int frames)
    {
        uint[] probe = [];
        string name = FrameCompiler.SingletonBuffer("Probe");
        GpuSpine.Require().Run(device =>
        {
            using Texture target = Texture.Create2D(device, "spine:frames-test-target", 16, 16, TextureFormat.R8G8B8A8Unorm,
                TextureUsageFlags.ColorTarget | TextureUsageFlags.Sampler);
            using ISpineWorld world = SpineWorlds.Create(device);
            world.Load(plan);
            byte[]? bytes = null;
            for (long run = 0; run < frames; run++)
            {
                if (run == frames - 1)
                    world.Bridge.RequestBuffer(name);
                CommandBuffer commands = device.AcquireCommandBuffer();
                world.RunFrame(commands, target, run, run - 1, new SpineClock((uint)run, run / 240f, 1f / 240f, 0f));
                device.WaitForFence(device.SubmitAndAcquireFence(commands));
                world.Listen(run);
                bytes ??= world.Bridge.TakeBuffer(name);
            }
            Assert.That(bytes, Is.Not.Null, "the probe came back");
            probe = MemoryMarshal.Cast<byte, uint>(bytes).ToArray();
            return 0;
        });
        return probe;
    }
}
