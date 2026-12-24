using System;
using System.IO;
using System.Numerics;
using System.Runtime.InteropServices;
using MoonWorks.Graphics;
using NUnit.Framework;
using Xanadu.GpuBridge;
using Xanadu.Slang.Spine;
using Xanadu.Spine;
using XSlang.Frames;

namespace Xanadu.Slang.Tests;

/// <summary>Exercises <c>ui.lines</c> on the GPU: line binding, head/words/swatch, spacers and click events.</summary>
[TestFixture]
public sealed class FrameLinesGpuTests
{
    [StructLayout(LayoutKind.Sequential)]
    private struct LineRow
    {
        public uint H0, H1, H2, H3, H4, H5, H6, H7;
        public uint W0, W1, W2, W3, W4, W5, W6, W7;
        public uint W8, W9, W10, W11, W12, W13, W14, W15;
        public uint W16, W17, W18, W19, W20, W21, W22, W23;
        public uint W24, W25, W26, W27, W28, W29, W30, W31;
        public uint Key;
        public uint Flags;
        public uint Colour;
        public uint Swatch;

        public static LineRow Of(string head, string words, uint key, uint flags, uint colour = 0, uint swatch = 0)
        {
            Span<byte> hBytes = stackalloc byte[32];
            for (int i = 0; i < Math.Min(head.Length, 32); i++) hBytes[i] = (byte)head[i];
            ReadOnlySpan<uint> h = MemoryMarshal.Cast<byte, uint>(hBytes);

            Span<byte> wBytes = stackalloc byte[128];
            for (int i = 0; i < Math.Min(words.Length, 128); i++) wBytes[i] = (byte)words[i];
            ReadOnlySpan<uint> w = MemoryMarshal.Cast<byte, uint>(wBytes);

            return new LineRow
            {
                H0 = h[0], H1 = h[1], H2 = h[2], H3 = h[3], H4 = h[4], H5 = h[5], H6 = h[6], H7 = h[7],
                W0 = w[0], W1 = w[1], W2 = w[2], W3 = w[3], W4 = w[4], W5 = w[5], W6 = w[6], W7 = w[7],
                W8 = w[8], W9 = w[9], W10 = w[10], W11 = w[11], W12 = w[12], W13 = w[13], W14 = w[14], W15 = w[15],
                W16 = w[16], W17 = w[17], W18 = w[18], W19 = w[19], W20 = w[20], W21 = w[21], W22 = w[22], W23 = w[23],
                W24 = w[24], W25 = w[25], W26 = w[26], W27 = w[27], W28 = w[28], W29 = w[29], W30 = w[30], W31 = w[31],
                Key = key, Flags = flags, Colour = colour, Swatch = swatch,
            };
        }
    }

    private const uint LineLit = 1u, LineClicks = 2u;

