using System.Linq;
using NUnit.Framework;
using XSlang;
using XSlang.Compiler;
using Xanadu.Slang.Spine;

namespace Xanadu.Slang.Tests;

/// <summary>Compiler fixes from Docs/xslang/gaps.md §2: shared vector constants, groupshared hoisting, spawn into field, engine globals in conditions, unicode escapes.</summary>
[TestFixture]
[Parallelizable(ParallelScope.Self)]
public sealed class CompilerGapTests
{
    [SetUp]
    public void UseTheLibrary() => SpineBackend.LibraryPath = ShippedLibrary.Path;

    private static SpinePlan Compile(string game, params string[] others) =>
        SpineBackend.CompileFrames([("game.xs", game), .. others.Select((text, i) => ($"other{i}.xs", text))]);

    [Test]
    public void VectorConstantsCanShareADeclaration()
    {
        SpinePlan plan = Compile("""
            module game;
            const float3 Aqua = float3(0, 1, 1), Leaf = float3(0, 1, 0);
            outbox float3 report[2];
            void Frame() { Fill(); }
            void Fill() { report[0] = Aqua; report[1] = Leaf; }
            """);

        Assert.That(plan.Doll1Steps, Is.Not.Empty);
    }

    [Test]
    public void GroupSharedDoesNotClashWithFunctionOrConstantOfSameName()
    {
        SpinePlan plan = Compile("""
            module game;
            uint open(uint x) { return x + 1; }
            outbox uint report[4];
            void Frame() { Run(); }
            [Groups(1, 4)] void Run(uint g, uint i)
            {
                groupshared uint open[4];
                open[i] = i;
                GroupMemoryBarrierWithGroupSync();
                report[i] = open[i];
            }
            """);

        Assert.That(plan.Doll1Steps, Is.Not.Empty);
    }

    [Test]
    public void SpawnCanAssignStraightIntoSingletonFieldOrLocalField()
    {
        SpinePlan plan = Compile("""
            module game;
            component Pos { float2 xy; }
            singleton Holder { Entity root; Entity note; }
            void Frame() { Build(); }
            void Build()
            {
                Holder.root = cmd.Spawn(Pos(float2(0, 0)));
                Holder.note = cmd.SpawnChild(Holder.root, Pos(float2(1, 2)));
            }
            """);

        Assert.That(plan.Doll1Steps, Is.Not.Empty);
    }

    [Test]
    public void ConditionsCanReadEngineGlobals()
    {
        SpinePlan plan = Compile("""
            module game;
            outbox float report[4];
            void Frame()
            {
                if (frameIndex % 2 == 0 && time >= 0 && dt >= 0 && screenSize.x > 0)
                    Write();
            }
            void Write() { report[0] = time; }
            """);

        Assert.That(plan.Doll1Steps, Is.Not.Empty);
    }

    [Test]
    public void UnicodeEscapesWorkInStringAndCharLiterals()
    {
        SpinePlan plan = Compile("""
            module game;
            outbox uint report[4];
            void Frame() { Write(); }
            void Write()
            {
                Characters s = "hi\u{2026}\u0041";
                report[0] = s.count;
                report[1] = '\u{2026}';
                report[2] = '\u2026';
            }
            """);

        Assert.That(plan.Doll1Steps, Is.Not.Empty);
    }

    [Test]
    public void PoolListSupportsAddClearCountAndThreadsDispatch()
    {
        SpinePlan plan = Compile("""
            module game;
            const uint MaxItems = 64;
            pool List items { type: uint, rows: MaxItems };
            outbox uint report[MaxItems];
            void Frame()
            {
                Clear();
                Fill();
                if (items.count > 0)
                    Copy();
            }
            void Clear() { items.clear(); }
            [Threads(8)] void Fill(uint i) { items.add(i * 10); }
            [Threads(items.count)] void Copy(uint i) { report[i] = items[i]; }
            """);

        SpineBufferSlot list = plan.Buffers.Single(b => b.Name == "items");
        Assert.That(list.IsList, Is.True);
        Assert.That(list.CountBuffer, Is.Not.Null);
        Assert.That(plan.Buffers.Any(b => b.Name == list.CountBuffer && b.Hidden), Is.True);
    }

