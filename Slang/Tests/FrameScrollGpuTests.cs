using System.Numerics;
using System.Runtime.InteropServices;
using MoonWorks.Graphics;
using NUnit.Framework;
using Xanadu.GpuBridge;
using Xanadu.Slang.Spine;
using Xanadu.Spine;
using XSlang.Frames;

namespace Xanadu.Slang.Tests;

/// <summary>What the wheel and the page keys scroll in <c>ui.ui2d</c>: a horizontal strip inside a vertical list.</summary>
[TestFixture]
public sealed class FrameScrollGpuTests
{
    private const int LeftShift = 225, PageUp = 75, End = 77, PageDown = 78;

    private const string World = """
        module test.scroll;
        using ui.ui2d as ui;

        singleton Outer : ui.Column { ui.Scroll; ui.Box(float2(200, 100), 0); ui.Stack(ui.Vertical, 0); }
        singleton Strip : ui.Row { ui.Scroll; ui.Box(float2(200, 60), 0); ui.Stack(ui.Horizontal, 0); }
        prefab Tall : ui.Widget { ui.Box(float2(100, 1000), 0); }
        prefab Wide : ui.Widget { ui.Box(float2(1000, 60), 0); }
        singleton Probe { float down; float across; float downMax; float acrossMax; }

        void Start() { Build(); }
        void Build() { cmd.AddChild(Outer, Strip); cmd.SpawnChild(Strip, Wide); cmd.SpawnChild(Outer, Tall); }

        void Frame() { ui.HandleInput(); ui.Layout(); Report(); }

        void Report()
        {
            ui.Scroll o = get<ui.Scroll>(Outer), s = get<ui.Scroll>(Strip);
            Probe.down = o.offset; Probe.across = s.offset; Probe.downMax = o.maxOffset; Probe.acrossMax = s.maxOffset;
        }
        """;

    [TearDown]
    public void RestoreLibrary() => SpineBackend.LibraryPath = ShippedLibrary.Path;

    [Test]
    public void ShiftScrollsAcrossAndPageKeysScrollWhatThePointerIsOver()
    {
        SpinePlan plan = SpineBackend.CompileFrames(SpineModules.ResolveImports([("test/scroll.xs", World)], System.IO.Path.Combine(ShippedLibrary.Path, "../Spine")));
        GpuSpine.Require().Run(plan, device =>
        {
            using var target = Texture.Create2D(device, "spine:scroll-test", 512, 320, TextureFormat.R8G8B8A8Unorm,
                TextureUsageFlags.ColorTarget | TextureUsageFlags.Sampler);
            using ISpineWorld world = SpineWorlds.Create(device);
            world.Load(plan);
            string probe = FrameCompiler.SingletonBuffer("Probe");
            long run = 0;
            float[] Step(float y, int wheel = 0, params int[] keys)
            {
                var held = new uint[8];
                foreach (int key in keys)
                    held[key / 32] |= 1u << (key % 32);
                world.Bridge.RequestBuffer(probe);
                SpineInput.Send(world.Bridge, new SpineInputFrame(held, new SpinePointerRow(new Vector2(20, y), 0, wheel), [], [], [], default, []));
                CommandBuffer commands = device.AcquireCommandBuffer();
                world.RunFrame(commands, target, run, run - 1, new SpineClock((uint)run, run / 240f, 1f / 240f, 0f));
                device.WaitForFence(device.SubmitAndAcquireFence(commands));
                world.Listen(run++);
                return MemoryMarshal.Cast<byte, float>(world.Bridge.TakeBuffer(probe)!).ToArray();
            }

            for (int i = 0; i < 3; i++)
                Step(80);
            float[] before = Step(80);
            Assert.That((before[2] > 500, before[3] > 500), Is.EqualTo((true, true)), "both have more than they show");

            Assert.That(Step(80, -1)[..2], Is.EqualTo(new[] { 48f, 0f }), "the wheel over the list");
            Assert.That(Step(5, -1, LeftShift)[..2], Is.EqualTo(new[] { 48f, 48f }), "Shift over the strip");
            Assert.That(Step(90, -1, LeftShift)[..2], Is.EqualTo(new[] { 48f, 48f }), "Shift where nothing goes across");
            Assert.That(Step(90, 0, PageDown)[0], Is.EqualTo(138f).Within(0.01f));
            Assert.That(Step(90)[0], Is.EqualTo(138f).Within(0.01f));
            Assert.That(Step(90, 0, PageUp)[0], Is.EqualTo(48f).Within(0.01f));
            float[] end = Step(90, 0, End);
            Assert.That(end[0], Is.EqualTo(end[2]));
            return true;
        });
    }
}
