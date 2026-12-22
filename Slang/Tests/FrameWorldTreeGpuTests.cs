using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using MoonWorks.Graphics;
using NUnit.Framework;
using Xanadu.GpuBridge;
using Xanadu.Slang.Spine;
using Xanadu.Spine;
using XSlang.Frames;

namespace Xanadu.Slang.Tests;

/// <summary>Exercises <c>ui.tree</c> paging on the GPU: pages, open keys, folds, Current persistence across pages, seekPlace and topRow.</summary>
[TestFixture]
public sealed class FrameWorldTreeGpuTests
{
    [StructLayout(LayoutKind.Sequential)]
    private struct TreeItemRow
    {
        public uint N0, N1, N2, N3;
        public uint N4, N5, N6, N7;
        public uint N8, N9, N10, N11;
        public uint Parent;
        public uint Key;
        public uint Flags;
        public uint Colour;

        public static TreeItemRow Of(string name, uint parent, uint key, uint flags)
        {
            Span<byte> bytes = stackalloc byte[48];
            int len = Math.Min(name.Length, 48);
            for (int i = 0; i < len; i++) bytes[i] = (byte)name[i];
            ReadOnlySpan<uint> w = MemoryMarshal.Cast<byte, uint>(bytes);
            return new TreeItemRow
            {
                N0 = w[0], N1 = w[1], N2 = w[2], N3 = w[3],
                N4 = w[4], N5 = w[5], N6 = w[6], N7 = w[7],
                N8 = w[8], N9 = w[9], N10 = w[10], N11 = w[11],
                Parent = parent, Key = key, Flags = flags, Colour = 0,
            };
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct Uint4(uint X, uint Y, uint Z, uint W);

    private const uint NoItem = 0xFFFFFFFFu;
    private const uint Branch = 1u, Current = 4u, Pickable = 8u, Dimmed = 16u;
    private const int DepthShift = 16;

    private static string FramesRoot()
    {
        DirectoryInfo? dir = new(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "Assets/Shaders/Spine")))
            dir = dir.Parent;
        Assert.That(dir, Is.Not.Null, "found Assets/Shaders/Spine");
        return Path.Combine(dir!.FullName, "Assets/Shaders/Spine");
    }

    private const string HostWorld = """
        module test.paged_tree;
        using ui.ui2d as ui;
        using ui.field as fields;
        using ui.tree as tree;

        singleton Window : ui.Column { ui.Box(float2(400, 300), 4); ui.Stack(ui.Vertical, 0, ui.Stretch); }
        singleton State { Entity entities; uint sent; uint copy; uint gathers; }
        singleton Probe { uint sent; uint selected; uint top; uint total; uint fits; uint folds; uint openCount; uint open0; uint open1; }

        inbox tree.TreeItem pageRows[128];
        inbox uint pageOpens[16];
        inbox uint4 pageHead[2];
        pool Buffer gatheredOpens { type: uint, rows: 16 };

        void Start() { State.entities = tree.addTree(Window, 1); }

        void Frame()
        {
            ui.HandleInput();
            fields.HandleInput();
            TakeHeader();
            if (State.copy != 0) { CopyRows(); ApplyPage(); }
            tree.HandleInput();
            tree.Update();
            ui.Layout();
            CheckOpens();
            if (State.gathers != 0) Gather();
            Report();
        }

        void TakeHeader()
        {
            State.copy = 0;
            if (pageHead.count < 2 || pageHead[0].x + 1 == State.sent) return;
            State.sent = pageHead[0].x + 1;
            State.copy = 1;
        }

        [Threads(128)]
        void CopyRows(uint i) { if (i < pageRows.count) tree.setItem(1, i, pageRows[i]); }

        void ApplyPage()
        {
            uint4 h = pageHead[0], a = pageHead[1];
            tree.setPage(State.entities, h.y, a.x, a.y, a.z, a.w, h.z);
            for (uint i = 0; i < min(h.w, pageOpens.count); i++) tree.openKey(State.entities, pageOpens[i]);
        }

        void CheckOpens()
        {
            State.gathers = 0;
            uint f = tree.folds(State.entities);
            if (f != gatheredOpens[0]) { State.gathers = 1; gatheredOpens[0] = f; gatheredOpens[1] = 0; }
        }

        [Threads(8192)]
        void Gather(uint slot)
        {
            uint key = tree.openKeyAt(1, slot);
            if (key == 0) return;
            uint n;
            InterlockedAdd(gatheredOpens[1], 1, n);
            if (n < 14) gatheredOpens[2 + n] = key;
        }

        void Report()
        {
            Probe.sent = State.sent;
            Probe.selected = tree.selectedKey(State.entities);
            Probe.top = tree.topRow(State.entities);
            Probe.total = tree.totalRows(State.entities);
            Probe.fits = tree.visibleRows(State.entities);
            Probe.folds = tree.folds(State.entities);
            Probe.openCount = gatheredOpens[1];
            Probe.open0 = gatheredOpens[2];
            Probe.open1 = gatheredOpens[3];
        }
        """;

    [TearDown]
    public void RestoreLibrary() => SpineBackend.LibraryPath = ShippedLibrary.Path;