    private static string FramesRoot()
    {
        DirectoryInfo? dir = new(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "Assets/Shaders/Spine")))
            dir = dir.Parent;
        Assert.That(dir, Is.Not.Null, "found Assets/Shaders/Spine");
        return Path.Combine(dir!.FullName, "Assets/Shaders/Spine");
    }

    private const string HostWorld = """
        module test.lines_host;
        using engine.input;
        using ui.ui2d as ui;
        using ui.lines as lines;

        singleton Window : ui.Column { ui.Box(float2(400, 240), 0); ui.Stack(ui.Vertical, 0, ui.Stretch); }
        singleton State { Entity list; uint loaded; }
        singleton Probe { uint count; uint visible; uint chosenCount; uint chosenKey; uint chosenLine; uint chosenButtons; uint firstRowOrder; }

        inbox lines.Line inputLines[64];

        void Start() { State.list = lines.addLines(Window, 0, 120, 22, 13); }

        void Frame()
        {
            ui.HandleInput();
            if (State.loaded == 0 && inputLines.count > 0) { CopyLines(); MarkLoaded(); }
            lines.HandleInput();
            HearChosen();
            lines.Update();
            ui.Layout();
            Report();
        }

        [Threads(64)]
        void CopyLines(uint i) { if (i < inputLines.count) lines.setLine(0, i, inputLines[i]); }
        void MarkLoaded() { State.loaded = 1; lines.setCount(State.list, inputLines.count); }

        void HearChosen(lines.LineChosen c)
        {
            if (c.lines != State.list) return;
            Probe.chosenCount++;
            Probe.chosenKey = c.key;
            Probe.chosenLine = c.line;
            Probe.chosenButtons = c.buttons;
        }

        void Report()
        {
            lines.LinesView v = get<lines.LinesView>(State.list);
            Probe.count = v.count;
            Probe.visible = v.visible;
            Probe.firstRowOrder = get<ui.Box>(childAt(State.list, 1)).order;
        }
        """;

    [TearDown]
    public void RestoreLibrary() => SpineBackend.LibraryPath = ShippedLibrary.Path;

    [Test]
    public void LinesBindRowsAndEmitClicksOnlyForClickableLines()
    {
        SpinePlan plan = SpineBackend.CompileFrames(SpineModules.ResolveImports([("test/lines_host.xs", HostWorld)], FramesRoot()));
        GpuSpine.Require().Run(plan, device =>
        {
            using var target = Texture.Create2D(device, "spine:lines-test", 512, 384, TextureFormat.R8G8B8A8Unorm,
                TextureUsageFlags.ColorTarget | TextureUsageFlags.Sampler);
            using ISpineWorld world = SpineWorlds.Create(device);
            world.Load(plan);

            var linesInbox = new InboxId<LineRow>("inputLines");
            string probeName = FrameCompiler.SingletonBuffer("Probe");

            long run = 0;
            uint[] Step(float x = 0, float y = 0, uint held = 0)
            {
                world.Bridge.RequestBuffer(probeName);
                SpineInput.Send(world.Bridge, new SpineInputFrame(new uint[8], new SpinePointerRow(new Vector2(x, y), held, 0), [], [], [], default, []));
                CommandBuffer commands = device.AcquireCommandBuffer();
                world.RunFrame(commands, target, run, run - 1, new SpineClock((uint)run, run / 240f, 1f / 240f, 0f));
                device.WaitForFence(device.SubmitAndAcquireFence(commands));
                world.Listen(run++);
                return MemoryMarshal.Cast<byte, uint>(world.Bridge.TakeBuffer(probeName)!).ToArray();
            }

            Span<LineRow> rows = world.Bridge.WriteInbox(linesInbox, 20);
            for (int i = 0; i < 20; i++)
            {
                uint flags = i == 0 ? (LineLit | LineClicks) : i == 1 ? 0u : LineClicks;
                rows[i] = LineRow.Of($"pass {i}", $"cost {i} ms", (uint)(1000 + i), flags, 0, i == 0 ? 0xFF44AAFFu : 0u);
            }

            // Frame 0: load lines and lay out.
            uint[] p0 = Step();
            Assert.That(p0[0], Is.EqualTo(20u), "count set");
            // Frame 1: rows bound and visible.
            uint[] p1 = Step();
            Assert.That(p1[1], Is.GreaterThan(0u), "visible row slots computed");
            Assert.That(p1[6], Is.GreaterThan(0u), "first row widget laid out and visible");

            // Click row 0 (clickable, key 1000): padding 4 + half of 22 = y 15.
            Step(x: 60, y: 15, held: 1);
            uint[] pClick0 = Step(x: 60, y: 15, held: 0);
            Assert.That(pClick0[2], Is.EqualTo(1u), "clickable row emitted LineChosen");
            Assert.That(pClick0[3], Is.EqualTo(1000u), "key 1000");
            Assert.That(pClick0[4], Is.EqualTo(0u), "line 0");
            Assert.That(pClick0[5], Is.EqualTo(1u), "left button");

            // Click row 1 (not clickable): y = 4 + 22 + 11 = 37.
            Step(x: 60, y: 37, held: 1);
            uint[] pClick1 = Step(x: 60, y: 37, held: 0);
            Assert.That(pClick1[2], Is.EqualTo(1u), "non-clickable row did not emit LineChosen");

            // Click row 2 (clickable, key 1002): y = 4 + 44 + 11 = 59.
            Step(x: 60, y: 59, held: 1);
            uint[] pClick2 = Step(x: 60, y: 59, held: 0);
            Assert.That(pClick2[2], Is.EqualTo(2u), "row 2 emitted LineChosen");
            Assert.That(pClick2[3], Is.EqualTo(1002u), "key 1002");
            Assert.That(pClick2[4], Is.EqualTo(2u), "line 2");
            return 0;
        });
    }
}