    [Test]
    public void DeliveryProvidesArrivedAndTypedFieldAccess()
    {
        SpinePlan plan = Compile("""
            module game;
            delivery Output { uint lines[64]; uint4 summary[4]; }
            pool List kept { type: uint, rows: 64 };
            outbox uint4 lastSummary[1];
            void Frame()
            {
                if (Output.arrived)
                {
                    TakeSummary();
                    CopyLines();
                }
            }
            void TakeSummary()
            {
                kept.setCount(Output.lines.count);
                if (Output.summary.count > 0)
                    lastSummary[0] = Output.summary[0];
            }
            [Threads(Output.lines.count)] void CopyLines(uint i)
            {
                kept[i] = Output.lines[i];
            }
            """);

        Assert.That(plan.Inboxes.Any(i => i.Name == "_spineDelivHead_Output"), Is.True);
        Assert.That(plan.Inboxes.Any(i => i.Name == "_spineDelivIn_Output_lines"), Is.True);
        Assert.That(plan.Outboxes.Any(o => o.Name == "_spineDelivAck_Output"), Is.True);
    }

    [Test]
    public void RequestAnswerSupportsSendPendingAnsweredAndFields()
    {
        SpinePlan plan = Compile("""
            module game;
            struct Song { uint keyLo; uint keyHi; };
            request OpenMap { Song map; } answer { uint found; float4 colours[9]; }
            outbox float4 got[9];
            void Frame()
            {
                Ask();
                if (OpenMap.answered)
                    TakeAnswer();
            }
            void Ask()
            {
                if (!OpenMap.pending)
                {
                    Song s = { 1, 2 };
                    OpenMap.send(s);
                }
            }
            [Threads(OpenMap.colours.count)] void TakeAnswer(uint i)
            {
                if (OpenMap.found != 0)
                    got[i] = OpenMap.colours[i];
            }
            """);

        Assert.That(plan.Outboxes.Any(o => o.Name == "_spineReqOut_OpenMap"), Is.True);
        Assert.That(plan.Outboxes.Any(o => o.Name == "_spineDelivAck_OpenMap"), Is.True);
        Assert.That(plan.Inboxes.Any(i => i.Name == "_spineDelivIn_OpenMap_found"), Is.True);
        Assert.That(plan.Inboxes.Any(i => i.Name == "_spineDelivIn_OpenMap_colours"), Is.True);
    }

    [Test]
    public void LibraryHelpersCompileFromUserModules()
    {
        string spineRoot = System.IO.Path.Combine(System.IO.Directory.GetParent(ShippedLibrary.Path)!.FullName, "Spine");
        string game = """
            module game;
            using engine.search as search;
            using engine.state as state;
            using engine.shapes2d as shapes;
            using engine.text as text;
            using engine.sound as sound;

            singleton Track { uint last; }
            inbox uint points[64];
            inbox uint4 packed[4];
            outbox float report[8];

            void Frame() { Run(); }
            void Run()
            {
                uint idx = search.firstWhere(8, (uint i) => i >= 5);
                bool diff = state.changed(Track.last, idx);
                float d = shapes.distanceToSegment(float2(1, 1), float2(0, 0), float2(2, 0));
                float r = shapes.random(float2(d, shapes.designScale()));
                float4 c = shapes.blendOver(float4(1, 0, 0, 0.5), float4(0, 0, 1, 1));
                text.Text t = {};
                text.TextRange range = { 0, 4 };
                text.textAdd(t, points, range, 34);
                text.textAddPacked(t, packed[0]);
                sound.Song a = { 1, 2 }, b = { 1, 2 };
                report[0] = float(idx) + (diff ? 1 : 0) + r + c.a + float(t.count) + (a == b ? 1 : 0);
            }
            """;
        SpinePlan plan = SpineBackend.CompileFrames(SpineModules.ResolveImports([("game.xs", game)], spineRoot));

        Assert.That(plan.Doll1Steps, Is.Not.Empty);
    }

