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

/// <summary>Exercises <c>ui.table</c> on the GPU: typed columns, paging, hex toggle, scrolling and row clicks.</summary>
[TestFixture]
public sealed class FrameTableGpuTests
{
    [StructLayout(LayoutKind.Sequential)]
    private struct TableColumnRow
    {
        public uint N0, N1, N2, N3;
        public uint N4, N5, N6, N7;
        public uint Kind;
        public uint Lanes;
        public uint Word;
        public float Width;

        public static TableColumnRow Of(string name, uint kind, uint lanes, uint word, float width)
        {
            Span<byte> bytes = stackalloc byte[32];
            for (int i = 0; i < Math.Min(name.Length, 32); i++) bytes[i] = (byte)name[i];
            ReadOnlySpan<uint> w = MemoryMarshal.Cast<byte, uint>(bytes);
            return new TableColumnRow
            {
                N0 = w[0], N1 = w[1], N2 = w[2], N3 = w[3],
                N4 = w[4], N5 = w[5], N6 = w[6], N7 = w[7],
                Kind = kind, Lanes = lanes, Word = word, Width = width,
            };
        }
    }

    private const uint KindUint = 0u, KindInt = 1u, KindFloat = 2u, KindBool = 3u, KindEntity = 4u;

    private static string FramesRoot()
    {
        DirectoryInfo? dir = new(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "Assets/Shaders/Spine")))
            dir = dir.Parent;
        Assert.That(dir, Is.Not.Null, "found Assets/Shaders/Spine");
        return Path.Combine(dir!.FullName, "Assets/Shaders/Spine");
    }

    private const string HostWorld = """
        module test.table_host;
        using engine.input;
        using ui.ui2d as ui;
        using ui.table as table;

        singleton Window : ui.Column { ui.Box(float2(500, 260), 0); ui.Stack(ui.Vertical, 0, ui.Stretch); }
        singleton State { Entity tbl; uint loaded; uint scrollAsk; }
        singleton Probe { uint total; uint fits; uint top; uint visCols; uint selectCount; uint selectedRow; uint selectedEntity; uint leftCol; }

        inbox table.TableColumn inCols[8];
        inbox uint inWords[128];
        inbox uint4 inControl[1];

        void Start() { State.tbl = table.addTable(Window, 20, 12); }

        void Frame()
        {
            ui.HandleInput();
            if (State.loaded == 0 && inCols.count > 0) { CopyData(); MarkLoaded(); }
            ApplyControl();
            table.HandleInput();
            HearSelect();
            table.Update();
            ui.Layout();
            Report();
        }

        [Threads(128)]
        void CopyData(uint i)
        {
            if (i < inCols.count) table.setColumn(i, inCols[i]);
            if (i < inWords.count) table.setWord(i, inWords[i]);
        }

        void MarkLoaded()
        {
            State.loaded = 1;
            table.setData(State.tbl, inCols.count, 5, 20, 0, 100, false);
        }

        void ApplyControl()
        {
            if (inControl.count == 0 || inControl[0].x == State.scrollAsk) return;
            State.scrollAsk = inControl[0].x;
            table.scrollTo(State.tbl, inControl[0].y);
            table.scrollAcross(State.tbl, inControl[0].z);
            at<table.TableView>(State.tbl)->hex = inControl[0].w;
        }

        void HearSelect(table.TableSelect s)
        {
            if (s.table != State.tbl) return;
            Probe.selectCount++;
            Probe.selectedRow = s.row;
            Probe.selectedEntity = s.entityId;
        }

        void Report()
        {
            table.TableView t = get<table.TableView>(State.tbl);
            Probe.total = t.total;
            Probe.fits = t.fits;
            Probe.top = t.top;
            Probe.visCols = t.visCols;
            Probe.leftCol = t.leftCol;
        }
        """;

    [TearDown]
    public void RestoreLibrary() => SpineBackend.LibraryPath = ShippedLibrary.Path;

    [Test]
    public void TableBindsTypedColumnsScrollsAndEmitsSelect()
    {
        SpinePlan plan = SpineBackend.CompileFrames(SpineModules.ResolveImports([("test/table_host.xs", HostWorld)], FramesRoot()));
        GpuSpine.Require().Run(plan, device =>
        {
            using var target = Texture.Create2D(device, "spine:table-test", 512, 320, TextureFormat.R8G8B8A8Unorm,
                TextureUsageFlags.ColorTarget | TextureUsageFlags.Sampler);
            using ISpineWorld world = SpineWorlds.Create(device);
            world.Load(plan);

            var colsInbox = new InboxId<TableColumnRow>("inCols");
            var wordsInbox = new InboxId<uint>("inWords");
            var ctrlInbox = new InboxId<(uint Ask, uint Row, uint Left, uint Hex)>("inControl");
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

            Span<TableColumnRow> cols = world.Bridge.WriteInbox(colsInbox, 5);
            cols[0] = TableColumnRow.Of("row", KindUint, 1, 0, 60);
            cols[1] = TableColumnRow.Of("ent", KindEntity, 1, 1, 80);
            cols[2] = TableColumnRow.Of("val", KindFloat, 1, 2, 90);
            cols[3] = TableColumnRow.Of("delta", KindInt, 1, 3, 80);
            cols[4] = TableColumnRow.Of("flag", KindBool, 1, 4, 70);

            Span<uint> words = world.Bridge.WriteInbox(wordsInbox, 100);
            for (int r = 0; r < 20; r++)
            {
                words[r * 5 + 0] = (uint)r;
                words[r * 5 + 1] = (uint)(500 + r);
                words[r * 5 + 2] = BitConverter.SingleToUInt32Bits(r * 0.5f);
                words[r * 5 + 3] = unchecked((uint)(r - 10));
                words[r * 5 + 4] = (uint)(r & 1);
            }

            Step(); // load and initial layout
            uint[] p1 = Step();
            Assert.That(p1[0], Is.EqualTo(100u), "total rows");
            Assert.That(p1[1], Is.GreaterThan(0u), "visible rows");
            Assert.That(p1[3], Is.EqualTo(5u), "all 5 columns visible");

            // Click row 2: header 22 + 2*20 + 10 = y 52 + 10 = 72? Padding 0, header minSize (0, 22) -> y=22 + row 2 (y=62..82) -> 72.
            Step(x: 100, y: 72, held: 1);
            uint[] pClick = Step(x: 100, y: 72, held: 0);
            Assert.That(pClick[4], Is.EqualTo(1u), "TableSelect emitted");
            Assert.That(pClick[5], Is.EqualTo(2u), "row 2 selected");
            Assert.That(pClick[6], Is.EqualTo(502u), "entity id 502 extracted");

            // Scroll to row 40, skip 2 columns after column 0, turn on hex.
            world.Bridge.WriteInbox(ctrlInbox, 1)[0] = (1u, 40u, 2u, 1u);
            Step();
            uint[] pScrolled = Step();
            Assert.That(pScrolled[2], Is.EqualTo(40u), "scrolled to row 40");
            Assert.That(pScrolled[7], Is.EqualTo(2u), "leftCol = 2");
            Assert.That(pScrolled[3], Is.EqualTo(3u), "pinned col 0 + cols 3 and 4 visible");
            return 0;
        });
    }
}
