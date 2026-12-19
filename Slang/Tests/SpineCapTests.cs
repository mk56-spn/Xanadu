using System;
using NUnit.Framework;
using MoonWorks.Graphics;
using Xanadu.Spine;
using Xanadu.Slang.Spine;

namespace Xanadu.Slang.Tests;

/// <summary>
/// The world's caps trip loudly on the GPU (Docs/xslang/spine.md §10.6): minimal inline XSlang snippets overflow
/// the entity tree's cycle and depth, the index's entry count and a relation's commands and rows, and the world's
/// readback raises <see cref="SpineWorldFullException"/> naming what ran out.
/// </summary>
[TestFixture, NonParallelizable]
public sealed class SpineCapTests
{
    private const string RelationSource = """
        relation Buff[64] by kind { uint kind; float left; }
        system setup once {
            list uint made[1];
            if (made[0] != 0u) return;
            let e = spawn;
            made[0] = e.id + 1u;
        }
        """;

    [SetUp]
    public void UseTheLibrary() => SpineBackend.LibraryPath = ShippedLibrary.Path;

    [Test]
    public void TreeCycleThrowsNamingTheEntity() => AssertFault("""
        component Box { float x; }
        system setup once {
            list uint made[1];
            if (made[0] != 0u) return;
            let a = spawn;
            add Box(x: 1.0) to a;
            made[0] = a.id + 1u;
        }
        system self after setup each i < 1 {
            list uint done[1];
            if (done[0] != 0u) return;
            Entity a = { setup.made[0] - 1u, 1u };
            add child a to a;
            done[0] = 1u;
        }
        """, "SPINE WORLD:", "cycle in the entity tree");

    [Test]
    public void TreeDepthThrowsNamingTheEntity() => AssertFault("""
        component Box { float x; }
        system grow_ids once {
            list uint made[1];
            list uint ids[1030];
            if (made[0] != 0u) return;
            for (uint i = 0u; i < 1026u; i++) { let e = spawn; ids[i] = e.id; }
            made[0] = 1u;
        }
        system chain after grow_ids once {
            list uint done[1];
            if (done[0] != 0u) return;
            for (uint i = 0u; i < 1025u; i++) { uint par = grow_ids.ids[i]; uint child = grow_ids.ids[i + 1u]; add child child to par; }
            done[0] = 1u;
        }
        """, "SPINE WORLD FULL: entity tree depth", "1024");

    [Test]
    public void IndexOverflowThrowsNamingTheIndex() => AssertFault("""
        indexed component Team { uint team; }
        system mass each i < 17000 {
            let e = spawn;
            add Team(team: 1u) to e;
        }
        system read each i < 1 {
            list uint out[1];
            out[0] = indexCount<Team>(1u);
        }
        """, "SPINE WORLD FULL: index Team was asked for 17000 entries", "holds 16384");

    [Test]
    public void RelationCommandOverflowThrowsNamingTheRelation() => AssertFault(RelationSource + """
        system fill after setup each i < 65 {
            Entity e = { setup.made[0] - 1u, 1u };
            add Buff(kind: i, left: 1.0) to e;
        }
        """, "SPINE WORLD FULL: one step recorded 65 adds and removes of relation Buff", "a playback takes 64");

    [Test]
    public void RelationRowOverflowThrowsNamingTheRelation() => AssertFault(RelationSource + """
        system fill after setup each i < 50 {
            Entity e = { setup.made[0] - 1u, 1u };
            add Buff(kind: frameIndex * 50u + i, left: 1.0) to e;
        }
        """, "SPINE WORLD FULL: relation Buff needed 100 rows", "it holds 64");

    /// <summary>Runs the snippet's plan on the hidden device until the world's readback stops it, asserting the fault message.</summary>
    private static void AssertFault(string source, params string[] messages)
    {
        SpinePlan plan = SpineBackend.Compile([("cap.xs", source)]);
        Exception? fault = GpuSpine.Require().Run(device => Run(device, plan));
        Assert.That(fault, Is.InstanceOf<SpineWorldFullException>());
        foreach (string message in messages)
            Assert.That(fault!.Message, Does.Contain(message));
    }

    private static Exception? Run(GraphicsDevice device, SpinePlan plan)
    {
        using ISpineWorld world = SpineWorlds.Create(device);
        world.Load(plan);
        using Texture target = Texture.Create2D(device, "spine:cap-target", 64, 64, TextureFormat.R8G8B8A8Unorm,
            TextureUsageFlags.ColorTarget | TextureUsageFlags.Sampler);
        long run = 0;
        try
        {
            for (int frame = 0; frame < 16; frame++)
            {
                CommandBuffer commands = device.AcquireCommandBuffer();
                world.RunFrame(commands, target, run, run - 1, new SpineClock((uint)frame, frame * 0.016f, 0.016f, 0f));
                Fence fence = device.SubmitAndAcquireFence(commands);
                device.WaitForFence(fence);
                run++;
            }
        }
        catch (Exception error)
        {
            return error;
        }
        return null;
    }
}