    [Test]
    public void SwitchCaseLabelsStripModuleAliases()
    {
        SpinePlan plan = Compile("""
            module game;
            using modes as m;
            outbox uint report[1];
            void Frame()
            {
                switch (Current())
                {
                    case m.Mode.Play: RunPlay(); break;
                    default: RunIdle(); break;
                }
            }
            m.Mode Current() { return m.Mode.Play; }
            void RunPlay() { report[0] = 1; }
            void RunIdle() { report[0] = 0; }
            """, "module modes; public enum Mode { Idle, Play };");

        Assert.That(plan.Doll1Steps, Is.Not.Empty);
    }

    [Test]
    public void BitwiseConstantsAndPoolCountAndMipsExpressionsWork()
    {
        SpinePlan plan = Compile("""
            module game;
            const uint Slots = (1 << 2) | 1;
            const uint Aligned = (19 + 15) & ~15;
            const uint Mips = 3 ^ 1;
            pool Buffer items[Slots] { type: uint, rows: Aligned };
            pool Surface tex[Slots] { size: (Aligned, Aligned), mips: Mips, format: rgba8 };
            void Frame() { Fill(); }
            void Fill() { items[0] = 1; }
            """);

        SpineBufferSlot buf = plan.Buffers.Single(b => b.Name == "items");
        Assert.That(buf.Count, Is.EqualTo(5));
        Assert.That(buf.Rows, Is.EqualTo(32));
        SpineSurfacePool surf = plan.SurfacePools.Single(p => p.Name == "tex");
        Assert.That(surf.Count, Is.EqualTo(5));
        Assert.That(surf.Mips, Is.EqualTo(2));
        Assert.That(surf.Width, Is.EqualTo(32));
    }

    [Test]
    public void PureHelperLowersIsNoneAndFrameArenaAlloc()
    {
        SpinePlan plan = Compile("""
            module game;
            outbox uint report[2];
            uint check(Entity e)
            {
                FrameSlice<uint> scratch = frameArena.alloc<uint>(4);
                scratch[0] = e is none ? 1u : 2u;
                return scratch[0];
            }
            void Frame() { Run(); }
            void Run() { Entity none = { 0xFFFFFFFFu, 0u }; report[0] = check(none); }
            """);

        Assert.That(plan.Doll1Steps, Is.Not.Empty);
    }

    [Test]
    public void RequestWithArrayFieldAndCarriageReturnNullEscapesCompile()
    {
        SpinePlan plan = Compile("""
            module game;
            request Query { uint keys[4]; } answer { uint hits[4]; }
            outbox uint report[2];
            void Frame() { Run(); }
            void Run()
            {
                uint k[4] = { 1, 2, 3, 4 };
                Query.send(k);
                Characters s = "a\rb\0";
                report[0] = s.count;
            }
            """);

        Assert.That(plan.Outboxes.Any(o => o.Name == "_spineReqOut_Query"), Is.True);
    }

    [Test]
    public void UnknownPoolCountAndMipsConstantsReportErrors()
    {
        Assert.That(() => Compile("module game;\npool Surface s[abc] { format: rgba16f };\nvoid Frame() { Run(); }\nvoid Run() {}"),
            Throws.InstanceOf<XsError>().With.Message.Contains("count 'abc' isn't a whole-number constant").And.Message.Contains("game.xs(2)"));
        Assert.That(() => Compile("module game;\npool Surface s[1] { mips: many };\nvoid Frame() { Run(); }\nvoid Run() {}"),
            Throws.InstanceOf<XsError>().With.Message.Contains("mips 'many' isn't a whole-number constant").And.Message.Contains("game.xs(2)"));
    }

    [Test]
    public void CrossModuleInterfaceAndGenericHelperCompile()
    {
        SpinePlan plan = Compile("""
            module game;
            using skins as skins;
            struct Neon : skins.ISkin { float shade(float d) { return saturate(1 - d); } };
            outbox float report[1];
            void Frame() { Run(); }
            void Run() { Neon n = {}; report[0] = skins.eval(n, 0.25); }
            """, """
            module skins;
            public interface ISkin { float shade(float d); };
            public float eval<S : ISkin>(S skin, float d) { return skin.shade(d); }
            """);

        Assert.That(plan.Doll1Steps, Is.Not.Empty);
    }
}
