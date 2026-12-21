using System;
using NUnit.Framework;
using MoonWorks.Graphics;
using Xanadu.Spine;
using Xanadu.Slang.Spine;

namespace Xanadu.Slang.Tests;

/// <summary>
/// The world's faults are loud (Docs/xslang/spine.md §10.6): minimal inline XSlang snippets make the entity tree a
/// cycle, or too deep, and the world's readback raises <see cref="SpineWorldFullException"/> naming what ran out.
/// </summary>
[TestFixture, NonParallelizable]
public sealed class SpineCapTests
{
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