    [Test]
    public void PagedTreeTakesPagesOpensParentsAndKeepsSelectionAcrossPages()
    {
        SpinePlan plan = SpineBackend.CompileFrames(SpineModules.ResolveImports([("test/paged_tree.xs", HostWorld)], FramesRoot()));
        GpuSpine.Require().Run(plan, device =>
        {
            using var target = Texture.Create2D(device, "spine:paged-tree-test", 512, 384, TextureFormat.R8G8B8A8Unorm,
                TextureUsageFlags.ColorTarget | TextureUsageFlags.Sampler);
            using ISpineWorld world = SpineWorlds.Create(device);
            world.Load(plan);

            var rowsInbox = new InboxId<TreeItemRow>("pageRows");
            var openInbox = new InboxId<uint>("pageOpens");
            var headInbox = new InboxId<Uint4>("pageHead");
            string probeName = FrameCompiler.SingletonBuffer("Probe");

            long run = 0;
            uint[] Step()
            {
                world.Bridge.RequestBuffer(probeName);
                CommandBuffer commands = device.AcquireCommandBuffer();
                world.RunFrame(commands, target, run, run - 1, new SpineClock((uint)run, run / 240f, 1f / 240f, 0f));
                device.WaitForFence(device.SubmitAndAcquireFence(commands));
                world.Listen(run++);
                return MemoryMarshal.Cast<byte, uint>(world.Bridge.TakeBuffer(probeName)!).ToArray();
            }

            // Frame 0: empty before any page arrives.
            uint[] p0 = Step();
            Assert.That(p0[0], Is.EqualTo(0u), "no page yet");
            Assert.That(p0[3], Is.EqualTo(0u), "total is 0");

            // Frame 1: page 0 (rows 0..127 of 500), entity 103 marked Current (depth 1), parents {101, 202} opened.
            Span<TreeItemRow> rows = world.Bridge.WriteInbox(rowsInbox, 128);
            for (int i = 0; i < 128; i++)
            {
                uint key = (uint)(100 + i);
                uint flags = Pickable | (i == 1 ? Branch | Dimmed : 0u) | (i == 3 ? Current : 0u) | ((i == 3 ? 1u : 0u) << DepthShift);
                rows[i] = TreeItemRow.Of($"#{key - 1} Item", i == 3 ? 1u : NoItem, key, flags);
            }
            Span<uint> opens = world.Bridge.WriteInbox(openInbox, 2);
            opens[0] = 101u;
            opens[1] = 202u;
            Span<Uint4> head = world.Bridge.WriteInbox(headInbox, 2);
            head[0] = new Uint4(0u, 128u, 1u, 2u);     // page 0, count 128, paged mode 1, 2 opens
            head[1] = new Uint4(0u, 500u, 103u, 4u);   // first 0, total 500, seekKey 103, seekPlace 4
            uint[] p1 = Step();
            Assert.That(p1[0], Is.EqualTo(1u), "page 0 taken");
            Assert.That(p1[1], Is.EqualTo(103u), "Current entity selected");
            Assert.That(p1[3], Is.EqualTo(500u), "total rows reported from page");
            Assert.That(p1[4], Is.GreaterThan(0u), "viewport fits rows");
            Assert.That(p1[5], Is.EqualTo(2u), "folds bumped for 2 opened parents");
            Assert.That(p1[6], Is.EqualTo(2u), "2 open keys gathered");
            Assert.That(new[] { p1[7], p1[8] }.OrderBy(x => x).ToArray(), Is.EqualTo(new uint[] { 101u, 202u }));

            // Frame 2: page 2 (rows 256..383) with a new Current entity at place 300 (key 400); Follow scrolls near 300.
            Span<TreeItemRow> rows2 = world.Bridge.WriteInbox(rowsInbox, 128);
            for (int i = 0; i < 128; i++)
            {
                uint key = (uint)(356 + i);
                rows2[i] = TreeItemRow.Of($"#{key - 1} Item", NoItem, key, Pickable | (key == 400u ? Current : 0u));
            }
            world.Bridge.WriteInbox(openInbox, 0);
            Span<Uint4> head2 = world.Bridge.WriteInbox(headInbox, 2);
            head2[0] = new Uint4(1u, 128u, 2u, 0u);     // page 1, paged mode 2 (kept)
            head2[1] = new Uint4(256u, 500u, 400u, 301u);
            uint[] p2 = Step();
            Assert.That(p2[0], Is.EqualTo(2u), "page 1 taken");
            Assert.That(p2[1], Is.EqualTo(400u), "new Current entity selected");
            Assert.That(p2[2], Is.InRange(250u, 300u), "Follow scrolled viewport to include place 300");
            Assert.That(p2[5], Is.EqualTo(2u), "folds unchanged");

            // Frame 3: page 0 arrives with NO Current flag — selection stays 400.
            Span<TreeItemRow> rows3 = world.Bridge.WriteInbox(rowsInbox, 128);
            for (int i = 0; i < 128; i++)
                rows3[i] = TreeItemRow.Of($"#{99 + i} Item", NoItem, (uint)(100 + i), Pickable);
            world.Bridge.WriteInbox(openInbox, 0);
            Span<Uint4> head3 = world.Bridge.WriteInbox(headInbox, 2);
            head3[0] = new Uint4(2u, 128u, 1u, 0u);
            head3[1] = new Uint4(0u, 500u, 400u, 301u);
            uint[] p3 = Step();
            Assert.That(p3[0], Is.EqualTo(3u), "page 2 taken");
            Assert.That(p3[1], Is.EqualTo(400u), "selection preserved when Current absent from page");
            return 0;
        });
    }
}
